using System.Runtime.InteropServices;
using System.Windows;

namespace Kinsight.App;

public partial class App : Application
{
    private Mutex? _mutex;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int cmd);

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, @"Local\Kinsight.Dashboard", out var isFirst);
        if (!isFirst)
        {
            // Already open: bring that window to the front instead.
            var existing = FindWindow(null, global::Kinsight.App.MainWindow.WindowTitle);
            if (existing != IntPtr.Zero)
            {
                ShowWindow(existing, 9); // SW_RESTORE
                SetForegroundWindow(existing);
            }
            Shutdown();
            return;
        }

        base.OnStartup(e);
        new MainWindow().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
