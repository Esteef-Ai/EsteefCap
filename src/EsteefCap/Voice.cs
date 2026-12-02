using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace EsteefCap;

/// <summary>A recognised voice command. Start = when the player started saying it (seconds since T0).</summary>
public sealed record VoiceCommand(string Action, int Seconds, double Start, float Confidence, string Text);

/// <summary>
/// "Cap, clip that": offline voice commands through the Windows speech recogniser (System.Speech), listening to the
/// MICROPHONE ONLY (never the voice-chat track, so a teammate can't trigger a save). Only a fixed list of phrases
/// that start with the wake word is recognised, which keeps false triggers and CPU use low.
/// </summary>
public sealed class VoiceListener : IDisposable
{
    static readonly (string words, int secs)[] Durations =
    {
        ("fifteen seconds", 15), ("twenty seconds", 20), ("thirty seconds", 30), ("forty five seconds", 45),
        ("one minute", 60), ("a minute", 60), ("ninety seconds", 90), ("two minutes", 120), ("three minutes", 180),
        ("five minutes", 300), ("ten minutes", 600),
    };

    readonly SpeechRecognitionEngine _sre;
    readonly PcmStream _stream = new();
    readonly float _minConfidence;
    readonly int _defaultSeconds;
    WasapiRecorder? _rec;
    long _streamStartWallUs = -1;           // wall time of the first sample fed to the recogniser
    float _carry0, _carry1; int _carryN;    // 48 kHz -> 16 kHz decimation state
    public event Action<VoiceCommand>? Command;
    public string MicLabel { get; private set; } = "none";

    /// <summary>Null when voice commands can run here; otherwise why not.</summary>
    public static string? Unavailable()
    {
        try
        {
            return SpeechRecognitionEngine.InstalledRecognizers().Any(r => r.Culture.TwoLetterISOLanguageName == "en") ? null
                : "Windows has no English speech recogniser installed (Settings > Time & language > Speech).";
        }
        catch (Exception e) { return "Windows speech recognition isn't available: " + e.Message; }
    }

    public VoiceListener(string wakeWord, int defaultSeconds, int confidencePercent)
    {
        _defaultSeconds = defaultSeconds;
        _minConfidence = confidencePercent / 100f;
        var info = SpeechRecognitionEngine.InstalledRecognizers().First(r => r.Culture.TwoLetterISOLanguageName == "en");
        _sre = new SpeechRecognitionEngine(info);
        _sre.LoadGrammar(BuildGrammar(wakeWord.Trim(), info.Culture));
        _sre.SetInputToAudioStream(_stream, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
        _sre.SpeechRecognized += OnRecognized;
        _sre.SpeechRecognitionRejected += (_, e) => { if (e.Result?.Text is { Length: > 0 } t) Log.Write($"voice: not sure, ignored \"{t}\" ({e.Result.Confidence:P0})"); };
        _sre.RecognizeCompleted += (_, e) => Log.Write($"voice: recogniser stopped ({e.Error?.Message ?? (e.Cancelled ? "cancelled" : "end of audio")})");
        if (Environment.GetEnvironmentVariable("ESTEEFCAP_VOICE_DEBUG") == "1")
        {
            _sre.SpeechDetected += (_, e) => Log.Write($"voice debug: speech at {e.AudioPosition}");
            _sre.SpeechHypothesized += (_, e) => Log.Write($"voice debug: hypothesis \"{e.Result.Text}\" {e.Result.Confidence:P0}");
            _sre.AudioStateChanged += (_, e) => Log.Write($"voice debug: audio {e.AudioState}");
        }
    }

    public static Grammar BuildGrammar(string wake, CultureInfo culture)
    {
        var durations = new Choices();
        foreach (var (w, s) in Durations) durations.Add(new SemanticResultValue(w, s));
        GrammarBuilder Cmd(string action, params string[] phrases)
        {
            var c = new Choices(phrases);
            var g = new GrammarBuilder(c) { Culture = culture };
            return new GrammarBuilder(new SemanticResultKey("action", new SemanticResultValue(g, action))) { Culture = culture };
        }
        var clipN = new GrammarBuilder { Culture = culture };
        clipN.Append(new SemanticResultKey("action", new SemanticResultValue(new GrammarBuilder(new Choices("clip", "clip the last", "save", "save the last")) { Culture = culture }, "clipN")));
        clipN.Append(new SemanticResultKey("secs", durations));
        // "audio clip [one minute]": Discord voice chat only (the Discord audio keys)
        var audioN = new GrammarBuilder { Culture = culture };
        audioN.Append(new SemanticResultKey("action", new SemanticResultValue(new GrammarBuilder(new Choices("audio clip", "audio clip the last", "clip the audio")) { Culture = culture }, "audioN")));
        audioN.Append(new SemanticResultKey("secs", durations));
        var all = new Choices(
            Cmd("clip", "clip that", "clip it", "save that"),
            clipN,
            Cmd("audio", "audio clip", "audio clip that", "clip the audio", "clip the audio of that"),
            audioN,
            Cmd("share", "clip and share", "share that", "share it"),
            Cmd("extend", "extend that", "extend it", "make it longer", "longer"),
            Cmd("mark", "mark that", "mark it", "bookmark", "bookmark that"));
        var root = new GrammarBuilder(wake) { Culture = culture };
        root.Append(all);
        return new Grammar(root) { Name = "esteefcap" };
    }

    /// <summary>Starts listening to the microphone (same choice as the mic track: a name, or automatic).</summary>
    public async Task StartMicAsync(string micName)
    {
        MMDevice? dev = AudioTrack.FindMic(micName, out string why);
        if (dev == null) { Log.Write("voice: no microphone, voice commands are off"); return; }
        MicLabel = dev.FriendlyName;
        var rec = await new WasapiRecorderBuilder().WithDevice(dev).WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)).BuildAsync();
        if (rec.WaveFormat.SampleRate != 48000 || rec.WaveFormat.Channels != 2 || rec.WaveFormat.Encoding != WaveFormatEncoding.IeeeFloat)
        {
            Log.Write($"voice: mic gives {rec.WaveFormat}, expected 48 kHz float stereo; voice commands are off"); rec.Dispose(); return;
        }
        rec.DataAvailable += (ReadOnlySpan<byte> buf, AudioClientBufferFlags flags, long devPos, long qpc) =>
        {
            long ageUs = (long)((Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency) - qpc) / 10);
            Feed48kStereo(MemoryMarshal.Cast<byte, float>(buf), (flags & AudioClientBufferFlags.Silent) != 0, Clock.UnixUs() - ageUs);
        };
        rec.StartRecording();
        _rec = rec;
        _sre.RecognizeAsync(RecognizeMode.Multiple);
        Log.Write($"voice: listening on {MicLabel} ({why})");
    }

    /// <summary>For tests: feed 16 kHz mono 16-bit audio directly, starting at a given wall time.</summary>
    public void StartWithoutMic() => _sre.RecognizeAsync(RecognizeMode.Multiple);
    public void Feed16k(short[] samples, long wallUsOfFirst)
    {
        if (_streamStartWallUs < 0) _streamStartWallUs = wallUsOfFirst;
        var bytes = new byte[samples.Length * 2];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        _stream.Write(bytes);
    }

    void Feed48kStereo(ReadOnlySpan<float> src, bool silent, long wallUsOfFirst)
    {
        int frames = src.Length / 2;
        var outp = new short[frames / 3 + 2];
        int n = 0;
        for (int f = 0; f < frames; f++)
        {
            float v = silent ? 0 : (src[2 * f] + src[2 * f + 1]) * 0.5f;
            // Average 3 samples (a crude low-pass), keep one: 48 kHz -> 16 kHz. Fine for speech recognition.
            if (_carryN == 0) _carry0 = v; else if (_carryN == 1) _carry1 = v;
            else
            {
                float m = (_carry0 + _carry1 + v) / 3f;
                outp[n++] = (short)Math.Clamp(m * 32767f * 2f, short.MinValue, short.MaxValue);   // +6 dB: headset mics are quiet
            }
            _carryN = (_carryN + 1) % 3;
        }
        if (_streamStartWallUs < 0) _streamStartWallUs = wallUsOfFirst;
        var bytes = new byte[n * 2];
        Buffer.BlockCopy(outp, 0, bytes, 0, bytes.Length);
        _stream.Write(bytes);
    }

    void OnRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        var r = e.Result;
        if (r.Confidence < _minConfidence) { Log.Write($"voice: too unsure, ignored \"{r.Text}\" ({r.Confidence:P0})"); return; }
        string action = r.Semantics.ContainsKey("action") ? (string)r.Semantics["action"].Value : "";
        int secs = _defaultSeconds;
        if (action == "clipN" && r.Semantics.ContainsKey("secs")) { secs = Convert.ToInt32(r.Semantics["secs"].Value); action = "clip"; }
        if (action == "audioN" && r.Semantics.ContainsKey("secs")) { secs = Convert.ToInt32(r.Semantics["secs"].Value); action = "audio"; }
        else if (action == "audio") secs = 0;                     // no length said: the engine uses the Discord audio key's length
        // When the player STARTED speaking, on the shared clock: the clip ends there, not after recognition finished.
        double start = r.Audio != null && _streamStartWallUs >= 0
            ? (_streamStartWallUs + (long)r.Audio.AudioPosition.TotalMilliseconds * 1000 - Clock.T0Unix) / 1e6
            : Clock.Now - 1.5;
        Log.Write($"voice: \"{r.Text}\" ({r.Confidence:P0}) -> {action} {secs}s, started {Clock.Now - start:F1}s ago");
        Command?.Invoke(new VoiceCommand(action, secs, start, r.Confidence, r.Text));
    }

    public void Dispose()
    {
        // Close the stream FIRST: the recogniser's reader thread waits inside Read for audio, and cancelling while it
        // waits deadlocks.
        try { _rec?.StopRecording(); _rec?.Dispose(); } catch { }
        _stream.Close();
        try { _sre.RecognizeAsyncCancel(); } catch { }
        try { _sre.Dispose(); } catch { }
    }

    /// <summary>An endless stream the recogniser reads from; Read waits for audio instead of returning 0 (end).</summary>
    sealed class PcmStream : Stream
    {
        readonly Queue<byte[]> _q = new();
        byte[]? _cur; int _off; long _pos; bool _closed; int _reads;
        static readonly bool Debug = Environment.GetEnvironmentVariable("ESTEEFCAP_VOICE_DEBUG") == "1";
        public override int ReadByte() { var b = new byte[1]; return Read(b, 0, 1) == 1 ? b[0] : -1; }
        public void Write(byte[] b) { lock (_q) { _q.Enqueue(b); Monitor.PulseAll(_q); } }
        public override int Read(byte[] buffer, int offset, int count)
        {
            // SAPI reads through ISequentialStream, where a short read means END OF STREAM. So fill the whole request,
            // waiting for audio as needed; return less (or 0) only once the stream is closed.
            int done = 0;
            lock (_q)
            {
                while (done < count)
                {
                    if (_cur == null || _off >= _cur.Length)
                    {
                        while (_q.Count == 0 && !_closed) Monitor.Wait(_q, 500);
                        if (_q.Count == 0) break;                  // closed
                        _cur = _q.Dequeue(); _off = 0;
                    }
                    int n = Math.Min(count - done, _cur.Length - _off);
                    Buffer.BlockCopy(_cur, _off, buffer, offset + done, n);
                    _off += n; done += n;
                }
                _pos += done;
                if (Debug && _reads++ < 5) Log.Write($"voice debug: read {count} -> {done} (pos {_pos})");
                return done;
            }
        }
        public override void Close() { lock (_q) { _closed = true; Monitor.PulseAll(_q); } base.Close(); }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => int.MaxValue;              // SAPI asks once up front; the stream is endless
        // SAPI asks where it is with Seek(0, Current); answer it, and ignore real seeks (this stream is live audio).
        public override long Position { get => _pos; set { } }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => _pos;
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }
}
