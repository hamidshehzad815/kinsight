namespace Kinsight.Agent;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // One tracker per signed-in user session.
        using var mutex = new Mutex(true, @"Local\Kinsight.Agent", out var isFirst);
        if (!isFirst) return;

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayContext());
    }
}
