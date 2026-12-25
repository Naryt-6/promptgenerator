using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Domain;
using PromptForge.Infrastructure.Intelligence;

namespace PromptForge.Infrastructure.Gemini;

/// <summary>
/// Prompt intelligence backed by Google's Gemini API (REST <c>generateContent</c>). Analysis and rewriting
/// use a JSON schema, so the response always matches the domain records. Every failure is reported as
/// <see cref="IntelligenceUnavailableException"/> (or <see cref="PromptRefusedException"/> for a safety
/// block), which lets <see cref="FallbackPromptIntelligence"/> switch to the rule-based engine.
/// </summary>
public sealed partial class GeminiPromptIntelligence(
    IHttpClientFactory httpClientFactory,
    IOptions<GeminiOptions> options,
    ILogger<GeminiPromptIntelligence> logger) : IPromptIntelligence
{
    /// <summary>Name of the named HttpClient registered for this engine.</summary>
    public const string HttpClientName = "gemini";

    // Gemini returns these finish reasons when it declines to answer.
    private static readonly HashSet<string> BlockedFinishReasons = new(StringComparer.Ordinal)
    {
        "SAFETY", "RECITATION", "BLOCKLIST", "PROHIBITED_CONTENT", "SPII", "LANGUAGE",
    };

    // The output schemas use snake_case names, matching the domain records' wire format.
    private static readonly JsonSerializerOptions WireJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private readonly GeminiOptions _options = options.Value;

    /// <inheritdoc />
    public string EngineName => _options.Model;

    /// <inheritdoc />
    public async Task<PromptAnalysis> AnalyzeAsync(AnalysisContext context, CancellationToken cancellationToken = default)
    {
        var json = await GenerateJsonAsync(
            SystemPrompts.Analysis, PromptRenderer.RenderAnalysis(context), OutputSchemas.Analysis,
            _options.AnalysisThinkingLevel, "analysis", cancellationToken);

        var analysis = Deserialize<PromptAnalysis>(json.Text, "analysis");
        return analysis with
        {
            Issues = analysis.Issues.Select(i => i with { Excerpt = string.IsNullOrWhiteSpace(i.Excerpt) ? null : i.Excerpt }).ToList(),
            ExternalInformationReason = string.IsNullOrWhiteSpace(analysis.ExternalInformationReason) ? null : analysis.ExternalInformationReason,
        };
    }

    /// <inheritdoc />
    public async Task<PromptRewrite> RewriteAsync(RewriteContext context, CancellationToken cancellationToken = default)
    {
        var json = await GenerateJsonAsync(
            SystemPrompts.Rewrite, PromptRenderer.RenderRewrite(context), OutputSchemas.Rewrite,
            _options.RewriteThinkingLevel, "rewrite", cancellationToken);

        return Deserialize<PromptRewrite>(json.Text, "rewrite") with { Engine = json.Model };
    }

    /// <inheritdoc />
    public async Task<ResearchBrief> ResearchAsync(ResearchContext context, CancellationToken cancellationToken = default)
    {
        if (!_options.EnableResearch)
        {
            return new ResearchBrief
            {
                Summary = "Web research is turned off on this server, so no external sources were consulted. Verify time-sensitive facts before use.",
            };
        }

        var request = BaseRequest(SystemPrompts.Research, PromptRenderer.RenderResearch(context));
        request["tools"] = new JsonArray(new JsonObject { ["google_search"] = new JsonObject() });
        request["generationConfig"] = new JsonObject
        {
            ["maxOutputTokens"] = _options.MaxOutputTokens,
            ["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "LOW" },
        };

        var (candidate, _) = await SendAsync(request, "research", cancellationToken);
        return new ResearchBrief
        {
            Summary = CandidateText(candidate).Trim(),
            Sources = GroundingSources(candidate).Take(10).ToList(),
        };
    }

    private async Task<(string Text, string Model)> GenerateJsonAsync(
        string system, string user, Dictionary<string, JsonElement> schema, string thinkingLevel, string stage, CancellationToken ct)
    {
        var request = BaseRequest(system, user);
        request["generationConfig"] = new JsonObject
        {
            ["responseMimeType"] = "application/json",
            ["responseJsonSchema"] = JsonSerializer.SerializeToNode(schema),
            ["maxOutputTokens"] = _options.MaxOutputTokens,
            ["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = thinkingLevel.ToUpperInvariant() },
        };

        var (candidate, model) = await SendAsync(request, stage, ct);
        var json = CandidateText(candidate);
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new IntelligenceUnavailableException($"The {stage} response was empty.");
        }

        return (json, model);
    }

    /// <summary>The parts every request shares: the stage's instructions and the rendered user turn.</summary>
    private static JsonObject BaseRequest(string system, string user) => new()
    {
        ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
        ["contents"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["parts"] = new JsonArray(new JsonObject { ["text"] = user }),
        }),
    };

    /// <summary>The configured model followed by its fallbacks, without blanks or repeats.</summary>
    internal IReadOnlyList<string> ModelsToTry() =>
        new[] { _options.Model }.Concat(_options.FallbackModels ?? [])
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Sends the request to each model in <see cref="ModelsToTry"/> until one answers. Only temporary or
    /// model-specific failures move on to the next model; a rejected key or request, or a refusal, stops at once.
    /// </summary>
    private async Task<(JsonElement Candidate, string Model)> SendAsync(JsonObject request, string stage, CancellationToken ct)
    {
        var models = ModelsToTry();
        for (var i = 0; ; i++)
        {
            try
            {
                return (await SendToModelAsync(models[i], request, stage, ct), models[i]);
            }
            catch (ModelUnavailableException ex) when (i + 1 < models.Count)
            {
                LogModelSwitch(logger, models[i], stage, ex.Message, models[i + 1]);
            }
            catch (ModelUnavailableException ex)
            {
                // Out of models: surface the ordinary domain exception, as callers expect.
                throw new IntelligenceUnavailableException(ex.Message, ex.InnerException);
            }
        }
    }

    /// <summary>A failure that another model may not share: busy, over its limit, server error, missing or too slow.</summary>
    private sealed class ModelUnavailableException(string message, Exception? inner = null)
        : IntelligenceUnavailableException(message, inner);

    /// <summary>Sends one request to one model and returns the first candidate, translating every failure into a domain exception.</summary>
    private async Task<JsonElement> SendToModelAsync(string model, JsonObject request, string stage, CancellationToken ct)
    {
        var http = httpClientFactory.CreateClient(HttpClientName);
        var uri = new Uri(new Uri(_options.Endpoint), $"models/{Uri.EscapeDataString(model)}:generateContent");

        // A fresh copy per attempt: the same JsonObject can't be sent twice.
        using var message = new HttpRequestMessage(HttpMethod.Post, uri) { Content = JsonContent.Create(request.DeepClone()) };
        // The key goes in a header, never in the URL, so it cannot end up in proxy or request logs.
        message.Headers.Add("x-goog-api-key", _options.ApiKey);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _options.TimeoutSeconds)));

        HttpResponseMessage response;
        JsonDocument body;
        try
        {
            response = await http.SendAsync(message, timeout.Token);
            body = await ReadBodyAsync(response, timeout.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ModelUnavailableException("The language model took too long to answer.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new IntelligenceUnavailableException("Could not reach the language model service.", ex);
        }

        using (response)
        using (body)
        {
            if (!response.IsSuccessStatusCode)
            {
                var detail = ErrorMessage(body.RootElement);
                LogApiFailure(logger, stage, (int)response.StatusCode, detail);
                throw response.StatusCode switch
                {
                    HttpStatusCode.TooManyRequests => new ModelUnavailableException("The free Gemini allowance is used up for now. Try again later."),
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new IntelligenceUnavailableException("The Gemini API key was rejected. Check the server configuration."),
                    HttpStatusCode.NotFound => new ModelUnavailableException($"The Gemini model '{model}' was not found. Check Gemini:Model."),
                    HttpStatusCode.BadRequest => new IntelligenceUnavailableException("The language model rejected the request."),
                    _ => new ModelUnavailableException("The language model service is unavailable. Try again shortly."),
                };
            }

            var root = body.RootElement;
            LogUsage(logger, stage,
                Count(root, "promptTokenCount"), Count(root, "candidatesTokenCount"), Count(root, "thoughtsTokenCount"));

            if (root.TryGetProperty("promptFeedback", out var feedback)
                && feedback.TryGetProperty("blockReason", out var blockReason))
            {
                throw new PromptRefusedException($"The language model declined to process this prompt ({blockReason.GetString()}).");
            }

            if (!root.TryGetProperty("candidates", out var candidates)
                || candidates.ValueKind != JsonValueKind.Array
                || candidates.GetArrayLength() == 0)
            {
                throw new IntelligenceUnavailableException($"The {stage} response was empty.");
            }

            var candidate = candidates[0].Clone();
            var finish = candidate.TryGetProperty("finishReason", out var f) ? f.GetString() ?? "" : "";
            if (BlockedFinishReasons.Contains(finish))
            {
                throw new PromptRefusedException($"The language model declined to process this prompt ({finish}).");
            }

            if (finish == "MAX_TOKENS")
            {
                throw new IntelligenceUnavailableException($"The {stage} response was cut off at the token limit. Try a shorter prompt.");
            }

            return candidate;
        }
    }

    private static async Task<JsonDocument> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        try
        {
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        }
        catch (JsonException)
        {
            // Proxies and load balancers can answer with HTML; treat it as an empty error body.
            return JsonDocument.Parse("{}");
        }
    }

    /// <summary>Joins the answer's text parts, skipping the model's thought summaries.</summary>
    internal static string CandidateText(JsonElement candidate)
    {
        if (!candidate.TryGetProperty("content", out var content)
            || !content.TryGetProperty("parts", out var parts)
            || parts.ValueKind != JsonValueKind.Array)
        {
            return "";
        }

        return string.Concat(parts.EnumerateArray()
            .Where(p => !(p.TryGetProperty("thought", out var t) && t.ValueKind == JsonValueKind.True))
            .Select(p => p.TryGetProperty("text", out var text) ? text.GetString() : null)
            .Where(t => t is not null));
    }

    /// <summary>Reads the web pages Google Search grounding used, without duplicates.</summary>
    internal static IEnumerable<SourceReference> GroundingSources(JsonElement candidate)
    {
        if (!candidate.TryGetProperty("groundingMetadata", out var metadata)
            || !metadata.TryGetProperty("groundingChunks", out var chunks)
            || chunks.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in chunks.EnumerateArray())
        {
            if (chunk.TryGetProperty("web", out var web)
                && web.TryGetProperty("uri", out var uri)
                && uri.GetString() is { Length: > 0 } u
                && seen.Add(u))
            {
                var title = web.TryGetProperty("title", out var t) ? t.GetString() ?? u : u;
                yield return new SourceReference { Title = title, Url = u };
            }
        }
    }

    private static string ErrorMessage(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty("error", out var error)
        && error.TryGetProperty("message", out var message)
            ? Truncate(message.GetString() ?? "", 300)
            : "";

    private static long Count(JsonElement root, string name) =>
        root.TryGetProperty("usageMetadata", out var usage) && usage.TryGetProperty(name, out var v) && v.TryGetInt64(out var n)
            ? n
            : 0;

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private static T Deserialize<T>(string json, string stage)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, WireJson)
                   ?? throw new IntelligenceUnavailableException($"The {stage} response was empty.");
        }
        catch (JsonException ex)
        {
            throw new IntelligenceUnavailableException($"The {stage} response could not be parsed.", ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Model} unavailable for {Stage} ({Reason}); trying {Next}")]
    private static partial void LogModelSwitch(ILogger logger, string model, string stage, string reason, string next);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gemini {Stage} request failed with HTTP {Status}: {Detail}")]
    private static partial void LogApiFailure(ILogger logger, string stage, int status, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "Gemini {Stage}: {InputTokens} in / {OutputTokens} out / {ThinkingTokens} thinking")]
    private static partial void LogUsage(ILogger logger, string stage, long inputTokens, long outputTokens, long thinkingTokens);
}
