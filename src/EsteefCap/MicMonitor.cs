using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace EsteefCap;

/// <summary>
/// Listens to the open mic for its loudness only: for the loud-moment detector and the meter in Settings > Voice.
/// Never recorded and never written anywhere; it gives one number every 50 ms.
/// </summary>
public sealed class MicMonitor : IDisposable
{
    WasapiRecorder? _rec;
    double _sum; int _n, _rate = 48000, _ch = 2;
    bool _disposed;
    public string Label { get; private set; } = "none";

    /// <summary>(seconds on the shared clock, loudness in dBFS) every 50 ms.</summary>
    public event Action<double, double>? Level;

    public async Task StartAsync(string micName)
    {
        MMDevice? dev = AudioTrack.FindMic(micName, out _);
        if (dev == null) { Log.Write("mic monitor: no microphone"); return; }
        try
        {
            var rec = await new WasapiRecorderBuilder().WithDevice(dev).WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)).BuildAsync();
            if (rec.WaveFormat.Encoding != WaveFormatEncoding.IeeeFloat) { rec.Dispose(); Log.Write($"mic monitor: {rec.WaveFormat} is not float"); return; }
            _rate = rec.WaveFormat.SampleRate; _ch = rec.WaveFormat.Channels;
            rec.DataAvailable += OnData;
            if (_disposed) { rec.Dispose(); return; }
            rec.StartRecording();
            _rec = rec; Label = dev.FriendlyName;
        }
        catch (Exception e) { Log.Write($"mic monitor: could not start ({e.Message})"); }
    }

    void OnData(ReadOnlySpan<byte> buf, AudioClientBufferFlags flags, long devPos, long qpc)
    {
        var src = MemoryMarshal.Cast<byte, float>(buf);
        bool silent = (flags & AudioClientBufferFlags.Silent) != 0;
        int frames = src.Length / _ch;
        for (int f = 0; f < frames; f++)
        {
            double v = 0;
            if (!silent) for (int c = 0; c < _ch; c++) { double x = src[f * _ch + c]; v += x * x; }
            _sum += v / _ch; _n++;
            if (_n >= _rate / 20)
            {
                double db = 10 * Math.Log10(_sum / _n + 1e-12);
                _sum = 0; _n = 0;
                try { Level?.Invoke(Clock.Now, db); } catch { }
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        try { _rec?.StopRecording(); _rec?.Dispose(); } catch { }
        _rec = null;
    }
}

/// <summary>A loud moment when the level stays over a fixed threshold (the player's own setting) for 0.3 s; 15 s apart.</summary>
public sealed class ThresholdDetector
{
    readonly Action<double> _fire;
    readonly double _threshold;
    double _overSince = -1, _lastFire = -1e9;
    public ThresholdDetector(double thresholdDb, Action<double> fire) { _threshold = thresholdDb; _fire = fire; }

    public void Feed(double t, double db)
    {
        if (db >= _threshold)
        {
            if (_overSince < 0) _overSince = t;
            else if (t - _overSince >= 0.3 && t - _lastFire > 15) { _lastFire = t; _fire(_overSince); }
        }
        else _overSince = -1;
    }
}
