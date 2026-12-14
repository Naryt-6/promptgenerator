namespace PromptForge.Web.Security;

/// <summary>Checks that a state-changing browser request came from a page on this site.</summary>
public static class SameOrigin
{
    /// <summary>
    /// True when the request's <c>Origin</c> header (or, failing that, <c>Referer</c>) matches the
    /// host the request was sent to. Browsers always send <c>Origin</c> on cross-site POSTs, so a
    /// request from another site is refused. Requests with neither header (non-browser clients)
    /// are allowed, because the CSRF threat only exists for browsers carrying cookies.
    /// </summary>
    public static bool IsSameOrigin(HttpRequest request)
    {
        var source = request.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(source))
        {
            source = request.Headers.Referer.ToString();
        }

        if (string.IsNullOrEmpty(source))
        {
            return true;
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }
}
