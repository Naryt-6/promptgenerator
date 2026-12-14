using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using PromptForge.Infrastructure;

namespace PromptForge.Web.Auth;

/// <summary>Names of the authentication schemes the host registers.</summary>
public static class AuthSchemes
{
    /// <summary>Picks bearer tokens for API clients and the session cookie for the web UI.</summary>
    public const string Smart = "Smart";
    /// <summary>Firebase ID token in an Authorization header (mobile app and other API clients).</summary>
    public const string Bearer = JwtBearerDefaults.AuthenticationScheme;
    /// <summary>Encrypted HttpOnly cookie issued after web sign-in.</summary>
    public const string Cookie = CookieAuthenticationDefaults.AuthenticationScheme;
    /// <summary>Local development only: everyone is one fixed user.</summary>
    public const string Development = "Development";
}

/// <summary>Helpers for reading the signed-in user.</summary>
public static class ClaimsPrincipalExtensions
{
    /// <summary>The Firebase uid (the token's subject). Every session is scoped to it.</summary>
    public static string GetUserId(this ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? user.FindFirstValue("sub")
        ?? user.FindFirstValue("user_id")
        ?? throw new InvalidOperationException("The authenticated user has no id claim.");

    /// <summary>Name to show in the header: display name, then email, then "Guest".</summary>
    public static string DisplayName(this ClaimsPrincipal user) =>
        user.FindFirstValue("name") ?? user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email") ?? "Guest";
}

/// <summary>
/// Validates Firebase ID tokens against Google's published signing keys. Used by the web login
/// endpoint to exchange an ID token (obtained in the browser) for a session cookie.
/// </summary>
public sealed class FirebaseTokenValidator
{
    private readonly ConfigurationManager<OpenIdConnectConfiguration>? _configuration;
    private readonly string? _projectId;
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };

    /// <summary>How recent the sign-in behind a token must be for it to be exchanged for a cookie.</summary>
    public static readonly TimeSpan MaxSignInAge = TimeSpan.FromMinutes(5);

    /// <summary>Creates the validator; Google's signing keys are fetched and cached on first use.</summary>
    public FirebaseTokenValidator(IOptions<FirebaseOptions> options)
    {
        _projectId = options.Value.ProjectId;
        if (!string.IsNullOrWhiteSpace(_projectId))
        {
            _configuration = new ConfigurationManager<OpenIdConnectConfiguration>(
                $"https://securetoken.google.com/{_projectId}/.well-known/openid-configuration",
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever { RequireHttps = true });
        }
    }

    /// <summary>Token checks shared by the bearer scheme and the web sign-in endpoint.</summary>
    public static TokenValidationParameters ValidationParameters(string projectId) => new()
    {
        ValidIssuer = $"https://securetoken.google.com/{projectId}",
        ValidAudience = projectId,
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        NameClaimType = "name",
        ClockSkew = TimeSpan.FromMinutes(2),
    };

    /// <summary>Validates an ID token (signature, issuer, audience, expiry and a sign-in within the last five minutes) and returns the cookie identity, or null.</summary>
    public async Task<ClaimsIdentity?> ValidateAsync(string idToken, CancellationToken ct)
    {
        if (_configuration is null || _projectId is null || string.IsNullOrWhiteSpace(idToken))
        {
            return null;
        }

        var config = await _configuration.GetConfigurationAsync(ct);
        var parameters = ValidationParameters(_projectId);
        parameters.IssuerSigningKeys = config.SigningKeys;

        var result = await _handler.ValidateTokenAsync(idToken, parameters);
        if (!result.IsValid)
        {
            return null;
        }

        var sub = result.ClaimsIdentity.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(sub))
        {
            return null;
        }

        // Only accept tokens from a sign-in that just happened. A stolen ID token that is
        // still within its one-hour lifetime cannot then be swapped for a fresh 12-hour cookie.
        if (!long.TryParse(result.ClaimsIdentity.FindFirst("auth_time")?.Value, out var authTime)
            || DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(authTime) > MaxSignInAge)
        {
            return null;
        }

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, sub) };
        foreach (var type in new[] { "email", "name" })
        {
            if (result.ClaimsIdentity.FindFirst(type)?.Value is { Length: > 0 } value)
            {
                claims.Add(new Claim(type, value));
            }
        }

        return new ClaimsIdentity(claims, AuthSchemes.Cookie, "name", ClaimTypes.Role);
    }
}

/// <summary>
/// Local development only (no Firebase project configured): every request is signed in as one
/// fixed user so the app can be run without any cloud setup. Never registered in production.
/// </summary>
public sealed class DevelopmentAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>The single user id used in developer mode.</summary>
    public const string UserId = "local-dev-user";

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, UserId), new Claim("name", "Local developer")],
            AuthSchemes.Development, "name", ClaimTypes.Role);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
