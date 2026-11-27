using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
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

    readonly float[] _ring = new float[RingFrames * Ch];
    readonly object _gate = new();
    readonly long _t0Ticks;                    // QPC (100 ns units) of timeline frame 0 = Clock.T0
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
        long q = Qpc100ns(), u = Clock.UnixUs(), q2 = Qpc100ns();
        _t0Ticks = (q + q2) / 2 - (u - Clock.T0Unix) * 10;
    }

    static long Qpc100ns() => (long)(Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency));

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
            long target = (long)((Qpc100ns() - _t0Ticks) * (Rate / 10_000_000.0)) - Rate * LatencyMs / 1000;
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
            catch (IOException) { if (!_stop) Log.Write($"audio {Name}: ffmpeg closed the pipe"); return; }
        }
    }

    void OnData(ReadOnlySpan<byte> buf, AudioClientBufferFlags flags, long devPos, long qpc)
    {
        int frames = buf.Length / (4 * Ch);
        if (frames == 0) return;
        long idx = (long)Math.Round((qpc - _t0Ticks) * (Rate / 10_000_000.0));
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
            for (int f = 0; f < frames; f++)
            {
                long p = ((idx + f) % RingFrames) * Ch;
                for (int c = 0; c < Ch; c++) _ring[p + c] = silent ? 0f : src[f * Ch + c];
            }
        }
    }

    public Task SetProcessAsync(int pid, string label) =>
        SwapAsync(pid == 0 ? null : new WasapiRecorderBuilder().WithProcessLoopback((uint)pid, ProcessLoopbackMode.IncludeTargetProcessTree), pid == 0 ? "none" : label);

    public Task SetMicAsync(string nameContains)
    {
        var en = new MMDeviceEnumerator();
        MMDevice? dev = string.IsNullOrWhiteSpace(nameContains)
            ? en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
            : en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).FirstOrDefault(d => d.FriendlyName.Contains(nameContains, StringComparison.OrdinalIgnoreCase));
        if (dev == null) { Log.Write($"audio {Name}: no microphone matching '{nameContains}'"); return SwapAsync(null, "none"); }
        return SwapAsync(new WasapiRecorderBuilder().WithDevice(dev), dev.FriendlyName);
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
