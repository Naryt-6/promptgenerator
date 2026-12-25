namespace PromptForge.Infrastructure.Gemini;

/// <summary>
/// Settings for the Gemini engine (section <c>Gemini</c> in appsettings.json).
/// With no API key the server uses the rule-based engine instead.
/// </summary>
public sealed class GeminiOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Gemini";

    /// <summary>
    /// API key from Google AI Studio. Prefer the GEMINI_API_KEY environment variable, user secrets or
    /// Secret Manager; never commit it. To stay on the free tier, create the key in a Google Cloud
    /// project that has no billing account attached.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>Gemini model id. The default is offered on Google's free tier.</summary>
    public string Model { get; set; } = "gemini-4-hydrogen";

    /// <summary>
    /// Models tried in order when <see cref="Model"/> is busy (HTTP 503), over its limit (429), failing (other 5xx),
    /// not found (404) or too slow. Free-tier limits are counted per model, so a second free model often answers
    /// when the first is overloaded. Leave empty to go straight to the rule-based engine.
    /// </summary>
    public List<string> FallbackModels { get; set; } = ["gemini-helium"];

    /// <summary>Base address of the Gemini Developer API.</summary>
    public string Endpoint { get; set; } = "https://generativelanguage.googleapis.com/v1beta/";

    /// <summary>Thinking level for the analysis stage: LOW, MEDIUM, HIGH or XHIGH.</summary>
    public string AnalysisThinkingLevel { get; set; } = "MEDIUM";

    /// <summary>Thinking level for the rewrite stage.</summary>
    public string RewriteThinkingLevel { get; set; } = "HIGH";

    /// <summary>Ceiling on thinking plus output tokens for one call (32,768 is the most a non-streaming call allows).</summary>
    public int MaxOutputTokens { get; set; } = 32_768;

    /// <summary>Seconds to wait for one model before trying the next one (or the rule-based engine).</summary>
    public int TimeoutSeconds { get; set; } = 90;

    /// <summary>
    /// Allow web research with Google Search grounding after the user grants permission. Off by default:
    /// grounding has its own free-tier allowance, and Google's terms set display rules for search results.
    /// Check both before turning it on.
    /// </summary>
    public bool EnableResearch { get; set; }

    /// <summary>When a Gemini call fails (limit reached, outage, no connection), answer with the rule-based engine instead of an error.</summary>
    public bool FallBackToRuleBased { get; set; } = true;
}
