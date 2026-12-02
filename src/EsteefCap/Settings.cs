using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace EsteefCap;

public sealed class FixedKey
{
    public string Key { get; set; } = "";
    public int Seconds { get; set; }
}

/// <summary>Per-game overrides. 0 means "use the main setting".</summary>
public sealed class GameProfile
{
    public string Exe { get; set; } = "";
    public int Fps { get; set; }
    public int BitrateMbps { get; set; }
    public bool NeverRecord { get; set; }
}

/// <summary>Everything the admin panel edits. Stored as JSON in the data folder.</summary>
public sealed class AppSettings
{
    // Capture
    public string CaptureMode { get; set; } = "follow";          // follow | pinned
    public string PinnedExe { get; set; } = "";
    public List<string> Games { get; set; } = new();             // exe names that count as games
    public bool AutoDetectFullscreen { get; set; } = true;       // a window covering its whole monitor counts as a game
    public int Fps { get; set; } = 60;
    public string Encoder { get; set; } = "auto";                 // auto | h264_nvenc | hevc_nvenc | av1_nvenc | h264_amf | ... (see Encoders)
    /// <summary>Bumped when a saved default must change (3: 0.1's saved "h264_nvenc" default becomes "auto", i.e. H.265 where possible;
    /// 4: no open mic: the mic only with a push-to-talk key, ClipAudio replaces the voice chat checkbox).</summary>
    public int SettingsVersion { get; set; } = 4;
    public int BitrateMbps { get; set; } = 40;
    public List<GameProfile> GameProfiles { get; set; } = new();  // per-game quality / never record
    public string FfmpegPath { get; set; } = "";                  // empty = ffmpeg\ffmpeg.exe next to the app, then PATH

    // Buffer and output
    public int BufferSeconds { get; set; } = 600;
    public string BufferFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EsteefCap", "buffer");
    public string ClipFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "EsteefCap");
    public bool PerGameFolders { get; set; } = true;

    // Audio tracks
    public bool GameTrack { get; set; } = true;
    public bool VoiceTrack { get; set; } = true;
    public string VoiceApp { get; set; } = "Discord.exe";
    public bool MicTrack { get; set; } = true;                   // unused since 0.3.1: the mic is recorded only with PttKey
    /// <summary>What game clips hold: "game" = game sound only, "game+discord" = game on track 1, Discord on track 2
    /// (and you on track 3 while push-to-talk is held). The voice chat is always buffered for the Discord audio keys.</summary>
    public string ClipAudio { get; set; } = "game+discord";
    /// <summary>The player's Discord push-to-talk key ("V", "Mouse 4", ...). Empty = their own voice is never recorded.
    /// Never an open mic: the mic only reaches a clip while this key is held, i.e. what Discord sent.</summary>
    public string PttKey { get; set; } = "";
    public string MicName { get; set; } = "";                     // empty = Windows default mic
    public bool MixTrack { get; set; } = false;                  // unused since 0.3.1 (the full mix holds the voice chat)

    // Hotkeys
    public List<FixedKey> FixedKeys { get; set; } = new()
    {
        new FixedKey { Key = "Ctrl+F10", Seconds = 60 },
        new FixedKey { Key = "Ctrl+F11", Seconds = 300 },
    };
    public string TapKey { get; set; } = "Ctrl+F9";
    public int TapIncrementSeconds { get; set; } = 15;
    public int TapWindowMs { get; set; } = 400;
    public string ExtendKey { get; set; } = "Ctrl+F12";
    public int ExtendWindowSeconds { get; set; } = 30;
    public string BookmarkKey { get; set; } = "Ctrl+F8";
    public string ShareKey { get; set; } = "";                    // save the voice-command length and post it to Discord
    /// <summary>Discord audio keys: save the last N seconds of the voice chat track only (no picture, no mic, no game).</summary>
    public List<FixedKey> AudioKeys { get; set; } = new() { new FixedKey { Key = "Ctrl+Shift+F10", Seconds = 60 } };
    /// <summary>Discord audio keys save "tracks" = .m4a (the voice track as recorded) or "mixed" = .mp3 (plays anywhere). Also the default of Export audio in Clips.</summary>
    public string AudioFormat { get; set; } = "tracks";
    /// <summary>Keep the voice chat sound in the buffer while no game is running (for the Discord audio keys). Off = only as far back as the video.</summary>
    public bool KeepAudioWithoutGame { get; set; } = false;
    /// <summary>Start / stop recording the window in front (not retroactive, any length).</summary>
    public string RecordKey { get; set; } = "Ctrl+F7";

    // Voice commands ("Cap, clip that"), heard on the mic only, recognised offline by Windows
    public bool VoiceCommands { get; set; } = false;
    public string WakeWord { get; set; } = "Cap";
    public int VoiceClipSeconds { get; set; } = 30;               // "clip that" and "clip and share"
    public int VoiceConfidence { get; set; } = 70;                // percent

    // Moments
    public bool HighlightSuggestions { get; set; } = true;        // loud moments on mic / voice chat become suggestions
    /// <summary>Loud moments on your mic: "auto" (EsteefCap learns your usual level) or "threshold" (over LoudThresholdDb).
    /// The mic is only listened to here, never recorded. Discord chat always uses auto.</summary>
    public string LoudMode { get; set; } = "auto";
    public int LoudThresholdDb { get; set; } = -20;                // dBFS

    // Sharing
    public string DiscordWebhook { get; set; } = "";              // secret: never logged, removed from the logs zip
    public int DiscordMaxMB { get; set; } = 10;
    public string DiscordMessage { get; set; } = "{game} ({seconds} s)";
    /// <summary>The name posts show in Discord (the webhook's own name when empty). The picture is always the EsteefCap mark.</summary>
    public string DiscordName { get; set; } = "";
    public string ClipMintPath { get; set; } = "";                // empty = look for ClipMint.exe in the usual places

    // App
    public bool CheckForUpdates { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;

    // Test hooks (never saved): skew the video's capture clock to simulate long-session clock drift fast.
    [System.Text.Json.Serialization.JsonIgnore] public double TestVideoSkewPpm { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool TestLegacyVideoClock { get; set; }

    // Feedback
    public int Volume { get; set; } = 70;
    public bool SpeakLength { get; set; } = true;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DataFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EsteefCap");
    static string FilePath => Path.Combine(DataFolder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string json = File.ReadAllText(FilePath);
                var s = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                if (!json.Contains("\"SettingsVersion\""))            // written before 0.3
                {
                    if (s.Encoder == "h264_nvenc") { s.Encoder = "auto"; Log.Write("settings: encoder h264_nvenc (0.1's default) is now automatic"); }
                    s.SettingsVersion = 3;
                }
                if (s.SettingsVersion < 4)                            // written before 0.3.1
                {
                    s.ClipAudio = s.VoiceTrack ? "game+discord" : "game";
                    s.VoiceTrack = true; s.MixTrack = false;
                    s.SettingsVersion = 4;
                    Log.Write($"settings: no open mic any more (only with a push-to-talk key); clips hold {s.ClipAudio}");
                }
                return s;
            }
        }
        catch (Exception e) { Log.Write($"settings: could not read ({e.Message}), using defaults"); }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(DataFolder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this))!;
}

/// <summary>The shared clock. Every timestamp (video, audio, hotkey presses) is seconds since T0.</summary>
public static class Clock
{
    public static long T0Unix { get; private set; }               // microseconds since the unix epoch
    static long _t0Qpc;
    public static void Reset() { _t0Qpc = System.Diagnostics.Stopwatch.GetTimestamp(); T0Unix = UnixUs(); }
    /// <summary>Wall-clock time elapsed since T0 minus performance-counter time elapsed (ms). Grows with clock drift.</summary>
    public static double DriftMs => (UnixUs() - T0Unix) / 1000.0
        - (System.Diagnostics.Stopwatch.GetTimestamp() - _t0Qpc) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    public static long UnixUs() => (DateTime.UtcNow - DateTime.UnixEpoch).Ticks / 10;
    public static double Now => (UnixUs() - T0Unix) / 1e6;
}

public static class Log
{
    static readonly object Gate = new();
    public static void Write(string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppSettings.DataFolder);
                string path = Path.Combine(AppSettings.DataFolder, "log.txt");
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 2_000_000) File.Move(path, Path.Combine(AppSettings.DataFolder, "log.old.txt"), true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
