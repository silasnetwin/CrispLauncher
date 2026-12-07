using System.Drawing;
using System.Runtime.InteropServices;

namespace CrispLauncher.Services;

public sealed class NativeTrayIcon : IDisposable
{
    private readonly TrayWindow _window;
    private NOTIFYICONDATA _nid;
    private bool _added;
    private readonly uint _taskbarRestart;
    private Icon? _icon;

    public event EventHandler? OpenRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? UpdateRequested;
    public event EventHandler? ExitRequested;

    public NativeTrayIcon(string tooltip)
    {
        _window = new TrayWindow(this);
        _taskbarRestart = RegisterWindowMessage("TaskbarCreated");
        _icon = LoadAppIcon();
        _nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _window.Handle,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAY,
            szTip = tooltip.Length > 127 ? tooltip[..127] : tooltip,
            hIcon = _icon?.Handle ?? SystemIcons.Application.Handle
        };
        _added = Shell_NotifyIcon(NIM_ADD, ref _nid);
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                using var extracted = Icon.ExtractAssociatedIcon(exe);
                if (extracted is not null)
                    return new Icon(extracted, SystemInformation.SmallIconSize);
            }
        }
        catch { }
        try { return (Icon)SystemIcons.Application.Clone(); } catch { }
        return null;
    }

    internal void HandleMessage(int msg, IntPtr lParam)
    {
        if (msg == WM_TRAY)
        {
            int ev = lParam.ToInt32();
            if (ev == WM_LBUTTONDBLCLK) OpenRequested?.Invoke(this, EventArgs.Empty);
            else if (ev == WM_RBUTTONUP || ev == WM_CONTEXTMENU) ShowMenu();
        }
        else if (_taskbarRestart != 0 && msg == (int)_taskbarRestart)
        {
            Shell_NotifyIcon(NIM_ADD, ref _nid);
        }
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
        SetForegroundWindow(_window.Handle);
        var cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_NONOTIFY | TPM_RIGHTBUTTON, pt.X, pt.Y, _window.Handle, IntPtr.Zero);
        DestroyMenu(menu);
        PostMessage(_window.Handle, 0x0000, IntPtr.Zero, IntPtr.Zero);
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
        if (_added) { Shell_NotifyIcon(NIM_DELETE, ref _nid); _added = false; }
        _window.DestroyHandle();
        _icon?.Dispose();
        _icon = null;
    }

    private sealed class TrayWindow : NativeWindow
    {
        private readonly NativeTrayIcon _owner;
        public TrayWindow(NativeTrayIcon owner)
        {
            _owner = owner;
            CreateHandle(new CreateParams());
        }
        protected override void WndProc(ref Message m)
        {
            _owner.HandleMessage(m.Msg, m.LParam);
            base.WndProc(ref m);
        }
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
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X; public int Y; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);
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

