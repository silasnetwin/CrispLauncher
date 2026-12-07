using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispLauncher.Models;
using Drawing = System.Drawing;
using MediaColor = System.Windows.Media.Color;
using MediaPen = System.Windows.Media.Pen;

namespace CrispLauncher.Services;

public static class CoverService
{
    private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, ImageSource?> CoverCache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? GetIcon(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (IconCache.TryGetValue(path, out var cached)) return cached;

        ImageSource? result = null;
        try
        {
            var ext = Path.GetExtension(path);
            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            {
                // Try to resolve icon from shortcut target
                var target = ResolveShortcutTarget(path);
                if (!string.IsNullOrWhiteSpace(target) && File.Exists(target))
                {
                    result = ExtractIcon(target);
                }
            }

            if (result is null && File.Exists(path))
            {
                result = ExtractIcon(path);
            }
        }
        catch
        {
            result = null;
        }

        if (result is not null) result.Freeze();
        IconCache[path] = result;
        return result;
    }

    public static ImageSource? GetCover(LibraryItem item)
    {
        var key = item.CoverImagePath ?? $"generated:{item.Id}:{item.Title}:{item.Platform}";
        if (CoverCache.TryGetValue(key, out var cached)) return cached;

        ImageSource? cover = null;
        if (!string.IsNullOrWhiteSpace(item.CoverImagePath) && File.Exists(item.CoverImagePath))
        {
            cover = LoadBitmap(item.CoverImagePath, 600);
        }

        cover ??= GenerateCover(item);
        if (cover is not null) cover.Freeze();
        CoverCache[key] = cover;
        return cover;
    }

    private static ImageSource? ExtractIcon(string path)
    {
        try
        {
            using var icon = Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            using var bmp = icon.ToBitmap();
            return ConvertBitmap(bmp);
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource ConvertBitmap(Drawing.Bitmap bitmap)
    {
        var hBitmap = bitmap.GetHbitmap();
        try
        {
            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            NativeMethods.DeleteObject(hBitmap);
        }
    }

    public static ImageSource? LoadBitmap(string path, int decodeWidth)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.DecodePixelWidth = decodeWidth;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static ImageSource GenerateCover(LibraryItem item)
    {
        const int width = 600;
        const int height = 900;
        var icon = item.IconImage ?? GetIcon(item.ExecutablePath);
        var baseColor = icon is not null ? ExtractDominantColor(icon) : ColorFromString(item.Title);
        var c1 = Lighten(baseColor, 0.18);
        var c2 = Darken(baseColor, 0.55);
        var c3 = Darken(baseColor, 0.78);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var rect = new Rect(0, 0, width, height);
            // Background gradient
            var bg = new LinearGradientBrush(c1, c3, new System.Windows.Point(0, 0), new System.Windows.Point(0.9, 1));
            bg.GradientStops.Add(new GradientStop(c2, 0.55));
            dc.DrawRoundedRectangle(bg, null, rect, 0, 0);

            // Soft glow blobs
            DrawGlow(dc, new System.Windows.Point(width * 0.25, height * 0.2), width * 0.45, Lighten(baseColor, 0.35), 0.22);
            DrawGlow(dc, new System.Windows.Point(width * 0.8, height * 0.75), width * 0.55, Darken(baseColor, 0.2), 0.18);

            // Subtle grid/noise overlay
            var overlay = new LinearGradientBrush(
                MediaColor.FromArgb(40, 255, 255, 255),
                MediaColor.FromArgb(0, 255, 255, 255),
                new System.Windows.Point(0, 0), new System.Windows.Point(0.3, 1));
            dc.DrawRectangle(overlay, null, rect);

            // Center icon
            if (icon is not null)
            {
                double iconSize = 220;
                var iconRect = new Rect((width - iconSize) / 2, (height - iconSize) / 2 - 60, iconSize, iconSize);
                // shadow
                DrawGlow(dc, new System.Windows.Point(width / 2, height / 2 - 60 + iconSize / 2), iconSize * 0.75, Colors.Black, 0.35);
                dc.DrawImage(icon, iconRect);
            }
            else
            {
                // Fallback glyph: big initial
                var initial = string.IsNullOrWhiteSpace(item.Title) ? "?" : item.Title.Trim()[..1].ToUpperInvariant();
                var text = new FormattedText(
                    initial,
                    System.Globalization.CultureInfo.CurrentCulture,
                    System.Windows.FlowDirection.LeftToRight,
                    new Typeface(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    220,
                    new SolidColorBrush(MediaColor.FromArgb(210, 255, 255, 255)),
                    1.25);
                dc.DrawText(text, new System.Windows.Point((width - text.Width) / 2, (height - text.Height) / 2 - 90));
            }

            // Bottom scrim for title readability
            var scrim = new LinearGradientBrush(
                MediaColor.FromArgb(0, 0, 0, 0),
                MediaColor.FromArgb(190, 0, 0, 0),
                new System.Windows.Point(0, 0.45), new System.Windows.Point(0, 1));
            dc.DrawRectangle(scrim, null, rect);

            // Title
            var title = TrimTitle(item.Title, 34);
            var titleText = new FormattedText(
                title,
                System.Globalization.CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight,
                new Typeface(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                42,
                System.Windows.Media.Brushes.White,
                1.25);
            titleText.MaxTextWidth = width - 80;
            titleText.MaxTextHeight = 120;
            titleText.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(titleText, new System.Windows.Point(40, height - 160));

            // Platform badge
            var badgeText = item.Platform.ToUpperInvariant();
            var badge = new FormattedText(
                badgeText,
                System.Globalization.CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight,
                new Typeface(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                20,
                new SolidColorBrush(MediaColor.FromArgb(230, 255, 255, 255)),
                1.25);
            double badgePadX = 14;
            double badgePadY = 8;
            var badgeRect = new Rect(40, height - 78, badge.Width + badgePadX * 2, badge.Height + badgePadY * 2);
            dc.DrawRoundedRectangle(new SolidColorBrush(MediaColor.FromArgb(55, 255, 255, 255)), new MediaPen(new SolidColorBrush(MediaColor.FromArgb(60, 255, 255, 255)), 1), badgeRect, 8, 8);
            dc.DrawText(badge, new System.Windows.Point(badgeRect.X + badgePadX, badgeRect.Y + badgePadY - 1));

            // Subtle border
            dc.DrawRoundedRectangle(null, new MediaPen(new SolidColorBrush(MediaColor.FromArgb(35, 255, 255, 255)), 2), new Rect(1, 1, width - 2, height - 2), 0, 0);
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private static void DrawGlow(DrawingContext dc, System.Windows.Point center, double radius, MediaColor color, double opacity)
    {
        var brush = new RadialGradientBrush(
            MediaColor.FromArgb((byte)(255 * opacity), color.R, color.G, color.B),
            MediaColor.FromArgb(0, color.R, color.G, color.B));
        brush.Freeze();
        dc.DrawEllipse(brush, null, center, radius, radius);
    }

    private static MediaColor ExtractDominantColor(ImageSource source)
    {
        try
        {
            var bmp = ToBitmapSource(source);
            if (bmp is null) return MediaColor.FromRgb(40, 80, 140);
            var formatted = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int width = formatted.PixelWidth;
            int height = formatted.PixelHeight;
            int stride = width * 4;
            var pixels = new byte[stride * height];
            formatted.CopyPixels(pixels, stride, 0);

            long r = 0, g = 0, b = 0, count = 0;
            for (int y = 0; y < height; y += Math.Max(1, height / 40))
            {
                for (int x = 0; x < width; x += Math.Max(1, width / 40))
                {
                    int i = y * stride + x * 4;
                    byte bb = pixels[i];
                    byte gg = pixels[i + 1];
                    byte rr = pixels[i + 2];
                    byte aa = pixels[i + 3];
                    if (aa < 40) continue;
                    // Skip near-white/near-black/gray pixels
                    var max = Math.Max(rr, Math.Max(gg, bb));
                    var min = Math.Min(rr, Math.Min(gg, bb));
                    if (max - min < 18) continue;
                    r += rr; g += gg; b += bb; count++;
                }
            }

            if (count == 0) return MediaColor.FromRgb(40, 80, 140);
            return MediaColor.FromRgb((byte)(r / count), (byte)(g / count), (byte)(b / count));
        }
        catch
        {
            return MediaColor.FromRgb(40, 80, 140);
        }
    }

    private static BitmapSource? ToBitmapSource(ImageSource source)
    {
        if (source is BitmapSource bs) return bs;
        var rect = new Rect(0, 0, source.Width, source.Height);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(source, rect);
        }
        var rtb = new RenderTargetBitmap(Math.Max(1, (int)source.Width), Math.Max(1, (int)source.Height), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return rtb;
    }

    private static MediaColor ColorFromString(string text)
    {
        // Deterministic pleasant color from title
        uint hash = 2166136261;
        foreach (char c in text.ToLowerInvariant())
        {
            hash ^= c;
            hash *= 16777619;
        }
        byte r = (byte)(60 + (hash & 0x7F));
        byte g = (byte)(60 + ((hash >> 8) & 0x7F));
        byte b = (byte)(80 + ((hash >> 16) & 0x7F));
        return MediaColor.FromRgb(r, g, b);
    }

    private static MediaColor Lighten(MediaColor c, double amount)
    {
        byte L(byte v) => (byte)Math.Clamp(v + (255 - v) * amount, 0, 255);
        return MediaColor.FromRgb(L(c.R), L(c.G), L(c.B));
    }

    private static MediaColor Darken(MediaColor c, double amount)
    {
        byte D(byte v) => (byte)Math.Clamp(v * (1 - amount), 0, 255);
        return MediaColor.FromRgb(D(c.R), D(c.G), D(c.B));
    }

    private static string TrimTitle(string title, int max)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Unbenannt";
        return title.Length <= max ? title : title[..max].TrimEnd() + "…";
    }

    private static string? ResolveShortcutTarget(string lnkPath)
    {
        try
        {
            // Minimal .lnk resolution via WScript.Shell COM (available on Windows)
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return null;
            object? shell = Activator.CreateInstance(shellType);
            if (shell is null) return null;
            try
            {
                var shortcut = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                if (shortcut is null) return null;
                var target = shortcut.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, shortcut, null) as string;
                return string.IsNullOrWhiteSpace(target) ? null : target;
            }
            finally
            {
                if (System.Runtime.InteropServices.Marshal.IsComObject(shell))
                {
                    System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
                }
            }
        }
        catch
        {
            return null;
        }
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);
    }
}



