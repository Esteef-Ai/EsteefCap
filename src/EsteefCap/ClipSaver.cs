using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EsteefCap;

public sealed record ClipResult(bool Ok, string Path, double Seconds, string Message);

/// <summary>
/// Turns "the last N seconds before time T" into an MP4. Chunks are joined byte for byte (never the
/// concat demuxer: it shifts audio, phase 0) and remuxed without re-encoding and without +faststart.
/// </summary>
public sealed class ClipSaver
{
    readonly ChunkIndex _index, _audioIndex;
    readonly Func<string> _ffmpeg;
    readonly HashSet<string> _held = new();
    readonly SemaphoreSlim _one = new(1, 1);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary><paramref name="audioIndex"/>: where the audio chunks are, when the video comes from elsewhere (a forward recording).</summary>
    /// <param name="probeFirst">Read the first chunk's real start from the file instead of dropping it (a forward recording
    /// needs its first second; the buffer can afford to drop it).</param>
    public ClipSaver(ChunkIndex index, Func<string> ffmpeg, ChunkIndex? audioIndex = null, bool probeFirst = false)
    { _index = index; _audioIndex = audioIndex ?? index; _ffmpeg = ffmpeg; _probeFirst = probeFirst; }
    readonly bool _probeFirst;
    /// <summary>The video is H.265: tag it hvc1 in the MP4.</summary>
    public bool Hevc { get; set; }

    /// <summary>The first timestamp in a chunk (seconds on the shared clock, thanks to -copyts), or NaN.</summary>
    double FirstPts(string ts)
    {
        var (_, err) = Run(_ffmpeg(), new[] { "-hide_banner", "-i", ts });
        var m = System.Text.RegularExpressions.Regex.Match(err, @"start: (-?\d+(\.\d+)?)");
        return m.Success ? double.Parse(m.Groups[1].Value, Inv) : double.NaN;
    }

    public bool IsHeld(Chunk c) { lock (_held) return _held.Contains(c.Path); }

    /// <summary>Saves [end - seconds, end] to <paramref name="outPath"/> (replacing it if it exists).</summary>
    /// <param name="streams">Which of the buffer's audio tracks to keep, in order (null = all); <paramref name="trackNames"/> names the kept ones.</param>
    public async Task<ClipResult> SaveAsync(double end, double seconds, string outPath, string tempFolder, IReadOnlyList<string> trackNames, IReadOnlyList<int>? streams = null)
    {
        await _one.WaitAsync();
        List<Chunk> used = new();
        string tmp = Path.Combine(tempFolder, $"save_{Guid.NewGuid():N}");
        try
        {
            // The chunk that holds the press closes within ~1 s; wait for it (longer if the game paused drawing).
            var sw = Stopwatch.StartNew();
            bool hasAudio = trackNames.Count > 0;
            while (sw.ElapsedMilliseconds < 3000 && (_index.VideoEnd < end || (hasAudio && _audioIndex.AudioEnd < end)))
                await Task.Delay(100);

            double start = end - seconds;
            var overlap = _index.Video.Where(c => c.End > start && c.Start < end).ToList();
            if (overlap.Count == 0) return new ClipResult(false, "", 0, "no video in the buffer for that time");
            int session = overlap[^1].Session;                          // a clip never spans a capture restart
            var vids = overlap.Where(c => c.Session == session).ToList();
            // The segment list gives the first chunk of a capture a start of 0, not its real start; skip it when we can.
            if (vids.Count > 1 && vids[0].Path.EndsWith("_000000.ts"))
            {
                // The file's timestamps carry the MPEG-TS mux delay; the second chunk (whose start is listed right) measures it.
                double real = double.NaN;
                if (_probeFirst)
                {
                    double p0 = FirstPts(vids[0].Path), p1 = FirstPts(vids[1].Path), delay = p1 - vids[1].Start;
                    real = p0 - delay;
                    Log.Write($"save: first chunk starts at {real:F3} (file {p0:F3}, mux delay {delay:F3}, listed end {vids[0].End:F3})");
                }
                if (real > 0 && real < vids[0].End) vids[0] = vids[0] with { Start = real };
                else vids.RemoveAt(0);
            }
            double vStart = vids[0].Start;
            double vEnd = Math.Min(end, vids[^1].End);
            // One audio chunk early: the tracks interleave a little out of step, so a track's first packets can sit in the chunk before.
            var auds = hasAudio ? _audioIndex.Audio.Where(c => c.End > vStart - 1.5 && c.Start < vEnd).ToList() : new List<Chunk>();
            used.AddRange(vids); used.AddRange(auds);
            lock (_held) foreach (var c in used) _held.Add(c.Path);

            Directory.CreateDirectory(tmp);
            string vts = Path.Combine(tmp, "v.ts"), ats = Path.Combine(tmp, "a.ts"), mp4 = Path.Combine(tmp, "clip.mp4");
            Join(vids, vts);
            if (auds.Count > 0) Join(auds, ats);

            // Cut on the input side. The video file starts on a keyframe at vStart, so -t ends it exactly at the press.
            // The audio file starts a little earlier; input -ss shifts that input by exactly the gap (it offsets by the
            // requested time, not by the packet it lands on), so audio lines up with the video to the sample.
            double len = vEnd - vStart;
            var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-t", F(len), "-i", vts };
            // AAC starts with 1024 priming samples; MPEG-TS does not record them, so without this the sound plays 21 ms late.
            if (auds.Count > 0)
                args.AddRange(new[] { "-ss", F(Math.Max(0, vStart - auds[0].Start)), "-t", F(len), "-itsoffset", F(-AacPriming), "-i", ats });
            args.AddRange(new[] { "-map", "0:v" });
            if (auds.Count > 0)
            {
                if (streams == null) args.AddRange(new[] { "-map", "1:a" });
                else foreach (int i in streams) args.AddRange(new[] { "-map", $"1:a:{i}" });
            }
            args.AddRange(new[] { "-c", "copy", "-metadata", "comment=EsteefCap by Esteef.Ai" });
            if (Hevc) args.AddRange(new[] { "-tag:v", "hvc1" });
            for (int i = 0; i < trackNames.Count && auds.Count > 0; i++)
                args.AddRange(new[] { $"-metadata:s:a:{i}", $"title={trackNames[i]}", $"-metadata:s:a:{i}", $"handler_name={trackNames[i]}",
                                      $"-disposition:a:{i}", i == 0 ? "default" : "0" });
            args.Add(mp4);
            var (code, err) = Run(_ffmpeg(), args);
            if (code != 0 || !File.Exists(mp4)) return new ClipResult(false, "", 0, $"ffmpeg failed: {err}");

            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.Move(mp4, outPath, overwrite: true);
            return new ClipResult(true, outPath, vEnd - vStart, "");
        }
        catch (Exception e) { return new ClipResult(false, "", 0, e.Message); }
        finally
        {
            lock (_held) foreach (var c in used) _held.Remove(c.Path);
            try { Directory.Delete(tmp, true); } catch { }
            _one.Release();
        }
    }

    /// <summary>Saves [end - seconds, end] of sound only: an .m4a with the tracks kept apart, or (mixed) one .mp3.</summary>
    public async Task<ClipResult> SaveAudioAsync(double end, double seconds, string outPath, string tempFolder, IReadOnlyList<string> trackNames, bool mixed, IReadOnlyList<int>? only = null)
    {
        await _one.WaitAsync();
        List<Chunk> used = new();
        string tmp = Path.Combine(tempFolder, $"save_{Guid.NewGuid():N}");
        try
        {
            if (trackNames.Count == 0) return new ClipResult(false, "", 0, "no audio tracks are turned on (Settings > Audio)");
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3000 && _audioIndex.AudioEnd < end) await Task.Delay(100);
            double start = end - seconds;
            var auds = _audioIndex.Audio.Where(c => c.End > start - 1.5 && c.Start < end).ToList();
            if (auds.Count == 0) return new ClipResult(false, "", 0, "no audio in the buffer for that time");
            used.AddRange(auds);
            lock (_held) foreach (var c in used) _held.Add(c.Path);
            Directory.CreateDirectory(tmp);
            string ats = Path.Combine(tmp, "a.ts"), outTmp = Path.Combine(tmp, "out" + Path.GetExtension(outPath));
            Join(auds, ats);
            double from = Math.Max(start, auds[0].Start), to = Math.Min(end, auds[^1].End), len = to - from;
            if (len < 0.5) return new ClipResult(false, "", 0, "less than half a second of audio for that time");
            var args = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-ss", F(from - auds[0].Start), "-t", F(len), "-i", ats };
            args.AddRange(ClipTools.AudioOutArgs(trackNames, mixed, only));
            args.Add(outTmp);
            var (code, err) = Run(_ffmpeg(), args);
            if (code != 0 || !File.Exists(outTmp)) return new ClipResult(false, "", 0, $"ffmpeg failed: {err}");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.Move(outTmp, outPath, overwrite: true);
            return new ClipResult(true, outPath, len, "");
        }
        catch (Exception e) { return new ClipResult(false, "", 0, e.Message); }
        finally
        {
            lock (_held) foreach (var c in used) _held.Remove(c.Path);
            try { Directory.Delete(tmp, true); } catch { }
            _one.Release();
        }
    }

    const double AacPriming = 1024.0 / 48000;
    static string F(double v) => v.ToString("0.######", Inv);

    static void Join(List<Chunk> chunks, string dest)
    {
        using var o = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        foreach (var c in chunks)
        {
            using var i = new FileStream(c.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
            i.CopyTo(o);
        }
    }

    static (int code, string text) Run(string exe, IEnumerable<string> args, bool stdout = false)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(120_000)) { try { p.Kill(); } catch { } return (-1, "timed out"); }
        return (p.ExitCode, stdout ? outTask.Result : errTask.Result.Trim());
    }
}
