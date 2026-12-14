using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using PromptForge.Core.Abstractions;
using PromptForge.Core.Analysis;
using PromptForge.Core.Services;
using PromptForge.Infrastructure;
using PromptForge.Web.Auth;

namespace PromptForge.Web.Api;

/// <summary>Maps the REST API used by the mobile app and other clients.</summary>
public static class SessionEndpoints
{
    /// <summary>Rate-limit policy for endpoints that call the model (per signed-in user).</summary>
    public const string ModelCallsPolicy = "model-calls";

    /// <summary>Rate-limit policy for anonymous endpoints (per client IP address).</summary>
    public const string AnonymousPolicy = "anonymous";

    /// <summary>Maps every /api/v1 route.</summary>
    public static IEndpointRouteBuilder MapPromptForgeApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").WithTags("PromptForge");

        api.MapGet("/health", (PromptForgeRuntimeInfo info) =>
                TypedResults.Ok(new { status = "ok", engine = info.Engine, store = info.Store, firebaseAuth = info.FirebaseAuth }))
            .WithSummary("Liveness check and the engine/store in use.")
            .AllowAnonymous();

        api.MapPost("/lint", (LintRequest request) =>
            {
                var prompt = request.Prompt ?? "";
                var findings = PromptLinter.Lint(prompt.Length > PromptLinter.MaxPromptLength ? prompt[..PromptLinter.MaxPromptLength] : prompt);
                return TypedResults.Ok(new LintResponse(findings, PromptLinter.ClarityScore(findings), PromptLinter.WordCount(prompt)));
            })
            .WithSummary("Instant rule-based checks. No model call.")
            .AllowAnonymous()
            .RequireRateLimiting(AnonymousPolicy);

        var sessions = api.MapGroup("/sessions").RequireAuthorization();

        sessions.MapGet("/", async (ClaimsPrincipal user, RefinementService service, CancellationToken ct, int? limit) =>
                TypedResults.Ok(await service.ListAsync(user.GetUserId(), limit ?? 50, ct)))
            .WithSummary("Lists the caller's sessions, most recent first.")
            .Produces<IReadOnlyList<SessionSummary>>();

        sessions.MapPost("/", async Task<Created<SessionView>> (
                CreateSessionRequest request, ClaimsPrincipal user, RefinementService service, CancellationToken ct) =>
            {
                var session = await service.StartAsync(user.GetUserId(), request.Prompt, request.Options, ct);
                return TypedResults.Created($"/api/v1/sessions/{session.Id}", SessionView.From(session));
            })
            .WithSummary("Starts a session: lints and analyses the prompt and returns clarifying questions.")
            .RequireRateLimiting(ModelCallsPolicy);

        sessions.MapGet("/{id}", async (string id, ClaimsPrincipal user, RefinementService service, CancellationToken ct) =>
                TypedResults.Ok(SessionView.From(await service.GetAsync(user.GetUserId(), id, ct))))
            .WithSummary("Gets one session.");

        sessions.MapPost("/{id}/answers", async (
                string id, SubmitAnswersRequest request, ClaimsPrincipal user, RefinementService service, CancellationToken ct) =>
                TypedResults.Ok(SessionView.From(await service.SubmitAnswersAsync(
                    user.GetUserId(), id, request.Answers ?? [], request.AllowExternalSources, ct))))
            .WithSummary("Answers the current round's questions and re-analyses the prompt.")
            .RequireRateLimiting(ModelCallsPolicy);

        sessions.MapPost("/{id}/rewrite", async (
                string id, RewriteRequest? request, ClaimsPrincipal user, RefinementService service, CancellationToken ct) =>
                TypedResults.Ok(SessionView.From(await service.RewriteAsync(user.GetUserId(), id, request ?? new RewriteRequest(), ct))))
            .WithSummary("Generates the rewritten prompt, variants, rationale, assumptions and suggestions.")
            .RequireRateLimiting(ModelCallsPolicy);

        sessions.MapDelete("/{id}", async (string id, ClaimsPrincipal user, RefinementService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(user.GetUserId(), id, ct);
                return TypedResults.NoContent();
            })
            .WithSummary("Deletes a session.");

        return app;
    }
}
