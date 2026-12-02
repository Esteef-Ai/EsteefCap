using System;
using System.IO;
using System.Media;
using System.Speech.Synthesis;
using System.Threading.Tasks;

namespace EsteefCap;

/// <summary>Feedback by sound only (no overlay: some anticheat flags overlays). Tones are generated, not shipped.</summary>
public static class Sounds
{
    public static int Volume { get; set; } = 70;
    public static bool Speak { get; set; } = true;
    static readonly object Gate = new();
    static SpeechSynthesizer? _tts;

    public static void Tick() => Play((2000, 35));
    public static void Saved() => Play((880, 110), (0, 30), (1320, 160));
    public static void Maxed() => Play((1320, 70), (0, 40), (1320, 70), (0, 40), (1320, 70));
    public static void Error() => Play((220, 350));
    public static void Started() => Play((660, 80), (0, 30), (990, 80));
    public static void Mark() => Play((1175, 60), (0, 25), (1568, 90));
    public static void Shared() => Play((880, 90), (0, 25), (1175, 90), (0, 25), (1568, 140));
    /// <summary>Forward recording started: two low notes going up (the stop is the usual saved chime).</summary>
    public static void RecordStart() => Play((392, 120), (0, 40), (523, 180));

    /// <summary>Saved, but less than asked (the game had only just started, or the buffer is shorter): a lower chime and "only N seconds".</summary>
    public static void SavedShort(double seconds)
    {
        Play((660, 110), (0, 30), (880, 160));
        Say($"only {Spoken(seconds)} recorded");
    }

    public static void SavedWithLength(double seconds)
    {
        Saved();
        Say(Spoken(seconds));
    }

    static void Say(string text)
    {
        if (!Speak) return;
        Task.Run(async () =>
        {
            await Task.Delay(350);
            try
            {
                lock (Gate)
                {
                    _tts ??= new SpeechSynthesizer();
                    _tts.Volume = Math.Clamp(Volume, 0, 100);
                    _tts.SpeakAsyncCancelAll();
                    _tts.SpeakAsync(text);
                }
            }
            catch (Exception e) { Log.Write($"speech: {e.Message}"); }
        });
    }

    public static string Spoken(double seconds)
    {
        int s = (int)Math.Round(seconds);
        int m = s / 60, r = s % 60;
        string min = m == 1 ? "1 minute" : $"{m} minutes";
        string sec = r == 1 ? "1 second" : $"{r} seconds";
        return m == 0 ? sec : r == 0 ? min : $"{min} {sec}";
    }

    /// <summary>Plays (frequency Hz, milliseconds) pairs; frequency 0 is a pause.</summary>
    static void Play(params (int hz, int ms)[] parts)
    {
        var wav = Build(parts, Volume / 100.0);
        Task.Run(() =>
        {
            try { using var ms = new MemoryStream(wav); using var sp = new SoundPlayer(ms); sp.PlaySync(); }
            catch (Exception e) { Log.Write($"sound: {e.Message}"); }
        });
    }

    static byte[] Build((int hz, int ms)[] parts, double vol)
    {
        const int rate = 48000;
        using var pcm = new MemoryStream();
        using (var w = new BinaryWriter(pcm, System.Text.Encoding.ASCII, true))
        {
            foreach (var (hz, ms) in parts)
            {
                int n = rate * ms / 1000, fade = Math.Min(n / 4, rate / 200);   // 5 ms fades, no clicks
                for (int i = 0; i < n; i++)
                {
                    double env = Math.Min(1, Math.Min(i, n - 1 - i) / (double)Math.Max(1, fade));
                    double v = hz == 0 ? 0 : Math.Sin(2 * Math.PI * hz * i / rate) * env * 0.6 * vol;
                    w.Write((short)(v * short.MaxValue));
                }
            }
        }
        var data = pcm.ToArray();
        using var o = new MemoryStream();
        using (var w = new BinaryWriter(o))
        {
            w.Write("RIFF"u8.ToArray()); w.Write(36 + data.Length); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(data.Length); w.Write(data);
        }
        return o.ToArray();
    }
}
