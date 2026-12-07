using System.IO;
using System.Runtime.InteropServices;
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
    private static readonly string GeneratedCoverDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispLauncher", "covers-v2");
    private static bool _cacheCleanupDone;

    public static ImageSource? GetIcon(string? path, bool force = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (!force && IconCache.TryGetValue(path, out var cached)) return cached;

        ImageSource? result = null;
        try
        {
            var ext = Path.GetExtension(path);
            var target = path;
            if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            {
                var resolved = ResolveShortcutTarget(path);
                if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved)) target = resolved;
            }

            if (File.Exists(target)) result = ExtractJumboIcon(target) ?? ExtractIcon(target);
            if (result is null && File.Exists(path)) result = ExtractIcon(path);
        }
        catch { result = null; }

        if (result is not null) result.Freeze();
        IconCache[path] = result;
        return result;
    }

    public static ImageSource? GetCover(LibraryItem item, bool force = false)
    {
        EnsureCacheCleanup();
        var key = item.CoverImagePath ?? $"generated:{item.Title}:{item.Platform}:{item.Kind}";
        if (!force && CoverCache.TryGetValue(key, out var cached)) return cached;

        ImageSource? cover = null;
        if (!string.IsNullOrWhiteSpace(item.CoverImagePath) && File.Exists(item.CoverImagePath))
        {
            cover = LoadBitmap(item.CoverImagePath, 600);
        }

        if (cover is null)
        {
            var disk = GetGeneratedCoverPath(item);
            if (!force && File.Exists(disk))
                cover = LoadBitmap(disk, 600);
            if (cover is null)
            {
                cover = GenerateCover(item);
                TrySavePng(cover, disk);
            }
        }

        if (cover is not null) cover.Freeze();
        CoverCache[key] = cover;
        return cover;
    }

    public static void InvalidateCover(LibraryItem item)
    {
        var key = item.CoverImagePath ?? $"generated:{item.Title}:{item.Platform}:{item.Kind}";
        CoverCache.Remove(key);
        var disk = GetGeneratedCoverPath(item);
        try { if (File.Exists(disk)) File.Delete(disk); } catch { }
    }

    private static void EnsureCacheCleanup()
    {
        if (_cacheCleanupDone) return;
        _cacheCleanupDone = true;
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispLauncher");
            Directory.CreateDirectory(root);
            var marker = Path.Combine(root, ".covers-v2-migrated");
            if (File.Exists(marker)) return;

            // Remove old generated cover caches (v1) to force premium regeneration
            var oldDir = Path.Combine(root, "covers");
            if (Directory.Exists(oldDir))
            {
                try { Directory.Delete(oldDir, true); } catch { }
            }
            // Also remove legacy cache files in appdata root if any
            foreach (var file in Directory.GetFiles(root, "*.cover.png", SearchOption.TopDirectoryOnly))
            {
                try { File.Delete(file); } catch { }
            }
            Directory.CreateDirectory(GeneratedCoverDir);
            File.WriteAllText(marker, DateTime.UtcNow.ToString("o"));
        }
        catch { }
    }

    private static string GetGeneratedCoverPath(LibraryItem item)
    {
        Directory.CreateDirectory(GeneratedCoverDir);
        var name = SanitizeFileName($"{item.Platform}_{item.Title}");
        if (name.Length > 80) name = name[..80];
        return Path.Combine(GeneratedCoverDir, name + ".png");
    }

    private static void TrySavePng(ImageSource? source, string path)
    {
        try
        {
            if (source is not BitmapSource bmp) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            encoder.Save(fs);
        }
        catch { }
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
        catch { return null; }
    }

    private static ImageSource? ExtractJumboIcon(string path)
    {
        // SHGetImageList (SHIL_JUMBO = 0x4) for 256x256 icons
        try
        {
            var shinfo = new SHFILEINFO();
            var flags = SHGFI_SYSICONINDEX;
            var res = SHGetFileInfo(path, 0, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
            if (res == IntPtr.Zero) return null;

            var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"); // IImageList
            int hr = SHGetImageList(SHIL_JUMBO, ref iid, out var imageListPtr);
            if (hr != 0 || imageListPtr == IntPtr.Zero) return null;

            try
            {
                // IImageList::GetIcon is vtable index 10
                IntPtr hIcon = IntPtr.Zero;
                var vtable = Marshal.ReadIntPtr(imageListPtr);
                var getIconPtr = Marshal.ReadIntPtr(vtable, IntPtr.Size * 10);
                var getIcon = Marshal.GetDelegateForFunctionPointer<ImageListGetIcon>(getIconPtr);
                hr = getIcon(imageListPtr, shinfo.iIcon, ILD_TRANSPARENT, out hIcon);
                if (hr != 0 || hIcon == IntPtr.Zero) return null;
                try
                {
                    using var icon = (Drawing.Icon)Drawing.Icon.FromHandle(hIcon).Clone();
                    using var bmp = icon.ToBitmap();
                    return ConvertBitmap(bmp);
                }
                finally { DestroyIcon(hIcon); }
            }
            finally
            {
                Marshal.Release(imageListPtr);
            }
        }
        catch { return null; }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ImageListGetIcon(IntPtr self, int i, int flags, out IntPtr picon);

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
        finally { NativeMethods.DeleteObject(hBitmap); }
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
        catch { return null; }
    }

    public static ImageSource GenerateCover(LibraryItem item)
    {
        const int width = 600;
        const int height = 800; // 3:4 poster
        var icon = item.IconImage ?? GetIcon(item.ExecutablePath);
        var baseColor = icon is not null ? ExtractDominantColor(icon) : ColorFromString(item.Title);
        var accent = Saturate(Lighten(baseColor, 0.10), 0.15);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var rect = new Rect(0, 0, width, height);

            // Premium dark mesh background
            var bg = new LinearGradientBrush(MediaColor.FromRgb(0x18, 0x1C, 0x24), MediaColor.FromRgb(0x0F, 0x11, 0x17), new System.Windows.Point(0, 0), new System.Windows.Point(0.8, 1));
            dc.DrawRectangle(bg, null, rect);

            // Subtle color glow (max ~22% opacity)
            DrawGlow(dc, new System.Windows.Point(width * 0.35, height * 0.34), width * 0.55, accent, 0.22);
            DrawGlow(dc, new System.Windows.Point(width * 0.78, height * 0.78), width * 0.45, Darken(accent, 0.15), 0.12);

            // Soft top sheen
            var sheen = new LinearGradientBrush(MediaColor.FromArgb(28, 255, 255, 255), MediaColor.FromArgb(0, 255, 255, 255), new System.Windows.Point(0.2, 0), new System.Windows.Point(0.6, 0.6));
            dc.DrawRectangle(sheen, null, rect);

            // Fine geometric grid
            var gridPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(10, 255, 255, 255)), 1);
            gridPen.Freeze();
            for (int x = 0; x < width; x += 60) dc.DrawLine(gridPen, new System.Windows.Point(x, 0), new System.Windows.Point(x, height));
            for (int y = 0; y < height; y += 60) dc.DrawLine(gridPen, new System.Windows.Point(0, y), new System.Windows.Point(width, y));

            // Accent line
            var lineBrush = new LinearGradientBrush(MediaColor.FromArgb(0, accent.R, accent.G, accent.B), MediaColor.FromArgb(90, accent.R, accent.G, accent.B), new System.Windows.Point(0, 0), new System.Windows.Point(1, 0));
            lineBrush.GradientStops.Add(new GradientStop(MediaColor.FromArgb(0, accent.R, accent.G, accent.B), 1));
            dc.DrawRectangle(lineBrush, null, new Rect(60, height * 0.60, width - 120, 1.5));

            // Icon with shadow
            if (icon is not null)
            {
                double iconSize = 128;
                var iconRect = new Rect((width - iconSize) / 2, (height - iconSize) / 2 - 70, iconSize, iconSize);
                DrawGlow(dc, new System.Windows.Point(iconRect.Left + iconSize / 2, iconRect.Top + iconSize / 2 + 10), iconSize * 0.75, Colors.Black, 0.35);
                dc.DrawImage(icon, iconRect);
            }
            else
            {
                var initial = string.IsNullOrWhiteSpace(item.Title) ? "?" : item.Title.Trim()[..1].ToUpperInvariant();
                var glyph = new FormattedText(initial, System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight,
                    new Typeface(new System.Windows.Media.FontFamily("Segoe UI Variable Display"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    180, new SolidColorBrush(MediaColor.FromArgb(210, 255, 255, 255)), 1.25);
                dc.DrawText(glyph, new System.Windows.Point((width - glyph.Width) / 2, (height - glyph.Height) / 2 - 110));
            }

            // App name as poster typography
            var title = TrimTitle(item.Title, 42);
            var titleText = new FormattedText(title, System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface(new System.Windows.Media.FontFamily("Segoe UI Variable Display"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                34, System.Windows.Media.Brushes.White, 1.25);
            titleText.MaxTextWidth = width - 100;
            titleText.MaxTextHeight = 110;
            titleText.TextAlignment = TextAlignment.Center;
            titleText.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(titleText, new System.Windows.Point(50, (height / 2) + 90));

            // Small subtitle (no "Windows" pill)
            var sub = (item.Kind == LibraryKind.CrispSuite) ? "CRISPSUITE" : (item.Platform == "Windows" ? "APP" : item.Platform.ToUpperInvariant());
            var subText = new FormattedText(sub, System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface(new System.Windows.Media.FontFamily("Segoe UI Variable Display"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal),
                16, new SolidColorBrush(MediaColor.FromArgb(170, 220, 225, 235)), 1.25);
            subText.MaxTextWidth = width - 100;
            subText.TextAlignment = TextAlignment.Center;
            dc.DrawText(subText, new System.Windows.Point(50, (height / 2) + 150));

            // Bottom vignette
            var vignette = new RadialGradientBrush(MediaColor.FromArgb(0, 0, 0, 0), MediaColor.FromArgb(90, 0, 0, 0));
            vignette.GradientOrigin = new System.Windows.Point(0.5, 0.35);
            vignette.Center = new System.Windows.Point(0.5, 0.5);
            vignette.RadiusX = 0.85; vignette.RadiusY = 0.85;
            dc.DrawRectangle(vignette, null, rect);

            // Border
            dc.DrawRectangle(null, new MediaPen(new SolidColorBrush(MediaColor.FromArgb(28, 255, 255, 255)), 1), new Rect(0.5, 0.5, width - 1, height - 1));
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    private static void DrawGlow(DrawingContext dc, System.Windows.Point center, double radius, MediaColor color, double opacity)
    {
        var brush = new RadialGradientBrush(MediaColor.FromArgb((byte)(255 * opacity), color.R, color.G, color.B), MediaColor.FromArgb(0, color.R, color.G, color.B));
        brush.Freeze();
        dc.DrawEllipse(brush, null, center, radius, radius);
    }

    private static MediaColor ExtractDominantColor(ImageSource source)
    {
        try
        {
            var bmp = ToBitmapSource(source);
            if (bmp is null) return MediaColor.FromRgb(60, 100, 160);
            var formatted = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int width = formatted.PixelWidth; int height = formatted.PixelHeight; int stride = width * 4;
            var pixels = new byte[stride * height];
            formatted.CopyPixels(pixels, stride, 0);
            long r = 0, g = 0, b = 0, count = 0;
            for (int y = 0; y < height; y += Math.Max(1, height / 48))
            for (int x = 0; x < width; x += Math.Max(1, width / 48))
            {
                int i = y * stride + x * 4;
                byte bb = pixels[i]; byte gg = pixels[i + 1]; byte rr = pixels[i + 2]; byte aa = pixels[i + 3];
                if (aa < 40) continue;
                var max = Math.Max(rr, Math.Max(gg, bb)); var min = Math.Min(rr, Math.Min(gg, bb));
                if (max < 35) continue; // too dark
                if (max - min < 15) continue; // gray
                r += rr; g += gg; b += bb; count++;
            }
            if (count == 0) return MediaColor.FromRgb(60, 100, 160);
            return MediaColor.FromRgb((byte)(r / count), (byte)(g / count), (byte)(b / count));
        }
        catch { return MediaColor.FromRgb(60, 100, 160); }
    }

    private static BitmapSource? ToBitmapSource(ImageSource source)
    {
        if (source is BitmapSource bs) return bs;
        var rect = new Rect(0, 0, source.Width, source.Height);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawImage(source, rect);
        var rtb = new RenderTargetBitmap(Math.Max(1, (int)source.Width), Math.Max(1, (int)source.Height), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return rtb;
    }

    private static MediaColor ColorFromString(string text)
    {
        uint hash = 2166136261;
        foreach (char c in text.ToLowerInvariant()) { hash ^= c; hash *= 16777619; }
        byte r = (byte)(50 + (hash & 0x5F));
        byte g = (byte)(70 + ((hash >> 8) & 0x5F));
        byte b = (byte)(110 + ((hash >> 16) & 0x5F));
        return MediaColor.FromRgb(r, g, b);
    }

    private static MediaColor Lighten(MediaColor c, double amount) { byte L(byte v) => (byte)Math.Clamp(v + (255 - v) * amount, 0, 255); return MediaColor.FromRgb(L(c.R), L(c.G), L(c.B)); }
    private static MediaColor Darken(MediaColor c, double amount) { byte D(byte v) => (byte)Math.Clamp(v * (1 - amount), 0, 255); return MediaColor.FromRgb(D(c.R), D(c.G), D(c.B)); }
    private static MediaColor Saturate(MediaColor c, double amount)
    {
        double l = (c.R + c.G + c.B) / 3.0;
        byte S(byte v) => (byte)Math.Clamp(l + (v - l) * (1 + amount), 0, 255);
        return MediaColor.FromRgb(S(c.R), S(c.G), S(c.B));
    }

    private static string TrimTitle(string title, int max)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Unbenannt";
        return title.Length <= max ? title : title[..max].TrimEnd() + "…";
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray();
        return new string(chars).Trim();
    }

    private static string? ResolveShortcutTarget(string lnkPath)
    {
        try
        {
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
                if (Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
            }
        }
        catch { return null; }
    }

    private const uint SHGFI_SYSICONINDEX = 0x000004000;
    private const int SHIL_JUMBO = 0x4;
    private const int ILD_TRANSPARENT = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll", EntryPoint = "#727")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IntPtr ppvObj);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static class NativeMethods
    {
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
    }
}
