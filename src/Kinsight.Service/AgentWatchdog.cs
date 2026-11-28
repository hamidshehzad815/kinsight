using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Kinsight.Core;
using ActivityEvent = Kinsight.Core.ActivityEvent;

namespace Kinsight.Service;

/// <summary>
/// Makes sure the tracker is running in every signed-in user's session.
/// If a user closes it (e.g. from Task Manager) it is started again and the dashboard gets an alert.
/// </summary>
internal sealed class AgentWatchdog(Database db, ILogger<AgentWatchdog> log) : BackgroundService
{
    private readonly Dictionary<int, string> _started = []; // sessionId -> user we started a tracker for

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(3000, stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                Check();
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Watchdog error");
            }
            await Task.Delay(5000, stoppingToken);
        }
    }

    private void Check()
    {
        var agentPath = Path.Combine(AppContext.BaseDirectory, AppPaths.AgentExe);
        if (!File.Exists(agentPath)) return;

        var sessions = Win32.ActiveSessions();
        foreach (var gone in _started.Keys.Where(id => !sessions.ContainsKey(id)).ToList()) _started.Remove(gone);

        var running = Process.GetProcessesByName(AppPaths.AgentProcessName).Select(p =>
        {
            using (p) return p.SessionId;
        }).ToHashSet();

        foreach (var (sessionId, user) in sessions)
        {
            if (running.Contains(sessionId)) continue;

            if (_started.TryGetValue(sessionId, out var previousUser) && previousUser == user)
            {
                db.InsertEvent(new ActivityEvent
                {
                    Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    User = user,
                    Kind = EventKinds.TrackerRestarted,
                    Detail = "The tracker was closed and has been restarted",
                });
            }

            if (Win32.StartInSession(sessionId, agentPath))
                _started[sessionId] = user;
            else
                log.LogWarning("Could not start tracker in session {Session} (error {Error})", sessionId, Marshal.GetLastWin32Error());
        }
    }

    private static class Win32
    {
        private const int WTSActive = 0;
        private const int WTSUserName = 5;
        private const uint TokenAllAccess = 0xF01FF;
        private const int SecurityImpersonation = 2;
        private const int TokenPrimary = 1;
        private const uint CreateUnicodeEnvironment = 0x00000400;

        [StructLayout(LayoutKind.Sequential)]
        private struct WTS_SESSION_INFO
        {
            public int SessionId;
            public IntPtr pWinStationName;
            public int State;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string? lpReserved;
            public string? lpDesktop;
            public string? lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess, hThread;
            public int dwProcessId, dwThreadId;
        }

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr memory);

        [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSQueryUserToken(int sessionId, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int level, int type, out IntPtr newToken);

        [DllImport("userenv.dll", SetLastError = true)]
        private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);

        [DllImport("userenv.dll", SetLastError = true)]
        private static extern bool DestroyEnvironmentBlock(IntPtr environment);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessAsUser(IntPtr token, string? application, StringBuilder commandLine,
            IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment,
            string? currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInfo);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>Active sessions that have a signed-in user: sessionId → user name.</summary>
        public static Dictionary<int, string> ActiveSessions()
        {
            var result = new Dictionary<int, string>();
            if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var buffer, out var count)) return result;
            try
            {
                var size = Marshal.SizeOf<WTS_SESSION_INFO>();
                for (var i = 0; i < count; i++)
                {
                    var info = Marshal.PtrToStructure<WTS_SESSION_INFO>(buffer + i * size);
                    if (info.SessionId == 0 || info.State != WTSActive) continue;
                    var user = UserName(info.SessionId);
                    if (!string.IsNullOrEmpty(user)) result[info.SessionId] = user;
                }
            }
            finally
            {
                WTSFreeMemory(buffer);
            }
            return result;
        }

        private static string? UserName(int sessionId)
        {
            if (!WTSQuerySessionInformation(IntPtr.Zero, sessionId, WTSUserName, out var buffer, out _)) return null;
            try
            {
                return Marshal.PtrToStringUni(buffer);
            }
            finally
            {
                WTSFreeMemory(buffer);
            }
        }

        public static bool StartInSession(int sessionId, string exePath)
        {
            IntPtr userToken = IntPtr.Zero, primary = IntPtr.Zero, env = IntPtr.Zero;
            try
            {
                if (!WTSQueryUserToken(sessionId, out userToken)) return false;
                if (!DuplicateTokenEx(userToken, TokenAllAccess, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primary)) return false;
                CreateEnvironmentBlock(out env, primary, false);

                var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"winsta0\default" };
                var cmd = new StringBuilder($"\"{exePath}\"");
                if (!CreateProcessAsUser(primary, exePath, cmd, IntPtr.Zero, IntPtr.Zero, false, CreateUnicodeEnvironment,
                        env, Path.GetDirectoryName(exePath), ref si, out var pi))
                    return false;

                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                return true;
            }
            finally
            {
                if (env != IntPtr.Zero) DestroyEnvironmentBlock(env);
                if (primary != IntPtr.Zero) CloseHandle(primary);
                if (userToken != IntPtr.Zero) CloseHandle(userToken);
            }
        }
    }
}
