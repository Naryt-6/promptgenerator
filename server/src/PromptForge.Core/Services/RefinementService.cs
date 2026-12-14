using Microsoft.Extensions.Logging;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Analysis;
using PromptForge.Core.Domain;

namespace PromptForge.Core.Services;

/// <summary>Options for a rewrite request.</summary>
public sealed record RewriteRequest
{
    /// <summary>Proceed even though the clarification threshold is not met (never allowed in strict mode).</summary>
    public bool Force { get; init; }

    /// <summary>Approves the material assumptions listed by the latest analysis. Required when forcing past them.</summary>
    public bool AcceptAssumptions { get; init; }
}

/// <summary>
/// Orchestrates the refinement workflow and enforces its rules:
/// lint → analyse → clarify (repeat until confident) → optional research → rewrite.
/// </summary>
public sealed class RefinementService(
    IPromptIntelligence intelligence,
    ISessionRepository repository,
    TimeProvider clock,
    ILogger<RefinementService> logger)
{
    /// <summary>Analysis stops after this many rounds so a session cannot loop forever.</summary>
    public const int MaxClarificationRounds = 6;
    /// <summary>Questions beyond this count are dropped to keep each round answerable.</summary>
    public const int MaxQuestionsPerRound = 8;
    /// <summary>Longest accepted answer, in characters; stops oversized answers inflating model calls.</summary>
    public const int MaxAnswerLength = 4_000;

    /// <summary>Runs the rule-based linter.</summary>
    public IReadOnlyList<LintFinding> Lint(string prompt) => PromptLinter.Lint(prompt ?? "");

    /// <summary>Validates, lints and analyses a new prompt, then saves the session.</summary>
    public async Task<RefinementSession> StartAsync(
        string ownerId, string prompt, RefinementOptions? options, CancellationToken ct = default)
    {
        ValidatePrompt(prompt);
        options = (options ?? new RefinementOptions()).Normalised();

        var now = clock.GetUtcNow();
        var session = new RefinementSession
        {
            Id = Guid.NewGuid().ToString("N"),
            OwnerId = ownerId,
            OriginalPrompt = prompt.Trim(),
            Options = options,
            Lint = PromptLinter.Lint(prompt).ToList(),
            CreatedAt = now,
            UpdatedAt = now,
        };

        await AnalyseAsync(session, ct);
        session.Title = BuildTitle(session);

        await repository.SaveAsync(session, ct);
        logger.LogInformation("Session {SessionId} started: status {Status}, confidence {Confidence}",
            session.Id, session.Status, session.CurrentRound?.Confidence.Effective);
        return session;
    }

    /// <summary>Loads a session; throws when it does not exist for the owner.</summary>
    public async Task<RefinementSession> GetAsync(string ownerId, string sessionId, CancellationToken ct = default) =>
        await repository.GetAsync(ownerId, sessionId, ct) ?? throw new SessionNotFoundException(sessionId);

    /// <summary>Lists the owner's sessions (limit clamped to 1-200).</summary>
    public Task<IReadOnlyList<SessionSummary>> ListAsync(string ownerId, int limit = 50, CancellationToken ct = default) =>
        repository.ListAsync(ownerId, Math.Clamp(limit, 1, 200), ct);

    /// <summary>Deletes a session; throws when it does not exist for the owner.</summary>
    public async Task DeleteAsync(string ownerId, string sessionId, CancellationToken ct = default)
    {
        if (!await repository.DeleteAsync(ownerId, sessionId, ct))
        {
            throw new SessionNotFoundException(sessionId);
        }
    }

    /// <summary>
    /// Records answers to the current round's questions (and, optionally, the external-source decision),
    /// then re-analyses the prompt with the full clarification history.
    /// </summary>
    public async Task<RefinementSession> SubmitAnswersAsync(
        string ownerId,
        string sessionId,
        IReadOnlyList<ClarificationAnswer> answers,
        bool? allowExternalSources,
        CancellationToken ct = default)
    {
        var session = await GetAsync(ownerId, sessionId, ct);
        var round = session.CurrentRound ?? throw new PromptValidationException("The session has no analysis to answer.");

        if (session.Status == SessionStatus.Completed)
        {
            throw new PromptValidationException("The session already has a rewrite. Start a new session to refine further.");
        }

        answers ??= [];
        var questions = round.AnsweredAt is null ? round.Analysis.Questions : [];
        var known = questions.Select(q => q.Id).ToHashSet(StringComparer.Ordinal);

        var unknown = answers.Where(a => !known.Contains(a.QuestionId)).Select(a => a.QuestionId).ToList();
        if (unknown.Count > 0)
        {
            throw new PromptValidationException("Answers refer to questions that are not open in this round.", unknown);
        }

        var duplicates = answers.GroupBy(a => a.QuestionId).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new PromptValidationException("Each question can be answered once per round.", duplicates);
        }

        var tooLong = answers.Where(a => (a.Answer?.Length ?? 0) > MaxAnswerLength).Select(a => a.QuestionId).ToList();
        if (tooLong.Count > 0)
        {
            throw new PromptValidationException($"Answers must be at most {MaxAnswerLength:N0} characters.", tooLong);
        }

        if (session.Options.StrictMode)
        {
            var missing = questions
                .Where(q => !answers.Any(a => a.QuestionId == q.Id && a.IsExplicit))
                .Select(q => q.Id)
                .ToList();
            if (missing.Count > 0)
            {
                throw new ClarificationIncompleteException(missing);
            }
        }

        if (allowExternalSources is { } allow && session.ExternalSourcePermission == ExternalSourcePermission.Pending)
        {
            session.ExternalSourcePermission = allow ? ExternalSourcePermission.Granted : ExternalSourcePermission.Denied;
        }

        var hasNewInformation = answers.Any(a => a.IsExplicit);
        if (questions.Count > 0)
        {
            // Questions the user skipped are recorded as declined so they are disclosed, never guessed.
            var complete = questions
                .Select(q => answers.FirstOrDefault(a => a.QuestionId == q.Id)
                             ?? new ClarificationAnswer { QuestionId = q.Id, Declined = true })
                .Select(a => a with { Answer = a.Answer?.Trim() })
                .ToList();
            session.Rounds[^1] = round with { Answers = complete, AnsweredAt = clock.GetUtcNow() };
        }

        if (hasNewInformation && session.Rounds.Count < MaxClarificationRounds)
        {
            await AnalyseAsync(session, ct);
        }
        else
        {
            // Nothing new to analyse (all declined, or the round cap reached): keep the latest analysis
            // but mark its questions as handled so the user can choose to proceed with disclosures.
            RecomputeStatus(session, session.CurrentRound!.Analysis with { Questions = [] });
        }

        session.UpdatedAt = clock.GetUtcNow();
        await repository.SaveAsync(session, ct);
        return session;
    }

    /// <summary>Produces the rewrite once every gate allows it (permission, threshold, strict mode, assumptions).</summary>
    public async Task<RefinementSession> RewriteAsync(
        string ownerId, string sessionId, RewriteRequest request, CancellationToken ct = default)
    {
        var session = await GetAsync(ownerId, sessionId, ct);
        var analysis = session.LatestAnalysis ?? throw new PromptValidationException("The session has not been analysed.");
        request ??= new RewriteRequest();

        if (session.ExternalSourcePermission == ExternalSourcePermission.Pending)
        {
            throw new ExternalPermissionRequiredException(analysis.ExternalInformationReason ?? "The prompt depends on current information.");
        }

        var unresolved = CollectUnresolved(session);
        var approved = new List<ProposedAssumption>();

        if (session.Status == SessionStatus.AwaitingClarification)
        {
            if (session.Options.StrictMode)
            {
                throw new ClarificationRequiredException(
                    "Strict mode: the prompt cannot be rewritten until every question is answered explicitly.", unresolved);
            }

            if (!request.Force)
            {
                throw new ClarificationRequiredException(
                    $"Confidence is {session.CurrentRound!.Confidence.Effective}% (threshold {session.Options.ConfidenceThreshold}%). " +
                    "Answer the open questions, or proceed explicitly with the gaps disclosed.", unresolved);
            }
        }

        if (!session.Options.StrictMode)
        {
            var material = analysis.ProposedAssumptions.Where(a => a.Material).ToList();
            if (material.Count > 0 && session.Status == SessionStatus.AwaitingClarification && !request.AcceptAssumptions)
            {
                throw new AssumptionApprovalRequiredException(material.Select(a => a.Statement).ToList());
            }

            if (session.Status == SessionStatus.AwaitingClarification || request.AcceptAssumptions)
            {
                approved.AddRange(analysis.ProposedAssumptions);
            }
        }

        var history = BuildHistory(session);
        ResearchBrief? research = null;
        if (analysis.RequiresExternalInformation && session.ExternalSourcePermission == ExternalSourcePermission.Granted)
        {
            research = await intelligence.ResearchAsync(new ResearchContext(session.OriginalPrompt, analysis, history), ct);
        }

        var rewrite = await intelligence.RewriteAsync(new RewriteContext(
            session.OriginalPrompt,
            session.Options,
            analysis,
            history,
            unresolved,
            approved,
            research,
            session.ExternalSourcePermission == ExternalSourcePermission.Denied), ct);

        // The service, not the model, is the source of truth for disclosures.
        var disclosedUnresolved = rewrite.UnresolvedItems.Union(unresolved, StringComparer.OrdinalIgnoreCase).ToList();
        if (session.ExternalSourcePermission == ExternalSourcePermission.Denied)
        {
            disclosedUnresolved.Add("External sources were not used (permission denied); time-sensitive facts were not verified.");
        }

        var approvedSet = approved.Select(a => a.Statement).ToHashSet(StringComparer.OrdinalIgnoreCase);
        session.Rewrite = rewrite with
        {
            Variants = session.Options.IncludeModelVariants ? rewrite.Variants : [],
            UnresolvedItems = disclosedUnresolved,
            Assumptions = rewrite.Assumptions
                .Select(a => a with { ApprovedByUser = a.ApprovedByUser || approvedSet.Contains(a.Statement) })
                .ToList(),
            Sources = research?.Sources ?? rewrite.Sources,
            // An engine may report a more specific name, for example when it fell back to the rule-based engine.
            Engine = string.IsNullOrWhiteSpace(rewrite.Engine) ? intelligence.EngineName : rewrite.Engine,
            GeneratedAt = clock.GetUtcNow(),
        };
        session.Status = SessionStatus.Completed;
        session.UpdatedAt = clock.GetUtcNow();

        await repository.SaveAsync(session, ct);
        return session;
    }

    private async Task AnalyseAsync(RefinementSession session, CancellationToken ct)
    {
        var roundNumber = session.Rounds.Count + 1;
        var raw = await intelligence.AnalyzeAsync(new AnalysisContext(
            session.OriginalPrompt,
            session.Options,
            session.Lint,
            BuildHistory(session),
            roundNumber), ct);

        var analysis = Sanitise(raw, roundNumber, session.Options);
        var confidence = ConfidenceCalculator.Evaluate(analysis, session.Options);

        session.Rounds.Add(new ClarificationRound
        {
            Number = roundNumber,
            Analysis = analysis,
            Confidence = confidence,
            AnalysedAt = clock.GetUtcNow(),
        });

        if (analysis.RequiresExternalInformation && session.ExternalSourcePermission is ExternalSourcePermission.NotRequired)
        {
            session.ExternalSourcePermission = session.Options.AllowExternalSources
                ? ExternalSourcePermission.Granted
                : ExternalSourcePermission.Pending;
        }

        session.Status = confidence.MeetsThreshold ? SessionStatus.ReadyToRewrite : SessionStatus.AwaitingClarification;
    }

    private static void RecomputeStatus(RefinementSession session, PromptAnalysis withoutQuestions)
    {
        // Gaps the user declined stay unresolved: the round is closed, but confidence is not raised.
        var declined = session.DeclinedQuestions.Count();
        var confidence = ConfidenceCalculator.Evaluate(withoutQuestions, session.Options);
        var meets = confidence.MeetsThreshold && declined == 0;
        session.Status = meets ? SessionStatus.ReadyToRewrite : SessionStatus.AwaitingClarification;
    }

    /// <summary>Normalises model output: unique round-scoped ids, bounded counts, clamped scores.</summary>
    internal static PromptAnalysis Sanitise(PromptAnalysis analysis, int roundNumber, RefinementOptions options)
    {
        var questions = analysis.Questions
            .Where(q => !string.IsNullOrWhiteSpace(q.Question))
            .Take(MaxQuestionsPerRound)
            .Select((q, i) => q with
            {
                Id = $"r{roundNumber}q{i + 1}",
                Question = q.Question.Trim(),
                SuggestedAnswers = q.SuggestedAnswers.Where(s => !string.IsNullOrWhiteSpace(s)).Take(5).ToList(),
                // In strict mode nothing may be inferred, so every question is required.
                Required = options.StrictMode || q.Required,
            })
            .ToList();

        return analysis with
        {
            Title = analysis.Title.Trim(),
            Confidence = Math.Clamp(analysis.Confidence, 0, 100),
            Questions = questions,
            // Strict mode forbids filling gaps, so assumptions are never proposed.
            ProposedAssumptions = options.StrictMode ? [] : analysis.ProposedAssumptions,
        };
    }

    internal static IReadOnlyList<AnsweredQuestion> BuildHistory(RefinementSession session) =>
        session.Rounds
            .Where(r => r.AnsweredAt is not null)
            .SelectMany(r => r.Analysis.Questions.Select(q =>
            {
                var a = r.Answers.FirstOrDefault(x => x.QuestionId == q.Id);
                return new AnsweredQuestion(q.Id, q.Question, a?.Answer, a is null || !a.IsExplicit);
            }))
            .ToList();

    private static List<string> CollectUnresolved(RefinementSession session)
    {
        var items = new List<string>();
        items.AddRange(session.OpenQuestions.Select(q => $"Unanswered: {q.Question}"));
        items.AddRange(session.DeclinedQuestions.Select(q => $"Declined: {q.Question}"));
        items.AddRange(session.LatestAnalysis?.Unresolvable ?? []);
        items.AddRange((session.LatestAnalysis?.Dimensions ?? [])
            .Where(d => d.Status == DimensionStatus.Missing)
            .Select(d => $"Not specified ({d.Dimension}): {d.Note}"));
        return items.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void ValidatePrompt(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw new PromptValidationException("Enter a prompt to analyse.");
        }

        if (prompt.Length > PromptLinter.MaxPromptLength)
        {
            throw new PromptValidationException($"The prompt is longer than {PromptLinter.MaxPromptLength:N0} characters.");
        }
    }

    private static string BuildTitle(RefinementSession session)
    {
        var title = session.LatestAnalysis?.Title;
        if (string.IsNullOrWhiteSpace(title))
        {
            title = session.OriginalPrompt.ReplaceLineEndings(" ");
        }

        return title.Length <= 80 ? title : title[..77].TrimEnd() + "...";
    }
}
