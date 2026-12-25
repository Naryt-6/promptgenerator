using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Domain;
using PromptForge.Core.Offline;
using PromptForge.Infrastructure.Gemini;
using PromptForge.Infrastructure.Intelligence;

namespace PromptForge.Tests;

/// <summary>Answers every request with a scripted response and records what was sent.</summary>
internal sealed class FakeGemini : HttpMessageHandler, IHttpClientFactory
{
    private readonly Queue<Func<HttpResponseMessage>> _responses = new();

    public List<(HttpRequestMessage Request, JsonElement Body)> Requests { get; } = [];

    public FakeGemini Reply(HttpStatusCode status, string json)
    {
        _responses.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        return this;
    }

    public FakeGemini Throw(Exception ex)
    {
        _responses.Enqueue(() => throw ex);
        return this;
    }

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement.Clone();
        Requests.Add((request, body));
        return _responses.Dequeue()();
    }

    public static string Candidate(string text, string finish = "STOP") => JsonSerializer.Serialize(new
    {
        candidates = new[] { new { content = new { role = "model", parts = new object[] { new { text = "thinking...", thought = true }, new { text } } }, finishReason = finish } },
        usageMetadata = new { promptTokenCount = 10, candidatesTokenCount = 20, thoughtsTokenCount = 5 },
    });
}

public class GeminiEngineTests
{
    private const string AnalysisJson = """
        {"title":"Email","intent_summary":"A marketing email.","detected_modality":"text",
         "dimensions":[{"dimension":"objective","status":"clear","note":"Stated."}],
         "issues":[{"category":"ambiguity","severity":"medium","description":"Tone unclear.","excerpt":""}],
         "questions":[{"question":"Which feature should lead?","rationale":"Sets the hook.","suggested_answers":["Short workouts","Kid-friendly"],"required":true,"dimension":"constraints"}],
         "confidence":60,"requires_external_information":false,"external_information_reason":"",
         "proposed_assumptions":[],"unresolvable":[]}
        """;

    private const string RewriteJson = """
        {"rewritten_prompt":"You are a copywriter...","variants":[],"rationale":"Clearer.","assumptions":[],
         "suggestions":[{"category":"other","suggestion":"Add an example."}],"unresolved_items":[]}
        """;

    private static readonly AnalysisContext Analysis = new("Write a marketing email.", new RefinementOptions(), [], [], 1);

    private static GeminiPromptIntelligence Engine(FakeGemini fake, Action<GeminiOptions>? configure = null)
    {
        var options = new GeminiOptions { ApiKey = "test-key", Model = "gemini-test", FallbackModels = [] };
        configure?.Invoke(options);
        return new GeminiPromptIntelligence(fake, Options.Create(options), NullLogger<GeminiPromptIntelligence>.Instance);
    }

    private static RewriteContext RewriteContextFor(PromptAnalysis analysis) =>
        new("Write a marketing email.", new RefinementOptions(), analysis, [], [], [], null, false);

    [Fact]
    public async Task Analysis_SendsSchemaAndKeyInHeader_AndParsesResult()
    {
        var fake = new FakeGemini().Reply(HttpStatusCode.OK, FakeGemini.Candidate(AnalysisJson));

        var analysis = await Engine(fake).AnalyzeAsync(Analysis);

        Assert.Equal("Which feature should lead?", analysis.Questions.Single().Question);
        Assert.Null(analysis.Issues.Single().Excerpt);
        Assert.Null(analysis.ExternalInformationReason);

        var (request, body) = fake.Requests.Single();
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-test:generateContent", request.RequestUri!.ToString());
        Assert.Equal("test-key", request.Headers.GetValues("x-goog-api-key").Single());
        Assert.DoesNotContain("key=", request.RequestUri.Query, StringComparison.Ordinal);

        var config = body.GetProperty("generationConfig");
        Assert.Equal("application/json", config.GetProperty("responseMimeType").GetString());
        Assert.Equal("object", config.GetProperty("responseJsonSchema").GetProperty("type").GetString());
        Assert.Equal("MEDIUM", config.GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString());
        Assert.Contains("analysis stage of PromptForge",
            body.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Contains("<prompt_under_review>",
            body.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Rewrite_RecordsModelAsEngine()
    {
        var fake = new FakeGemini().Reply(HttpStatusCode.OK, FakeGemini.Candidate(RewriteJson));

        var rewrite = await Engine(fake).RewriteAsync(RewriteContextFor(Analyses.Confident()));

        Assert.Equal("You are a copywriter...", rewrite.RewrittenPrompt);
        Assert.Equal("gemini-test", rewrite.Engine);
        Assert.Equal("HIGH", fake.Requests.Single().Body.GetProperty("generationConfig")
            .GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "free Gemini allowance")]
    [InlineData(HttpStatusCode.Forbidden, "key was rejected")]
    [InlineData(HttpStatusCode.NotFound, "was not found")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "unavailable")]
    public async Task HttpErrors_BecomeUnavailable(HttpStatusCode status, string message)
    {
        var fake = new FakeGemini().Reply(status, """{"error":{"code":429,"message":"Quota exceeded","status":"RESOURCE_EXHAUSTED"}}""");

        var ex = await Assert.ThrowsAsync<IntelligenceUnavailableException>(() => Engine(fake).AnalyzeAsync(Analysis));
        Assert.Contains(message, ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task BusyModel_SwitchesToNextModel_AndRecordsWhichAnswered(HttpStatusCode status)
    {
        var fake = new FakeGemini()
            .Reply(status, """{"error":{"message":"This model is currently experiencing high demand."}}""")
            .Reply(HttpStatusCode.OK, FakeGemini.Candidate(RewriteJson));

        var rewrite = await Engine(fake, o => o.FallbackModels = ["gemini-backup"])
            .RewriteAsync(RewriteContextFor(Analyses.Confident()));

        Assert.Equal("gemini-backup", rewrite.Engine);
        Assert.Equal(2, fake.Requests.Count);
        Assert.EndsWith("/models/gemini-test:generateContent", fake.Requests[0].Request.RequestUri!.AbsolutePath);
        Assert.EndsWith("/models/gemini-backup:generateContent", fake.Requests[1].Request.RequestUri!.AbsolutePath);
        // Both attempts carry the full request.
        Assert.Equal(fake.Requests[0].Body.GetRawText(), fake.Requests[1].Body.GetRawText());
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task KeyOrRequestErrors_DoNotTryOtherModels(HttpStatusCode status)
    {
        var fake = new FakeGemini().Reply(status, "{}");

        await Assert.ThrowsAsync<IntelligenceUnavailableException>(() =>
            Engine(fake, o => o.FallbackModels = ["gemini-backup"]).AnalyzeAsync(Analysis));
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task AllModelsBusy_BecomesUnavailable()
    {
        var fake = new FakeGemini()
            .Reply(HttpStatusCode.ServiceUnavailable, "{}")
            .Reply(HttpStatusCode.ServiceUnavailable, "{}");

        await Assert.ThrowsAsync<IntelligenceUnavailableException>(() =>
            Engine(fake, o => o.FallbackModels = ["gemini-backup"]).AnalyzeAsync(Analysis));
        Assert.Equal(2, fake.Requests.Count);
    }

    [Fact]
    public void ModelList_SkipsBlanksAndRepeats_AndDefaultsToAFreeBackup()
    {
        Assert.Equal(["gemini-4-hydrogen", "gemini-helium"], new GeminiOptions().FallbackModels.Prepend(new GeminiOptions().Model));
        var engine = Engine(new FakeGemini(), o => o.FallbackModels = ["", "gemini-test", " gemini-b ", "gemini-b"]);
        Assert.Equal(["gemini-test", "gemini-b"], engine.ModelsToTry());
    }

    [Fact]
    public async Task NetworkFailure_BecomesUnavailable()
    {
        var fake = new FakeGemini().Throw(new HttpRequestException("no route"));
        await Assert.ThrowsAsync<IntelligenceUnavailableException>(() => Engine(fake).AnalyzeAsync(Analysis));
    }

    [Fact]
    public async Task NonJsonErrorBody_IsHandled()
    {
        var fake = new FakeGemini().Reply(HttpStatusCode.BadGateway, "<html>bad gateway</html>");
        await Assert.ThrowsAsync<IntelligenceUnavailableException>(() => Engine(fake).AnalyzeAsync(Analysis));
    }

    [Fact]
    public async Task BlockedPrompt_IsRefused()
    {
        var fake = new FakeGemini().Reply(HttpStatusCode.OK, """{"promptFeedback":{"blockReason":"SAFETY"}}""");
        var ex = await Assert.ThrowsAsync<PromptRefusedException>(() => Engine(fake).AnalyzeAsync(Analysis));
        Assert.Contains("SAFETY", ex.Message);
    }

    [Fact]
    public async Task SafetyFinish_IsRefused()
    {
        var fake = new FakeGemini().Reply(HttpStatusCode.OK, FakeGemini.Candidate("", "PROHIBITED_CONTENT"));
        await Assert.ThrowsAsync<PromptRefusedException>(() => Engine(fake).AnalyzeAsync(Analysis));
    }

    [Fact]
    public async Task TruncatedOrInvalidOutput_BecomesUnavailable()
    {
        var cut = new FakeGemini().Reply(HttpStatusCode.OK, FakeGemini.Candidate("{\"title\":", "MAX_TOKENS"));
        await Assert.ThrowsAsync<IntelligenceUnavailableException>(() => Engine(cut).AnalyzeAsync(Analysis));

        var invalid = new FakeGemini().Reply(HttpStatusCode.OK, FakeGemini.Candidate("not json"));
        await Assert.ThrowsAsync<IntelligenceUnavailableException>(() => Engine(invalid).AnalyzeAsync(Analysis));
    }

    [Fact]
    public async Task Research_IsOffByDefault_AndSendsNothing()
    {
        var fake = new FakeGemini();
        var ctx = new ResearchContext("What is new in .NET?", Analyses.Confident(), []);

        var brief = await Engine(fake).ResearchAsync(ctx);

        Assert.Contains("turned off", brief.Summary);
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task Research_WhenEnabled_UsesGoogleSearchAndReadsSources()
    {
        var response = """
            {"candidates":[{"content":{"parts":[{"text":"- .NET 10 is the current LTS."}]},"finishReason":"STOP",
              "groundingMetadata":{"groundingChunks":[
                {"web":{"uri":"https://example.com/a","title":"Docs"}},
                {"web":{"uri":"https://example.com/a","title":"Dup"}},
                {"web":{"uri":"https://example.com/b"}}]}}]}
            """;
        var fake = new FakeGemini().Reply(HttpStatusCode.OK, response);

        var brief = await Engine(fake, o => o.EnableResearch = true)
            .ResearchAsync(new ResearchContext("What is new in .NET?", Analyses.Confident(), []));

        Assert.Equal("- .NET 10 is the current LTS.", brief.Summary);
        Assert.Equal(["Docs", "https://example.com/b"], brief.Sources.Select(s => s.Title));
        Assert.True(fake.Requests.Single().Body.GetProperty("tools")[0].TryGetProperty("google_search", out _));
    }

    [Fact]
    public void CandidateText_SkipsThoughtParts()
    {
        var candidate = JsonDocument.Parse(FakeGemini.Candidate("answer")).RootElement.GetProperty("candidates")[0];
        Assert.Equal("answer", GeminiPromptIntelligence.CandidateText(candidate));
    }
}

public class FallbackTests
{
    private static FallbackPromptIntelligence Fallback(FakeGemini fake) => new(
        new GeminiPromptIntelligence(fake, Options.Create(new GeminiOptions { ApiKey = "k", Model = "gemini-test", FallbackModels = [] }),
            NullLogger<GeminiPromptIntelligence>.Instance),
        new OfflinePromptIntelligence(),
        NullLogger<FallbackPromptIntelligence>.Instance);

    [Fact]
    public async Task Unavailable_FallsBackToRuleBased_AndSaysSo()
    {
        var fake = new FakeGemini()
            .Reply(HttpStatusCode.TooManyRequests, "{}")
            .Reply(HttpStatusCode.TooManyRequests, "{}");
        var engine = Fallback(fake);

        var analysis = await engine.AnalyzeAsync(new AnalysisContext("Write about our new app", new RefinementOptions(), [], [], 1));
        Assert.NotEmpty(analysis.Questions);

        var rewrite = await engine.RewriteAsync(new RewriteContext(
            "Write about our new app", new RefinementOptions(), analysis, [], [], [], null, false));
        Assert.Equal("offline-heuristic" + FallbackPromptIntelligence.FallbackSuffix, rewrite.Engine);
        // The tip says why the rule-based engine answered, not that a key is missing.
        Assert.Contains(rewrite.Suggestions, s => s.Suggestion == FallbackPromptIntelligence.FallbackNote);
        Assert.DoesNotContain(rewrite.Suggestions, s => s.Suggestion.Contains("Configure a Gemini API key"));
    }

    [Fact]
    public async Task Refusal_IsNotHiddenByFallback()
    {
        var fake = new FakeGemini().Reply(HttpStatusCode.OK, """{"promptFeedback":{"blockReason":"SAFETY"}}""");
        await Assert.ThrowsAsync<PromptRefusedException>(() =>
            Fallback(fake).AnalyzeAsync(new AnalysisContext("x y z", new RefinementOptions(), [], [], 1)));
    }
}

/// <summary>
/// The whole server with a Gemini key whose endpoint cannot be reached: every call must still succeed,
/// answered by the rule-based engine.
/// </summary>
public class GeminiUnreachableApiTests(GeminiUnreachableApiTests.Factory factory) : IClassFixture<GeminiUnreachableApiTests.Factory>
{
    public sealed class Factory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Gemini:ApiKey", "test-key");
            // Port 9 (discard) on localhost: connections are refused immediately.
            builder.UseSetting("Gemini:Endpoint", "http://127.0.0.1:9/v1beta/");
            builder.UseSetting("Gemini:Model", "gemini-test");
            builder.UseSetting("Firebase:ProjectId", "");
            builder.UseSetting("Storage:FilePath", "");
        }
    }

    [Fact]
    public async Task FullWorkflow_CompletesOnRuleBasedEngine()
    {
        var client = factory.CreateClient();
        var health = await client.GetFromJsonAsync<JsonElement>("/api/v1/health");
        Assert.Equal("gemini-test", health.GetProperty("engine").GetString());

        var created = await client.PostAsJsonAsync("/api/v1/sessions", new { prompt = "Write about our new app" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var session = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = session.GetProperty("id").GetString();

        var rewrite = await client.PostAsJsonAsync($"/api/v1/sessions/{id}/rewrite", new { force = true, acceptAssumptions = true });
        Assert.Equal(HttpStatusCode.OK, rewrite.StatusCode);
        var done = await rewrite.Content.ReadFromJsonAsync<JsonElement>();
        Assert.StartsWith("offline-heuristic", done.GetProperty("rewrite").GetProperty("engine").GetString());
    }
}
