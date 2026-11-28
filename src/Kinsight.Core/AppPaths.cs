namespace Kinsight.Core;

public static class AppPaths
{
    /// <summary>C:\ProgramData\Kinsight — locked down so only SYSTEM and administrators can read it.</summary>
    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Kinsight");

    public static string DatabasePath => Path.Combine(DataDir, "activity.db");
    public static string ConfigPath => Path.Combine(DataDir, "config.json");
    public static string LogPath => Path.Combine(DataDir, "service.log");

    public const string AgentExe = "Kinsight.Agent.exe";
    public const string AgentProcessName = "Kinsight.Agent";
    public const string DashboardExe = "Kinsight.App.exe";
}
