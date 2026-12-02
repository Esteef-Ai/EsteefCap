using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NAudio.CoreAudioApi;

namespace EsteefCap;

public partial class SettingsWindow : Window
{
    const string DefaultMic = "(Automatic: the mic of the headset you hear sound on)";
    readonly App _app;
    readonly AppSettings _s;
    readonly List<(TextBox key, TextBox secs, FrameworkElement row)> _fixedRows = new();
    readonly List<(TextBox key, TextBox secs, FrameworkElement row)> _audioRows = new();
    readonly List<(string exe, TextBox fps, TextBox mbps, CheckBox never, FrameworkElement row)> _profileRows = new();

    public SettingsWindow(App app, AppSettings s, string status)
    {
        InitializeComponent();
        _app = app; _s = s;
        Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(App.MakeIcon().Handle, Int32Rect.Empty,
            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        ShowStatus(status);
        Load();
    }

    /// <summary>Renders every tab to PNG files (a visual check without a person at the screen).</summary>
    public static void RenderTabs(App app, AppSettings s, string folder)
    {
        Directory.CreateDirectory(folder);
        var w = new SettingsWindow(app, s.Clone(), "Recording Civilization VII") { ShowActivated = false, Left = -4000, Top = 0 };
        w.Show();
        var tabs = (TabControl)((Grid)w.Content).Children[1];
        double h0 = w.Height;
        for (int i = 0; i < tabs.Items.Count; i++)
        {
            tabs.SelectedIndex = i;
            w.Height = h0;
            w.UpdateLayout();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            // The whole tab, not just what fits: grow the window by what the tab would scroll.
            if (((TabItem)tabs.Items[i]).Content is ScrollViewer sv && sv.ScrollableHeight > 0)
            {
                w.Height = h0 + sv.ScrollableHeight + 4;
                w.UpdateLayout();
                w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            }
            var root = (FrameworkElement)w.Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var f = File.Create(Path.Combine(folder, $"tab{i}.png"));
            enc.Save(f);
        }
        w.Close();
    }

    public void ShowStatus(string s) => StatusText.Text = string.IsNullOrEmpty(s) ? "" : $"Now: {s}";

    // ---------- load ----------
    void Load()
    {
        if (_app.HotkeyProblems.Count > 0)
        {
            HotkeyProblemsText.Text = "These keys could not be set up:\n" + string.Join("\n", _app.HotkeyProblems);
            HotkeyProblemsText.Visibility = Visibility.Visible;
        }
        SetupKeyBox(TapKeyBox, _s.TapKey);
        SetupKeyBox(ExtendKeyBox, _s.ExtendKey);
        SetupKeyBox(BookmarkKeyBox, _s.BookmarkKey);
        SetupKeyBox(ShareKeyBox, _s.ShareKey);
        TapIncBox.Text = _s.TapIncrementSeconds.ToString();
        TapWindowBox.Text = _s.TapWindowMs.ToString();
        ExtendWindowBox.Text = _s.ExtendWindowSeconds.ToString();
        TapIncBox.TextChanged += (_, _) => UpdateTapExample();
        UpdateTapExample();
        foreach (var f in _s.FixedKeys) AddFixedRow(f.Key, f.Seconds);
        foreach (var f in _s.AudioKeys) AddKeyRow(AudioKeyPanel, _audioRows, f.Key, f.Seconds);
        (_s.AudioFormat == "mixed" ? AudioMixedRadio : AudioTracksRadio).IsChecked = true;
        SetupKeyBox(RecordKeyBox, _s.RecordKey);
        KeepAudioCheck.IsChecked = _s.KeepAudioWithoutGame;

        FollowRadio.IsChecked = _s.CaptureMode != "pinned";
        PinnedRadio.IsChecked = _s.CaptureMode == "pinned";
        AutoDetectCheck.IsChecked = _s.AutoDetectFullscreen;
        foreach (var g in _s.Games) GamesList.Items.Add(g);
        RefreshRunning();
        if (!string.IsNullOrWhiteSpace(_s.PinnedExe) && !PinnedCombo.Items.Contains(_s.PinnedExe)) PinnedCombo.Items.Insert(0, _s.PinnedExe);
        PinnedCombo.SelectedItem = _s.PinnedExe;
        foreach (var f in new[] { 30, 60, 120, 144 }) FpsCombo.Items.Add(f);
        FpsCombo.SelectedItem = _s.Fps;
        foreach (var e in Encoders.Choices) EncoderCombo.Items.Add(new ComboBoxItem { Content = Encoders.Describe(e), Tag = e });
        EncoderCombo.SelectedItem = EncoderCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _s.Encoder) ?? EncoderCombo.Items[0];
        if (_app.Engine != null)
            EncoderHint.Text = $"In use now: {Encoders.Describe(_app.Engine.Encoder)}. {(_s.Encoder == "auto" ? Encoders.AutoNote + " " : "")}40 Mbps suits 1440p60; about 25 for 1080p60 and 80 for 4K60.";
        else if (App.Demo)
            EncoderHint.Text = "In use now: NVIDIA H.265 (HEVC). H.265: about the same picture as H.264 in 30-40% less space. Copies for Discord and vertical clips are made in H.264 so they play everywhere. 40 Mbps suits 1440p60; about 25 for 1080p60 and 80 for 4K60.";
        foreach (var p in _s.GameProfiles) AddProfileRow(p.Exe, p.Fps, p.BitrateMbps, p.NeverRecord);
        BitrateBox.Text = _s.BitrateMbps.ToString();
        BitrateBox.TextChanged += (_, _) => UpdateEstimate();

        (_s.ClipAudio == "game" ? ClipGameRadio : ClipDiscordRadio).IsChecked = true;
        SetupPttBox(PttKeyBox, _s.PttKey);
        VoiceAppBox.Text = _s.VoiceApp;
        MicCombo.Items.Add(DefaultMic);
        try
        {
            foreach (var d in new MMDeviceEnumerator().EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                MicCombo.Items.Add(d.FriendlyName);
        }
        catch { }
        if (App.Demo) { MicCombo.Items.Clear(); MicCombo.Items.Add(DefaultMic); MicCombo.Items.Add("Headset Microphone"); MicCombo.Items.Add("USB Microphone"); }
        MicCombo.SelectedItem = string.IsNullOrWhiteSpace(_s.MicName) ? DefaultMic
            : MicCombo.Items.Cast<string>().FirstOrDefault(n => n.Contains(_s.MicName, StringComparison.OrdinalIgnoreCase)) ?? DefaultMic;
        try
        {
            var auto = AudioTrack.FindMic("", out string why);
            string defOut = new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Console).FriendlyName;
            MicHint.Text = $"Automatic picks \"{auto?.FriendlyName ?? "no microphone"}\" ({why.Replace("automatic: ", "")}; your sound plays on \"{defOut}\"). If that isn't the mic you talk into, pick yours. EsteefCap warns you if the mic track stays silent.";
        }
        catch { }
        if (App.Demo) MicHint.Text = "Automatic picks \"Headset Microphone\" (the mic on the headset your sound plays on). If that isn't the mic you talk into, pick yours. EsteefCap warns you if the mic track stays silent.";

        BufferMinutesBox.Text = (_s.BufferSeconds / 60.0).ToString("0.#", CultureInfo.InvariantCulture);
        BufferMinutesBox.TextChanged += (_, _) => UpdateEstimate();
        BufferFolderBox.Text = _s.BufferFolder;
        ClipFolderBox.Text = _s.ClipFolder;
        PerGameCheck.IsChecked = _s.PerGameFolders;
        UpdateEstimate();

        VoiceCheck.IsChecked = _s.VoiceCommands;
        WakeBox.Text = _s.WakeWord;
        VoiceSecsBox.Text = _s.VoiceClipSeconds.ToString();
        VoiceConfBox.Text = _s.VoiceConfidence.ToString();
        string? voiceWhy = VoiceListener.Unavailable();
        VoiceStatusText.Text = voiceWhy != null ? "Not available on this PC: " + voiceWhy
            : App.Demo ? "Now: listening for \"" + _s.WakeWord + ", …\""
            : _app.Engine != null && _s.VoiceCommands ? "Now: " + _app.Engine.VoiceStatus : "";
        WakeBox.TextChanged += (_, _) => UpdatePhrases();
        VoiceSecsBox.TextChanged += (_, _) => UpdatePhrases();
        UpdatePhrases();
        HighlightCheck.IsChecked = _s.HighlightSuggestions;
        (_s.LoudMode == "threshold" ? LoudThresholdRadio : LoudAutoRadio).IsChecked = true;
        ThresholdSlider.Value = Math.Clamp(_s.LoudThresholdDb, -60, 0);
        ThresholdSlider.ValueChanged += (_, _) => UpdateMeter();
        LoudThresholdRadio.Checked += (_, _) => UpdateMeter(); LoudAutoRadio.Checked += (_, _) => UpdateMeter();
        MeterArea.SizeChanged += (_, _) => UpdateMeter();
        MicCombo.SelectionChanged += (_, _) => StartMeter();
        StartMeter();
        Closed += (_, _) => { _meter?.Dispose(); _meter = null; };

        WebhookBox.Text = _s.DiscordWebhook;
        DiscordMBBox.Text = _s.DiscordMaxMB.ToString();
        DiscordMsgBox.Text = _s.DiscordMessage;
        DiscordNameBox.Text = _s.DiscordName;
        ClipMintBox.Text = _s.ClipMintPath;
        string found = App.Demo ? "" : ClipTools.FindClipMint(_s);
        ClipMintHint.Text = found != "" ? $"Found: {found}. \"Send to ClipMint\" in Clips opens it with your clip ready to drop in."
                                        : "ClipMint wasn't found on this PC. If you have it, point to ClipMint.exe here; otherwise the button stays hidden.";

        StartupCheck.IsChecked = _s.StartWithWindows;
        UpdatesCheck.IsChecked = _s.CheckForUpdates;
        var v = typeof(App).Assembly.GetName().Version;
        VersionText.Text = $"EsteefCap {v?.ToString(3)} by Esteef.Ai. Right-click the tray icon > Check for updates to look now.";

        VolumeSlider.Value = _s.Volume;
        VolumeSlider.ValueChanged += (_, _) => { VolumeText.Text = $"{(int)VolumeSlider.Value}%"; Sounds.Volume = (int)VolumeSlider.Value; };
        VolumeText.Text = $"{_s.Volume}%";
        SpeakCheck.IsChecked = _s.SpeakLength;
    }

    void UpdatePhrases()
    {
        string w = string.IsNullOrWhiteSpace(WakeBox.Text) ? "Cap" : WakeBox.Text.Trim();
        string secs = int.TryParse(VoiceSecsBox.Text, out int s) && s > 0 ? Sounds.Spoken(s) : "the set length";
        VoicePhrases.Text =
            $"\"{w}, clip that\"  saves {secs}\n" +
            $"\"{w}, clip one minute\"  (or fifteen / twenty / thirty / forty-five / ninety seconds, two / three / five / ten minutes; \"clip the last …\" works too)\n" +
            $"\"{w}, clip and share\"  saves {secs} and posts it to Discord\n" +
            $"\"{w}, extend that\"  makes the last clip longer\n" +
            $"\"{w}, mark that\" / \"{w}, bookmark\"  bookmarks the moment\n" +
            $"\"{w}, audio clip\"  saves your Discord voice chat, with you while push-to-talk was held (the Discord audio key's length; \"{w}, audio clip one minute\" works too)";
    }

    void AddProfileRow(string exe, int fps, int mbps, bool never)
    {
        if (_profileRows.Any(r => string.Equals(r.exe, exe, StringComparison.OrdinalIgnoreCase))) return;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        var name = new TextBlock { Text = exe, Width = 230, TextTrimming = TextTrimming.CharacterEllipsis };
        var f = new TextBox { Width = 50, Text = fps.ToString(), Margin = new Thickness(4, 2, 4, 2) };
        var m = new TextBox { Width = 50, Text = mbps.ToString(), Margin = new Thickness(10, 2, 4, 2) };
        var n = new CheckBox { Content = "Never record", IsChecked = never, Margin = new Thickness(14, 4, 14, 4) };
        var rm = new Button { Content = "Remove" };
        row.Children.Add(name); row.Children.Add(new TextBlock { Text = "FPS" }); row.Children.Add(f);
        row.Children.Add(new TextBlock { Text = "Mbps", Margin = new Thickness(6, 0, 0, 0) }); row.Children.Add(m); row.Children.Add(n); row.Children.Add(rm);
        var entry = (exe, f, m, n, (FrameworkElement)row);
        rm.Click += (_, _) => { ProfilePanel.Children.Remove(row); _profileRows.Remove(entry); };
        _profileRows.Add(entry);
        ProfilePanel.Children.Add(row);
    }

    void AddProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileExeCombo.SelectedItem is string x) AddProfileRow(x, 0, 0, false);
    }

    async void TestWebhook_Click(object sender, RoutedEventArgs e)
    {
        string url = WebhookBox.Text.Trim();
        if (!url.StartsWith("https://discord.com/api/webhooks/") && !url.StartsWith("https://discordapp.com/api/webhooks/"))
        { WebhookResult.Text = "That doesn't look like a Discord webhook URL."; return; }
        try
        {
            using var http = new System.Net.Http.HttpClient();
            var body = new System.Net.Http.StringContent(System.Text.Json.JsonSerializer.Serialize(ClipTools.DiscordPayload(new AppSettings { DiscordName = DiscordNameBox.Text }, "EsteefCap is connected. Clips will be posted here.")),
                                                         System.Text.Encoding.UTF8, "application/json");
            var r = await http.PostAsync(url, body);
            WebhookResult.Text = r.IsSuccessStatusCode ? "Sent. Check the channel." : $"Discord said {(int)r.StatusCode}.";
        }
        catch (Exception ex) { WebhookResult.Text = "Failed: " + ex.Message; }
    }

    void BrowseClipMint_Click(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "ClipMint|ClipMint*.exe|Programs|*.exe" };
        if (d.ShowDialog(this) == true) ClipMintBox.Text = d.FileName;
    }

    void TestMark_Click(object sender, RoutedEventArgs e) => Sounds.Mark();

    void UpdateTapExample()
    {
        if (int.TryParse(TapIncBox.Text, out int inc) && inc > 0)
            TapExample.Text = $"1 tap = {Sounds.Spoken(inc)}, 2 taps = {Sounds.Spoken(inc * 2)}, 3 taps = {Sounds.Spoken(inc * 3)}…";
    }

    void UpdateEstimate()
    {
        if (double.TryParse(BufferMinutesBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double min)
            && int.TryParse(BitrateBox.Text, out int mbps))
        {
            double gb = mbps / 8.0 * min * 60 / 1000;
            EstimateText.Text = $"Needs about {gb:0.0} GB of disk at {mbps} Mbps. Clips can be up to {Sounds.Spoken(min * 60)} long.";
        }
    }

    // ---------- key boxes ----------
    void SetupKeyBox(TextBox box, string value)
    {
        box.Text = value;
        box.IsReadOnly = true;
        box.IsReadOnlyCaretVisible = false;
        box.Cursor = Cursors.Hand;
        box.ToolTip = "Click, then press the keys. Backspace clears.";
        box.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.Back or Key.Delete) { box.Text = ""; return; }
            if (key == Key.Tab || key == Key.Escape) { Keyboard.ClearFocus(); return; }
            var text = HotkeyManager.Describe(key, Keyboard.Modifiers);
            if (text != null) box.Text = text;
        };
        // While a key box has focus, the real hotkeys are off, so pressing them here doesn't save a clip.
        box.GotKeyboardFocus += (_, _) => _app.SuspendHotkeys();
        box.LostKeyboardFocus += (_, _) => _app.ResumeHotkeys();
    }

    /// <summary>Like a hotkey box, but takes one key (no Ctrl+ combos needed) or a mouse button, and never registers anything:
    /// EsteefCap only watches whether it's held, so Discord keeps getting it.</summary>
    void SetupPttBox(TextBox box, string value)
    {
        SetupKeyBox(box, value);
        box.ToolTip = "Click, then press your Discord push-to-talk key or mouse button. Backspace clears.";
        box.PreviewMouseDown += (_, e) =>
        {
            if (!box.IsKeyboardFocused) return;          // the first click only selects the box
            string? b = e.ChangedButton switch
            {
                MouseButton.Middle => "Middle mouse", MouseButton.XButton1 => "Mouse 4", MouseButton.XButton2 => "Mouse 5", _ => null,
            };
            if (b != null) { box.Text = b; e.Handled = true; }
        };
    }

    // ---------- mic meter (Voice tab) ----------
    MicMonitor? _meter;
    double _meterDb = -90, _meterPeak = -90;
    DateTime _peakAt;

    void StartMeter()
    {
        _meter?.Dispose(); _meter = null;
        if (App.Demo) { _meterDb = -27; _meterPeak = -14; UpdateMeter(); return; }
        string name = MicCombo.SelectedItem is string m && m != DefaultMic ? m : "";
        var mon = new MicMonitor();
        mon.Level += (_, db) => Dispatcher.BeginInvoke(() =>
        {
            _meterDb = db;
            if (db > _meterPeak || DateTime.UtcNow - _peakAt > TimeSpan.FromSeconds(2)) { _meterPeak = db; _peakAt = DateTime.UtcNow; }
            UpdateMeter();
        });
        _meter = mon;
        _ = mon.StartAsync(name);
    }

    void UpdateMeter()
    {
        double w = MeterArea.ActualWidth;
        if (w <= 0) return;
        double X(double db) => Math.Clamp((db + 60) / 60, 0, 1) * w;
        MeterFill.Width = X(_meterDb);
        bool th = LoudThresholdRadio.IsChecked == true;
        MeterLine.Visibility = th ? Visibility.Visible : Visibility.Hidden;
        MeterLine.Margin = new Thickness(Math.Max(0, X(ThresholdSlider.Value) - 1), 0, 0, 0);
        MeterFill.Fill = (System.Windows.Media.Brush)FindResource(th && _meterDb >= ThresholdSlider.Value ? "Rust" : "BrassDim");
        ThresholdSlider.IsEnabled = th;
        ThresholdText.Text = $"Your mic now: {(_meterDb < -89 ? "silent" : $"{_meterDb:F0} dB")} (loudest lately {(_meterPeak < -89 ? "-" : $"{_meterPeak:F0} dB")})."
            + (th ? $" Line: {ThresholdSlider.Value:F0} dB. Talk and laugh as usual and set the line just above your normal talking, below a shout." : " Pick \"My threshold\" to set your own line.");
    }

    void AddFixedRow(string key, int seconds) => AddKeyRow(FixedPanel, _fixedRows, key, seconds);
    void AddAudioKey_Click(object sender, RoutedEventArgs e) => AddKeyRow(AudioKeyPanel, _audioRows, "", 60);

    void AddKeyRow(StackPanel panel, List<(TextBox key, TextBox secs, FrameworkElement row)> list, string key, int seconds)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        var kb = new TextBox { Width = 200 };
        SetupKeyBox(kb, key);
        var sb = new TextBox { Width = 70, Text = seconds.ToString(), Margin = new Thickness(10, 2, 6, 2) };
        var lbl = new TextBlock { Text = "seconds", Margin = new Thickness(0, 0, 14, 0) };
        var rm = new Button { Content = "Remove" };
        row.Children.Add(kb); row.Children.Add(sb); row.Children.Add(lbl); row.Children.Add(rm);
        var entry = (kb, sb, (FrameworkElement)row);
        rm.Click += (_, _) => { panel.Children.Remove(row); list.Remove(entry); };
        list.Add(entry);
        panel.Children.Add(row);
    }

    void AddFixed_Click(object sender, RoutedEventArgs e) => AddFixedRow("", 30);

    // ---------- games ----------
    void RefreshRunning()
    {
        RunningCombo.Items.Clear();
        var exes = Native.Windows().Where(w => w.Width >= 320 && w.Height >= 200 && w.Exe != "" && w.Exe != "EsteefCap.exe")
                                   .Select(w => w.Exe).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        if (App.Demo) exes = new List<string> { "Civ7_Win64_DX12_FinalRelease.exe", "Discord.exe", "explorer.exe" };
        foreach (var x in exes) RunningCombo.Items.Add(x);
        if (RunningCombo.Items.Count > 0) RunningCombo.SelectedIndex = 0;
        ProfileExeCombo.Items.Clear();
        foreach (var x in exes.Union(GamesList.Items.Cast<string>(), StringComparer.OrdinalIgnoreCase)) ProfileExeCombo.Items.Add(x);
        if (ProfileExeCombo.Items.Count > 0) ProfileExeCombo.SelectedIndex = 0;
        var pinned = PinnedCombo.SelectedItem as string;
        PinnedCombo.Items.Clear();
        foreach (var x in exes) PinnedCombo.Items.Add(x);
        if (!string.IsNullOrWhiteSpace(pinned)) { if (!PinnedCombo.Items.Contains(pinned)) PinnedCombo.Items.Insert(0, pinned); PinnedCombo.SelectedItem = pinned; }
    }
    void RefreshRunning_Click(object sender, RoutedEventArgs e) => RefreshRunning();
    void AddGame_Click(object sender, RoutedEventArgs e)
    {
        if (RunningCombo.SelectedItem is string x && !GamesList.Items.Cast<string>().Any(g => string.Equals(g, x, StringComparison.OrdinalIgnoreCase)))
            GamesList.Items.Add(x);
    }
    void RemoveGame_Click(object sender, RoutedEventArgs e) { if (GamesList.SelectedItem != null) GamesList.Items.Remove(GamesList.SelectedItem); }

    // ---------- folders ----------
    void BrowseBuffer_Click(object sender, RoutedEventArgs e) => Browse(BufferFolderBox);
    void BrowseClips_Click(object sender, RoutedEventArgs e) => Browse(ClipFolderBox);
    void Browse(TextBox box)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(box.Text) ? box.Text : "" };
        if (d.ShowDialog(this) == true) box.Text = d.FolderName;
    }
    void OpenClips_Click(object sender, RoutedEventArgs e) => App.OpenFolder(ClipFolderBox.Text);

    // ---------- sounds ----------
    void TestTick_Click(object sender, RoutedEventArgs e) => Sounds.Tick();
    void TestSaved_Click(object sender, RoutedEventArgs e) { Sounds.Speak = SpeakCheck.IsChecked == true; Sounds.SavedWithLength(45); }
    void TestMaxed_Click(object sender, RoutedEventArgs e) => Sounds.Maxed();
    void TestError_Click(object sender, RoutedEventArgs e) => Sounds.Error();

    // ---------- save ----------
    void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    void Save_Click(object sender, RoutedEventArgs e)
    {
        var errors = new List<string>();
        int Num(TextBox b, string what, int min, int max)
        {
            if (int.TryParse(b.Text.Trim(), out int v) && v >= min && v <= max) return v;
            errors.Add($"{what} must be a number from {min} to {max}."); return min;
        }
        var s = _s.Clone();
        s.TapKey = TapKeyBox.Text; s.ExtendKey = ExtendKeyBox.Text; s.BookmarkKey = BookmarkKeyBox.Text; s.ShareKey = ShareKeyBox.Text;
        s.TapIncrementSeconds = Num(TapIncBox, "Each tap adds", 1, 600);
        s.TapWindowMs = Num(TapWindowBox, "Tap window", 150, 2000);
        s.ExtendWindowSeconds = Num(ExtendWindowBox, "Extend window", 5, 600);
        s.FixedKeys = _fixedRows.Where(r => r.key.Text != "")
                                .Select(r => new FixedKey { Key = r.key.Text, Seconds = Num(r.secs, "A fixed key's seconds", 1, 7200) }).ToList();
        s.AudioKeys = _audioRows.Where(r => r.key.Text != "")
                                .Select(r => new FixedKey { Key = r.key.Text, Seconds = Num(r.secs, "An audio key's seconds", 1, 7200) }).ToList();
        s.AudioFormat = AudioMixedRadio.IsChecked == true ? "mixed" : "tracks";
        s.RecordKey = RecordKeyBox.Text;
        s.KeepAudioWithoutGame = KeepAudioCheck.IsChecked == true;
        var allKeys = new[] { s.TapKey, s.ExtendKey, s.BookmarkKey, s.ShareKey, s.RecordKey, PttKeyBox.Text }.Concat(s.FixedKeys.Select(f => f.Key))
                      .Concat(s.AudioKeys.Select(f => f.Key)).Where(k => k != "").ToList();
        foreach (var dup in allKeys.GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"{dup.Key} is used for more than one thing.");

        s.CaptureMode = PinnedRadio.IsChecked == true ? "pinned" : "follow";
        s.PinnedExe = PinnedCombo.SelectedItem as string ?? "";
        if (s.CaptureMode == "pinned" && s.PinnedExe == "") errors.Add("Pick the program to always record, or choose Follow.");
        s.AutoDetectFullscreen = AutoDetectCheck.IsChecked == true;
        s.Games = GamesList.Items.Cast<string>().ToList();
        s.Fps = FpsCombo.SelectedItem is int f ? f : 60;
        s.Encoder = (EncoderCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
        s.GameProfiles = _profileRows.Select(r => new GameProfile
        {
            Exe = r.exe, Fps = r.fps.Text.Trim() == "" ? 0 : Num(r.fps, $"{r.exe} FPS", 0, 240),
            BitrateMbps = r.mbps.Text.Trim() == "" ? 0 : Num(r.mbps, $"{r.exe} Mbps", 0, 300), NeverRecord = r.never.IsChecked == true,
        }).ToList();
        s.BitrateMbps = Num(BitrateBox, "Quality", 2, 300);

        s.GameTrack = true;
        s.ClipAudio = ClipGameRadio.IsChecked == true ? "game" : "game+discord";
        s.VoiceTrack = true;
        s.PttKey = PttKeyBox.Text;
        if (s.PttKey != "" && PushToTalk.Parse(s.PttKey) == null) errors.Add($"\"{s.PttKey}\" is not a push-to-talk key.");
        s.VoiceApp = VoiceAppBox.Text.Trim();
        s.MicName = MicCombo.SelectedItem is string m && m != DefaultMic ? m : "";
        s.MixTrack = false;

        if (double.TryParse(BufferMinutesBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double min) && min >= 0.5 && min <= 120)
            s.BufferSeconds = (int)Math.Round(min * 60);
        else errors.Add("Buffer length must be from 0.5 to 120 minutes.");
        s.BufferFolder = BufferFolderBox.Text.Trim();
        s.ClipFolder = ClipFolderBox.Text.Trim();
        if (s.BufferFolder == "" || s.ClipFolder == "") errors.Add("Both folders are needed.");
        if (string.Equals(Path.GetFullPath(s.BufferFolder == "" ? "." : s.BufferFolder), Path.GetFullPath(s.ClipFolder == "" ? "." : s.ClipFolder), StringComparison.OrdinalIgnoreCase))
            errors.Add("The buffer folder and the clips folder must be different (the buffer folder is emptied on start).");
        s.PerGameFolders = PerGameCheck.IsChecked == true;
        s.Volume = (int)VolumeSlider.Value;
        s.SpeakLength = SpeakCheck.IsChecked == true;

        s.VoiceCommands = VoiceCheck.IsChecked == true;
        s.WakeWord = WakeBox.Text.Trim();
        if (s.VoiceCommands && (s.WakeWord == "" || s.WakeWord.Any(c => !char.IsLetter(c) && c != ' ' && c != '\'')))
            errors.Add("The wake word must be one or two plain words.");
        s.VoiceClipSeconds = Num(VoiceSecsBox, "\"Clip that\" length", 5, 600);
        s.VoiceConfidence = Num(VoiceConfBox, "How sure", 30, 99);
        s.HighlightSuggestions = HighlightCheck.IsChecked == true;
        s.LoudMode = LoudThresholdRadio.IsChecked == true ? "threshold" : "auto";
        s.LoudThresholdDb = (int)Math.Round(ThresholdSlider.Value);

        s.DiscordWebhook = WebhookBox.Text.Trim();
        if (s.DiscordWebhook != "" && !s.DiscordWebhook.StartsWith("https://")) errors.Add("The Discord webhook must start with https://");
        s.DiscordMaxMB = Num(DiscordMBBox, "Upload limit", 1, 500);
        s.DiscordMessage = DiscordMsgBox.Text;
        s.DiscordName = DiscordNameBox.Text.Trim();
        if (s.DiscordName != "" && ClipTools.DiscordUserName(s.DiscordName) == "") errors.Add("Discord doesn't allow \"Discord\" or \"Clyde\" in a post's name.");
        s.ClipMintPath = ClipMintBox.Text.Trim();
        s.StartWithWindows = StartupCheck.IsChecked == true;
        s.CheckForUpdates = UpdatesCheck.IsChecked == true;

        if (errors.Count > 0) { FooterText.Text = string.Join(" ", errors); FooterText.Foreground = (System.Windows.Media.Brush)FindResource("Rust"); return; }
        _app.RestartEngine(s);
        // Stay open: the user closes the window when they're done.
        HotkeyProblemsText.Text = "These keys could not be set up:\n" + string.Join("\n", _app.HotkeyProblems);
        HotkeyProblemsText.Visibility = _app.HotkeyProblems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowStatus(_app.Engine?.Status ?? "");
        FooterText.Text = $"Saved at {DateTime.Now:t}. Recording restarted.";
        FooterText.Foreground = (System.Windows.Media.Brush)FindResource("Brass");
    }
}
