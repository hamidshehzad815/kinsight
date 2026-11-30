using System.Text.Json;
using Kinsight.Core;

namespace Kinsight.Service;

internal sealed class AppConfig
{
    public string? PasswordHash { get; set; }
    public bool BlockPrivateBrowsing { get; set; }
    public bool FetchSiteIcons { get; set; } = true;
    public int IdleMinutes { get; set; } = 5;
    public bool VideoCountsAsActive { get; set; }
    public int RetentionDays { get; set; } = 90;
    public int AutoLockMinutes { get; set; } = 10;
}

internal sealed class ConfigStore
{
    private readonly Lock _lock = new();
    private AppConfig _config;

    public ConfigStore()
    {
        SecureFolder.Ensure();
        _config = Load();
    }

    public AppConfig Current
    {
        get { lock (_lock) return Clone(_config); }
    }

    public void Update(Action<AppConfig> change)
    {
        lock (_lock)
        {
            var next = Clone(_config);
            change(next);
            var tmp = AppPaths.ConfigPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(next, Ipc.Json));
            File.Move(tmp, AppPaths.ConfigPath, overwrite: true);
            _config = next;
        }
    }

    private static AppConfig Load()
    {
        try
        {
            if (File.Exists(AppPaths.ConfigPath))
                return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigPath), Ipc.Json) ?? new AppConfig();
        }
        catch
        {
            // fall through to defaults
        }
        return new AppConfig();
    }

    private static AppConfig Clone(AppConfig c) => new()
    {
        PasswordHash = c.PasswordHash,
        BlockPrivateBrowsing = c.BlockPrivateBrowsing,
        FetchSiteIcons = c.FetchSiteIcons,
        IdleMinutes = c.IdleMinutes,
        VideoCountsAsActive = c.VideoCountsAsActive,
        RetentionDays = c.RetentionDays,
        AutoLockMinutes = c.AutoLockMinutes,
    };
}
