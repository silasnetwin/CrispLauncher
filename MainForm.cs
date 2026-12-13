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
    private readonly Action _parkAction;
    private readonly Action _exitAction;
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
    private string _marketStateFilter = "all"; // all|installed|available|updates
    private string _marketCategoryFilter = "All";
    private string _marketStatus = "Lokaler Katalog";
    private bool _marketSyncing;
    private readonly Dictionary<string, Bitmap?> _previewCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _previewLoading = new(StringComparer.OrdinalIgnoreCase);
    private Rectangle _searchRect;
    private bool _searchFocused;
    private string _searchText = "";

    // agent prompt generator state
    private readonly Dictionary<string, string> _form = new()
    {
        ["name"] = "", ["id"] = "", ["target"] = "CrispRun", ["category"] = "Produktivitaet",
        ["author"] = "community", ["version"] = "1.0.0", ["entryType"] = "command",
        ["trigger"] = "", ["desc"] = "", ["payload"] = ""
    };
    private string _agent = "OpenCode";
    private string _submitStatus = "";
    private bool _submitOk = true;
    private string _activeField = "";
    private string _toast = "";
    private DateTime _toastUntil = DateTime.MinValue;

    // hit regions
    private readonly List<(Rectangle rect, Action action, string kind, object? tag)> _hits = new();
    private (Rectangle rect, Action action, string kind, object? tag)? _hover;

    // context menu
    private CrispAppEntry? _menuApp;
    private Rectangle _menuRect;
    private readonly List<(Rectangle rect, Action action, string label, bool danger)> _menuItems = new();

    private int _scrollY = 0;
    private int _contentHeight = 0;
    private const int Pad = 28;
    private const int TopNavH = 56;

    public MainForm(AppSettings settings, Action parkAction, Action exitAction)
    {
        _settings = settings;
        _parkAction = parkAction;
        _exitAction = exitAction;
        Text = "CrispLauncher";
        Size = new Size(980, 650);
        MinimumSize = new Size(940, 620);
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Font = new Font("Segoe UI", 9.5f);
        BackColor = ThemeService.Current.Bg;
        Icon = LoadAppIcon();

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 10000 };
        _refreshTimer.Tick += (_, _) => RefreshApps(silent: true);

        AllowDrop = true;
        DragEnter += MainForm_DragEnter;
        DragDrop += MainForm_DragDrop;

        KeyPreview = true;
        KeyDown += MainForm_KeyDown;
        MouseDown += MainForm_MouseDown;
        MouseMove += MainForm_MouseMove;
        MouseLeave += (_, _) => { _hover = null; Invalidate(); };
        MouseWheel += MainForm_MouseWheel;
        Resize += MainForm_Resize;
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
        InstallService.EnsureStartMenuShortcut();
        InstallService.EnsureUninstallRegistration();
        if (_settings.AutoStart) InstallService.SetAutoStart(true);
        RefreshApps(silent: true);
        LoadMarketplace();
        _refreshTimer.Start();
        CheckWhatsNew();
        if (ShouldAutoCheckUpdates()) _ = CheckForUpdatesAsync(silent: true);
    }

    public void ShowMainWindow() { if (IsDisposed) return; Show(); ShowInTaskbar = true; WindowState = FormWindowState.Normal; Activate(); }
    public void OpenSettingsView() { _view = "settings"; _scrollY = 0; Invalidate(); }
    public void TriggerUpdateCheckFromTray() { _ = CheckForUpdatesAsync(false); }

    private bool ShouldAutoCheckUpdates()
    {
        if (!_settings.AutoCheckUpdates) return false;
        var last = _settings.LastUpdateCheckUtc;
        if (last is null) return true;
        return (DateTime.UtcNow - last.Value) >= TimeSpan.FromHours(24);
    }

    private void CheckWhatsNew()
    {
        try
        {
            var cur = UpdateManager.CurrentVersion;
            var last = _settings.LastSeenVersion;
            if (string.IsNullOrWhiteSpace(last))
            {
                _settings.LastSeenVersion = cur;
                SaveSettings();
                return;
            }
            if (string.Equals(last.Trim(), cur.Trim(), StringComparison.OrdinalIgnoreCase)) return;

            _settings.LastSeenVersion = cur;
            SaveSettings();
            Logger.Info($"Updated to v{cur} (from v{last})");

            var r = MessageBox.Show(this,
                $"CrispLauncher wurde auf v{cur} aktualisiert.\n\nRelease Notes anzeigen?",
                "What's New", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r == DialogResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo { FileName = $"https://github.com/silasnetwin/CrispLauncher/releases/tag/v{cur}", UseShellExecute = true }); } catch { }
            }
        }
        catch (Exception ex) { Logger.Error("WhatsNew check failed", ex); }
    }
    public void AllowRealClose() { _allowRealClose = true; }

    private void MainForm_Resize(object? sender, EventArgs e)
    {
        if (!_exitRequested && !_allowRealClose && _settings.MinimizeToTrayOnClose && WindowState == FormWindowState.Minimized)
        {
            // Park to tray for zero-ui-idle
            BeginInvoke(new Action(() =>
            {
                try { _parkAction(); } catch { Hide(); ShowInTaskbar = false; WindowState = FormWindowState.Normal; }
            }));
            return;
        }
        Invalidate();
    }

    private void ExitApp() { _exitRequested = true; SaveSettings(); _exitAction(); }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exitRequested && !_allowRealClose && _settings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            // Zero-UI-idle: close and dispose the main form, keep tray alive
            BeginInvoke(new Action(() =>
            {
                try { _refreshTimer.Stop(); _parkAction(); } catch { Hide(); ShowInTaskbar = false; }
            }));
            return;
        }
        _refreshTimer.Stop();
        SaveSettings();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refreshTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void SaveSettings() { try { SettingsService.Save(_settings); } catch { } }

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    private static void TrimMemory()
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
        if (IsDisposed || Disposing) return;
        try
        {
            var previous = _apps;
            var next = CrispSuiteService.GetApps(previous);

            // Keep detail view bound to the current app instance.
            if (_detailApp is not null)
            {
                var match = next.FirstOrDefault(x => x.Info.Name.Equals(_detailApp.Info.Name, StringComparison.OrdinalIgnoreCase));
                if (match is not null) _detailApp = match;
            }

            _apps = next;

            // Dispose only bitmaps that are no longer referenced anywhere.
            foreach (var a in previous)
            {
                try
                {
                    if (a.IconBitmap is null) continue;
                    bool stillUsed = _apps.Any(n => ReferenceEquals(n.IconBitmap, a.IconBitmap)) || ReferenceEquals(_detailApp?.IconBitmap, a.IconBitmap);
                    if (!stillUsed) a.IconBitmap.Dispose();
                }
                catch { }
            }

            Invalidate();

            if (!silent) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (!ShouldCheckSuiteAppUpdates()) return;
                await CrispSuiteService.RefreshUpdateInfoAsync(_apps);
                _settings.LastSuiteAppsUpdateCheckUtc = DateTime.UtcNow;
                SaveSettings();
                try { BeginInvoke(() => { Invalidate(); }); } catch { }
                }
                catch { }
            });
        }
        catch { }
    }


    private bool ShouldCheckSuiteAppUpdates()
    {
        if (!_settings.AutoCheckUpdates) return false;
        var last = _settings.LastSuiteAppsUpdateCheckUtc;
        if (last is null) return true;
        return (DateTime.UtcNow - last.Value) >= TimeSpan.FromHours(6);
    }

    private async Task RefreshAppsWithUpdatesAsync()
    {
        var previous = _apps;
        var next = CrispSuiteService.GetApps(previous);

        if (_detailApp is not null)
        {
            var match = next.FirstOrDefault(x => x.Info.Name.Equals(_detailApp.Info.Name, StringComparison.OrdinalIgnoreCase));
            if (match is not null) _detailApp = match;
        }

        _apps = next;

        foreach (var a in previous)
        {
            try
            {
                if (a.IconBitmap is null) continue;
                bool stillUsed = _apps.Any(n => ReferenceEquals(n.IconBitmap, a.IconBitmap)) || ReferenceEquals(_detailApp?.IconBitmap, a.IconBitmap);
                if (!stillUsed) a.IconBitmap.Dispose();
            }
            catch { }
        }

        Invalidate();
        await CrispSuiteService.RefreshUpdateInfoAsync(_apps);
        Invalidate();
    }

    private void RequestPreview(CrispPlugin plugin)
    {
        var url = (plugin.PreviewUrl ?? "").Trim();
        if (string.IsNullOrWhiteSpace(url)) return;
        if (_previewCache.ContainsKey(plugin.Id)) return;
        if (!_previewLoading.Add(plugin.Id)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) { _previewCache[plugin.Id] = null; return; }
                var host = uri.Host;
                bool trusted = host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
                    || host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                    || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
                if (!trusted) { _previewCache[plugin.Id] = null; return; }

                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("CrispLauncher/" + UpdateManager.CurrentVersion);
                using var resp = await http.GetAsync(uri);
                if (!resp.IsSuccessStatusCode) { _previewCache[plugin.Id] = null; return; }
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length > 1_500_000) { _previewCache[plugin.Id] = null; return; }
                using var ms = new MemoryStream(bytes);
                using var img = Image.FromStream(ms);
                var bmp = new Bitmap(img);
                _previewCache[plugin.Id] = bmp;
                try { BeginInvoke(() => Invalidate()); } catch { }
            }
            catch { try { _previewCache[plugin.Id] = null; } catch { } }
            finally { _previewLoading.Remove(plugin.Id); }
        });
    }

    private void LoadMarketplace(bool forceRefresh = false)
    {
        _plugins = PluginService.GetMarketplacePlugins();
        _marketStatus = PluginService.LastMarketplaceStatus;
        if (_marketSyncing) { Invalidate(); return; }
        _marketSyncing = true;
        _marketStatus = "GitHub Sync…";
        Invalidate();
        _ = Task.Run(async () =>
        {
            try
            {
                var list = forceRefresh
                    ? await PluginService.RefreshMarketplaceCatalogAsync()
                    : await PluginService.GetMarketplacePluginsAsync();
                try
                {
                    BeginInvoke(() =>
                    {
                        _plugins = list;
                        _marketStatus = PluginService.LastMarketplaceStatus;
                        _marketSyncing = false;
                        Invalidate();
                    });
                }
                catch { }
            }
            catch
            {
                try { BeginInvoke(() => { _marketSyncing = false; _marketStatus = PluginService.LastMarketplaceStatus; Invalidate(); }); } catch { }
            }
        });
    }

    private void MainForm_MouseWheel(object? sender, MouseEventArgs e)
    {
        var max = Math.Max(0, _contentHeight - (ClientSize.Height - TopNavH - 20));
        _scrollY = Math.Clamp(_scrollY - e.Delta / 2, 0, max);
        Invalidate();
    }

    private void MainForm_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape && _menuApp is not null) { CloseMenu(); e.Handled = true; return; }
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
        if (_menuApp is not null)
        {
            var mi = _menuItems.LastOrDefault(h => h.rect.Contains(e.Location));
            if (mi.rect.Width != 0) { Cursor = Cursors.Hand; return; }
        }
        var hit = _hits.LastOrDefault(h => h.rect.Contains(e.Location));
        if (hit.rect.Width == 0 && hit.rect.Height == 0) { if (_hover is not null) { _hover = null; Cursor = Cursors.Default; Invalidate(); } return; }
        if (_hover is null || _hover.Value.rect != hit.rect) { _hover = hit; Cursor = Cursors.Hand; Invalidate(); }
    }

    private void MainForm_MouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (_menuApp is not null)
        {
            var mi = _menuItems.LastOrDefault(h => h.rect.Contains(e.Location));
            if (mi.action is not null) { var act = mi.action; CloseMenu(); act(); return; }
            CloseMenu(); Invalidate(); return;
        }
        if (_searchRect.Contains(e.Location) && _view == "market") { _searchFocused = true; _activeField = ""; Invalidate(); return; }
        foreach (var hit in _hits.Where(h => h.kind == "field").ToList())
        {
            if (hit.rect.Contains(e.Location)) { _activeField = hit.tag as string ?? ""; _searchFocused = false; Invalidate(); return; }
        }
        _searchFocused = false;
        var clicked = _hits.LastOrDefault(h => h.rect.Contains(e.Location) && h.kind != "field");
        if (clicked.action is not null) clicked.action();
    }

    private void CloseMenu() { _menuApp = null; _menuItems.Clear(); _menuRect = Rectangle.Empty; }

    private void OpenAppMenu(CrispAppEntry app, Point anchor)
    {
        _menuApp = app;
        _menuItems.Clear();
        int w = 210; int itemH = 34; int pad = 6;
        var labels = new (string label, Action action, bool danger)[]
        {
            ("Details", () => OpenDetail(app), false),
            ("Installationsordner öffnen", () => CrispSuiteService.OpenFolder(app), false),
            ("Auf GitHub ansehen", () => Process.Start(new ProcessStartInfo { FileName = $"https://github.com/{app.Info.GitHubRepo}", UseShellExecute = true }), false),
            ("Deinstallieren", () => UninstallApp(app), true),
        };
        int h = pad * 2 + labels.Length * itemH;
        int x = Math.Min(anchor.X, ClientSize.Width - w - 10);
        int y = Math.Min(anchor.Y, ClientSize.Height - h - 10);
        _menuRect = new Rectangle(x, y, w, h);
        for (int i = 0; i < labels.Length; i++)
        {
            var rr = new Rectangle(x + 4, y + pad + i * itemH, w - 8, itemH - 2);
            _menuItems.Add((rr, labels[i].action, labels[i].label, labels[i].danger));
        }
        Invalidate();
    }

    private void ResetHits() => _hits.Clear();
    private void Hit(Rectangle r, Action a, string kind = "btn", object? tag = null) => _hits.Add((r, a, kind, tag));
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        var state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(ThemeService.Current.Bg);
            ResetHits();

            DrawTopNav(g);
            var contentH = Math.Max(0, ClientSize.Height - TopNavH);
            if (contentH <= 0) return;
            var content = new Rectangle(0, TopNavH, ClientSize.Width, contentH);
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
            if (_menuApp is not null) DrawContextMenu(g);
            DrawToast(g);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            try
            {
                g.Restore(state);
                state = g.Save();
                g.ResetClip();
                using var f = new Font("Segoe UI", 9f);
                using var b = new SolidBrush(ThemeService.Current.Danger);
                var msg = "Render-Fehler: " + ex.Message + "\n" + ex.StackTrace;
                g.DrawString(msg, f, b, new RectangleF(Pad, TopNavH + Pad, Math.Max(100, ClientSize.Width - Pad * 2), Math.Max(100, ClientSize.Height - TopNavH - Pad * 2)));
            }
            catch { }
        }
        finally
        {
            try { g.Restore(state); } catch { }
        }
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

        // Brand (left, vertically centered)
        var logoRect = new Rectangle(Pad, (TopNavH - 30) / 2, 30, 30);
        DrawAppLogoGlyph(g, logoRect, t.Accent);
        using (var nameFont = new Font("Segoe UI Semibold", 13.5f))
        using (var nameBrush = new SolidBrush(t.Text))
            g.DrawString("CrispSuite", nameFont, nameBrush, logoRect.Right + 10, (TopNavH - nameFont.Height) / 2 - 6);
        using (var verFont = new Font("Segoe UI", 8.2f))
        using (var verBrush = new SolidBrush(t.Muted))
            g.DrawString("Launcher v" + UpdateManager.CurrentVersion, verFont, verBrush, logoRect.Right + 11, (TopNavH / 2) + 4);

        // Theme segment (right, vertically centered)
        int segW = 168; int segH = 30; int segX = ClientSize.Width - Pad - segW; int segY = (TopNavH - segH) / 2;
        DrawThemeSegment(g, new Rectangle(segX, segY, segW, segH));

        // Center tabs (flat, no outer container)
        string[] tabs = { "Suite", "Marketplace", "Einstellungen" };
        string[] views = { "home", "market", "settings" };
        using var nf = new Font("Segoe UI", 9.5f);
        int[] widths = new int[tabs.Length];
        int totalW = 0;
        for (int i = 0; i < tabs.Length; i++) { widths[i] = (int)g.MeasureString(tabs[i], nf).Width + 28; totalW += widths[i]; }
        totalW += 6 * (tabs.Length - 1);

        int tabH = 32;
        int barX = (ClientSize.Width - totalW) / 2;
        int barY = (TopNavH - tabH) / 2;
        int minX = logoRect.Right + 150;
        int maxRight = segX - 16;
        if (barX < minX) barX = minX;
        if (barX + totalW > maxRight) barX = Math.Max(minX, maxRight - totalW);

        int nx = barX;
        for (int i = 0; i < tabs.Length; i++)
        {
            bool active = (views[i] == "home" && (_view == "home" || _view == "detail")) || (_view == views[i]) || (views[i] == "market" && _view == "submit");
            var r = new Rectangle(nx, barY, widths[i], tabH);
            if (active)
            {
                using var ab = new SolidBrush(t.AccentSoft);
                FillRound(g, ab, r, 8);
            }
            else if (_hover?.rect == r)
            {
                using var hb = new SolidBrush(t.SurfaceHover);
                FillRound(g, hb, r, 8);
            }

            using var af = new Font("Segoe UI", 9.5f, active ? FontStyle.Bold : FontStyle.Regular);
            using var tb = new SolidBrush(active ? t.Accent : t.Text2);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(tabs[i], af, tb, r, sf);
            var vcopy = views[i];
            Hit(r, () => { _view = vcopy; _scrollY = 0; if (vcopy == "market") LoadMarketplace(); Invalidate(); TrimMemory(); });
            nx += widths[i] + 6;
        }
    }

    private void DrawThemeSegment(Graphics g, Rectangle r)
    {
        var t = ThemeService.Current;
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, r, 9);
        using (var p = new Pen(t.Border)) DrawRound(g, p, r, 9);
        string[] labels = { "Dunkel", "Hell", "Auto" };
        string[] values = { "Dark", "Light", "System" };
        int w = r.Width / 3;
        for (int i = 0; i < 3; i++)
        {
            var sr = new Rectangle(r.X + i * w + (i == 0 ? 2 : 0), r.Y + 2, w - (i == 2 ? 4 : 2), r.Height - 4);
            bool active = _settings.Theme.Equals(values[i], StringComparison.OrdinalIgnoreCase) && PluginService.GetActiveLauncherThemePalette() is null;
            if (active) { using var ab = new SolidBrush(t.AccentSoft); FillRound(g, ab, sr, 7); }
            else if (_hover?.rect == sr) { using var hb = new SolidBrush(t.SurfaceHover); FillRound(g, hb, sr, 7); }
            using var f = new Font("Segoe UI", 8.2f, active ? FontStyle.Bold : FontStyle.Regular);
            using var tb = new SolidBrush(active ? t.Accent : t.Muted);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(labels[i], f, tb, sr, sf);
            var val = values[i];
            Hit(sr, () =>
            {
                _settings.Theme = val;
                SaveSettings();
                ThemeService.Apply(ThemeService.Parse(val), null);
                NativeTrayIcon.SetThemeMode(val);
                try { var tp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite", "theme.json"); if (File.Exists(tp)) File.Delete(tp); } catch { }
                Invalidate();
            });
        }
    }

    private void DrawAppLogoGlyph(Graphics g, Rectangle r, Color accent)
    {
        using var bg = new SolidBrush(Color.FromArgb(28, accent));
        FillRound(g, bg, r, 10);
        using var pen = new Pen(accent, 1.6f);
        g.DrawEllipse(pen, r.X + 8, r.Y + 8, r.Width - 16, r.Height - 16);
        using var dot = new SolidBrush(accent);
        g.FillEllipse(dot, r.X + r.Width / 2 - 3, r.Y + r.Height / 2 - 3, 6, 6);
    }
    private static Color BrandGlow(string name) => name switch
    {
        "CrispShot" => ColorTranslator.FromHtml("#22D3EE"),   // cyan
        "CrispDock" => ColorTranslator.FromHtml("#A78BFA"),   // violet
        "CrispRun" => ColorTranslator.FromHtml("#34D399"),    // mint
        "CrispLauncher" => ColorTranslator.FromHtml("#60A5FA"), // blue
        _ => ColorTranslator.FromHtml("#60A5FA")
    };

    private static string ShortDesc(string name) => name switch
    {
        "CrispShot" => "Screenshots aufnehmen, annotieren und teilen.",
        "CrispDock" => "Schwebendes Shelf für Dateien, Bilder und Links.",
        "CrispRun" => "Schnellstarter für Befehle, Suche und Rechner.",
        "CrispLauncher" => "Zentrale für Apps, Updates und Plugins.",
        _ => ""
    };

    private int DrawHome(Graphics g, int y)
    {
        var t = ThemeService.Current;
        using (var f = new Font("Segoe UI Semibold", 21f)) g.DrawString("Suite", f, new SolidBrush(t.Text), Pad, y);

        var refreshRect = new Rectangle(ClientSize.Width - Pad - 100, y + 4, 100, 28);
        DrawSecondaryButton(g, refreshRect, "Aktualisieren");
        Hit(refreshRect, () => { _ = RefreshAppsWithUpdatesAsync(); });
        y += 44;

        int rowH = 76;
        int listW = ClientSize.Width - Pad * 2;
        for (int i = 0; i < _apps.Count; i++)
        {
            var r = new Rectangle(Pad, y + i * rowH, listW, rowH);
            DrawAppRow(g, r, _apps[i], isLast: i == _apps.Count - 1);
        }
        y += _apps.Count * rowH + 12;
        return y;
    }
    private void DrawCardShell(Graphics g, Rectangle r, bool hovered)
    {
        var t = ThemeService.Current;
        using (var b = new SolidBrush(hovered ? t.SurfaceHover : t.Surface)) FillRound(g, b, r, 14);
        using (var p = new Pen(hovered ? t.BorderHover : t.Border)) DrawRound(g, p, r, 14);
        if (t.IsDark)
        {
            // top highlight line
            using var hp = new Pen(Color.FromArgb(140, t.TopHighlight));
            g.DrawLine(hp, r.X + 14, r.Y + 1, r.Right - 14, r.Y + 1);
        }
    }

    private void DrawVersionPill(Graphics g, string text, int x, int y)
    {
        var t = ThemeService.Current;
        using var f = new Font("Segoe UI", 8f);
        var sz = g.MeasureString(text, f);
        var pr = new Rectangle(x, y, (int)sz.Width + 12, 20);
        var bg = t.IsDark ? Color.FromArgb(255, 52, 52, 58) : Color.FromArgb(255, 236, 236, 240);
        var fg = t.IsDark ? Color.FromArgb(255, 210, 210, 214) : Color.FromArgb(255, 72, 72, 76);
        using (var b = new SolidBrush(bg)) FillRound(g, b, pr, 6);
        using (var tb = new SolidBrush(fg)) g.DrawString(text, f, tb, pr.X + 6, pr.Y + 3);
    }

    private void DrawAppRow(Graphics g, Rectangle r, CrispAppEntry app, bool isLast)
    {
        var t = ThemeService.Current;
        bool hovered = _hover?.rect == r && _hover?.kind == "row";
        if (hovered)
        {
            using var hb = new SolidBrush(t.SurfaceHover);
            FillRound(g, hb, r, 10);
        }

        Hit(r, () => OpenDetail(app), "row", app);

        var iconRect = new Rectangle(r.X + 14, r.Y + (r.Height - 38) / 2, 38, 38);
        if (app.IconBitmap is not null)
        {
            try
            {
                var bmp = app.IconBitmap;
                if (iconRect.Width > 0 && iconRect.Height > 0 && bmp.Width > 0 && bmp.Height > 0)
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(bmp, iconRect, new Rectangle(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel);
                }
            }
            catch
            {
                try { g.DrawIcon(SystemIcons.Application, iconRect); } catch { }
            }
        }
        else
        {
            using var fb = new SolidBrush(t.SurfaceHover);
            FillRound(g, fb, iconRect, 8);
            using var f = new Font("Segoe UI Semibold", 13f);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(app.Info.Name[..1], f, new SolidBrush(t.Muted), iconRect, sf);
        }
        Hit(iconRect, () => OpenDetail(app), "icon", app);

        int tx = iconRect.Right + 14;
        int nameY = r.Y + 16;
        using (var nameFont = new Font("Segoe UI Semibold", 12f))
        using (var nameBrush = new SolidBrush(t.Text))
        {
            g.DrawString(app.Info.Name, nameFont, nameBrush, tx, nameY);
            var nameW = (int)g.MeasureString(app.Info.Name, nameFont).Width;
            using var verFont = new Font("Segoe UI", 9f);
            using var verBrush = new SolidBrush(t.Muted);
            g.DrawString(app.VersionText, verFont, verBrush, tx + nameW + 8, nameY + 2);
        }

        int statusY = r.Y + 40;
        var statusColor = !app.IsInstalled ? t.Muted : (app.IsRunning ? t.Success : (app.UpdateAvailable ? t.Accent : t.Text2));
        var statusLabel = !app.IsInstalled ? "Nicht installiert"
            : (app.IsRunning ? $"Aktiv · {Math.Max(1, app.WorkingSetBytes / 1024 / 1024)} MB" + (app.UpdateAvailable ? " · Update verfügbar" : "")
            : (app.UpdateAvailable ? $"Update verfügbar{(string.IsNullOrWhiteSpace(app.LatestVersion) ? "" : $" (v{app.LatestVersion})")}" : "Installiert"));
        using (var dotBrush = new SolidBrush(statusColor)) g.FillEllipse(dotBrush, tx, statusY + 5, 7, 7);
        using (var sfFont = new Font("Segoe UI", 8.8f))
        using (var sfBrush = new SolidBrush(t.Muted))
        {
            g.DrawString(statusLabel, sfFont, sfBrush, tx + 12, statusY);
            float statusW = 12 + g.MeasureString(statusLabel, sfFont).Width;
            if (!string.IsNullOrWhiteSpace(app.Info.Hotkey))
                g.DrawString($"  \u00B7  {app.Info.Hotkey}", sfFont, sfBrush, tx + statusW, statusY);
        }

        int btnY = r.Y + (r.Height - 30) / 2;
        var moreRect = new Rectangle(r.Right - 14 - 30, btnY, 30, 30);
        DrawSecondaryButton(g, moreRect, "\u2022\u2022\u2022");
        Hit(moreRect, () => OpenAppMenu(app, new Point(moreRect.Left - 170, moreRect.Bottom + 6)), "menu", app);

        var openRect = new Rectangle(moreRect.Left - 8 - 92, btnY, 92, 30);
        DrawPrimaryButton(g, openRect, app.PrimaryActionText);
        Hit(openRect, () => _ = PrimaryActionAsync(app));

        if (!isLast)
        {
            using var sp = new Pen(t.Border);
            g.DrawLine(sp, r.X + 14, r.Bottom - 1, r.Right - 14, r.Bottom - 1);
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
            try { BeginInvoke(() => { _detailNotes = string.IsNullOrWhiteSpace(notes) ? "Keine Release Notes verfügbar (offline oder kein Release gefunden)." : notes; Invalidate(); }); } catch { }
        });
    }

    private int DrawDetail(Graphics g, int y)
    {
        var t = ThemeService.Current;
        if (_detailApp is null) { using var f = new Font("Segoe UI", 10f); g.DrawString("Keine App ausgewählt.", f, new SolidBrush(t.Muted), Pad, y); return y + 30; }
        var app = _detailApp;
        var accent = BrandGlow(app.Info.Name);

        var back = new Rectangle(Pad, y, 110, 30);
        DrawSecondaryButton(g, back, "← Zurück");
        Hit(back, () => { _view = "home"; _scrollY = 0; Invalidate(); });
        y += 42;

        var header = new Rectangle(Pad, y, ClientSize.Width - Pad * 2, 112);
        DrawCardShell(g, header, false);
        var iconRect = new Rectangle(header.X + 22, header.Y + 20, 68, 68);
        // no glow (flat design)
        using (var ib = new SolidBrush(t.IsDark ? Color.FromArgb(255, 22, 28, 40) : Color.FromArgb(255, 244, 247, 251))) FillRound(g, ib, iconRect, 16);
        using (var ip = new Pen(t.Border)) DrawRound(g, ip, iconRect, 16);
        if (app.IconBitmap is not null)
        {
            var ir = new Rectangle(iconRect.X + 2, iconRect.Y + 2, iconRect.Width - 4, iconRect.Height - 4); // fill the box
            try
            {
                var bmp = app.IconBitmap;
                if (ir.Width > 0 && ir.Height > 0 && bmp.Width > 0 && bmp.Height > 0)
                {
                    var oldMode = g.InterpolationMode;
                    var oldOffset = g.PixelOffsetMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(bmp, ir, new Rectangle(0, 0, bmp.Width, bmp.Height), GraphicsUnit.Pixel);
                    g.InterpolationMode = oldMode;
                    g.PixelOffsetMode = oldOffset;
                }
            }
            catch
            {
                try { using var icon = System.Drawing.Icon.ExtractAssociatedIcon(app.InstalledPath ?? ""); if (icon != null) g.DrawIcon(icon, ir); } catch { }
            }
        }
        else { using var f = new Font("Segoe UI Semibold", 22f); var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }; g.DrawString(app.Info.Name[..1], f, new SolidBrush(t.Text2), iconRect, sf); }

        var nameText = app.Info.Name + (string.IsNullOrWhiteSpace(app.InstalledVersion) ? "" : $"  v{app.InstalledVersion}");
        using (var f = new Font("Segoe UI Semibold", 20f)) g.DrawString(nameText, f, new SolidBrush(t.Text), header.X + 106, header.Y + 18);
        using (var f = new Font("Segoe UI", 9.5f)) g.DrawString(app.Info.Description, f, new SolidBrush(t.Muted), header.X + 106, header.Y + 50);
        var statusColor = !app.IsInstalled ? t.Muted : (app.IsRunning ? t.Success : t.Text2);
        var statusDot = !app.IsInstalled ? "○" : (app.IsRunning ? "●" : "○");
        var statusLine = $"{statusDot} {app.StatusText}" + (string.IsNullOrWhiteSpace(app.InstalledVersion) ? "" : $"   ·   v{app.InstalledVersion}");
        using (var sf = new Font("Segoe UI", 9f)) g.DrawString(statusLine, sf, new SolidBrush(statusColor), header.X + 106, header.Y + 78);

        int btnW = 112; int btnH = 32; int gapB = 8; int marginR = 20;
        int rightCol = header.Right - marginR - btnW;
        int leftCol = rightCol - gapB - btnW;
        int row1Y = header.Y + 20;
        int row2Y = row1Y + btnH + 8;
        var ghRect = new Rectangle(leftCol, row1Y, btnW, btnH); DrawSecondaryButton(g, ghRect, "GitHub"); Hit(ghRect, () => Process.Start(new ProcessStartInfo { FileName = $"https://github.com/{app.Info.GitHubRepo}", UseShellExecute = true }));
        var pRect = new Rectangle(rightCol, row1Y, btnW, btnH); DrawPrimaryButton(g, pRect, app.PrimaryActionText); Hit(pRect, () => _ = PrimaryActionAsync(app));
        var fRect = new Rectangle(leftCol, row2Y, btnW, btnH); DrawSecondaryButton(g, fRect, "Ordner"); Hit(fRect, () => CrispSuiteService.OpenFolder(app));
        var dRect = new Rectangle(rightCol, row2Y, btnW, btnH);
        if (!app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase)) { DrawDangerButton(g, dRect, "Deinstallieren"); Hit(dRect, () => UninstallApp(app)); }
        else { DrawSecondaryButton(g, dRect, "Einstellungen"); Hit(dRect, () => { _view = "settings"; _scrollY = 0; Invalidate(); }); }
        y += 128;

        int gap = 16;
        int leftW = (int)((ClientSize.Width - Pad * 2 - gap) * 0.58);
        int rightW = ClientSize.Width - Pad * 2 - gap - leftW;
        int leftX = Pad; int rightX = Pad + leftW + gap;

        var features = GetFeatures(app.Info.Name);
        int featCardH = 84;
        int featBoxH = 42 + features.Count * (featCardH + 8) + 8;
        var featBox = new Rectangle(leftX, y, leftW, featBoxH);
        DrawCardShell(g, featBox, false);
        using (var f = new Font("Segoe UI Semibold", 11.5f)) g.DrawString("Features", f, new SolidBrush(t.Text), leftX + 18, y + 14);
        int fy = y + 42;
        foreach (var feat in features)
        {
            var fr = new Rectangle(leftX + 14, fy, leftW - 28, featCardH);
            using (var fb = new SolidBrush(t.IsDark ? Color.FromArgb(255, 14, 19, 29) : Color.FromArgb(255, 246, 248, 251))) FillRound(g, fb, fr, 10);
            using (var fp = new Pen(t.Border)) DrawRound(g, fp, fr, 10);
            var ib = new Rectangle(fr.X + 12, fr.Y + 16, 36, 36);
            using (var ibb = new SolidBrush(Color.FromArgb(24, accent))) FillRound(g, ibb, ib, 9);
            using (var iff = new Font("Segoe UI Emoji", 12f)) { var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }; g.DrawString(feat.Icon, iff, new SolidBrush(t.Text2), ib, sf); }
            using (var ft = new Font("Segoe UI Semibold", 10f)) g.DrawString(feat.Title, ft, new SolidBrush(t.Text), fr.X + 58, fr.Y + 14);
            using (var fd = new Font("Segoe UI", 8.8f)) g.DrawString(feat.Text, fd, new SolidBrush(t.Muted), new RectangleF(fr.X + 58, fr.Y + 36, Math.Max(40, fr.Width - 72), 40));
            fy += featCardH + 8;
        }

        var infoBox = new Rectangle(rightX, y, rightW, 186);
        DrawCardShell(g, infoBox, false);
        using (var f = new Font("Segoe UI Semibold", 11.5f)) g.DrawString("Tastenkürzel & Info", f, new SolidBrush(t.Text), rightX + 18, y + 14);
        int iy = y + 46;
        using (var f = new Font("Segoe UI", 9f)) g.DrawString("Globaler Hotkey:", f, new SolidBrush(t.Muted), rightX + 18, iy);
        int kx = rightX + 130; int ky = iy - 2;
        if (app.HotkeyParts.Length > 0)
        {
            foreach (var part in app.HotkeyParts)
            {
                using var kf = new Font("Segoe UI", 8f);
                var kw = (int)g.MeasureString(part, kf).Width + 12;
                var kr = new Rectangle(kx, ky, kw, 22);
                using var kb = new SolidBrush(t.IsDark ? Color.FromArgb(255, 28, 36, 50) : Color.FromArgb(255, 242, 245, 249)); FillRound(g, kb, kr, 5); using var kp = new Pen(t.Border); DrawRound(g, kp, kr, 5);
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(part, kf, new SolidBrush(t.Text2), kr, sf);
                kx = kr.Right + 5; if (part != app.HotkeyParts.Last()) { g.DrawString("+", new Font("Segoe UI", 8f), new SolidBrush(t.Muted), kx - 1, ky + 2); kx += 12; }
            }
        }
        else { using var f = new Font("Segoe UI", 9f); g.DrawString("Keiner", f, new SolidBrush(t.Text2), kx, iy); }
        iy += 32;
        var installPath = string.IsNullOrWhiteSpace(app.InstalledPath) ? "(nicht installiert)" : app.InstalledPath;
        var configPath = app.Info.Name.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispLauncher")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), app.Info.Name);
        DrawInfoLine(g, "Installationspfad:", installPath, rightX + 18, ref iy, rightW - 36);
        DrawInfoLine(g, "Konfig:", configPath, rightX + 18, ref iy, rightW - 36);
        DrawInfoLine(g, "GitHub:", $"github.com/{app.Info.GitHubRepo}", rightX + 18, ref iy, rightW - 36);

        var pluginsBox = new Rectangle(rightX, y + 202, rightW, Math.Max(120, featBoxH - 202));
        DrawCardShell(g, pluginsBox, false);
        using (var f = new Font("Segoe UI Semibold", 11.5f)) g.DrawString("Aktive Plugins dieser App", f, new SolidBrush(t.Text), rightX + 18, pluginsBox.Y + 14);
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
                var pr = new Rectangle(rightX + 14, py, rightW - 28, 28);
                using (var fb = new SolidBrush(Color.FromArgb(20, t.Accent))) FillRound(g, fb, pr, 8);
                using (var f = new Font("Segoe UI", 9f)) g.DrawString($"{pl.Name}  v{pl.Version}", f, new SolidBrush(t.Text2), rightX + 22, py + 5);
                py += 34;
            }
        }

        y += Math.Max(featBoxH, 202 + Math.Max(120, featBoxH - 202)) + 16;
        var notesH = 200;
        var notesBox = new Rectangle(Pad, y, ClientSize.Width - Pad * 2, notesH);
        DrawCardShell(g, notesBox, false);
        using (var f = new Font("Segoe UI Semibold", 11.5f)) g.DrawString("GitHub Release Notes", f, new SolidBrush(t.Text), Pad + 18, y + 14);
        using (var f = new Font("Segoe UI", 9f)) g.DrawString(_detailNotes, f, new SolidBrush(t.Text2), new RectangleF(Pad + 18, y + 42, Math.Max(40, notesBox.Width - 36), Math.Max(20, notesBox.Height - 56)));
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
        var vw = Math.Max(40, maxW - labelW);
        var vRect = new RectangleF(x + labelW, y, vw, 36);
        g.DrawString(value, fv, new SolidBrush(t.Text2), vRect);
        y += 28;
    }
    private int DrawMarketplace(Graphics g, int y)
    {
        var t = ThemeService.Current;
        int titleBottom;
        using (var titleFont = new Font("Segoe UI Semibold", 21f))
        using (var sf = new Font("Segoe UI", 8.5f))
        {
            g.DrawString("Marketplace", titleFont, new SolidBrush(t.Text), Pad, y);
            var titleSize = TextRenderer.MeasureText("Marketplace", titleFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
            var status = _marketSyncing ? "GitHub Sync…" : (_marketStatus ?? "Lokaler Katalog");
            var statusSize = TextRenderer.MeasureText(status, sf, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
            int statusX = Pad + titleSize.Width + 16;
            int statusY = y + 10;
            int rightLimit = ClientSize.Width - Pad - 520;
            if (statusX + statusSize.Width > rightLimit)
            {
                statusX = Pad;
                statusY = y + titleSize.Height + 2;
                titleBottom = statusY + statusSize.Height;
            }
            else
            {
                titleBottom = y + titleSize.Height;
            }
            g.DrawString(status, sf, new SolidBrush(t.Muted), statusX, statusY);
        }

        int btnY = Math.Max(y + 2, titleBottom + 10);
        int rightEdge = ClientSize.Width - Pad;
        var createRect = new Rectangle(rightEdge - 230, btnY, 230, 32);
        var importRect = new Rectangle(createRect.Left - 10 - 150, btnY, 150, 32);
        var refreshRect = new Rectangle(importRect.Left - 10 - 110, btnY, 110, 32);
        int minLeft = Pad;
        if (refreshRect.Left < minLeft)
        {
            int shift = minLeft - refreshRect.Left;
            refreshRect.X += shift; importRect.X += shift; createRect.X += shift;
        }
        DrawPrimaryButton(g, createRect, "Plugin mit Coding-Agent erstellen");
        Hit(createRect, () => { ResetAgentForm(); _view = "submit"; _scrollY = 0; Invalidate(); });
        DrawSecondaryButton(g, importRect, ".crispplugin importieren");
        Hit(importRect, ImportPlugin);
        DrawSecondaryButton(g, refreshRect, _marketSyncing ? "Sync…" : "Aktualisieren");
        Hit(refreshRect, () => { if (!_marketSyncing) LoadMarketplace(true); });

        y = btnY + 44;

        string[] cats = ["All", "CrispRun", "CrispShot", "CrispDock", "CrispLauncher"];
        int fx = Pad;
        foreach (var cat in cats)
        {
            bool active = _marketFilter == cat;
            var label = cat == "All" ? "Alle" : cat;
            using var ff = new Font("Segoe UI", 8.8f, active ? FontStyle.Bold : FontStyle.Regular);
            var w = (int)g.MeasureString(label, ff).Width + 22;
            var r = new Rectangle(fx, y, w, 28);
            using (var b = new SolidBrush(active ? t.AccentSoft : (_hover?.rect == r ? t.SurfaceHover : t.Surface))) FillRound(g, b, r, 8);
            using (var p = new Pen(active ? t.Accent : t.Border)) DrawRound(g, p, r, 8);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var tb = new SolidBrush(active ? t.Accent : t.Text2)) g.DrawString(label, ff, tb, r, sf);
            var catCopy = cat;
            Hit(r, () => { _marketFilter = catCopy; _scrollY = 0; Invalidate(); });
            fx += w + 6;
        }

        _searchRect = new Rectangle(ClientSize.Width - Pad - 260, y, 260, 28);
        using (var b = new SolidBrush(t.Surface)) FillRound(g, b, _searchRect, 8);
        using (var p = new Pen(_searchFocused ? t.Accent : t.Border)) DrawRound(g, p, _searchRect, 8);
        var sTxt = string.IsNullOrEmpty(_searchText) ? "Suche Plugins..." : _searchText;
        using (var sb = new SolidBrush(string.IsNullOrEmpty(_searchText) ? t.Muted : t.Text)) g.DrawString(sTxt + (_searchFocused ? "|" : ""), new Font("Segoe UI", 8.8f), sb, _searchRect.X + 10, _searchRect.Y + 5);

        y += 36;
        // State + category filters
        var stateFilters = new (string key, string label)[] { ("all", "Alle"), ("installed", "Installiert"), ("available", "Verfügbar"), ("updates", "Updates") };
        int sx = Pad;
        foreach (var sfilt in stateFilters)
        {
            bool active = _marketStateFilter == sfilt.key;
            using var ff = new Font("Segoe UI", 8.2f, active ? FontStyle.Bold : FontStyle.Regular);
            var w = (int)g.MeasureString(sfilt.label, ff).Width + 18;
            var r = new Rectangle(sx, y, w, 24);
            using (var bb = new SolidBrush(active ? t.AccentSoft : (_hover?.rect == r ? t.SurfaceHover : t.Surface))) FillRound(g, bb, r, 7);
            using (var pp = new Pen(active ? t.Accent : t.Border)) DrawRound(g, pp, r, 7);
            var sfa = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var tb = new SolidBrush(active ? t.Accent : t.Text2)) g.DrawString(sfilt.label, ff, tb, r, sfa);
            var keyCopy = sfilt.key;
            Hit(r, () => { _marketStateFilter = keyCopy; _scrollY = 0; Invalidate(); });
            sx += w + 6;
        }

        // Category cycle button
        var categories = _plugins.Select(p => string.IsNullOrWhiteSpace(p.Category) ? "Plugin" : p.Category.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        categories.Insert(0, "All");
        if (!categories.Any(c => c.Equals(_marketCategoryFilter, StringComparison.OrdinalIgnoreCase))) _marketCategoryFilter = "All";
        var catLabel = _marketCategoryFilter == "All" ? "Kategorie: Alle" : $"Kategorie: {_marketCategoryFilter}";
        using (var cff = new Font("Segoe UI", 8.2f)) {
            var cw = Math.Max(120, (int)g.MeasureString(catLabel, cff).Width + 20);
            var cr = new Rectangle(ClientSize.Width - Pad - cw, y, cw, 24);
            using (var bb = new SolidBrush(_hover?.rect == cr ? t.SurfaceHover : t.Surface)) FillRound(g, bb, cr, 7);
            using (var pp = new Pen(t.Border)) DrawRound(g, pp, cr, 7);
            using (var tb = new SolidBrush(t.Text2)) g.DrawString(catLabel, cff, tb, new Rectangle(cr.X + 10, cr.Y + 4, cr.Width - 20, cr.Height - 6));
            Hit(cr, () => {
                var idx = categories.FindIndex(c => c.Equals(_marketCategoryFilter, StringComparison.OrdinalIgnoreCase));
                _marketCategoryFilter = categories[(idx + 1) % categories.Count];
                _scrollY = 0; Invalidate();
            });
        }

        y += 36;

        IEnumerable<CrispPlugin> q = _plugins;
        if (_marketFilter != "All") q = q.Where(p => p.TargetApp.Equals(_marketFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(_marketSearch)) q = q.Where(p => (p.Name + " " + p.Description + " " + p.TargetApp + " " + p.Category + " " + p.Author + " " + p.Id).Contains(_marketSearch, StringComparison.OrdinalIgnoreCase));
        if (_marketCategoryFilter != "All") q = q.Where(p => string.Equals(string.IsNullOrWhiteSpace(p.Category) ? "Plugin" : p.Category.Trim(), _marketCategoryFilter, StringComparison.OrdinalIgnoreCase));
        if (_marketStateFilter == "installed") q = q.Where(p => p.IsInstalled);
        else if (_marketStateFilter == "available") q = q.Where(p => !p.IsInstalled);
        else if (_marketStateFilter == "updates") q = q.Where(p => p.IsInstalled && !string.IsNullOrWhiteSpace(p.InstalledVersion) && !string.IsNullOrWhiteSpace(p.Version) && !string.Equals(p.InstalledVersion, p.Version, StringComparison.OrdinalIgnoreCase));
        var list = q.OrderByDescending(p => p.IsInstalled).ThenBy(p => p.TargetApp).ThenBy(p => p.Name).ToList();

        int gap = 16;
        int cardW = (ClientSize.Width - Pad * 2 - gap) / 2;
        int cardH = 150;
        for (int i = 0; i < list.Count; i++)
        {
            int col = i % 2; int row = i / 2;
            var r = new Rectangle(Pad + col * (cardW + gap), y + row * (cardH + gap), cardW, cardH);
            DrawPluginCard(g, r, list[i]);
        }
        int rows = (int)Math.Ceiling(list.Count / 2.0);
        y += Math.Max(40, rows * (cardH + gap)) + 16;
        if (list.Count == 0)
        {
            using var f = new Font("Segoe UI", 10f);
            using var f2 = new Font("Segoe UI", 8.8f);
            g.DrawString("Keine Plugins gefunden.", f, new SolidBrush(t.Muted), Pad, y - 18);
            g.DrawString("Tipp: Filter/Suche zurücksetzen oder auf \"Alle\" wechseln.", f2, new SolidBrush(t.Muted), Pad, y + 4);
        }
        return y;
    }
    private void DrawPluginCard(Graphics g, Rectangle r, CrispPlugin plugin)
    {
        var t = ThemeService.Current;
        bool hovered = _hover?.rect == r && _hover?.kind == "plugin";
        DrawCardShell(g, r, hovered);
        Hit(r, () => { }, "plugin", plugin);

        using (var nf = new Font("Segoe UI Semibold", 12.5f))
            g.DrawString(plugin.Name, nf, new SolidBrush(t.Text), r.X + 18, r.Y + 18);

        using (var mf = new Font("Segoe UI", 8.5f))
            g.DrawString($"{plugin.TargetApp}  \u00B7  v{plugin.Version}  \u00B7  {plugin.Author}", mf, new SolidBrush(t.Muted), r.X + 18, r.Y + 44);

        // Optional preview image (trusted URL, async)
        if (!string.IsNullOrWhiteSpace(plugin.PreviewUrl)) RequestPreview(plugin);
        Bitmap? preview = null;
        if (_previewCache.TryGetValue(plugin.Id, out var cachedBmp) && cachedBmp is not null) preview = cachedBmp;
        int textRight = r.Right - 36;
        if (preview is not null)
        {
            var imgRect = new Rectangle(r.Right - 18 - 96, r.Y + 18, 96, 60);
            try { g.DrawImage(preview, imgRect); } catch { }
            using (var bp = new Pen(t.Border)) g.DrawRectangle(bp, imgRect);
            textRight = imgRect.Left - 10;
        }

        using (var df = new Font("Segoe UI", 9f))
        {
            var descRect = new RectangleF(r.X + 18, r.Y + 66, Math.Max(40, textRight - (r.X + 18)), 36);
            var sf = new StringFormat { Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit };
            g.DrawString(plugin.Description, df, new SolidBrush(t.Text2), descRect, sf);
        }

        int by = r.Y + 108;
        if (!plugin.IsInstalled)
        {
            var installR = new Rectangle(r.Right - 18 - 120, by, 120, 30);
            DrawPrimaryButton(g, installR, "Installieren");
            Hit(installR, () => InstallPlugin(plugin));
        }
        else
        {
            var rem = new Rectangle(r.Right - 18 - 90, by, 90, 30);
            DrawDangerButton(g, rem, "Entfernen");
            Hit(rem, () => RemovePlugin(plugin));

            if (plugin.UpdateAvailable)
            {
                var upd = new Rectangle(rem.Left - 8 - 90, by, 90, 30);
                DrawPrimaryButton(g, upd, "Update");
                Hit(upd, () => InstallPlugin(plugin));
                var cfg = new Rectangle(upd.Left - 8 - 104, by, 104, 30);
                DrawSecondaryButton(g, cfg, "Konfigurieren");
                Hit(cfg, () => ConfigurePlugin(plugin));
                var exp = new Rectangle(cfg.Left - 8 - 90, by, 90, 30);
                DrawSecondaryButton(g, exp, "Exportieren");
                Hit(exp, () => ExportPlugin(plugin));
            }
            else
            {
                var exp = new Rectangle(rem.Left - 8 - 90, by, 90, 30);
                DrawSecondaryButton(g, exp, "Exportieren");
                Hit(exp, () => ExportPlugin(plugin));
                var cfg = new Rectangle(exp.Left - 8 - 104, by, 104, 30);
                DrawSecondaryButton(g, cfg, "Konfigurieren");
                Hit(cfg, () => ConfigurePlugin(plugin));
                var run = new Rectangle(cfg.Left - 8 - 90, by, 90, 30);
                DrawSecondaryButton(g, run, "Ausführen");
                Hit(run, () => RunPlugin(plugin));
            }
        }
    }
    private int DrawSubmit(Graphics g, int y)
    {
        var t = ThemeService.Current;
        var back = new Rectangle(Pad, y, 180, 30);
        DrawSecondaryButton(g, back, "← Zurück zum Marketplace");
        Hit(back, () => { _view = "market"; _scrollY = 0; Invalidate(); });
        y += 42;
        using (var f = new Font("Segoe UI Semibold", 21f))
        using (var tb = new SolidBrush(t.Text))
            g.DrawString("Plugin mit Coding-Agent erstellen", f, tb, Pad, y);
        y += 34;
        y += 10;

        int gap = 18;
        int leftW = (int)((ClientSize.Width - Pad * 2 - gap) * 0.44);
        int rightW = ClientSize.Width - Pad * 2 - gap - leftW;
        int leftX = Pad; int rightX = Pad + leftW + gap;
        int boxH = 430;

        // Left: inputs
        var formBox = new Rectangle(leftX, y, leftW, boxH);
        DrawCardShell(g, formBox, false);
        using (var f = new Font("Segoe UI Semibold", 11.5f))
        using (var tb = new SolidBrush(t.Text))
            g.DrawString("1) Plugin beschreiben", f, tb, leftX + 18, y + 14);

        int fy = y + 44;
        using (var lf = new Font("Segoe UI", 8.5f))
        using (var lb = new SolidBrush(t.Muted))
            g.DrawString("Ziel-App", lf, lb, leftX + 18, fy);
        fy += 18;
        string[] targets = ["CrispRun", "CrispShot", "CrispDock", "CrispLauncher"];
        int tx = leftX + 18;
        foreach (var trg in targets)
        {
            bool active = _form["target"] == trg;
            using var bf = new Font("Segoe UI", 8.5f, active ? FontStyle.Bold : FontStyle.Regular);
            var w = (int)g.MeasureString(trg, bf).Width + 20;
            var r = new Rectangle(tx, fy, w, 28);
            using (var bb = new SolidBrush(active ? t.AccentSoft : t.Surface)) FillRound(g, bb, r, 8);
            using (var bp = new Pen(active ? t.Accent : t.Border)) DrawRound(g, bp, r, 8);
            using (var btb = new SolidBrush(active ? t.Accent : t.Text2)) g.DrawString(trg, bf, btb, r.X + 10, r.Y + 6);
            var tcopy = trg; Hit(r, () => { _form["target"] = tcopy; Invalidate(); });
            tx += w + 8;
            if (tx > leftX + leftW - 30) { tx = leftX + 18; fy += 34; }
        }
        fy += 40;

        fy = DrawField(g, leftX + 18, fy, leftW - 36, "Plugin-Name", "name", 32);
        fy = DrawField(g, leftX + 18, fy, leftW - 36, "Trigger / Befehl (optional)", "trigger", 32);
        fy = DrawField(g, leftX + 18, fy, leftW - 36, "Kurzbeschreibung / Was soll das Plugin tun?", "desc", 120);

        using (var hintF = new Font("Segoe UI", 8.5f))
        using (var hintB = new SolidBrush(t.Muted))
            g.DrawString("Der Prompt enthält Repo-Pfad, Plugin-Schnittstelle, Design-Regeln und Build/Push-Schritte.", hintF, hintB, new RectangleF(leftX + 18, fy + 6, leftW - 36, 34));

        // Right: agent + prompt
        var prevBox = new Rectangle(rightX, y, rightW, boxH);
        DrawCardShell(g, prevBox, false);
        using (var f = new Font("Segoe UI Semibold", 11.5f))
        using (var tb = new SolidBrush(t.Text))
            g.DrawString("2) Prompt für Coding-Agent", f, tb, rightX + 18, y + 14);

        using (var lf = new Font("Segoe UI", 8.5f))
        using (var lb = new SolidBrush(t.Muted))
            g.DrawString("Coding-Agent auswählen", lf, lb, rightX + 18, y + 44);
        string[] agents = ["OpenCode", "Claude Code", "Codex"];
        int ax = rightX + 18;
        for (int i = 0; i < agents.Length; i++)
        {
            var agent = agents[i];
            bool active = _agent == agent;
            using var bf = new Font("Segoe UI", 8.8f, active ? FontStyle.Bold : FontStyle.Regular);
            int w = (int)g.MeasureString(agent, bf).Width + 22;
            var r = new Rectangle(ax, y + 62, w, 28);
            using (var bb = new SolidBrush(active ? t.AccentSoft : t.Surface)) FillRound(g, bb, r, 8);
            using (var bp = new Pen(active ? t.Accent : t.Border)) DrawRound(g, bp, r, 8);
            using (var btb = new SolidBrush(active ? t.Accent : t.Text2)) g.DrawString(agent, bf, btb, r.X + 11, r.Y + 5);
            var acopy = agent;
            Hit(r, () => { _agent = acopy; Invalidate(); });
            ax += w + 8;
        }

        var promptRect = new Rectangle(rightX + 18, y + 102, Math.Max(40, rightW - 36), Math.Max(40, boxH - 170));
        using (var bb = new SolidBrush(t.IsDark ? Color.FromArgb(255, 18, 18, 20) : Color.FromArgb(255, 250, 250, 252))) FillRound(g, bb, promptRect, 10);
        using (var bp = new Pen(t.Border)) DrawRound(g, bp, promptRect, 10);
        var prompt = BuildAgentPrompt();
        using (var pf = new Font("Consolas", 8.2f))
        using (var pb = new SolidBrush(t.Text2))
        {
            // Draw prompt with clipping (live generated, read-only)
            var state = g.Save();
            g.SetClip(promptRect, System.Drawing.Drawing2D.CombineMode.Intersect);
            g.DrawString(prompt, pf, pb, new RectangleF(promptRect.X + 12, promptRect.Y + 10, Math.Max(20, promptRect.Width - 24), Math.Max(20, promptRect.Height - 20)));
            g.Restore(state);
        }

        var copyBtn = new Rectangle(rightX + 18, y + boxH - 54, 160, 34);
        DrawPrimaryButton(g, copyBtn, "Prompt kopieren");
        Hit(copyBtn, CopyAgentPrompt);

        var issueBtn = new Rectangle(copyBtn.Right + 10, y + boxH - 54, 230, 34);
        DrawSecondaryButton(g, issueBtn, "Als .crispplugin / GitHub-Idee teilen");
        Hit(issueBtn, OpenAgentIdeaIssue);

        if (!string.IsNullOrWhiteSpace(_submitStatus))
        {
            var sb = new Rectangle(leftX, y + boxH + 10, leftW, 34);
            using (var b = new SolidBrush(_submitOk ? Color.FromArgb(28, t.Success) : Color.FromArgb(28, t.Danger))) FillRound(g, b, sb, 10);
            using (var f = new Font("Segoe UI", 9f))
            using (var tb = new SolidBrush(_submitOk ? t.Success : t.Danger))
                g.DrawString(_submitStatus, f, tb, sb.X + 12, sb.Y + 8);
        }

        return y + boxH + 28;
    }

    private int DrawField(Graphics g, int x, int y, int w, string label, string key, int height = 32)
    {
        var t = ThemeService.Current;
        using (var lf = new Font("Segoe UI", 8.5f))
        using (var lb = new SolidBrush(t.Muted))
            g.DrawString(label, lf, lb, x, y);
        var box = new Rectangle(x, y + 18, w, height);
        bool active = _activeField == key;
        using (var b = new SolidBrush(t.IsDark ? Color.FromArgb(255, 24, 24, 28) : Color.FromArgb(255, 250, 250, 252))) FillRound(g, b, box, 8);
        using (var p = new Pen(active ? t.Accent : t.Border)) DrawRound(g, p, box, 8);
        var val = _form.TryGetValue(key, out var v) ? v : "";
        bool isEmpty = string.IsNullOrEmpty(val);
        string placeholder = key switch
        {
            "name" => "z. B. Clipboard History",
            "trigger" => "z. B. /clip oder Button",
            "desc" => "Was soll das Plugin tun? (kurz, konkret)",
            _ => ""
        };
        var display = isEmpty ? (active ? "|" : placeholder) : (val + (active ? "|" : ""));
        using (var f = new Font("Segoe UI", 9f))
        using (var tb = new SolidBrush(isEmpty && !active ? t.Muted : t.Text))
            g.DrawString(display, f, tb, new RectangleF(box.X + 10, box.Y + 7, Math.Max(20, box.Width - 20), Math.Max(10, box.Height - 10)));
        Hit(box, () => { _activeField = key; _searchFocused = false; Invalidate(); }, "field", key);
        return y + 18 + height + 8;
    }

    private int DrawSettings(Graphics g, int y)
    {
        var t = ThemeService.Current;
        using (var f = new Font("Segoe UI Semibold", 21f)) g.DrawString("Einstellungen", f, new SolidBrush(t.Text), Pad, y);
        y += 40;

        var box = new Rectangle(Pad, y, ClientSize.Width - Pad * 2, 430);
        DrawCardShell(g, box, false);
        int yy = y + 20;
        using (var f = new Font("Segoe UI Semibold", 11.5f)) g.DrawString("Allgemein", f, new SolidBrush(t.Text), Pad + 20, yy); yy += 32;
        yy = ToggleRow(g, "Minimieren in den Tray beim Schließen", _settings.MinimizeToTrayOnClose, Pad + 20, yy, v => { _settings.MinimizeToTrayOnClose = v; SaveSettings(); });
        yy = ToggleRow(g, "Nach dem Starten einer App minimieren", _settings.MinimizeToTrayAfterLaunch, Pad + 20, yy, v => { _settings.MinimizeToTrayAfterLaunch = v; SaveSettings(); });
        yy = ToggleRow(g, "Minimiert starten", _settings.StartMinimized, Pad + 20, yy, v => { _settings.StartMinimized = v; SaveSettings(); });
        yy = ToggleRow(g, "Beim Start nach Updates suchen (1x/24h)", _settings.AutoCheckUpdates, Pad + 20, yy, v => { _settings.AutoCheckUpdates = v; SaveSettings(); });
        yy = ToggleRow(g, "Mit Windows starten", _settings.AutoStart, Pad + 20, yy, v => { _settings.AutoStart = v; InstallService.SetAutoStart(v); SaveSettings(); });
        yy += 10;
        var upd = new Rectangle(Pad + 20, yy, 170, 32); DrawSecondaryButton(g, upd, "Nach Updates suchen"); Hit(upd, () => _ = CheckForUpdatesAsync(false));
        var plug = new Rectangle(upd.Right + 10, yy, 150, 32); DrawSecondaryButton(g, plug, "Plugin-Ordner öffnen"); Hit(plug, OpenPluginFolder);
        var uni = new Rectangle(plug.Right + 10, yy, 180, 32); DrawDangerButton(g, uni, "CrispLauncher deinstallieren"); Hit(uni, ConfirmUninstallLauncher);
        yy += 42;
        var exportBtn = new Rectangle(Pad + 20, yy, 150, 32); DrawSecondaryButton(g, exportBtn, "Backup exportieren"); Hit(exportBtn, ExportBackup);
        var importBtn = new Rectangle(exportBtn.Right + 10, yy, 150, 32); DrawSecondaryButton(g, importBtn, "Backup importieren"); Hit(importBtn, ImportBackup);
        var dataBtn = new Rectangle(importBtn.Right + 10, yy, 150, 32); DrawSecondaryButton(g, dataBtn, "Datenordner öffnen"); Hit(dataBtn, OpenDataFolder);
        yy += 42;
        var logsBtn = new Rectangle(Pad + 20, yy, 150, 32); DrawSecondaryButton(g, logsBtn, "Logs öffnen"); Hit(logsBtn, OpenLogsFolder);
        var diagBtn = new Rectangle(logsBtn.Right + 10, yy, 170, 32); DrawSecondaryButton(g, diagBtn, "Diagnose exportieren"); Hit(diagBtn, ExportDiagnostics);

        int pathsY = box.Bottom + 14;
        var pathsBox = new Rectangle(Pad, pathsY, ClientSize.Width - Pad * 2, 170);
        DrawCardShell(g, pathsBox, false);
        int ly = pathsY + 18;
        using (var f = new Font("Segoe UI Semibold", 11.5f)) g.DrawString("Pfade & Live-Status", f, new SolidBrush(t.Text), Pad + 20, ly); ly += 30;
        var activeCount = PluginService.LoadRegistry().Count(p => p.IsEnabled);
        var mode = AppPaths.IsPortable ? "Portable" : "Standard (%AppData%)";
        string[] statusLines = new[]
        {
            $"Modus: {mode}",
            $"Aktive Plugins: {AppPaths.ActivePluginsPath} ({activeCount} aktiv)",
            $"Plugin-Ordner: {AppPaths.PluginsDir}",
            $"Launcher-Einstellungen: {AppPaths.SettingsPath}",
            $"Theme-Override: {AppPaths.ThemePath}"
        };
        using (var f = new Font("Segoe UI", 8.8f))
        {
            foreach (var line in statusLines) { g.DrawString(line, f, new SolidBrush(t.Text2), Pad + 20, ly); ly += 20; }
        }
        using (var fv = new Font("Segoe UI", 8.8f)) g.DrawString($"CrispLauncher v{UpdateManager.CurrentVersion}  •  Native WinForms  •  Single-File", fv, new SolidBrush(t.Muted), Pad + 20, pathsBox.Bottom - 24);
        return pathsBox.Bottom + 20;
    }
    private int ToggleRow(Graphics g, string label, bool value, int x, int y, Action<bool> onToggle)
    {
        var t = ThemeService.Current;
        using (var f = new Font("Segoe UI", 9.5f)) g.DrawString(label, f, new SolidBrush(t.Text), x, y + 2);
        var r = new Rectangle(ClientSize.Width - Pad - 66, y, 46, 24);

        Color trackColor;
        Color knobColor;
        if (value)
        {
            // Contrast-rich ON state (spec): dark mode = light track + dark knob, light mode = dark track + white knob
            trackColor = t.IsDark ? ColorTranslator.FromHtml("#F5F5F7") : ColorTranslator.FromHtml("#1D1D1F");
            knobColor  = t.IsDark ? ColorTranslator.FromHtml("#161618") : ColorTranslator.FromHtml("#FFFFFF");
        }
        else
        {
            trackColor = t.IsDark ? Color.FromArgb(255, 52, 56, 62) : Color.FromArgb(255, 210, 214, 220);
            knobColor  = ColorTranslator.FromHtml("#FFFFFF");
        }

        using (var b = new SolidBrush(trackColor)) FillRound(g, b, r, 12);
        using (var p = new Pen(value ? trackColor : t.Border)) DrawRound(g, p, r, 12);
        var knob = new Rectangle(value ? r.Right - 21 : r.X + 3, r.Y + 3, 18, 18);
        using (var kb = new SolidBrush(knobColor)) g.FillEllipse(kb, knob);
        Hit(r, () => { onToggle(!value); Invalidate(); });
        return y + 34;
    }

    private void DrawContextMenu(Graphics g)
    {
        if (_menuApp is null || _menuRect.Width == 0) return;
        var t = ThemeService.Current;
        // no shadow (flat design)
        using (var b = new SolidBrush(t.IsDark ? Color.FromArgb(255, 20, 27, 39) : Color.White)) FillRound(g, b, _menuRect, 10);
        using (var p = new Pen(t.Border)) DrawRound(g, p, _menuRect, 10);
        foreach (var item in _menuItems)
        {
            bool hover = item.rect.Contains(PointToClient(Cursor.Position));
            if (hover) { using var hb = new SolidBrush(item.danger ? Color.FromArgb(25, t.Danger) : t.SurfaceHover); FillRound(g, hb, item.rect, 7); }
            using var f = new Font("Segoe UI", 9f);
            using var tb = new SolidBrush(item.danger ? t.Danger : t.Text2);
            g.DrawString(item.label, f, tb, item.rect.X + 10, item.rect.Y + 7);
        }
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
        _ = InstallPluginAsync(plugin);
    }

    private async Task InstallPluginAsync(CrispPlugin plugin)
    {
        try
        {
            await PluginService.InstallFromMarketplaceAsync(plugin);
            if (plugin.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && plugin.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
            {
                var pal = PluginService.GetActiveLauncherThemePalette();
                if (pal is not null) { _settings.Theme = "Dark"; ThemeService.Apply(AppTheme.Dark, pal); SaveSettings(); NativeTrayIcon.SetThemeDarkOverride(pal.IsDark); }
            }
            try { BeginInvoke(() => { LoadMarketplace(); ShowToast($"'{plugin.Name}' bereit."); Invalidate(); }); } catch { }
        }
        catch (Exception ex)
        {
            try { BeginInvoke(() => MessageBox.Show(this, ex.Message, "Plugin", MessageBoxButtons.OK, MessageBoxIcon.Warning)); } catch { }
        }
    }

    private void RemovePlugin(CrispPlugin plugin)
    {
        try
        {
            PluginService.Uninstall(plugin);
            if (plugin.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && plugin.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
            {
                var pal = PluginService.GetActiveLauncherThemePalette();
                if (pal is null)
                {
                    ThemeService.Apply(ThemeService.Parse(_settings.Theme), null);
                    NativeTrayIcon.SetThemeMode(_settings.Theme);
                }
                else
                {
                    ThemeService.Apply(AppTheme.Dark, pal);
                    NativeTrayIcon.SetThemeDarkOverride(pal.IsDark);
                }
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

    private void RunPlugin(CrispPlugin plugin)
    {
        try
        {
            if (PluginService.PluginRequiresExecutionConsent(plugin) && !PluginService.IsPluginExecutionAllowed(plugin.Id))
            {
                var action = PluginService.DescribePluginAction(plugin);
                var confirm = MessageBox.Show(this,
                    $"Das Plugin '{plugin.Name}' möchte eine potenziell kritische Aktion ausführen:\n\n{action}\n\nQuelle/Ziel: {plugin.TargetApp} / {plugin.Id}\n\nNur zulassen, wenn du dem Plugin vertraust. Entscheidung wird für dieses Plugin gespeichert.",
                    "Plugin-Ausführung bestätigen",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes)
                {
                    ShowToast("Plugin-Ausführung abgebrochen.");
                    return;
                }
                PluginService.AllowPluginExecution(plugin.Id);
            }

            var msg = PluginRuntimeService.Execute(plugin);
            _submitStatus = msg;
            _submitOk = true;
            ShowToast(msg);
            // If a launcher theme plugin was executed/applied, refresh theme.
            if (plugin.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && plugin.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
            {
                var pal = PluginService.GetActiveLauncherThemePalette();
                if (pal is not null) { ThemeService.Apply(AppTheme.Dark, pal); NativeTrayIcon.SetThemeDarkOverride(pal.IsDark); }
            }
            Invalidate();
        }
        catch (Exception ex)
        {
            _submitStatus = ex.Message;
            _submitOk = false;
            ShowToast("Plugin-Fehler: " + ex.Message);
            Invalidate();
        }
    }

    private void ConfigurePlugin(CrispPlugin plugin)
    {
        try
        {
            var dir = Path.Combine(AppPaths.PluginsDir, plugin.Id);
            Directory.CreateDirectory(dir);
            var manifest = Path.Combine(dir, "plugin.json");
            if (!File.Exists(manifest)) File.WriteAllText(manifest, JsonSerializer.Serialize(plugin, new JsonSerializerOptions { WriteIndented = true }));
            Process.Start(new ProcessStartInfo { FileName = "notepad.exe", Arguments = "\"" + manifest + "\"", UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Plugin", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void MainForm_DragEnter(object? sender, DragEventArgs e)
    {
        if (TryGetPluginDropPath(e.Data, out _))
            e.Effect = DragDropEffects.Copy;
        else
            e.Effect = DragDropEffects.None;
    }

    private void MainForm_DragDrop(object? sender, DragEventArgs e)
    {
        if (!TryGetPluginDropPath(e.Data, out var path) || string.IsNullOrWhiteSpace(path)) return;
        ImportPluginFromPath(path);
    }

    private static bool TryGetPluginDropPath(IDataObject? data, out string? path)
    {
        path = null;
        if (data is null || !data.GetDataPresent(DataFormats.FileDrop)) return false;
        if (data.GetData(DataFormats.FileDrop) is not string[] files || files.Length != 1) return false;
        var f = files[0];
        if (string.IsNullOrWhiteSpace(f) || !File.Exists(f)) return false;
        var ext = Path.GetExtension(f);
        if (ext.Equals(".crispplugin", StringComparison.OrdinalIgnoreCase)) { path = f; return true; }
        if (Path.GetFileName(f).Equals("plugin.json", StringComparison.OrdinalIgnoreCase)) { path = f; return true; }
        return false;
    }

    private void ImportPluginFromPath(string path)
    {
        try
        {
            CrispPlugin p;
            if (Path.GetExtension(path).Equals(".crispplugin", StringComparison.OrdinalIgnoreCase))
            {
                p = PluginService.ImportPlugin(path);
            }
            else
            {
                var json = File.ReadAllText(path);
                p = JsonSerializer.Deserialize<CrispPlugin>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?? throw new InvalidOperationException("plugin.json konnte nicht gelesen werden.");
                PluginService.Normalize(p);
                PluginService.Validate(p);
                var confirm = MessageBox.Show(this, $"Plugin '{p.Name}' ({p.Id}) installieren?", "Plugin installieren", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes) return;
                PluginService.Install(p);
            }

            if (p.TargetApp.Equals("CrispLauncher", StringComparison.OrdinalIgnoreCase) && p.EntryType.Equals("theme", StringComparison.OrdinalIgnoreCase))
            {
                var pal = PluginService.GetActiveLauncherThemePalette();
                if (pal is not null) ThemeService.Apply(AppTheme.Dark, pal);
            }
            LoadMarketplace(); Invalidate();
            ShowToast($"'{p.Name}' importiert und aktiviert.");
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
                $"## Vollständiges plugin.json Manifest\n```json\n{json}\n```\n\n" +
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
            _settings.LastUpdateCheckUtc = DateTime.UtcNow;
            SaveSettings();

            if (result is null)
            {
                if (!silent) MessageBox.Show(this, "Keine Update-Information verfügbar.", "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!result.IsUpdateAvailable)
            {
                if (!silent) MessageBox.Show(this, $"CrispLauncher ist aktuell (v{result.CurrentVersion}).", "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (silent)
            {
                ShowToast($"Update verfügbar: v{result.LatestVersion} (Klick: Einstellungen → Nach Updates suchen)");
                Invalidate();
                return;
            }

            var r = MessageBox.Show(this, $"Update verfügbar: v{result.CurrentVersion} → v{result.LatestVersion}\n\nJetzt herunterladen und installieren?", "CrispLauncher Update", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r != DialogResult.Yes) return;
            var path = await UpdateManager.DownloadUpdateAsync(result.DownloadUrl);
            if (string.IsNullOrWhiteSpace(path)) { MessageBox.Show(this, "Download fehlgeschlagen.", "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            UpdateManager.ApplyUpdateAndRestart(path);
            ExitApp();
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show(this, ex.Message, "CrispLauncher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenPluginFolder()
    {
        var dir = AppPaths.PluginsDir;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private void OpenDataFolder()
    {
        AppPaths.EnsureDataDirs();
        Process.Start(new ProcessStartInfo { FileName = AppPaths.LauncherDataDir, UseShellExecute = true });
    }

    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(Logger.LogDir);
            Process.Start(new ProcessStartInfo { FileName = Logger.LogDir, UseShellExecute = true });
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Logs", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ExportDiagnostics()
    {
        try
        {
            using var dlg = new SaveFileDialog
            {
                Title = "Diagnose-Report exportieren",
                Filter = "Text (*.txt)|*.txt",
                FileName = $"CrispLauncher-Diagnose-{DateTime.Now:yyyyMMdd-HHmm}.txt"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            File.WriteAllText(dlg.FileName, Logger.ExportDiagnosticReport(), System.Text.Encoding.UTF8);
            ShowToast("Diagnose exportiert.");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Diagnose", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ExportBackup()
    {
        try
        {
            using var dlg = new SaveFileDialog
            {
                Title = "CrispLauncher Backup exportieren",
                Filter = "CrispLauncher Backup (*.zip)|*.zip",
                FileName = $"CrispLauncher-Backup-{DateTime.Now:yyyyMMdd-HHmm}.zip"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            BackupService.Export(dlg.FileName);
            ShowToast("Backup exportiert.");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Backup Export", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ImportBackup()
    {
        try
        {
            using var dlg = new OpenFileDialog
            {
                Title = "CrispLauncher Backup importieren",
                Filter = "CrispLauncher Backup (*.zip)|*.zip|Alle Dateien (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            var preview = BackupService.GetPreview(dlg.FileName);
            var msg = $"Backup gefunden:\n\n- Einstellungen: {(preview.SettingsIncluded > 0 ? "ja" : "nein")}\n- Plugins: {preview.PluginCount}\n- Dateien: {preview.FileCount}\n\nImportieren?\n\nJa = Zusammenführen/überschreiben (empfohlen)\nNein = Abbrechen";
            var r = MessageBox.Show(this, msg, "Backup importieren", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel || r == DialogResult.No) return;

            var replace = MessageBox.Show(this, "Vor dem Import bestehende Launcher-/Plugin-Daten ersetzen?\n\nJa = Ersetzen (sauber)\nNein = Zusammenführen", "Import-Modus", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            BackupService.Import(dlg.FileName, replace == DialogResult.Yes);

            // reload settings/plugins/theme
            var loaded = SettingsService.Load();
            CopySettingsInto(loaded);
            var pal = PluginService.GetActiveLauncherThemePalette();
            ThemeService.Apply(ThemeService.Parse(_settings.Theme), pal);
            LoadMarketplace();
            ShowToast("Backup importiert.");
            Invalidate();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Backup Import", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void CopySettingsInto(AppSettings loaded)
    {
        _settings.MinimizeToTrayOnClose = loaded.MinimizeToTrayOnClose;
        _settings.MinimizeToTrayAfterLaunch = loaded.MinimizeToTrayAfterLaunch;
        _settings.StartMinimized = loaded.StartMinimized;
        _settings.SortMode = loaded.SortMode;
        _settings.FilterMode = loaded.FilterMode;
        _settings.Theme = loaded.Theme;
        _settings.AutoCheckUpdates = loaded.AutoCheckUpdates;
        _settings.LastUpdateCheckUtc = loaded.LastUpdateCheckUtc;
        _settings.LastSeenVersion = loaded.LastSeenVersion;
        _settings.LastSuiteAppsUpdateCheckUtc = loaded.LastSuiteAppsUpdateCheckUtc;
        _settings.AutoStart = loaded.AutoStart;
        _settings.Favorites = loaded.Favorites ?? new();
        _settings.LastLaunched = loaded.LastLaunched ?? new();
        _settings.ManualEntries = loaded.ManualEntries ?? new();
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

    private void ShowToast(string message)
    {
        _toast = message;
        _toastUntil = DateTime.UtcNow.AddMilliseconds(2200);
        Invalidate();
        var t = new System.Windows.Forms.Timer { Interval = 2200 };
        t.Tick += (_, _) => { t.Stop(); t.Dispose(); if (DateTime.UtcNow >= _toastUntil) { _toast = ""; Invalidate(); } };
        t.Start();
    }

    private void DrawToast(Graphics g)
    {
        if (string.IsNullOrWhiteSpace(_toast) || DateTime.UtcNow > _toastUntil) return;
        var t = ThemeService.Current;
        using var f = new Font("Segoe UI Semibold", 9.5f);
        var sz = g.MeasureString(_toast, f);
        int w = (int)sz.Width + 28;
        int h = 36;
        var r = new Rectangle((ClientSize.Width - w) / 2, ClientSize.Height - h - 24, w, h);
        using (var sb = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) FillRound(g, sb, new Rectangle(r.X + 2, r.Y + 2, r.Width, r.Height), 10);
        using (var b = new SolidBrush(t.IsDark ? Color.FromArgb(245, 44, 44, 48) : Color.FromArgb(245, 255, 255, 255))) FillRound(g, b, r, 10);
        using (var p = new Pen(t.Border)) DrawRound(g, p, r, 10);
        using (var tb = new SolidBrush(t.Text))
        {
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(_toast, f, tb, r, sf);
        }
    }

    private static string RepoForTarget(string target) => target switch { "CrispShot" => "silasnetwin/CrispShot", "CrispDock" => "silasnetwin/CrispDock", "CrispRun" => "silasnetwin/CrispRun", _ => "silasnetwin/CrispLauncher" };
    private static string RepoPathForTarget(string target) => $"C:\\Users\\silas\\Documents\\dev\\{target}";

    private void ResetAgentForm()
    {
        _form["name"] = "";
        _form["id"] = "";
        _form["trigger"] = "";
        _form["desc"] = "";
        _form["payload"] = "";
        _form["category"] = "Produktivitaet";
        _form["author"] = "silasnetwin";
        _form["version"] = "1.0.0";
        _form["entryType"] = "command";
        if (!_form.TryGetValue("target", out var t) || string.IsNullOrWhiteSpace(t)) _form["target"] = "CrispRun";
        _activeField = "";
        _submitStatus = "";
        _submitOk = true;
    }

    private string BuildAgentPrompt()
    {
        var target = string.IsNullOrWhiteSpace(_form["target"]) ? "CrispRun" : _form["target"].Trim();
        var name = string.IsNullOrWhiteSpace(_form["name"]) ? "[PLUGIN-NAME]" : _form["name"].Trim();
        var trigger = string.IsNullOrWhiteSpace(_form["trigger"]) ? "(kein Trigger / UI-Button)" : _form["trigger"].Trim();
        var desc = string.IsNullOrWhiteSpace(_form["desc"]) ? "[HIER DEINE IDEE EINTRAGEN]" : _form["desc"].Trim();
        var repo = RepoForTarget(target);
        var repoPath = RepoPathForTarget(target);
        var agent = string.IsNullOrWhiteSpace(_agent) ? "OpenCode" : _agent;
        var mcpExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "CrispLauncher", "mcp", "CrispSuite.McpServer.exe");
        var mcpAvailable = File.Exists(mcpExe) || Process.GetProcessesByName("CrispSuite.McpServer").Length > 0;
        var mcpBlock = mcpAvailable
            ? @"
## MCP-Server (aktiv/gefunden)
- CrispSuite MCP-Server ist verfuegbar: C:\Users\silas\CrispLauncher\mcp\CrispSuite.McpServer.exe
- Nutze bevorzugt das MCP-Tool `crispsuite_create_or_update_plugin`, um das Plugin direkt zu erstellen/zu aktualisieren und in active-plugins.json zu registrieren.
- Weitere verfuegbare MCP-Tools: `crispsuite_status`, `crispsuite_list_plugins`, `crispshot_capture`, `crispdock_add_files`, `crisprun_trigger`.
- Falls MCP nicht genutzt wird, fallback auf den Dateipfad %AppData%\CrispSuite\active-plugins.json wie oben.
"
            : "";

        var agentMode = agent switch
        {
            "Claude Code" => "Fokussierter Plan- & Implementierungs-Modus: erst kurz planen, dann gezielt umsetzen, testen, bauen, committen/pushen.",
            "Codex" => "Direkter Sandbox-Build- & Patch-Modus: minimaler, sicherer Patch, direkt bauen/testen, dann committen/pushen.",
            _ => "Autonomer Build- & Git-Release-Modus: selbststaendig analysieren, implementieren, bauen, verifizieren, committen und pushen."
        };

        return
$@"Du bist ein Senior C#/.NET Engineer. Baue ein echtes, produktionsreifes CrispSuite-Plugin/Feature fuer {target}.

## Agent-Modus ({agent})
- {agentMode}
- Arbeite ohne Rueckfragen durch, ausser bei echten Blockern.

## Ziel
- Plugin/Feature-Name: {name}
- Ziel-App: {target}
- Lokaler Repo-Pfad: {repoPath}
- GitHub Repo: https://github.com/{repo}
- Trigger/Befehl: {trigger}
- Kurzbeschreibung: {desc}

## Harte Anforderungen
1. Arbeite direkt im lokalen Repo unter {repoPath} (bestehende Architektur respektieren, keine unnoetigen Abhaengigkeiten).
2. Implementiere die Funktion als echte C#-Loesung (kein Fake-JSON, keine externen Binaries, keine zusaetzlichen Runtime-Downloads).
3. Plugin-/Integrationsvertrag beachten:
   - %AppData%\CrispSuite\active-plugins.json als Quelle fuer aktive Plugins.
   - Plugin-Model/Runtime in der Ziel-App konsistent anbinden (PluginRuntime/PluginService/Settings je nach App).
   - UI-Anbindung in {target} sauber integrieren (Command/Workflow/Preset/Theme je nach Bedarf).
   - Wenn sinnvoll, kompatible .crispplugin-Manifest-Metadaten erzeugen (id, name, targetApp, version, author, category, entryType, triggerPrefix, description).
4. AUTO-REGISTRIERUNG IM CRISPLAUNCHER (PFLICHT):
   - Nach der Implementierung das neue Plugin automatisch in %AppData%\CrispSuite\active-plugins.json eintragen/aktualisieren.
   - Eintrag muss mindestens enthalten: id, name, targetApp, version, author: ""silasnetwin"", category, entryType, triggerPrefix, description, enabled: true.
   - Ergebnis: Das Plugin erscheint im CrispLauncher Marketplace sofort als ""Aktiv"" (ohne manuelle Nacharbeit).
5. Design 1:1 CrispSuite Unified Fluent:
   - Light Mode: Bg #F5F5F7, Surface #FFFFFF, Border #E2E2E7, Text #1D1D1F, Muted #6E6E73, Primary #1D1D1F/#FFFFFF.
   - Dark Mode (Anthrazit, kein Blaustich): Bg #161618, Surface #202024, Border #303036, Text #F5F5F7, Muted #98989F, Primary #F5F5F7/#161618.
   - Gleiche Geometrie, Abstaende, Radien (12px Cards), Typografie in Light/Dark.
6. Stabilitaet: kein GDI+-Crash, in Custom-Paint try/catch, keine Zero-Size Brushes/Rects, using fuer GDI-Objekte.
7. Performance: kein unnoetiger Background-Timer, niedriger Idle-RAM, UI bleibt responsiv.
{mcpBlock}

## Umsetzungsschritte
- Analysiere den bestehenden Code in {repoPath} und finde die richtige Integrationsstelle.
- Implementiere die Funktion end-to-end (Logik + UI + Settings/Persistenz falls noetig).
- Registriere/aktualisiere den Plugin-Eintrag in %AppData%\CrispSuite\active-plugins.json (enabled: true, author: ""silasnetwin"").
- Baue die App als Single-File Release:
  dotnet publish {target}.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o C:\Users\silas\{target}
- Kopiere/lege die finale EXE nach C:\Users\silas\{target}\{target}.exe.
- Committe und pushe die Aenderungen nach https://github.com/{repo} (aussagekraeftige Commit-Message, Version bump falls passend).

## Ausgabeformat
- Kurzer Plan
- Geaenderte Dateien
- Was genau implementiert wurde
- active-plugins.json Eintrag (Nachweis)
- Build-/Publish-Befehl und Ergebnis
- Git Commit + Push Ergebnis
- Offene Punkte / Risiken (falls vorhanden)";
    }

    private void CopyAgentPrompt()
    {
        try
        {
            var prompt = BuildAgentPrompt();
            if (string.IsNullOrWhiteSpace(prompt))
            {
                ShowToast("Prompt ist leer.");
                return;
            }
            Clipboard.SetDataObject(prompt, true);
            _submitStatus = $"Prompt fuer {_agent} kopiert (Zwischenablage).";
            _submitOk = true;
            ShowToast(_submitStatus);
            Invalidate();
        }
        catch (Exception ex)
        {
            _submitStatus = "Kopieren fehlgeschlagen: " + ex.Message;
            _submitOk = false;
            ShowToast(_submitStatus);
            Invalidate();
        }
    }

    private void OpenAgentIdeaIssue()
    {
        try
        {
            var target = string.IsNullOrWhiteSpace(_form["target"]) ? "CrispRun" : _form["target"];
            var name = string.IsNullOrWhiteSpace(_form["name"]) ? "Plugin-Idee" : _form["name"].Trim();
            var desc = string.IsNullOrWhiteSpace(_form["desc"]) ? "" : _form["desc"].Trim();
            var trigger = string.IsNullOrWhiteSpace(_form["trigger"]) ? "(keiner)" : _form["trigger"].Trim();
            var repo = RepoForTarget(target);
            var title = Uri.EscapeDataString($"[Plugin Idea] {name} ({target})");
            var body = Uri.EscapeDataString(
$@"## Plugin-Idee / .crispplugin
- **Name:** {name}
- **Ziel-App:** {target}
- **Trigger:** {trigger}

## Beschreibung
{desc}

## Generierter Agent-Prompt
```text
{BuildAgentPrompt()}
```

---
*Erstellt über CrispLauncher v{UpdateManager.CurrentVersion} Plugin-Agent-Generator.*");
            var url = $"https://github.com/{repo}/issues/new?title={title}&labels={Uri.EscapeDataString("plugin-submission")}&body={body}";
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            ShowToast("GitHub-Issue geöffnet.");
        }
        catch (Exception ex) { ShowToast("GitHub konnte nicht geöffnet werden: " + ex.Message); }
    }

    // Helpers
    private static List<FeatureCard> GetFeatures(string appName) => appName switch
    {
        "CrispShot" => new() { new("📸", "Blitzschnelle Screenshots", "Bereichs- & Vollbild-Screenshots per Ctrl+Shift+S – sofort bereit."), new("✏️", "Live-Annotation-Editor", "Pfeile, Text, Blur, Rahmen und Highlights direkt im Editor."), new("📋", "Clipboard & Export", "Automatischer Clipboard- und Ordner-Export für schnelle Workflows."), new("🪟", "Native Win11-Integration", "Tray-Integration, Dark/Light und saubere Windows-11-Optik.") },
        "CrispDock" => new() { new("📦", "Drag-&-Drop-Shelf", "Dateien, Ordner, Bilder & Links schwebend parken und wieder ziehen."), new("🫨", "Shake-to-Open", "Dock per Maus-Shake öffnen – Empfindlichkeit einstellbar."), new("⌨️", "Globaler Hotkey", "Ctrl+Shift+D blendet CrispDock sofort ein oder aus."), new("✨", "Auto-Hide", "Verschwindet automatisch nach dem Drag-Out – bleibt unaufdringlich.") },
        "CrispRun" => new() { new("⚡", "Instant-Befehlszeile", "Ctrl+Space öffnet die Spotlight-Leiste in unter 20 ms."), new("🧮", "Rechner & Converter", "Live-Taschenrechner, Einheiten- und Währungsumrechnung."), new("🔎", "Web-Schnellsuche", "Shortcuts wie g, yt, gh und Systembefehle direkt ausführen."), new("🧩", "Marketplace-Plugins", "Live-Anbindung an Crisp Marketplace Plugins & Commands.") },
        _ => new() { new("🏠", "CrispSuite-Zentrale", "Steuere alle CrispSuite-Apps von einem Hub aus."), new("📊", "Live-Telemetrie", "RAM-, Prozess- und Versions-Status in Echtzeit."), new("🛒", "Plugin Marketplace", "Installiere .crispplugin-Erweiterungen mit einem Klick."), new("🛠️", "Plugin-Builder", "Erstelle, teste und reiche Plugins per GitHub-Flow ein.") }
    };

    private void DrawPrimaryButton(Graphics g, Rectangle r, string text)
    {
        var t = ThemeService.Current;
        bool hover = _hover?.rect == r;
        using var b = new SolidBrush(hover ? t.PrimaryBtnHover : t.PrimaryBtn);
        FillRound(g, b, r, 8);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var f = new Font("Segoe UI Semibold", 9f);
        using var tb = new SolidBrush(t.PrimaryBtnText);
        g.DrawString(text, f, tb, r, sf);
    }

    private void DrawSecondaryButton(Graphics g, Rectangle r, string text)
    {
        var t = ThemeService.Current;
        bool hover = _hover?.rect == r;
        using var b = new SolidBrush(hover ? t.SurfaceHover : t.SecondaryBtn);
        FillRound(g, b, r, 8);
        using var p = new Pen(hover ? t.BorderHover : t.SecondaryBtnBorder);
        DrawRound(g, p, r, 8);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var f = new Font("Segoe UI", 9f);
        using var tb = new SolidBrush(t.SecondaryBtnText);
        g.DrawString(text, f, tb, r, sf);
    }

    private void DrawDangerButton(Graphics g, Rectangle r, string text)
    {
        var t = ThemeService.Current;
        bool hover = _hover?.rect == r;
        using var b = new SolidBrush(hover ? Color.FromArgb(28, t.Danger) : Color.Transparent);
        FillRound(g, b, r, 8);
        using var p = new Pen(Color.FromArgb(hover ? 160 : 80, t.Danger));
        DrawRound(g, p, r, 8);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var f = new Font("Segoe UI", 9f);
        using var tb = new SolidBrush(t.Danger);
        g.DrawString(text, f, tb, r, sf);
    }

    private static void FillRound(Graphics g, Brush b, Rectangle r, int radius)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var path = RoundPath(r, radius);
        g.FillPath(b, path);
    }
    private static void DrawRound(Graphics g, Pen p, Rectangle r, int radius)
    {
        if (r.Width <= 1 || r.Height <= 1) return;
        using var path = RoundPath(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), Math.Max(0, radius));
        g.DrawPath(p, path);
    }
    private static GraphicsPath RoundPath(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0)
        {
            path.AddRectangle(new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height)));
            return path;
        }
        int d = radius * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
