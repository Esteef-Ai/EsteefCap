// EsteefCap phase 0: a precise A/V sync reference.
// Plays a quiet (-34 dB) 1 kHz beep for 0.1 s at the start of every second, and flashes a white box
// (top-left 320x320) exactly while the sound card reports playing a beep. The picture
// follows the device's own play position, so its relationship to the sound is fixed
// (up to one screen refresh), unlike ffplay, which lets the two wander by up to 100 ms.
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

static class Program
{
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);

    [STAThread]
    static void Main()
    {
        timeBeginPeriod(1);
        ApplicationConfiguration.Initialize();
        var form = new SyncForm();
        var src = new BeepSource();
        var outDev = new WasapiOut(AudioClientShareMode.Shared, true, 40);
        outDev.Init(src);
        outDev.Play();
        double bps = outDev.OutputWaveFormat.AverageBytesPerSecond;

        var flashLog = new System.Collections.Concurrent.ConcurrentQueue<long>();
        var flashT = new Thread(() =>
        {
            using var fl = new StreamWriter(Path.Combine(AppContext.BaseDirectory, "flashes.log"), false) { AutoFlush = true };
            using var bl = new StreamWriter(Path.Combine(AppContext.BaseDirectory, "beeps.log"), false) { AutoFlush = true };
            while (!form.IsDisposed)
            {
                while (flashLog.TryDequeue(out var us)) fl.WriteLine(us);
                while (BeepSource.BeepLog.TryDequeue(out var us)) bl.WriteLine(us);
                Thread.Sleep(200);
            }
        }) { IsBackground = true };
        flashT.Start();
        var logT = new Thread(() =>
        {
            using var log = new StreamWriter(Path.Combine(AppContext.BaseDirectory, "latency.log"), false) { AutoFlush = true };
            while (!form.IsDisposed)
            {
                Thread.Sleep(2000);
                double written = src.Frames / 48000.0, played = outDev.GetPosition() / bps;
                log.WriteLine($"written-played {(written - played) * 1000:F1} ms");
            }
        }) { IsBackground = true };
        logT.Start();
        var t = new Thread(() =>
        {
            bool last = false;
            while (!form.IsDisposed)
            {
                double played = outDev.GetPosition() / bps;          // seconds actually played
                bool on = played > 0 && played % 1.0 < 0.1;
                if (on != last)
                {
                    last = on;
                    if (on) flashLog.Enqueue((DateTime.UtcNow - DateTime.UnixEpoch).Ticks / 10);
                    try { form.BeginInvoke(() => { form.Flash = on; form.Invalidate(); }); } catch { }
                }
                Thread.Sleep(1);
            }
        }) { IsBackground = true };
        t.Start();
        Application.Run(form);
        outDev.Stop();
    }
}

sealed class SyncForm : Form
{
    public bool Flash;
    public SyncForm()
    {
        Text = "EsteefCapSync";
        ClientSize = new Size(1280, 720);
        BackColor = Color.Black;
        DoubleBuffered = true;
        FormBorderStyle = FormBorderStyle.FixedSingle;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Flash) e.Graphics.FillRectangle(Brushes.White, 0, 0, 320, 320);
    }
}

sealed class BeepSource : IWaveProvider
{
    const int Rate = 48000;
    long n;
    public long Frames => Interlocked.Read(ref n);
    public static readonly System.Collections.Concurrent.ConcurrentQueue<long> BeepLog = new();
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);
    public int Read(Span<byte> buffer)
    {
        int count = buffer.Length;
        long nowUs = (DateTime.UtcNow - DateTime.UnixEpoch).Ticks / 10;
        int frames = count / 8;
        for (long k = n; k < n + frames; k++) if (k % Rate == 0) BeepLog.Enqueue(nowUs);
        var f = MemoryMarshal.Cast<byte, float>(buffer);
        for (int i = 0; i + 1 < f.Length; i += 2, n++)
        {
            long s = n % Rate;
            float v = s < Rate / 10 ? 0.02f * MathF.Sin(2 * MathF.PI * 1000 * n / Rate) : 0f;
            f[i] = v; f[i + 1] = v;
        }
        return count;
    }
}
