using Microsoft.Win32;

namespace Kinsight.Service;

/// <summary>
/// Turns private browsing on or off for Chrome, Edge, Brave and Firefox using their official
/// machine-wide policies. Browsers pick it up after they are restarted.
/// </summary>
internal static class PolicyManager
{
    private static readonly (string Key, string Value)[] Policies =
    [
        (@"SOFTWARE\Policies\Google\Chrome", "IncognitoModeAvailability"),
        (@"SOFTWARE\Policies\Microsoft\Edge", "InPrivateModeAvailability"),
        (@"SOFTWARE\Policies\BraveSoftware\Brave", "IncognitoModeAvailability"),
        (@"SOFTWARE\Policies\Mozilla\Firefox", "DisablePrivateBrowsing"),
    ];

    public static void Apply(bool block)
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        foreach (var (key, value) in Policies)
        {
            try
            {
                if (block)
                {
                    using var k = hklm.CreateSubKey(key, writable: true);
                    // 1 = "incognito disabled" for Chromium browsers, 1 = true for Firefox.
                    k.SetValue(value, 1, RegistryValueKind.DWord);
                }
                else
                {
                    using var k = hklm.OpenSubKey(key, writable: true);
                    k?.DeleteValue(value, throwOnMissingValue: false);
                }
            }
            catch
            {
                // keep going with the other browsers
            }
        }
    }
}
