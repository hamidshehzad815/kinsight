using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Kinsight.Service;

/// <summary>
/// Icons for the dashboard.
///  - "app:&lt;process&gt;"  : the program's own icon, sent by the tracker from the .exe.
///  - "site:&lt;domain&gt;"  : the website's icon, downloaded once from the website itself (no third-party service).
/// </summary>
internal sealed partial class IconService(Database db, ConfigStore config, ILogger<IconService> log)
{
    private const int MaxImageBytes = 512 * 1024;
    private static readonly TimeSpan RetryMissingAfter = TimeSpan.FromDays(3);
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromDays(30);

    private static readonly HttpClient Http = CreateClient();
    private readonly ConcurrentDictionary<string, Task> _inflight = new();

    public Dictionary<string, string?> Get(IReadOnlyList<string> requested)
    {
        var keys = requested.Where(k => k.StartsWith("app:", StringComparison.Ordinal) || k.StartsWith("site:", StringComparison.Ordinal))
            .Select(k => k.ToLowerInvariant()).Distinct().Take(80).ToList();
        var stored = db.GetIcons(keys);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var fetch = new List<string>();
        if (config.Current.FetchSiteIcons)
        {
            foreach (var key in keys.Where(k => k.StartsWith("site:", StringComparison.Ordinal)))
            {
                if (!stored.TryGetValue(key, out var row) ||
                    (row.Data is null && now - row.Updated > RetryMissingAfter.TotalMilliseconds) ||
                    now - row.Updated > RefreshAfter.TotalMilliseconds)
                {
                    fetch.Add(key);
                }
            }
        }

        if (fetch.Count > 0)
        {
            var tasks = fetch.Take(40).Select(key => _inflight.GetOrAdd(key, k =>
                FetchSiteAsync(k).ContinueWith(_ => _inflight.TryRemove(k, out var _), TaskScheduler.Default))).ToArray();
            Task.WaitAll(tasks, TimeSpan.FromSeconds(10));
            stored = db.GetIcons(keys);
        }

        var result = new Dictionary<string, string?>();
        foreach (var key in keys)
        {
            result[key] = stored.TryGetValue(key, out var row) && row.Data is { Length: > 0 } data
                ? $"data:{row.Mime};base64,{Convert.ToBase64String(data)}"
                : null;
        }
        return result;
    }

    /// <summary>Stores an app icon sent by the tracker (PNG only).</summary>
    public bool SaveAppIcon(string? process, string? base64)
    {
        if (process is null || base64 is null || !ProcessName().IsMatch(process)) return false;
        byte[] png;
        try
        {
            png = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return false;
        }
        if (png.Length is < 8 or > 256 * 1024 || DetectMime(png) != "image/png") return false;

        var key = "app:" + process.ToLowerInvariant();
        var existing = db.GetIcons([key]);
        if (existing.TryGetValue(key, out var row) && row.Data is not null &&
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - row.Updated < TimeSpan.FromDays(7).TotalMilliseconds)
        {
            return true;
        }
        db.SaveIcon(key, "image/png", png);
        return true;
    }

    // ------------------------------------------------------------------ website icons

    private async Task FetchSiteAsync(string key)
    {
        var domain = key["site:".Length..];
        byte[]? data = null;
        string? mime = null;
        try
        {
            if (IsPublicDomain(domain))
            {
                foreach (var candidate in await CandidatesAsync(domain).ConfigureAwait(false))
                {
                    (data, mime) = await DownloadImageAsync(candidate).ConfigureAwait(false);
                    if (data is not null) break;
                }
            }
        }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Icon lookup failed for {Domain}", domain);
        }
        db.SaveIcon(key, mime, data);
    }

    /// <summary>Icon URLs declared by the site's home page (largest first), then /favicon.ico.</summary>
    private static async Task<List<Uri>> CandidatesAsync(string domain)
    {
        var home = new Uri($"https://{domain}/");
        var list = new List<(Uri Url, int Score)>();
        try
        {
            using var response = await Http.GetAsync(home, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType?.Contains("html") == true)
            {
                var html = await ReadLimitedStringAsync(response, 400 * 1024).ConfigureAwait(false);
                var baseUri = response.RequestMessage?.RequestUri ?? home;
                foreach (Match link in LinkTag().Matches(html))
                {
                    var tag = link.Value;
                    var rel = Attr(tag, "rel")?.ToLowerInvariant() ?? "";
                    // "mask-icon" is Safari's single-colour pinned-tab outline, not a real icon.
                    if (!rel.Contains("icon") || rel.Contains("mask")) continue;
                    var href = Attr(tag, "href");
                    if (string.IsNullOrWhiteSpace(href) || href.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!Uri.TryCreate(baseUri, WebUtility.HtmlDecode(href), out var url) || url.Scheme is not ("https" or "http")) continue;
                    list.Add((url, Score(rel, Attr(tag, "sizes"), url.AbsolutePath)));
                }
                home = new Uri(baseUri.GetLeftPart(UriPartial.Authority) + "/");
            }
        }
        catch
        {
            // fall back to /favicon.ico
        }

        var result = list.OrderByDescending(x => x.Score).Select(x => x.Url).Distinct().Take(3).ToList();
        result.Add(new Uri(home, "/favicon.ico"));
        return result;
    }

    private static int Score(string rel, string? sizes, string path)
    {
        // Prefer crisp icons around 64-192px; svg scales perfectly.
        if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return 900;
        var size = 16;
        if (sizes is not null)
        {
            var m = Regex.Match(sizes, @"(\d+)x\d+");
            if (m.Success) size = int.Parse(m.Groups[1].Value);
        }
        else if (rel.Contains("apple-touch-icon")) size = 180;
        return size >= 48 && size <= 256 ? 500 + size : size;
    }

    private static async Task<(byte[]? Data, string? Mime)> DownloadImageAsync(Uri url)
    {
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return (null, null);
            var bytes = await ReadLimitedBytesAsync(response, MaxImageBytes).ConfigureAwait(false);
            if (bytes is null || bytes.Length < 16) return (null, null);
            var mime = DetectMime(bytes);
            return mime is null ? (null, null) : (bytes, mime);
        }
        catch
        {
            return (null, null);
        }
    }

    private static string? DetectMime(byte[] b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b.Length >= 4 && b[0] == 0 && b[1] == 0 && b[2] == 1 && b[3] == 0) return "image/x-icon";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 6 && b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F') return "image/gif";
        if (b.Length >= 12 && Encoding.ASCII.GetString(b, 0, 4) == "RIFF" && Encoding.ASCII.GetString(b, 8, 4) == "WEBP") return "image/webp";
        var head = Encoding.UTF8.GetString(b, 0, Math.Min(b.Length, 1024));
        if (head.Contains("<svg", StringComparison.OrdinalIgnoreCase)) return "image/svg+xml";
        return null;
    }

    private static async Task<byte[]?> ReadLimitedBytesAsync(HttpResponseMessage response, int max)
    {
        if (response.Content.Headers.ContentLength > max) return null;
        await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            ms.Write(buffer, 0, read);
            if (ms.Length > max) return null;
        }
        return ms.ToArray();
    }

    private static async Task<string> ReadLimitedStringAsync(HttpResponseMessage response, int max)
    {
        await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        var buffer = new byte[max];
        var total = 0;
        int read;
        while (total < max && (read = await stream.ReadAsync(buffer.AsMemory(total, max - total)).ConfigureAwait(false)) > 0)
            total += read;
        return Encoding.UTF8.GetString(buffer, 0, total);
    }

    private static string? Attr(string tag, string name)
    {
        var m = Regex.Match(tag, $@"\b{name}\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
    }

    // ------------------------------------------------------------------ network safety

    /// <summary>Only real internet hostnames: never IP addresses, single-label or local network names.</summary>
    private static bool IsPublicDomain(string domain) =>
        domain.Length <= 253 && DomainName().IsMatch(domain) && !IPAddress.TryParse(domain, out _) &&
        !domain.EndsWith(".local", StringComparison.Ordinal) && !domain.EndsWith(".lan", StringComparison.Ordinal) &&
        !domain.EndsWith(".internal", StringComparison.Ordinal) && !domain.EndsWith(".home.arpa", StringComparison.Ordinal) &&
        !domain.EndsWith(".localhost", StringComparison.Ordinal);

    private static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10 || b[0] == 0 || b[0] == 127 || (b[0] == 172 && b[1] is >= 16 and <= 31) ||
                   (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and <= 127) ||
                   b[0] >= 224;
        }
        var bytes = ip.GetAddressBytes();
        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || (bytes[0] & 0xFE) == 0xFC;
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 4,
            ConnectTimeout = TimeSpan.FromSeconds(4),
            AutomaticDecompression = DecompressionMethods.All,
            // Every connection (including redirects) must go to a public internet address.
            ConnectCallback = async (context, ct) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct).ConfigureAwait(false);
                var target = addresses.FirstOrDefault(a => !IsPrivate(a))
                             ?? throw new HttpRequestException("Blocked non-public address.");
                if (addresses.Any(IsPrivate)) throw new HttpRequestException("Blocked mixed public/private DNS answer.");
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(target, context.DnsEndPoint.Port), ct).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(6) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,image/*;q=0.9,*/*;q=0.5");
        return client;
    }

    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTag();

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$")]
    private static partial Regex DomainName();

    [GeneratedRegex(@"^[A-Za-z0-9 ._()+\-]{1,120}$")]
    private static partial Regex ProcessName();
}
