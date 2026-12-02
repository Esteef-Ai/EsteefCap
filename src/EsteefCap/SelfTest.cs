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
        if (args.Contains("--features-test"))
        {
            try { await FeaturesTestAsync(args, Say); } catch (Exception ex) { Say($"ERROR {ex}"); }
            goto done;
        }
        if (args.Contains("--updater-test"))
        {
            try { await UpdaterTestAsync(args, Say); } catch (Exception ex) { Say($"ERROR {ex}"); }
            goto done;
        }
        if (args.Contains("--voice-test"))
        {
            try { await VoiceTestAsync(args, Say); } catch (Exception ex) { Say($"ERROR {ex}"); }
            goto done;
        }
        try
        {
            var s = new AppSettings
            {
                BufferFolder = Path.Combine(dir, "buffer"), ClipFolder = Path.Combine(dir, "clips"),
                CaptureMode = "pinned", PinnedExe = Arg(args, "--exe", "SyncTarget.exe"),
                BufferSeconds = int.Parse(Arg(args, "--buffer", "120")), TapIncrementSeconds = int.Parse(Arg(args, "--inc", "5")),
                VoiceTrack = false, MicTrack = args.Contains("--mic"), MicName = Arg(args, "--mic", ""),
                SpeakLength = false, Volume = 25, Encoder = Arg(args, "--encoder", "auto"),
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
        done:
        File.WriteAllText(Path.Combine(dir, "selftest.txt"), report.ToString());
        System.Windows.Application.Current.Dispatcher.Invoke(() => System.Windows.Application.Current.Shutdown());
    }

    /// <summary>0.2 features end to end against a pinned window (SyncTarget): moments, voice through the engine, short clips,
    /// Discord (a local fake server), vertical, trim, thumbnail, Recycle Bin, the loud detector, encoders, start with Windows.</summary>
    static async Task FeaturesTestAsync(List<string> args, Action<string> say)
    {
        string dir = AppSettings.DataFolder;
        int pass = 0, fail = 0;
        void Check(bool ok, string what) { if (ok) pass++; else fail++; say($"{(ok ? "PASS" : "FAIL")}  {what}"); }

        // --- a fake Discord webhook on localhost: rejects the first upload as too large (413), then accepts ---
        int port = 47000 + Random.Shared.Next(900);
        var http = new System.Net.HttpListener();
        http.Prefixes.Add($"http://127.0.0.1:{port}/hook/");
        http.Start();
        var posts = new List<(int bytes, string payload, string file)>();
        int calls = 0;
        _ = Task.Run(async () =>
        {
            while (http.IsListening)
            {
                System.Net.HttpListenerContext ctx;
                try { ctx = await http.GetContextAsync(); } catch { break; }
                using var ms = new MemoryStream(); await ctx.Request.InputStream.CopyToAsync(ms);
                var body = ms.ToArray();
                calls++;
                string text = System.Text.Encoding.Latin1.GetString(body);
                int pj = text.IndexOf("{\"content\"");
                string payload = pj >= 0 ? text.Substring(pj, Math.Min(120, text.Length - pj)).Split('\r')[0] : "";
                // pull the mp4 out of the multipart body
                int start = text.IndexOf("ftyp") - 4, end = text.LastIndexOf("\r\n--");
                string file = Path.Combine(dir, $"posted{calls}.mp4");
                if (start > 0 && end > start) File.WriteAllBytes(file, body[start..end]);
                ctx.Response.StatusCode = calls == 1 ? 413 : 200;
                lock (posts) posts.Add((body.Length, payload, file));
                ctx.Response.Close();
            }
        });

        var s = new AppSettings
        {
            BufferFolder = Path.Combine(dir, "buffer"), ClipFolder = Path.Combine(dir, "clips"),
            CaptureMode = "pinned", PinnedExe = Arg(args, "--exe", "SyncTarget.exe"), BufferSeconds = 120,
            VoiceTrack = false, MicTrack = args.Contains("--mic"), MicName = Arg(args, "--mic", ""),
            SpeakLength = false, Volume = 20, HighlightSuggestions = true, VoiceClipSeconds = 10,
            DiscordWebhook = $"http://127.0.0.1:{port}/hook/", DiscordMaxMB = 3, DiscordMessage = "{game} ({seconds} s)",
        };
        var results = new List<ClipResult>();
        var done = new System.Threading.SemaphoreSlim(0);
        using var e = new Engine(s);
        e.ClipFinished += r => { lock (results) results.Add(r); done.Release(); };
        var shared = new System.Threading.SemaphoreSlim(0);
        bool shareOk = false;
        e.ShareFinished += (ok, msg) => { shareOk = ok; say($"      share result: {(ok ? "ok" : msg)}"); shared.Release(); };
        e.Start();
        var sw = Stopwatch.StartNew();
        while (!e.Status.StartsWith("Recording") && sw.Elapsed.TotalSeconds < 15) await Task.Delay(200);
        Check(e.Status.StartsWith("Recording"), $"recording ({e.Status}), encoder {e.Encoder}");
        await Task.Delay(int.Parse(Arg(args, "--record", "30")) * 1000);

        // 1. bookmark, then save it (10 s before + 5 s after)
        e.BookmarkPressed();
        var marks = e.Moments.Live(e.OldestBuffered);
        Check(marks.Count == 1 && marks[0].Kind == "bookmark", $"bookmark recorded ({marks.Count} moment)");
        await Task.Delay(6000);
        var rm = await e.SaveMomentAsync(marks[0], 10);
        Check(rm.Ok && Math.Abs(rm.Seconds - 15) < 1.6, $"moment saved: {rm.Seconds:F1} s (expect ~15)");

        // 2. voice through the engine: "clip" ends where the speech started (2 s ago), "mark" bookmarks
        double spoke = Clock.Now - 2.0;
        int before; lock (results) before = results.Count;
        e.OnVoice(new VoiceCommand("clip", 8, spoke, 0.95f, "Cap clip that"));
        await done.WaitAsync(TimeSpan.FromSeconds(20));
        ClipResult rv; lock (results) rv = results[^1];
        Check(rv.Ok && Math.Abs(rv.Seconds - 8) < 1.6, $"voice clip: {rv.Seconds:F1} s (expect ~8, ending 2 s ago)");
        e.OnVoice(new VoiceCommand("mark", 0, Clock.Now - 1, 0.95f, "Cap mark that"));
        Check(e.Moments.Live(e.OldestBuffered).Count(m => m.Kind == "bookmark") == 1, "voice bookmark (the saved one was removed by the window, this is a new one)");

        // 3. a clip longer than what's buffered: named by what it holds
        var rs = await e.SaveAsync(Clock.Now, 110);
        Check(rs.Ok && rs.Path.EndsWith($"_{(int)Math.Round(rs.Seconds)}s.mp4") && rs.Seconds < 100, $"short clip named by its real length: {Path.GetFileName(rs.Path)}");

        // 4. Discord: clip and share (voice), shrunk to 3 MB, one mixed track; the fake server says 413 first
        e.OnVoice(new VoiceCommand("share", 10, Clock.Now - 0.5, 0.95f, "Cap clip and share"));
        bool got = await shared.WaitAsync(TimeSpan.FromSeconds(120));
        Check(got && shareOk, "clip and share posted (after one 413 retry)");
        (int bytes, string payload, string file) last = default;
        lock (posts) if (posts.Count > 0) last = posts[^1];
        Check(calls >= 2, $"server got {calls} uploads (first refused as too large)");
        Check(last.bytes > 0 && last.bytes <= 3 * 1024 * 1024, $"upload size {last.bytes / 1e6:F2} MB (limit 3 MB)");
        Check(last.payload.Contains("(10 s)") || last.payload.Contains("s)"), $"message: {last.payload}");
        if (File.Exists(last.file))
        {
            var pi = ClipTools.Probe(e.Ffmpeg, last.file);
            Check(pi.AudioTracks == 1 && pi.Seconds > 8, $"posted clip: {pi.Seconds:F1} s, {pi.Width}x{pi.Height}, {pi.AudioTracks} audio track");
        }
        else Check(false, "posted clip could not be extracted");

        // 5. clip tools on the moment clip
        var vert = ClipTools.MakeVertical(e.Ffmpeg, e.Encoder, rm.Path, "center");
        var vi = vert.ok ? ClipTools.Probe(e.Ffmpeg, vert.path) : null;
        Check(vert.ok && vi!.Width == 1080 && vi.Height == 1920 && vi.AudioTracks <= 1, $"vertical: {(vi == null ? vert.msg : $"{vi.Width}x{vi.Height}, {vi.Seconds:F1} s, {vi.AudioTracks} track")}");
        var trim = ClipTools.Trim(e.Ffmpeg, rm.Path, 2, 7);
        var ti = trim.ok ? ClipTools.Probe(e.Ffmpeg, trim.path) : null;
        Check(trim.ok && Math.Abs(ti!.Seconds - 5) < 1.2, $"trim 2-7 s: {(ti == null ? trim.msg : $"{ti.Seconds:F2} s")}");
        Check(ClipTools.Thumbnail(e.Ffmpeg, rm.Path) is var th && File.Exists(th), "thumbnail made");
        string copy = Path.Combine(dir, "recycle_me.mp4"); File.Copy(trim.path, copy, true);
        Check(ClipTools.ToRecycleBin(copy), "moved a copy to the Recycle Bin");

        // 6. loud detector on synthetic levels: 40 s of talk at -40 dB, then a 1 s shout at -12 dB
        int fires = 0; double firedAt = -1;
        var det = new LoudDetector(t => { fires++; firedAt = t; });
        var rnd = new Random(1);
        double tt = 0;
        for (int i = 0; i < 400; i++) { det.Feed(tt, -40 + rnd.NextDouble() * 6); tt += 0.1; }
        int quietFires = fires;
        for (int i = 0; i < 10; i++) { det.Feed(tt, -12); tt += 0.1; }
        for (int i = 0; i < 50; i++) { det.Feed(tt, -40 + rnd.NextDouble() * 6); tt += 0.1; }
        Check(quietFires == 0 && fires == 1 && Math.Abs(firedAt - 40) < 0.2, $"loud detector: {quietFires} false alarms in normal talk, {fires} for the shout at {firedAt:F1} s");

        // 7. encoders on this PC
        foreach (var enc in new[] { "h264_nvenc", "h264_amf", "h264_qsv", "h264_mf", "libopenh264" })
            say($"      encoder {enc}: {(Encoders.Test(e.Ffmpeg, enc) ? "works" : "not usable here")}");

        // 8. start with Windows (under a test name, removed again)
        WindowsStartup.ValueName = "EsteefCap-selftest";
        WindowsStartup.Set(true, @"C:\test\EsteefCap.exe");
        bool on = WindowsStartup.IsOn();
        WindowsStartup.Set(false);
        Check(on && !WindowsStartup.IsOn(), "start with Windows: set and removed (test entry)");

        http.Stop();
        say($"features test: {pass} passed, {fail} failed");
    }

    /// <summary>The updater against the real GitHub releases, pretending to be 0.1.0; installs into a scratch folder.</summary>
    static async Task UpdaterTestAsync(List<string> args, Action<string> say)
    {
        Updater.FakeCurrent = new Version(0, 1, 0);
        var u = await Updater.CheckAsync();
        say(u == null ? "FAIL  no update found" : $"PASS  update found: {u.Tag} ({u.Bytes / 1e6:F0} MB) {u.ZipUrl}");
        if (u == null) return;
        string files = await Updater.DownloadAsync(u);
        say($"PASS  downloaded and unpacked: {files}");
        string target = Path.Combine(AppSettings.DataFolder, "fake-install");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "EsteefCap.exe"), "old");
        Updater.InstallAndRestart(files, target, restart: false);
        say("      install script started; waiting for this process to exit is skipped in the test (it runs after exit)");
    }

    /// <summary>
    /// Voice commands without a person: the Windows voice speaks a script, the audio goes into the listener exactly as
    /// mic audio would, and each phrase must give the expected command (or none), starting where it sits in the audio.
    /// </summary>
    static async Task VoiceTestAsync(List<string> args, Action<string> say)
    {
        string wake = Arg(args, "--wake", "Cap");
        var script = new (string text, string expect, int secs)[]
        {
            ($"{wake}, clip that", "clip", 30),
            ("clip that", "", 0),                                   // no wake word: must be ignored
            ($"{wake}, clip one minute", "clip", 60),
            ("that was a great play, did you see that", "", 0),     // chatter
            ($"{wake}, clip the last two minutes", "clip", 120),
            ($"{wake}, mark that", "mark", 0),
            ($"{wake}, clip and share", "share", 30),
            ("clip and share", "", 0),
            ($"{wake}, extend that", "extend", 0),
            ($"{wake}, clip fifteen seconds", "clip", 15),
            ($"{wake}, bookmark", "mark", 0),
        };
        Clock.Reset();
        // Step 1: our grammar against a WAV file (no live stream), to tell grammar problems from stream problems.
        {
            string wav = Path.Combine(AppSettings.DataFolder, "voice_probe.wav");
            var fmt = new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono);
            using (var sy = new System.Speech.Synthesis.SpeechSynthesizer()) { sy.SetOutputToWaveFile(wav, fmt); sy.Speak($"{wake}, clip that"); sy.Speak($"{wake}, clip one minute"); sy.Speak($"{wake}, mark that"); }
            var info = System.Speech.Recognition.SpeechRecognitionEngine.InstalledRecognizers().First(r => r.Culture.TwoLetterISOLanguageName == "en");
            using var sre = new System.Speech.Recognition.SpeechRecognitionEngine(info);
            sre.LoadGrammar(VoiceListener.BuildGrammar(wake, info.Culture));
            sre.SetInputToWaveFile(wav);
            for (int i = 0; i < 3; i++)
            {
                var r = sre.Recognize();
                say(r == null ? "wav: nothing" : $"wav: \"{r.Text}\" {r.Confidence:P0} action={(r.Semantics.ContainsKey("action") ? r.Semantics["action"].Value : "-")} secs={(r.Semantics.ContainsKey("secs") ? r.Semantics["secs"].Value : "-")}");
            }
        }
        var got = new List<VoiceCommand>();
        using var listener = new VoiceListener(wake, 30, int.Parse(Arg(args, "--confidence", "70")));
        listener.Command += c => { lock (got) got.Add(c); };
        listener.StartWithoutMic();
        long t0 = Clock.UnixUs();
        var starts = new List<double>();
        long fed = 0;
        void Feed(short[] pcm) { listener.Feed16k(pcm, t0); fed += pcm.Length; }
        Feed(new short[16000]);                                      // 1 s of silence first
        using var synth = new System.Speech.Synthesis.SpeechSynthesizer();
        foreach (var (text, _, _) in script)
        {
            using var ms = new MemoryStream();
            synth.SetOutputToAudioStream(ms, new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
            synth.Speak(text);
            var bytes = ms.ToArray();
            var pcm = new short[bytes.Length / 2];
            Buffer.BlockCopy(bytes, 0, pcm, 0, pcm.Length * 2);
            starts.Add(fed / 16000.0 + (t0 - Clock.T0Unix) / 1e6);
            Feed(pcm);
            Feed(new short[16000 * 2]);                              // 2 s gap between phrases
            await Task.Delay(300);
        }
        await Task.Delay(4000);
        int pass = 0, fail = 0;
        lock (got)
        {
            for (int i = 0; i < script.Length; i++)
            {
                var (text, expect, secs) = script[i];
                double s0 = starts[i], s1 = i + 1 < starts.Count ? starts[i + 1] : double.MaxValue;
                var hit = got.FirstOrDefault(c => c.Start >= s0 - 0.5 && c.Start < s1 - 0.5);
                bool ok = expect == "" ? hit == null : hit != null && hit.Action == expect && (secs == 0 || hit.Seconds == secs);
                if (ok) pass++; else fail++;
                string startNote = hit != null ? $", started {(hit.Start - s0) * 1000:+0;-0} ms from where the phrase begins" : "";
                say($"{(ok ? "PASS" : "FAIL")}  \"{text}\" -> {(hit == null ? "nothing" : $"{hit.Action} {hit.Seconds}s ({hit.Confidence:P0})")}{startNote}");
            }
        }
        say($"voice test: {pass} passed, {fail} failed");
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
