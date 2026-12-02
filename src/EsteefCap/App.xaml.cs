using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Forms = System.Windows.Forms;

namespace EsteefCap;

public partial class App : System.Windows.Application
{
    Mutex? _single;
    Engine? _engine;
    HotkeyManager? _hotkeys;
    Forms.NotifyIcon? _tray;
    Forms.ToolStripMenuItem? _statusItem, _pauseItem;
    SettingsWindow? _settingsWindow;
    LibraryWindow? _library;
    Forms.ToolStripMenuItem? _updateItem;
    UpdateInfo? _update;
    System.Threading.Timer? _updateTimer;
    LauncherBeacon? _beacon;
    /// <summary>The Boof Launcher; ?esteefcap=1 tells it to look for EsteefCap on this PC from now on.</summary>
    const string BoofLauncherUrl = "https://netvault.tail1801f7.ts.net:8443/launcher?esteefcap=1";
    public Engine? Engine => _engine;
    public AppSettings Settings { get; private set; } = new();
    public List<string> HotkeyProblems { get; } = new();
    /// <summary>--demo: screenshots for the guide show made-up devices, programs and moments, never this PC's.</summary>
    public static bool Demo { get; private set; }

    /// <summary>The app mark on a charcoal disc, 256 px: Discord shows webhook pictures as circles.</summary>
    void RenderMark(string png)
    {
        const int n = 256;
        var dv = new System.Windows.Media.DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawEllipse((System.Windows.Media.Brush)FindResource("Bg"), null, new System.Windows.Point(n / 2.0, n / 2.0), n / 2.0, n / 2.0);
            var mark = (System.Windows.Media.ImageSource)FindResource("Mark");
            double m = n * 0.62;
            dc.DrawImage(mark, new System.Windows.Rect((n - m) / 2, (n - m) / 2, m, m));
        }
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(n, n, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var f = System.IO.File.Create(png);
        enc.Save(f);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args.ToList();
        int di = args.IndexOf("--data");
        if (di >= 0 && di + 1 < args.Count) AppSettings.DataFolder = args[di + 1];
        Demo = args.Contains("--demo");

        int mi = args.IndexOf("--mark-png");                    // dev tool: the Discord post picture (docs/images/discord-avatar.png)
        if (mi >= 0 && mi + 1 < args.Count) { RenderMark(args[mi + 1]); Shutdown(); return; }
        if (args.Contains("--selftest")) { _ = SelfTest.RunAsync(args); return; }
        int si = args.IndexOf("--screenshot");
        if (si >= 0 && si + 1 < args.Count) { Settings = AppSettings.Load(); SettingsWindow.RenderTabs(this, Settings, args[si + 1]); Shutdown(); return; }
        int li = args.IndexOf("--screenshot-library");
        if (li >= 0 && li + 1 < args.Count) { Settings = AppSettings.Load(); _ = LibraryWindow.RenderAsync(this, args[li + 1]); return; }

        _single = new Mutex(true, "EsteefCap.SingleInstance", out bool first);
        if (!first)
        {
            System.Windows.MessageBox.Show("EsteefCap is already running. Look for its icon in the system tray.", "EsteefCap");
            Shutdown(); return;
        }

        Settings = AppSettings.Load();
        bool firstRun = !File.Exists(Path.Combine(AppSettings.DataFolder, "settings.json"));
        if (firstRun) Settings.Save();
        int fv = args.IndexOf("--fake-version");
        if (fv >= 0 && fv + 1 < args.Count) Updater.FakeCurrent = Version.Parse(args[fv + 1]);
        BuildTray();
        _beacon = LauncherBeacon.Start(typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0");
        StartEngine();
        ApplyStartWithWindows();
        if (firstRun) OpenSettings();
        // Look for a new test build a minute after start, then every 6 hours.
        _updateTimer = new System.Threading.Timer(_ => _ = CheckUpdateAsync(false), null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(6));
    }

    public void StartEngine()
    {
        _engine = new Engine(Settings);
        _engine.StatusChanged += s => Dispatcher.BeginInvoke(() => UpdateStatus(s));
        _engine.ClipFinished += r => Dispatcher.BeginInvoke(() =>
        {
            if (!r.Ok && _tray != null) _tray.ShowBalloonTip(3000, "EsteefCap", $"Could not save the clip: {r.Message}", Forms.ToolTipIcon.Warning);
        });
        _engine.Notice += (title, text) => Dispatcher.BeginInvoke(() => _tray?.ShowBalloonTip(10000, title, text, Forms.ToolTipIcon.Warning));
        _engine.ShareFinished += (ok, msg) => Dispatcher.BeginInvoke(() =>
            _tray?.ShowBalloonTip(ok ? 3000 : 8000, "EsteefCap", ok ? "Posted to Discord." : $"Discord share failed: {msg}", ok ? Forms.ToolTipIcon.Info : Forms.ToolTipIcon.Warning));
        _engine.RecordingChanged += on => Dispatcher.BeginInvoke(() => UpdateRecording(on));
        _engine.Start();
        RegisterHotkeys();
        UpdateRecording(false);
        Sounds.Started();
    }

    public void RestartEngine(AppSettings s)
    {
        _hotkeys?.Clear();
        _engine?.Dispose();
        Settings = s; Settings.Save();
        StartEngine();
        ApplyStartWithWindows();
    }

    public void SuspendHotkeys() => _hotkeys?.Clear();
    public void ResumeHotkeys() { if (_engine != null) RegisterHotkeys(); }

    void RegisterHotkeys()
    {
        _hotkeys ??= new HotkeyManager();
        _hotkeys.Clear();
        HotkeyProblems.Clear();
        var e = _engine!;
        void Reg(string key, Action a, string what)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            var err = _hotkeys!.Register(key, a);
            if (err != null) { HotkeyProblems.Add($"{what}: {err}"); Log.Write($"hotkey {what}: {err}"); }
        }
        foreach (var f in Settings.FixedKeys.Where(f => f.Seconds > 0)) Reg(f.Key, () => e.FixedPressed(f.Seconds), $"Save {f.Seconds} s");
        Reg(Settings.TapKey, e.TapPressed, "Tap");
        Reg(Settings.ExtendKey, e.ExtendPressed, "Extend");
        Reg(Settings.BookmarkKey, e.BookmarkPressed, "Bookmark");
        Reg(Settings.ShareKey, e.SharePressed, "Clip and share");
        foreach (var f in Settings.AudioKeys.Where(f => f.Seconds > 0)) Reg(f.Key, () => e.AudioPressed(f.Seconds), $"Audio {f.Seconds} s");
        Reg(Settings.RecordKey, e.RecordPressed, "Record");
        if (HotkeyProblems.Count > 0 && _tray != null)
            _tray.ShowBalloonTip(5000, "EsteefCap: hotkey problem", string.Join("\n", HotkeyProblems), Forms.ToolTipIcon.Warning);
    }

    void BuildTray()
    {
        _tray = new Forms.NotifyIcon { Icon = MakeIcon(), Visible = true, Text = "EsteefCap" };
        var menu = new Forms.ContextMenuStrip();
        _statusItem = new Forms.ToolStripMenuItem("Starting") { Enabled = false };
        menu.Items.Add(_statusItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Clips and moments…", null, (_, _) => OpenLibrary()) { Font = new Font(menu.Font, System.Drawing.FontStyle.Bold) });
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        menu.Items.Add("Open clips folder", null, (_, _) => OpenFolder(Settings.ClipFolder));
        _recordItem = new Forms.ToolStripMenuItem("Record the window in front", null, (_, _) => RecordFromMenu());
        menu.Items.Add(_recordItem);
        _pauseItem = new Forms.ToolStripMenuItem("Pause recording", null, (_, _) => TogglePause());
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        var logs = new Forms.ToolStripMenuItem("Logs");
        logs.DropDownItems.Add("Save logs to Desktop (zip for sending)", null, (_, _) => SaveLogsToDesktop());
        logs.DropDownItems.Add("Open log file", null, (_, _) => OpenLogFile());
        logs.DropDownItems.Add("Open log folder", null, (_, _) => OpenFolder(AppSettings.DataFolder));
        logs.DropDownItems.Add("Open buffer folder", null, (_, _) => OpenFolder(Settings.BufferFolder));
        menu.Items.Add(logs);
        var ver = typeof(App).Assembly.GetName().Version;
        menu.Items.Add(new Forms.ToolStripMenuItem($"EsteefCap {ver?.Major}.{ver?.Minor}.{ver?.Build} by Esteef.Ai") { Enabled = false });
        _updateItem = new Forms.ToolStripMenuItem("Check for updates", null, async (_, _) => await UpdateClicked());
        menu.Items.Add(_updateItem);
        menu.Items.Add("Open the Boof Launcher", null, (_, _) => OpenUrl(BoofLauncherUrl));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit EsteefCap", null, (_, _) => Quit());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => OpenLibrary();
        _tray.BalloonTipClicked += async (_, _) => { if (_update != null) await UpdateClicked(); };
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"open {url}: {ex.Message}"); }
    }

    void UpdateStatus(string s)
    {
        if (_statusItem != null) _statusItem.Text = s;
        if (_tray != null) _tray.Text = ("EsteefCap - " + s).Length > 63 ? ("EsteefCap - " + s)[..63] : "EsteefCap - " + s;
        _settingsWindow?.ShowStatus(s);
    }

    static void OpenLogFile()
    {
        string path = Path.Combine(AppSettings.DataFolder, "log.txt");
        if (!File.Exists(path)) Log.Write("log opened from the tray");
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    /// <summary>Zips the log(s) and settings onto the Desktop, ready to attach to a bug report.</summary>
    void SaveLogsToDesktop()
    {
        try
        {
            Log.Write($"logs saved for sending; status: {_engine?.Status}");
            string zip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"EsteefCap-logs-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (var name in new[] { "log.txt", "log.old.txt", "settings.json" })
                {
                    string p = Path.Combine(AppSettings.DataFolder, name);
                    if (!File.Exists(p)) continue;
                    using var dst = z.CreateEntry(name).Open();
                    if (name == "settings.json")
                    {
                        // The Discord webhook is a secret (anyone with it can post to that channel): never send it.
                        var safe = Settings.Clone();
                        if (!string.IsNullOrEmpty(safe.DiscordWebhook)) safe.DiscordWebhook = "(set, removed from this zip)";
                        var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(safe, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                        dst.Write(bytes);
                        continue;
                    }
                    using var src = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    src.CopyTo(dst);
                }
            }
            _tray?.ShowBalloonTip(6000, "EsteefCap", $"Logs saved to your Desktop:\n{Path.GetFileName(zip)}", Forms.ToolTipIcon.Info);
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{zip}\"") { UseShellExecute = true });
        }
        catch (Exception e) { System.Windows.MessageBox.Show("Could not save the logs: " + e.Message, "EsteefCap"); }
    }

    void TogglePause()
    {
        if (_engine == null) return;
        _engine.Paused = !_engine.Paused;
        _pauseItem!.Text = _engine.Paused ? "Resume recording" : "Pause recording";
    }

    public static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    public void OpenLibrary()
    {
        if (_library != null) { _library.Activate(); return; }
        _library = new LibraryWindow(this);
        _library.Closed += (_, _) => _library = null;
        _library.Show();
    }

    void ApplyStartWithWindows()
    {
        try { if (WindowsStartup.IsOn() != Settings.StartWithWindows) WindowsStartup.Set(Settings.StartWithWindows); }
        catch (Exception e) { Log.Write($"start with Windows: {e.Message}"); }
    }

    async Task CheckUpdateAsync(bool userAsked)
    {
        if (!userAsked && !Settings.CheckForUpdates) return;
        try
        {
            var u = await Updater.CheckAsync();
            await Dispatcher.InvokeAsync(() =>
            {
                _update = u;
                if (u == null)
                {
                    if (_updateItem != null) _updateItem.Text = "Check for updates";
                    if (userAsked) _tray?.ShowBalloonTip(4000, "EsteefCap", "You have the newest version.", Forms.ToolTipIcon.Info);
                    return;
                }
                if (_updateItem != null) _updateItem.Text = $"Install update {u.Version.ToString(3)}…";
                Log.Write($"update: {u.Tag} available");
                _tray?.ShowBalloonTip(10000, $"EsteefCap {u.Version.ToString(3)} is available",
                    "Click here, or right-click the tray icon > Install update.", Forms.ToolTipIcon.Info);
            });
        }
        catch (Exception e)
        {
            Log.Write($"update check failed: {e.Message}");
            if (userAsked) await Dispatcher.InvokeAsync(() => _tray?.ShowBalloonTip(5000, "EsteefCap", "Could not check for updates: " + e.Message, Forms.ToolTipIcon.Warning));
        }
    }

    async Task UpdateClicked()
    {
        if (_update == null) { await CheckUpdateAsync(true); if (_update == null) return; }
        var u = _update;
        var ok = System.Windows.MessageBox.Show(
            $"Install EsteefCap {u.Version.ToString(3)} now?\n\nIt downloads {u.Bytes / 1e6:F0} MB, closes EsteefCap, replaces the files in\n{AppContext.BaseDirectory}\nand starts the new version. Your settings and clips are kept.\n\nWhat's new: {u.PageUrl}",
            "EsteefCap update", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (ok != MessageBoxResult.OK) return;
        try
        {
            _tray?.ShowBalloonTip(4000, "EsteefCap", $"Downloading {u.Version.ToString(3)}…", Forms.ToolTipIcon.Info);
            if (_updateItem != null) { _updateItem.Enabled = false; _updateItem.Text = "Downloading update…"; }
            var progress = new Progress<double>(p => { if (_updateItem != null) _updateItem.Text = $"Downloading update… {p:P0}"; });
            string files = await Updater.DownloadAsync(u, progress);
            Updater.InstallAndRestart(files);
            Quit();
        }
        catch (Exception e)
        {
            Log.Write($"update failed: {e}");
            if (_updateItem != null) { _updateItem.Enabled = true; _updateItem.Text = $"Install update {u.Version.ToString(3)}…"; }
            System.Windows.MessageBox.Show("The update didn't work: " + e.Message + "\n\nYou can download it from GitHub instead: " + u.PageUrl, "EsteefCap");
        }
    }

    public void OpenSettings()
    {
        if (_settingsWindow != null) { _settingsWindow.Activate(); return; }
        _settingsWindow = new SettingsWindow(this, Settings.Clone(), _engine?.Status ?? "");
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    void Quit()
    {
        _updateTimer?.Dispose();
        _hotkeys?.Dispose();
        _engine?.Dispose();
        _beacon?.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _engine?.Dispose(); } catch { }
        try { _beacon?.Dispose(); } catch { }
        base.OnExit(e);
    }

    /// <summary>Tray icon: a brass ring with a rewind mark on charcoal.</summary>
    Forms.ToolStripMenuItem? _recordItem;
    Icon? _idleIcon, _recIcon;

    void UpdateRecording(bool on)
    {
        if (_tray == null) return;
        _idleIcon ??= MakeIcon(); _recIcon ??= MakeIcon(recording: true);
        _tray.Icon = on ? _recIcon : _idleIcon;
        string key = string.IsNullOrWhiteSpace(Settings.RecordKey) ? "" : $" ({Settings.RecordKey})";
        if (_recordItem != null)
            _recordItem.Text = on ? $"Stop recording {_engine?.RecordingName}{key}" : $"Record the window in front{key}";
        if (on) UpdateStatus($"Recording {_engine?.RecordingName} until you press {Settings.RecordKey} again");
        else if (_engine != null) UpdateStatus(_engine.Status);
    }

    async void RecordFromMenu()
    {
        if (_engine == null) return;
        if (_engine.IsRecording) { _engine.RecordPressed(); return; }
        // The tray menu has focus now: give it a moment to close so the window in front is the one the player was using.
        await Task.Delay(400);
        _engine.RecordPressed();
    }

    public static Icon MakeIcon(bool recording = false)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(System.Drawing.Color.Transparent);
            using var bg = new SolidBrush(System.Drawing.Color.FromArgb(0x24, 0x26, 0x2A));
            using var ring = new System.Drawing.Pen(System.Drawing.Color.FromArgb(0xB0, 0x8D, 0x57), 3f);
            using var mark = new SolidBrush(System.Drawing.Color.FromArgb(0xE4, 0xDF, 0xD3));
            g.FillEllipse(bg, 1, 1, 30, 30);
            g.DrawEllipse(ring, 2.5f, 2.5f, 27, 27);
            g.FillPolygon(mark, new[] { new PointF(15, 9), new PointF(15, 23), new PointF(7, 16) });
            g.FillPolygon(mark, new[] { new PointF(24, 9), new PointF(24, 23), new PointF(16, 16) });
            if (recording)
            {
                using var dot = new SolidBrush(System.Drawing.Color.FromArgb(0xC2, 0x4A, 0x3A));
                using var edge = new System.Drawing.Pen(System.Drawing.Color.FromArgb(0x1B, 0x1C, 0x1F), 2f);
                g.FillEllipse(dot, 18, 18, 13, 13); g.DrawEllipse(edge, 18, 18, 13, 13);
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
