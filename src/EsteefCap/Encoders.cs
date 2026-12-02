using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace EsteefCap;

/// <summary>
/// Which video encoder to use. "auto" tries the GPU encoders in order (NVIDIA, AMD, Intel, Windows Media Foundation)
/// with a one-frame test and falls back to OpenH264 in software. The bundled ffmpeg is LGPL, so there is no x264.
/// </summary>
public static class Encoders
{
    public static readonly string[] Choices =
    {
        "auto", "h264_nvenc", "hevc_nvenc", "av1_nvenc", "h264_amf", "hevc_amf", "av1_amf",
        "h264_qsv", "hevc_qsv", "av1_qsv", "h264_mf", "libopenh264",
    };

    public static string Describe(string e) => e switch
    {
        "auto" => "Automatic (best for this PC)",
        "h264_nvenc" => "NVIDIA H.264", "hevc_nvenc" => "NVIDIA HEVC", "av1_nvenc" => "NVIDIA AV1 (RTX 40+)",
        "h264_amf" => "AMD H.264", "hevc_amf" => "AMD HEVC", "av1_amf" => "AMD AV1 (RX 7000+)",
        "h264_qsv" => "Intel H.264", "hevc_qsv" => "Intel HEVC", "av1_qsv" => "Intel AV1 (Arc)",
        "h264_mf" => "Windows Media Foundation H.264 (any GPU)",
        "libopenh264" => "Software H.264 (slow, last resort)",
        _ => e,
    };

    static readonly object Gate = new();
    static readonly Dictionary<string, bool> Works = new();

    /// <summary>Does this encoder actually run on this PC? (Cached; one tiny test encode.)</summary>
    public static bool Test(string ffmpeg, string encoder)
    {
        lock (Gate)
        {
            if (Works.TryGetValue(encoder, out bool ok)) return ok;
            ok = false;
            try
            {
                var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30", "-frames:v", "3",
                                          "-pix_fmt", "yuv420p", "-c:v", encoder, "-f", "null", "-" })
                    psi.ArgumentList.Add(a);
                using var p = Process.Start(psi)!;
                p.StandardOutput.ReadToEndAsync(); string err = p.StandardError.ReadToEnd();
                ok = p.WaitForExit(20000) && p.ExitCode == 0;
                if (!ok) Log.Write($"encoder {encoder}: not usable here ({err.Trim().Split('\n').LastOrDefault()?.Trim()})");
            }
            catch (Exception e) { Log.Write($"encoder {encoder}: test failed ({e.Message})"); }
            Works[encoder] = ok;
            return ok;
        }
    }

    /// <summary>The encoder to use: the chosen one if it works, otherwise the first that works.</summary>
    public static string Resolve(string ffmpeg, string chosen)
    {
        if (chosen != "auto" && Test(ffmpeg, chosen)) return chosen;
        foreach (var e in new[] { "h264_nvenc", "h264_amf", "h264_qsv", "h264_mf", "libopenh264" })
            if (Test(ffmpeg, e))
            {
                if (chosen != "auto") Log.Write($"encoder {chosen} doesn't work on this PC; using {e}");
                return e;
            }
        return "libopenh264";
    }

    /// <summary>NVENC takes the captured GPU frames directly; the others get frames through system memory.</summary>
    public static bool TakesGpuFrames(string encoder) => encoder.EndsWith("_nvenc");

    /// <summary>Rate-control and keyframe options for live recording (a keyframe every second for 1 s chunks).</summary>
    public static List<string> LiveArgs(string encoder, int fps, int mbps)
    {
        var a = new List<string> { "-c:v", encoder };
        string b = $"{mbps}M", max = $"{mbps * 3 / 2}M", buf = $"{mbps * 2}M";
        if (encoder.EndsWith("_nvenc")) a.AddRange(new[] { "-preset", "p4", "-rc", "vbr", "-b:v", b, "-forced-idr", "1" });
        else if (encoder.EndsWith("_amf")) a.AddRange(new[] { "-quality", "balanced", "-rc", "vbr_peak", "-b:v", b, "-maxrate", max, "-bufsize", buf });
        else if (encoder.EndsWith("_qsv")) a.AddRange(new[] { "-preset", "veryfast", "-b:v", b, "-maxrate", max, "-bufsize", buf });
        else if (encoder.EndsWith("_mf")) a.AddRange(new[] { "-rate_control", "cbr", "-b:v", b });   // no -hw_encoding: forcing the hardware MFT fails with system-memory frames
        else a.AddRange(new[] { "-b:v", b, "-allow_skip_frames", "1" });
        a.AddRange(new[] { "-g", fps.ToString(), "-force_key_frames", "expr:gte(t,n_forced*1)" });
        if (!TakesGpuFrames(encoder)) a.AddRange(new[] { "-pix_fmt", encoder.EndsWith("_qsv") || encoder.EndsWith("_mf") ? "nv12" : "yuv420p" });
        return a;
    }

    /// <summary>Options for re-encoding a saved file (vertical clips, Discord copies) to a target bitrate.</summary>
    public static List<string> FileArgs(string encoder, int kbps)
    {
        var a = new List<string> { "-c:v", encoder, "-b:v", $"{kbps}k", "-maxrate", $"{kbps * 3 / 2}k", "-bufsize", $"{kbps * 2}k" };
        if (encoder.EndsWith("_nvenc")) a.AddRange(new[] { "-preset", "p5", "-rc", "vbr" });
        else if (encoder.EndsWith("_amf")) a.AddRange(new[] { "-quality", "quality", "-rc", "vbr_peak" });
        else if (encoder.EndsWith("_qsv")) a.AddRange(new[] { "-preset", "medium" });
        else if (encoder.EndsWith("_mf")) { }
        a.AddRange(new[] { "-pix_fmt", encoder.EndsWith("_qsv") || encoder.EndsWith("_mf") ? "nv12" : "yuv420p" });
        return a;
    }
}
