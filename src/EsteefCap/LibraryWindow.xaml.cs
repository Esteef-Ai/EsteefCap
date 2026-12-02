using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EsteefCap;

public sealed class ClipRow
{
    public string Path { get; init; } = "";
    public string Game { get; init; } = "";
    public string When { get; init; } = "";
    public string Facts { get; set; } = "";
    public ImageSource? Thumb { get; set; }
    public bool IsAudio => ClipTools.IsAudioFile(Path);
    public string Glyph => IsAudio ? "\u266A" : "";
}

/// <summary>The clip library: moments to save, saved clips with thumbnails, a player, trim, rename, copy, delete, share.</summary>
public partial class LibraryWindow : Window
{
    readonly App _app;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    ClipRow? _sel;
    double _in = -1, _out = -1;
    bool _playing, _seeking;

    Engine? E => _app.Engine;
    AppSettings S => _app.Settings;
    string Ffmpeg => E?.Ffmpeg ?? Engine.ResolveFfmpeg(S);
    string Enc => E?.Encoder ?? "h264_nvenc";

    public LibraryWindow(App app)
    {
        InitializeComponent();
        _app = app;
        Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(App.MakeIcon().Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        ExportHow.Items.Add("mixed into one track"); ExportHow.Items.Add("as separate tracks");
        ExportHow.SelectedIndex = 0;
        foreach (var w in new[] { "Center", "Left", "Right" }) VerticalWhere.Items.Add(w);
        VerticalWhere.SelectedIndex = 0;
        _tick.Tick += (_, _) => UpdateTime();
        _tick.Start();
        if (E != null) E.Moments.Changed += OnMomentsChanged;
        _previewTimer.Tick += async (_, _) => { _previewTimer.Stop(); await LoadPreviewAsync(); };
        Closed += (_, _) => { _tick.Stop(); Player.Close(); CleanPreviews(); if (E != null) E.Moments.Changed -= OnMomentsChanged; };
        RefreshShareButtons();
        LoadMoments();
        _ = LoadClipsAsync();
    }

    void OnMomentsChanged() => Dispatcher.BeginInvoke(LoadMoments);

    void RefreshShareButtons()
    {
        bool hook = !string.IsNullOrWhiteSpace(S.DiscordWebhook);
        DiscordButton.IsEnabled = hook;
        string cm = ClipTools.FindClipMint(S);
        ClipMintButton.Visibility = cm == "" ? Visibility.Collapsed : Visibility.Visible;
        ShareHint.Text = (hook ? $"Discord: posts to your webhook, shrunk to fit {S.DiscordMaxMB} MB, the ticked tracks mixed into one{(ClipTools.DiscordUserName(S.DiscordName) is var dn && dn != "" ? $", posted as {dn}" : "")}. "
                               : "Discord: paste a channel webhook in Settings > Sharing to turn this on. ")
                       + "Vertical: a 1080x1920 copy of the left, middle or right of the picture, the ticked tracks mixed."
                       + (cm == "" ? "" : " ClipMint: opens ClipMint with the clip ready to drop in.");
    }

    // ---------------- moments ----------------
    void LoadMoments()
    {
        MomentsPanel.Children.Clear();
        var list = E?.Moments.Live(E.OldestBuffered) ?? new List<Moment>();
        if (App.Demo) list = new List<Moment>
        {
            new(1, Clock.Now - 42, DateTime.Now, "Civilization VII", "bookmark", "Bookmark"),
            new(2, Clock.Now - 260, DateTime.Now, "Civilization VII", "loud", "Loud moment in voice chat"),
            new(3, Clock.Now - 610, DateTime.Now, "Civilization VII", "bookmark", "Voice bookmark"),
        };
        if (list.Count == 0)
        {
            MomentsPanel.Children.Add(new TextBlock { Text = E == null ? "Recording is off." : "No moments yet.", Foreground = (Brush)FindResource("Muted") });
            return;
        }
        foreach (var m in list)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var dismiss = new Button { Content = "×", Padding = new Thickness(8, 2, 8, 2), ToolTip = "Dismiss" };
            dismiss.Click += (_, _) => E?.Moments.Remove(m.Id);
            DockPanel.SetDock(dismiss, Dock.Right);
            row.Children.Add(dismiss);
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (int s in new[] { 15, 30, 60 })
            {
                var b = new Button { Content = $"{s} s", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0), ToolTip = $"Save the {s} seconds before this moment, plus 5 seconds after" };
                b.Click += async (_, _) => await SaveMoment(m, s);
                btns.Children.Add(b);
            }
            DockPanel.SetDock(btns, Dock.Right);
            row.Children.Add(btns);
            double ago = Math.Max(0, Clock.Now - m.Time);
            row.Children.Add(new TextBlock
            {
                Text = $"{(m.Kind == "loud" ? "★ " : "⚑ ")}{m.Note}\n{m.Game} · {FormatAgo(ago)}",
                Foreground = m.Kind == "loud" ? (Brush)FindResource("Brass") : (Brush)FindResource("Ink"),
                FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            MomentsPanel.Children.Add(row);
        }
    }

    static string FormatAgo(double s) => s < 60 ? $"{s:F0} s ago" : $"{s / 60:F0} min ago";

    async Task SaveMoment(Moment m, int secs)
    {
        if (E == null) return;
        Status("Saving the moment…");
        var r = await E.SaveMomentAsync(m, secs);
        if (r.Ok) { Status($"Saved {System.IO.Path.GetFileName(r.Path)}"); await LoadClipsAsync(r.Path); }
        else Status("Could not save: " + r.Message);
    }

    // ---------------- clip list ----------------
    void Refresh_Click(object sender, RoutedEventArgs e) { LoadMoments(); _ = LoadClipsAsync(); }

    async Task LoadClipsAsync(string? select = null)
    {
        var files = Directory.Exists(S.ClipFolder)
            ? Directory.EnumerateFiles(S.ClipFolder, "*.*", SearchOption.AllDirectories)
                       .Where(f => f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || ClipTools.IsAudioFile(f)).Select(f => new FileInfo(f))
                       .OrderByDescending(f => f.LastWriteTime).Take(300).ToList()
            : new List<FileInfo>();
        var rows = files.Select(f => new ClipRow
        {
            Path = f.FullName,
            Game = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(f.FullName)!) is var d && !string.Equals(d, System.IO.Path.GetFileName(S.ClipFolder.TrimEnd('\\')), StringComparison.OrdinalIgnoreCase)
                   ? d! : System.IO.Path.GetFileNameWithoutExtension(f.Name),
            When = $"{f.LastWriteTime:ddd d MMM, HH:mm} · {System.IO.Path.GetFileNameWithoutExtension(f.Name).Split('_').Where(p => p != "audio").Last()}",
            Facts = $"{(f.Length < 1e6 ? $"{f.Length / 1e3:F0} KB" : $"{f.Length / 1e6:F0} MB")}{(ClipTools.IsAudioFile(f.Name) ? " · sound only" : "")}{(f.Name.Contains("_vertical") ? " · vertical" : f.Name.Contains("_trim") ? " · trimmed" : "")}",
        }).ToList();
        ClipList.ItemsSource = rows;
        if (select != null) ClipList.SelectedItem = rows.FirstOrDefault(r => string.Equals(r.Path, select, StringComparison.OrdinalIgnoreCase));
        // Thumbnails in the background (first time per file takes a moment; then cached).
        string ff = Ffmpeg;
        foreach (var r in rows.Where(x => !x.IsAudio))
        {
            string jpg = await Task.Run(() => ClipTools.Thumbnail(ff, r.Path));
            if (jpg == "") continue;
            var bmp = new BitmapImage();
            bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.UriSource = new Uri(jpg); bmp.DecodePixelWidth = 256; bmp.EndInit(); bmp.Freeze();
            r.Thumb = bmp;
            ClipList.Items.Refresh();
            if (_sel != null && ClipList.SelectedItem == null) ClipList.SelectedItem = rows.FirstOrDefault(x => x.Path == _sel.Path);
        }
    }

    void ClipList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ClipList.SelectedItem is not ClipRow r || r == _sel) return;
        _sel = r; _in = -1; _out = -1; UpdateTrim();
        TitleText.Text = System.IO.Path.GetFileName(r.Path);
        NameBox.Text = System.IO.Path.GetFileNameWithoutExtension(r.Path);
        Tools.IsEnabled = true;
        // Sound-only files: no picture tools.
        var vis = r.IsAudio ? Visibility.Collapsed : Visibility.Visible;
        ExportPanel.Visibility = vis; SharePanel.Visibility = vis; ShareHead.Visibility = vis; ShareHint.Visibility = vis;
        ExportPanel.Visibility = Visibility.Visible;
        AudioGlyph.Visibility = r.IsAudio ? Visibility.Visible : Visibility.Collapsed;
        Player.Stop(); _playing = false; PlayButton.Content = "Play";
        Player.Source = new Uri(r.Path); _playing_src = r.Path;
        Player.Play(); Player.Pause();            // load the first frame
        Status("");
        _ = BuildTracksAsync(r);
    }

    // ---------------- tracks ----------------
    readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    CheckBox? _videoBox;
    readonly List<CheckBox> _audioBoxes = new();
    ClipInfo? _info;
    string _playing_src = "";

    bool VideoOn => _videoBox?.IsChecked != false && _info is { Width: > 0 };
    List<int> AudioOn => _audioBoxes.Select((b, i) => (b, i)).Where(x => x.b.IsChecked == true).Select(x => x.i).ToList();

    async Task BuildTracksAsync(ClipRow r)
    {
        TracksPanel.Children.Clear(); _audioBoxes.Clear(); _videoBox = null; _info = null;
        string ff = Ffmpeg;
        var info = await Task.Run(() => ClipTools.Probe(ff, r.Path));
        if (_sel != r) return;
        _info = info;
        CheckBox Box(string text)
        {
            var b = new CheckBox { Content = text, IsChecked = true, Margin = new Thickness(0, 2, 16, 2) };
            b.Click += (_, _) => { _previewTimer.Stop(); _previewTimer.Start(); };
            TracksPanel.Children.Add(b);
            return b;
        }
        if (info.Width > 0) _videoBox = Box("Picture");
        for (int i = 0; i < info.AudioTracks; i++) _audioBoxes.Add(Box(i < info.TrackNames.Count ? info.TrackNames[i] : $"Track {i + 1}"));
        if (info.AudioTracks == 0) TracksPanel.Children.Add(new TextBlock { Text = "No sound in this clip.", Foreground = (Brush)FindResource("Muted") });
        // Windows' player only plays the first sound track: with more than one, play a copy with them mixed.
        if (info.AudioTracks > 1) await LoadPreviewAsync();
    }

    async Task LoadPreviewAsync()
    {
        if (_sel == null || _info == null) return;
        var sel = _sel; bool video = VideoOn; var audio = AudioOn;
        bool asIs = video == (_info.Width > 0) && audio.Count == _info.AudioTracks && _info.AudioTracks <= 1;
        string src = sel.Path;
        if (!asIs)
        {
            if (!video && audio.Count == 0) { Status("Nothing to play: tick the picture or a sound track."); return; }
            Status("Preparing playback with the ticked tracks…");
            string ff = Ffmpeg;
            var (ok, path, msg) = await Task.Run(() => ClipTools.Preview(ff, sel.Path, video, audio));
            if (_sel != sel) return;
            if (!ok) { Status("Could not prepare playback: " + msg); return; }
            src = path; Status("");
        }
        if (src == _playing_src) return;
        var pos = Player.Position; bool wasPlaying = _playing;
        Player.Stop();
        Player.Source = new Uri(src); _playing_src = src;
        AudioGlyph.Visibility = video ? Visibility.Collapsed : Visibility.Visible;
        Player.Play(); Player.Position = pos;
        if (!wasPlaying) Player.Pause();
    }

    static void CleanPreviews()
    {
        try
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "EsteefCap", "preview");
            if (Directory.Exists(dir)) foreach (var f in Directory.EnumerateFiles(dir)) { try { File.Delete(f); } catch { } }
        }
        catch { }
    }

    // ---------------- player ----------------
    void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        Seek.Maximum = Player.NaturalDuration.HasTimeSpan ? Player.NaturalDuration.TimeSpan.TotalSeconds : 1;
        UpdateTime();
    }
    void Player_MediaEnded(object sender, RoutedEventArgs e) { _playing = false; PlayButton.Content = "Play"; Player.Pause(); }
    void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_sel == null) return;
        if (_playing) { Player.Pause(); PlayButton.Content = "Play"; } else { Player.Play(); PlayButton.Content = "Pause"; }
        _playing = !_playing;
    }
    void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_seeking) return;
        Player.Position = TimeSpan.FromSeconds(Seek.Value);
    }
    void UpdateTime()
    {
        if (_sel == null) return;
        _seeking = true; Seek.Value = Player.Position.TotalSeconds; _seeking = false;
        TimeText.Text = $"{Player.Position:m\\:ss\\.f} / {TimeSpan.FromSeconds(Seek.Maximum):m\\:ss}";
    }

    // ---------------- tools ----------------
    void SetIn_Click(object sender, RoutedEventArgs e) { _in = Player.Position.TotalSeconds; if (_out >= 0 && _out <= _in) _out = -1; UpdateTrim(); }
    void SetOut_Click(object sender, RoutedEventArgs e) { _out = Player.Position.TotalSeconds; if (_in >= 0 && _in >= _out) _in = -1; UpdateTrim(); }
    void UpdateTrim() => TrimText.Text = $"{(_in < 0 ? "start" : $"{_in:F1} s")} → {(_out < 0 ? "end" : $"{_out:F1} s")}";

    async void Trim_Click(object sender, RoutedEventArgs e)
    {
        if (_sel == null) return;
        double from = Math.Max(0, _in), to = _out < 0 ? Seek.Maximum : _out;
        if (to - from < 1) { Status("Pick a start and an end at least a second apart."); return; }
        Status("Trimming…");
        string ff = Ffmpeg, src = _sel.Path;
        var (ok, path, msg) = await Task.Run(() => ClipTools.Trim(ff, src, from, to));
        if (ok) { Status($"Saved {System.IO.Path.GetFileName(path)}"); await LoadClipsAsync(path); } else Status("Trim failed: " + msg);
    }

    void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_sel == null) return;
        string name = NameBox.Text.Trim();
        foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        if (name == "") return;
        string dest = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_sel.Path)!, name + System.IO.Path.GetExtension(_sel.Path));
        if (File.Exists(dest)) { Status("A clip with that name already exists."); return; }
        Player.Close(); Player.Source = null; _playing_src = "";
        try { File.Move(_sel.Path, dest); _sel = null; Status("Renamed."); _ = LoadClipsAsync(dest); }
        catch (Exception ex) { Status("Could not rename: " + ex.Message); }
    }

    void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_sel == null) return;
        ClipTools.CopyToClipboard(_sel.Path);
        Status("Copied. Paste it into Discord, a chat or a folder with Ctrl+V.");
    }

    void Show_Click(object sender, RoutedEventArgs e)
    {
        if (_sel != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{_sel.Path}\"") { UseShellExecute = true });
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_sel == null) return;
        string p = _sel.Path;
        Player.Close(); Player.Source = null; _playing_src = ""; _sel = null; Tools.IsEnabled = false; TitleText.Text = "Pick a clip";
        if (ClipTools.ToRecycleBin(p)) Status($"Moved {System.IO.Path.GetFileName(p)} to the Recycle Bin.");
        else Status("Could not delete it (is it open somewhere?).");
        _ = LoadClipsAsync();
    }

    async void ExportAudio_Click(object sender, RoutedEventArgs e)
    {
        if (_sel == null) return;
        bool mixed = ExportHow.SelectedIndex == 0, video = VideoOn;
        var audio = AudioOn;
        Status("Exporting the ticked tracks…");
        string ff = Ffmpeg, src = _sel.Path;
        var (ok, path, msg) = await Task.Run(() => ClipTools.ExportParts(ff, src, video, audio, mixed));
        if (ok) { Status($"Saved {System.IO.Path.GetFileName(path)}"); await LoadClipsAsync(path); } else Status("Export failed: " + msg);
    }

    async void Vertical_Click(object sender, RoutedEventArgs e)
    {
        if (_sel == null) return;
        string where = ((string)VerticalWhere.SelectedItem).ToLowerInvariant();
        Status("Making a vertical copy… (this re-encodes, it takes a little while)");
        string ff = Ffmpeg, enc = Enc, src = _sel.Path;
        var audio = AudioOn;
        var (ok, path, msg) = await Task.Run(() => ClipTools.MakeVertical(ff, enc, src, where, audio));
        if (ok) { Status($"Saved {System.IO.Path.GetFileName(path)}"); await LoadClipsAsync(path); } else Status("Vertical failed: " + msg);
    }

    void ClipMint_Click(object sender, RoutedEventArgs e)
    {
        if (_sel == null) return;
        string cm = ClipTools.FindClipMint(S);
        if (cm == "") { Status("ClipMint wasn't found. Set its location in Settings > Sharing."); return; }
        Player.Pause(); _playing = false; PlayButton.Content = "Play";
        Status(ClipTools.SendToClipMint(cm, _sel.Path));
    }

    async void Discord_Click(object sender, RoutedEventArgs e)
    {
        if (_sel == null || E == null) return;
        DiscordButton.IsEnabled = false;
        Status("Sharing to Discord… (making a copy that fits, then uploading)");
        var info = await Task.Run(() => ClipTools.Probe(Ffmpeg, _sel.Path));
        var (ok, msg) = await E.ShareAsync(_sel.Path, _sel.Game, info.Seconds, AudioOn);
        Status(ok ? "Posted to Discord." : "Discord share failed: " + msg);
        DiscordButton.IsEnabled = true;
    }

    void Status(string s) => StatusText.Text = s;

    static void Snap(LibraryWindow w, string png)
    {
        w.UpdateLayout();
        var root = (FrameworkElement)w.Content;
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(png);
        enc.Save(f);
    }

    /// <summary>Renders the window to a PNG after the clip list and thumbnails load (a visual check without a person).</summary>
    public static async Task RenderAsync(App app, string png)
    {
        var w = new LibraryWindow(app) { ShowActivated = false, Left = -4000, Top = 0 };
        w.Show();
        await Task.Delay(6000);
        if (w.ClipList.Items.Count > 0) w.ClipList.SelectedIndex = 0;
        // Demo: a game clip first (the picture tools), then a sound-only file as name_audio.png.
        var rows = w.ClipList.Items.Cast<ClipRow>().ToList();
        int video = rows.FindIndex(r => !r.IsAudio && !r.Path.Contains("_vertical") && !r.Path.Contains("_trim"));
        int audio = rows.FindIndex(r => r.IsAudio);
        if (App.Demo && video >= 0) w.ClipList.SelectedIndex = video;
        await Task.Delay(2500);
        Snap(w, png);
        if (App.Demo && audio >= 0)
        {
            w.ClipList.SelectedIndex = audio;
            await Task.Delay(2500);
            Snap(w, System.IO.Path.Combine(System.IO.Path.GetDirectoryName(png)!, System.IO.Path.GetFileNameWithoutExtension(png) + "_audio.png"));
        }
        w.Close();
        app.Shutdown();
    }
}
