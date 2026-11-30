using Kinsight.Core;

namespace Kinsight.Service;

/// <summary>Turns raw segments into the numbers the dashboard shows.</summary>
internal sealed class QueryService(Database db)
{
    private static string AppKey(ActivitySegment s) => string.IsNullOrWhiteSpace(s.App) ? s.Process : s.App;

    public object Overview(long from, long to, string? user)
    {
        var segments = db.GetSegments(from, to, user);
        var active = segments.Where(s => !s.Idle).ToList();
        var web = active.Where(s => s.Domain is not null).ToList();

        var hourly = new double[24];
        foreach (var s in active) AddByHour(hourly, s.Start, s.End);

        var daily = new List<object>();
        var day = DateTimeOffset.FromUnixTimeMilliseconds(from).ToLocalTime().Date;
        var lastDay = DateTimeOffset.FromUnixTimeMilliseconds(to - 1).ToLocalTime().Date;
        while (day <= lastDay && daily.Count < 400)
        {
            var dayStart = new DateTimeOffset(day, TimeZoneInfo.Local.GetUtcOffset(day)).ToUnixTimeMilliseconds();
            var dayEnd = new DateTimeOffset(day.AddDays(1), TimeZoneInfo.Local.GetUtcOffset(day.AddDays(1))).ToUnixTimeMilliseconds();
            var seconds = active.Sum(s => Math.Max(0, Math.Min(s.End, dayEnd) - Math.Max(s.Start, dayStart)) / 1000.0);
            daily.Add(new { day = day.ToString("yyyy-MM-dd"), seconds = Math.Round(seconds) });
            day = day.AddDays(1);
        }

        var recentPrivate = web.Where(s => s.Incognito && !s.Continued)
            .OrderByDescending(s => s.Start).Take(8)
            .Select(s => new { time = s.Start, s.Title, s.Url, s.Domain, s.Browser, s.User })
            .ToList();

        return new
        {
            activeSeconds = Math.Round(active.Sum(s => s.Seconds)),
            idleSeconds = Math.Round(segments.Where(s => s.Idle).Sum(s => s.Seconds)),
            webSeconds = Math.Round(web.Sum(s => s.Seconds)),
            uniqueSites = web.Select(s => s.Domain).Distinct().Count(),
            visits = web.Count(s => !s.Continued),
            privateVisits = web.Count(s => s.Incognito && !s.Continued),
            privateSeconds = Math.Round(web.Where(s => s.Incognito).Sum(s => s.Seconds)),
            firstActivity = active.Count > 0 ? active.Min(s => s.Start) : (long?)null,
            lastActivity = active.Count > 0 ? active.Max(s => s.End) : (long?)null,
            hourly = hourly.Select(h => Math.Round(h)).ToArray(),
            daily,
            topApps = active.GroupBy(AppKey)
                .Select(g => new { app = g.Key, process = g.First().Process, seconds = Math.Round(g.Sum(s => s.Seconds)) })
                .OrderByDescending(x => x.seconds).Take(8).ToList(),
            topSites = web.GroupBy(s => s.Domain!)
                .Select(g => new
                {
                    domain = g.Key,
                    seconds = Math.Round(g.Sum(s => s.Seconds)),
                    visits = g.Count(s => !s.Continued),
                    privateVisits = g.Count(s => s.Incognito && !s.Continued),
                })
                .OrderByDescending(x => x.seconds).Take(8).ToList(),
            recentPrivate,
            alerts = db.GetEvents(from, to, user).Count(e => e.Kind is EventKinds.TrackerRestarted or EventKinds.LoginFailed),
        };
    }

    public object Sites(long from, long to, string? user, string? search, bool privateOnly)
    {
        var web = db.GetSegments(from, to, user).Where(s => s.Domain is not null && !s.Idle);
        if (privateOnly) web = web.Where(s => s.Incognito);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            web = web.Where(s => s.Domain!.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 s.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 (s.Url?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var sites = web.GroupBy(s => s.Domain!)
            .Select(g => new
            {
                domain = g.Key,
                seconds = Math.Round(g.Sum(s => s.Seconds)),
                visits = g.Count(s => !s.Continued),
                privateVisits = g.Count(s => s.Incognito && !s.Continued),
                lastVisit = g.Max(s => s.End),
                pages = g.GroupBy(s => s.Url ?? s.Title)
                    .Select(p => new
                    {
                        url = p.First().Url,
                        title = p.OrderByDescending(s => s.Start).First().Title,
                        seconds = Math.Round(p.Sum(s => s.Seconds)),
                        visits = Math.Max(1, p.Count(s => !s.Continued)),
                        lastVisit = p.Max(s => s.End),
                        incognito = p.Any(s => s.Incognito),
                        browser = p.First().Browser,
                    })
                    .OrderByDescending(p => p.lastVisit).Take(100).ToList(),
            })
            .OrderByDescending(x => x.seconds).Take(500).ToList();

        return new { sites };
    }

    public object Apps(long from, long to, string? user)
    {
        var apps = db.GetSegments(from, to, user).Where(s => !s.Idle)
            .GroupBy(AppKey)
            .Select(g => new
            {
                app = g.Key,
                process = g.First().Process,
                seconds = Math.Round(g.Sum(s => s.Seconds)),
                lastUsed = g.Max(s => s.End),
                titles = g.Where(s => !string.IsNullOrWhiteSpace(s.Title)).GroupBy(s => s.Title)
                    .Select(t => new { title = t.Key, seconds = Math.Round(t.Sum(s => s.Seconds)) })
                    .OrderByDescending(t => t.seconds).Take(12).ToList(),
            })
            .OrderByDescending(x => x.seconds).ToList();
        return new { apps };
    }

    public object Timeline(long from, long to, string? user)
    {
        const int limit = 3000;
        var merged = new List<ActivitySegment>();
        foreach (var s in db.GetSegments(from, to, user))
        {
            var last = merged.Count > 0 ? merged[^1] : null;
            var sameActivity = last is not null && last.Process == s.Process && last.Title == s.Title &&
                               last.Url == s.Url && last.Idle == s.Idle && last.Incognito == s.Incognito;
            // Consecutive idle time is one "Idle" entry, even if the window behind it changed.
            if (last is not null && s.Start - last.End < 5000 && last.User == s.User && (sameActivity || (last.Idle && s.Idle)))
            {
                last.End = Math.Max(last.End, s.End);
                continue;
            }
            merged.Add(new ActivitySegment
            {
                Start = s.Start, End = s.End, User = s.User, Process = s.Process, App = s.App, Title = s.Title,
                Url = s.Url, Domain = s.Domain, Browser = s.Browser, Incognito = s.Incognito, Idle = s.Idle,
            });
        }

        var items = merged.Where(s => s.End - s.Start >= 3000).Reverse().Take(limit)
            .Select(s => new
            {
                start = s.Start, end = s.End, user = s.User, app = AppKey(s), process = s.Process, title = s.Title,
                url = s.Url, domain = s.Domain, browser = s.Browser, incognito = s.Incognito, idle = s.Idle,
            })
            .ToList();
        return new { items, truncated = items.Count >= limit };
    }

    public object Events(long from, long to, string? user) => new { events = db.GetEvents(from, to, user) };

    private static void AddByHour(double[] hourly, long start, long end)
    {
        var t = start;
        while (t < end)
        {
            var local = DateTimeOffset.FromUnixTimeMilliseconds(t).ToLocalTime();
            var nextHour = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, 0, 0, local.Offset).AddHours(1);
            var chunkEnd = Math.Min(end, nextHour.ToUnixTimeMilliseconds());
            hourly[local.Hour] += (chunkEnd - t) / 1000.0;
            t = chunkEnd;
        }
    }
}
