namespace PromptForge.Core.Domain;

/// <summary>
/// One prompt's journey from the original text through clarification rounds to a rewrite.
/// The aggregate is persisted as a single document.
/// </summary>
public sealed class RefinementSession
{
    /// <summary>Random id (32 hex characters).</summary>
    public string Id { get; set; } = "";
    /// <summary>Firebase uid of the owner; every read and write is scoped to it.</summary>
    public string OwnerId { get; set; } = "";
    /// <summary>Short title for history lists.</summary>
    public string Title { get; set; } = "";
    /// <summary>The prompt as the user wrote it.</summary>
    public string OriginalPrompt { get; set; } = "";
    /// <summary>Options chosen when the session started.</summary>
    public RefinementOptions Options { get; set; } = new();
    /// <summary>Workflow status.</summary>
    public SessionStatus Status { get; set; }
    /// <summary>The user's decision about web research.</summary>
    public ExternalSourcePermission ExternalSourcePermission { get; set; }
    /// <summary>Linter findings for the original prompt.</summary>
    public List<LintFinding> Lint { get; set; } = [];
    /// <summary>Every clarification round so far.</summary>
    public List<ClarificationRound> Rounds { get; set; } = [];
    /// <summary>The result, once produced.</summary>
    public PromptRewrite? Rewrite { get; set; }
    /// <summary>When the session was started.</summary>
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>When the session last changed.</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>The latest round, if any.</summary>
    public ClarificationRound? CurrentRound => Rounds.Count == 0 ? null : Rounds[^1];

    /// <summary>The latest round's analysis, if any.</summary>
    public PromptAnalysis? LatestAnalysis => CurrentRound?.Analysis;

    /// <summary>Questions from the current round still waiting for an answer.</summary>
    public IReadOnlyList<ClarifyingQuestion> OpenQuestions =>
        CurrentRound is { AnsweredAt: null } round ? round.Analysis.Questions : [];

    /// <summary>Questions the user declined or left blank in earlier rounds.</summary>
    public IEnumerable<ClarifyingQuestion> DeclinedQuestions =>
        Rounds.Where(r => r.AnsweredAt is not null)
              .SelectMany(r => r.Analysis.Questions
                  .Where(q => !r.Answers.Any(a => a.QuestionId == q.Id && a.IsExplicit)));
}
