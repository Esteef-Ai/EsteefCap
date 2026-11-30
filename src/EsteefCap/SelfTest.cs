using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EsteefCap;

/// <summary>
/// Headless end-to-end test of the real engine:
///   EsteefCap.exe --selftest --data DIR --exe SyncTarget.exe [--exe2 Other.exe] [--record 25] [--fixed 10]
///                 [--taps 3] [--inc 5] [--extends 2] [--mic NAME]
/// Records a pinned window, saves a fixed clip, a tap clip and an extended clip, optionally switches
/// to a second window mid-run, and writes DIR\selftest.txt.
/// </summary>
public static class SelfTest
{
    static string Arg(List<string> a, string name, string def) { int i = a.IndexOf(name); return i >= 0 && i + 1 < a.Count ? a[i + 1] : def; }

    public static async Task RunAsync(List<string> args)
    {
        var report = new StringBuilder();
        void Say(string s) { report.AppendLine(s); Log.Write("selftest: " + s); }
        string dir = AppSettings.DataFolder;
        Directory.CreateDirectory(dir);
        try
        {
            var s = new AppSettings
            {
                BufferFolder = Path.Combine(dir, "buffer"), ClipFolder = Path.Combine(dir, "clips"),
                CaptureMode = "pinned", PinnedExe = Arg(args, "--exe", "SyncTarget.exe"),
                BufferSeconds = int.Parse(Arg(args, "--buffer", "120")), TapIncrementSeconds = int.Parse(Arg(args, "--inc", "5")),
                VoiceTrack = false, MicTrack = args.Contains("--mic"), MicName = Arg(args, "--mic", ""),
                SpeakLength = false, Volume = 25,
                TestVideoSkewPpm = double.Parse(Arg(args, "--skew-ppm", "0"), System.Globalization.CultureInfo.InvariantCulture),
                TestLegacyVideoClock = args.Contains("--legacy-clock"),
            };
            int record = int.Parse(Arg(args, "--record", "25")), fixedS = int.Parse(Arg(args, "--fixed", "10"));
            int taps = int.Parse(Arg(args, "--taps", "3")), extends = int.Parse(Arg(args, "--extends", "2"));
            string exe2 = Arg(args, "--exe2", "");

            var results = new List<ClipResult>();
            var done = new System.Threading.SemaphoreSlim(0);
            using var e = new Engine(s);
            e.ClipFinished += r => { lock (results) results.Add(r); done.Release(); };
            e.Start();
            var sw = Stopwatch.StartNew();
            while (!e.Status.StartsWith("Recording") && sw.Elapsed.TotalSeconds < 15) await Task.Delay(200);
            Say($"status: {e.Status}");
            if (!e.Status.StartsWith("Recording")) throw new Exception("never started recording");

            // Soak: a long session like a real one; save a short clip every --every seconds for --soak minutes.
            int soak = int.Parse(Arg(args, "--soak", "0"));
            if (soak > 0)
            {
                int every = int.Parse(Arg(args, "--every", "60"));
                var end = DateTime.UtcNow.AddMinutes(soak);
                while (DateTime.UtcNow < end)
                {
                    await Task.Delay(every * 1000);
                    e.FixedPressed(fixedS);
                    await done.WaitAsync(TimeSpan.FromSeconds(30));
                    lock (results) Say($"soak t={Clock.Now:F0}s: {(results[^1].Ok ? results[^1].Path : "FAIL " + results[^1].Message)}");
                }
                File.WriteAllText(Path.Combine(dir, "selftest.txt"), report.ToString());
                System.Windows.Application.Current.Dispatcher.Invoke(() => System.Windows.Application.Current.Shutdown());
                return;
            }
            await Task.Delay(record * 1000);

            // 1. fixed-length key
            double t = Clock.Now;
            e.FixedPressed(fixedS);
            await done.WaitAsync(TimeSpan.FromSeconds(20));
            Say($"fixed {fixedS}s: save took {Clock.Now - t:F1}s");

            // 2. tap key: taps 150 ms apart, clip must end at the FIRST tap
            await Task.Delay(1500);
            double firstTap = Clock.Now;
            long firstTapUnix = Clock.UnixUs();
            for (int i = 0; i < taps; i++) { e.TapPressed(); await Task.Delay(150); }
            await done.WaitAsync(TimeSpan.FromSeconds(20));
            Say($"tap x{taps} (expect {taps * s.TapIncrementSeconds}s): done {Clock.Now - firstTap:F1}s after the first tap");
            Say($"first-tap-unix-us {firstTapUnix}");

            // 3. extend the tap clip
            await Task.Delay(1000);
            for (int i = 0; i < extends; i++) { e.ExtendPressed(); await Task.Delay(150); }
            await done.WaitAsync(TimeSpan.FromSeconds(20));
            Say($"extend x{extends} (expect {(taps + extends) * s.TapIncrementSeconds}s)");

            // 4. optional: switch to a second window, record, and save across the switch
            if (exe2 != "")
            {
                s.PinnedExe = exe2;
                await Task.Delay(8000);
                Say($"after switch: status {e.Status}");
                e.FixedPressed(15);
                await done.WaitAsync(TimeSpan.FromSeconds(20));
            }

            Say("");
            lock (results)
                foreach (var r in results)
                    Say(r.Ok ? $"OK   {r.Seconds,6:F2}s  probe {Probe(r.Path)}  {r.Path}" : $"FAIL {r.Message}");
            bool extendedOk = results.Count >= 3 && results[2].Ok && !File.Exists(results[1].Path) == (results[1].Path != results[2].Path);
            Say($"tap clip replaced by extended clip: {extendedOk}");
            Say($"buffer files now: {Directory.GetFiles(s.BufferFolder, "*.ts").Length} chunks");
        }
        catch (Exception ex) { Say($"ERROR {ex}"); }
        File.WriteAllText(Path.Combine(dir, "selftest.txt"), report.ToString());
        System.Windows.Application.Current.Dispatcher.Invoke(() => System.Windows.Application.Current.Shutdown());
    }

    static string Probe(string path)
    {
        try
        {
            var psi = new ProcessStartInfo("ffprobe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "-v", "error", "-show_entries", "stream=codec_type,start_time,duration", "-of", "csv=p=0", path }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            string o = p.StandardOutput.ReadToEnd(); p.WaitForExit();
            return string.Join(" | ", o.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()));
        }
        catch (Exception e) { return e.Message; }
    }
}
