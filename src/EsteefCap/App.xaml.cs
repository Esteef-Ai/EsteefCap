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
    public AppSettings Settings { get; private set; } = new();
    public List<string> HotkeyProblems { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args.ToList();
        int di = args.IndexOf("--data");
        if (di >= 0 && di + 1 < args.Count) AppSettings.DataFolder = args[di + 1];

        if (args.Contains("--selftest")) { _ = SelfTest.RunAsync(args); return; }
        int si = args.IndexOf("--screenshot");
        if (si >= 0 && si + 1 < args.Count) { Settings = AppSettings.Load(); SettingsWindow.RenderTabs(this, Settings, args[si + 1]); Shutdown(); return; }

        _single = new Mutex(true, "EsteefCap.SingleInstance", out bool first);
        if (!first)
        {
            System.Windows.MessageBox.Show("EsteefCap is already running. Look for its icon in the system tray.", "EsteefCap");
            Shutdown(); return;
        }

        Settings = AppSettings.Load();
        bool firstRun = !File.Exists(Path.Combine(AppSettings.DataFolder, "settings.json"));
        if (firstRun) Settings.Save();
        BuildTray();
        StartEngine();
        if (firstRun) OpenSettings();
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
        _engine.Start();
        RegisterHotkeys();
        Sounds.Started();
    }

    public void RestartEngine(AppSettings s)
    {
        _hotkeys?.Clear();
        _engine?.Dispose();
        Settings = s; Settings.Save();
        StartEngine();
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
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        menu.Items.Add("Open clips folder", null, (_, _) => OpenFolder(Settings.ClipFolder));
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
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit EsteefCap", null, (_, _) => Quit());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => OpenSettings();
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
                    using var src = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var dst = z.CreateEntry(name).Open();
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

    public void OpenSettings()
    {
        if (_settingsWindow != null) { _settingsWindow.Activate(); return; }
        _settingsWindow = new SettingsWindow(this, Settings.Clone(), _engine?.Status ?? "");
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    void Quit()
    {
        _hotkeys?.Dispose();
        _engine?.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _engine?.Dispose(); } catch { }
        base.OnExit(e);
    }

    /// <summary>Tray icon: a brass ring with a rewind mark on charcoal.</summary>
    public static Icon MakeIcon()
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
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
