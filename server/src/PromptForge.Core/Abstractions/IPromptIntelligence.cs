using PromptForge.Core.Domain;

namespace PromptForge.Core.Abstractions;

/// <summary>
/// The language-model side of PromptForge. Implementations make judgements
/// (diagnosis, questions, rewriting); the workflow rules are enforced by
/// <see cref="Services.RefinementService"/>, not by the model.
/// </summary>
public interface IPromptIntelligence
{
    /// <summary>Short engine identifier stored on each rewrite (e.g. "gemini-4-hydrogen" or "offline-heuristic").</summary>
    string EngineName { get; }

    /// <summary>Diagnoses the prompt: intent, dimension coverage, issues and the questions worth asking.</summary>
    Task<PromptAnalysis> AnalyzeAsync(AnalysisContext context, CancellationToken cancellationToken = default);

    /// <summary>Gathers current facts the rewrite needs. Only called after the user grants permission.</summary>
    Task<ResearchBrief> ResearchAsync(ResearchContext context, CancellationToken cancellationToken = default);

    /// <summary>Produces the rewritten prompt, its variants and its disclosures.</summary>
    Task<PromptRewrite> RewriteAsync(RewriteContext context, CancellationToken cancellationToken = default);
}

/// <summary>A question and the answer the user gave to it, flattened for prompting.</summary>
/// <param name="QuestionId">Round-scoped id, for example r1q2.</param>
/// <param name="Question">The question as asked.</param>
/// <param name="Answer">The user's answer; null when declined.</param>
/// <param name="Declined">True when the user skipped or declined the question.</param>
public sealed record AnsweredQuestion(string QuestionId, string Question, string? Answer, bool Declined);

/// <summary>Everything the analyser needs for one round.</summary>
/// <param name="OriginalPrompt">The prompt as the user wrote it.</param>
/// <param name="Options">The session's options (strict mode, threshold, target model).</param>
/// <param name="Lint">Rule-based findings, passed as hints.</param>
/// <param name="History">Every earlier question with its answer or decline.</param>
/// <param name="RoundNumber">1-based number of the round being analysed.</param>
public sealed record AnalysisContext(
    string OriginalPrompt,
    RefinementOptions Options,
    IReadOnlyList<LintFinding> Lint,
    IReadOnlyList<AnsweredQuestion> History,
    int RoundNumber);

/// <summary>Input for the optional research step.</summary>
/// <param name="OriginalPrompt">The prompt as the user wrote it.</param>
/// <param name="Analysis">The latest analysis, including why external information is needed.</param>
/// <param name="History">Every question with its answer or decline.</param>
public sealed record ResearchContext(
    string OriginalPrompt,
    PromptAnalysis Analysis,
    IReadOnlyList<AnsweredQuestion> History);

/// <summary>Input for the rewrite step.</summary>
/// <param name="OriginalPrompt">The prompt as the user wrote it.</param>
/// <param name="Options">The session's options.</param>
/// <param name="Analysis">The latest analysis.</param>
/// <param name="History">Every question with its answer or decline.</param>
/// <param name="UnresolvedItems">Gaps the rewrite must disclose rather than fill.</param>
/// <param name="ApprovedAssumptions">Assumptions the user approved.</param>
/// <param name="Research">Facts gathered with permission, or null.</param>
/// <param name="ExternalSourcesDenied">True when the user declined web research.</param>
public sealed record RewriteContext(
    string OriginalPrompt,
    RefinementOptions Options,
    PromptAnalysis Analysis,
    IReadOnlyList<AnsweredQuestion> History,
    IReadOnlyList<string> UnresolvedItems,
    IReadOnlyList<ProposedAssumption> ApprovedAssumptions,
    ResearchBrief? Research,
    bool ExternalSourcesDenied);
