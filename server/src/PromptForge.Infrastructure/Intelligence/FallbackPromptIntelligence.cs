using Microsoft.Extensions.Logging;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Domain;

namespace PromptForge.Infrastructure.Intelligence;

/// <summary>
/// Tries the AI engine first and answers with the rule-based engine when the AI engine is unavailable
/// (free allowance used up, outage, timeout, no connection). Safety refusals and validation errors are not
/// retried: they would get the same answer, and a refusal must reach the user. Each rewrite records which
/// engine actually produced it.
/// </summary>
public sealed partial class FallbackPromptIntelligence(
    IPromptIntelligence primary,
    IPromptIntelligence fallback,
    ILogger<FallbackPromptIntelligence> logger) : IPromptIntelligence
{
    /// <summary>Suffix added to the engine name on rewrites produced by the fallback.</summary>
    public const string FallbackSuffix = " (fallback: AI engine unavailable)";

    /// <inheritdoc />
    public string EngineName => primary.EngineName;

    /// <inheritdoc />
    public Task<PromptAnalysis> AnalyzeAsync(AnalysisContext context, CancellationToken cancellationToken = default) =>
        RunAsync("analysis", ct => primary.AnalyzeAsync(context, ct), ct => fallback.AnalyzeAsync(context, ct), cancellationToken);

    /// <inheritdoc />
    public Task<ResearchBrief> ResearchAsync(ResearchContext context, CancellationToken cancellationToken = default) =>
        RunAsync("research", ct => primary.ResearchAsync(context, ct), ct => fallback.ResearchAsync(context, ct), cancellationToken);

    /// <inheritdoc />
    public Task<PromptRewrite> RewriteAsync(RewriteContext context, CancellationToken cancellationToken = default) =>
        RunAsync(
            "rewrite",
            async ct => await primary.RewriteAsync(context, ct) is var r && string.IsNullOrEmpty(r.Engine)
                ? r with { Engine = primary.EngineName }
                : r,
            async ct => WithFallbackNote(await fallback.RewriteAsync(context, ct)) with { Engine = fallback.EngineName + FallbackSuffix },
            cancellationToken);

    /// <summary>Text shown instead of the rule-based engine's "configure a key" tip, since a key is configured here.</summary>
    internal const string FallbackNote =
        "The AI engine was busy or unavailable for this request, so the rule-based engine answered. Start a new prompt in a few minutes for an AI-quality result.";

    /// <summary>Replaces the rule-based engine's model-adaptation tip, which assumes no key is set, with the real reason.</summary>
    private static PromptRewrite WithFallbackNote(PromptRewrite rewrite) => rewrite with
    {
        Suggestions = rewrite.Suggestions
            .Select(s => s.Category == SuggestionCategory.ModelAdaptation ? s with { Suggestion = FallbackNote } : s)
            .ToList(),
    };

    private async Task<T> RunAsync<T>(
        string stage, Func<CancellationToken, Task<T>> first, Func<CancellationToken, Task<T>> second, CancellationToken ct)
    {
        try
        {
            return await first(ct);
        }
        catch (IntelligenceUnavailableException ex)
        {
            LogFallback(logger, stage, primary.EngineName, ex.Message);
            return await second(ct);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Engine} unavailable for {Stage} ({Reason}); using the rule-based engine")]
    private static partial void LogFallback(ILogger logger, string stage, string engine, string reason);
}
