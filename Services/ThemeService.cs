using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using MediaColor = System.Windows.Media.Color;

namespace CrispLauncher.Services;

public enum AppTheme
{
    Dark,
    Light,
    System
}

public static class ThemeService
{
    public static AppTheme Parse(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "light" => AppTheme.Light,
            "system" => AppTheme.System,
            _ => AppTheme.Dark
        };
    }

    public static bool IsDark(AppTheme theme)
    {
        if (theme == AppTheme.Dark) return true;
        if (theme == AppTheme.Light) return false;
        return IsSystemDark();
    }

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

    public static void Apply(AppTheme theme)
    {
        var dark = IsDark(theme);
        var r = System.Windows.Application.Current.Resources;

        void Set(string key, string hex) => r[key] = new SolidColorBrush((MediaColor)System.Windows.Media.ColorConverter.ConvertFromString(hex));

        if (dark)
        {
            Set("Bg", "#121212");
            Set("Bg2", "#18181C");
            Set("Bg3", "#1F1F24");
            Set("Surface", "#18181C");
            Set("SurfaceHover", "#232329");
            Set("Border", "#26262C");
            Set("BorderHover", "#4CC9F0");
            Set("TextPrimary", "#F5F5F5");
            Set("TextSecondary", "#A1A1AA");
            Set("TextMuted", "#8A8A93");
            Set("Accent", "#2DA8FF");
            Set("AccentSoft", "#1A2DA8FF");
            Set("TitleBarBg", "#121212");
            Set("InputBg", "#18181C");
            Set("InputBorder", "#2A2A30");
            Set("ChipBg", "#18181C");
            Set("ChipText", "#D4D4D8");
            Set("BadgeBg", "#AA101014");
            Set("StatusBg", "#151518");
            Set("StatusBorder", "#24242A");
            Set("HeroSub", "#8A8A93");
            Set("Danger", "#FF5F6D");
            Set("AccentForeground", "#091017");
        }
        else
        {
            // Apple-inspired light mode (macOS Sonoma/Sequoia / Apple Store)
            Set("Bg", "#F5F5F7");
            Set("Bg2", "#FFFFFF");
            Set("Bg3", "#F0F0F2");
            Set("Surface", "#FFFFFF");
            Set("SurfaceHover", "#F2F2F5");
            Set("Border", "#E5E5EA");
            Set("BorderHover", "#007AFF");
            Set("TextPrimary", "#1D1D1F");
            Set("TextSecondary", "#6E6E73");
            Set("TextMuted", "#86868B");
            Set("Accent", "#007AFF");
            Set("AccentSoft", "#1A007AFF");
            Set("TitleBarBg", "#F5F5F7");
            Set("InputBg", "#FFFFFF");
            Set("InputBorder", "#D2D2D7");
            Set("ChipBg", "#EBEBF0");
            Set("ChipText", "#1D1D1F");
            Set("BadgeBg", "#CCFFFFFF");
            Set("StatusBg", "#F2F2F5");
            Set("StatusBorder", "#E5E5EA");
            Set("HeroSub", "#6E6E73");
            Set("Danger", "#D70015");
            Set("AccentForeground", "#FFFFFF");
        }
    }

    public static void ApplyTitleBar(Window window, bool dark)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int useDark = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));

            // Caption/border colors (COLORREF 0x00BBGGRR). Use -1 to let system default in light mode.
            int caption = dark ? ColorToInt(0x12, 0x12, 0x12) : 0x00F7F5F5; // #F5F5F7
            int border = dark ? ColorToInt(0x26, 0x26, 0x2C) : 0x00EAE5E5;  // #E5E5EA
            _ = DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));

            int preference = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
        }
        catch { }
    }

    private static int ColorToInt(byte r, byte g, byte b) => r | (g << 8) | (b << 16);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
