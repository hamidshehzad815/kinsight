namespace Kinsight.Core;

/// <summary>
/// One continuous stretch of time spent in a single window / page.
/// Times are Unix milliseconds (UTC).
/// </summary>
public sealed class ActivitySegment
{
    public long Start { get; set; }
    public long End { get; set; }
    public string User { get; set; } = "";
    public string Process { get; set; } = "";
    public string App { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Url { get; set; }
    public string? Domain { get; set; }
    public string? Browser { get; set; }
    public bool Incognito { get; set; }
    public bool Idle { get; set; }

    /// <summary>True when this segment continues the previous one (long activities are split every minute).</summary>
    public bool Continued { get; set; }

    public double Seconds => Math.Max(0, End - Start) / 1000.0;
}

public sealed class ActivityEvent
{
    public long Time { get; set; }
    public string User { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? Detail { get; set; }
}

public static class EventKinds
{
    public const string TrackerStart = "tracker_start";
    public const string TrackerRestarted = "tracker_restarted";
    public const string Lock = "lock";
    public const string Unlock = "unlock";
    public const string Logoff = "logoff";
    public const string ServiceStart = "service_start";
    public const string LoginFailed = "login_failed";
    public const string Login = "login";
    public const string SettingsChanged = "settings_changed";
    public const string PasswordChanged = "password_changed";
    public const string DataCleared = "data_cleared";

    /// <summary>Event kinds the (untrusted, per-user) tracker is allowed to report.</summary>
    public static readonly HashSet<string> FromTracker = [TrackerStart, Lock, Unlock, Logoff];
}
