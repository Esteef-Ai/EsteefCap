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
        if (args.Contains("--record-test"))
        {
            try { await RecordTestAsync(args, Say); } catch (Exception ex) { Say($"ERROR {ex}"); }
            goto done;
        }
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
                VoiceApp = "", PttKey = "",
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
                string payload = pj >= 0 ? text.Substring(pj, Math.Min(400, text.Length - pj)).Split('\r')[0] : "";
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
            VoiceApp = "", PttKey = "",
            SpeakLength = false, Volume = 20, HighlightSuggestions = true, VoiceClipSeconds = 10,
            DiscordWebhook = $"http://127.0.0.1:{port}/hook/", DiscordMaxMB = 3, DiscordMessage = "{game} ({seconds} s)", DiscordName = "Tester",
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
        Check(last.payload.Contains("\"username\":\"Tester\"") && last.payload.Contains(ClipTools.DiscordAvatarUrl), "post shows the player's name and the EsteefCap picture");
        if (File.Exists(last.file))
        {
            var pi = ClipTools.Probe(e.Ffmpeg, last.file);
            Check(pi.AudioTracks == 1 && pi.Seconds > 8, $"posted clip: {pi.Seconds:F1} s, {pi.Width}x{pi.Height}, {pi.AudioTracks} audio track");
            var psi = new ProcessStartInfo(e.Ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            psi.ArgumentList.Add("-hide_banner"); psi.ArgumentList.Add("-i"); psi.ArgumentList.Add(last.file);
            using (var pr = Process.Start(psi)!) { string info = pr.StandardError.ReadToEnd(); pr.WaitForExit();
                Check(info.Contains("Video: h264"), $"posted clip is H.264 (recording uses {e.Encoder})"); }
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

        // 6b. the player's own threshold: -20 dB; talk at -30 never fires, 0.5 s at -15 fires once
        int tf = 0; double tAt = -1;
        var thd = new ThresholdDetector(-20, t => { tf++; tAt = t; });
        tt = 0;
        for (int i = 0; i < 200; i++) { thd.Feed(tt, -30 + rnd.NextDouble() * 6); tt += 0.05; }
        int tq = tf;
        for (int i = 0; i < 10; i++) { thd.Feed(tt, -15); tt += 0.05; }
        for (int i = 0; i < 40; i++) { thd.Feed(tt, -30); tt += 0.05; }
        Check(tq == 0 && tf == 1 && Math.Abs(tAt - 10) < 0.06, $"threshold detector: {tq} under the line, {tf} over it at {tAt:F2} s");
        Check(ClipTools.DiscordUserName("My Discord name") == "" && ClipTools.DiscordUserName(" Steef ") == "Steef", "post names Discord would refuse are left out");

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

    /// <summary>0.3 features against SyncTarget with a 20 s buffer: audio-only saves (tracks / mixed), audio export, a forward
    /// recording longer than the buffer (game path), a non-game window (own capture, cursor, its sound), a still window (Notepad),
    /// and how much sound is kept without a game (off / on).</summary>
    static async Task RecordTestAsync(List<string> args, Action<string> say)
    {
        string dir = AppSettings.DataFolder;
        int pass = 0, fail = 0;
        void Check(bool ok, string what) { if (ok) pass++; else fail++; say($"{(ok ? "PASS" : "FAIL")}  {what}"); }
        var s = new AppSettings
        {
            BufferFolder = Path.Combine(dir, "buffer"), ClipFolder = Path.Combine(dir, "clips"),
            CaptureMode = "pinned", PinnedExe = Arg(args, "--exe", "SyncTarget.exe"), BufferSeconds = 20,
            // The "voice chat app" is SyncTarget itself here, so the Discord audio key has something loud to record.
            VoiceTrack = true, VoiceApp = Arg(args, "--exe", "SyncTarget.exe"), SpeakLength = false, Volume = 20, HighlightSuggestions = false,
            KeepAudioWithoutGame = false, AudioFormat = "tracks",
            // Scroll Lock is never held during the test: the mic track must stay silent (no open mic, ever).
            PttKey = "Scroll", ClipAudio = "game+discord",
        };
        using var e = new Engine(s);
        var sw = Stopwatch.StartNew();
        e.Start();
        while (!e.Status.StartsWith("Recording") && sw.Elapsed.TotalSeconds < 15) await Task.Delay(200);
        Check(e.Status.StartsWith("Recording"), $"recording ({e.Status})");
        await Task.Delay(25000);
        string ff = e.Ffmpeg;
        string Desc(string p) { var i = ClipTools.Probe(ff, p); return $"{Path.GetFileName(p)}: {i.Seconds:F1} s, {i.Width}x{i.Height}, {i.AudioTracks} audio [{string.Join(", ", i.TrackNames)}]"; }
        double MaxDb(string p, int track = 0)
        {
            var psi = new ProcessStartInfo(ff) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var x in new[] { "-hide_banner", "-i", p, "-map", $"0:a:{track}", "-af", "volumedetect", "-f", "null", "-" }) psi.ArgumentList.Add(x);
            using var pr = Process.Start(psi)!; string err = pr.StandardError.ReadToEnd(); pr.WaitForExit();
            var m = System.Text.RegularExpressions.Regex.Match(err, @"max_volume: (-?[\d.]+) dB");
            return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -999;
        }

        // 1. audio only
        var a1 = await e.SaveAudioAsync(Clock.Now, 10);
        var i1 = a1.Ok ? ClipTools.Probe(ff, a1.Path) : null;
        Check(a1.Ok && a1.Path.EndsWith(".m4a") && i1!.Width == 0 && i1.AudioTracks == 1 && i1.TrackNames[0].EndsWith("voice chat") && Math.Abs(i1.Seconds - 10) < 0.6,
              "Discord audio key, .m4a, voice chat only: " + (a1.Ok ? Desc(a1.Path) : a1.Message));
        if (a1.Ok) Check(MaxDb(a1.Path) > -45, $"Discord audio key is not silent: max {MaxDb(a1.Path):F1} dB");
        s.AudioFormat = "mixed";
        var a2 = await e.SaveAudioAsync(Clock.Now, 10);
        var i2 = a2.Ok ? ClipTools.Probe(ff, a2.Path) : null;
        Check(a2.Ok && a2.Path.EndsWith(".mp3") && i2!.AudioTracks == 1 && Math.Abs(i2.Seconds - 10) < 0.6 && MaxDb(a2.Path) > -45, "Discord audio key, .mp3: " + (a2.Ok ? Desc(a2.Path) : a2.Message));
        // 2. export the sound of a clip
        var c = await e.SaveAsync(Clock.Now, 10);
        var x1 = ClipTools.ExportAudio(ff, c.Path, false);
        var x2 = ClipTools.ExportAudio(ff, c.Path, true);
        Check(x1.ok && ClipTools.Probe(ff, x1.path) is { Width: 0, AudioTracks: 3 } xi && xi.TrackNames[0] == "Game" && xi.TrackNames[1] == "Discord chat", "export tracks: " + (x1.ok ? Desc(x1.path) : x1.msg));
        Check(x2.ok && x2.path.EndsWith(".mp3") && ClipTools.Probe(ff, x2.path).AudioTracks == 1, "export mixed: " + (x2.ok ? Desc(x2.path) : x2.msg));
        // 2b. no open mic: push-to-talk not held, so track 3 is silence; "Game sound only" keeps just the game.
        var ci = ClipTools.Probe(ff, c.Path);
        double micDb = ci.AudioTracks == 3 ? MaxDb(c.Path, 2) : 0;
        Check(ci.AudioTracks == 3 && ci.TrackNames[2] == "You (push-to-talk)" && micDb < -80, $"mic only with push-to-talk held: track 3 max {micDb:F1} dB ({Desc(c.Path)})");
        s.ClipAudio = "game";
        var g = await e.SaveAsync(Clock.Now, 10);
        s.ClipAudio = "game+discord";
        Check(g.Ok && ClipTools.Probe(ff, g.Path) is { AudioTracks: 1 } gi && gi.TrackNames[0] == "Game" && MaxDb(g.Path) > -45, "game sound only: " + (g.Ok ? Desc(g.Path) : g.Message));
        // 2c. clips window: chosen tracks for playback and export
        var p1 = ClipTools.ExportParts(ff, c.Path, true, new[] { 0, 1 }, false);
        Check(p1.ok && ClipTools.Probe(ff, p1.path) is { AudioTracks: 2, Width: > 0 } pi1 && pi1.TrackNames[1] == "Discord chat", "export picture + game + Discord, separate: " + (p1.ok ? Desc(p1.path) : p1.msg));
        var p2 = ClipTools.ExportParts(ff, c.Path, true, new[] { 0, 1 }, true);
        Check(p2.ok && ClipTools.Probe(ff, p2.path) is { AudioTracks: 1, Width: > 0 } && MaxDb(p2.path) > -45, "export picture + game + Discord, mixed: " + (p2.ok ? Desc(p2.path) : p2.msg));
        var p3 = ClipTools.ExportParts(ff, c.Path, false, new[] { 1 }, true);
        Check(p3.ok && p3.path.EndsWith(".mp3") && ClipTools.Probe(ff, p3.path) is { AudioTracks: 1, Width: 0 }, "export Discord only, no picture: " + (p3.ok ? Desc(p3.path) : p3.msg));
        var p4 = ClipTools.ExportParts(ff, c.Path, true, Array.Empty<int>(), true);
        Check(p4.ok && ClipTools.Probe(ff, p4.path) is { AudioTracks: 0, Width: > 0 }, "export picture only: " + (p4.ok ? Desc(p4.path) : p4.msg));
        var pv = ClipTools.Preview(ff, c.Path, true, new[] { 1, 2 });
        Check(pv.ok && ClipTools.Probe(ff, pv.path) is { AudioTracks: 1, Width: > 0 }, "playback copy with the ticked tracks mixed: " + (pv.ok ? Desc(pv.path) : pv.msg));
        if (pv.ok) File.Delete(pv.path);

        // 3. forward recording of the game in the buffer, longer than the 20 s buffer
        var target = Native.Windows().Where(w => string.Equals(w.Exe, s.PinnedExe, StringComparison.OrdinalIgnoreCase)).OrderByDescending(w => w.Width * w.Height).First();
        var done = new System.Threading.SemaphoreSlim(0); ClipResult? last = null;
        e.ClipFinished += r => { last = r; done.Release(); };
        e.RecordToggle(target.Hwnd);
        Check(e.IsRecording, $"forward recording started on {e.RecordingName}");
        await Task.Delay(35000);
        e.RecordToggle(null);
        await done.WaitAsync(TimeSpan.FromSeconds(60));
        Check(last is { Ok: true } && Math.Abs(last.Seconds - 35) < 2, "game forward recording, 35 s with a 20 s buffer: " + (last?.Ok == true ? Desc(last.Path) : last?.Message));
        say($"      measure: {last?.Path}");

        // 4. the same window as a non-game window (engine paused): own capture with the cursor, its sound on track 1
        e.Paused = true;
        await Task.Delay(1500);
        e.RecordToggle(target.Hwnd);
        await Task.Delay(15000);
        e.RecordToggle(null);
        await done.WaitAsync(TimeSpan.FromSeconds(60));
        var wi = last?.Ok == true ? ClipTools.Probe(ff, last.Path) : null;
        Check(wi != null && Math.Abs(wi.Seconds - 15) < 2 && wi.TrackNames.FirstOrDefault() == "Everything you hear" && wi.AudioTracks == 3, "window forward recording, all audio: " + (wi != null ? Desc(last!.Path) : last?.Message));
        say($"      measure: {last?.Path}");

        // 5. a still window: one of our own (never someone else's app: it could show their documents)
        var still = new System.Windows.Window
        {
            Title = "EsteefCap still-window test", Width = 640, Height = 360, Left = 80, Top = 80, ShowActivated = false,
            Background = System.Windows.Media.Brushes.DimGray,
            Content = new System.Windows.Controls.TextBlock { Text = "This window does not change.", FontSize = 28, Margin = new System.Windows.Thickness(30) },
        };
        still.Show();
        await Task.Delay(1500);
        var sh = new System.Windows.Interop.WindowInteropHelper(still).Handle;
        e.RecordToggle(sh);
        await Task.Delay(8000);
        e.RecordToggle(null);
        await done.WaitAsync(TimeSpan.FromSeconds(60));
        Check(last is { Ok: true } && Math.Abs(last.Seconds - 8) < 2, "still window: " + (last?.Ok == true ? Desc(last.Path) : last?.Message));
        still.Close();

        // 5b. the whole screen (what "on the desktop" records). It shows the tester's screen, so the file is only
        // measured and then deleted at once.
        e.RecordToggle(IntPtr.Zero);
        await Task.Delay(4000);
        e.RecordToggle(null);
        await done.WaitAsync(TimeSpan.FromSeconds(60));
        if (last is { Ok: true })
        {
            var di = ClipTools.Probe(ff, last.Path);
            Check(Math.Abs(di.Seconds - 4) < 1.5 && di.Width >= 640 && di.TrackNames.FirstOrDefault() == "Everything you hear" && di.AudioTracks == 3,
                  $"whole screen: {di.Seconds:F1} s, {di.Width}x{di.Height}, [{string.Join(", ", di.TrackNames)}] (file deleted)");
            try { File.Delete(last.Path); } catch { }
        }
        else Check(false, "whole screen: " + last?.Message);

        // 6. sound without a game: off = only the last ~10 s; on = the buffer
        while (e.OldestBuffered < double.PositiveInfinity && sw.Elapsed.TotalMinutes < 5) await Task.Delay(1000);
        await Task.Delay(3000);
        var n1 = await e.SaveAudioAsync(Clock.Now, 20);
        Check(n1.Ok && n1.Seconds < 13, $"no game, keep off: asked 20 s, got {n1.Seconds:F1} s");
        s.KeepAudioWithoutGame = true;
        await Task.Delay(22000);
        var n2 = await e.SaveAudioAsync(Clock.Now, 20);
        Check(n2.Ok && n2.Seconds > 19, $"no game, keep on: asked 20 s, got {n2.Seconds:F1} s");

        say($"record test: {pass} passed, {fail} failed");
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
            ($"{wake}, audio clip", "audio", 0),
            ($"{wake}, audio clip one minute", "audio", 60),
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
