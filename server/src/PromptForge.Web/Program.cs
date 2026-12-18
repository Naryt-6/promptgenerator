// PromptForge web host: serves the Blazor web UI and the REST API (/api/v1) used by the mobile app.
// Both front ends share the same services, the same Firebase sign-in and the same Firestore data,
// so a session started on one shows up on the other for the same account.

using System.Security.Claims;
using System.Threading.RateLimiting;
using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using PromptForge.Core.Persistence;
using PromptForge.Infrastructure;
using PromptForge.Web;
using PromptForge.Web.Api;
using PromptForge.Web.Auth;
using PromptForge.Web.Components;
using PromptForge.Web.Security;

var builder = WebApplication.CreateBuilder(args);

// Hosts such as Render and Cloud Run tell the app which port to listen on through PORT.
if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } port && int.TryParse(port, out var portNumber))
{
    builder.WebHost.UseUrls($"http://+:{portNumber}");
}

// Reject oversized request bodies early. The largest legitimate body is a 20,000-character prompt.
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 256 * 1024);

builder.Services.AddPromptForge(builder.Configuration);
builder.Services.Configure<BrandingOptions>(builder.Configuration.GetSection(BrandingOptions.SectionName));

var firebase = builder.Configuration.GetSection(FirebaseOptions.SectionName).Get<FirebaseOptions>() ?? new FirebaseOptions();
var useFirebaseAuth = !string.IsNullOrWhiteSpace(firebase.ProjectId);

// Safety net: the no-sign-in developer mode must never be reachable on a public server.
if (!useFirebaseAuth && !builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException(
        "Firebase:ProjectId must be configured outside Development. The no-auth developer mode is for local use only.");
}

// ---- Data protection: the key ring that encrypts sign-in cookies and antiforgery tokens ----
// It must be shared by every server instance, otherwise users get signed out at random.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("PromptForge");
if (useFirebaseAuth && firebase.UseFirestore)
{
    builder.Services.AddSingleton<FirestoreXmlRepository>();
    builder.Services.AddOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>()
        .Configure<IServiceProvider>((o, sp) => o.XmlRepository = new FirestoreXmlRepository(sp.GetRequiredService<FirestoreDb>()));
}
else if (builder.Configuration["Storage:FilePath"] is { Length: > 0 } storagePath)
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(storagePath, "..", "keys")));
}

// ---- Authentication: Firebase ID tokens for the API, an encrypted session cookie for the web UI ----
var auth = builder.Services.AddAuthentication(AuthSchemes.Smart);
auth.AddPolicyScheme(AuthSchemes.Smart, "Bearer or cookie", o =>
{
    // Mobile and other API clients send "Authorization: Bearer <Firebase ID token>"; browsers send the cookie.
    o.ForwardDefaultSelector = ctx =>
        !useFirebaseAuth ? AuthSchemes.Development
        : ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? AuthSchemes.Bearer
            : AuthSchemes.Cookie;
});
auth.AddCookie(AuthSchemes.Cookie, o =>
{
    o.LoginPath = "/login";
    // The "__Host-" prefix makes browsers refuse the cookie unless it is Secure, has no Domain and Path=/,
    // so a sibling subdomain can never set or overwrite it. It needs HTTPS, so plain-HTTP local runs use a normal name.
    o.Cookie.Name = builder.Environment.IsDevelopment() ? "pf_session" : "__Host-pf_session";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromHours(12);
    o.SlidingExpiration = true;
    // API calls get 401/403 instead of a redirect to the login page.
    o.Events.OnRedirectToLogin = ctx => RedirectOrStatus(ctx, StatusCodes.Status401Unauthorized);
    o.Events.OnRedirectToAccessDenied = ctx => RedirectOrStatus(ctx, StatusCodes.Status403Forbidden);
});
if (useFirebaseAuth)
{
    auth.AddJwtBearer(AuthSchemes.Bearer, o =>
    {
        // Google's signing keys are discovered from this authority and refreshed automatically.
        o.Authority = $"https://securetoken.google.com/{firebase.ProjectId}";
        o.MapInboundClaims = false;
        o.TokenValidationParameters = FirebaseTokenValidator.ValidationParameters(firebase.ProjectId!);
    });
}
else
{
    auth.AddScheme<AuthenticationSchemeOptions, DevelopmentAuthHandler>(AuthSchemes.Development, null);
}

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddSingleton<FirebaseTokenValidator>();

// ---- Rate limiting ----
// Model calls cost money, so they are capped per signed-in user. The anonymous endpoints
// (lint, sign-in) are capped per IP address so they cannot be used to load the server.
var perMinute = builder.Configuration.GetValue("RateLimits:ModelCallsPerMinute", 10);
var anonymousPerMinute = builder.Configuration.GetValue("RateLimits:AnonymousPerMinute", 60);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(SessionEndpoints.ModelCallsPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy(SessionEndpoints.AnonymousPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = anonymousPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// ---- API plumbing ----
builder.Services.ConfigureHttpJsonOptions(o => SessionJson.Configure(o.SerializerOptions));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<PromptForgeExceptionHandler>();
var openApiEnabled = builder.Configuration.GetValue("OpenApi:Enabled", builder.Environment.IsDevelopment());
if (openApiEnabled)
{
    builder.Services.AddOpenApi();
}

// Browsers may only call the API cross-origin from the origins listed here (for example the Flutter
// web build). Native mobile apps are not browsers and are not affected by CORS.
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(corsOrigins)
    .WithHeaders("Authorization", "Content-Type", "Accept")
    .WithMethods("GET", "POST", "DELETE")));

// Cloud Run (and most hosts) terminate TLS in front of the app and pass the original scheme and
// client address in X-Forwarded-* headers. Trusting them is only safe because the container is not
// reachable except through that front end.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

// ---- Blazor web UI ----
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseSecurityHeaders(firebase);
app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseStatusCodePages(async ctx =>
{
    // Problem responses for API status codes without a body (401, 404 for unknown routes, 429).
    if (ctx.HttpContext.Request.Path.StartsWithSegments("/api"))
    {
        await Results.Problem(statusCode: ctx.HttpContext.Response.StatusCode).ExecuteAsync(ctx.HttpContext);
    }
});
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();

if (openApiEnabled)
{
    app.MapOpenApi();
}

app.MapPromptForgeApi();

// Exchanges a Firebase ID token obtained by the browser for an HttpOnly session cookie.
// Guarded against cross-site requests (login CSRF) by the same-origin check and by requiring a
// JSON body, which a plain HTML form on another site cannot send.
app.MapPost("/auth/session", async (AuthSessionRequest request, FirebaseTokenValidator validator, HttpContext http, CancellationToken ct) =>
{
    if (!SameOrigin.IsSameOrigin(http.Request))
    {
        return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Cross-site sign-in requests are not allowed");
    }

    var identity = await validator.ValidateAsync(request.IdToken, ct);
    if (identity is null)
    {
        return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid or expired sign-in token");
    }

    await http.SignInAsync(AuthSchemes.Cookie, new ClaimsPrincipal(identity));
    return Results.NoContent();
}).AllowAnonymous().RequireRateLimiting(SessionEndpoints.AnonymousPolicy).ExcludeFromDescription();

// Sign-out is a POST from a same-origin form; the origin check stops other sites from signing users out.
app.MapPost("/auth/logout", async (HttpContext http) =>
{
    if (!SameOrigin.IsSameOrigin(http.Request))
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    await http.SignOutAsync(AuthSchemes.Cookie);
    return Results.Redirect("/login?signedOut=true");
}).ExcludeFromDescription();

app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

var runtime = app.Services.GetRequiredService<PromptForgeRuntimeInfo>();
app.Logger.LogInformation("PromptForge started. Engine: {Engine}. Store: {Store}. Firebase auth: {FirebaseAuth}.",
    runtime.Engine, runtime.Store, runtime.FirebaseAuth);

app.Run();

// Browsers get redirected to /login; API clients get a plain status code they can act on.
static Task RedirectOrStatus(RedirectContext<CookieAuthenticationOptions> ctx, int status)
{
    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        ctx.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    ctx.Response.Redirect(ctx.RedirectUri);
    return Task.CompletedTask;
}

/// <summary>Exposed for integration tests.</summary>
public partial class Program;
