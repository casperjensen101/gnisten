using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Gnisten;

/// <summary>Picks the most prominent vivid colour from cover art, brightened so it reads on black.</summary>
internal static class ArtColor
{
    public static Color? From(BitmapSource art)
    {
        try
        {
            // Work on a small copy: plenty for a colour estimate, and fast.
            const int size = 32;
            BitmapSource small = new TransformedBitmap(art, new ScaleTransform((double)size / art.PixelWidth, (double)size / art.PixelHeight));
            small = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = small.PixelWidth, h = small.PixelHeight;
            var px = new byte[w * h * 4];
            small.CopyPixels(px, w * 4, 0);

            // Bucket vivid pixels by hue, weighted by how saturated and bright they are.
            const int buckets = 24;
            var weight = new double[buckets];
            var r = new double[buckets]; var g = new double[buckets]; var b = new double[buckets];
            double vividTotal = 0;

            for (int i = 0; i < px.Length; i += 4)
            {
                if (px[i + 3] < 128) continue;
                double bb = px[i] / 255.0, gg = px[i + 1] / 255.0, rr = px[i + 2] / 255.0;
                var (hue, sat, val) = ToHsv(rr, gg, bb);
                if (sat < 0.15 || val < 0.15) continue; // greys, near-black

                double wgt = sat * val;
                int k = (int)(hue / 360 * buckets) % buckets;
                weight[k] += wgt; r[k] += rr * wgt; g[k] += gg * wgt; b[k] += bb * wgt;
                vividTotal += wgt;
            }

            // Mostly black-and-white art: no meaningful colour.
            if (vividTotal < w * h * 0.01) return null;

            int best = Array.IndexOf(weight, weight.Max());
            var (h2, s2, l2) = ToHsl(r[best] / weight[best], g[best] / weight[best], b[best] / weight[best]);

            // Make it readable on the black pill: fairly light, reasonably saturated.
            return FromHsl(h2, Math.Max(s2, 0.55), Math.Clamp(l2, 0.62, 0.75));
        }
        catch
        {
            return null;
        }
    }

    private static (double H, double S, double V) ToHsv(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        return (Hue(r, g, b, max, d), max == 0 ? 0 : d / max, max);
    }

    private static (double H, double S, double L) ToHsl(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double l = (max + min) / 2;
        double s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        return (Hue(r, g, b, max, d), s, l);
    }

    private static double Hue(double r, double g, double b, double max, double d)
    {
        if (d == 0) return 0;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60;
        return h < 0 ? h + 360 : h;
    }

    private static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}
