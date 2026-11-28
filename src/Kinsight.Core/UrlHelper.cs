namespace Kinsight.Core;

public static class UrlHelper
{
    /// <summary>
    /// Browsers often show the address bar without the scheme ("youtube.com/watch?v=...").
    /// Returns a full URL, or null if the text is not a web address (e.g. the user is mid-search).
    /// </summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = raw.Trim();
        if (text.Contains(' ')) return null;

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            if (!text.Contains('.') && !text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)) return null;
            text = "https://" + text;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri) ? uri.ToString() : null;
    }

    /// <summary>"https://www.youtube.com/watch?v=1" → "youtube.com". Browser-internal pages keep their scheme ("chrome://settings" → "chrome").</summary>
    public static string? Domain(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https")) return uri.Scheme;
        var host = uri.Host.ToLowerInvariant();
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }
}
