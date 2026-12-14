using System.Text;
using System.Text.RegularExpressions;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Analysis;
using PromptForge.Core.Domain;

namespace PromptForge.Core.Offline;

/// <summary>
/// A deterministic, rule-based engine used when no language-model API key is configured,
/// and in tests. It is far less capable than the Gemini engine, but it exercises the full
/// workflow so the app can be run and demonstrated without credentials.
/// </summary>
public sealed partial class OfflinePromptIntelligence : IPromptIntelligence
{
    /// <inheritdoc />
    public string EngineName => "offline-heuristic";

    private sealed record DimensionProbe(
        PromptDimension Dimension,
        Regex Signal,
        string Question,
        string Rationale,
        string[] Suggestions,
        bool Required);

    private static readonly DimensionProbe[] Probes =
    [
        new(PromptDimension.Objective, ObjectiveSignal(),
            "What exact outcome do you want the model to produce?",
            "Without a concrete deliverable the model has to guess what success looks like.",
            [], true),
        new(PromptDimension.Role, RoleSignal(),
            "What role or expertise should the model adopt?",
            "A defined role sets vocabulary, depth and the standard the output is held to.",
            ["Subject-matter expert", "Senior software engineer", "Copywriter", "Teacher"], false),
        new(PromptDimension.Context, ContextSignal(),
            "Who is the output for, and in what situation will it be used?",
            "Audience and context determine tone, terminology and level of detail.",
            ["Beginners", "Domain experts", "Executives", "General public"], true),
        new(PromptDimension.Inputs, InputsSignal(),
            "What source material, data or examples will the model be given?",
            "If the model must work from specific material, the prompt has to include or describe it.",
            ["None - general knowledge only", "Text I will paste", "A file or dataset"], false),
        new(PromptDimension.Constraints, ConstraintSignal(),
            "What must the output include or avoid (scope, tone, rules)?",
            "Unstated constraints are the most common cause of off-target output.",
            [], true),
        new(PromptDimension.OutputFormat, FormatSignal(),
            "What format and length should the output have?",
            "Format and length decide how the output can be used without rework.",
            ["Bullet list", "Short paragraphs", "Table", "JSON", "Code block"], true),
        new(PromptDimension.SuccessCriteria, SuccessSignal(),
            "How will you judge whether the output is correct or good enough?",
            "Explicit success criteria let the model self-check before answering.",
            [], false),
    ];

    /// <inheritdoc />
    public Task<PromptAnalysis> AnalyzeAsync(AnalysisContext context, CancellationToken cancellationToken = default)
    {
        var corpus = BuildCorpus(context.OriginalPrompt, context.History);
        var answered = context.History.Where(h => !h.Declined).Select(h => h.Question).ToHashSet();
        var asked = context.History.Select(h => h.Question).ToHashSet();
        var modality = context.Options.TargetModality != TargetModality.Unknown
            ? context.Options.TargetModality
            : DetectModality(corpus);

        var dimensions = new List<DimensionAssessment>();
        var questions = new List<ClarifyingQuestion>();

        foreach (var probe in Probes)
        {
            var status = answered.Contains(probe.Question) || probe.Signal.IsMatch(corpus)
                ? DimensionStatus.Clear
                : DimensionStatus.Missing;
            dimensions.Add(new DimensionAssessment
            {
                Dimension = probe.Dimension,
                Status = status,
                Note = status == DimensionStatus.Clear ? "Stated in the prompt or answers." : "Not stated.",
            });

            if (status == DimensionStatus.Missing && !asked.Contains(probe.Question))
            {
                questions.Add(new ClarifyingQuestion
                {
                    Question = probe.Question,
                    Rationale = probe.Rationale,
                    SuggestedAnswers = probe.Suggestions,
                    Required = probe.Required,
                    Dimension = probe.Dimension,
                });
            }
        }

        var media = modality is TargetModality.Image or TargetModality.Audio or TargetModality.Video;
        dimensions.Add(new DimensionAssessment
        {
            Dimension = PromptDimension.ModalityParameters,
            Status = !media ? DimensionStatus.NotApplicable
                : MediaParamSignal().IsMatch(corpus) ? DimensionStatus.Clear : DimensionStatus.Missing,
            Note = media ? "Style, composition, duration or resolution." : "Not a media-generation prompt.",
        });
        if (media && !MediaParamSignal().IsMatch(corpus))
        {
            const string q = "What style, composition, resolution/aspect ratio or duration should the media have?";
            if (!asked.Contains(q))
            {
                questions.Add(new ClarifyingQuestion
                {
                    Question = q,
                    Rationale = "Generative media models default to generic choices when these are missing.",
                    SuggestedAnswers = ["Photorealistic, 16:9", "Flat illustration, 1:1", "15-second clip"],
                    Required = true,
                    Dimension = PromptDimension.ModalityParameters,
                });
            }
        }

        var lintPenalty = context.Lint.Count(l => l.Severity == Severity.High) * 5;
        var rubric = ConfidenceCalculator.RubricScore(dimensions);
        var timeSensitive = context.Lint.Any(l => l.RuleId == "PF011");
        var declined = context.History.Where(h => h.Declined).Select(h => $"Declined: {h.Question}").ToList();

        var analysis = new PromptAnalysis
        {
            Title = Truncate(FirstSentence(context.OriginalPrompt), 60),
            IntentSummary = $"The user wants: {Truncate(FirstSentence(context.OriginalPrompt), 160)}",
            DetectedModality = modality,
            Dimensions = dimensions,
            Issues = context.Lint.Select(l => new PromptIssue
            {
                Category = l.RuleId switch
                {
                    "PF002" or "PF003" or "PF009" => IssueCategory.Ambiguity,
                    "PF006" or "PF012" => IssueCategory.MisinterpretationRisk,
                    "PF010" => IssueCategory.ConflictingRequirements,
                    "PF011" => IssueCategory.ExternalDependency,
                    _ => IssueCategory.MissingConstraint,
                },
                Severity = l.Severity,
                Description = l.Message,
                Excerpt = l.Excerpt,
            }).ToList(),
            Questions = questions,
            Confidence = Math.Clamp(rubric - lintPenalty + (questions.Count == 0 ? 5 : 0), 0, 100),
            RequiresExternalInformation = timeSensitive,
            ExternalInformationReason = timeSensitive ? "The prompt refers to current or recent information." : null,
            ProposedAssumptions = questions
                .Where(q => q.Required)
                .Select(q => new ProposedAssumption
                {
                    Statement = $"Leave \"{q.Dimension}\" to the executing model's judgement.",
                    Material = q.Dimension is PromptDimension.Objective or PromptDimension.OutputFormat,
                })
                .ToList(),
            Unresolvable = declined,
        };
        return Task.FromResult(analysis);
    }

    /// <inheritdoc />
    public Task<ResearchBrief> ResearchAsync(ResearchContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ResearchBrief
        {
            Summary = "Offline engine: no external sources were consulted. Verify time-sensitive facts before use.",
        });

    /// <inheritdoc />
    public Task<PromptRewrite> RewriteAsync(RewriteContext context, CancellationToken cancellationToken = default)
    {
        var answers = context.History.Where(h => !h.Declined).ToList();
        string? Answer(PromptDimension d) => answers
            .FirstOrDefault(a => Probes.Any(p => p.Dimension == d && p.Question == a.Question))?.Answer;

        var role = Answer(PromptDimension.Role) ?? "Expert in the subject of the task";
        var sb = new StringBuilder();
        sb.AppendLine($"Role: {role.Trim().TrimEnd('.')}.");
        sb.AppendLine();
        sb.AppendLine("Task:");
        sb.AppendLine(context.OriginalPrompt.Trim());
        sb.AppendLine();

        var details = answers.Where(a => !string.IsNullOrWhiteSpace(a.Answer)).ToList();
        if (details.Count > 0)
        {
            sb.AppendLine("Requirements:");
            foreach (var a in details)
            {
                sb.AppendLine($"- {Label(a.Question)}: {a.Answer!.Trim()}");
            }

            sb.AppendLine();
        }

        sb.AppendLine("Output:");
        sb.AppendLine($"- Format: {Answer(PromptDimension.OutputFormat) ?? "the structure best suited to the task, with headings where they aid scanning"}.");
        sb.AppendLine($"- Length: {context.Options.LengthPreference ?? "concise but complete"}.");
        sb.AppendLine("- If any requirement cannot be met, say which one and why instead of guessing.");

        var main = sb.ToString().TrimEnd();
        var variants = new List<PromptVariant>
        {
            new() { Target = TargetModality.Text, Label = "Text-only LLM", Prompt = main, Notes = "Use as-is with any chat model." },
            new()
            {
                Target = TargetModality.Multimodal,
                Label = "Multimodal LLM",
                Prompt = main + "\n\nAttached media: describe each attachment and state how it relates to the task before answering.",
                Notes = "Attach images, audio or video after the text.",
            },
        };

        if (context.Analysis.DetectedModality is TargetModality.Image or TargetModality.Audio or TargetModality.Video)
        {
            variants.Add(new PromptVariant
            {
                Target = context.Analysis.DetectedModality,
                Label = "Generative media model",
                Prompt = string.Join(", ", new[] { context.OriginalPrompt.Trim() }
                    .Concat(details.Select(d => d.Answer!.Trim()))),
                Notes = "Media generators work best with comma-separated descriptors rather than instructions.",
            });
        }

        return Task.FromResult(new PromptRewrite
        {
            RewrittenPrompt = main,
            Variants = variants,
            Rationale = "The rewrite states the model's role, restates the task, lists every clarified requirement, and fixes the output format and length so the model does not have to guess them.",
            Assumptions = context.ApprovedAssumptions
                .Select(a => new DisclosedAssumption { Statement = a.Statement, Material = a.Material, ApprovedByUser = true })
                .ToList(),
            Suggestions =
            [
                new() { Category = SuggestionCategory.IncreaseSpecificity, Suggestion = "Add one example of the output you consider ideal." },
                new() { Category = SuggestionCategory.OutputValidation, Suggestion = "Ask the model to check its answer against the requirements list before replying." },
                new() { Category = SuggestionCategory.ModelAdaptation, Suggestion = "Configure a Gemini API key for AI-quality analysis and rewriting; this result came from the rule-based engine." },
            ],
            UnresolvedItems = context.UnresolvedItems,
        });
    }

    private static string BuildCorpus(string prompt, IReadOnlyList<AnsweredQuestion> history) =>
        prompt + "\n" + string.Join("\n", history.Where(h => !h.Declined).Select(h => h.Answer));

    private static TargetModality DetectModality(string text)
    {
        if (ImageSignal().IsMatch(text)) return TargetModality.Image;
        if (VideoSignal().IsMatch(text)) return TargetModality.Video;
        if (AudioSignal().IsMatch(text)) return TargetModality.Audio;
        if (CodeSignal().IsMatch(text)) return TargetModality.Code;
        return TargetModality.Text;
    }

    private static string Label(string question) => question switch
    {
        _ when question.StartsWith("What role", StringComparison.Ordinal) => "Role",
        _ when question.StartsWith("Who is the output", StringComparison.Ordinal) => "Audience and context",
        _ when question.StartsWith("What source", StringComparison.Ordinal) => "Inputs",
        _ when question.StartsWith("What must", StringComparison.Ordinal) => "Constraints",
        _ when question.StartsWith("What format", StringComparison.Ordinal) => "Format and length",
        _ when question.StartsWith("How will you judge", StringComparison.Ordinal) => "Success criteria",
        _ when question.StartsWith("What exact outcome", StringComparison.Ordinal) => "Objective",
        _ => question.TrimEnd('?'),
    };

    private static string FirstSentence(string text)
    {
        var line = text.Trim().ReplaceLineEndings(" ");
        var end = line.IndexOfAny(['.', '?', '!']);
        return end > 0 ? line[..end] : line;
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 3)].TrimEnd() + "...";

    [GeneratedRegex(@"\b(write|create|generate|draft|summari[sz]e|explain|list|design|build|translate|analy[sz]e|compare|rewrite|produce|make|plan|outline|classify|extract|answer|review|refactor|fix|implement|compose|describe)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ObjectiveSignal();

    [GeneratedRegex(@"\b(you are|act as|acting as|as an? (expert|senior|professional|\w+ (engineer|writer|teacher|analyst|designer|developer|editor|lawyer|doctor|marketer)))\b", RegexOptions.IgnoreCase)]
    private static partial Regex RoleSignal();

    [GeneratedRegex(@"\b(audience|for (beginners|experts|developers|students|children|kids|executives|customers|readers|users|engineers|managers|my team|a \w+)|readers?|context|background|used (in|for))\b", RegexOptions.IgnoreCase)]
    private static partial Regex ContextSignal();

    [GeneratedRegex(@"(\bbased on\b|\bgiven\b|\bfrom (the|this|my)\b|\busing (the|this|my)\b|\battached\b|\bbelow\b|\bfollowing (text|data|code)\b|```|\binput\b|\bgeneral knowledge\b|\bnone\b)", RegexOptions.IgnoreCase)]
    private static partial Regex InputsSignal();

    [GeneratedRegex(@"\b(must|must not|do not|don't|avoid|only|never|always|without|no more than|at least|at most|limit|exclude|include|tone|style)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ConstraintSignal();

    [GeneratedRegex(@"\b(list|bullet|table|json|yaml|csv|markdown|paragraphs?|essay|outline|code block|format|sections?|headings?|\d+\s*(words?|sentences?|items?|lines?|seconds?)|aspect ratio|resolution)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FormatSignal();

    [GeneratedRegex(@"\b(success|criteria|should (be able|allow|let)|so that|in order to|measured|accurate|correct(ness)?|passes?|evaluate|judge|quality bar|acceptance)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SuccessSignal();

    [GeneratedRegex(@"\b(style|photorealistic|illustration|cinematic|lighting|aspect ratio|\d+:\d+|resolution|\d+\s?x\s?\d+|\d+\s*(seconds?|secs?|fps)|voice|tempo|bpm|genre|camera|shot|palette)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MediaParamSignal();

    [GeneratedRegex(@"\b(image|picture|photo|illustration|logo|poster|drawing|painting|render|icon|wallpaper)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ImageSignal();

    [GeneratedRegex(@"\b(video|clip|animation|footage|trailer|scene|film)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VideoSignal();

    [GeneratedRegex(@"\b(audio|song|music|melody|voice ?over|podcast|sound effect|jingle|narration)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AudioSignal();

    [GeneratedRegex(@"\b(code|function|class|script|api|bug|refactor|python|c#|java(script)?|typescript|sql|flutter|dart|algorithm|unit tests?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CodeSignal();
}
