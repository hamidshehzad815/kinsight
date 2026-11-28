using System.IO;
using System.Diagnostics;
using Kinsight.Core;
using Microsoft.Win32;

namespace Kinsight.Agent;

/// <summary>
/// Visible tray icon that tells whoever is using the PC that activity is recorded.
/// There is deliberately no "Exit" item; the background service restarts the tracker if it is closed.
/// </summary>
internal sealed class TrayContext : ApplicationContext
{
    private readonly NotifyIcon _icon;
    private readonly Tracker _tracker = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _thread;

    public TrayContext()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Kinsight dashboard", null, (_, _) => OpenDashboard());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Activity on this PC is being recorded") { Enabled = false });

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "Kinsight — activity is being recorded",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => OpenDashboard();

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.SessionEnding += OnSessionEnding;

        _thread = new Thread(() => _tracker.Run(_cts.Token)) { IsBackground = true, Name = "Kinsight tracker" };
        _thread.Start();
    }

    private static Icon LoadIcon()
    {
        try
        {
            return Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Shield;
        }
        catch
        {
            return SystemIcons.Shield;
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
                _tracker.SetLocked(true);
                _ = _tracker.SendEventAsync(EventKinds.Lock, null);
                break;
            case SessionSwitchReason.SessionUnlock:
                _tracker.SetLocked(false);
                _ = _tracker.SendEventAsync(EventKinds.Unlock, null);
                break;
        }
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        var detail = e.Reason == SessionEndReasons.SystemShutdown ? "shutdown" : "sign out";
        _tracker.SendEventAsync(EventKinds.Logoff, detail).Wait(1500);
        Shutdown();
    }

    private static void OpenDashboard()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, AppPaths.DashboardExe);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // ignore
        }
    }

    private void Shutdown()
    {
        if (_cts.IsCancellationRequested) return;
        _cts.Cancel();
        _thread.Join(4000);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Shutdown();
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.SessionEnding -= OnSessionEnding;
            _icon.Visible = false;
            _icon.Dispose();
        }
        base.Dispose(disposing);
    }
}
