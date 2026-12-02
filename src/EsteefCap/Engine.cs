using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EsteefCap;

/// <summary>
/// Runs the rolling buffer: one audio ffmpeg for the whole session (tracks can change source underneath),
/// one video ffmpeg per captured window (restarted when the game changes), chunks pruned past the buffer
/// length, and the save / tap / extend logic. Video and audio are separate so a still or minimized game
/// only pauses the picture, never the voice chat or mic.
/// </summary>
public sealed class Engine : IDisposable
{
    static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe", "EsteefCap.exe", "chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "brave.exe", "vlc.exe",
        "mpc-hc64.exe", "mpv.exe", "obs64.exe", "Discord.exe", "Spotify.exe", "steamwebhelper.exe", "steam.exe",
        "ApplicationFrameHost.exe", "TextInputHost.exe", "SearchHost.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe",
        "LockApp.exe", "Teams.exe", "ms-teams.exe", "Zoom.exe", "Photos.exe", "Video.UI.exe",
    };

    public AppSettings S { get; }
    readonly ChunkIndex _index = new();
    readonly ClipSaver _saver;
    readonly List<AudioTrack> _tracks = new();
    AudioTrack? _gameTrack, _voiceTrack, _micTrack;
    MicMonitor? _micMonitor;
    bool _micWarned, _audioStopLogged, _disposed;
    int _videoFailures;
    ChunkRecorder? _audioRec, _videoRec;
    WindowInfo? _target;
    int _session, _voicePid = -1;
    Timer? _tick;
    DateTime _lastVoiceCheck, _lastVideoStart, _lastDriftLog;
    bool _paused;
    string _ffmpeg = "ffmpeg", _encoder = "h264_nvenc";
    string? _lastGame;                       // the game of the most recent video, for clips saved after it closed
    VoiceListener? _voice;
    readonly List<LoudDetector> _detectors = new();
    public Moments Moments { get; } = new();
    public string Ffmpeg => _ffmpeg;
    public string Encoder => _encoder;
    public double OldestBuffered => _index.Oldest;
    public string VoiceStatus { get; private set; } = "off";

    public event Action<string>? StatusChanged;
    public event Action<ClipResult>? ClipFinished;
    /// <summary>Something the player should know about (shown as a tray notice): title, text.</summary>
    public event Action<string, string>? Notice;
    /// <summary>A Discord share finished: ok, message.</summary>
    public event Action<bool, string>? ShareFinished;
    public string Status { get; private set; } = "Starting";
    public string? CurrentGame => _target == null ? null : GameName(_target);
    public string GameForClip => CurrentGame ?? _lastGame ?? "Clip";

    public Engine(AppSettings s)
    {
        S = s;
        _saver = new ClipSaver(_index, () => _ffmpeg);
        Sounds.Volume = s.Volume; Sounds.Speak = s.SpeakLength;
    }

    public static string ResolveFfmpeg(AppSettings s)
    {
        if (!string.IsNullOrWhiteSpace(s.FfmpegPath) && File.Exists(s.FfmpegPath)) return s.FfmpegPath;
        var bundled = Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe");
        return File.Exists(bundled) ? bundled : "ffmpeg";
    }

    public void Start()
    {
        Clock.Reset();
        _ffmpeg = ResolveFfmpeg(S);
        Directory.CreateDirectory(S.BufferFolder);
        foreach (var f in Directory.EnumerateFiles(S.BufferFolder))
            if (f.EndsWith(".ts") || f.EndsWith(".csv")) { try { File.Delete(f); } catch { } }
        Log.Write($"engine start: EsteefCap {typeof(Engine).Assembly.GetName().Version}, buffer {S.BufferSeconds}s in {S.BufferFolder}, ffmpeg {_ffmpeg}");
        var ff = CheckFfmpeg(_ffmpeg);
        if (ff != null) { Log.Write("ffmpeg problem: " + ff); Notice?.Invoke("EsteefCap can't record", ff); }

        if (S.GameTrack) _tracks.Add(_gameTrack = new AudioTrack("game"));
        // The voice chat is always buffered (the Discord audio keys need it); ClipAudio decides whether game clips get it.
        if (!string.IsNullOrWhiteSpace(S.VoiceApp)) _tracks.Add(_voiceTrack = new AudioTrack("voice"));
        // Never an open mic: the mic is recorded only while the Discord push-to-talk key is held (what Discord sent).
        AudioTrack? mic = null;
        var ptt = PushToTalk.Parse(S.PttKey);
        if (ptt != null) _tracks.Add(_micTrack = mic = new AudioTrack("mic") { Gate = () => ptt.IsDown });
        foreach (var t in _tracks) t.Start();
        if (mic != null) _ = mic.SetMicAsync(S.MicName);
        Log.Write($"audio: clips hold {S.ClipAudio}; your mic {(ptt != null ? $"only while {S.PttKey} is held" : "never (no push-to-talk key)")}");
        if (_tracks.Count > 0)
            _audioRec = new ChunkRecorder(_ffmpeg, ChunkRecorder.AudioArgs(_tracks), "a", 0, S.BufferFolder, _index, "audio");

        _encoder = Encoders.Resolve(_ffmpeg, S.Encoder);
        Log.Write($"encoder: {_encoder} ({Encoders.Describe(_encoder)})");
        _saver.Hevc = Encoders.IsHevc(_encoder);
        if (_encoder == "libopenh264")
            Notice?.Invoke("EsteefCap: no hardware video encoder", "No NVIDIA, AMD or Intel encoder worked, so EsteefCap is using software encoding. It may lower your game's FPS; try 30 FPS and a lower quality in Settings > Capture.");

        // Highlight suggestions: loud reactions in Discord chat (auto) and on the open mic (auto, or over the player's
        // threshold). The mic is only listened to for its level here, never recorded: push-to-talk or not.
        if (S.HighlightSuggestions)
        {
            if (_voiceTrack != null)
            {
                var d = new LoudDetector(start => Moments.Add(start, GameForClip, "loud", "Loud moment in Discord chat"));
                _detectors.Add(d);
                _voiceTrack.Level += d.Feed;
            }
            _micMonitor = new MicMonitor();
            if (S.LoudMode == "threshold")
            {
                var th = new ThresholdDetector(S.LoudThresholdDb, start => Moments.Add(start, GameForClip, "loud", $"Loud moment on your mic (over {S.LoudThresholdDb} dB)"));
                _micMonitor.Level += th.Feed;
            }
            else
            {
                var d = new LoudDetector(start => Moments.Add(start, GameForClip, "loud", "Loud moment on your mic"));
                _detectors.Add(d);
                int half = 0;                                           // LoudDetector counts 100 ms steps; the monitor gives 50 ms
                _micMonitor.Level += (t, db) => { if (++half % 2 == 0) d.Feed(t, db); };
            }
            _ = _micMonitor.StartAsync(S.MicName);
        }

        if (S.VoiceCommands) _ = StartVoiceAsync();

        _tick = new Timer(_ => Tick(), null, 200, 1000);
    }

    async Task StartVoiceAsync()
    {
        string? why = VoiceListener.Unavailable();
        if (why != null) { VoiceStatus = "unavailable: " + why; Log.Write("voice: " + why); Notice?.Invoke("EsteefCap: voice commands are off", why); return; }
        try
        {
            _voice = new VoiceListener(S.WakeWord, S.VoiceClipSeconds, S.VoiceConfidence);
            _voice.Command += OnVoice;
            await _voice.StartMicAsync(S.MicName);
            VoiceStatus = $"listening on {_voice.MicLabel}";
        }
        catch (Exception e) { VoiceStatus = "failed: " + e.Message; Log.Write($"voice: could not start ({e})"); }
    }

    internal void OnVoice(VoiceCommand c)
    {
        if (_disposed) return;
        switch (c.Action)
        {
            case "clip": Sounds.Tick(); _ = SaveAsync(c.Start, c.Seconds); break;            // ends when you STARTED speaking
            case "share": Sounds.Tick(); _ = SaveAndShareAsync(c.Start, c.Seconds); break;
            case "audio":                                                            // Discord voice chat only
                Sounds.Tick();
                int secs = c.Seconds > 0 ? c.Seconds : S.AudioKeys.FirstOrDefault(k => k.Seconds > 0)?.Seconds ?? S.VoiceClipSeconds;
                _ = SaveAudioAsync(c.Start, secs);
                break;
            case "extend": ExtendPressed(); break;
            case "mark": AddBookmark(c.Start, "Voice bookmark"); break;
        }
    }

    public bool Paused
    {
        get => _paused;
        set { _paused = value; if (value) ClearTarget("Paused"); }
    }

    readonly object _tickGate = new();
    void Tick()
    {
        if (!Monitor.TryEnter(_tickGate)) return;
        try
        {
            double holdFrom; lock (_holds) holdFrom = _holds.Count > 0 ? _holds.Min() : double.PositiveInfinity;
            // Without a game, voice chat and mic are kept only as far back as the video (or 10 s) unless the player wants more.
            double audioKeep = S.KeepAudioWithoutGame ? double.NegativeInfinity
                             : _index.Oldest < double.PositiveInfinity ? _index.Oldest - 2 : Clock.Now - 10;
            _index.Prune(Clock.Now - S.BufferSeconds - 2, _saver.IsHeld, holdFrom, audioKeep);

            // A forward recording ends by itself when its window closes; a still window gets a repaint so frames keep coming.
            var rr = _rec;
            if (rr is { Rec: not null }) NudgeFor(rr);
            if (rr != null && ((rr.Rec != null && !rr.Rec.Running) || (rr.UsesBuffer && !Native.IsWindow(rr.Hwnd))))
            {
                lock (_recGate) if (_rec == rr) _rec = null; else rr = null;
                if (rr != null) { Log.Write("recording: the window closed; saving what was recorded"); _ = StopRecordingAsync(rr); }
            }

            // Field data: how far Windows' wall clock and the performance counter have drifted apart since start.
            if (DateTime.UtcNow - _lastDriftLog > TimeSpan.FromMinutes(10))
            {
                _lastDriftLog = DateTime.UtcNow;
                Log.Write($"clock: {Clock.Now / 3600:F2} h since start, wall clock minus performance counter {Clock.DriftMs:+0.0;-0.0;0.0} ms");
            }

            if (_voiceTrack != null && DateTime.UtcNow - _lastVoiceCheck > TimeSpan.FromSeconds(5))
            {
                _lastVoiceCheck = DateTime.UtcNow;
                int pid = Native.RootPidOf(S.VoiceApp);
                if (pid != _voicePid) { _voicePid = pid; _ = _voiceTrack.SetProcessAsync(pid, S.VoiceApp); }
            }

            if (_audioRec != null && !_audioRec.Running && !_audioStopLogged)
            {
                _audioStopLogged = true;
                Log.Write($"audio ffmpeg stopped ({_audioRec.LastErrors()}); clips will have no sound until EsteefCap restarts");
                Notice?.Invoke("EsteefCap: audio stopped", "Audio recording stopped. Clips will be silent until you restart EsteefCap. Please send the log (tray menu, Save logs to Desktop).");
            }

            // A mic that stays at digital silence is almost always the wrong device (e.g. an unused headset).
            if (_micTrack != null && !_micWarned && Clock.Now > 120 && _micTrack.Peak < 0.001f)
            {
                _micWarned = true;
                Log.Write($"mic track silent for 2 minutes ({_micTrack.SourceLabel})");
                Notice?.Invoke("EsteefCap: your mic track is silent",
                    $"Nothing has come from \"{_micTrack.SourceLabel}\" for 2 minutes. If you were talking, pick your mic in Settings > Audio.");
            }

            if (_paused) return;
            var want = PickTarget();
            if (_rec is { UsesBuffer: true } fr && _target != null && _target.Hwnd == fr.Hwnd) want = _target;   // stay on the recorded game
            if (want != null && (_target == null || want.Hwnd != _target.Hwnd)) { SwitchTo(want); return; }
            if (_target == null) { SetStatus("Waiting for a game"); return; }
            var now = Native.Describe(_target.Hwnd);
            if (now == null) { Log.Write($"game window closed ({_target.Exe}); video capture ended"); ClearTarget("Waiting for a game"); return; }
            bool resized = Math.Abs(now.Width - _target.Width) > 1 || Math.Abs(now.Height - _target.Height) > 1;
            bool died = _videoRec == null || !_videoRec.Running;
            if ((resized && now.Width > 0 && now.Height > 0) || (died && DateTime.UtcNow - _lastVideoStart > TimeSpan.FromSeconds(5)))
            {
                if (died)
                {
                    _videoFailures++;
                    Log.Write($"video stopped ({_videoRec?.LastErrors()}); restarting (failure {_videoFailures})");
                    if (_videoFailures == 3)
                        Notice?.Invoke("EsteefCap: video capture keeps failing",
                            "Recording this game keeps stopping. An NVIDIA GPU and ffmpeg 8 or newer are needed. Please send the log (tray menu, Save logs to Desktop).");
                }
                SwitchTo(now);
            }
        }
        catch (Exception e) { Log.Write($"tick: {e}"); }
        finally { Monitor.Exit(_tickGate); }
    }

    WindowInfo? PickTarget()
    {
        if (S.CaptureMode == "pinned")
            return string.IsNullOrWhiteSpace(S.PinnedExe) ? null
                : Native.Windows().Where(w => string.Equals(w.Exe, S.PinnedExe, StringComparison.OrdinalIgnoreCase))
                                  .OrderByDescending(w => w.Width * w.Height).FirstOrDefault();
        var fg = Native.Describe(Native.GetForegroundWindow());
        if (fg == null || fg.Width < 320 || fg.Height < 200 || NotGames.Contains(fg.Exe)) return null;
        if (Profile(fg.Exe)?.NeverRecord == true) return null;
        if (S.Games.Any(g => string.Equals(g, fg.Exe, StringComparison.OrdinalIgnoreCase))) return fg;
        if (S.AutoDetectFullscreen && Native.CoversMonitor(fg.Hwnd)) return fg;
        return null;
    }

    GameProfile? Profile(string exe) => S.GameProfiles.FirstOrDefault(p => string.Equals(p.Exe, exe, StringComparison.OrdinalIgnoreCase));

    void SwitchTo(WindowInfo w)
    {
        _videoRec?.Dispose();
        _session++;
        _target = w;
        _lastGame = GameName(w);
        _lastVideoStart = DateTime.UtcNow;
        var prof = Profile(w.Exe);
        int fps = prof?.Fps > 0 ? prof.Fps : S.Fps, mbps = prof?.BitrateMbps > 0 ? prof.BitrateMbps : S.BitrateMbps;
        _videoRec = new ChunkRecorder(_ffmpeg, ChunkRecorder.VideoArgs(S, w.Hwnd, _encoder, fps, mbps), "v", _session, S.BufferFolder, _index,
                                      $"video {w.Exe} {w.Width}x{w.Height} {_encoder} {fps}fps {mbps}Mbps");
        if (_gameTrack != null && _rec?.SoundTitle == null) _ = _gameTrack.SetProcessAsync(w.Pid, w.Exe);   // not while a recording has it
        SetStatus($"Recording {GameName(w)}");
    }

    void ClearTarget(string status)
    {
        _videoRec?.Dispose(); _videoRec = null; _target = null;
        if (_gameTrack != null && _rec?.SoundTitle == null) _ = _gameTrack.SetProcessAsync(0, "");
        SetStatus(status);
    }

    void SetStatus(string s)
    {
        if (s == Status) return;
        Status = s; Log.Write($"status: {s}");
        StatusChanged?.Invoke(s);
    }

    static string TrackTitle(string name) => name switch
    {
        "game" => "Game", "voice" => "Discord chat", "mic" => "You (push-to-talk)", "mix" => "Everything", _ => name,
    };

    public static string GameName(WindowInfo w)
    {
        string name = string.IsNullOrWhiteSpace(w.Title) ? Path.GetFileNameWithoutExtension(w.Exe) : w.Title;
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return name.Length > 60 ? name[..60].Trim() : name;
    }

    // ---------------- clips ----------------

    public sealed class LastClip { public string Path = ""; public double End, Seconds; public DateTime SavedAt; public string Game = ""; }
    LastClip? _last;

    string ClipPath(string game, double seconds)
    {
        string folder = S.PerGameFolders ? Path.Combine(S.ClipFolder, game) : S.ClipFolder;
        return Path.Combine(folder, $"{game}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{(int)Math.Round(seconds)}s.mp4");
    }

    /// <summary>Saves the last <paramref name="seconds"/> before <paramref name="end"/> (seconds on the shared clock).</summary>
    public async Task<ClipResult> SaveAsync(double end, double seconds, LastClip? replacing = null, string? name = null, ClipSaver? saver = null, bool forward = false,
                                            string? gameTrackTitle = null)
    {
        string game = name ?? replacing?.Game ?? GameForClip;
        if (!forward) seconds = Math.Min(seconds, S.BufferSeconds);   // a forward recording held its chunks: any length
        string path = ClipPath(game, seconds);
        // Game clips follow ClipAudio; a window / desktop recording (its own sound on track 1) keeps all audio.
        var names = TrackNames(gameTrackTitle);
        List<int>? streams = null;
        if (gameTrackTitle == null && S.ClipAudio == "game" && _gameTrack != null && _audioRec != null)
        {
            int g = _tracks.IndexOf(_gameTrack);
            streams = new List<int> { g }; names = new List<string> { names[g] };
        }
        var r = await (saver ?? _saver).SaveAsync(end, seconds, path, S.BufferFolder, names, streams);
        if (r.Ok)
        {
            // Name the file by what it holds (less than asked when the game just started or the buffer is shorter).
            int got = (int)Math.Round(r.Seconds), asked = (int)Math.Round(seconds);
            bool shortClip = got < asked - 1 && !forward;
            if (forward && got != asked)
            {
                string renamed = r.Path.Replace($"_{asked}s.mp4", $"_{got}s.mp4");
                try { File.Move(r.Path, renamed, true); r = r with { Path = renamed }; } catch { }
            }
            if (shortClip)
            {
                string renamed = r.Path.Replace($"_{asked}s.mp4", $"_{got}s.mp4");
                try { File.Move(r.Path, renamed, true); r = r with { Path = renamed }; } catch { }
                seconds = r.Seconds;
            }
            if (replacing != null && replacing.Path != r.Path) { try { File.Delete(replacing.Path); } catch { } }
            _last = new LastClip { Path = r.Path, End = end, Seconds = seconds, SavedAt = DateTime.UtcNow, Game = game };
            if (shortClip) Sounds.SavedShort(seconds); else Sounds.SavedWithLength(seconds);
            Log.Write($"saved {r.Path} ({r.Seconds:F1} s, asked {seconds} s)");
        }
        else { Sounds.Error(); Log.Write($"save failed: {r.Message}"); }
        ClipFinished?.Invoke(r);
        return r;
    }

    List<string> TrackNames(string? gameTitle = null) =>
        _audioRec != null ? _tracks.Select(t => t.Name == "game" && gameTitle != null ? gameTitle : TrackTitle(t.Name)).ToList() : new List<string>();

    // ---------------- audio only ----------------

    /// <summary>Discord audio key: the last N seconds of the Discord call: the voice chat track (friends, bots: whatever the
    /// voice chat app plays), mixed with your push-to-talk mic when a key is set. Never an open mic, never the game.</summary>
    public void AudioPressed(int seconds) { Sounds.Tick(); _ = SaveAudioAsync(Clock.Now, seconds); }

    public async Task<ClipResult> SaveAudioAsync(double end, double seconds)
    {
        seconds = Math.Min(seconds, S.BufferSeconds);
        int k = _voiceTrack == null || _audioRec == null ? -1 : _tracks.IndexOf(_voiceTrack);
        if (k < 0)
        {
            var no = new ClipResult(false, "", 0, "the voice chat track is off (Settings > Audio > Voice chat app)");
            Sounds.Error(); Log.Write($"audio save failed: {no.Message}"); ClipFinished?.Invoke(no); return no;
        }
        bool mp3 = S.AudioFormat == "mixed";                 // "mixed" = .mp3 (one track either way now)
        string app = Path.GetFileNameWithoutExtension(S.VoiceApp);
        string name = string.IsNullOrWhiteSpace(app) ? "Voice chat" : app;
        string folder = S.PerGameFolders ? Path.Combine(S.ClipFolder, name) : S.ClipFolder;
        int asked = (int)Math.Round(seconds);
        string ext = mp3 ? ".mp3" : ".m4a";
        string path = Path.Combine(folder, $"{name}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{asked}s_audio{ext}");
        var names = TrackNames();
        names[k] = $"{name} voice chat";
        var only = new List<int> { k };
        if (_micTrack != null) only.Add(_tracks.IndexOf(_micTrack));      // you, only while push-to-talk was held
        var r = await _saver.SaveAudioAsync(end, seconds, path, S.BufferFolder, names, mp3, only: only);
        bool mixed = mp3;
        if (r.Ok)
        {
            int got = (int)Math.Round(r.Seconds);
            if (got < asked - 1)
            {
                string renamed = r.Path.Replace($"_{asked}s_audio{ext}", $"_{got}s_audio{ext}");
                try { File.Move(r.Path, renamed, true); r = r with { Path = renamed }; } catch { }
                Sounds.SavedShort(r.Seconds);
            }
            else Sounds.SavedWithLength(r.Seconds);
            Log.Write($"saved audio {r.Path} ({r.Seconds:F1} s, asked {seconds} s, {(mixed ? "mixed" : "tracks")})");
        }
        else { Sounds.Error(); Log.Write($"audio save failed: {r.Message}"); }
        ClipFinished?.Invoke(r);
        return r;
    }

    // ---------------- forward recording (record key) ----------------

    /// <summary>One forward recording. A game EsteefCap is already buffering is kept in the buffer from the start
    /// (no second capture, no cursor); any other window gets its own capture (with the cursor) in a folder of its own.</summary>
    sealed class Recording
    {
        public double Start; public bool UsesBuffer; public IntPtr Hwnd; public string Name = "";
        public ChunkRecorder? Rec; public ChunkIndex? Index; public string Folder = "";
        public string? SoundTitle;          // the game track, when it follows the recorded window / desktop instead
    }
    Recording? _rec;
    readonly object _recGate = new();
    readonly List<double> _holds = new();
    public bool IsRecording => _rec != null;
    public string? RecordingName => _rec?.Name;
    /// <summary>A forward recording started (true) or stopped (false).</summary>
    public event Action<bool>? RecordingChanged;

    public void RecordPressed() => RecordToggle(null);

    /// <summary>Starts (or stops) a forward recording of <paramref name="hwnd"/>, or of the window in front when null.</summary>
    internal void RecordToggle(IntPtr? hwnd)
    {
        Recording? stop = null;
        lock (_recGate)
        {
            if (_rec != null) { stop = _rec; _rec = null; }
            else
            {
                try { _rec = StartRecording(hwnd ?? Native.GetForegroundWindow()); }
                catch (Exception e) { Log.Write($"recording: could not start ({e.Message})"); Sounds.Error(); return; }
            }
        }
        if (stop != null) _ = StopRecordingAsync(stop);
        else { Sounds.RecordStart(); RecordingChanged?.Invoke(true); }
    }

    Recording StartRecording(IntPtr fgH)
    {
        var fg = Native.Describe(fgH);
        double start = Clock.Now;
        var rec = new Recording { Start = start };
        if (fg != null && _target != null && fg.Hwnd == _target.Hwnd && _videoRec?.Running == true)
        {
            rec.UsesBuffer = true; rec.Hwnd = fg.Hwnd; rec.Name = GameName(fg);
            Log.Write($"recording: started on {fg.Exe} (the game in the buffer)");
        }
        else
        {
            bool desktop = fg == null || Native.IsDesktop(fgH) || fg.Width < 64 || fg.Height < 64;
            IntPtr mon = desktop ? Native.MonitorUnderCursor() : IntPtr.Zero;
            rec.Hwnd = desktop ? IntPtr.Zero : fg!.Hwnd;
            rec.Name = desktop ? "Desktop" : GameName(fg!);
            rec.Folder = Path.Combine(S.BufferFolder, $"rec_{DateTime.Now:yyyyMMdd_HHmmss_fff}");
            Directory.CreateDirectory(rec.Folder);
            rec.Index = new ChunkIndex();
            var prof = desktop ? null : Profile(fg!.Exe);
            int fps = prof?.Fps > 0 ? prof.Fps : S.Fps, mbps = prof?.BitrateMbps > 0 ? prof.BitrateMbps : S.BitrateMbps;
            rec.Rec = new ChunkRecorder(_ffmpeg, ChunkRecorder.VideoArgs(S, rec.Hwnd, _encoder, fps, mbps, cursor: true, monitor: mon), "v", 0,
                                        rec.Folder, rec.Index, $"recording {(desktop ? "desktop" : fg!.Exe)} {_encoder} {fps}fps {mbps}Mbps");
            // Its sound: all of it. Track 1 becomes everything you hear for the recording (voice chat and mic stay on their
            // own tracks). If a game is also in the buffer, its clips get the full mix on track 1 meanwhile.
            if (_gameTrack != null)
            {
                _ = _gameTrack.SetSystemMixAsync();
                rec.SoundTitle = "Everything you hear";
            }
            Log.Write($"recording: started on {(desktop ? "the desktop" : fg!.Exe)} (own capture, cursor on{(rec.SoundTitle != null ? ", its sound on the first track" : "")})");
        }
        lock (_holds) _holds.Add(start);
        return rec;
    }

    static void NudgeFor(Recording r) { if (r.Hwnd != IntPtr.Zero) Native.Nudge(r.Hwnd); else Native.NudgeScreen(); }

    async Task StopRecordingAsync(Recording r)
    {
        double end = Clock.Now;
        try
        {
            if (r.UsesBuffer)
                await SaveAsync(end, end - r.Start, name: r.Name, forward: true);
            else
            {
                NudgeFor(r); await Task.Delay(150);                                  // a fresh frame right at the stop
                await Task.Run(() => r.Rec!.Stop(() => NudgeFor(r)));      // ends the capture and reads its last chunk
                var vs = r.Index!.Video;
                if (vs.Count > 0) Log.Write($"recording: {vs.Count} chunks, {vs[0].Start:F2}..{vs[^1].End:F2} (pressed {r.Start:F2}..{end:F2})");
                var saver = new ClipSaver(r.Index!, () => _ffmpeg, _index, probeFirst: true) { Hevc = Encoders.IsHevc(_encoder) };
                await SaveAsync(end, end - r.Start, name: r.Name, saver: saver, forward: true, gameTrackTitle: r.SoundTitle);
            }
        }
        catch (Exception e) { Log.Write($"recording: save failed ({e.Message})"); Sounds.Error(); }
        finally
        {
            lock (_holds) _holds.Remove(r.Start);
            if (r.SoundTitle != null && _gameTrack != null)
            {
                var t = _target;                                   // back to the game (or nothing)
                _ = t != null ? _gameTrack.SetProcessAsync(t.Pid, t.Exe) : _gameTrack.SetProcessAsync(0, "");
            }
            if (r.Folder != "") { try { Directory.Delete(r.Folder, true); } catch { } }
            RecordingChanged?.Invoke(false);
        }
    }

    /// <summary>Bookmark key: remember this moment (no file yet). Save it later from the Clips window.</summary>
    public void BookmarkPressed() => AddBookmark(Clock.Now, "Bookmark");

    void AddBookmark(double at, string note)
    {
        Moments.Add(at, GameForClip, "bookmark", note);
        Sounds.Mark();
    }

    /// <summary>Saves a moment: <paramref name="secondsBefore"/> before it and 5 s after (or up to now).</summary>
    public async Task<ClipResult> SaveMomentAsync(Moment m, int secondsBefore)
    {
        double end = Math.Min(m.Time + 5, Clock.Now);
        var r = await SaveAsync(end, secondsBefore + (end - m.Time));
        if (r.Ok) Moments.Remove(m.Id);                          // saved moments leave the list
        return r;
    }

    /// <summary>Share key / "clip and share": save the default length, then post it to Discord.</summary>
    public void SharePressed() { Sounds.Tick(); _ = SaveAndShareAsync(Clock.Now, S.VoiceClipSeconds); }

    async Task SaveAndShareAsync(double end, int seconds)
    {
        var r = await SaveAsync(end, seconds);
        if (r.Ok) await ShareAsync(r.Path, GameForClip, r.Seconds);
    }

    public async Task<(bool ok, string msg)> ShareAsync(string path, string game, double seconds, IReadOnlyList<int>? audio = null)
    {
        var (ok, msg) = await ClipTools.ShareToDiscordAsync(S, _ffmpeg, _encoder, path, game, seconds, audio);
        Log.Write(ok ? $"shared to Discord: {Path.GetFileName(path)}" : $"Discord share failed: {msg}");
        if (ok) Sounds.Shared(); else Sounds.Error();
        ShareFinished?.Invoke(ok, msg);
        return (ok, msg);
    }

    /// <summary>Fixed-length key: save right away.</summary>
    public void FixedPressed(int seconds)
    {
        double now = Clock.Now;
        Sounds.Tick();
        _ = SaveAsync(now, seconds);
    }

    // Tap key: the first tap is the anchor (the clip ends there); each tap inside the window adds one increment.
    readonly object _tapGate = new();
    int _taps; double _tapAnchor; Timer? _tapTimer;
    public void TapPressed()
    {
        lock (_tapGate)
        {
            if (_taps == 0) _tapAnchor = Clock.Now;
            _taps++;
            if (_taps * S.TapIncrementSeconds >= S.BufferSeconds) Sounds.Maxed(); else Sounds.Tick();
            _tapTimer ??= new Timer(_ => TapDone());
            _tapTimer.Change(S.TapWindowMs, Timeout.Infinite);
        }
    }
    void TapDone()
    {
        int n; double anchor;
        lock (_tapGate) { n = _taps; anchor = _tapAnchor; _taps = 0; }
        if (n > 0) _ = SaveAsync(anchor, Math.Min(n * S.TapIncrementSeconds, S.BufferSeconds));
    }

    // Extend key: within the extend window after a save, each press makes the last clip one increment longer (same end).
    int _extends; Timer? _extendTimer;
    public void ExtendPressed()
    {
        lock (_tapGate)
        {
            if (_last == null || DateTime.UtcNow - _last.SavedAt > TimeSpan.FromSeconds(S.ExtendWindowSeconds)) { Sounds.Error(); return; }
            _extends++;
            if (_last.Seconds + _extends * S.TapIncrementSeconds >= S.BufferSeconds) Sounds.Maxed(); else Sounds.Tick();
            _extendTimer ??= new Timer(_ => ExtendDone());
            _extendTimer.Change(S.TapWindowMs, Timeout.Infinite);
        }
    }
    void ExtendDone()
    {
        int n; LastClip? last;
        lock (_tapGate) { n = _extends; _extends = 0; last = _last; }
        if (n == 0 || last == null) return;
        double want = Math.Min(last.Seconds + n * S.TapIncrementSeconds, S.BufferSeconds);
        if (last.End - want < _index.Oldest - 1 && last.End - last.Seconds <= _index.Oldest + 1) { Sounds.Error(); return; }
        _ = SaveAsync(last.End, want, last);
    }

    /// <summary>Returns a problem description, or null when ffmpeg is usable (found, and new enough to capture windows).</summary>
    public static string? CheckFfmpeg(string ffmpeg)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add("-hide_banner"); psi.ArgumentList.Add("-filters");
            using var p = System.Diagnostics.Process.Start(psi)!;
            string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(10000);
            if (!o.Contains("gfxcapture"))
                return "The ffmpeg EsteefCap found is too old to capture game windows (it needs 8 or newer). Keep the ffmpeg folder that comes with EsteefCap next to EsteefCap.exe, then restart EsteefCap.";
            return null;
        }
        catch
        {
            return "ffmpeg was not found. EsteefCap comes with it in the ffmpeg folder next to EsteefCap.exe: unzip the whole EsteefCap folder again (keep the ffmpeg folder beside the exe), then restart EsteefCap.";
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Recording? rr; lock (_recGate) { rr = _rec; _rec = null; }
        if (rr != null)
        {
            Log.Write("recording: EsteefCap is restarting or quitting; saving the recording first");
            try { Task.Run(() => StopRecordingAsync(rr)).Wait(TimeSpan.FromMinutes(5)); } catch { }
        }
        _disposed = true;
        _tick?.Dispose(); _tapTimer?.Dispose(); _extendTimer?.Dispose();
        try { _voice?.Dispose(); } catch { }
        _videoRec?.Dispose();
        _audioRec?.Dispose();
        _micMonitor?.Dispose();
        foreach (var t in _tracks) t.Dispose();
        Log.Write("engine stopped");
    }
}
