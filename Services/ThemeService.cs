using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace CrispLauncher.Services;

public enum AppTheme { Dark, Light, System }

public sealed class ThemePalette
{
    public Color Bg { get; init; }
    public Color Bg2 { get; init; }
    public Color Surface { get; init; }
    public Color SurfaceHover { get; init; }
    public Color Border { get; init; }
    public Color Text { get; init; }
    public Color Text2 { get; init; }
    public Color Muted { get; init; }
    public Color Accent { get; init; }
    public Color AccentSoft { get; init; }
    public Color Success { get; init; }
    public Color Danger { get; init; }
    public string Name { get; init; } = "Dark";
    public bool IsDark { get; init; } = true;
}

public static class ThemeService
{
    public static ThemePalette Current { get; private set; } = Dark();
    public static event Action? ThemeChanged;

    public static AppTheme Parse(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        "light" => AppTheme.Light,
        "system" => AppTheme.System,
        _ => AppTheme.Dark
    };

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            if (value is int i) return i == 0;
        }
        catch { }
        return true;
    }

    public static bool IsDark(AppTheme theme) => theme == AppTheme.Dark || (theme == AppTheme.System && IsSystemDark());

    public static ThemePalette Dark() => new()
    {
        Name = "Dark", IsDark = true,
        Bg = C("#111214"), Bg2 = C("#181A1E"), Surface = C("#1D1F24"), SurfaceHover = C("#25282F"),
        Border = C("#2C2F36"), Text = C("#F5F6F7"), Text2 = C("#C8CBD2"), Muted = C("#8B909A"),
        Accent = C("#2DA8FF"), AccentSoft = C("#1A2DA8FF"), Success = C("#3DDC97"), Danger = C("#FF5F6D")
    };

    public static ThemePalette Light() => new()
    {
        Name = "Light", IsDark = false,
        Bg = C("#F5F5F7"), Bg2 = C("#FFFFFF"), Surface = C("#FFFFFF"), SurfaceHover = C("#F0F0F3"),
        Border = C("#E1E1E6"), Text = C("#1D1D1F"), Text2 = C("#515156"), Muted = C("#7A7A82"),
        Accent = C("#007AFF"), AccentSoft = C("#1A007AFF"), Success = C("#1E9E63"), Danger = C("#D70015")
    };

    public static ThemePalette MidnightOled() => new()
    {
        Name = "Midnight OLED", IsDark = true,
        Bg = C("#000000"), Bg2 = C("#050505"), Surface = C("#0A0A0A"), SurfaceHover = C("#141414"),
        Border = C("#1E1E1E"), Text = C("#F5F5F5"), Text2 = C("#CFCFCF"), Muted = C("#8A8A8A"),
        Accent = C("#00E5FF"), AccentSoft = C("#1A00E5FF"), Success = C("#39FFB6"), Danger = C("#FF5F6D")
    };

    public static ThemePalette ArcticFrost() => new()
    {
        Name = "Arctic Frost", IsDark = false,
        Bg = C("#EEF5FB"), Bg2 = C("#F7FBFF"), Surface = C("#FFFFFF"), SurfaceHover = C("#EDF6FF"),
        Border = C("#D5E6F5"), Text = C("#152033"), Text2 = C("#415A75"), Muted = C("#6C819A"),
        Accent = C("#0A84D6"), AccentSoft = C("#1A0A84D6"), Success = C("#1E9E63"), Danger = C("#D64545")
    };

    public static void Apply(AppTheme theme, ThemePalette? overridePalette = null)
    {
        Current = overridePalette ?? (IsDark(theme) ? Dark() : Light());
        ThemeChanged?.Invoke();
    }

    public static ThemePalette? PaletteFromPayload(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var r = doc.RootElement;
            string? name = r.TryGetProperty("name", out var n) ? n.GetString() : null;
            string bg = Get(r, "bg", "#111214");
            string surface = Get(r, "surface", "#1D1F24");
            string accent = Get(r, "accent", "#2DA8FF");
            string text = Get(r, "text", "#F5F5F5");
            string? bg2 = r.TryGetProperty("bg2", out var b2) ? b2.GetString() : null;
            string? border = r.TryGetProperty("border", out var bo) ? bo.GetString() : null;
            string? muted = r.TryGetProperty("muted", out var mu) ? mu.GetString() : null;
            var bgC = C(bg); var surfaceC = C(surface); var accentC = C(accent); var textC = C(text);
            bool dark = (bgC.R + bgC.G + bgC.B) / 3 < 140;
            return new ThemePalette
            {
                Name = name ?? "Custom", IsDark = dark,
                Bg = bgC,
                Bg2 = bg2 is not null ? C(bg2) : (dark ? ControlPaint.Light(bgC, 0.08f) : ControlPaint.Dark(bgC, 0.03f)),
                Surface = surfaceC,
                SurfaceHover = dark ? ControlPaint.Light(surfaceC, 0.08f) : ControlPaint.Dark(surfaceC, 0.03f),
                Border = border is not null ? C(border) : (dark ? ControlPaint.Light(surfaceC, 0.18f) : ControlPaint.Dark(surfaceC, 0.08f)),
                Text = textC,
                Text2 = dark ? ControlPaint.Dark(textC, 0.18f) : ControlPaint.Light(textC, 0.35f),
                Muted = muted is not null ? C(muted) : (dark ? ControlPaint.Dark(textC, 0.45f) : ControlPaint.Light(textC, 0.55f)),
                Accent = accentC,
                AccentSoft = Color.FromArgb(40, accentC),
                Success = C("#3DDC97"),
                Danger = C("#FF5F6D")
            };
        }
        catch { return null; }
    }

    private static string Get(System.Text.Json.JsonElement r, string k, string def)
        => r.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? (v.GetString() ?? def) : def;

    public static Color C(string hex)
    {
        try { return ColorTranslator.FromHtml(hex); } catch { return Color.Magenta; }
    }

    public static void ApplyTitleBar(Form form, bool dark)
    {
        try
        {
            var hwnd = form.Handle;
            int useDark = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));
            int caption = dark ? ColorToInt(Current.Bg) : ColorToInt(Current.Bg);
            int border = dark ? ColorToInt(Current.Border) : ColorToInt(Current.Border);
            _ = DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));
            int preference = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
        }
        catch { }
    }

    private static int ColorToInt(Color c) => c.R | (c.G << 8) | (c.B << 16);
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
