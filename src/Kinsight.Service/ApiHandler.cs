using System.Text.Json;
using System.Text.Json.Nodes;
using Kinsight.Core;

namespace Kinsight.Service;

/// <summary>Handles one request from the tracker or the dashboard.</summary>
internal sealed class ApiHandler(Database db, ConfigStore config, AuthManager auth, QueryService query, IconService icons, ILogger<ApiHandler> log)
{
    public JsonObject Handle(JsonObject req)
    {
        var type = Str(req, "type");
        try
        {
            switch (type)
            {
                case "ping":
                    return Ipc.Ok();

                // ---- From the per-user tracker (no password) ----
                case "segments":
                {
                    var items = req["items"]?.Deserialize<List<ActivitySegment>>(Ipc.Json) ?? [];
                    var clean = items.Where(Valid).Take(1000).ToList();
                    if (clean.Count > 0) db.InsertSegments(clean);
                    return Ipc.Ok(new { saved = clean.Count });
                }
                case "event":
                {
                    var kind = Str(req, "kind");
                    if (kind is null || !EventKinds.FromTracker.Contains(kind)) return Ipc.Error("Unknown event.");
                    db.InsertEvent(new ActivityEvent
                    {
                        Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        User = Limit(Str(req, "user"), 100) ?? "",
                        Kind = kind,
                        Detail = Limit(Str(req, "detail"), 200),
                    });
                    return Ipc.Ok();
                }
                case "trackerConfig":
                {
                    var c = config.Current;
                    return Ipc.Ok(new { idleMinutes = c.IdleMinutes, videoCountsAsActive = c.VideoCountsAsActive });
                }
                case "markIdle":
                {
                    var idleFrom = Long(req, "from");
                    var idleTo = Long(req, "to");
                    var idleUser = Limit(Str(req, "user"), 100);
                    if (idleFrom is null || idleTo is null || idleUser is null || idleTo < idleFrom || idleTo - idleFrom > 6 * 3600_000L)
                        return Ipc.Error("Invalid idle range.");
                    db.MarkIdle(idleUser, idleFrom.Value, idleTo.Value);
                    return Ipc.Ok();
                }
                case "appIcon":
                    return icons.SaveAppIcon(Str(req, "process"), Str(req, "png")) ? Ipc.Ok() : Ipc.Error("Invalid icon.");

                // ---- Dashboard: no token needed ----
                case "status":
                    return Ipc.Ok(new { passwordSet = auth.PasswordSet, version = typeof(ApiHandler).Assembly.GetName().Version?.ToString(3) });
                case "setup":
                {
                    var (token, error) = auth.Setup(Str(req, "password"));
                    return error is null ? Ipc.Ok(new { token, settings = Settings() }) : Ipc.Error(error);
                }
                case "login":
                {
                    var (token, error, retry) = auth.Login(Str(req, "password"));
                    if (error is not null)
                    {
                        var e = Ipc.Error(error);
                        e["retryAfter"] = retry;
                        return e;
                    }
                    return Ipc.Ok(new { token, settings = Settings() });
                }
                case "logout":
                    auth.Logout(Str(req, "token"));
                    return Ipc.Ok();
            }

            // ---- Everything else needs a valid session ----
            if (!auth.Validate(Str(req, "token")))
            {
                var e = Ipc.Error("Session expired. Please unlock again.");
                e["locked"] = true;
                return e;
            }

            var from = Long(req, "from") ?? DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds();
            var to = Long(req, "to") ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var user = Str(req, "user") is { Length: > 0 } u ? u : null;

            switch (type)
            {
                case "overview": return Ipc.Ok(query.Overview(from, to, user));
                case "sites": return Ipc.Ok(query.Sites(from, to, user, Str(req, "search"), Bool(req, "privateOnly")));
                case "apps": return Ipc.Ok(query.Apps(from, to, user));
                case "timeline": return Ipc.Ok(query.Timeline(from, to, user));
                case "events": return Ipc.Ok(query.Events(from, to, user));
                case "users": return Ipc.Ok(new { users = db.GetUsers() });
                case "icons":
                {
                    var keys = (req["keys"] as JsonArray)?.Select(k => k?.GetValue<string>()).OfType<string>().ToList() ?? [];
                    return Ipc.Ok(new { icons = icons.Get(keys) });
                }
                case "getSettings": return Ipc.Ok(new { settings = Settings() });
                case "saveSettings": return SaveSettings(req);
                case "changePassword":
                {
                    var error = auth.ChangePassword(Str(req, "current"), Str(req, "next"));
                    if (error is not null) return Ipc.Error(error);
                    Log(EventKinds.PasswordChanged, "Dashboard password changed");
                    return Ipc.Ok();
                }
                case "clearData":
                {
                    if (!auth.CheckPassword(Str(req, "password"))) return Ipc.Error("Wrong password.");
                    db.DeleteAll();
                    Log(EventKinds.DataCleared, "All recorded activity was deleted");
                    return Ipc.Ok();
                }
                default:
                    return Ipc.Error($"Unknown request '{type}'.");
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Request {Type} failed", type);
            return Ipc.Error("Something went wrong in the Kinsight service.");
        }
    }

    private object Settings()
    {
        var c = config.Current;
        return new { blockPrivateBrowsing = c.BlockPrivateBrowsing, fetchSiteIcons = c.FetchSiteIcons, idleMinutes = c.IdleMinutes, videoCountsAsActive = c.VideoCountsAsActive, retentionDays = c.RetentionDays, autoLockMinutes = c.AutoLockMinutes };
    }

    private JsonObject SaveSettings(JsonObject req)
    {
        var before = config.Current;
        var block = req["blockPrivateBrowsing"] is null ? before.BlockPrivateBrowsing : Bool(req, "blockPrivateBrowsing");
        var siteIcons = req["fetchSiteIcons"] is null ? before.FetchSiteIcons : Bool(req, "fetchSiteIcons");
        var idleMinutes = (int)Math.Clamp(Long(req, "idleMinutes") ?? before.IdleMinutes, 1, 60);
        var video = req["videoCountsAsActive"] is null ? before.VideoCountsAsActive : Bool(req, "videoCountsAsActive");
        var retention = (int)Math.Clamp(Long(req, "retentionDays") ?? before.RetentionDays, 7, 3650);
        var autoLock = (int)Math.Clamp(Long(req, "autoLockMinutes") ?? before.AutoLockMinutes, 0, 240);

        config.Update(c =>
        {
            c.BlockPrivateBrowsing = block;
            c.FetchSiteIcons = siteIcons;
            c.IdleMinutes = idleMinutes;
            c.VideoCountsAsActive = video;
            c.RetentionDays = retention;
            c.AutoLockMinutes = autoLock;
        });

        if (block != before.BlockPrivateBrowsing)
        {
            PolicyManager.Apply(block);
            Log(EventKinds.SettingsChanged, block ? "Private browsing blocked" : "Private browsing allowed");
        }
        return Ipc.Ok(new { settings = Settings() });
    }

    private void Log(string kind, string detail) =>
        db.InsertEvent(new ActivityEvent { Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Kind = kind, Detail = detail });

    private static bool Valid(ActivitySegment s)
    {
        if (s.End < s.Start || s.End - s.Start > 6 * 3600_000L) return false;
        s.User = Limit(s.User, 100) ?? "";
        s.Process = Limit(s.Process, 200) ?? "";
        s.App = Limit(s.App, 200) ?? "";
        s.Title = Limit(s.Title, 500) ?? "";
        s.Url = Limit(s.Url, 2000);
        s.Domain = Limit(s.Domain, 255);
        s.Browser = Limit(s.Browser, 50);
        return true;
    }

    private static string? Limit(string? v, int max) => v is null || v.Length <= max ? v : v[..max];

    private static string? Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static long? Long(JsonObject o, string key)
    {
        if (o[key] is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<double>(out var d)) return (long)d;
        return null;
    }

    private static bool Bool(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
}
