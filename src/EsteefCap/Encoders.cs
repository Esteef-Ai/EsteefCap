using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace EsteefCap;

/// <summary>
/// Which video encoder to use. "auto" prefers H.265 (HEVC: about the same picture in 30-40% less space) on the GPU when
/// the card can encode it AND Windows can play it (the HEVC Video Extensions; without them the Clips window, Media
/// Player and Explorer thumbnails can't show the clips). Otherwise H.264 on the GPU (NVIDIA, AMD, Intel, Media
/// Foundation), then OpenH264 in software. Copies made for sharing (Discord, vertical) are always H.264.
/// The bundled ffmpeg is LGPL, so there is no x264/x265.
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
        "auto" => "Automatic (H.265 when this PC can, else H.264)",
        "h264_nvenc" => "NVIDIA H.264", "hevc_nvenc" => "NVIDIA H.265 (HEVC)", "av1_nvenc" => "NVIDIA AV1 (RTX 40+)",
        "h264_amf" => "AMD H.264", "hevc_amf" => "AMD H.265 (HEVC)", "av1_amf" => "AMD AV1 (RX 7000+)",
        "h264_qsv" => "Intel H.264", "hevc_qsv" => "Intel H.265 (HEVC)", "av1_qsv" => "Intel AV1 (Arc)",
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

    /// <summary>Why automatic chose what it chose (shown on the Capture tab).</summary>
    public static string AutoNote { get; private set; } = "";

    /// <summary>The encoder to use: the chosen one if it works, otherwise the first that works.</summary>
    public static string Resolve(string ffmpeg, string chosen)
    {
        if (chosen != "auto" && Test(ffmpeg, chosen)) return chosen;
        if (chosen == "auto")
        {
            bool play = WindowsCanPlayHevc();
            string? hevc = new[] { "hevc_nvenc", "hevc_amf", "hevc_qsv" }.FirstOrDefault(e => Test(ffmpeg, e));
            AutoNote = hevc == null ? "This graphics card can't encode H.265, so clips are H.264."
                     : !play ? "Your card can record H.265 (smaller files), but Windows on this PC can't play it yet. Install \"HEVC Video Extensions\" from the Microsoft Store and EsteefCap switches to H.265 by itself at the next start."
                     : "H.265: about the same picture as H.264 in 30-40% less space. Copies for Discord and vertical clips are made in H.264 so they play everywhere.";
            Log.Write($"encoder auto: H.265 encoder {hevc ?? "none"}, Windows can play H.265: {play}");
            if (hevc != null && play) return hevc;
        }
        foreach (var e in new[] { "h264_nvenc", "h264_amf", "h264_qsv", "h264_mf", "libopenh264" })
            if (Test(ffmpeg, e))
            {
                if (chosen != "auto") Log.Write($"encoder {chosen} doesn't work on this PC; using {e}");
                return e;
            }
        return "libopenh264";
    }

    public static bool IsHevc(string encoder) => encoder.StartsWith("hevc_");

    /// <summary>The H.264 encoder on the same hardware (for copies that must play everywhere).</summary>
    public static string H264Of(string encoder) =>
        encoder.StartsWith("hevc_") || encoder.StartsWith("av1_") ? "h264_" + encoder[(encoder.IndexOf('_') + 1)..] : encoder;

    // Is there a Media Foundation H.265 decoder (what WPF, Media Player and Explorer use)? It comes with the
    // HEVC Video Extensions from the Microsoft Store (some PCs have it preinstalled).
    [StructLayout(LayoutKind.Sequential)] struct MFT_REGISTER_TYPE_INFO { public Guid Major, Sub; }
    [DllImport("mfplat.dll")] static extern int MFTEnumEx(Guid category, uint flags, ref MFT_REGISTER_TYPE_INFO input, IntPtr output, out IntPtr activates, out uint count);
    static bool? _hevcPlay;
    public static bool WindowsCanPlayHevc()
    {
        if (_hevcPlay is bool b) return b;
        try
        {
            var t = new MFT_REGISTER_TYPE_INFO { Major = new Guid("73646976-0000-0010-8000-00AA00389B71"), Sub = new Guid("43564548-0000-0010-8000-00AA00389B71") };
            int hr = MFTEnumEx(new Guid("d6c02d4b-6833-45b4-971a-05a4b04bab91"), 0x3F, ref t, IntPtr.Zero, out var arr, out uint n);
            if (arr != IntPtr.Zero)
            {
                for (int i = 0; i < n; i++) { var p = Marshal.ReadIntPtr(arr, i * IntPtr.Size); if (p != IntPtr.Zero) Marshal.Release(p); }
                Marshal.FreeCoTaskMem(arr);
            }
            _hevcPlay = hr == 0 && n > 0;
        }
        catch (Exception e) { Log.Write($"H.265 playback check failed: {e.Message}"); _hevcPlay = false; }
        return _hevcPlay.Value;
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
        encoder = H264Of(encoder);                      // shared copies: H.264 plays everywhere (Discord, phones, browsers)
        var a = new List<string> { "-c:v", encoder, "-b:v", $"{kbps}k", "-maxrate", $"{kbps * 3 / 2}k", "-bufsize", $"{kbps * 2}k" };
        if (encoder.EndsWith("_nvenc")) a.AddRange(new[] { "-preset", "p5", "-rc", "vbr" });
        else if (encoder.EndsWith("_amf")) a.AddRange(new[] { "-quality", "quality", "-rc", "vbr_peak" });
        else if (encoder.EndsWith("_qsv")) a.AddRange(new[] { "-preset", "medium" });
        else if (encoder.EndsWith("_mf")) { }
        a.AddRange(new[] { "-pix_fmt", encoder.EndsWith("_qsv") || encoder.EndsWith("_mf") ? "nv12" : "yuv420p" });
        return a;
    }
}
