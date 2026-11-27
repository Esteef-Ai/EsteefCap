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
        var w = new SettingsWindow(app, s.Clone(), "Recording Sid Meier's Civilization VII (DX12)") { ShowActivated = false, Left = -4000, Top = 0 };
        w.Show();
        var tabs = (TabControl)((Grid)w.Content).Children[1];
        for (int i = 0; i < tabs.Items.Count; i++)
        {
            tabs.SelectedIndex = i;
            w.UpdateLayout();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Render);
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
        TapIncBox.Text = _s.TapIncrementSeconds.ToString();
        TapWindowBox.Text = _s.TapWindowMs.ToString();
        ExtendWindowBox.Text = _s.ExtendWindowSeconds.ToString();
        TapIncBox.TextChanged += (_, _) => UpdateTapExample();
        UpdateTapExample();
        foreach (var f in _s.FixedKeys) AddFixedRow(f.Key, f.Seconds);

        FollowRadio.IsChecked = _s.CaptureMode != "pinned";
        PinnedRadio.IsChecked = _s.CaptureMode == "pinned";
        AutoDetectCheck.IsChecked = _s.AutoDetectFullscreen;
        foreach (var g in _s.Games) GamesList.Items.Add(g);
        RefreshRunning();
        if (!string.IsNullOrWhiteSpace(_s.PinnedExe) && !PinnedCombo.Items.Contains(_s.PinnedExe)) PinnedCombo.Items.Insert(0, _s.PinnedExe);
        PinnedCombo.SelectedItem = _s.PinnedExe;
        foreach (var f in new[] { 30, 60, 120, 144 }) FpsCombo.Items.Add(f);
        FpsCombo.SelectedItem = _s.Fps;
        foreach (var e in new[] { "h264_nvenc", "hevc_nvenc", "av1_nvenc" }) EncoderCombo.Items.Add(e);
        EncoderCombo.SelectedItem = _s.Encoder;
        BitrateBox.Text = _s.BitrateMbps.ToString();
        BitrateBox.TextChanged += (_, _) => UpdateEstimate();

        GameTrackCheck.IsChecked = _s.GameTrack;
        VoiceTrackCheck.IsChecked = _s.VoiceTrack;
        VoiceAppBox.Text = _s.VoiceApp;
        MicTrackCheck.IsChecked = _s.MicTrack;
        MicCombo.Items.Add(DefaultMic);
        try
        {
            foreach (var d in new MMDeviceEnumerator().EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                MicCombo.Items.Add(d.FriendlyName);
        }
        catch { }
        MicCombo.SelectedItem = string.IsNullOrWhiteSpace(_s.MicName) ? DefaultMic
            : MicCombo.Items.Cast<string>().FirstOrDefault(n => n.Contains(_s.MicName, StringComparison.OrdinalIgnoreCase)) ?? DefaultMic;
        try
        {
            var auto = AudioTrack.FindMic("", out string why);
            string defOut = new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Console).FriendlyName;
            MicHint.Text = $"Automatic picks \"{auto?.FriendlyName ?? "no microphone"}\" ({why.Replace("automatic: ", "")}; your sound plays on \"{defOut}\"). If that isn't the mic you talk into, pick yours. EsteefCap warns you if the mic track stays silent.";
        }
        catch { }
        MixTrackCheck.IsChecked = _s.MixTrack;

        BufferMinutesBox.Text = (_s.BufferSeconds / 60.0).ToString("0.#", CultureInfo.InvariantCulture);
        BufferMinutesBox.TextChanged += (_, _) => UpdateEstimate();
        BufferFolderBox.Text = _s.BufferFolder;
        ClipFolderBox.Text = _s.ClipFolder;
        PerGameCheck.IsChecked = _s.PerGameFolders;
        UpdateEstimate();

        VolumeSlider.Value = _s.Volume;
        VolumeSlider.ValueChanged += (_, _) => { VolumeText.Text = $"{(int)VolumeSlider.Value}%"; Sounds.Volume = (int)VolumeSlider.Value; };
        VolumeText.Text = $"{_s.Volume}%";
        SpeakCheck.IsChecked = _s.SpeakLength;
    }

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

    void AddFixedRow(string key, int seconds)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        var kb = new TextBox { Width = 200 };
        SetupKeyBox(kb, key);
        var sb = new TextBox { Width = 70, Text = seconds.ToString(), Margin = new Thickness(10, 2, 6, 2) };
        var lbl = new TextBlock { Text = "seconds", Margin = new Thickness(0, 0, 14, 0) };
        var rm = new Button { Content = "Remove" };
        row.Children.Add(kb); row.Children.Add(sb); row.Children.Add(lbl); row.Children.Add(rm);
        var entry = (kb, sb, (FrameworkElement)row);
        rm.Click += (_, _) => { FixedPanel.Children.Remove(row); _fixedRows.Remove(entry); };
        _fixedRows.Add(entry);
        FixedPanel.Children.Add(row);
    }

    void AddFixed_Click(object sender, RoutedEventArgs e) => AddFixedRow("", 30);

    // ---------- games ----------
    void RefreshRunning()
    {
        RunningCombo.Items.Clear();
        var exes = Native.Windows().Where(w => w.Width >= 320 && w.Height >= 200 && w.Exe != "" && w.Exe != "EsteefCap.exe")
                                   .Select(w => w.Exe).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        foreach (var x in exes) RunningCombo.Items.Add(x);
        if (RunningCombo.Items.Count > 0) RunningCombo.SelectedIndex = 0;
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
        s.TapKey = TapKeyBox.Text; s.ExtendKey = ExtendKeyBox.Text;
        s.TapIncrementSeconds = Num(TapIncBox, "Each tap adds", 1, 600);
        s.TapWindowMs = Num(TapWindowBox, "Tap window", 150, 2000);
        s.ExtendWindowSeconds = Num(ExtendWindowBox, "Extend window", 5, 600);
        s.FixedKeys = _fixedRows.Where(r => r.key.Text != "")
                                .Select(r => new FixedKey { Key = r.key.Text, Seconds = Num(r.secs, "A fixed key's seconds", 1, 7200) }).ToList();
        var allKeys = new[] { s.TapKey, s.ExtendKey }.Concat(s.FixedKeys.Select(f => f.Key)).Where(k => k != "").ToList();
        foreach (var dup in allKeys.GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"{dup.Key} is used for more than one thing.");

        s.CaptureMode = PinnedRadio.IsChecked == true ? "pinned" : "follow";
        s.PinnedExe = PinnedCombo.SelectedItem as string ?? "";
        if (s.CaptureMode == "pinned" && s.PinnedExe == "") errors.Add("Pick the program to always record, or choose Follow.");
        s.AutoDetectFullscreen = AutoDetectCheck.IsChecked == true;
        s.Games = GamesList.Items.Cast<string>().ToList();
        s.Fps = FpsCombo.SelectedItem is int f ? f : 60;
        s.Encoder = EncoderCombo.SelectedItem as string ?? "h264_nvenc";
        s.BitrateMbps = Num(BitrateBox, "Quality", 2, 300);

        s.GameTrack = GameTrackCheck.IsChecked == true;
        s.VoiceTrack = VoiceTrackCheck.IsChecked == true;
        s.VoiceApp = VoiceAppBox.Text.Trim();
        s.MicTrack = MicTrackCheck.IsChecked == true;
        s.MicName = MicCombo.SelectedItem is string m && m != DefaultMic ? m : "";
        s.MixTrack = MixTrackCheck.IsChecked == true;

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

        if (errors.Count > 0) { FooterText.Text = string.Join(" ", errors); FooterText.Foreground = (System.Windows.Media.Brush)FindResource("Rust"); return; }
        _app.RestartEngine(s);
        Close();
    }
}
