using System.Diagnostics;
using System.IO;

namespace CrispLauncher;

internal static class Program
{
    private const string MutexName = "Local\\CrispLauncher_SingleInstance_v5";
    private const string ShowEventName = "Local\\CrispLauncher_Show_v5";

    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var argSet = args.Select(a => a.ToLowerInvariant()).ToHashSet();
        var settings = Services.SettingsService.Load();
        var theme = Services.ThemeService.Parse(settings.Theme);
        var overrideTheme = Services.PluginService.GetActiveLauncherThemePalette();
        Services.ThemeService.Apply(theme, overrideTheme);
        if (overrideTheme is not null)
            Services.NativeTrayIcon.SetThemeDarkOverride(overrideTheme.IsDark);
        else
            Services.NativeTrayIcon.SetThemeMode(settings.Theme);

        if (argSet.Contains("--uninstall"))
        {
            var confirm = MessageBox.Show("CrispLauncher wirklich deinstallieren?", "CrispLauncher", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm == DialogResult.Yes)
            {
                Services.InstallService.RemoveAutoStart();
                Services.InstallService.RemoveUninstallRegistration();
                Services.InstallService.RemoveStartMenuShortcut();
                Services.InstallService.LaunchSelfDelete(deleteData: true);
            }
            return;
        }

        using var mutex = new Mutex(true, MutexName, out bool created);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        if (!created)
        {
            try { showEvent.Set(); } catch { }
            return;
        }

        Application.Run(new LauncherContext(settings, showEvent));
    }
}

internal sealed class LauncherContext : ApplicationContext
{
    private readonly Models.AppSettings _settings;
    private readonly EventWaitHandle _showEvent;
    private readonly Services.NativeTrayIcon _tray;
    private MainForm? _form;
    private bool _exiting;
    private System.Threading.Thread? _showEventThread;

    public LauncherContext(Models.AppSettings settings, EventWaitHandle showEvent)
    {
        _settings = settings;
        _showEvent = showEvent;
        _tray = new Services.NativeTrayIcon("CrispLauncher");
        _tray.OpenRequested += (_, _) => ShowOrCreate();
        _tray.SettingsRequested += (_, _) => { ShowOrCreate("settings"); };
        _tray.UpdateRequested += (_, _) => { ShowOrCreate(); _form?.TriggerUpdateCheckFromTray(); };
        _tray.ExitRequested += (_, _) => ExitApp();

        if (!_settings.StartMinimized)
            ShowOrCreate();
        StartShowEventListener();
    }

    public void ShowOrCreate(string? view = null)
    {
        if (_exiting) return;
        void Do()
        {
            if (_form is null || _form.IsDisposed)
            {
                _form = new MainForm(_settings, ParkForm, ExitApp);
                _form.FormClosed += (_, _) =>
                {
                    // If exit was requested, app exits. Otherwise form was parked/disposed.
                    if (_exiting) return;
                    // parked: nothing to do, tray keeps context alive
                };
                _form.Show();
            }
            else
            {
                _form.ShowMainWindow();
            }
            if (!string.IsNullOrWhiteSpace(view)) _form.OpenSettingsView();
        }
        if (_tray is null) { Do(); return; }
        // We're on UI thread when called from tray events via BeginInvoke in old design; tray uses native window thread.
        // Use a dummy control context if needed.
        if (SynchronizationContext.Current is null)
        {
            // marshal via a temporary form if needed
        }
        Do();
    }

    private void ParkForm()
    {
        if (_exiting) return;
        var form = _form;
        _form = null;
        if (form is not null && !form.IsDisposed)
        {
            try { form.AllowRealClose(); form.Close(); form.Dispose(); } catch { }
        }
        // Trim memory after 150ms (zero-ui-idle)
        System.Threading.Tasks.Task.Delay(150).ContinueWith(_ =>
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
                GC.WaitForPendingFinalizers();
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
                MemoryTrim.Trim();
            }
            catch { }
        });
    }

    private void StartShowEventListener()
    {
        _showEventThread = new System.Threading.Thread(() =>
        {
            try
            {
                while (!_exiting)
                {
                    if (_showEvent.WaitOne(500))
                    {
                        try
                        {
                            var target = _form;
                            if (target is not null && !target.IsDisposed) target.BeginInvoke(() => ShowOrCreate());
                            else ShowOrCreate();
                        }
                        catch { try { ShowOrCreate(); } catch { } }
                    }
                }
            }
            catch { }
        }) { IsBackground = true, Name = "CrispLauncher.ShowEvent" };
        _showEventThread.Start();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        try { _showEvent.Set(); } catch { }
        try { _tray.Dispose(); } catch { }
        var form = _form; _form = null;
        if (form is not null && !form.IsDisposed)
        {
            try { form.AllowRealClose(); form.Close(); form.Dispose(); } catch { }
        }
        try { Application.ExitThread(); } catch { }
    }
}

internal static class MemoryTrim
{
    [System.Runtime.InteropServices.DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);
    public static void Trim()
    {
        try { EmptyWorkingSet(Process.GetCurrentProcess().Handle); } catch { }
    }
}


