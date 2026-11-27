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
    readonly ChunkIndex _index;
    readonly Func<string> _ffmpeg;
    readonly HashSet<string> _held = new();
    readonly SemaphoreSlim _one = new(1, 1);
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public ClipSaver(ChunkIndex index, Func<string> ffmpeg) { _index = index; _ffmpeg = ffmpeg; }

    public bool IsHeld(Chunk c) { lock (_held) return _held.Contains(c.Path); }

    /// <summary>Saves [end - seconds, end] to <paramref name="outPath"/> (replacing it if it exists).</summary>
    public async Task<ClipResult> SaveAsync(double end, double seconds, string outPath, string tempFolder, IReadOnlyList<string> trackNames)
    {
        await _one.WaitAsync();
        List<Chunk> used = new();
        string tmp = Path.Combine(tempFolder, $"save_{Guid.NewGuid():N}");
        try
        {
            // The chunk that holds the press closes within ~1 s; wait for it (longer if the game paused drawing).
            var sw = Stopwatch.StartNew();
            bool hasAudio = trackNames.Count > 0;
            while (sw.ElapsedMilliseconds < 3000 && (_index.VideoEnd < end || (hasAudio && _index.AudioEnd < end)))
                await Task.Delay(100);

            double start = end - seconds;
            var overlap = _index.Video.Where(c => c.End > start && c.Start < end).ToList();
            if (overlap.Count == 0) return new ClipResult(false, "", 0, "no video in the buffer for that time");
            int session = overlap[^1].Session;                          // a clip never spans a capture restart
            var vids = overlap.Where(c => c.Session == session).ToList();
            // The segment list gives the first chunk of a capture a start of 0, not its real start; skip it when we can.
            if (vids.Count > 1 && vids[0].Path.EndsWith("_000000.ts")) vids.RemoveAt(0);
            double vStart = vids[0].Start;
            double vEnd = Math.Min(end, vids[^1].End);
            // One audio chunk early: the tracks interleave a little out of step, so a track's first packets can sit in the chunk before.
            var auds = hasAudio ? _index.Audio.Where(c => c.End > vStart - 1.5 && c.Start < vEnd).ToList() : new List<Chunk>();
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
            if (auds.Count > 0) args.AddRange(new[] { "-map", "1:a" });
            args.AddRange(new[] { "-c", "copy", "-metadata", "comment=EsteefCap by Esteef.Ai" });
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

    double FirstPts(string file, string stream)
    {
        var (_, outp) = Run(FfprobeFor(_ffmpeg()), new[] { "-v", "error", "-select_streams", stream, "-show_entries", "packet=pts_time",
                                                          "-read_intervals", "%+#5", "-of", "csv=p=0", file }, stdout: true);
        var vals = outp.Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                       .Select(s => double.TryParse(s, NumberStyles.Float, Inv, out var d) ? d : double.NaN)
                       .Where(d => !double.IsNaN(d)).ToList();
        if (vals.Count == 0) throw new Exception($"could not read timestamps of {Path.GetFileName(file)}");
        return vals.Min();
    }

    public static string FfprobeFor(string ffmpeg)
    {
        if (Path.IsPathRooted(ffmpeg))
        {
            var p = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");
            if (File.Exists(p)) return p;
        }
        return "ffprobe";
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
