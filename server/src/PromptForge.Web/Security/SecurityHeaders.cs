using PromptForge.Infrastructure;

namespace PromptForge.Web.Security;

/// <summary>
/// Adds browser security headers to every response: a Content Security Policy, clickjacking and
/// MIME-sniffing protection, a strict referrer policy and a locked-down permissions policy.
/// </summary>
/// <remarks>
/// The CSP only allows scripts from this origin plus the two Google hosts the Firebase sign-in SDK
/// is loaded from, and only allows network calls to this origin plus the Firebase Auth endpoints.
/// Inline scripts are not allowed at all. Inline <em>styles</em> are, because Blazor writes
/// <c>style</c> attributes (for example the confidence meter); that is a much smaller risk than
/// inline script.
/// </remarks>
public static class SecurityHeaders
{
    /// <summary>Builds the Content-Security-Policy value for the configured Firebase project.</summary>
    public static string ContentSecurityPolicy(FirebaseOptions firebase)
    {
        var authDomain = string.IsNullOrWhiteSpace(firebase.AuthDomain)
            ? string.IsNullOrWhiteSpace(firebase.ProjectId) ? null : $"{firebase.ProjectId}.firebaseapp.com"
            : firebase.AuthDomain;

        var frames = authDomain is null ? "'none'" : $"https://{authDomain} https://accounts.google.com";

        return string.Join("; ",
            "default-src 'self'",
            "script-src 'self' https://www.gstatic.com https://apis.google.com",
            "style-src 'self' 'unsafe-inline'",
            "img-src 'self' data:",
            "font-src 'self'",
            // 'self' covers the Blazor SignalR connection (wss to this origin) in current browsers.
            "connect-src 'self' https://identitytoolkit.googleapis.com https://securetoken.googleapis.com https://www.googleapis.com",
            $"frame-src {frames}",
            "frame-ancestors 'none'",
            "object-src 'none'",
            "base-uri 'self'",
            "form-action 'self'");
    }

    /// <summary>Registers the middleware. Call early in the pipeline so error pages get the headers too.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app, FirebaseOptions firebase)
    {
        var csp = ContentSecurityPolicy(firebase);
        return app.Use((context, next) =>
        {
            // Applied when the response starts, so these values replace (rather than duplicate)
            // headers that later middleware sets, such as antiforgery's X-Frame-Options: SAMEORIGIN.
            context.Response.OnStarting(() => { Apply(context, csp); return Task.CompletedTask; });
            return next(context);
        });
    }

    private static void Apply(HttpContext context, string csp)
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = csp;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
        // same-origin-allow-popups keeps the Google sign-in popup working.
        headers["Cross-Origin-Opener-Policy"] = "same-origin-allow-popups";

        // Signed-in pages and API responses hold private prompts: never let a shared cache keep them.
        if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/auth"))
        {
            headers.CacheControl = "no-store";
        }
    }
}
