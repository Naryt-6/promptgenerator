using PromptForge.Core.Domain;

namespace PromptForge.Core.Services;

/// <summary>What the user may do next with a session. Computed once so every client applies the same rules.</summary>
public sealed record SessionActions
{
    /// <summary>Questions are open and can be answered.</summary>
    public bool CanAnswer { get; init; }
    /// <summary>The rewrite is allowed without forcing.</summary>
    public bool CanRewrite { get; init; }

    /// <summary>The user may proceed below the threshold with gaps disclosed (never in strict mode).</summary>
    public bool CanProceedWithGaps { get; init; }

    /// <summary>The user must decide whether web research may be used.</summary>
    public bool NeedsExternalSourceDecision { get; init; }
    /// <summary>Proceeding needs approval of material assumptions.</summary>
    public bool RequiresAssumptionApproval { get; init; }
    /// <summary>The assumptions that need approval before proceeding.</summary>
    public IReadOnlyList<string> MaterialAssumptions { get; init; } = [];

    /// <summary>A plain-language statement of what blocks the rewrite, if anything.</summary>
    public string? Blocker { get; init; }

    /// <summary>Works out what the user may do next with a session.</summary>
    public static SessionActions For(RefinementSession session)
    {
        var analysis = session.LatestAnalysis;
        var pendingExternal = session.ExternalSourcePermission == ExternalSourcePermission.Pending;
        var open = session.OpenQuestions;
        var completed = session.Status == SessionStatus.Completed;
        var ready = session.Status == SessionStatus.ReadyToRewrite;
        var strict = session.Options.StrictMode;

        var material = analysis?.ProposedAssumptions.Where(a => a.Material).Select(a => a.Statement).ToList() ?? [];
        var canProceed = !strict && !ready && !completed && !pendingExternal && analysis is not null;

        string? blocker = null;
        if (pendingExternal)
        {
            blocker = "Decide whether up-to-date external sources may be used.";
        }
        else if (!ready && !completed)
        {
            var confidence = session.CurrentRound?.Confidence;
            blocker = strict
                ? "Strict mode: answer every question explicitly before the prompt can be rewritten."
                : open.Count > 0
                    ? $"Confidence is {confidence?.Effective}% (threshold {confidence?.Threshold}%). Answer the open questions."
                    : $"Confidence is {confidence?.Effective}% (threshold {confidence?.Threshold}%) and some questions were declined. You can proceed with the gaps disclosed.";
        }

        return new SessionActions
        {
            CanAnswer = !completed && open.Count > 0,
            CanRewrite = (ready || completed) && !pendingExternal,
            CanProceedWithGaps = canProceed,
            NeedsExternalSourceDecision = pendingExternal,
            RequiresAssumptionApproval = canProceed && material.Count > 0,
            MaterialAssumptions = canProceed ? material : [],
            Blocker = blocker,
        };
    }
}
