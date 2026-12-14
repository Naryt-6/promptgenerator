using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PromptForge.Tests;

/// <summary>
/// End-to-end API tests against the real host, running in development mode with the
/// offline engine and in-memory store (no external services).
/// </summary>
public class ApiTests(ApiTests.Factory factory) : IClassFixture<ApiTests.Factory>
{
    public sealed class Factory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Gemini:ApiKey", "");
            builder.UseSetting("GEMINI_API_KEY", "");
            builder.UseSetting("Firebase:ProjectId", "");
            builder.UseSetting("Storage:FilePath", "");
        }
    }

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Health_ReportsOfflineEngine()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>("/api/v1/health");
        Assert.Equal("offline-heuristic", body.GetProperty("engine").GetString());
        Assert.Equal("in-memory", body.GetProperty("store").GetString());
    }

    [Fact]
    public async Task Lint_ReturnsFindings()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/lint", new { prompt = "Write some stuff" });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(body.GetProperty("findings").GetArrayLength() > 0);
        Assert.Equal(3, body.GetProperty("wordCount").GetInt32());
    }

    [Fact]
    public async Task FullWorkflow_ClarifyThenRewrite()
    {
        var created = await _client.PostAsJsonAsync("/api/v1/sessions", new
        {
            prompt = "Write about our new app",
            options = new { strictMode = false, targetModality = "text" },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var session = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = session.GetProperty("id").GetString()!;

        Assert.Equal("awaitingClarification", session.GetProperty("status").GetString());
        Assert.False(session.GetProperty("actions").GetProperty("canRewrite").GetBoolean());

        // Rewriting now is refused with a problem response listing what is unresolved.
        var early = await _client.PostAsJsonAsync($"/api/v1/sessions/{id}/rewrite", new { });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        var problem = await early.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("clarification_required", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("unresolved").GetArrayLength() > 0);

        var answers = session.GetProperty("openQuestions").EnumerateArray()
            .Select(q => new { questionId = q.GetProperty("id").GetString(), answer = "Developers; a 200-word Markdown post; must mention offline mode; success = clear call to action." })
            .ToList();
        var answered = await _client.PostAsJsonAsync($"/api/v1/sessions/{id}/answers", new { answers });
        Assert.Equal(HttpStatusCode.OK, answered.StatusCode);
        session = await answered.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("readyToRewrite", session.GetProperty("status").GetString());

        var rewritten = await _client.PostAsJsonAsync($"/api/v1/sessions/{id}/rewrite", new { });
        Assert.Equal(HttpStatusCode.OK, rewritten.StatusCode);
        session = await rewritten.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("completed", session.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(session.GetProperty("rewrite").GetProperty("rewrittenPrompt").GetString()));

        var list = await _client.GetFromJsonAsync<JsonElement>("/api/v1/sessions");
        Assert.Contains(list.EnumerateArray(), s => s.GetProperty("id").GetString() == id);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/v1/sessions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/v1/sessions/{id}")).StatusCode);
    }

    [Fact]
    public async Task EmptyPrompt_IsBadRequest()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/sessions", new { prompt = "" });
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task OpenApiDocument_IsPublished()
    {
        var response = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("/api/v1/sessions", await response.Content.ReadAsStringAsync());
    }
}
