using System.Windows.Automation;
using Kinsight.Core;

namespace Kinsight.Agent;

/// <summary>
/// Reads the URL of the tab in front by asking Windows UI Automation for the browser's address bar.
/// This reads what is on screen, so it works in Incognito / InPrivate / Private windows too
/// (those never reach the browser's own history).
/// </summary>
internal sealed class BrowserReader
{
    private static readonly Dictionary<string, string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome",
        ["msedge"] = "Edge",
        ["brave"] = "Brave",
        ["firefox"] = "Firefox",
        ["opera"] = "Opera",
        ["vivaldi"] = "Vivaldi",
    };

    private static readonly string[] AddressBarNames =
        ["Address and search bar", "Address bar", "Search or enter address", "Search or enter web address"];

    private sealed class WindowCache
    {
        public AutomationElement? AddressBar;
        public long LastSearch;
        public bool? IsPrivate;
        public long LastPrivateCheck;
        public string? LastUrl;
    }

    private readonly Dictionary<IntPtr, WindowCache> _cache = [];

    public static string? BrowserName(string processName) =>
        Browsers.TryGetValue(processName, out var name) ? name : null;

    public string? GetUrl(IntPtr hwnd, string browser)
    {
        var cache = GetCache(hwnd);
        var now = Environment.TickCount64;
        try
        {
            if (cache.AddressBar is null)
            {
                if (now - cache.LastSearch < 2000) return cache.LastUrl;
                cache.LastSearch = now;
                cache.AddressBar = FindAddressBar(hwnd, browser);
                if (cache.AddressBar is null) return cache.LastUrl;
            }

            // While the address bar has focus the user is typing, so the text is not a visited page yet.
            if (cache.AddressBar.Current.HasKeyboardFocus) return cache.LastUrl;

            if (cache.AddressBar.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern))
            {
                var url = UrlHelper.Normalize(((ValuePattern)pattern).Current.Value);
                cache.LastUrl = url;
                return url;
            }
        }
        catch (ElementNotAvailableException)
        {
            cache.AddressBar = null;
        }
        catch (Exception)
        {
            cache.AddressBar = null;
        }
        return cache.LastUrl;
    }

    public bool IsPrivate(IntPtr hwnd, string browser, string rawTitle)
    {
        // Edge and Firefox put it in the window title.
        if (browser == "Edge") return rawTitle.Contains("InPrivate", StringComparison.OrdinalIgnoreCase);
        if (browser == "Firefox") return rawTitle.EndsWith("Private Browsing", StringComparison.OrdinalIgnoreCase);

        // Chrome, Brave, Opera, Vivaldi show an "Incognito"/"Private" button in the toolbar.
        // A window never changes mode, so check once per window.
        var cache = GetCache(hwnd);
        if (cache.IsPrivate is { } known) return known;
        var now = Environment.TickCount64;
        if (now - cache.LastPrivateCheck < 5000) return false;
        cache.LastPrivateCheck = now;

        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            var toolbar = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ToolBar)) ?? root;
            var buttons = toolbar.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            var isPrivate = false;
            foreach (AutomationElement button in buttons)
            {
                var name = button.Current.Name ?? "";
                if (name.StartsWith("Incognito", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Private", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Private window", StringComparison.OrdinalIgnoreCase))
                {
                    isPrivate = true;
                    break;
                }
            }
            cache.IsPrivate = isPrivate;
            return isPrivate;
        }
        catch
        {
            return false;
        }
    }

    private static AutomationElement? FindAddressBar(IntPtr hwnd, string browser)
    {
        var root = AutomationElement.FromHandle(hwnd);

        if (browser == "Firefox")
        {
            return root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "urlbar-input"));
        }

        foreach (var name in AddressBarNames)
        {
            var match = root.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.NameProperty, name)));
            if (match is not null) return match;
        }

        // Non-English Windows: the omnibox is the first edit box in the browser toolbar.
        var toolbar = root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ToolBar));
        return toolbar?.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
    }

    private WindowCache GetCache(IntPtr hwnd)
    {
        if (_cache.TryGetValue(hwnd, out var cache)) return cache;
        if (_cache.Count > 200) _cache.Clear();
        cache = new WindowCache();
        _cache[hwnd] = cache;
        return cache;
    }
}
