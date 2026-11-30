using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kinsight.Core;

namespace Kinsight.Agent;

/// <summary>
/// Samples the foreground window once a second and turns the samples into time segments,
/// which are sent to the Kinsight service in small batches.
/// </summary>
internal sealed partial class Tracker
{
    private const int TickMs = 1000;
    private const long MaxSegmentMs = 60_000;          // split long activities so the dashboard stays live
    private const long MediaIdleAfterMs = 60 * 60_000; // optional: browsers / video players allow an hour of watching
    private const int MaxQueue = 20_000;

    // Updated from the dashboard settings (see RefreshConfigAsync).
    private long _idleAfterMs = 5 * 60_000;
    private volatile bool _videoCountsAsActive;
    private long _lastConfig;

    private static readonly HashSet<string> MediaApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "firefox", "opera", "vivaldi",
        "vlc", "wmplayer", "Video.UI", "Microsoft.Media.Player", "Netflix", "PotPlayerMini64", "mpc-hc64",
    };

    private sealed record Snapshot(string Process, string App, string Title, string? Url, string? Domain,
        string? Browser, bool Incognito, bool Idle);

    private readonly BrowserReader _browser = new();
    private readonly Dictionary<uint, (string Name, string App)> _processCache = [];
    private readonly List<(long Seq, ActivitySegment Segment)> _queue = [];
    private readonly List<(long From, long To, long AfterSeq)> _idleMarks = [];
    private readonly Lock _queueLock = new();
    private long _seq;
    private long _sentSeq;
    private long _lastIdleMs;
    private readonly string _user = Environment.UserName;
    private readonly int _ownPid = Environment.ProcessId;

    private ActivitySegment? _current;
    private Snapshot? _currentSnap;
    private long _lastTick;
    private long _lastFlush;
    private volatile bool _locked;

    public void SetLocked(bool locked) => _locked = locked;

    public void Run(CancellationToken ct)
    {
        _ = SendEventAsync(EventKinds.TrackerStart, null);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                Tick();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
            ct.WaitHandle.WaitOne(TickMs);
        }
        CloseCurrent(Now());
        FlushAsync().Wait(3000);
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private void Tick()
    {
        var now = Now();
        // A long gap means the PC was asleep: end the segment where the gap began.
        if (_current is not null && now - _lastTick > 10_000) CloseCurrent(_lastTick);
        _lastTick = now;

        if (now - _lastConfig > 60_000)
        {
            _lastConfig = now;
            _ = RefreshConfigAsync();
        }

        // Windows locked itself after a period of no use: that period was idle, not app use.
        if (_locked && _current is { Idle: false })
        {
            var untouchedMs = Native.IdleMilliseconds();
            if (untouchedMs >= 60_000)
            {
                var idleStart = now - Math.Min(untouchedMs, 6 * 3600_000L);
                if (_current.Start < idleStart) CloseCurrent(idleStart);
                else
                {
                    _current = null;
                    _currentSnap = null;
                }
                lock (_queueLock) _idleMarks.Add((idleStart, now, _seq));
            }
        }

        var snap = _locked ? null : Capture();

        // Just went idle: idle really began at the last keyboard/mouse input, not now.
        if (snap is { Idle: true } && _currentSnap is not { Idle: true })
            BackdateIdle(now - Math.Min(_lastIdleMs, 6 * 3600_000L), now, snap);

        if (_current is not null && (snap is null || snap != _currentSnap || now - _current.Start >= MaxSegmentMs))
        {
            var continued = snap is not null && snap == _currentSnap;
            CloseCurrent(now);
            if (snap is not null) Open(snap, now, continued);
        }
        else if (_current is null && snap is not null)
        {
            Open(snap, now, false);
        }

        int queued;
        lock (_queueLock) queued = _queue.Count + _idleMarks.Count;
        if (queued > 0 && (queued >= 25 || now - _lastFlush > 15_000))
        {
            _lastFlush = now;
            _ = FlushAsync();
        }
    }

    private void Open(Snapshot snap, long now, bool continued)
    {
        _currentSnap = snap;
        _current = new ActivitySegment
        {
            Start = now,
            End = now,
            User = _user,
            Process = snap.Process,
            App = snap.App,
            Title = snap.Title,
            Url = snap.Url,
            Domain = snap.Domain,
            Browser = snap.Browser,
            Incognito = snap.Incognito,
            Idle = snap.Idle,
            Continued = continued,
        };
    }

    private void CloseCurrent(long end)
    {
        if (_current is null) return;
        _current.End = Math.Max(_current.Start, end);
        if (_current.End - _current.Start >= 1000)
        {
            lock (_queueLock)
            {
                _queue.Add((++_seq, _current));
                if (_queue.Count > MaxQueue) _queue.RemoveRange(0, _queue.Count - MaxQueue);
            }
        }
        _current = null;
        _currentSnap = null;
    }

    /// <summary>
    /// Turns the time since the last input into idle time. The open segment is split here; segments that were
    /// already closed are re-marked by the service once they have been saved (see FlushAsync).
    /// </summary>
    private void BackdateIdle(long idleStart, long now, Snapshot idleSnap)
    {
        if (_current is not null && !_current.Idle)
        {
            if (_current.Start < idleStart)
            {
                CloseCurrent(idleStart);
                Open(idleSnap, idleStart, false);
            }
            else
            {
                _current.Idle = true;
                if (_currentSnap is not null && _currentSnap with { Idle = true } == idleSnap) _currentSnap = idleSnap;
            }
        }

        // Applied by the service only after every segment queued so far has been saved.
        lock (_queueLock) _idleMarks.Add((idleStart, now, _seq));
    }

    private async Task RefreshConfigAsync()
    {
        try
        {
            var response = await Ipc.SendAsync(new JsonObject { ["type"] = "trackerConfig" }, 2000).ConfigureAwait(false);
            if (response["ok"]?.GetValue<bool>() != true) return;
            var minutes = response["idleMinutes"]?.GetValue<int>() ?? 5;
            Interlocked.Exchange(ref _idleAfterMs, Math.Clamp(minutes, 1, 60) * 60_000L);
            _videoCountsAsActive = response["videoCountsAsActive"]?.GetValue<bool>() == true;
        }
        catch
        {
            // keep the previous settings
        }
    }

    private Snapshot? Capture()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return null;

        var (process, app) = ProcessInfo(pid);
        // Store apps (Calculator, Minecraft, Netflix…) run inside ApplicationFrameHost; report the real app.
        if (process.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) &&
            Native.HostedProcessId(hwnd, pid) is var hosted and not 0)
        {
            (process, app) = ProcessInfo(hosted);
        }
        if (process.Equals("LockApp", StringComparison.OrdinalIgnoreCase)) return null;

        var rawTitle = Native.GetWindowTitle(hwnd);
        if (pid == _ownPid) return null;

        if (process.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
            (rawTitle.Length == 0 || rawTitle == "Program Manager"))
        {
            app = "Desktop";
        }

        string? url = null, domain = null, browser = BrowserReader.BrowserName(process);
        var incognito = false;
        var title = rawTitle;
        if (browser is not null)
        {
            url = _browser.GetUrl(hwnd, browser);
            domain = UrlHelper.Domain(url);
            incognito = _browser.IsPrivate(hwnd, browser, rawTitle);
            title = CleanBrowserTitle(rawTitle);
        }

        var idleMs = Native.IdleMilliseconds();
        _lastIdleMs = idleMs;
        var limit = Interlocked.Read(ref _idleAfterMs);
        if (_videoCountsAsActive && MediaApps.Contains(process)) limit = Math.Max(limit, MediaIdleAfterMs);
        var idle = idleMs >= limit;

        return new Snapshot(process, app, Truncate(title, 500)!, Truncate(url, 2000), domain, browser, incognito, idle);
    }

    private (string Name, string App) ProcessInfo(uint pid)
    {
        if (_processCache.TryGetValue(pid, out var cached)) return cached;
        if (_processCache.Count > 500) _processCache.Clear();

        var path = Native.GetProcessPath(pid);
        var name = path is not null ? Path.GetFileNameWithoutExtension(path) : $"pid {pid}";
        var app = name;
        if (path is not null)
        {
            try
            {
                var description = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(description)) app = description.Trim();
            }
            catch
            {
                // keep exe name
            }
        }
        if (name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) app = "File Explorer";
        if (path is not null) QueueIcon(name, path);

        var info = (name, app);
        _processCache[pid] = info;
        return info;
    }

    private readonly HashSet<string> _iconsSent = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Sends each program's real icon to the service once, so the dashboard can show it.</summary>
    private void QueueIcon(string process, string path)
    {
        lock (_iconsSent)
        {
            if (!_iconsSent.Add(process)) return;
        }
        _ = Task.Run(async () =>
        {
            var png = AppIcons.ExtractPng(path);
            if (png is null) return;
            try
            {
                var response = await Ipc.SendAsync(new JsonObject
                {
                    ["type"] = "appIcon",
                    ["process"] = process,
                    ["png"] = Convert.ToBase64String(png),
                }, 3000).ConfigureAwait(false);
                if (response["ok"]?.GetValue<bool>() == true) return;
            }
            catch
            {
                // service not reachable; try again next time this app is seen
            }
            lock (_iconsSent) _iconsSent.Remove(process);
        });
    }

    /// <summary>"Cute cats - YouTube - Google Chrome" → "Cute cats - YouTube".</summary>
    private static string CleanBrowserTitle(string title)
    {
        var t = title.Replace("​", "");
        t = BrowserSuffix().Replace(t, "");
        t = EdgeMorePages().Replace(t, "");
        return t.Trim();
    }

    [GeneratedRegex(@"(\s[-—]\s(Personal|Work|Profile \d+|\[InPrivate\]|InPrivate|Google Chrome|Microsoft Edge|Brave|Mozilla Firefox( Private Browsing)?|Opera|Vivaldi))+\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex BrowserSuffix();

    [GeneratedRegex(@"\s+and \d+ more pages?$", RegexOptions.IgnoreCase)]
    private static partial Regex EdgeMorePages();

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];

    private int _flushing;

    public async Task FlushAsync()
    {
        if (Interlocked.Exchange(ref _flushing, 1) == 1) return;
        try
        {
            JsonNode? items = null;
            long batchLastSeq = 0;
            lock (_queueLock)
            {
                if (_queue.Count > 0)
                {
                    var batch = _queue.Take(500).ToList();
                    batchLastSeq = batch[^1].Seq;
                    items = JsonSerializer.SerializeToNode(batch.Select(b => b.Segment).ToList(), Ipc.Json);
                }
                else
                {
                    _sentSeq = _seq; // everything queued so far has been saved
                }
            }

            if (items is not null)
            {
                var response = await Ipc.SendAsync(new JsonObject { ["type"] = "segments", ["items"] = items }, 3000).ConfigureAwait(false);
                if (response["ok"]?.GetValue<bool>() != true) return;
                lock (_queueLock)
                {
                    _queue.RemoveAll(q => q.Seq <= batchLastSeq);
                    _sentSeq = Math.Max(_sentSeq, _queue.Count == 0 ? _seq : batchLastSeq);
                }
            }

            // Idle periods that started while earlier segments were still queued: now that those are saved,
            // ask the service to mark that time as idle.
            List<(long From, long To, long AfterSeq)> marks;
            lock (_queueLock) marks = _idleMarks.Where(m => m.AfterSeq <= _sentSeq).ToList();
            foreach (var mark in marks)
            {
                var response = await Ipc.SendAsync(new JsonObject
                {
                    ["type"] = "markIdle",
                    ["user"] = _user,
                    ["from"] = mark.From,
                    ["to"] = mark.To,
                }, 3000).ConfigureAwait(false);
                if (response["ok"]?.GetValue<bool>() != true) return;
                lock (_queueLock) _idleMarks.Remove(mark);
            }
        }
        catch
        {
            // Service not reachable right now; keep the data and retry on the next flush.
        }
        finally
        {
            _flushing = 0;
        }
    }

    public async Task SendEventAsync(string kind, string? detail)
    {
        try
        {
            await Ipc.SendAsync(new JsonObject
            {
                ["type"] = "event",
                ["kind"] = kind,
                ["user"] = _user,
                ["detail"] = detail,
                ["time"] = Now(),
            }, 3000).ConfigureAwait(false);
        }
        catch
        {
            // best effort
        }
    }
}
