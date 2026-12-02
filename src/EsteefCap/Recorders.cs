using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace EsteefCap;

public sealed record Chunk(string Kind, int Session, string Path, double Start, double End);

/// <summary>All chunks on disk, on the shared clock. Video and audio are separate lists.</summary>
public sealed class ChunkIndex
{
    readonly object _gate = new();
    readonly List<Chunk> _video = new(), _audio = new();

    public void Add(Chunk c) { lock (_gate) (c.Kind == "v" ? _video : _audio).Add(c); }

    public List<Chunk> Video { get { lock (_gate) return _video.ToList(); } }
    public List<Chunk> Audio { get { lock (_gate) return _audio.ToList(); } }

    public double VideoEnd { get { lock (_gate) return _video.Count > 0 ? _video[^1].End : double.NegativeInfinity; } }
    public double AudioEnd { get { lock (_gate) return _audio.Count > 0 ? _audio[^1].End : double.NegativeInfinity; } }
    public double Oldest { get { lock (_gate) return _video.Count > 0 ? _video[0].Start : double.PositiveInfinity; } }
    public double AudioOldest { get { lock (_gate) return _audio.Count > 0 ? _audio[0].Start : double.PositiveInfinity; } }

    /// <summary>Deletes chunks that ended before <paramref name="keepAfter"/>, unless a save holds them.
    /// <paramref name="holdFrom"/>: keep everything after this (a forward recording in progress).
    /// <paramref name="audioKeepAfter"/>: audio may go sooner than video (no game: keep only as far back as the video).</summary>
    public void Prune(double keepAfter, Func<Chunk, bool> held, double holdFrom = double.PositiveInfinity, double audioKeepAfter = double.NegativeInfinity)
    {
        List<Chunk> gone = new();
        lock (_gate)
        {
            // Audio keeps 2 s more: its chunk edges don't line up with video's, and the oldest clip start needs audio too.
            double vLimit = Math.Min(keepAfter, holdFrom - 1);
            double aLimit = Math.Min(Math.Max(keepAfter - 2, audioKeepAfter), holdFrom - 2);
            foreach (var (list, limit) in new[] { (_video, vLimit), (_audio, aLimit) })
            {
                while (list.Count > 0 && list[0].End < limit && !held(list[0])) { gone.Add(list[0]); list.RemoveAt(0); }
            }
        }
        foreach (var c in gone) { try { File.Delete(c.Path); } catch { } }
    }
}

/// <summary>An ffmpeg process that writes 1 s MPEG-TS chunks and a CSV list of them (start/end on the shared clock).</summary>
public sealed class ChunkRecorder : IDisposable
{
    readonly Process _p;
    readonly string _listPath, _folder, _kind;
    readonly int _session;
    readonly ChunkIndex _index;
    readonly Timer _poll;
    readonly Queue<string> _lastErr = new();
    long _listPos;
    public bool Running => !_p.HasExited;
    public DateTime StartedAt { get; } = DateTime.UtcNow;
    public string Description { get; }

    public ChunkRecorder(string ffmpeg, IEnumerable<string> args, string kind, int session, string folder, ChunkIndex index, string description)
    {
        _kind = kind; _session = session; _folder = folder; _index = index; Description = description;
        _listPath = Path.Combine(folder, $"{kind}{session:D4}.csv");
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("-segment_list"); psi.ArgumentList.Add(_listPath);
        psi.ArgumentList.Add("-segment_list_type"); psi.ArgumentList.Add("csv");
        psi.ArgumentList.Add(Path.Combine(folder, $"{kind}{session:D4}_%06d.ts"));
        _p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (_lastErr) { _lastErr.Enqueue(e.Data); while (_lastErr.Count > 20) _lastErr.Dequeue(); }
        };
        _p.Exited += (_, _) => Log.Write($"ffmpeg {Description} exited ({SafeExit()}): {LastErrors()}");
        _p.Start();
        Native.AddToJob(_p);
        _p.BeginErrorReadLine(); _p.BeginOutputReadLine();
        Log.Write($"ffmpeg {Description} started (session {session})");
        _poll = new Timer(_ => ReadList(), null, 250, 250);
    }

    string SafeExit() { try { return _p.ExitCode.ToString(); } catch { return "?"; } }
    public string LastErrors() { lock (_lastErr) return string.Join(" | ", _lastErr); }

    void ReadList()
    {
        try
        {
            if (!File.Exists(_listPath)) return;
            using var fs = new FileStream(_listPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length <= _listPos) return;
            fs.Seek(_listPos, SeekOrigin.Begin);
            var bytes = new byte[fs.Length - _listPos];
            int n = fs.Read(bytes, 0, bytes.Length);
            string text = Encoding.UTF8.GetString(bytes, 0, n);
            int lastNl = text.LastIndexOf('\n');
            if (lastNl < 0) return;                                    // wait for a whole line
            _listPos += Encoding.UTF8.GetByteCount(text[..(lastNl + 1)]);
            foreach (var line in text[..lastNl].Split('\n'))
            {
                var parts = line.Trim().Split(',');
                if (parts.Length < 3) continue;
                string file = parts[0].Trim('"');
                if (!Path.IsPathRooted(file)) file = Path.Combine(_folder, file);
                _index.Add(new Chunk(_kind, _session, file,
                    double.Parse(parts[1], CultureInfo.InvariantCulture), double.Parse(parts[2], CultureInfo.InvariantCulture)));
            }
        }
        catch (Exception e) { Log.Write($"chunk list {_listPath}: {e.Message}"); }
    }

    public void Dispose() => Stop(null);

    /// <summary>Asks ffmpeg to finish ('q'), calling <paramref name="whileWaiting"/> every 200 ms until it has
    /// (a capture of a still window needs new frames to get there).</summary>
    public void Stop(Action? whileWaiting)
    {
        try
        {
            if (!_p.HasExited)
            {
                _p.StandardInput.Write('q'); _p.StandardInput.Flush();
                var sw = Stopwatch.StartNew();
                while (!_p.WaitForExit(200) && sw.ElapsedMilliseconds < 5000) whileWaiting?.Invoke();
                if (!_p.HasExited) { Log.Write($"ffmpeg {Description} did not stop in 5 s; ending it"); _p.Kill(); }
            }
        }
        catch { try { _p.Kill(); } catch { } }
        ReadList();
        _poll.Dispose();
    }

    // ---- argument builders ----

    public static List<string> VideoArgs(AppSettings s, IntPtr hwnd, string encoder, int fps, int mbps, bool cursor = false, IntPtr monitor = default)
    {
        // Video follows the WALL clock (W = when ffmpeg pulled the frame), like the audio and the hotkeys.
        // C = previous stamp + Windows' capture spacing, run 0.1% fast so it keeps creeping up to W and re-touches
        // the least-delayed frame: min(W, C) rejects pull delays but still follows the wall clock in both directions
        // (0.1.1 only ever moved down, so a wall clock running ahead of QPC left video behind: 0.42 s after 50 h).
        // A wall-clock jump forward of 2 s or more re-anchors at once.
        string w = $"(RTCTIME-{Clock.T0Unix})/(TB*1000000)";
        double skew = 1 - s.TestVideoSkewPpm / 1e6;                // 1 outside tests
        string spacing = $"(PTS-PREV_INPTS)*{skew.ToString("0.#########", System.Globalization.CultureInfo.InvariantCulture)}";
        string c = $"(PREV_OUTPTS+{spacing}*1.001)";
        string stamp = s.TestLegacyVideoClock
            ? $"setpts='if(isnan(PREV_OUTPTS),{w},min({w},PREV_OUTPTS+{spacing}))'"          // 0.1.1 behaviour
            : $"setpts='if(isnan(PREV_OUTPTS),{w},if(gt({w}-{c},2/TB),{w},min({w},{c})))'";
        // NVENC takes the captured GPU frames directly; other encoders get them through system memory.
        // Media Foundation gets NV12, its native input, so it doesn't convert per frame itself.
        string toCpu = Encoders.TakesGpuFrames(encoder) ? ""
                     : encoder == "h264_mf" ? ",hwdownload,format=bgra,format=nv12" : ",hwdownload,format=bgra";
        // A forward recording keeps its first size when the window is resized (scaled, letterboxed) instead of restarting.
        string what = monitor != IntPtr.Zero ? $"hmonitor={monitor.ToInt64()}" : $"hwnd={hwnd.ToInt64()}";
        string extra = cursor ? ":capture_cursor=1:resize_mode=scale_aspect" : ":capture_cursor=0";
        string src = $"gfxcapture={what}:max_framerate={fps}{extra}:width=-2:height=-2,{stamp}{toCpu}[v]";
        var a = new List<string>
        {
            "-hide_banner", "-loglevel", "warning", "-nostats", "-y", "-copyts",
            "-filter_complex", src, "-map", "[v]",
        };
        a.AddRange(Encoders.LiveArgs(encoder, fps, mbps));
        a.AddRange(new[] { "-f", "segment", "-segment_time", "1", "-segment_format", "mpegts", "-reset_timestamps", "0" });
        return a;
    }

    public static List<string> AudioArgs(IReadOnlyList<AudioTrack> tracks)
    {
        var a = new List<string> { "-hide_banner", "-loglevel", "warning", "-nostats", "-y", "-copyts" };
        foreach (var t in tracks)
            a.AddRange(new[] { "-thread_queue_size", "4096", "-f", "f32le", "-ar", "48000", "-ac", "2", "-i", $@"\\.\pipe\{t.PipeName}" });
        for (int i = 0; i < tracks.Count; i++) a.AddRange(new[] { "-map", $"{i}:a" });
        a.AddRange(new[] { "-c:a", "aac", "-b:a", "160k" });
        for (int i = 0; i < tracks.Count; i++) a.AddRange(new[] { $"-metadata:s:a:{i}", $"title={tracks[i].Name}" });
        a.AddRange(new[] { "-f", "segment", "-segment_time", "1", "-segment_format", "mpegts", "-reset_timestamps", "0" });
        return a;
    }
}
