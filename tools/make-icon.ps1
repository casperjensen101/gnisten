# Generates src\Gnisten\Assets\app.ico (multi-size) and app.png (256 px) for Gnisten.
# Uses only what's built into Windows (System.Drawing / GDI+). Run from anywhere:
#   powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1

$ErrorActionPreference = 'Stop'
$assets = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Gnisten\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class IconMaker
{
    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // Just the island: a black pill with a thin blue-to-violet edge (so it shows on dark taskbars too),
    // gradient visualizer bars on the left and a white dash (the clock) on the right. No background.
    public static Bitmap Draw(int s)
    {
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            Color blue = Color.FromArgb(0x2B, 0x7F, 0xFF), violet = Color.FromArgb(0x8A, 0x5C, 0xFF), cyan = Color.FromArgb(0x7F, 0xE3, 0xFF);

            float stroke = Math.Max(1f, s * 0.035f);
            float pw = s - stroke - Math.Max(0f, s * 0.01f), ph = s * (s <= 32 ? 0.6f : 0.46f); // taller when tiny (tray), so it reads
            var pill = new RectangleF((s - pw) / 2, (s - ph) / 2, pw, ph);
            using (var path = Rounded(pill, ph / 2))
            {
                using (var brush = new SolidBrush(Color.Black)) g.FillPath(brush, path);
                using (var edge = new LinearGradientBrush(pill, blue, violet, 0f))
                using (var pen = new Pen(edge, stroke)) g.DrawPath(pen, path);
            }

            // Visualizer bars, cyan to violet.
            float barW = Math.Max(1f, (float)Math.Round(s * 0.07f)), gap = Math.Max(1f, (float)Math.Round(s * 0.045f));
            float[] heights = { 0.45f, 0.85f, 0.62f };
            float pad = pw * 0.2f; // inner margin, from the width so tiny sizes keep bars and dash apart
            float x = pill.X + pad;
            float barsW = heights.Length * barW + (heights.Length - 1) * gap;
            using (var brush = new LinearGradientBrush(new RectangleF(x, pill.Y, barsW + 1, ph), cyan, violet, 0f))
            {
                foreach (float k in heights)
                {
                    float h = ph * 0.64f * k;
                    using (var bar = Rounded(new RectangleF(x, pill.Y + (ph - h) / 2, barW, h), barW / 2))
                        g.FillPath(brush, bar);
                    x += barW + gap;
                }
            }

            // White dash (the clock) on the right.
            float dw = pw * 0.2f, dh = Math.Max(1f, s * 0.065f);
            var dash = new RectangleF(pill.Right - pad - dw, pill.Y + (ph - dh) / 2, dw, dh);
            using (var path = Rounded(dash, dh / 2))
            using (var brush = new SolidBrush(Color.White))
                g.FillPath(brush, path);
        }
        return bmp;
    }

    static byte[] Png(Bitmap bmp)
    {
        using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
    }

    // Classic 32-bit DIB icon entry (BITMAPINFOHEADER + bottom-up BGRA + empty AND mask).
    static byte[] Dib(Bitmap bmp)
    {
        int s = bmp.Width, maskRow = ((s + 31) / 32) * 4;
        var data = bmp.LockBits(new Rectangle(0, 0, s, s), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var pixels = new byte[s * s * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        bmp.UnlockBits(data);

        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
            w.Write(0); w.Write(s * s * 4 + maskRow * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = s - 1; y >= 0; y--) w.Write(pixels, y * s * 4, s * 4);
            w.Write(new byte[maskRow * s]);
            return ms.ToArray();
        }
    }

    public static void Write(string icoPath, string pngPath)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var images = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
            using (var bmp = Draw(sizes[i]))
                images[i] = sizes[i] == 256 ? Png(bmp) : Dib(bmp);

        using (var big = Draw(256)) big.Save(pngPath, ImageFormat.Png);

        using (var fs = File.Create(icoPath))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(images[i].Length); w.Write(offset);
                offset += images[i].Length;
            }
            foreach (var img in images) w.Write(img);
        }
    }
}
'@

[IconMaker]::Write((Join-Path $assets 'app.ico'), (Join-Path $assets 'app.png'))
Write-Host "Wrote $assets\app.ico and app.png"


