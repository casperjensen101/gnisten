using System.Windows;
using System.Windows.Media;
using Windows.UI.ViewManagement;

namespace Gnisten;

/// <summary>
/// Colour tokens for the island. The pill is always black, so this is the Windows 11 (Fluent)
/// dark palette, with the user's accent colour.
/// </summary>
internal static class Theme
{
    public static void Apply(ResourceDictionary r)
    {
        Color accent;
        try
        {
            var c = new UISettings().GetColorValue(UIColorType.AccentLight2);
            accent = Color.FromArgb(c.A, c.R, c.G, c.B);
        }
        catch
        {
            accent = Color.FromRgb(0x99, 0xEB, 0xFF);
        }

        Set(r, "AccentBrush", accent);
        Set(r, "AccentText", Colors.Black);
        Set(r, "TextPrimary", Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
        Set(r, "TextSecondary", Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF));
        Set(r, "TextTertiary", Color.FromArgb(0x87, 0xFF, 0xFF, 0xFF));
        Set(r, "SubtleFill", Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        Set(r, "SubtleHover", Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        Set(r, "SubtlePressed", Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF));
        Set(r, "ControlStroke", Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        Set(r, "Divider", Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
        Set(r, "TrackBrush", Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
    }

    private static void Set(ResourceDictionary r, string key, Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        r[key] = brush;
    }
}
