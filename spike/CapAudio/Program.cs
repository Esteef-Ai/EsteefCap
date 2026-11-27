// EsteefCap phase 0: capture one audio source and stream it to ffmpeg over a named pipe.
//
//   CapAudio --pid <id>  --pipe <name>   audio of one process (and its children)
//   CapAudio --system    --pipe <name>   everything on the default output device
//   CapAudio --mic [name] --pipe <name>  microphone (default, or first whose name contains [name])
//   CapAudio --list                       list microphones and outputs
//
// Output: raw f32le, 48 kHz, stereo, on \\.\pipe\<name>, paced by the wall clock.
// Each packet is placed on a timeline by its QPC timestamp. Gaps (a silent game)
// become silence, so the stream never drifts against the video.
using System.Diagnostics;
using System.IO.Pipes;
using NAudio.CoreAudioApi;
using NAudio.Wave;

const int Rate = 48000, Ch = 2;
const int LatencyMs = 60;                    // how far behind "now" we emit
const int RingFrames = Rate * 4;             // 4 s timeline

string? pipeName = null; string mode = ""; uint pid = 0; long t0Unix = 0; string? micName = null;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--pid": mode = "pid"; pid = uint.Parse(args[++i]); break;
        case "--system": mode = "system"; break;
        case "--mic": mode = "mic"; if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) micName = args[++i]; break;
        case "--list": mode = "list"; break;
        case "--pipe": pipeName = args[++i]; break;
        case "--t0": t0Unix = long.Parse(args[++i]); break;   // shared start, unix microseconds
    }
}
if (mode == "list")
{
    var en = new MMDeviceEnumerator();
    var defMic = en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console).FriendlyName;
    var defOut = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console).FriendlyName;
    Console.WriteLine("Microphones:");
    foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        Console.WriteLine($"  {(d.FriendlyName == defMic ? "*" : " ")} {d.FriendlyName}  (muted: {d.AudioEndpointVolume.Mute}, level {d.AudioEndpointVolume.MasterVolumeLevelScalar:P0})");
    Console.WriteLine("Outputs:");
    foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        Console.WriteLine($"  {(d.FriendlyName == defOut ? "*" : " ")} {d.FriendlyName}");
    Console.WriteLine("(* = Windows default)");
    return 0;
}
if (pipeName == null || mode == "") { Console.Error.WriteLine("usage: CapAudio (--pid N | --system | --mic) --pipe NAME"); return 2; }

var fmt = WaveFormat.CreateIeeeFloatWaveFormat(Rate, Ch);
var b = new WasapiRecorderBuilder().WithFormat(fmt);
if (mode == "pid") b = b.WithProcessLoopback(pid, ProcessLoopbackMode.IncludeTargetProcessTree);
else if (mode == "system") b = b.WithLoopbackCapture();
else
{
    var en = new MMDeviceEnumerator();
    MMDevice dev = micName == null
        ? en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
        : en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).FirstOrDefault(d => d.FriendlyName.Contains(micName, StringComparison.OrdinalIgnoreCase))
          ?? throw new Exception($"no microphone matching '{micName}'");
    Console.Error.WriteLine($"[mic] device: {dev.FriendlyName}");
    b = b.WithDevice(dev);
}
WasapiRecorder rec = await b.BuildAsync();
if (rec.WaveFormat.SampleRate != Rate || rec.WaveFormat.Channels != Ch || rec.WaveFormat.Encoding != WaveFormatEncoding.IeeeFloat)
{ Console.Error.WriteLine($"capture format is {rec.WaveFormat}, expected 48k float stereo"); return 3; }

var ring = new float[RingFrames * Ch];
object gate = new();
long t0Ticks = 0;            // 100 ns units, QPC time of frame 0
long nextExpected = -1;      // frame where the last packet ended
long written = 0;            // frames sent to the pipe
long packets = 0, snapped = 0, late = 0; double ageSum = 0, ageMax = 0;

static long QpcNow100ns() => (long)(Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency));

rec.DataAvailable += (ReadOnlySpan<byte> buf, AudioClientBufferFlags flags, long devPos, long qpc) =>
{
    int frames = buf.Length / (4 * Ch);
    if (frames == 0 || t0Ticks == 0) return;
    long idx = (long)Math.Round((qpc - t0Ticks) * (Rate / 10_000_000.0));
    lock (gate)
    {
        packets++;
        double age = (QpcNow100ns() - qpc) / 10_000.0;     // ms from the packet's timestamp to its arrival here
        ageSum += age; if (age > ageMax) ageMax = age;
        // Keep packets back to back when the timestamp is within 2 ms of where the last one ended.
        if (nextExpected >= 0 && Math.Abs(idx - nextExpected) <= Rate / 500) { if (idx != nextExpected) snapped++; idx = nextExpected; }
        nextExpected = idx + frames;
        if (idx < written) { late++; int skip = (int)Math.Min(frames, written - idx); idx += skip; buf = buf[(skip * 4 * Ch)..]; frames -= skip; }
        bool silent = (flags & AudioClientBufferFlags.Silent) != 0;
        var src = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buf);
        for (int f = 0; f < frames; f++)
        {
            long p = ((idx + f) % RingFrames) * Ch;
            for (int c = 0; c < Ch; c++) ring[p + c] = silent ? 0f : src[f * Ch + c];
        }
    }
};

using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 1 << 20);
Console.Error.WriteLine($"[{mode}] waiting for ffmpeg on \\\\.\\pipe\\{pipeName}");
// Frame 0 of the audio timeline sits at T0 on the wall clock (same T0 as the video's setpts),
// mapped onto QPC once. Anything between T0 and now becomes leading silence.
if (t0Unix == 0) t0Unix = (DateTime.UtcNow - DateTime.UnixEpoch).Ticks / 10;
{
    long q = QpcNow100ns(); long u = (DateTime.UtcNow - DateTime.UnixEpoch).Ticks / 10; long q2 = QpcNow100ns();
    t0Ticks = (q + q2) / 2 - (u - t0Unix) * 10;
}
pipe.WaitForConnection();
rec.StartRecording();
Console.Error.WriteLine($"[{mode}] streaming, t0={t0Ticks}");

var outBuf = new byte[Rate * Ch * 4];   // up to 1 s per write
var lastLog = Stopwatch.StartNew();
try
{
    while (true)
    {
        Thread.Sleep(5);
        long target = (long)((QpcNow100ns() - t0Ticks) * (Rate / 10_000_000.0)) - Rate * LatencyMs / 1000;
        if (target <= written) continue;
        int n = (int)Math.Min(target - written, Rate);
        lock (gate)
        {
            var dst = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(outBuf.AsSpan(0, n * Ch * 4));
            for (int f = 0; f < n; f++)
            {
                long p = ((written + f) % RingFrames) * Ch;
                for (int c = 0; c < Ch; c++) { dst[f * Ch + c] = ring[p + c]; ring[p + c] = 0f; }
            }
            written += n;
        }
        pipe.Write(outBuf, 0, n * Ch * 4);
        if (lastLog.Elapsed.TotalSeconds >= 10)
        {
            lastLog.Restart();
            lock (gate) Console.Error.WriteLine($"[{mode}] {written / (double)Rate:F1}s out, packets={packets} snapped={snapped} late={late} arrival-age avg {ageSum / Math.Max(1, packets):F1} ms max {ageMax:F1} ms");
        }
    }
}
catch (IOException) { Console.Error.WriteLine($"[{mode}] ffmpeg closed the pipe"); }
rec.StopRecording();
return 0;
