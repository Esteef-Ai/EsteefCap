using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace EsteefCap;

/// <summary>Probe facts about a saved clip.</summary>
public sealed record ClipInfo(double Seconds, int Width, int Height, int AudioTracks, long Bytes, IReadOnlyList<string>? Names = null, string Codec = "")
{
    public IReadOnlyList<string> TrackNames => Names ?? Array.Empty<string>();
}

/// <summary>What happens to a saved clip afterwards: thumbnails, trim, vertical, Discord, ClipMint, Recycle Bin, clipboard.</summary>
public static class ClipTools
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string F(double v) => v.ToString("0.###", Inv);

    public static string Ffprobe(string ffmpeg)
    {
        var p = Path.Combine(Path.GetDirectoryName(ffmpeg) ?? "", "ffprobe.exe");
        return File.Exists(p) ? p : "";
    }

    /// <summary>Length, size and tracks of a clip, read with ffmpeg itself (EsteefCap doesn't ship ffprobe).</summary>
    public static ClipInfo Probe(string ffmpeg, string file)
    {
        var (_, err) = Run(ffmpeg, new[] { "-hide_banner", "-i", file });
        double secs = 0; int w = 0, h = 0, a = 0;
        var m = System.Text.RegularExpressions.Regex.Match(err, @"Duration: (\d+):(\d+):(\d+(\.\d+)?)");
        if (m.Success) secs = int.Parse(m.Groups[1].Value) * 3600 + int.Parse(m.Groups[2].Value) * 60 + double.Parse(m.Groups[3].Value, Inv);
        var v = System.Text.RegularExpressions.Regex.Match(err, @"Video: .*?, (\d{2,5})x(\d{2,5})");
        if (v.Success) { w = int.Parse(v.Groups[1].Value); h = int.Parse(v.Groups[2].Value); }
        a = System.Text.RegularExpressions.Regex.Matches(err, @"Stream #\d+:\d+.*?: Audio:").Count;
        // Track names: the "title" in each audio stream's metadata block.
        var names = new List<string>();
        foreach (var block in err.Split("Stream #").Skip(1).Where(b => b.Contains(": Audio:")))
        {
            // MP4 / M4A show the name as handler_name ("SoundHandler" when none was set); MPEG-TS and MP3 as title.
            var t = System.Text.RegularExpressions.Regex.Match(block, @"^\s*(title|handler_name)\s*:\s*(.+?)\s*$", System.Text.RegularExpressions.RegexOptions.Multiline);
            string n = t.Success ? t.Groups[2].Value : "";
            names.Add(n == "" || n == "SoundHandler" ? $"Track {names.Count + 1}" : n);
        }
        var vc = System.Text.RegularExpressions.Regex.Match(err, @"Video: (\w+)");
        return new ClipInfo(secs, w, h, a, new FileInfo(file).Length, names, vc.Success ? vc.Groups[1].Value : "");
    }

    /// <summary>A cached 320 px JPEG from one second in.</summary>
    public static string Thumbnail(string ffmpeg, string file)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EsteefCap", "thumbs");
        Directory.CreateDirectory(dir);
        var fi = new FileInfo(file);
        string key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}")))[..16];
        string jpg = Path.Combine(dir, key + ".jpg");
        if (!File.Exists(jpg))
            Run(ffmpeg, new[] { "-hide_banner", "-loglevel", "error", "-y", "-ss", "1", "-i", file, "-frames:v", "1", "-vf", "scale=320:-2", "-q:v", "4", jpg });
        return File.Exists(jpg) ? jpg : "";
    }

    /// <summary>Copies [from, to] (seconds) into a new file without re-encoding. Cuts land on the nearest keyframe (every second).</summary>
    public static (bool ok, string path, string msg) Trim(string ffmpeg, string file, double from, double to)
    {
        string outp = Unique(Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + "_trim" + Path.GetExtension(file)));
        var (code, err) = Run(ffmpeg, new[] { "-hide_banner", "-loglevel", "error", "-y", "-ss", F(from), "-to", F(to), "-i", file,
                                               "-map", "0", "-c", "copy", "-avoid_negative_ts", "make_zero", outp });
        return code == 0 && File.Exists(outp) ? (true, outp, "") : (false, "", err);
    }

    /// <summary>A 1080x1920 version for Shorts / TikTok / Reels: a 9:16 slice of the picture (left, center or right), all audio tracks mixed into one.</summary>
    public static (bool ok, string path, string msg) MakeVertical(string ffmpeg, string encoder, string file, string where, IReadOnlyList<int>? audio = null)
    {
        var info = Probe(ffmpeg, file);
        var sel = AllOr(audio, info.AudioTracks);
        string x = where switch { "left" => "0", "right" => "iw-ow", _ => "(iw-ow)/2" };
        string outp = Unique(Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + "_vertical.mp4"));
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-i", file,
            "-filter_complex", $"[0:v]crop=ih*9/16:ih:{x}:0,scale=1080:1920:flags=lanczos,setsar=1[v]" + MixFilter(sel),
            "-map", "[v]" };
        if (sel.Count > 0) args.AddRange(new[] { "-map", "[a]", "-c:a", "aac", "-b:a", "160k" });
        args.AddRange(Encoders.FileArgs(encoder, 12000));
        args.AddRange(new[] { "-movflags", "+faststart", outp });
        var (code, err) = Run(ffmpeg, args);
        return code == 0 && File.Exists(outp) ? (true, outp, "") : (false, "", err);
    }

    /// <summary>Output options for sound only, from input 0: every track copied apart (with names), or all mixed into one MP3.</summary>
    public static List<string> AudioOutArgs(IReadOnlyList<string> trackNames, bool mixed, IReadOnlyList<int>? only = null)
    {
        if (only != null && only.Count > 1)   // several tracks into one (the Discord chat plus your push-to-talk mic)
        {
            string ins = string.Concat(only.Select(i => $"[0:a:{i}]"));
            var o = new List<string> { "-filter_complex", $"{ins}amix=inputs={only.Count}:duration=longest:normalize=0[a]", "-map", "[a]" };
            o.AddRange(mixed ? new[] { "-c:a", "libmp3lame", "-b:a", "192k" } : new[] { "-c:a", "aac", "-b:a", "192k" });
            string t = only[0] < trackNames.Count ? trackNames[only[0]] : "Audio";
            o.AddRange(new[] { "-metadata", "comment=EsteefCap by Esteef.Ai", "-metadata:s:a:0", $"title={t}", "-metadata:s:a:0", $"handler_name={t}" });
            return o;
        }
        if (only is { Count: 1 } one)   // one track: as is in an .m4a, or as an .mp3
        {
            int k = one[0];
            string t = k < trackNames.Count ? trackNames[k] : "Audio";
            var o = new List<string> { "-map", $"0:a:{k}" };
            o.AddRange(mixed ? new[] { "-c:a", "libmp3lame", "-b:a", "192k" } : new[] { "-c", "copy" });
            o.AddRange(new[] { "-metadata", "comment=EsteefCap by Esteef.Ai", "-metadata:s:a:0", $"title={t}", "-metadata:s:a:0", $"handler_name={t}" });
            return o;
        }
        int n = Math.Max(1, trackNames.Count);
        if (mixed)
            return new List<string> { "-filter_complex", MixFilter(n)[1..], "-map", "[a]", "-c:a", "libmp3lame", "-b:a", "192k",
                                      "-metadata", "comment=EsteefCap by Esteef.Ai" };
        var a = new List<string> { "-map", "0:a", "-c", "copy", "-metadata", "comment=EsteefCap by Esteef.Ai" };
        for (int i = 0; i < trackNames.Count; i++)
            a.AddRange(new[] { $"-metadata:s:a:{i}", $"title={trackNames[i]}", $"-metadata:s:a:{i}", $"handler_name={trackNames[i]}",
                               $"-disposition:a:{i}", i == 0 ? "default" : "0" });
        return a;
    }

    public static bool IsAudioFile(string path) => path.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);

    /// <summary>The sound of a saved clip as its own file next to it: .m4a with the tracks apart (no re-encode) or a mixed .mp3.</summary>
    public static (bool ok, string path, string msg) ExportAudio(string ffmpeg, string file, bool mixed)
    {
        var info = Probe(ffmpeg, file);
        if (info.AudioTracks == 0) return (false, "", "this clip has no sound");
        var names = Enumerable.Range(0, info.AudioTracks).Select(i => i < info.TrackNames.Count ? info.TrackNames[i] : $"Track {i + 1}").ToList();
        string outp = Unique(Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + (mixed ? "_audio.mp3" : "_audio.m4a")));
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-i", file };
        args.AddRange(AudioOutArgs(names, mixed));
        args.Add(outp);
        var (code, err) = Run(ffmpeg, args);
        return code == 0 && File.Exists(outp) ? (true, outp, "") : (false, "", err);
    }

    static string MixFilter(int tracks) => MixFilter(Enumerable.Range(0, tracks).ToList());

    /// <summary>The chosen audio tracks of input 0 as one stream [a] ("" when none).</summary>
    static string MixFilter(IReadOnlyList<int> which) => which.Count switch
    {
        0 => "",
        1 => $";[0:a:{which[0]}]anull[a]",
        _ => ";" + string.Concat(which.Select(i => $"[0:a:{i}]")) + $"amix=inputs={which.Count}:normalize=0:duration=longest,alimiter=limit=0.95[a]",
    };

    static IReadOnlyList<int> AllOr(IReadOnlyList<int>? audio, int tracks) =>
        audio?.Where(i => i >= 0 && i < tracks).Distinct().OrderBy(i => i).ToList() ?? Enumerable.Range(0, tracks).ToList();

    /// <summary>The webhook post's look: the player's name (when set) and the EsteefCap mark as the picture.</summary>
    public const string DiscordAvatarUrl = "https://raw.githubusercontent.com/Esteef-Ai/EsteefCap/main/docs/images/discord-avatar.png";

    public static Dictionary<string, object> DiscordPayload(AppSettings s, string content)
    {
        var p = new Dictionary<string, object> { ["content"] = content, ["avatar_url"] = DiscordAvatarUrl };
        string name = DiscordUserName(s.DiscordName);
        if (name != "") p["username"] = name;
        return p;
    }

    /// <summary>Discord refuses webhook names with "discord" or "clyde" in them, and over 80 characters.</summary>
    public static string DiscordUserName(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length > 80) name = name[..80];
        if (name.Contains("discord", StringComparison.OrdinalIgnoreCase) || name.Contains("clyde", StringComparison.OrdinalIgnoreCase)) return "";
        return name;
    }

    /// <summary>
    /// A copy of a clip with only the chosen parts, to play in the clips window (Windows' player only plays the first
    /// audio track, so the chosen tracks are mixed into one). Video copied, sound re-encoded; cached in the temp folder.
    /// </summary>
    public static (bool ok, string path, string msg) Preview(string ffmpeg, string file, bool video, IReadOnlyList<int> audio)
    {
        var info = Probe(ffmpeg, file);
        var sel = AllOr(audio, info.AudioTracks);
        bool hasVideo = video && info.Width > 0;
        if (!hasVideo && sel.Count == 0) return (false, "", "nothing to play: tick the picture or a sound track");
        string dir = Path.Combine(Path.GetTempPath(), "EsteefCap", "preview");
        Directory.CreateDirectory(dir);
        var fi = new FileInfo(file);
        string key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{hasVideo}|{string.Join(",", sel)}")))[..16];
        string outp = Path.Combine(dir, key + (hasVideo ? ".mp4" : ".m4a"));
        if (File.Exists(outp)) return (true, outp, "");
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-i", file };
        if (sel.Count > 0) args.AddRange(new[] { "-filter_complex", MixFilter(sel)[1..] });
        if (hasVideo) { args.AddRange(new[] { "-map", "0:v", "-c:v", "copy" }); if (info.Codec == "hevc") args.AddRange(new[] { "-tag:v", "hvc1" }); }
        if (sel.Count > 0) args.AddRange(new[] { "-map", "[a]", "-c:a", "aac", "-b:a", "160k" });
        args.Add(outp);
        var (code, err) = Run(ffmpeg, args);
        return code == 0 && File.Exists(outp) ? (true, outp, "") : (false, "", err);
    }

    /// <summary>
    /// Saves a copy with the chosen parts next to the clip. With the picture: an .mp4 (video copied). Without: sound only,
    /// .mp3 when mixed, .m4a with separate tracks. Sound is mixed into one track (plays everywhere) or kept apart.
    /// </summary>
    public static (bool ok, string path, string msg) ExportParts(string ffmpeg, string file, bool video, IReadOnlyList<int> audio, bool mixed)
    {
        var info = Probe(ffmpeg, file);
        var sel = AllOr(audio, info.AudioTracks);
        bool hasVideo = video && info.Width > 0;
        if (!hasVideo && sel.Count == 0) return (false, "", "nothing to export: tick the picture or a sound track");
        string baseName = Path.GetFileNameWithoutExtension(file);
        string ext = hasVideo ? ".mp4" : mixed ? ".mp3" : ".m4a";
        string tag = hasVideo ? (sel.Count == info.AudioTracks ? "_copy" : sel.Count == 0 ? "_nosound" : "_tracks") : "_audio";
        string outp = Unique(Path.Combine(Path.GetDirectoryName(file)!, baseName + tag + ext));
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-i", file };
        bool mixNow = mixed && sel.Count > 1;
        if (mixNow) args.AddRange(new[] { "-filter_complex", MixFilter(sel)[1..] });
        if (hasVideo) { args.AddRange(new[] { "-map", "0:v", "-c:v", "copy" }); if (info.Codec == "hevc") args.AddRange(new[] { "-tag:v", "hvc1" }); }
        if (mixNow) args.AddRange(new[] { "-map", "[a]" });
        else foreach (int i in sel) args.AddRange(new[] { "-map", $"0:a:{i}" });
        if (!hasVideo && mixed) args.AddRange(new[] { "-c:a", "libmp3lame", "-b:a", "192k" });
        else if (mixNow) args.AddRange(new[] { "-c:a", "aac", "-b:a", "192k" });
        else args.AddRange(new[] { "-c:a", "copy" });
        args.AddRange(new[] { "-metadata", "comment=EsteefCap by Esteef.Ai" });
        var names = mixNow ? new List<string> { string.Join(" + ", sel.Select(i => i < info.TrackNames.Count ? info.TrackNames[i] : $"Track {i + 1}")) }
                           : sel.Select(i => i < info.TrackNames.Count ? info.TrackNames[i] : $"Track {i + 1}").ToList();
        for (int i = 0; i < names.Count; i++)
            args.AddRange(new[] { $"-metadata:s:a:{i}", $"title={names[i]}", $"-metadata:s:a:{i}", $"handler_name={names[i]}", $"-disposition:a:{i}", i == 0 ? "default" : "0" });
        if (hasVideo) args.AddRange(new[] { "-movflags", "+faststart" });
        args.Add(outp);
        var (code, err) = Run(ffmpeg, args);
        return code == 0 && File.Exists(outp) ? (true, outp, "") : (false, "", err);
    }

    /// <summary>
    /// A copy Discord can play: one mixed audio track (Discord's player only plays the first track) and small enough for
    /// the upload limit. The bitrate is worked out from the length; long clips also drop to 720p or 480p.
    /// </summary>
    public static (bool ok, string path, string msg) ForDiscord(string ffmpeg, string encoder, string file, int maxMB, double shrink = 1.0, IReadOnlyList<int>? audio = null)
    {
        var info = Probe(ffmpeg, file);
        var sel = AllOr(audio, info.AudioTracks);
        if (info.Seconds <= 0) return (false, "", "could not read the clip");
        double budgetKbit = maxMB * 8.0 * 1024 * 0.90 * shrink;            // 10% headroom for the container
        int audioK = 96;
        int videoK = (int)(budgetKbit / info.Seconds) - audioK;
        if (info.Bytes <= maxMB * 1024L * 1024 * 0.95 * shrink && info.AudioTracks <= 1 && sel.Count == info.AudioTracks && info.Codec == "h264")
            return (true, file, "");                                       // already fits, and one track: send as is
        if (videoK < 150) return (false, "", $"a {info.Seconds:F0} s clip can't fit in {maxMB} MB; trim it first or raise the limit in Settings > Sharing");
        int height = videoK >= 4000 ? Math.Min(info.Height, 1080) : videoK >= 1500 ? Math.Min(info.Height, 720) : Math.Min(info.Height, 480);
        string tmp = Path.Combine(Path.GetTempPath(), $"esteefcap_discord_{Guid.NewGuid():N}.mp4");
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-i", file,
            "-filter_complex", $"[0:v]scale=-2:{height}[v]" + MixFilter(sel), "-map", "[v]" };
        if (sel.Count > 0) args.AddRange(new[] { "-map", "[a]", "-c:a", "aac", "-b:a", $"{audioK}k" });
        args.AddRange(Encoders.FileArgs(encoder, videoK));
        args.AddRange(new[] { "-movflags", "+faststart", tmp });
        var (code, err) = Run(ffmpeg, args);
        return code == 0 && File.Exists(tmp) ? (true, tmp, "") : (false, "", err);
    }

    /// <summary>Posts a file to a Discord channel webhook. Retries smaller if Discord says it's too large.</summary>
    public static async Task<(bool ok, string msg)> ShareToDiscordAsync(AppSettings s, string ffmpeg, string encoder, string file, string game, double seconds, IReadOnlyList<int>? audio = null)
    {
        bool localTest = s.DiscordWebhook.StartsWith("http://127.0.0.1:");                 // self-test server only
        if (string.IsNullOrWhiteSpace(s.DiscordWebhook) || (!s.DiscordWebhook.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !localTest))
            return (false, "no Discord webhook set (Settings > Sharing)");
        double shrink = 1.0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var (ok, path, msg) = await Task.Run(() => ForDiscord(ffmpeg, encoder, file, s.DiscordMaxMB, shrink, audio));
            if (!ok) return (false, msg);
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                using var form = new MultipartFormDataContent();
                string text = s.DiscordMessage.Replace("{game}", game).Replace("{seconds}", ((int)Math.Round(seconds)).ToString());
                form.Add(new StringContent(JsonSerializer.Serialize(DiscordPayload(s, text)), Encoding.UTF8, "application/json"), "payload_json");
                var fs = File.OpenRead(path);
                var sc = new StreamContent(fs);
                sc.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("video/mp4");
                form.Add(sc, "files[0]", SafeName(Path.GetFileName(file)));
                var resp = await http.PostAsync(s.DiscordWebhook, form);
                fs.Dispose();
                if (path != file) { try { File.Delete(path); } catch { } }
                if (resp.IsSuccessStatusCode) return (true, "");
                if ((int)resp.StatusCode == 413) { shrink *= 0.7; Log.Write("discord: too large, trying smaller"); continue; }
                string body = await resp.Content.ReadAsStringAsync();
                return (false, $"Discord said {(int)resp.StatusCode}: {body[..Math.Min(body.Length, 200)]}");
            }
            catch (Exception e)
            {
                if (path != file) { try { File.Delete(path); } catch { } }
                return (false, e.Message);
            }
        }
        return (false, "Discord kept saying the file is too large");
    }

    static string SafeName(string n) => new string(n.Select(c => c < 128 && (char.IsLetterOrDigit(c) || c is '.' or '_' or '-') ? c : '_').ToArray());

    /// <summary>Where ClipMint.exe is, if it is on this PC (setting first, then the usual places).</summary>
    public static string FindClipMint(AppSettings s)
    {
        if (!string.IsNullOrWhiteSpace(s.ClipMintPath) && File.Exists(s.ClipMintPath)) return s.ClipMintPath;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var places = new[]
        {
            Path.Combine(home, "Downloads"), Path.Combine(home, "Desktop"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };
        foreach (var p in places)
        {
            try
            {
                if (!Directory.Exists(p)) continue;
                var hit = Directory.EnumerateFiles(p, "ClipMint*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }).FirstOrDefault();
                if (hit != null) return hit;
            }
            catch { }
        }
        return "";
    }

    /// <summary>
    /// ClipMint takes videos through its own window (it has no command line for files), so: open ClipMint, put the clip
    /// on the clipboard and select it in Explorer, ready to drop in.
    /// </summary>
    public static string SendToClipMint(string clipMint, string file)
    {
        Process.Start(new ProcessStartInfo(clipMint) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(clipMint) });
        CopyToClipboard(file);
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
        return "ClipMint is opening. The clip is on your clipboard and selected in Explorer: drag it into ClipMint (or paste).";
    }

    /// <summary>Puts the file on the clipboard, so Ctrl+V pastes it into Discord, a chat or Explorer.</summary>
    public static void CopyToClipboard(string file)
    {
        var t = new System.Threading.Thread(() =>
        {
            var list = new StringCollection { file };
            System.Windows.Clipboard.SetFileDropList(list);
        });
        t.SetApartmentState(System.Threading.ApartmentState.STA);
        t.Start(); t.Join();
    }

    // ---- Recycle Bin (SHFileOperation), so deleting a clip can be undone ----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT { public IntPtr hwnd; public uint wFunc; public string pFrom; public string? pTo; public ushort fFlags; public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string? lpszProgressTitle; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);
    public static bool ToRecycleBin(string file)
    {
        var op = new SHFILEOPSTRUCT { wFunc = 3 /*FO_DELETE*/, pFrom = file + "\0\0", fFlags = 0x0040 | 0x0010 | 0x0004 /*ALLOWUNDO|NOCONFIRMATION|SILENT*/ };
        return SHFileOperationW(ref op) == 0 && !File.Exists(file);
    }

    static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!, name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int i = 2; ; i++) { string p = Path.Combine(dir, $"{name}{i}{ext}"); if (!File.Exists(p)) return p; }
    }

    static (int code, string err) Run(string exe, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync();
        string err = p.StandardError.ReadToEnd();
        p.WaitForExit(600_000);
        return (p.ExitCode, err.Trim());
    }
}
