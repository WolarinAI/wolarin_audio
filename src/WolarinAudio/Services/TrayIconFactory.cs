using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using Microsoft.Win32;

namespace WolarinAudio.Services;

/// <summary>
/// Renders Wolarin spatial soft-glass icons &amp; signature wavy W brand emblem at native Windows DPI.
/// </summary>
public static class TrayIconFactory
{
    private static readonly int[] AppIconSizes = [16, 20, 24, 32, 48, 64, 128, 256];

    public static Icon CreateTrayIcon(DeviceGlyph glyph, Color accentColor, TrayIconStyle style, bool muted)
    {
        var lightTaskbar = IsTaskbarLight();
        var smallSize = System.Windows.Forms.SystemInformation.SmallIconSize;
        var targetPx = Math.Clamp(Math.Max(smallSize.Width, smallSize.Height), 16, 48);
        using var master = RenderMasterCanvas(Math.Max(96, targetPx * 4), glyph, accentColor, style, muted, lightTaskbar);
        return BuildMultiResolutionIcon([targetPx], size => Downsample(master, size));
    }

    public static Bitmap CreatePreviewBitmap(int size, DeviceGlyph glyph, Color accentColor, TrayIconStyle style, bool muted)
    {
        using var master = RenderMasterCanvas(Math.Max(160, size * 3), glyph, accentColor, style, muted, lightTaskbar: false);
        return Downsample(master, size);
    }

    public static void GenerateAppIconAssets(string icoPath, string pngPath)
    {
        using (var large = RenderWolarinAppLogoFrame(256))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pngPath)!);
            large.Save(pngPath, ImageFormat.Png);
        }

        var frames = new List<(int Size, byte[] Png)>();
        foreach (var size in AppIconSizes)
        {
            using var bmp = RenderWolarinAppLogoFrame(size);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            frames.Add((size, ms.ToArray()));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(icoPath)!);
        using var fs = File.Create(icoPath);
        WriteIcoStream(fs, frames);
    }

    private static Icon BuildMultiResolutionIcon(int[] sizes, Func<int, Bitmap> renderer)
    {
        var frames = new List<(int Size, byte[] Png)>(sizes.Length);
        foreach (var size in sizes)
        {
            using var bitmap = renderer(size);
            using var pngStream = new MemoryStream();
            bitmap.Save(pngStream, ImageFormat.Png);
            frames.Add((size, pngStream.ToArray()));
        }

        using var icoStream = new MemoryStream();
        WriteIcoStream(icoStream, frames);
        icoStream.Position = 0;
        var smallSize = System.Windows.Forms.SystemInformation.SmallIconSize;
        return new Icon(icoStream, smallSize);
    }

    private static void WriteIcoStream(Stream output, List<(int Size, byte[] Png)> frames)
    {
        using var writer = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)frames.Count);

        var dataOffset = 6 + (16 * frames.Count);
        foreach (var (size, png) in frames)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write((uint)png.Length);
            writer.Write((uint)dataOffset);
            dataOffset += png.Length;
        }

        foreach (var (_, png) in frames)
            writer.Write(png);
    }

    private static Bitmap RenderMasterCanvas(
        int workSize,
        DeviceGlyph glyph,
        Color accentColor,
        TrayIconStyle style,
        bool muted,
        bool lightTaskbar)
    {
        var canvas = new Bitmap(workSize, workSize, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(canvas);
        ConfigureHighQuality(g);
        g.Clear(Color.Transparent);
        g.ScaleTransform(workSize / 100f, workSize / 100f);

        switch (style)
        {
            case TrayIconStyle.WolarinWave:
                DrawWolarinWaveBadge(g, accentColor, muted);
                break;
            case TrayIconStyle.MinimalGlow:
                DrawMinimalGlow(g, glyph, accentColor, muted, lightTaskbar);
                break;
            default:
                DrawWolarinGlassSquircle(g, glyph, accentColor, muted);
                break;
        }

        return canvas;
    }

    /// <summary>
    /// Official Wolarin Audio emblem: obsidian spatial soft-glass squircle + signature Wolarin wavy W
    /// (#F2F4FC -> #7F8EC9) with subtle violet-periwinkle aura glow.
    /// </summary>
    private static Bitmap RenderWolarinAppLogoFrame(int targetSize)
    {
        var workSize = Math.Max(256, targetSize * 2);
        using var canvas = new Bitmap(workSize, workSize, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            ConfigureHighQuality(g);
            g.Clear(Color.Transparent);
            g.ScaleTransform(workSize / 100f, workSize / 100f);

            using (var shPath = CreateSquirclePath(new RectangleF(6f, 9f, 88f, 86f), 4.6))
            using (var shBrush = new SolidBrush(Color.FromArgb(72, 0, 0, 0)))
                g.FillPath(shBrush, shPath);

            var bounds = new RectangleF(6f, 5f, 88f, 88f);
            using var squircle = CreateSquirclePath(bounds, 4.6);

            // Obsidian Wolarin base (#07080C -> #141A2E)
            using (var baseFill = new LinearGradientBrush(
                       new PointF(8f, 5f),
                       new PointF(92f, 93f),
                       Color.FromArgb(255, 22, 28, 52),
                       Color.FromArgb(255, 7, 8, 12)))
            {
                g.FillPath(baseFill, squircle);
            }

            // Spatial ambient orbs clipped inside squircle (matching Wolarin orb1 #2A3560 + glow #8B78FF)
            var saved = g.Save();
            g.SetClip(squircle);
            DrawRadialOrb(g, new RectangleF(24f, -18f, 92f, 88f), Color.FromArgb(215, 68, 86, 158));
            DrawRadialOrb(g, new RectangleF(-18f, 32f, 84f, 84f), Color.FromArgb(145, 139, 120, 255));
            g.Restore(saved);

            DrawSoftGlassSheen(g, squircle, bounds, rimAlphaTop: 155);

            // Signature Wolarin wavy W (#F2F4FC -> #7F8EC9)
            DrawWolarinWaveStroke(
                g,
                Color.FromArgb(255, 242, 244, 252),
                Color.FromArgb(255, 139, 155, 226),
                strokeWidth: 11.2f,
                withShadow: true);
        }

        return targetSize == workSize ? (Bitmap)canvas.Clone() : Downsample(canvas, targetSize);
    }

    private static void DrawWolarinWaveBadge(Graphics g, Color rawAccent, bool muted)
    {
        var accent = muted ? Color.FromArgb(255, 118, 118) : EnhanceVibrancy(rawAccent);
        var bounds = new RectangleF(6f, 6f, 88f, 88f);
        using var squircle = CreateSquirclePath(bounds, 4.6);

        // Deep Wolarin obsidian tinted subtly with device color
        using (var baseFill = new LinearGradientBrush(
                   new PointF(10f, 6f),
                   new PointF(90f, 94f),
                   Blend(Color.FromArgb(255, 20, 25, 44), accent, 0.28f),
                   Color.FromArgb(255, 9, 11, 18)))
        {
            g.FillPath(baseFill, squircle);
        }

        var saved = g.Save();
        g.SetClip(squircle);
        DrawRadialOrb(g, new RectangleF(10f, -12f, 88f, 82f), Color.FromArgb(170, accent.R, accent.G, accent.B));
        g.Restore(saved);

        DrawSoftGlassSheen(g, squircle, bounds, rimAlphaTop: 175, tintRim: accent);

        // Wolarin W wave glowing from platinum white -> active device color
        DrawWolarinWaveStroke(
            g,
            Color.FromArgb(255, 245, 247, 255),
            Blend(accent, Color.White, 0.25f),
            strokeWidth: 12.2f,
            withShadow: true);

        if (muted)
            DrawMuteBadge(g);
    }

    private static void DrawWolarinGlassSquircle(Graphics g, DeviceGlyph glyph, Color rawAccent, bool muted)
    {
        var accent = muted ? Color.FromArgb(232, 74, 84) : EnhanceVibrancy(rawAccent);
        var topColor = Blend(accent, Color.FromArgb(255, 242, 244, 252), 0.30f);
        var bottomColor = Blend(accent, Color.FromArgb(255, 7, 8, 12), 0.42f);

        using (var shadowPath = CreateSquirclePath(new RectangleF(7f, 10f, 86f, 85f), 4.6))
        using (var shadowBrush = new SolidBrush(Color.FromArgb(72, 0, 0, 0)))
            g.FillPath(shadowBrush, shadowPath);

        var bounds = new RectangleF(7f, 6f, 86f, 86f);
        using var squircle = CreateSquirclePath(bounds, 4.6);

        using (var fill = new LinearGradientBrush(
                   new PointF(14f, 6f),
                   new PointF(86f, 92f),
                   topColor,
                   bottomColor))
        {
            fill.InterpolationColors = new ColorBlend
            {
                Colors = [topColor, accent, bottomColor],
                Positions = [0f, 0.48f, 1f]
            };
            g.FillPath(fill, squircle);
        }

        DrawSoftGlassSheen(g, squircle, bounds, rimAlphaTop: 185);
        DrawGlyph(g, glyph, Color.FromArgb(255, 246, 248, 255), muted: false, glyphScale: 0.94f, withShadow: true);

        if (muted)
            DrawMuteBadge(g);
    }

    private static void DrawMinimalGlow(Graphics g, DeviceGlyph glyph, Color rawAccent, bool muted, bool lightTaskbar)
    {
        var accent = muted ? Color.FromArgb(255, 92, 92) : EnhanceVibrancy(rawAccent);
        var glyphColor = lightTaskbar ? Color.FromArgb(240, 18, 21, 31) : Color.FromArgb(252, 242, 244, 252);

        var state = g.Save();
        g.TranslateTransform(-4f, -3f);
        DrawGlyph(g, glyph, glyphColor, muted: false, glyphScale: 1.04f, withShadow: !lightTaskbar);
        g.Restore(state);

        var cx = 77f;
        var cy = 77f;
        DrawRadialOrb(g, new RectangleF(cx - 21f, cy - 21f, 42f, 42f), Color.FromArgb(150, accent.R, accent.G, accent.B));

        var dotRect = new RectangleF(cx - 14.5f, cy - 14.5f, 29f, 29f);
        using (var dotGrad = new LinearGradientBrush(
                   new PointF(dotRect.Left, dotRect.Top),
                   new PointF(dotRect.Right, dotRect.Bottom),
                   Blend(accent, Color.White, 0.30f),
                   Blend(accent, Color.Black, 0.22f)))
        {
            g.FillEllipse(dotGrad, dotRect);
        }

        using var rim = new Pen(Color.FromArgb(215, 255, 255, 255), 3.0f);
        g.DrawEllipse(rim, dotRect);

        if (muted)
        {
            using var xPen = new Pen(Color.White, 4.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(xPen, cx - 5.5f, cy - 5.5f, cx + 5.5f, cy + 5.5f);
            g.DrawLine(xPen, cx + 5.5f, cy - 5.5f, cx - 5.5f, cy + 5.5f);
        }
    }

    private static void DrawWolarinWaveStroke(Graphics g, Color startColor, Color endColor, float strokeWidth, bool withShadow)
    {
        // Map Wolarin's canonical 120x120 SVG path into our 100x100 canvas with balanced inner breathing room
        // M14,40 C26,40 30,90 40,90 C52,90 54,40 60,40 C66,40 68,90 80,90 C90,90 94,40 106,40
        using var path = new GraphicsPath();
        PointF Map(float x, float y) => new(19f + (x - 14f) * 0.674f, 35f + (y - 40f) * 0.62f);

        path.AddBezier(Map(14, 40), Map(26, 40), Map(30, 90), Map(40, 90));
        path.AddBezier(Map(40, 90), Map(52, 90), Map(54, 40), Map(60, 40));
        path.AddBezier(Map(60, 40), Map(66, 40), Map(68, 90), Map(80, 90));
        path.AddBezier(Map(80, 90), Map(90, 90), Map(94, 40), Map(106, 40));

        if (withShadow)
        {
            var sh = g.Save();
            g.TranslateTransform(0f, 3.0f);
            using var shPen = new Pen(Color.FromArgb(105, 0, 0, 0), strokeWidth + 1.4f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            g.DrawPath(shPen, path);
            g.Restore(sh);
        }

        // Span gradient well beyond round line caps (0..100) so GDI+ never wraps color on the end caps
        using var grad = new LinearGradientBrush(new PointF(0f, 50f), new PointF(100f, 50f), startColor, endColor)
        {
            WrapMode = WrapMode.TileFlipX
        };
        using var pen = new Pen(grad, strokeWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawPath(pen, path);
    }

    private static void DrawSoftGlassSheen(Graphics g, GraphicsPath squircle, RectangleF bounds, int rimAlphaTop, Color? tintRim = null)
    {
        var saved = g.Save();
        g.SetClip(squircle);

        var sheenRect = new RectangleF(bounds.Left - 8f, bounds.Top - 18f, bounds.Width + 16f, bounds.Height * 0.62f);
        using (var sheen = new LinearGradientBrush(
                   new PointF(bounds.Left, bounds.Top),
                   new PointF(bounds.Left, bounds.Top + bounds.Height * 0.46f),
                   Color.FromArgb(72, 255, 255, 255),
                   Color.FromArgb(0, 255, 255, 255)))
        {
            g.FillEllipse(sheen, sheenRect);
        }

        DrawRadialOrb(
            g,
            new RectangleF(bounds.Left + 8f, bounds.Bottom - 36f, bounds.Width - 16f, 44f),
            Color.FromArgb(58, 220, 225, 255));

        g.Restore(saved);

        var rimTop = tintRim.HasValue
            ? Color.FromArgb(rimAlphaTop, Blend(tintRim.Value, Color.White, 0.65f))
            : Color.FromArgb(rimAlphaTop, 255, 255, 255);
        using var rimBrush = new LinearGradientBrush(
            new PointF(bounds.Left, bounds.Top),
            new PointF(bounds.Left, bounds.Bottom),
            rimTop,
            Color.FromArgb(40, 255, 255, 255));
        using var rimPen = new Pen(rimBrush, 3.0f);
        g.DrawPath(rimPen, squircle);
    }

    private static void DrawRadialOrb(Graphics g, RectangleF rect, Color centerColor)
    {
        using var p = new GraphicsPath();
        p.AddEllipse(rect);
        using var pgb = new PathGradientBrush(p)
        {
            CenterColor = centerColor,
            SurroundColors = [Color.FromArgb(0, centerColor.R, centerColor.G, centerColor.B)]
        };
        g.FillPath(pgb, p);
    }

    private static void DrawMuteBadge(Graphics g)
    {
        var rect = new RectangleF(58f, 58f, 36f, 36f);
        using (var bg = new SolidBrush(Color.FromArgb(255, 240, 78, 86)))
            g.FillEllipse(bg, rect);
        using (var ring = new Pen(Color.FromArgb(230, 255, 255, 255), 3.4f))
            g.DrawEllipse(ring, rect);
        using var xPen = new Pen(Color.White, 5.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(xPen, 70f, 70f, 82f, 82f);
        g.DrawLine(xPen, 82f, 70f, 70f, 82f);
    }

    private static void DrawGlyph(Graphics g, DeviceGlyph glyph, Color color, bool muted, float glyphScale, bool withShadow)
    {
        var saved = g.Save();
        g.TranslateTransform(50f, 50f);
        g.ScaleTransform(glyphScale, glyphScale);
        g.TranslateTransform(-50f, -50f);

        if (withShadow)
        {
            var sh = g.Save();
            g.TranslateTransform(0f, 2.8f);
            DrawGlyphCore(g, glyph, Color.FromArgb(85, 0, 0, 0), muted);
            g.Restore(sh);
        }

        DrawGlyphCore(g, glyph, color, muted);
        g.Restore(saved);
    }

    private static void DrawGlyphCore(Graphics g, DeviceGlyph glyph, Color color, bool muted)
    {
        using var fill = new SolidBrush(color);
        using var pen = new Pen(color, 7.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var thinPen = new Pen(color, 6.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        switch (glyph)
        {
            case DeviceGlyph.Headphones:
            case DeviceGlyph.Headset:
                g.DrawArc(pen, 24f, 24f, 52f, 52f, 180f, 180f);
                FillPill(g, fill, new RectangleF(20f, 47f, 14f, 25f), 6.5f);
                FillPill(g, fill, new RectangleF(66f, 47f, 14f, 25f), 6.5f);
                if (glyph == DeviceGlyph.Headset)
                {
                    g.DrawArc(thinPen, 48f, 56f, 26f, 24f, 0f, 95f);
                    g.FillEllipse(fill, 48f, 75f, 10f, 8f);
                }
                break;

            case DeviceGlyph.Earbuds:
                g.FillEllipse(fill, 20f, 25f, 24f, 23f);
                FillPill(g, fill, new RectangleF(28f, 41f, 10.5f, 33f), 5.2f);
                g.FillEllipse(fill, 56f, 25f, 24f, 23f);
                FillPill(g, fill, new RectangleF(61.5f, 41f, 10.5f, 33f), 5.2f);
                break;

            case DeviceGlyph.Monitor:
                using (var monitorPen = new Pen(color, 6.8f) { LineJoin = LineJoin.Round })
                using (var frame = RoundedRectPath(new RectangleF(21f, 24f, 58f, 39f), 7f))
                    g.DrawPath(monitorPen, frame);
                g.DrawLine(pen, 50f, 64f, 50f, 75f);
                g.DrawLine(pen, 35f, 76f, 65f, 76f);
                break;

            case DeviceGlyph.UsbDac:
                FillPill(g, fill, new RectangleF(24f, 36f, 12f, 28f), 6f);
                FillPill(g, fill, new RectangleF(44f, 22f, 12f, 56f), 6f);
                FillPill(g, fill, new RectangleF(64f, 32f, 12f, 36f), 6f);
                break;

            case DeviceGlyph.Microphone:
                FillPill(g, fill, new RectangleF(39f, 20f, 22f, 37f), 11f);
                g.DrawArc(pen, 30f, 33f, 40f, 36f, 0f, 180f);
                g.DrawLine(pen, 50f, 70f, 50f, 80f);
                g.DrawLine(pen, 37f, 80f, 63f, 80f);
                break;

            default:
                using (var body = new GraphicsPath())
                {
                    body.AddPolygon([
                        new PointF(21f, 40f),
                        new PointF(35f, 40f),
                        new PointF(53f, 25f),
                        new PointF(53f, 75f),
                        new PointF(35f, 60f),
                        new PointF(21f, 60f)
                    ]);
                    g.FillPath(fill, body);
                    using var bodyRound = new Pen(color, 4.5f) { LineJoin = LineJoin.Round };
                    g.DrawPath(bodyRound, body);
                }
                if (!muted)
                {
                    g.DrawArc(thinPen, 52f, 35f, 18f, 30f, -55f, 110f);
                    using var outerWave = new Pen(Color.FromArgb((int)(color.A * 0.82f), color.R, color.G, color.B), 5.6f)
                    {
                        StartCap = LineCap.Round,
                        EndCap = LineCap.Round
                    };
                    g.DrawArc(outerWave, 52f, 25f, 29f, 50f, -54f, 108f);
                }
                break;
        }
    }

    private static GraphicsPath CreateSquirclePath(RectangleF rect, double exponent)
    {
        var path = new GraphicsPath();
        const int steps = 72;
        var points = new PointF[steps];
        var cx = rect.Left + rect.Width / 2f;
        var cy = rect.Top + rect.Height / 2f;
        var rx = rect.Width / 2f;
        var ry = rect.Height / 2f;
        var invExp = 2.0 / exponent;

        for (var i = 0; i < steps; i++)
        {
            var angle = (2.0 * Math.PI * i) / steps;
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            var x = Math.Sign(cos) * Math.Pow(Math.Abs(cos), invExp) * rx + cx;
            var y = Math.Sign(sin) * Math.Pow(Math.Abs(sin), invExp) * ry + cy;
            points[i] = new PointF((float)x, (float)y);
        }

        path.AddClosedCurve(points, 0.12f);
        return path;
    }

    private static GraphicsPath RoundedRectPath(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void FillPill(Graphics g, Brush brush, RectangleF bounds, float radius)
    {
        using var path = RoundedRectPath(bounds, radius);
        g.FillPath(brush, path);
    }

    private static Bitmap Downsample(Bitmap source, int targetSize)
    {
        var result = new Bitmap(targetSize, targetSize, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(result);
        ConfigureHighQuality(g);
        g.Clear(Color.Transparent);
        g.DrawImage(source, new Rectangle(0, 0, targetSize, targetSize), new Rectangle(0, 0, source.Width, source.Height), GraphicsUnit.Pixel);
        return result;
    }

    private static void ConfigureHighQuality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    private static Color EnhanceVibrancy(Color c)
    {
        var luma = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        if (luma < 0.24)
            return Blend(c, Color.FromArgb(Math.Min(255, c.R + 65), Math.Min(255, c.G + 85), Math.Min(255, c.B + 95)), 0.38f);
        return c;
    }

    private static Color Blend(Color a, Color b, float amount)
    {
        var t = Math.Clamp(amount, 0f, 1f);
        return Color.FromArgb(
            255,
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    private static bool IsTaskbarLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch
        {
            return false;
        }
    }
}
