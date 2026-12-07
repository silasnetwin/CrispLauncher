using System.Windows;
using CrispLauncher.Models;

namespace CrispLauncher.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        TrayOnCloseCheck.IsChecked = _settings.MinimizeToTrayOnClose;
        TrayAfterLaunchCheck.IsChecked = _settings.MinimizeToTrayAfterLaunch;
        StartMinimizedCheck.IsChecked = _settings.StartMinimized;
        Loaded += (_, _) => ApplyDarkTitleBar();
    }

    private void ApplyDarkTitleBar()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            int useDark = 1;
            _ = DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int));
            int caption = 0x00121212;
            _ = DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
            int pref = 2;
            _ = DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int));
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.MinimizeToTrayOnClose = TrayOnCloseCheck.IsChecked == true;
        _settings.MinimizeToTrayAfterLaunch = TrayAfterLaunchCheck.IsChecked == true;
        _settings.StartMinimized = StartMinimizedCheck.IsChecked == true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
