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
    public Color BorderHover { get; init; }
    public Color TopHighlight { get; init; }
    public Color Text { get; init; }
    public Color Text2 { get; init; }
    public Color Muted { get; init; }
    public Color Accent { get; init; }
    public Color AccentSoft { get; init; }
    public Color Success { get; init; }
    public Color Danger { get; init; }
    public Color PrimaryBtn { get; init; }
    public Color PrimaryBtnHover { get; init; }
    public Color PrimaryBtnText { get; init; }
    public Color SecondaryBtn { get; init; }
    public Color SecondaryBtnBorder { get; init; }
    public Color SecondaryBtnText { get; init; }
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

    // Neutral Studio White (1:1 mirror with Dark)
    public static ThemePalette Light() => new()
    {
        Name = "Light", IsDark = false,
        Bg = C("#F5F5F7"),
        Bg2 = C("#FFFFFF"),
        Surface = C("#FFFFFF"),
        SurfaceHover = C("#FAFAFC"),
        Border = C("#E2E2E7"),
        BorderHover = C("#C7C7CC"),
        TopHighlight = C("#FFFFFF"),
        Text = C("#1D1D1F"),
        Text2 = C("#3A3A3C"),
        Muted = C("#6E6E73"),
        Accent = C("#1D1D1F"),
        AccentSoft = C("#141D1D1F"),
        Success = C("#248A5A"),
        Danger = C("#D64545"),
        PrimaryBtn = C("#1D1D1F"),
        PrimaryBtnHover = C("#3A3A3C"),
        PrimaryBtnText = C("#FFFFFF"),
        SecondaryBtn = C("#F2F2F7"),
        SecondaryBtnBorder = C("#D1D1D6"),
        SecondaryBtnText = C("#1D1D1F")
    };

    // Neutral Anthracite (1:1 mirror with Light, no blue tint)
    public static ThemePalette Dark() => new()
    {
        Name = "Dark", IsDark = true,
        Bg = C("#161618"),
        Bg2 = C("#1C1C1F"),
        Surface = C("#202024"),
        SurfaceHover = C("#26262B"),
        Border = C("#303036"),
        BorderHover = C("#44444C"),
        TopHighlight = C("#3C3C43"),
        Text = C("#F5F5F7"),
        Text2 = C("#D8D8DC"),
        Muted = C("#98989F"),
        Accent = C("#F5F5F7"),
        AccentSoft = C("#1AF5F5F7"),
        Success = C("#4CCB8A"),
        Danger = C("#F06A6A"),
        PrimaryBtn = C("#F5F5F7"),
        PrimaryBtnHover = C("#E5E5EA"),
        PrimaryBtnText = C("#161618"),
        SecondaryBtn = C("#2A2A2F"),
        SecondaryBtnBorder = C("#3A3A40"),
        SecondaryBtnText = C("#F5F5F7")
    };

    public static ThemePalette MidnightOled() => new()
    {
        Name = "Midnight OLED", IsDark = true,
        Bg = C("#000000"), Bg2 = C("#0A0A0A"), Surface = C("#111111"), SurfaceHover = C("#181818"),
        Border = C("#2A2A2A"), BorderHover = C("#3A3A3A"), TopHighlight = C("#3C3C3C"),
        Text = C("#F5F5F7"), Text2 = C("#D8D8DC"), Muted = C("#98989F"),
        Accent = C("#00E5FF"), AccentSoft = C("#1A00E5FF"), Success = C("#39FFB6"), Danger = C("#FF6B7A"),
        PrimaryBtn = C("#F5F5F7"), PrimaryBtnHover = C("#E5E5EA"), PrimaryBtnText = C("#0A0A0A"),
        SecondaryBtn = C("#1A1A1A"), SecondaryBtnBorder = C("#333333"), SecondaryBtnText = C("#F5F5F7")
    };

    public static ThemePalette ArcticFrost() => new()
    {
        Name = "Arctic Frost", IsDark = false,
        Bg = C("#EEF5FB"), Bg2 = C("#F7FBFF"), Surface = C("#FFFFFF"), SurfaceHover = C("#EDF6FF"),
        Border = C("#D5E6F5"), BorderHover = C("#A9C8E6"), TopHighlight = C("#FFFFFF"),
        Text = C("#152033"), Text2 = C("#415A75"), Muted = C("#6C819A"),
        Accent = C("#0A84D6"), AccentSoft = C("#1A0A84D6"), Success = C("#1E9E63"), Danger = C("#D64545"),
        PrimaryBtn = C("#152033"), PrimaryBtnHover = C("#24364D"), PrimaryBtnText = C("#F8FAFC"),
        SecondaryBtn = C("#F0F6FC"), SecondaryBtnBorder = C("#D5E6F5"), SecondaryBtnText = C("#415A75")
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
            string bg = Get(r, "bg", "#161618");
            string surface = Get(r, "surface", "#202024");
            string accent = Get(r, "accent", "#F5F5F7");
            string text = Get(r, "text", "#F5F5F7");
            string? bg2 = r.TryGetProperty("bg2", out var b2) ? b2.GetString() : null;
            string? border = r.TryGetProperty("border", out var bo) ? bo.GetString() : null;
            string? muted = r.TryGetProperty("muted", out var mu) ? mu.GetString() : null;
            var bgC = C(bg); var surfaceC = C(surface); var accentC = C(accent); var textC = C(text);
            bool dark = (bgC.R + bgC.G + bgC.B) / 3 < 140;
            var basePal = dark ? Dark() : Light();
            return new ThemePalette
            {
                Name = name ?? "Custom", IsDark = dark,
                Bg = bgC,
                Bg2 = bg2 is not null ? C(bg2) : (dark ? ControlPaint.Light(bgC, 0.08f) : ControlPaint.Dark(bgC, 0.03f)),
                Surface = surfaceC,
                SurfaceHover = dark ? ControlPaint.Light(surfaceC, 0.10f) : ControlPaint.Dark(surfaceC, 0.02f),
                Border = border is not null ? C(border) : (dark ? ControlPaint.Light(surfaceC, 0.18f) : ControlPaint.Dark(surfaceC, 0.08f)),
                BorderHover = dark ? ControlPaint.Light(surfaceC, 0.32f) : ControlPaint.Dark(surfaceC, 0.16f),
                TopHighlight = dark ? ControlPaint.Light(surfaceC, 0.22f) : Color.White,
                Text = textC,
                Text2 = dark ? ControlPaint.Dark(textC, 0.12f) : ControlPaint.Light(textC, 0.35f),
                Muted = muted is not null ? C(muted) : (dark ? ControlPaint.Dark(textC, 0.38f) : ControlPaint.Light(textC, 0.55f)),
                Accent = accentC,
                AccentSoft = Color.FromArgb(28, accentC),
                Success = basePal.Success,
                Danger = basePal.Danger,
                PrimaryBtn = dark ? C("#F5F5F7") : C("#1D1D1F"),
                PrimaryBtnHover = dark ? C("#E5E5EA") : C("#3A3A3C"),
                PrimaryBtnText = dark ? C("#161618") : C("#FFFFFF"),
                SecondaryBtn = dark ? C("#2A2A2F") : C("#F2F2F7"),
                SecondaryBtnBorder = dark ? C("#3A3A40") : C("#D1D1D6"),
                SecondaryBtnText = dark ? C("#F5F5F7") : C("#1D1D1F")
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
            int caption = ColorToInt(Current.Bg2);
            int border = ColorToInt(Current.Border);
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
