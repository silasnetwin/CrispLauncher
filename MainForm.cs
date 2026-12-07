using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using CrispLauncher.Models;
using CrispLauncher.Services;

namespace CrispLauncher;

public sealed class MainForm : Form
{
    private readonly AppSettings _settings;
    private readonly Action _requestExit;
    private bool _exitRequested;
    private bool _allowRealClose;
    private readonly System.Windows.Forms.Timer _refreshTimer;

    private List<CrispAppEntry> _apps = new();
    private List<CrispPlugin> _plugins = new();
    private string _view = "home"; // home, market, submit, settings, detail
    private CrispAppEntry? _detailApp;
    private string _detailNotes = "";

    // marketplace state
    private string _marketFilter = "All";
    private string _marketSearch = "";
    private Rectangle _searchRect;
    private bool _searchFocused;
    private string _searchText = "";

    // submit state
    private readonly Dictionary<string, string> _form = new()
    {
        ["name"] = "", ["id"] = "", ["target"] = "CrispRun", ["category"] = "Produktivitaet",
        ["author"] = "community", ["version"] = "1.0.0", ["entryType"] = "command",
        ["trigger"] = "", ["desc"] = "", ["payload"] = "{\n  \"action\": \"openUrl\",\n  \"url\": \"https://example.com/?q={query}\"\n}"
    };
    private string _submitStatus = "";
    private bool _submitOk = true;
    private string _activeField = "";
    private bool _showJsonPreview;

    // hit regions
    private readonly List<(Rectangle rect, Action action, string kind, object? tag)> _hits = new();
    private (Rectangle rect, Action action, string kind, object? tag)? _hover;

    // context menu
    private CrispAppEntry? _menuApp;
    private CrispPlugin? _menuPlugin;
    private Rectangle _menuRect;
    private readonly List<(Rectangle rect, Action action, string label, bool danger)> _menuItems = new();

    // layout constants
    private const int Pad = 28;
    private const int TopNavH = 68;


    private int _scrollY = 0;
    private int _contentHeight = 0;

    public MainForm(AppSettings settings, Action requestExit)
    {
        _requestExit = requestExit;
        _settings = settings;
        Text = "CrispLauncher";
        Size = new Size(960, 640);
        MinimumSize = new Size(920, 600);
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Font = new Font("Segoe UI", 9.5f);
        BackColor = ThemeService.Current.Bg;
        Icon = LoadAppIcon();

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 2500 };
        _refreshTimer.Tick += (_, _) => RefreshApps(silent: true);

        KeyPreview = true;
        KeyDown += MainForm_KeyDown;
        MouseDown += MainForm_MouseDown;
        MouseMove += MainForm_MouseMove;
        MouseLeave += (_, _) => { _hover = null; Invalidate(); };
        MouseWheel += MainForm_MouseWheel;
        Resize += (_, _) => Invalidate();
    }

    private static Icon? LoadAppIcon()
    {
        try { var p = Environment.ProcessPath; if (p is not null && File.Exists(p)) return Icon.ExtractAssociatedIcon(p); } catch { }
        return null;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemeService.ApplyTitleBar(this, ThemeService.Current.IsDark);
        ThemeService.ThemeChanged += () => { BackColor = ThemeService.Current.Bg; ThemeService.ApplyTitleBar(this, ThemeService.Current.IsDark); Invalidate(); };
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SetupTray();
        InstallService.EnsureStartMenuShortcut();
        InstallService.EnsureUninstallRegistration();
        if (_settings.AutoStart) InstallService.SetAutoStart(true);
        RefreshApps(silent: true);
        LoadMarketplace();
        _refreshTimer.Start();
        StartShowEventListener();
        if (_settings.AutoCheckUpdates) _ = CheckForUpdatesAsync(silent: true);
        if (_settings.StartMinimized) { Hide(); ShowInTaskbar = false; }
    }

    private void SetupTray()
    {
        _tray = new NativeTrayIcon("CrispLauncher");
        _tray.OpenRequested += (_, _) => BeginInvoke(ShowMainWindow);
        _tray.SettingsRequested += (_, _) => BeginInvoke(() => { ShowMainWindow(); _view = "settings"; Invalidate(); });
        _tray.UpdateRequested += (_, _) => BeginInvoke(async () => { ShowMainWindow(); await CheckForUpdatesAsync(false); });
        _tray.ExitRequested += (_, _) => BeginInvoke(ExitApp);
    }

    public void ShowMainWindow() { if (IsDisposed) return; Show(); ShowInTaskbar = true; WindowState = FormWindowState.Normal; Activate(); }
    public void OpenSettingsView() { _view = "settings"; _scrollY = 0; Invalidate(); }
    public void TriggerUpdateCheckFromTray() { _ = CheckForUpdatesAsync(false); }
    public void AllowRealClose() { _allowRealClose = true; }
    private void StartShowEventListener()
    {
        if (_showEvent == null) return;
        _showEventThread = new System.Threading.Thread(() =>
        {
            try
            {
                while (!_exitRequested)
                {
                    if (_showEvent.WaitOne(500))
                    {
                        try { BeginInvoke(ShowMainWindow); } catch { }
                    }
                }
            }
            catch { }
        }) { IsBackground = true, Name = "CrispLauncher.ShowEvent" };
        _showEventThread.Start();
    }

    private void ExitApp() { _exitRequested = true; try { _showEvent?.Set(); } catch { } _tray?.Dispose(); _tray = null; Close(); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exitRequested && _settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide(); ShowInTaskbar = false; return;
        }
        _refreshTimer.Stop();
        _tray?.Dispose();
        SaveSettings();
        base.OnFormClosing(e);
    }

    private void SaveSettings() { try { SettingsService.Save(_settings); } catch { } }

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    private void TrimMemory()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
            EmptyWorkingSet(Process.GetCurrentProcess().Handle);
        }
        catch { }
    }

    private void RefreshApps(bool silent)
    {
        try
        {
            var old = _apps;
            _apps = CrispSuiteService.GetApps();
            foreach (var a in old)
            {
                try { if (a.IconBitmap is not null && !_apps.Any(n => ReferenceEquals(n.IconBitmap, a.IconBitmap))) a.IconBitmap.Dispose(); } catch { }
            }
            Invalidate();
            TrimMemory();
            if (!silent) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    await CrispSuiteService.RefreshUpdateInfoAsync(_apps);
                    try { BeginInvoke(() => { Invalidate(); }); } catch { }
                }
                catch { }
            });
        }
        catch { }
    }

    private async Task RefreshAppsWithUpdatesAsync()
    {
        _apps = CrispSuiteService.GetApps();
        Invalidate();
        await CrispSuiteService.RefreshUpdateInfoAsync(_apps);
        Invalidate();
    }

    private void LoadMarketplace()
    {
        _ = Task.Run(async () =>
        {
            var list = await PluginService.GetMarketplacePluginsAsync();
            try { BeginInvoke(() => { _plugins = list; Invalidate(); }); } catch { }
        });
        _plugins = PluginService.GetMarketplacePlugins();
    }

    private void MainForm_MouseWheel(object? sender, MouseEventArgs e)
    {
        var max = Math.Max(0, _contentHeight - (ClientSize.Height - TopNavH - 20));
        _scrollY = Math.Clamp(_scrollY - e.Delta / 2, 0, max);
        Invalidate();
    }

    private void MainForm_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_searchFocused)
        {
            if (e.KeyCode == Keys.Escape) { _searchFocused = false; Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Back && _searchText.Length > 0) { _searchText = _searchText[..^1]; _marketSearch = _searchText; Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Enter) { _searchFocused = false; Invalidate(); e.Handled = true; return; }
        }
        if (_activeField.Length > 0)
        {
            if (e.KeyCode == Keys.Escape) { _activeField = ""; Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Back) { var v = _form[_activeField]; if (v.Length > 0) _form[_activeField] = v[..^1]; Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Enter && _activeField != "desc" && _activeField != "payload") { _activeField = ""; Invalidate(); e.Handled = true; return; }
        }
        if (e.Control && e.KeyCode == Keys.F && _view == "market") { _searchFocused = true; _activeField = ""; Invalidate(); e.Handled = true; }
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (char.IsControl(e.KeyChar)) return;
        if (_searchFocused)
        {
            _searchText += e.KeyChar;
            _marketSearch = _searchText;
            Invalidate();
            e.Handled = true;
            return;
        }
        if (_activeField.Length > 0 && _form.ContainsKey(_activeField))
        {
            _form[_activeField] += e.KeyChar;
            Invalidate();
            e.Handled = true;
        }
    }

    private void MainForm_MouseMove(object? sender, MouseEventArgs e)
    {
        var hit = _hits.LastOrDefault(h => h.rect.Contains(e.Location));
        if (hit.rect.Width == 0 && hit.rect.Height == 0) { if (_hover is not null) { _hover = null; Cursor = Cursors.Default; Invalidate(); } return; }
        if (_hover is null || _hover.Value.rect != hit.rect) { _hover = hit; Cursor = Cursors.Hand; Invalidate(); }
    }

    private void MainForm_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (_searchRect.Contains(e.Location) && _view == "market") { _searchFocused = true; _activeField = ""; Invalidate(); return; }
        // field focus
        foreach (var hit in _hits.Where(h => h.kind == "field").ToList())
        {
            if (hit.rect.Contains(e.Location)) { _activeField = hit.tag as string ?? ""; _searchFocused = false; Invalidate(); return; }
        }
        _searchFocused = false;
        if (_activeField.Length > 0 && !_hits.Any(h => h.kind == "field" && h.rect.Contains(e.Location))) { /* keep */ }
        var clicked = _hits.LastOrDefault(h => h.rect.Contains(e.Location) && h.kind != "field");
        if (clicked.action is not null) clicked.action();
    }
    private void ResetHits() => _hits.Clear();
    private void Hit(Rectangle r, Action a, string kind = "btn", object? tag = null) => _hits.Add((r, a, kind, tag));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(ThemeService.Current.Bg);
        ResetHits();

        DrawTopNav(g);
        var content = new Rectangle(0, TopNavH, ClientSize.Width, ClientSize.Height - TopNavH);
        g.SetClip(content);
        var y = TopNavH + Pad - _scrollY;
        switch (_view)
        {
            case "home": y = DrawHome(g, y); break;
            case "market": y = DrawMarketplace(g, y); break;
            case "submit": y = DrawSubmit(g, y); break;
            case "settings": y = DrawSettings(g, y); break;
            case "detail": y = DrawDetail(g, y); break;
        }
        g.ResetClip();
        _contentHeight = (y + _scrollY) - TopNavH + Pad;
        DrawScrollbar(g);
    }

    private void DrawScrollbar(Graphics g)
    {
        var viewport = ClientSize.Height - TopNavH - 8;
        if (_contentHeight <= viewport) return;
        var track = new Rectangle(ClientSize.Width - 6, TopNavH + 4, 4, viewport);
        using var tb = new SolidBrush(Color.FromArgb(40, ThemeService.Current.Text));
        var thumbH = Math.Max(30, (int)(viewport * (viewport / (float)_contentHeight)));
        var maxScroll = _contentHeight - viewport;
        var thumbY = track.Y + (int)((track.Height - thumbH) * (_scrollY / (float)maxScroll));
        FillRound(g, tb, new Rectangle(track.X, thumbY, track.Width, thumbH), 2);
    }

    private void DrawTopNav(Graphics g)
    {
        var t = ThemeService.Current;
        using (var b = new SolidBrush(t.Bg2)) g.FillRectangle(b, 0, 0, ClientSize.Width, TopNavH);
        using (var p = new Pen(t.Border)) g.DrawLine(p, 0, TopNavH - 1, ClientSize.Width, TopNavH - 1);

        // brand
        var logoRect = new Rectangle(Pad, 18, 36, 36);
        DrawAppLogoGlyph(g, logoRect, t.Accent);
        using (var f = new Font("Segoe UI Semibold", 15f)) g.DrawString("CrispSuite", f, new SolidBrush(t.Text), Pad + 46, 16);
        using (var f = new Font("Segoe UI", 9f)) g.DrawString("Launcher v" + UpdateManager.CurrentVersion, f, new SolidBrush(t.Muted), Pad + 46, 40);

        // theme toggle (right side, fixed)
        int toggleW = 74 + 60 + 74 + 8; // 3 buttons + gaps
        int tx = ClientSize.Width - Pad - toggleW;
        ThemeToggle(g, "Dunkel", "Dark", new Rectangle(tx, 20, 74, 32), !_settings.Theme.Equals("Light", StringComparison.OrdinalIgnoreCase) && !_settings.Theme.Equals("System", StringComparison.OrdinalIgnoreCase) && PluginService.GetActiveLauncherThemePalette() is null);
        ThemeToggle(g, "Hell", "Light", new Rectangle(tx + 78, 20, 60, 32), _settings.Theme.Equals("Light", StringComparison.OrdinalIgnoreCase) && PluginService.GetActiveLauncherThemePalette() is null);
        ThemeToggle(g, "System", "System", new Rectangle(tx + 142, 20, 74, 32), _settings.Theme.Equals("System", StringComparison.OrdinalIgnoreCase) && PluginService.GetActiveLauncherThemePalette() is null);

        // nav pills (left/middle) with fixed 12px gap and min 32px clearance to theme toggle
        int nx = 270;
        int navRightLimit = tx - 32;
        nx = NavPill(g, "Meine Apps", "home", nx, _view == "home" || _view == "detail", 12);
        nx = NavPill(g, "Marketplace", "market", nx, _view == "market", 12);
        nx = NavPill(g, "Plugin einreichen", "submit", nx, _view == "submit", 12);
        nx = NavPill(g, "Einstellungen", "settings", nx, _view == "settings", 12);
        // if overlap (small window), nav pills still render but theme toggle stays right-fixed
    }

    private void DrawAppLogoGlyph(Graphics g, Rectangle r, Color accent)
    {
        using var bg = new SolidBrush(Color.FromArgb(30, accent));
        FillRound(g, bg, r, 10);
        using var pen = new Pen(accent, 1.5f);
        g.DrawEllipse(pen, r.X + 8, r.Y + 8, r.Width - 16, r.Height - 16);
        using var dot = new SolidBrush(accent);
        g.FillEllipse(dot, r.X + r.Width / 2 - 3, r.Y + r.Height / 2 - 3, 6, 6);
    }

    private int NavPill(Graphics g, string text, string view, int x, bool active, int gap = 12)
    {
        var t = ThemeService.Current;
        using var f = new Font("Segoe UI", 9.5f, active ? FontStyle.Bold : FontStyle.Regular);
        var sz = g.MeasureString(text, f);
        var r = new Rectangle(x, 20, (int)sz.Width + 28, 34);
        if (active) { using var b = new SolidBrush(t.AccentSoft); FillRound(g, b, r, 10); }
        else if (_hover?.rect == r) { using var b = new SolidBrush(t.SurfaceHover); FillRound(g, b, r, 10); }
        using var tb = new SolidBrush(active ? t.Accent : t.Text2);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, f, tb, r, sf);
        Hit(r, () => { _view = view; _scrollY = 0; if (view == "market") LoadMarketplace(); Invalidate(); TrimMemory(); });
        return r.Right + gap;
    }

    private void ThemeToggle(Graphics g, string text, string value, Rectangle r, bool active)
    {
        var t = ThemeService.Current;
        using var b = new SolidBrush(active ? t.Accent : (_hover?.rect == r ? t.SurfaceHover : t.Surface));
        FillRound(g, b, r, 8);
        using var p = new Pen(active ? t.Accent : t.Border);
        DrawRound(g, p, r, 8);
        using var f = new Font("Segoe UI", 8.5f, active ? FontStyle.Bold : FontStyle.Regular);
        using var tb = new SolidBrush(active ? (t.IsDark ? Color.Black : Color.White) : t.Text2);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, f, tb, r, sf);
        Hit(r, () =>
        {
            _settings.Theme = value;
            SaveSettings();
            ThemeService.Apply(ThemeService.Parse(value), null);
            // if a theme plugin was active, keep it? spec says toggle quick toggle; we clear override on manual toggle
            try { var tp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite", "theme.json"); if (File.Exists(tp)) File.Delete(tp); } catch { }
            // also disable launcher theme plugins? keep simple: just apply base theme
            Invalidate();
        });
    }
    private int DrawHome(Graphics g, int y)
    {
        var t = ThemeService.Current;
        using (var f = new Font("Segoe UI Semibold", 22f)) g.DrawString("Meine CrispSuite", f, new SolidBrush(t.Text), Pad, y);
        y += 40;
        using (var f = new Font("Segoe UI", 10f)) g.DrawString("Dein nativer Hub für alle Crisp-Apps. Schnell, leicht, lokal.", f, new SolidBrush(t.Muted), Pad, y);
        y += 30;

        // hero stats row
        var installed = _apps.Count(a => a.IsInstalled);
        var running = _apps.Count(a => a.IsRunning);
        long totalRam = _apps.Where(a => a.IsRunning).Sum(a => a.WorkingSetBytes);
        var activePlugins = PluginService.LoadRegistry().Count(p => p.IsEnabled);
        var statRect = new Rectangle(Pad, y, ClientSize.Width - Pad * 2, 44);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, statRect, 12);
        using (var p = new Pen(t.Border)) DrawRound(g, p, statRect, 12);
        using (var f = new Font("Segoe UI", 9.5f))
        {
            g.DrawString($"{installed} von {_apps.Count} Apps installiert   ·   {running} aktiv   ·   {totalRam / 1024 / 1024} MB RAM gesamt   ·   {activePlugins} aktive Plugins", f, new SolidBrush(t.Text2), Pad + 16, y + 13);
        }
        // refresh button
        var refreshRect = new Rectangle(ClientSize.Width - Pad - 120, y + 7, 104, 30);
        DrawSmallButton(g, refreshRect, "Aktualisieren", false);
        Hit(refreshRect, () => { _ = RefreshAppsWithUpdatesAsync(); });
        y += 60;

        // 2x2 grid
        int gap = 18;
        int cardW = (ClientSize.Width - Pad * 2 - gap) / 2;
        int cardH = 210;
        for (int i = 0; i < _apps.Count; i++)
        {
            int col = i % 2;
            int row = i / 2;
            var r = new Rectangle(Pad + col * (cardW + gap), y + row * (cardH + gap), cardW, cardH);
            DrawAppCard(g, r, _apps[i]);
        }
        int rows = (int)Math.Ceiling(_apps.Count / 2.0);
        y += rows * (cardH + gap) + 10;

        // footer tip
        using (var f = new Font("Segoe UI", 9f))
            g.DrawString("Tipp: Icon oder Karte anklicken für die App-Detailseite. Live-Themes im Marketplace ändern das gesamte Launcher-Design sofort.", f, new SolidBrush(t.Muted), Pad, y);
        y += 24;
        return y;
    }

    private void DrawAppCard(Graphics g, Rectangle r, CrispAppEntry app)
    {
        var t = ThemeService.Current;
        bool hovered = _hover?.rect == r && _hover?.kind == "card";
        using (var b = new SolidBrush(hovered ? t.SurfaceHover : t.Surface)) FillRound(g, b, r, 18);
        using (var p = new Pen(t.Border)) DrawRound(g, p, r, 18);

        var accent = ThemeService.C(app.Info.AccentColor);
        // ambient glow behind icon
        var iconRect = new Rectangle(r.X + 24, r.Y + 24, 68, 68);
        using (var glowPath = new GraphicsPath())
        {
            glowPath.AddEllipse(iconRect.X - 18, iconRect.Y - 10, iconRect.Width + 36, iconRect.Height + 36);
            using var pgb = new PathGradientBrush(glowPath) { CenterColor = Color.FromArgb(t.IsDark ? 90 : 60, accent), SurroundColors = new[] { Color.FromArgb(0, accent) } };
            g.FillPath(pgb, glowPath);
        }
        // icon
        if (app.IconBitmap is not null)
        {
            g.DrawImage(app.IconBitmap, iconRect);
        }
        else
        {
            using var ib = new SolidBrush(Color.FromArgb(40, accent));
            FillRound(g, ib, iconRect, 16);
            using var f = new Font("Segoe UI Semibold", 20f);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(app.Info.Name[..1], f, new SolidBrush(accent), iconRect, sf);
        }
        // click icon/header opens detail
        var headerHit = new Rectangle(r.X, r.Y, r.Width, 110);
        Hit(headerHit, () => OpenDetail(app), "card", app);
        Hit(iconRect, () => OpenDetail(app), "icon", app);

        // name + version pill
        using (var f = new Font("Segoe UI Semibold", 16f)) g.DrawString(app.Info.Name, f, new SolidBrush(t.Text), r.X + 108, r.Y + 24);
        var verText = app.VersionText;
        using (var f = new Font("Segoe UI", 8.5f))
        {
            var vs = g.MeasureString(verText, f);
            var vr = new Rectangle(r.X + 110, r.Y + 56, (int)vs.Width + 14, 22);
            using var vb = new SolidBrush(Color.FromArgb(30, accent));
            FillRound(g, vb, vr, 6);
            g.DrawString(verText, f, new SolidBrush(accent), vr.X + 7, vr.Y + 3);
        }
        // status
        var statusColor = !app.IsInstalled ? t.Muted : (app.IsRunning ? t.Success : t.Text2);
        using (var f = new Font("Segoe UI", 9f)) g.DrawString("● " + app.StatusText, f, new SolidBrush(statusColor), r.X + 110, r.Y + 84);

        // hotkey keycaps
        int kx = r.X + 24;
        int ky = r.Y + 118;
        if (app.HotkeyParts.Length > 0)
        {
            foreach (var part in app.HotkeyParts)
            {
                var kw = (int)g.MeasureString(part, new Font("Segoe UI", 8.5f)).Width + 14;
                var kr = new Rectangle(kx, ky, kw, 24);
                using var kb = new SolidBrush(t.Bg2);
                FillRound(g, kb, kr, 6);
                using var kp = new Pen(t.Border);
                DrawRound(g, kp, kr, 6);
                using var kf = new Font("Segoe UI", 8.5f);
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(part, kf, new SolidBrush(t.Text2), kr, sf);
                kx = kr.Right + 6;
                if (part != app.HotkeyParts.Last())
                {
                    using var plus = new Font("Segoe UI", 8.5f);
                    g.DrawString("+", plus, new SolidBrush(t.Muted), kx - 2, ky + 3);
                    kx += 12;
                }
            }
        }
        else
        {
            using var f = new Font("Segoe UI", 8.5f);
            g.DrawString("Kein globaler Hotkey", f, new SolidBrush(t.Muted), kx, ky + 4);
        }

        // action buttons
        int by = r.Bottom - 48;
        var primaryRect = new Rectangle(r.X + 24, by, 130, 32);
        DrawAccentButton(g, primaryRect, app.PrimaryActionText, accent);
        Hit(primaryRect, () => _ = PrimaryActionAsync(app));

        var infoRect = new Rectangle(primaryRect.Right + 8, by, 70, 32);
        DrawSmallButton(g, infoRect, "Infos", false);
        Hit(infoRect, () => OpenDetail(app));

        var folderRect = new Rectangle(infoRect.Right + 8, by, 76, 32);
        DrawSmallButton(g, folderRect, "Ordner", false);
        Hit(folderRect, () => CrispSuiteService.OpenFolder(app));

        if (app.IsInstalled && !app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase))
        {
            var delRect = new Rectangle(r.Right - 24 - 110, by, 110, 32);
            DrawDangerButton(g, delRect, "Deinstallieren");
            Hit(delRect, () => UninstallApp(app));
        }
        else if (app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase))
        {
            var delRect = new Rectangle(r.Right - 24 - 110, by, 110, 32);
            DrawDangerButton(g, delRect, "Deinstallieren");
            Hit(delRect, () => { _view = "settings"; Invalidate(); });
        }
    }
    private void OpenDetail(CrispAppEntry app)
    {
        _detailApp = app;
        _view = "detail";
        _scrollY = 0;
        _detailNotes = "Lade Release Notes...";
        
        Invalidate();
        _ = Task.Run(async () =>
        {
            var notes = await CrispSuiteService.GetLatestReleaseNotesAsync(app.Info.GitHubRepo);
            try { BeginInvoke(() => { _detailNotes = string.IsNullOrWhiteSpace(notes) ? "Keine Release Notes verfügbar (offline oder kein Release gefunden)." : notes;  Invalidate(); }); } catch { }
        });
    }

    private int DrawDetail(Graphics g, int y)
    {
        var t = ThemeService.Current;
        if (_detailApp is null) { using var f = new Font("Segoe UI", 10f); g.DrawString("Keine App ausgewählt.", f, new SolidBrush(t.Muted), Pad, y); return y + 30; }
        var app = _detailApp;
        var accent = ThemeService.C(app.Info.AccentColor);

        var back = new Rectangle(Pad, y, 100, 30);
        DrawSmallButton(g, back, "← Zurück", false);
        Hit(back, () => { _view = "home"; _scrollY = 0; Invalidate(); });
        y += 44;

        // header card
        var header = new Rectangle(Pad, y, ClientSize.Width - Pad * 2, 120);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, header, 18);
        using (var p = new Pen(t.Border)) DrawRound(g, p, header, 18);
        // icon
        var iconRect = new Rectangle(header.X + 24, header.Y + 20, 76, 76);
        using (var glowPath = new GraphicsPath()) { glowPath.AddEllipse(iconRect.X - 18, iconRect.Y - 10, iconRect.Width + 36, iconRect.Height + 36); using var pgb = new PathGradientBrush(glowPath) { CenterColor = Color.FromArgb(t.IsDark ? 90 : 60, accent), SurroundColors = new[] { Color.FromArgb(0, accent) } }; g.FillPath(pgb, glowPath); }
        if (app.IconBitmap is not null) g.DrawImage(app.IconBitmap, iconRect);
        else { using var ib = new SolidBrush(Color.FromArgb(40, accent)); FillRound(g, ib, iconRect, 18); using var f = new Font("Segoe UI Semibold", 24f); var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }; g.DrawString(app.Info.Name[..1], f, new SolidBrush(accent), iconRect, sf); }

        using (var f = new Font("Segoe UI Semibold", 22f)) g.DrawString(app.Info.Name, f, new SolidBrush(t.Text), header.X + 120, header.Y + 18);
        using (var f = new Font("Segoe UI", 10f)) g.DrawString(app.Info.Description, f, new SolidBrush(t.Text2), header.X + 120, header.Y + 54);
        var statusColor = !app.IsInstalled ? t.Muted : (app.IsRunning ? t.Success : t.Text2);
        using (var f = new Font("Segoe UI", 9.5f)) g.DrawString("● " + app.StatusText + (string.IsNullOrWhiteSpace(app.InstalledVersion) ? "" : $"   ·   v{app.InstalledVersion}"), f, new SolidBrush(statusColor), header.X + 120, header.Y + 82);

        // actions on header right (2x2 grid)
        int btnW = 116; int btnH = 34; int gapB = 10; int marginR = 24;
        int rightCol = header.Right - marginR - btnW;
        int leftCol = rightCol - gapB - btnW;
        int row1Y = header.Y + 20;
        int row2Y = row1Y + btnH + 10;

        var ghRect = new Rectangle(leftCol, row1Y, btnW, btnH);
        DrawSmallButton(g, ghRect, "GitHub", false);
        Hit(ghRect, () => Process.Start(new ProcessStartInfo { FileName = $"https://github.com/{app.Info.GitHubRepo}", UseShellExecute = true }));

        var pRect = new Rectangle(rightCol, row1Y, btnW, btnH);
        DrawAccentButton(g, pRect, app.PrimaryActionText, accent);
        Hit(pRect, () => _ = PrimaryActionAsync(app));

        var fRect = new Rectangle(leftCol, row2Y, btnW, btnH);
        DrawSmallButton(g, fRect, "Ordner", false);
        Hit(fRect, () => CrispSuiteService.OpenFolder(app));

        var dRect = new Rectangle(rightCol, row2Y, btnW, btnH);
        if (!app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase))
        {
            DrawDangerButton(g, dRect, "Deinstallieren");
            Hit(dRect, () => UninstallApp(app));
        }
        else
        {
            DrawSmallButton(g, dRect, "Einstellungen", false);
            Hit(dRect, () => { _view = "settings"; _scrollY = 0; Invalidate(); });
        }
        y += 136;

        // bento: left features, right info
        int gap = 16;
        int leftW = (int)((ClientSize.Width - Pad * 2 - gap) * 0.58);
        int rightW = ClientSize.Width - Pad * 2 - gap - leftW;
        int leftX = Pad; int rightX = Pad + leftW + gap;

        // features
        var features = GetFeatures(app.Info.Name);
        int featCardH = 96;
        int featBoxH = 34 + features.Count * (featCardH + 10) + 10;
        var featBox = new Rectangle(leftX, y, leftW, featBoxH);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, featBox, 16);
        using (var p = new Pen(t.Border)) DrawRound(g, p, featBox, 16);
        using (var f = new Font("Segoe UI Semibold", 12f)) g.DrawString("Features", f, new SolidBrush(t.Text), leftX + 18, y + 14);
        int fy = y + 44;
        foreach (var feat in features)
        {
            var fr = new Rectangle(leftX + 14, fy, leftW - 28, featCardH);
            using (var fb = new SolidBrush(t.Bg2)) FillRound(g, fb, fr, 12);
            using (var fp = new Pen(t.Border)) DrawRound(g, fp, fr, 12);
            // icon bubble
            var ib = new Rectangle(fr.X + 14, fr.Y + 18, 40, 40);
            using (var ibb = new SolidBrush(Color.FromArgb(28, accent))) FillRound(g, ibb, ib, 10);
            using (var iff = new Font("Segoe UI Emoji", 14f)) { var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }; g.DrawString(feat.Icon, iff, new SolidBrush(accent), ib, sf); }
            using (var ft = new Font("Segoe UI Semibold", 10.5f)) g.DrawString(feat.Title, ft, new SolidBrush(t.Text), fr.X + 66, fr.Y + 16);
            using (var fd = new Font("Segoe UI", 9f)) g.DrawString(feat.Text, fd, new SolidBrush(t.Muted), new RectangleF(fr.X + 66, fr.Y + 40, fr.Width - 80, 46));
            fy += featCardH + 10;
        }

        // right: hotkey + info
        var infoBox = new Rectangle(rightX, y, rightW, 200);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, infoBox, 16);
        using (var p = new Pen(t.Border)) DrawRound(g, p, infoBox, 16);
        using (var f = new Font("Segoe UI Semibold", 12f)) g.DrawString("Hotkey & Info", f, new SolidBrush(t.Text), rightX + 18, y + 14);
        int iy = y + 46;
        using (var f = new Font("Segoe UI", 9f)) g.DrawString("Globaler Hotkey:", f, new SolidBrush(t.Muted), rightX + 18, iy);
        int kx = rightX + 140; int ky = iy - 2;
        if (app.HotkeyParts.Length > 0)
        {
            foreach (var part in app.HotkeyParts)
            {
                var kw = (int)g.MeasureString(part, new Font("Segoe UI", 8.5f)).Width + 14;
                var kr = new Rectangle(kx, ky, kw, 24);
                using var kb = new SolidBrush(t.Bg2); FillRound(g, kb, kr, 6); using var kp = new Pen(t.Border); DrawRound(g, kp, kr, 6);
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(part, new Font("Segoe UI", 8.5f), new SolidBrush(t.Text2), kr, sf);
                kx = kr.Right + 6; if (part != app.HotkeyParts.Last()) { g.DrawString("+", new Font("Segoe UI", 8.5f), new SolidBrush(t.Muted), kx - 2, ky + 3); kx += 12; }
            }
        }
        else { using var f = new Font("Segoe UI", 9f); g.DrawString("Keiner", f, new SolidBrush(t.Text2), kx, iy); }
        iy += 34;
        var installPath = string.IsNullOrWhiteSpace(app.InstalledPath) ? "(nicht installiert)" : app.InstalledPath;
        var configPath = app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispLauncher")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), app.Info.Name);
        DrawInfoLine(g, "Installationspfad:", installPath, rightX + 18, ref iy, rightW - 36);
        DrawInfoLine(g, "Konfig:", configPath, rightX + 18, ref iy, rightW - 36);
        DrawInfoLine(g, "GitHub:", $"github.com/{app.Info.GitHubRepo}", rightX + 18, ref iy, rightW - 36);

        // active plugins
        var pluginsBox = new Rectangle(rightX, y + 216, rightW, Math.Max(120, featBoxH - 216));
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, pluginsBox, 16);
        using (var p = new Pen(t.Border)) DrawRound(g, p, pluginsBox, 16);
        using (var f = new Font("Segoe UI Semibold", 12f)) g.DrawString("Aktive Plugins", f, new SolidBrush(t.Text), rightX + 18, pluginsBox.Y + 14);
        var active = PluginService.GetActivePluginsForApp(app.Info.Name);
        int py = pluginsBox.Y + 44;
        if (active.Count == 0)
        {
            using var f = new Font("Segoe UI", 9f); g.DrawString("Keine aktiven Marketplace-Plugins\nfür diese App.", f, new SolidBrush(t.Muted), rightX + 18, py);
        }
        else
        {
            foreach (var pl in active.Take(6))
            {
                using var fb = new SolidBrush(Color.FromArgb(30, ThemeService.C(pl.TargetBadgeColor)));
                var pr = new Rectangle(rightX + 14, py, rightW - 28, 28);
                FillRound(g, fb, pr, 8);
                using var f = new Font("Segoe UI", 9f); g.DrawString($"{pl.Name}  v{pl.Version}", f, new SolidBrush(t.Text2), rightX + 22, py + 5);
                py += 34;
            }
        }

        y += Math.Max(featBoxH, 216 + Math.Max(120, featBoxH - 216)) + 16;

        // release notes
        var notesH = 220;
        var notesBox = new Rectangle(Pad, y, ClientSize.Width - Pad * 2, notesH);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, notesBox, 16);
        using (var p = new Pen(t.Border)) DrawRound(g, p, notesBox, 16);
        using (var f = new Font("Segoe UI Semibold", 12f)) g.DrawString("Release Notes (latest)", f, new SolidBrush(t.Text), Pad + 18, y + 14);
        using (var f = new Font("Segoe UI", 9f))
            g.DrawString(_detailNotes, f, new SolidBrush(t.Text2), new RectangleF(Pad + 18, y + 44, notesBox.Width - 36, notesBox.Height - 58));
        y += notesH + 10;
        return y;
    }

    private void DrawInfoLine(Graphics g, string label, string value, int x, ref int y, int maxW)
    {
        var t = ThemeService.Current;
        using var fl = new Font("Segoe UI", 9f);
        using var fv = new Font("Segoe UI", 9f);
        g.DrawString(label, fl, new SolidBrush(t.Muted), x, y);
        var labelW = (int)g.MeasureString(label, fl).Width + 8;
        // wrap value simply
        var vRect = new RectangleF(x + labelW, y, maxW - labelW, 36);
        g.DrawString(value, fv, new SolidBrush(t.Text2), vRect);
        y += 28;
    }
    private int DrawMarketplace(Graphics g, int y)
    {
        var t = ThemeService.Current;
        using (var f = new Font("Segoe UI Semibold", 22f)) g.DrawString("Crisp Marketplace", f, new SolidBrush(t.Text), Pad, y);
        var importRect = new Rectangle(ClientSize.Width - Pad - 150, y + 2, 150, 34);
        DrawSmallButton(g, importRect, "⬇ .crispplugin import", false);
        Hit(importRect, ImportPlugin);
        y += 40;
        using (var f = new Font("Segoe UI", 10f)) g.DrawString("Echte Plugins für die CrispSuite. Installieren, live nutzen, exportieren oder entfernen.", f, new SolidBrush(t.Muted), Pad, y);
        y += 30;

        // filters + search row
        string[] cats = ["All", "CrispRun", "CrispShot", "CrispDock", "CrispLauncher"];
        int fx = Pad;
        foreach (var cat in cats)
        {
            bool active = _marketFilter == cat;
            var label = cat == "All" ? "Alle" : cat;
            var w = (int)g.MeasureString(label, new Font("Segoe UI", 9f)).Width + 26;
            var r = new Rectangle(fx, y, w, 30);
            using (var b = new SolidBrush(active ? t.Accent : (_hover?.rect == r ? t.SurfaceHover : t.Surface))) FillRound(g, b, r, 8);
            using (var p = new Pen(active ? t.Accent : t.Border)) DrawRound(g, p, r, 8);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var tb = new SolidBrush(active ? (t.IsDark ? Color.Black : Color.White) : t.Text2)) g.DrawString(label, new Font("Segoe UI", 9f, active ? FontStyle.Bold : FontStyle.Regular), tb, r, sf);
            var catCopy = cat;
            Hit(r, () => { _marketFilter = catCopy; _scrollY = 0; Invalidate(); });
            fx += w + 8;
        }

        // search
        _searchRect = new Rectangle(ClientSize.Width - Pad - 280, y, 280, 30);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, _searchRect, 8);
        using (var p = new Pen(_searchFocused ? t.Accent : t.Border)) DrawRound(g, p, _searchRect, 8);
        var sTxt = string.IsNullOrEmpty(_searchText) ? "Suche Plugins..." : _searchText;
        using (var sb = new SolidBrush(string.IsNullOrEmpty(_searchText) ? t.Muted : t.Text)) g.DrawString(sTxt + (_searchFocused ? "|" : ""), new Font("Segoe UI", 9f), sb, _searchRect.X + 10, _searchRect.Y + 6);

        y += 42;
        var installedCount = _plugins.Count(p => p.IsInstalled);
        using (var f = new Font("Segoe UI", 9f)) g.DrawString($"{installedCount} von {_plugins.Count} Plugins installiert", f, new SolidBrush(t.Muted), Pad, y);
        y += 26;

        // filter list
        IEnumerable<CrispPlugin> q = _plugins;
        if (_marketFilter != "All") q = q.Where(p => p.TargetApp.Equals(_marketFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(_marketSearch)) q = q.Where(p => (p.Name + " " + p.Description + " " + p.TargetApp + " " + p.Category + " " + p.Author).Contains(_marketSearch, StringComparison.OrdinalIgnoreCase));
        var list = q.OrderByDescending(p => p.IsInstalled).ThenBy(p => p.TargetApp).ThenBy(p => p.Name).ToList();

        int gap = 16;
        int cardW = (ClientSize.Width - Pad * 2 - gap) / 2;
        int cardH = 196;
        for (int i = 0; i < list.Count; i++)
        {
            int col = i % 2; int row = i / 2;
            var r = new Rectangle(Pad + col * (cardW + gap), y + row * (cardH + gap), cardW, cardH);
            DrawPluginCard(g, r, list[i]);
        }
        int rows = (int)Math.Ceiling(list.Count / 2.0);
        y += Math.Max(60, rows * (cardH + gap)) + 24;
        if (list.Count == 0)
        {
            using var f = new Font("Segoe UI", 10f); g.DrawString("Keine Plugins gefunden.", f, new SolidBrush(t.Muted), Pad, y - 40);
        }
        return y;
    }

    private void DrawPluginCard(Graphics g, Rectangle r, CrispPlugin plugin)
    {
        var t = ThemeService.Current;
        var accent = ThemeService.C(plugin.TargetBadgeColor);
        bool hovered = _hover?.tag == plugin && _hover?.kind == "plugin";
        using (var b = new SolidBrush(hovered ? t.SurfaceHover : t.Surface)) FillRound(g, b, r, 16);
        using (var p = new Pen(plugin.IsInstalled ? Color.FromArgb(140, t.Success) : t.Border, plugin.IsInstalled ? 1.5f : 1f)) DrawRound(g, p, r, 16);
        // target badge
        using var badgeFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        using var smallFont = new Font("Segoe UI", 8.5f);
        var badgeRect = new Rectangle(r.X + 16, r.Y + 14, (int)g.MeasureString(plugin.TargetApp, smallFont).Width + 16, 22);
        using (var bb = new SolidBrush(Color.FromArgb(30, accent))) FillRound(g, bb, badgeRect, 6);
        g.DrawString(plugin.TargetApp, badgeFont, new SolidBrush(accent), badgeRect.X + 8, badgeRect.Y + 3);
        // category
        g.DrawString(plugin.Category, smallFont, new SolidBrush(t.Muted), badgeRect.Right + 10, r.Y + 17);
        if (plugin.IsInstalled)
        {
            using var sf = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            var st = "✓ Aktiv";
            var sw = (int)g.MeasureString(st, sf).Width;
            g.DrawString(st, sf, new SolidBrush(t.Success), r.Right - 16 - sw, r.Y + 16);
        }

        using (var nf = new Font("Segoe UI Semibold", 13f)) g.DrawString(plugin.Name, nf, new SolidBrush(t.Text), r.X + 16, r.Y + 44);
        using (var df = new Font("Segoe UI", 9f)) g.DrawString(plugin.Description, df, new SolidBrush(t.Text2), new RectangleF(r.X + 16, r.Y + 70, r.Width - 32, 36));
        using (var mf = new Font("Segoe UI", 8.5f)) g.DrawString($"von {plugin.Author}  ·  v{plugin.Version}  ·  {plugin.EntryType}", mf, new SolidBrush(t.Muted), r.X + 16, r.Y + 112);

        int by = r.Y + 142;
        if (!plugin.IsInstalled)
        {
            var installR = new Rectangle(r.X + 16, by, 120, 34);
            DrawAccentButton(g, installR, "Installieren", accent);
            Hit(installR, () => InstallPlugin(plugin));
        }
        else
        {
            var cfg = new Rectangle(r.X + 16, by, 110, 34);
            DrawSmallButton(g, cfg, "Konfigurieren", false);
            Hit(cfg, () => ConfigurePlugin(plugin));
            var exp = new Rectangle(cfg.Right + 8, by, 100, 34);
            DrawSmallButton(g, exp, "Exportieren", false);
            Hit(exp, () => ExportPlugin(plugin));
            var rem = new Rectangle(exp.Right + 8, by, 90, 34);
            DrawDangerButton(g, rem, "Entfernen");
            Hit(rem, () => RemovePlugin(plugin));
        }
    }
    private int DrawSubmit(Graphics g, int y)
    {
        var t = ThemeService.Current;
        using (var f = new Font("Segoe UI Semibold", 22f)) g.DrawString("Plugin einreichen", f, new SolidBrush(t.Text), Pad, y);
        y += 38;
        using (var f = new Font("Segoe UI", 10f)) g.DrawString("Erstelle ein .crispplugin, teste es lokal und reiche es direkt im richtigen CrispSuite-Repo ein.", f, new SolidBrush(t.Muted), Pad, y);
        y += 34;

        int gap = 18;
        int leftW = (int)((ClientSize.Width - Pad * 2 - gap) * 0.56);
        int rightW = ClientSize.Width - Pad * 2 - gap - leftW;
        int leftX = Pad; int rightX = Pad + leftW + gap;
        int boxH = 520;
        // left form
        var formBox = new Rectangle(leftX, y, leftW, boxH);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, formBox, 16);
        using (var p = new Pen(t.Border)) DrawRound(g, p, formBox, 16);
        using (var f = new Font("Segoe UI Semibold", 12f)) g.DrawString("Plugin-Manifest", f, new SolidBrush(t.Text), leftX + 18, y + 14);

        int fy = y + 44;
        fy = DrawField(g, leftX + 18, fy, (leftW - 48) / 2, "Name", "name");
        fy = DrawField(g, leftX + 18 + (leftW - 48) / 2 + 12, fy - 58, (leftW - 48) / 2, "ID (kleinbuchstaben)", "id");
        // target selector
        using (var lf = new Font("Segoe UI", 8.5f)) g.DrawString("Ziel-App (Repo-Routing)", lf, new SolidBrush(t.Muted), leftX + 18, fy);
        fy += 18;
        string[] targets = ["CrispRun", "CrispShot", "CrispDock", "CrispLauncher"];
        int tx = leftX + 18;
        foreach (var trg in targets)
        {
            bool active = _form["target"] == trg;
            var w = (int)g.MeasureString(trg, new Font("Segoe UI", 8.5f)).Width + 22;
            var r = new Rectangle(tx, fy, w, 28);
            var accent = ThemeService.C(trg switch { "CrispRun" => "#10B981", "CrispShot" => "#00E5FF", "CrispDock" => "#8B5CF6", _ => "#38BDF8" });
            using (var b = new SolidBrush(active ? Color.FromArgb(40, accent) : t.Bg2)) FillRound(g, b, r, 7);
            using (var p = new Pen(active ? accent : t.Border)) DrawRound(g, p, r, 7);
            using (var bf = new Font("Segoe UI", 8.5f, active ? FontStyle.Bold : FontStyle.Regular)) g.DrawString(trg, bf, new SolidBrush(active ? accent : t.Text2), r.X + 11, r.Y + 5);
            var tcopy = trg; Hit(r, () => { _form["target"] = tcopy; Invalidate(); });
            tx += w + 8;
        }
        fy += 40;
        fy = DrawField(g, leftX + 18, fy, (leftW - 48) / 2, "Kategorie", "category");
        fy = DrawField(g, leftX + 18 + (leftW - 48) / 2 + 12, fy - 58, (leftW - 48) / 2, "Autor", "author");
        fy = DrawField(g, leftX + 18, fy, (leftW - 48) / 2, "Version", "version");
        fy = DrawField(g, leftX + 18 + (leftW - 48) / 2 + 12, fy - 58, (leftW - 48) / 2, "Trigger / Prefix", "trigger");
        // entry type
        using (var lf = new Font("Segoe UI", 8.5f)) g.DrawString("Entry-Type", lf, new SolidBrush(t.Muted), leftX + 18, fy);
        fy += 18;
        string[] types = ["command", "workflow", "preset", "theme"];
        tx = leftX + 18;
        foreach (var et in types)
        {
            bool active = _form["entryType"] == et;
            var w = (int)g.MeasureString(et, new Font("Segoe UI", 8.5f)).Width + 22;
            var r = new Rectangle(tx, fy, w, 28);
            using (var b = new SolidBrush(active ? t.AccentSoft : t.Bg2)) FillRound(g, b, r, 7);
            using (var p = new Pen(active ? t.Accent : t.Border)) DrawRound(g, p, r, 7);
            using (var bf = new Font("Segoe UI", 8.5f, active ? FontStyle.Bold : FontStyle.Regular)) g.DrawString(et, bf, new SolidBrush(active ? t.Accent : t.Text2), r.X + 11, r.Y + 5);
            var c = et; Hit(r, () => { _form["entryType"] = c; Invalidate(); });
            tx += w + 8;
        }
        fy += 40;
        fy = DrawField(g, leftX + 18, fy, leftW - 36, "Beschreibung & Anwendungsfall", "desc", 48);
        fy = DrawField(g, leftX + 18, fy, leftW - 36, "Script / Payload (JSON)", "payload", 68);

        // actions (min 16px gap from last field)
        int ay = Math.Max(fy + 16, formBox.Bottom - 52);
        var testBtn = new Rectangle(leftX + 18, ay, 160, 34);
        DrawAccentButton(g, testBtn, "Lokal installieren & testen", t.Accent);
        Hit(testBtn, InstallLocalPlugin);
        var exportBtn = new Rectangle(testBtn.Right + 10, ay, 140, 34);
        DrawSmallButton(g, exportBtn, "Als .crispplugin export", false);
        Hit(exportBtn, ExportLocalPlugin);
        var ghBtn = new Rectangle(exportBtn.Right + 10, ay, 170, 34);
        DrawSmallButton(g, ghBtn, "Auf GitHub einreichen", false);
        Hit(ghBtn, SubmitToGitHub);

        // right preview
        var prevBox = new Rectangle(rightX, y, rightW, boxH);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, prevBox, 16);
        using (var p = new Pen(t.Border)) DrawRound(g, p, prevBox, 16);
        using (var f = new Font("Segoe UI Semibold", 12f)) g.DrawString("Vorschau & JSON", f, new SolidBrush(t.Text), rightX + 18, y + 14);
        // preview mini card
        var mini = new Rectangle(rightX + 18, y + 44, rightW - 36, 150);
        using (var b = new SolidBrush(t.Bg2)) FillRound(g, b, mini, 12);
        using (var p = new Pen(t.Border)) DrawRound(g, p, mini, 12);
        var pTarget = string.IsNullOrWhiteSpace(_form["target"]) ? "CrispRun" : _form["target"];
        var pAccent = ThemeService.C(pTarget switch { "CrispRun" => "#10B981", "CrispShot" => "#00E5FF", "CrispDock" => "#8B5CF6", _ => "#38BDF8" });
        using (var bb = new SolidBrush(Color.FromArgb(30, pAccent))) { var br = new Rectangle(mini.X + 12, mini.Y + 12, (int)g.MeasureString(pTarget, new Font("Segoe UI", 8.5f)).Width + 16, 22); FillRound(g, bb, br, 6); g.DrawString(pTarget, new Font("Segoe UI", 8.5f, FontStyle.Bold), new SolidBrush(pAccent), br.X + 8, br.Y + 3); }
        using (var nf = new Font("Segoe UI Semibold", 12f)) g.DrawString(string.IsNullOrWhiteSpace(_form["name"]) ? "Plugin-Name" : _form["name"], nf, new SolidBrush(t.Text), mini.X + 12, mini.Y + 44);
        using (var df = new Font("Segoe UI", 9f)) g.DrawString(string.IsNullOrWhiteSpace(_form["desc"]) ? "Beschreibung erscheint hier." : _form["desc"], df, new SolidBrush(t.Text2), new RectangleF(mini.X + 12, mini.Y + 70, mini.Width - 24, 40));
        using (var mf = new Font("Segoe UI", 8.5f)) g.DrawString($"von {(string.IsNullOrWhiteSpace(_form["author"]) ? "Autor" : _form["author"])}  ·  v{(string.IsNullOrWhiteSpace(_form["version"]) ? "1.0.0" : _form["version"])}  ·  {_form["entryType"]}", mf, new SolidBrush(t.Muted), mini.X + 12, mini.Y + 120);

        // json
        var json = BuildPluginJson();
        using (var jf = new Font("Consolas", 8.5f)) g.DrawString(json, jf, new SolidBrush(t.Text2), new RectangleF(rightX + 18, y + 210, rightW - 36, 250));

        // repo target
        var repo = RepoForTarget(_form["target"]);
        using (var rf = new Font("Segoe UI", 9f, FontStyle.Bold)) g.DrawString($"Ziel-Repository: github.com/{repo}", rf, new SolidBrush(t.Accent), rightX + 18, y + 470);

        // status
        if (!string.IsNullOrWhiteSpace(_submitStatus))
        {
            var sb = new Rectangle(leftX, y + boxH + 12, leftW, 36);
            using (var b = new SolidBrush(_submitOk ? Color.FromArgb(30, t.Success) : Color.FromArgb(30, t.Danger))) FillRound(g, b, sb, 10);
            using (var f = new Font("Segoe UI", 9f)) g.DrawString(_submitStatus, f, new SolidBrush(_submitOk ? t.Success : t.Danger), sb.X + 12, sb.Y + 9);
        }

        return y + boxH + 60;
    }

    private int DrawField(Graphics g, int x, int y, int w, string label, string key, int height = 34)
    {
        var t = ThemeService.Current;
        using (var lf = new Font("Segoe UI", 8.5f)) g.DrawString(label, lf, new SolidBrush(t.Muted), x, y);
        var box = new Rectangle(x, y + 18, w, height);
        bool active = _activeField == key;
        using (var b = new SolidBrush(t.Bg2)) FillRound(g, b, box, 8);
        using (var p = new Pen(active ? t.Accent : t.Border)) DrawRound(g, p, box, 8);
        var val = _form.TryGetValue(key, out var v) ? v : "";
        var display = val + (active ? "|" : "");
        using (var f = new Font(key == "payload" ? "Consolas" : "Segoe UI", 9f))
            g.DrawString(display, f, new SolidBrush(t.Text), new RectangleF(box.X + 10, box.Y + 7, box.Width - 20, box.Height - 10));
        Hit(box, () => { _activeField = key; _searchFocused = false; Invalidate(); }, "field", key);
        return y + 18 + height + 8;
    }
    private int DrawSettings(Graphics g, int y)
    {
        var t = ThemeService.Current;
        using (var f = new Font("Segoe UI Semibold", 22f)) g.DrawString("Einstellungen", f, new SolidBrush(t.Text), Pad, y);
        y += 44;

        var box = new Rectangle(Pad, y, ClientSize.Width - Pad * 2, 360);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, box, 16);
        using (var p = new Pen(t.Border)) DrawRound(g, p, box, 16);

        int yy = y + 20;
        using (var f = new Font("Segoe UI Semibold", 12f)) g.DrawString("Allgemein", f, new SolidBrush(t.Text), Pad + 20, yy); yy += 34;
        yy = ToggleRow(g, "Minimieren in den Tray beim Schließen", _settings.MinimizeToTrayOnClose, Pad + 20, yy, v => { _settings.MinimizeToTrayOnClose = v; SaveSettings(); });
        yy = ToggleRow(g, "Nach dem Starten einer App minimieren", _settings.MinimizeToTrayAfterLaunch, Pad + 20, yy, v => { _settings.MinimizeToTrayAfterLaunch = v; SaveSettings(); });
        yy = ToggleRow(g, "Minimiert starten", _settings.StartMinimized, Pad + 20, yy, v => { _settings.StartMinimized = v; SaveSettings(); });
        yy = ToggleRow(g, "Beim Start nach Updates suchen", _settings.AutoCheckUpdates, Pad + 20, yy, v => { _settings.AutoCheckUpdates = v; SaveSettings(); });
        yy = ToggleRow(g, "Mit Windows starten", _settings.AutoStart, Pad + 20, yy, v => { _settings.AutoStart = v; InstallService.SetAutoStart(v); SaveSettings(); });
        yy += 10;
        var upd = new Rectangle(Pad + 20, yy, 180, 32); DrawSmallButton(g, upd, "Nach Updates suchen", false); Hit(upd, () => _ = CheckForUpdatesAsync(false));
        var plug = new Rectangle(upd.Right + 10, yy, 160, 32); DrawSmallButton(g, plug, "Plugin-Ordner öffnen", false); Hit(plug, OpenPluginFolder);
        var uni = new Rectangle(plug.Right + 10, yy, 170, 32); DrawDangerButton(g, uni, "CrispLauncher deinstallieren"); Hit(uni, ConfirmUninstallLauncher);

        // Paths & live status card
        int pathsY = box.Bottom + 16;
        var pathsBox = new Rectangle(Pad, pathsY, ClientSize.Width - Pad * 2, 160);
        using (var b2 = new SolidBrush(t.Surface)) FillRound(g, b2, pathsBox, 16);
        using (var p2 = new Pen(t.Border)) DrawRound(g, p2, pathsBox, 16);
        int ly = pathsY + 18;
        using (var f = new Font("Segoe UI Semibold", 12f)) g.DrawString("Pfade & Live-Status", f, new SolidBrush(t.Text), Pad + 20, ly); ly += 32;
        var activeCount = PluginService.LoadRegistry().Count(p => p.IsEnabled);
        string[] statusLines = new[]
        {
            $"Aktive Plugins: %AppData%\\CrispSuite\\active-plugins.json ({activeCount} aktiv)",
            "Plugin-Ordner: %AppData%\\CrispSuite\\plugins\\",
            "Launcher-Einstellungen: %AppData%\\CrispLauncher\\settings.json",
            "Theme-Override: %AppData%\\CrispSuite\\theme.json"
        };
        using (var f = new Font("Segoe UI", 9f))
        {
            foreach (var line in statusLines)
            {
                g.DrawString(line, f, new SolidBrush(t.Text2), Pad + 20, ly);
                ly += 22; // fixed line spacing
            }
        }

        // version note
        using (var fv = new Font("Segoe UI", 9f)) g.DrawString($"CrispLauncher v{UpdateManager.CurrentVersion}  ·  Native WinForms  ·  Single-File  ·  < 30 MB RAM Ziel", fv, new SolidBrush(t.Muted), Pad + 20, pathsBox.Bottom - 28);
        return pathsBox.Bottom + 20;
    }

    private int ToggleRow(Graphics g, string label, bool value, int x, int y, Action<bool> onToggle)
    {
        var t = ThemeService.Current;
        using (var f = new Font("Segoe UI", 10f)) g.DrawString(label, f, new SolidBrush(t.Text), x, y + 2);
        var r = new Rectangle(ClientSize.Width - Pad - 70, y, 50, 26);
        using (var b = new SolidBrush(value ? t.Accent : t.Bg2)) FillRound(g, b, r, 13);
        using (var p = new Pen(value ? t.Accent : t.Border)) DrawRound(g, p, r, 13);
        var knob = new Rectangle(value ? r.Right - 22 : r.X + 4, r.Y + 4, 18, 18);
        using (var kb = new SolidBrush(value ? (t.IsDark ? Color.Black : Color.White) : t.Muted)) g.FillEllipse(kb, knob);
        Hit(r, () => { onToggle(!value); Invalidate(); });
        return y + 38;
    }

    // Actions
    private async Task PrimaryActionAsync(CrispAppEntry app)
    {
        try
        {
            if (app.IsInstalled && !app.UpdateAvailable)
            {
                CrispSuiteService.Launch(app);
                if (_settings.MinimizeToTrayAfterLaunch) { Hide(); ShowInTaskbar = false; }
                await Task.Delay(900);
                RefreshApps(true);
            }
            else
            {
                _submitStatus = $"Installiere {app.Info.Name}...";
                _submitOk = true; Invalidate();
                await CrispSuiteService.InstallOrUpdateAsync(app.Info);
                await RefreshAppsWithUpdatesAsync();
                MessageBox.Show(this, $"{app.Info.Name} wurde installiert/aktualisiert.", "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshApps(true);
        }
    }

    private void UninstallApp(CrispAppEntry app)
    {
        if (app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase)) { _view = "settings"; Invalidate(); return; }
        var confirm = MessageBox.Show(this, $"{app.Info.Name} wirklich deinstallieren?", "CrispLauncher", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (confirm != DialogResult.Yes) return;
        try { CrispSuiteService.Uninstall(app); RefreshApps(true); _detailApp = _apps.FirstOrDefault(a => a.Info.Name == app.Info.Name) ?? _detailApp; Invalidate(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void InstallPlugin(CrispPlugin plugin)
    {
        try
        {
            PluginService.Install(plugin);
            if (plugin.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && plugin.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
            {
                var pal = PluginService.GetActiveLauncherThemePalette();
                if (pal is not null) { _settings.Theme = "Dark"; ThemeService.Apply(AppTheme.Dark, pal); SaveSettings(); }
            }
            LoadMarketplace(); Invalidate();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Plugin", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void RemovePlugin(CrispPlugin plugin)
    {
        try
        {
            PluginService.Uninstall(plugin);
            // if removed theme plugin was active, revert to base theme
            if (plugin.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && plugin.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
            {
                var pal = PluginService.GetActiveLauncherThemePalette();
                if (pal is null) ThemeService.Apply(ThemeService.Parse(_settings.Theme), null);
                else ThemeService.Apply(AppTheme.Dark, pal);
            }
            LoadMarketplace(); Invalidate();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Plugin", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ExportPlugin(CrispPlugin plugin)
    {
        try { var path = PluginService.ExportPlugin(plugin, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); MessageBox.Show(this, $"Exportiert nach:\n{path}", "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Plugin", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ConfigurePlugin(CrispPlugin plugin)
    {
        try
        {
            // ensure manifest exists
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite", "plugins", plugin.Id);
            Directory.CreateDirectory(dir);
            var manifest = Path.Combine(dir, "plugin.json");
            if (!File.Exists(manifest)) File.WriteAllText(manifest, JsonSerializer.Serialize(plugin, new JsonSerializerOptions { WriteIndented = true }));
            Process.Start(new ProcessStartInfo { FileName = "notepad.exe", Arguments = "\"" + manifest + "\"", UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Plugin", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ImportPlugin()
    {
        using var dlg = new OpenFileDialog { Title = "Crisp Plugin importieren", Filter = "Crisp Plugin (*.crispplugin)|*.crispplugin|Alle Dateien (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var p = PluginService.ImportPlugin(dlg.FileName);
            if (p.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && p.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
            {
                var pal = PluginService.GetActiveLauncherThemePalette();
                if (pal is not null) ThemeService.Apply(AppTheme.Dark, pal);
            }
            LoadMarketplace(); Invalidate();
            MessageBox.Show(this, $"'{p.Name}' importiert und aktiviert.", "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Plugin", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private CrispPlugin BuildPluginFromForm() => new()
    {
        Name = _form["name"].Trim(), Id = _form["id"].Trim().ToLowerInvariant(), TargetApp = _form["target"],
        Category = _form["category"].Trim(), Author = _form["author"].Trim(), Version = _form["version"].Trim(),
        EntryType = _form["entryType"], TriggerPrefix = _form["trigger"].Trim(), Description = _form["desc"].Trim(), ScriptOrPayload = _form["payload"].Trim()
    };

    private string BuildPluginJson() => JsonSerializer.Serialize(BuildPluginFromForm(), new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    private static string RepoForTarget(string target) => target switch { "CrispShot" => "silasnetwin/CrispShot", "CrispDock" => "silasnetwin/CrispDock", "CrispRun" => "silasnetwin/CrispRun", _ => "silasnetwin/CrispLauncher" };

    private void InstallLocalPlugin()
    {
        try { var p = BuildPluginFromForm(); PluginService.Validate(p); PluginService.Install(p); if (p.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && p.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase)) { var pal = PluginService.GetActiveLauncherThemePalette(); if (pal is not null) ThemeService.Apply(AppTheme.Dark, pal); } LoadMarketplace(); _submitStatus = $"✓ '{p.Name}' lokal installiert und aktiviert."; _submitOk = true; Invalidate(); }
        catch (Exception ex) { _submitStatus = "✕ " + ex.Message; _submitOk = false; Invalidate(); }
    }

    private void ExportLocalPlugin()
    {
        try { var p = BuildPluginFromForm(); PluginService.Validate(p); var path = PluginService.ExportPlugin(p, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); _submitStatus = $"✓ Exportiert: {path}"; _submitOk = true; Invalidate(); }
        catch (Exception ex) { _submitStatus = "✕ " + ex.Message; _submitOk = false; Invalidate(); }
    }

    private void SubmitToGitHub()
    {
        try
        {
            var p = BuildPluginFromForm(); PluginService.Validate(p);
            var json = BuildPluginJson();
            var repo = RepoForTarget(p.TargetApp);
            var title = Uri.EscapeDataString($"[Plugin Submission] {p.Name} v{p.Version} ({p.TargetApp})");
            var bodyText = $"## Plugin-Steckbrief\n" +
                $"- **Name:** {p.Name}\n- **ID:** {p.Id}\n- **Ziel-App:** {p.TargetApp}\n- **Kategorie:** {p.Category}\n- **Version:** {p.Version}\n- **Autor:** {p.Author}\n- **Entry-Type:** {p.EntryType}\n- **Trigger/Prefix:** {(string.IsNullOrWhiteSpace(p.TriggerPrefix) ? "(keiner)" : p.TriggerPrefix)}\n\n" +
                $"## Funktionsbeschreibung & Anwendungsfall\n{p.Description}\n\n" +
                $"## Vollständiges plugin.json Manifest\n`json\n{json}\n`\n\n" +
                $"## Prüf-Checkliste für Maintainer\n- [x] Manifest lokal validiert\n- [ ] Keine externen unsicheren Binaries\n- [ ] Kompatibel mit aktueller {p.TargetApp}-Version\n\n" +
                $"---\n*Eingereicht über CrispLauncher Plugin Builder.*";
            var url = $"https://github.com/{repo}/issues/new?title={title}&labels={Uri.EscapeDataString("plugin-submission")}&body={Uri.EscapeDataString(bodyText)}";
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            _submitStatus = $"✓ GitHub-Issue geöffnet: github.com/{repo}"; _submitOk = true; Invalidate();
        }
        catch (Exception ex) { _submitStatus = "✕ " + ex.Message; _submitOk = false; Invalidate(); }
    }

    private async Task CheckForUpdatesAsync(bool silent)
    {
        try
        {
            var result = await UpdateManager.CheckForUpdatesAsync();
            if (result is null) { if (!silent) MessageBox.Show(this, "Keine Update-Information verfügbar.", "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (!result.IsUpdateAvailable) { if (!silent) MessageBox.Show(this, $"CrispLauncher ist aktuell (v{result.CurrentVersion}).", "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            var r = MessageBox.Show(this, $"Update verfügbar: v{result.CurrentVersion} → v{result.LatestVersion}\n\nJetzt herunterladen und installieren?", "CrispLauncher Update", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r != DialogResult.Yes) return;
            var path = await UpdateManager.DownloadUpdateAsync(result.DownloadUrl);
            if (string.IsNullOrWhiteSpace(path)) { MessageBox.Show(this, "Download fehlgeschlagen.", "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            UpdateManager.ApplyUpdateAndRestart(path);
            ExitApp();
        }
        catch (Exception ex) { if (!silent) MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void OpenPluginFolder()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite", "plugins");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private void ConfirmUninstallLauncher()
    {
        var confirm = MessageBox.Show(this, "CrispLauncher wirklich deinstallieren?\n\nDie App wird beendet und entfernt. App-Daten werden gelöscht.", "CrispLauncher deinstallieren", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (confirm != DialogResult.Yes) return;
        try
        {
            InstallService.RemoveAutoStart();
            InstallService.RemoveUninstallRegistration();
            InstallService.RemoveStartMenuShortcut();
            InstallService.LaunchSelfDelete(deleteData: true);
        }
        catch { }
        ExitApp();
    }

    // Helpers
    private static List<FeatureCard> GetFeatures(string appName) => appName switch
    {
        "CrispShot" => new() { new("📸", "Blitzschnelle Screenshots", "Bereichs- & Vollbild-Screenshots per Ctrl+Shift+S - sofort bereit."), new("✏️", "Live-Annotation-Editor", "Pfeile, Text, Blur, Rahmen und Highlights direkt im Editor."), new("📋", "Clipboard & Export", "Automatischer Clipboard- und Ordner-Export für schnelle Workflows."), new("🪟", "Native Win11-Integration", "Tray-Integration, Dark/Light und saubere Windows-11-Optik.") },
        "CrispDock" => new() { new("📦", "Drag-&-Drop-Shelf", "Dateien, Ordner, Bilder & Links schwebend parken und wieder ziehen."), new("🫨", "Shake-to-Open", "Dock per Maus-Shake öffnen - Empfindlichkeit einstellbar."), new("⌨️", "Globaler Hotkey", "Ctrl+Shift+D blendet CrispDock sofort ein oder aus."), new("✨", "Auto-Hide", "Verschwindet automatisch nach dem Drag-Out - bleibt unaufdringlich.") },
        "CrispRun" => new() { new("⚡", "Instant-Befehlszeile", "Ctrl+Space öffnet die Spotlight-Leiste in unter 20 ms."), new("🧮", "Rechner & Converter", "Live-Taschenrechner, Einheiten- und Währungsumrechnung."), new("🔎", "Web-Schnellsuche", "Shortcuts wie g, yt, gh und Systembefehle direkt ausführen."), new("🧩", "Marketplace-Plugins", "Live-Anbindung an Crisp Marketplace Plugins & Commands.") },
        _ => new() { new("🎛️", "CrispSuite-Zentrale", "Steuere alle CrispSuite-Apps von einem Hub aus."), new("📊", "Live-Telemetrie", "RAM-, Prozess- und Versions-Status in Echtzeit."), new("🧩", "Plugin Marketplace", "Installiere .crispplugin-Erweiterungen mit einem Klick."), new("🛠️", "Plugin-Builder", "Erstelle, teste und reiche Plugins per GitHub-Flow ein.") }
    };

    private void DrawAccentButton(Graphics g, Rectangle r, string text, Color accent)
    {
        var hover = _hover?.rect == r;
        using var b = new SolidBrush(hover ? ControlPaint.Light(accent, 0.15f) : accent);
        FillRound(g, b, r, 8);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var f = new Font("Segoe UI Semibold", 9f);
        // pick foreground
        var lum = (accent.R * 30 + accent.G * 59 + accent.B * 11) / 100;
        using var tb = new SolidBrush(lum > 140 ? Color.FromArgb(20, 20, 20) : Color.White);
        g.DrawString(text, f, tb, r, sf);
    }

    private void DrawSmallButton(Graphics g, Rectangle r, string text, bool active)
    {
        var t = ThemeService.Current;
        bool hover = _hover?.rect == r;
        using var b = new SolidBrush(active ? t.AccentSoft : (hover ? t.SurfaceHover : t.Bg2));
        FillRound(g, b, r, 8);
        using var p = new Pen(active ? t.Accent : t.Border);
        DrawRound(g, p, r, 8);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var f = new Font("Segoe UI", 9f);
        using var tb = new SolidBrush(active ? t.Accent : t.Text2);
        g.DrawString(text, f, tb, r, sf);
    }

    private void DrawDangerButton(Graphics g, Rectangle r, string text)
    {
        var t = ThemeService.Current;
        bool hover = _hover?.rect == r;
        using var b = new SolidBrush(hover ? Color.FromArgb(35, t.Danger) : Color.Transparent);
        FillRound(g, b, r, 8);
        using var p = new Pen(Color.FromArgb(hover ? 180 : 90, t.Danger));
        DrawRound(g, p, r, 8);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var f = new Font("Segoe UI", 9f);
        using var tb = new SolidBrush(t.Danger);
        g.DrawString(text, f, tb, r, sf);
    }

    private static void FillRound(Graphics g, Brush b, Rectangle r, int radius)
    {
        using var path = RoundPath(r, radius);
        g.FillPath(b, path);
    }
    private static void DrawRound(Graphics g, Pen p, Rectangle r, int radius)
    {
        using var path = RoundPath(r, radius);
        g.DrawPath(p, path);
    }
    private static GraphicsPath RoundPath(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}





