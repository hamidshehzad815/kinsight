using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Kinsight.Core;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;

namespace Kinsight.App;

/// <summary>
/// Hosts the HTML dashboard in WebView2 and relays its requests to the Kinsight service.
/// The session token never reaches the web page; it stays in this process.
/// </summary>
public partial class MainWindow : Window
{
    public const string WindowTitle = "Kinsight";
    private const string Host = "app.kinsight";
    private string? _token;
    private bool _dark = SystemUsesDarkTheme();

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public MainWindow()
    {
        InitializeComponent();
        Title = WindowTitle;
        SourceInitialized += (_, _) => ApplyWindowTheme(_dark);
        Loaded += async (_, _) => await InitAsync();
        Closed += (_, _) => _ = LogoutAsync();
    }

    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Matches the window frame to the page: dark/light title bar, and on Windows 11 the same color as the page.</summary>
    private void ApplyWindowTheme(bool dark)
    {
        _dark = dark;
        var (r, g, b) = dark ? ((byte)0x20, (byte)0x20, (byte)0x20) : ((byte)0xF3, (byte)0xF3, (byte)0xF3);
        Background = new SolidColorBrush(Color.FromRgb(r, g, b));
        Web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(r, g, b);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var on = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));        // DWMWA_USE_IMMERSIVE_DARK_MODE
        var caption = r | (g << 8) | (b << 16);                      // COLORREF 0x00BBGGRR
        DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));   // DWMWA_CAPTION_COLOR (Windows 11)
    }

    private async Task InitAsync()
    {
        try
        {
            var dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kinsight", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, dataFolder);
            await Web.EnsureCoreWebView2Async(env);
        }
        catch (Exception)
        {
            Web.Visibility = Visibility.Collapsed;
            Fallback.Visibility = Visibility.Visible;
            Fallback.Text = "Kinsight needs the Microsoft Edge WebView2 Runtime, which is normally built into Windows 10 and 11.\n\n" +
                            "Install it from https://developer.microsoft.com/microsoft-edge/webview2/ and open Kinsight again.";
            return;
        }

        var core = Web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
        core.Settings.AreDefaultContextMenusEnabled = Debugger.IsAttached;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        ApplyWindowTheme(_dark);

        core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "ui"),
            CoreWebView2HostResourceAccessKind.DenyCors);

        // The dashboard must never navigate away from its own pages.
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith($"https://{Host}/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += OnWebMessage;

        Web.Source = new Uri($"https://{Host}/index.html");
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonNode? id = null;
        JsonObject response;
        try
        {
            var message = JsonNode.Parse(e.WebMessageAsJson) as JsonObject ?? new JsonObject();
            id = message["id"]?.DeepClone();
            var request = message["req"] as JsonObject ?? new JsonObject();
            request = (JsonObject)request.DeepClone();
            response = await HandleAsync(request);
        }
        catch (Exception ex)
        {
            response = Ipc.Error(ex is TimeoutException
                ? "The Kinsight service is not running. Try restarting the PC, or reinstall Kinsight."
                : "Could not reach the Kinsight service.");
            response["offline"] = true;
        }

        var reply = new JsonObject { ["id"] = id, ["res"] = response };
        Web.CoreWebView2?.PostWebMessageAsJson(reply.ToJsonString());
    }

    private async Task<JsonObject> HandleAsync(JsonObject request)
    {
        var type = request["type"]?.GetValue<string>();

        switch (type)
        {
            case "openUrl":
            {
                var url = request["url"]?.GetValue<string>();
                if (url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
                    Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
                return Ipc.Ok();
            }
            case "logout":
                await LogoutAsync();
                return Ipc.Ok();
            case "theme":
                ApplyWindowTheme(request["dark"]?.GetValue<bool>() == true);
                return Ipc.Ok();
        }

        if (_token is not null) request["token"] = _token;
        var response = await Ipc.SendAsync(request);

        if (type is "login" or "setup" && response["ok"]?.GetValue<bool>() == true)
        {
            _token = response["token"]?.GetValue<string>();
            response.Remove("token");
        }
        if (response["locked"]?.GetValue<bool>() == true) _token = null;
        return response;
    }

    private async Task LogoutAsync()
    {
        var token = _token;
        _token = null;
        if (token is null) return;
        try
        {
            await Ipc.SendAsync(new JsonObject { ["type"] = "logout", ["token"] = token }, 1000);
        }
        catch
        {
            // ignore
        }
    }
}
