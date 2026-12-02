using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace EsteefCap;

/// <summary>
/// One audio track: captures a source (a process tree, the mic, or the whole output mix) and streams
/// 48 kHz float stereo to ffmpeg over a named pipe, on the shared clock. Each WASAPI packet is placed
/// on a timeline by its own QPC timestamp; gaps become silence, so the track never drifts against the
/// video. The source can be swapped (new game, Discord restarted) without touching the pipe.
/// Proven in phase 0 (spike/CapAudio): +9..+17 ms against the picture, 0.02 ms/min drift.
/// </summary>
public sealed class AudioTrack : IDisposable
{
    public const int Rate = 48000, Ch = 2;
    const int LatencyMs = 60;                 // emit this far behind real time, so late packets still land
    const int RingFrames = Rate * 4;

    public string Name { get; }
    public string PipeName { get; }
    public string SourceLabel { get; private set; } = "none";
    /// <summary>Loudest sample since the source started (0..1), before the gate. Used to warn about a silent mic.</summary>
    public float Peak { get; private set; }
    /// <summary>When set, the track records sound only while this says true (the mic: only while push-to-talk is held);
    /// the rest is silence. Opens and closes with a 5 ms fade so there's no click.</summary>
    public Func<bool>? Gate { get; set; }
    float _gain = 1f;

    readonly float[] _ring = new float[RingFrames * Ch];
    readonly object _gate = new();
    long _nextExpected = -1, _written;
    WasapiRecorder? _rec;
    NamedPipeServerStream? _pipe;
    Thread? _writer;
    volatile bool _stop;
    readonly SemaphoreSlim _swap = new(1, 1);

    public AudioTrack(string name)
    {
        Name = name;
        PipeName = $"esteefcap_{name}_{Environment.ProcessId}";
    }

    static long Qpc100ns() => (long)(Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency));

    // Everything runs on the WALL clock, like the video (ffmpeg's RTCTIME) and the hotkey presses.
    // 0.1.1 placed audio by QPC elapsed since start while video followed the wall clock; Windows keeps
    // correcting the wall clock, so the two drifted apart: 0.42 s after a 50-hour session (2.3 ppm).
    // A packet's wall time = wall now minus its exact age (measured with QPC, so no drift over that short span).
    static double FrameOfWallUs(long wallUs) => (wallUs - Clock.T0Unix) * (Rate / 1_000_000.0);

    /// <summary>Opens the pipe and starts the writer thread. ffmpeg connects to it later.</summary>
    public void Start()
    {
        _pipe = new NamedPipeServerStream(PipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 1 << 20);
        _writer = new Thread(WriterLoop) { IsBackground = true, Name = $"audio-{Name}", Priority = ThreadPriority.AboveNormal };
        _writer.Start();
    }

    void WriterLoop()
    {
        try { _pipe!.WaitForConnection(); }
        catch (Exception e) { if (!_stop) Log.Write($"audio {Name}: pipe {e.Message}"); return; }
        var outBuf = new byte[Rate * Ch * 4];
        while (!_stop)
        {
            Thread.Sleep(5);
            long target = (long)FrameOfWallUs(Clock.UnixUs()) - Rate * LatencyMs / 1000;
            if (target <= _written) continue;
            int n = (int)Math.Min(target - _written, Rate);
            lock (_gate)
            {
                var dst = MemoryMarshal.Cast<byte, float>(outBuf.AsSpan(0, n * Ch * 4));
                for (int f = 0; f < n; f++)
                {
                    long p = ((_written + f) % RingFrames) * Ch;
                    for (int c = 0; c < Ch; c++) { dst[f * Ch + c] = _ring[p + c]; _ring[p + c] = 0f; }
                }
                _written += n;
            }
            try { _pipe!.Write(outBuf, 0, n * Ch * 4); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            { if (!_stop) Log.Write($"audio {Name}: ffmpeg closed the pipe"); return; }
        }
    }

    void OnData(ReadOnlySpan<byte> buf, AudioClientBufferFlags flags, long devPos, long qpc)
    {
        int frames = buf.Length / (4 * Ch);
        if (frames == 0) return;
        long wallUs = Clock.UnixUs() - (Qpc100ns() - qpc) / 10;
        long idx = (long)Math.Round(FrameOfWallUs(wallUs));
        lock (_gate)
        {
            if (_nextExpected >= 0 && Math.Abs(idx - _nextExpected) <= Rate / 500) idx = _nextExpected;
            _nextExpected = idx + frames;
            if (idx < _written)
            {
                int skip = (int)Math.Min(frames, _written - idx);
                idx += skip; buf = buf[(skip * 4 * Ch)..]; frames -= skip;
            }
            if (idx + frames > _written + RingFrames) return;   // absurd timestamp: drop rather than wrap
            bool silent = (flags & AudioClientBufferFlags.Silent) != 0;
            var src = MemoryMarshal.Cast<byte, float>(buf);
            if (!silent) { float pk = Peak; foreach (var v in src) { float a = Math.Abs(v); if (a > pk) pk = a; } Peak = pk; }
            float target = 1f;
            if (Gate != null) { bool open; try { open = Gate(); } catch { open = false; } target = open ? 1f : 0f; }
            if (target == 0f && _gain == 0f) silent = true;      // gate shut: nothing of this packet is kept
            const float step = 1f / (Rate / 200);                 // 5 ms fade
            float[]? gated = null;
            if (!silent && Gate != null)
            {
                gated = new float[frames * Ch];
                for (int f = 0; f < frames; f++)
                {
                    _gain = _gain < target ? Math.Min(target, _gain + step) : Math.Max(target, _gain - step);
                    for (int c = 0; c < Ch; c++) gated[f * Ch + c] = src[f * Ch + c] * _gain;
                }
            }
            ReadOnlySpan<float> data = gated != null ? gated : src;
            for (int f = 0; f < frames; f++)
            {
                long p = ((idx + f) % RingFrames) * Ch;
                for (int c = 0; c < Ch; c++) _ring[p + c] = silent ? 0f : data[f * Ch + c];
            }
            // Loudness per 100 ms, stamped on the track's own timeline (seconds since T0), for highlight detection.
            if (Level != null)
            {
                for (int f = 0; f < frames; f++)
                {
                    double v = 0;
                    if (!silent) for (int c = 0; c < Ch; c++) { double x = data[f * Ch + c]; v += x * x; }
                    _levelSum += v / Ch; _levelN++;
                    if (_levelN >= Rate / 10)
                    {
                        double db = 10 * Math.Log10(_levelSum / _levelN + 1e-12);
                        double t = (idx + f) / (double)Rate;
                        _levelSum = 0; _levelN = 0;
                        try { Level(t, db); } catch { }
                    }
                }
            }
        }
    }

    /// <summary>(seconds since T0, loudness in dBFS) every 100 ms of captured audio.</summary>
    public event Action<double, double>? Level;
    double _levelSum; int _levelN;

    public Task SetProcessAsync(int pid, string label) =>
        SwapAsync(pid == 0 ? null : new WasapiRecorderBuilder().WithProcessLoopback((uint)pid, ProcessLoopbackMode.IncludeTargetProcessTree), pid == 0 ? "none" : label);

    public Task SetMicAsync(string nameContains)
    {
        MMDevice? dev = FindMic(nameContains, out string why);
        Log.Write($"audio {Name}: microphone {(dev == null ? "none" : dev.FriendlyName)} ({why})");
        if (dev == null) return SwapAsync(null, "none");
        Peak = 0;
        return SwapAsync(new WasapiRecorderBuilder().WithDevice(dev), dev.FriendlyName);
    }

    /// <summary>
    /// The mic to record. A name picks that mic. Empty means automatic: the mic of the headset the sound plays on
    /// ("Headphones (Brand Headset Game)" goes with "Headset Microphone (Brand Headset Chat)"),
    /// else Windows' default mic. Windows' default is often a different, unused headset.
    /// </summary>
    public static MMDevice? FindMic(string nameContains, out string why)
    {
        var en = new MMDeviceEnumerator();
        var mics = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList();
        if (!string.IsNullOrWhiteSpace(nameContains))
        {
            why = "chosen in settings";
            return mics.FirstOrDefault(d => d.FriendlyName.Contains(nameContains, StringComparison.OrdinalIgnoreCase));
        }
        try
        {
            string core = DeviceCore(en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console).FriendlyName);
            var same = mics.FirstOrDefault(d => DeviceCore(d.FriendlyName).Equals(core, StringComparison.OrdinalIgnoreCase));
            if (same != null) { why = "automatic: same device as the sound output"; return same; }
        }
        catch { }
        why = "automatic: Windows default microphone";
        try { return en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console); } catch { return mics.FirstOrDefault(); }
    }

    /// <summary>"Headphones (3- Brand Headset Game)" becomes "3- Brand Headset".</summary>
    public static string DeviceCore(string friendly)
    {
        var m = Regex.Match(friendly, @"\((.*)\)\s*$");
        string c = m.Success ? m.Groups[1].Value : friendly;
        return Regex.Replace(c, @"\s+(Game|Chat|Voice|Mic|Microphone|Speakers?|Headphones?)$", "", RegexOptions.IgnoreCase).Trim();
    }

    public Task SetSystemMixAsync() => SwapAsync(new WasapiRecorderBuilder().WithLoopbackCapture(), "output mix");

    async Task SwapAsync(WasapiRecorderBuilder? builder, string label)
    {
        await _swap.WaitAsync();
        try
        {
            if (_rec != null)
            {
                try { _rec.StopRecording(); _rec.Dispose(); } catch { }
                _rec = null;
            }
            lock (_gate) _nextExpected = -1;
            SourceLabel = "none";
            if (builder == null || _stop) return;
            var rec = await builder.WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(Rate, Ch)).BuildAsync();
            var f = rec.WaveFormat;
            if (f.SampleRate != Rate || f.Channels != Ch || f.Encoding != WaveFormatEncoding.IeeeFloat)
            {
                Log.Write($"audio {Name}: {label} gives {f}, expected 48 kHz float stereo");
                rec.Dispose(); return;
            }
            rec.DataAvailable += OnData;
            rec.StartRecording();
            _rec = rec; SourceLabel = label;
            Log.Write($"audio {Name}: now {label}");
        }
        catch (Exception e) { Log.Write($"audio {Name}: could not start {label}: {e.Message}"); }
        finally { _swap.Release(); }
    }

    public void Dispose()
    {
        _stop = true;
        try { _rec?.StopRecording(); _rec?.Dispose(); } catch { }
        try { _pipe?.Dispose(); } catch { }
    }
}
