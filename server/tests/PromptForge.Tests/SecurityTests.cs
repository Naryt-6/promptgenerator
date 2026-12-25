using System.Net;
using System.Net.Http.Json;
using PromptForge.Core.Domain;
using PromptForge.Core.Persistence;
using PromptForge.Infrastructure;
using PromptForge.Web.Security;

namespace PromptForge.Tests;

/// <summary>Checks the HTTP-level protections: security headers, CSRF origin checks, caching rules.</summary>
public class SecurityHeaderTests(ApiTests.Factory factory) : IClassFixture<ApiTests.Factory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Pages_SendSecurityHeaders()
    {
        var response = await _client.GetAsync("/");

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Contains("object-src 'none'", csp);
        Assert.DoesNotContain("unsafe-eval", csp);
    }

    [Fact]
    public async Task ApiResponses_AreNeverCached()
    {
        var response = await _client.GetAsync("/api/v1/health");
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task SignIn_FromAnotherSite_IsRefused()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/auth/session")
        {
            Content = JsonContent.Create(new { idToken = "x" }),
        };
        request.Headers.Add("Origin", "https://evil.example");

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task SignOut_FromAnotherSite_IsRefused()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/auth/logout");
        request.Headers.Add("Origin", "https://evil.example");

        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public void Csp_AllowsOnlyTheConfiguredFirebaseAuthDomain()
    {
        var csp = SecurityHeaders.ContentSecurityPolicy(new FirebaseOptions { ProjectId = "demo-project" });
        Assert.Contains("frame-src https://demo-project.firebaseapp.com https://accounts.google.com", csp);

        var none = SecurityHeaders.ContentSecurityPolicy(new FirebaseOptions());
        Assert.Contains("frame-src 'none'", none);
    }

    [Theory]
    [InlineData("demo-project", null, "demo-project.firebaseapp.com")]
    [InlineData("demo-project", "", "demo-project.firebaseapp.com")] // appsettings.json ships AuthDomain as ""
    [InlineData("demo-project", "  ", "demo-project.firebaseapp.com")]
    [InlineData("demo-project", "login.example.com", "login.example.com")]
    [InlineData("", "", null)]
    public void AuthDomain_FallsBackWhenEmpty(string projectId, string? authDomain, string? expected)
    {
        var options = new FirebaseOptions { ProjectId = projectId, AuthDomain = authDomain };
        Assert.Equal(expected, options.ResolvedAuthDomain);
    }
}

/// <summary>The on-disk store used for fully offline installs.</summary>
public sealed class FileSessionRepositoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pf-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static RefinementSession NewSession(string owner, string id = "") => new()
    {
        Id = id.Length > 0 ? id : Guid.NewGuid().ToString("N"),
        OwnerId = owner,
        OriginalPrompt = "Write a haiku",
        Title = "Write a haiku",
        Options = new RefinementOptions(),
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Sessions_SurviveANewRepositoryInstance()
    {
        var session = NewSession("alice");
        await new FileSessionRepository(_root).SaveAsync(session);

        var reopened = new FileSessionRepository(_root);
        Assert.NotNull(await reopened.GetAsync("alice", session.Id));
        Assert.Single(await reopened.ListAsync("alice", 10));
    }

    [Fact]
    public async Task Owners_CannotSeeEachOthersSessions()
    {
        var repo = new FileSessionRepository(_root);
        var session = NewSession("alice");
        await repo.SaveAsync(session);

        Assert.Null(await repo.GetAsync("bob", session.Id));
        Assert.Empty(await repo.ListAsync("bob", 10));
        Assert.False(await repo.DeleteAsync("bob", session.Id));
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a.json")]
    public async Task PathTraversalIds_AreRejected(string id)
    {
        var repo = new FileSessionRepository(_root);

        Assert.Null(await repo.GetAsync("alice", id));
        Assert.False(await repo.DeleteAsync("alice", id));
        await Assert.ThrowsAsync<ArgumentException>(() => repo.SaveAsync(NewSession("alice", id)));
    }

    [Fact]
    public async Task OwnerIds_WithPathCharacters_StayInsideTheRoot()
    {
        var repo = new FileSessionRepository(_root);
        await repo.SaveAsync(NewSession("../../outside"));

        Assert.All(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories),
            f => Assert.StartsWith(Path.GetFullPath(_root), Path.GetFullPath(f), StringComparison.Ordinal));
    }
}
