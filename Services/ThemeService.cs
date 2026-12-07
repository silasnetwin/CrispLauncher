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

    public static ThemePalette Dark() => new()
    {
        Name = "Dark", IsDark = true,
        Bg = C("#090C12"),
        Bg2 = C("#0D1119"),
        Surface = C("#111622"),
        SurfaceHover = C("#161C2B"),
        Border = C("#1E2636"),
        BorderHover = C("#384663"),
        TopHighlight = C("#2E3A52"),
        Text = C("#F8FAFC"),
        Text2 = C("#CBD5E1"),
        Muted = C("#94A3B8"),
        Accent = C("#00D8F6"),
        AccentSoft = C("#1A00D8F6"),
        Success = C("#34D399"),
        Danger = C("#F87171"),
        PrimaryBtn = C("#F8FAFC"),
        PrimaryBtnHover = C("#E2E8F0"),
        PrimaryBtnText = C("#090C12"),
        SecondaryBtn = C("#161C28"),
        SecondaryBtnBorder = C("#283246"),
        SecondaryBtnText = C("#CBD5E1")
    };

    public static ThemePalette Light() => new()
    {
        Name = "Light", IsDark = false,
        Bg = C("#EEF1F6"),
        Bg2 = C("#F8FAFC"),
        Surface = C("#FFFFFF"),
        SurfaceHover = C("#F7F9FC"),
        Border = C("#D5DCE6"),
        BorderHover = C("#B8C4D6"),
        TopHighlight = C("#FFFFFF"),
        Text = C("#0F172A"),
        Text2 = C("#334155"),
        Muted = C("#64748B"),
        Accent = C("#007AFF"),
        AccentSoft = C("#14007AFF"),
        Success = C("#059669"),
        Danger = C("#DC2626"),
        PrimaryBtn = C("#007AFF"),
        PrimaryBtnHover = C("#1A86FF"),
        PrimaryBtnText = C("#FFFFFF"),
        SecondaryBtn = C("#F2F5F9"),
        SecondaryBtnBorder = C("#D5DCE6"),
        SecondaryBtnText = C("#334155")
    };

    public static ThemePalette MidnightOled() => new()
    {
        Name = "Midnight OLED", IsDark = true,
        Bg = C("#000000"), Bg2 = C("#05070B"), Surface = C("#0A0D12"), SurfaceHover = C("#121720"),
        Border = C("#1C2430"), BorderHover = C("#334155"), TopHighlight = C("#263044"),
        Text = C("#F5F7FA"), Text2 = C("#CBD5E1"), Muted = C("#8A94A6"),
        Accent = C("#00E5FF"), AccentSoft = C("#1A00E5FF"), Success = C("#39FFB6"), Danger = C("#FF6B7A"),
        PrimaryBtn = C("#F8FAFC"), PrimaryBtnHover = C("#E2E8F0"), PrimaryBtnText = C("#05070B"),
        SecondaryBtn = C("#111722"), SecondaryBtnBorder = C("#243047"), SecondaryBtnText = C("#CBD5E1")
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
            string bg = Get(r, "bg", "#090C12");
            string surface = Get(r, "surface", "#111622");
            string accent = Get(r, "accent", "#00D8F6");
            string text = Get(r, "text", "#F8FAFC");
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
                Bg2 = bg2 is not null ? C(bg2) : (dark ? ControlPaint.Light(bgC, 0.12f) : ControlPaint.Dark(bgC, 0.03f)),
                Surface = surfaceC,
                SurfaceHover = dark ? ControlPaint.Light(surfaceC, 0.12f) : ControlPaint.Dark(surfaceC, 0.03f),
                Border = border is not null ? C(border) : (dark ? ControlPaint.Light(surfaceC, 0.22f) : ControlPaint.Dark(surfaceC, 0.08f)),
                BorderHover = dark ? ControlPaint.Light(surfaceC, 0.40f) : ControlPaint.Dark(surfaceC, 0.16f),
                TopHighlight = dark ? ControlPaint.Light(surfaceC, 0.30f) : Color.White,
                Text = textC,
                Text2 = dark ? ControlPaint.Dark(textC, 0.18f) : ControlPaint.Light(textC, 0.35f),
                Muted = muted is not null ? C(muted) : (dark ? ControlPaint.Dark(textC, 0.40f) : ControlPaint.Light(textC, 0.55f)),
                Accent = accentC,
                AccentSoft = Color.FromArgb(40, accentC),
                Success = basePal.Success,
                Danger = basePal.Danger,
                PrimaryBtn = dark ? C("#F8FAFC") : C("#0F172A"),
                PrimaryBtnHover = dark ? C("#E2E8F0") : C("#1E293B"),
                PrimaryBtnText = dark ? C("#090C12") : C("#F8FAFC"),
                SecondaryBtn = dark ? ControlPaint.Light(surfaceC, 0.08f) : C("#EEF2F7"),
                SecondaryBtnBorder = dark ? ControlPaint.Light(surfaceC, 0.25f) : C("#D5DFEA"),
                SecondaryBtnText = dark ? C("#CBD5E1") : C("#334155")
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
