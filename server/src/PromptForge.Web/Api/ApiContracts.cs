using PromptForge.Core.Analysis;
using PromptForge.Core.Domain;
using PromptForge.Core.Services;

namespace PromptForge.Web.Api;

// Request and response shapes of the public REST API (/api/v1). JSON is camelCase.

/// <summary>Body of <c>POST /api/v1/sessions</c>.</summary>
/// <param name="Prompt">The prompt to analyse (up to 20,000 characters).</param>
/// <param name="Options">Refinement options; defaults apply when omitted.</param>
public sealed record CreateSessionRequest(string Prompt, RefinementOptions? Options);

/// <summary>Body of <c>POST /api/v1/sessions/{id}/answers</c>.</summary>
/// <param name="Answers">Answers for the current round's questions; omitted questions count as declined.</param>
/// <param name="AllowExternalSources">The web-research decision, when one is pending.</param>
public sealed record SubmitAnswersRequest(IReadOnlyList<ClarificationAnswer> Answers, bool? AllowExternalSources);

/// <summary>Body of <c>POST /api/v1/lint</c>.</summary>
/// <param name="Prompt">The prompt to check.</param>
public sealed record LintRequest(string Prompt);

/// <summary>Response of <c>POST /api/v1/lint</c>.</summary>
/// <param name="Findings">Findings, most severe first.</param>
/// <param name="ClarityScore">0-100 surface-quality indicator.</param>
/// <param name="WordCount">Number of words in the prompt.</param>
public sealed record LintResponse(IReadOnlyList<LintFinding> Findings, int ClarityScore, int WordCount);

/// <summary>Body of <c>POST /auth/session</c> (web sign-in only).</summary>
/// <param name="IdToken">A Firebase ID token from a sign-in that happened within the last five minutes.</param>
public sealed record AuthSessionRequest(string IdToken);

/// <summary>The session as returned by the API: the aggregate plus derived fields clients need.</summary>
public sealed record SessionView
{
    /// <summary>Session id.</summary>
    public required string Id { get; init; }
    /// <summary>Short title.</summary>
    public required string Title { get; init; }
    /// <summary>Workflow status.</summary>
    public required SessionStatus Status { get; init; }
    /// <summary>The prompt as the user wrote it.</summary>
    public required string OriginalPrompt { get; init; }
    /// <summary>Options chosen when the session started.</summary>
    public required RefinementOptions Options { get; init; }
    /// <summary>The user's web-research decision.</summary>
    public required ExternalSourcePermission ExternalSourcePermission { get; init; }
    /// <summary>Linter findings for the original prompt.</summary>
    public required IReadOnlyList<LintFinding> Lint { get; init; }
    /// <summary>0-100 surface-quality indicator for the original prompt.</summary>
    public required int ClarityScore { get; init; }
    /// <summary>The latest round, if any.</summary>
    public required ClarificationRound? CurrentRound { get; init; }
    /// <summary>Questions waiting for an answer.</summary>
    public required IReadOnlyList<ClarifyingQuestion> OpenQuestions { get; init; }
    /// <summary>Every round so far.</summary>
    public required IReadOnlyList<ClarificationRound> Rounds { get; init; }
    /// <summary>The result, once produced.</summary>
    public required PromptRewrite? Rewrite { get; init; }
    /// <summary>What the user may do next.</summary>
    public required SessionActions Actions { get; init; }
    /// <summary>When the session was started.</summary>
    public required DateTimeOffset CreatedAt { get; init; }
    /// <summary>When the session last changed.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Builds the view for a session.</summary>
    public static SessionView From(RefinementSession s) => new()
    {
        Id = s.Id,
        Title = s.Title,
        Status = s.Status,
        OriginalPrompt = s.OriginalPrompt,
        Options = s.Options,
        ExternalSourcePermission = s.ExternalSourcePermission,
        Lint = s.Lint,
        ClarityScore = PromptLinter.ClarityScore(s.Lint),
        CurrentRound = s.CurrentRound,
        OpenQuestions = s.OpenQuestions,
        Rounds = s.Rounds,
        Rewrite = s.Rewrite,
        Actions = SessionActions.For(s),
        CreatedAt = s.CreatedAt,
        UpdatedAt = s.UpdatedAt,
    };
}
