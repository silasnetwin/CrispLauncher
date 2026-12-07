using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CrispLauncher.Services;

/// <summary>
/// Minimal native Win32 tray icon using Shell_NotifyIcon + TrackPopupMenuEx.
/// </summary>
public sealed class NativeTrayIcon : IDisposable
{
    private readonly Window _owner;
    private readonly HwndSource _source;
    private readonly IntPtr _hwnd;
    private NOTIFYICONDATA _nid;
    private bool _added;
    private readonly uint _taskbarRestart;

    public event EventHandler? OpenRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? UpdateRequested;
    public event EventHandler? ExitRequested;

    public NativeTrayIcon(Window owner, string tooltip)
    {
        _owner = owner;
        var p = new HwndSourceParameters("CrispLauncherTraySink")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = unchecked((int)0x80000000) // WS_POPUP
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
        _hwnd = _source.Handle;
        _taskbarRestart = RegisterWindowMessage("TaskbarCreated");

        _nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAY,
            szTip = tooltip
        };

        _nid.hIcon = LoadAppIcon();
        _added = Shell_NotifyIcon(NIM_ADD, ref _nid);
    }

    private static IntPtr LoadAppIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe))
            {
                var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (icon is not null) return icon.Handle;
            }
        }
        catch { }
        return LoadIcon(IntPtr.Zero, (IntPtr)32512); // IDI_APPLICATION
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_TRAY)
        {
            int ev = lParam.ToInt32();
            if (ev == WM_LBUTTONDBLCLK)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
                handled = true;
            }
            else if (ev == WM_RBUTTONUP || ev == WM_CONTEXTMENU)
            {
                ShowMenu();
                handled = true;
            }
        }
        else if (_taskbarRestart != 0 && msg == (int)_taskbarRestart)
        {
            // Explorer restarted; re-add icon
            Shell_NotifyIcon(NIM_ADD, ref _nid);
        }
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        GetCursorPos(out POINT pt);
        var menu = CreatePopupMenu();
        AppendMenu(menu, MF_STRING, CMD_OPEN, "Öffnen");
        AppendMenu(menu, MF_STRING, CMD_SETTINGS, "Einstellungen");
        AppendMenu(menu, MF_STRING, CMD_UPDATE, "Nach Updates suchen");
        AppendMenu(menu, MF_SEPARATOR, 0, string.Empty);
        AppendMenu(menu, MF_STRING, CMD_EXIT, "Beenden");

        SetForegroundWindow(_hwnd);
        var cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON, pt.X, pt.Y, _hwnd, IntPtr.Zero);
        DestroyMenu(menu);
        PostMessage(_hwnd, 0x0000, IntPtr.Zero, IntPtr.Zero); // dismiss

        switch (cmd)
        {
            case CMD_OPEN: OpenRequested?.Invoke(this, EventArgs.Empty); break;
            case CMD_SETTINGS: SettingsRequested?.Invoke(this, EventArgs.Empty); break;
            case CMD_UPDATE: UpdateRequested?.Invoke(this, EventArgs.Empty); break;
            case CMD_EXIT: ExitRequested?.Invoke(this, EventArgs.Empty); break;
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            Shell_NotifyIcon(NIM_DELETE, ref _nid);
            _added = false;
        }
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    private const int WM_TRAY = 0x8000 + 1;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;
    private const int NIM_ADD = 0x00000000;
    private const int NIM_DELETE = 0x00000002;
    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;
    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_NONOTIFY = 0x0080;
    private const uint TPM_RETURNCMD = 0x0100;
    private const int CMD_OPEN = 1;
    private const int CMD_SETTINGS = 2;
    private const int CMD_UPDATE = 3;
    private const int CMD_EXIT = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, uint uIDNewItem, string lpNewItem);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string lpString);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);
}
