using System.Drawing.Imaging;
using System.IO;

namespace Kinsight.Agent;

internal static class AppIcons
{
    /// <summary>The program's own icon (from its .exe) as a 64×64 PNG, or null.</summary>
    public static byte[]? ExtractPng(string exePath)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractIcon(exePath, 0, 64)
                             ?? System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            if (icon is null) return null;
            using var bitmap = icon.ToBitmap();
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }
        catch
        {
            return null;
        }
    }
}
