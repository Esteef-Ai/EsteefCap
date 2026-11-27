"""EsteefCap phase 0: record a window + separate audio tracks into 1 s chunks.

    python rec.py --exe Game.exe --seconds 60 --mic "<mic name>" --voice Discord.exe --clip game.mp4
    python rec.py --title EsteefCapSync --seconds 20            (test windows)
    python rec.py --list                                       (windows with a title, and audio devices)

Track order: game, then voice (if --voice), then mic (if --mic), then system (if --system).
Chunks land in buf/, logs in rec_*.log. With --clip, the chunks are joined into an MP4
and a short report is printed.
"""
import io
import argparse, ctypes, ctypes.wintypes as wt, json, os, re, shutil, subprocess, sys, time

sys.stdout.reconfigure(encoding="utf-8", errors="replace")
HERE = os.path.dirname(os.path.abspath(__file__))
CAPAUDIO = os.path.join(HERE, "CapAudio", "bin", "Release", "net10.0-windows10.0.19041.0", "CapAudio.exe")
user32 = ctypes.windll.user32
kernel32 = ctypes.windll.kernel32


def exe_of(pid):
    h = kernel32.OpenProcess(0x1000, False, pid)              # PROCESS_QUERY_LIMITED_INFORMATION
    if not h:
        return ""
    buf = ctypes.create_unicode_buffer(1024); n = wt.DWORD(1024)
    ok = kernel32.QueryFullProcessImageNameW(h, 0, buf, ctypes.byref(n))
    kernel32.CloseHandle(h)
    return os.path.basename(buf.value) if ok else ""


def windows():
    """Visible top-level windows with a title: (hwnd, pid, exe, title, width, height)."""
    out = []
    def cb(hwnd, _):
        if not user32.IsWindowVisible(hwnd):
            return True
        n = user32.GetWindowTextLengthW(hwnd)
        if n:
            buf = ctypes.create_unicode_buffer(n + 1); user32.GetWindowTextW(hwnd, buf, n + 1)
            pid = wt.DWORD(); user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
            r = wt.RECT(); user32.GetClientRect(hwnd, ctypes.byref(r))
            out.append((hwnd, pid.value, exe_of(pid.value), buf.value, r.right, r.bottom))
        return True
    user32.EnumWindows(ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)(cb), 0)
    return out


def root_pid(exe):
    """The top process of an app's process tree (e.g. Discord runs several Discord.exe)."""
    ps = subprocess.run(["powershell", "-NoProfile", "-Command",
                         f"Get-CimInstance Win32_Process -Filter \"name='{exe}'\" | Select-Object ProcessId,ParentProcessId | ConvertTo-Json"],
                        capture_output=True, text=True).stdout.strip()
    if not ps:
        return None
    rows = json.loads(ps); rows = rows if isinstance(rows, list) else [rows]
    pids = {r["ProcessId"] for r in rows}
    roots = [r["ProcessId"] for r in rows if r["ParentProcessId"] not in pids]
    return roots[0] if roots else rows[0]["ProcessId"]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--title", help="exact window title")
    ap.add_argument("--exe", help="game exe name, e.g. Game.exe (largest window of that exe)")
    ap.add_argument("--seconds", type=float, default=60)
    ap.add_argument("--fps", type=int, default=60)
    ap.add_argument("--bitrate", default="40M")
    ap.add_argument("--codec", default="h264_nvenc")
    ap.add_argument("--capture", default="gfxcapture", choices=["gfxcapture", "ddagrab"])
    ap.add_argument("--cpu-copy", action="store_true", help="old path: copy frames through system memory")
    ap.add_argument("--mic", nargs="?", const="", help="record a mic; optional name part, e.g. \"Headset\"")
    ap.add_argument("--voice", help="voice chat exe for its own track, e.g. Discord.exe")
    ap.add_argument("--system", action="store_true", help="also record the whole output mix")
    ap.add_argument("--clip", help="join the chunks into this MP4 and print a report")
    ap.add_argument("--delay", type=float, default=0, help="seconds to wait before recording (time to get into the game)")
    ap.add_argument("--list", action="store_true")
    ap.add_argument("--out", default=os.path.join(HERE, "buf"))
    a = ap.parse_args()

    if a.list:
        print("Windows (exe | size | title):")
        for h, pid, exe, title, w, ht in sorted(windows(), key=lambda x: -x[4] * x[5]):
            if w * ht > 0:
                print(f"  {exe:28} {w:>5}x{ht:<5} {title[:70]}")
        subprocess.run([CAPAUDIO, "--list"])
        return

    gpu = subprocess.Popen(["nvidia-smi", "--query-gpu=timestamp,utilization.gpu,utilization.encoder,clocks.gr",
                            "--format=csv,noheader", "-lms", "1000"], stdout=open(os.path.join(HERE, "rec_gpu.log"), "w"))
    if a.delay:
        print(f"waiting {a.delay:.0f} s - get into the game; two high beeps = recording, one low beep = done", flush=True)
        time.sleep(a.delay)
    wins = windows()
    if a.title:
        cand = [w for w in wins if w[3] == a.title]
    elif a.exe:
        cand = sorted([w for w in wins if w[2].lower() == a.exe.lower()], key=lambda x: -x[4] * x[5])
    else:
        sys.exit("give --exe or --title (see --list)")
    if not cand:
        sys.exit("window not found (see --list)")
    hwnd, pid, exe, title, w, h = cand[0]
    print(f"capturing: {exe} pid {pid}, {w}x{h}, \"{title}\"")

    tracks = [("game", ["--pid", str(pid)])]
    if a.voice:
        vp = root_pid(a.voice)
        if vp: tracks.append(("voice", ["--pid", str(vp)])); print(f"voice: {a.voice} pid {vp}")
        else: print(f"voice: {a.voice} is not running, no voice track")
    if a.mic is not None:
        tracks.append(("mic", ["--mic"] + ([a.mic] if a.mic else [])))
    if a.system:
        tracks.append(("system", ["--system"]))

    shutil.rmtree(a.out, ignore_errors=True); os.makedirs(a.out)
    t0 = time.time_ns() // 1000          # shared start, unix microseconds
    open(os.path.join(HERE, "t0.txt"), "w").write(str(t0))
    procs = []
    for name, extra in tracks:
        log = open(os.path.join(HERE, f"rec_{name}.log"), "w")
        procs.append(subprocess.Popen([CAPAUDIO, *extra, "--pipe", f"esteefcap_{name}", "--t0", str(t0)], stderr=log, stdout=log))
    time.sleep(1.0)

    # Video stamps: Windows capture spacing, anchored to the least-delayed frame on the shared clock.
    stamp = (f"setpts='if(isnan(PREV_OUTPTS),(RTCTIME-{t0})/(TB*1000000),"
             f"min((RTCTIME-{t0})/(TB*1000000),PREV_OUTPTS+PTS-PREV_INPTS))'")
    tail = ",hwdownload,format=bgra" if a.cpu_copy else ""
    if a.capture == "gfxcapture":
        vsrc = f"gfxcapture=hwnd={hwnd}:max_framerate={a.fps}:capture_cursor=0:width=-2:height=-2,{stamp}{tail}[v]"
    else:
        r = wt.RECT(); user32.GetClientRect(hwnd, ctypes.byref(r)); p = wt.POINT(0, 0); user32.ClientToScreen(hwnd, ctypes.byref(p))
        vsrc = (f"ddagrab=output_idx=0:framerate={a.fps}:offset_x={p.x}:offset_y={p.y}:"
                f"video_size={r.right // 2 * 2}x{r.bottom // 2 * 2}:draw_mouse=0,{stamp}{tail}[v]")
    cmd = ["ffmpeg", "-hide_banner", "-loglevel", "info", "-y", "-copyts"]
    for name, _ in tracks:
        cmd += ["-thread_queue_size", "4096", "-f", "f32le", "-ar", "48000", "-ac", "2", "-i", rf"\\.\pipe\esteefcap_{name}"]
    cmd += ["-filter_complex", vsrc, "-map", "[v]"]
    for i, _ in enumerate(tracks):
        cmd += ["-map", f"{i}:a"]
    cmd += ["-c:v", a.codec, "-preset", "p4", "-rc", "vbr", "-b:v", a.bitrate, "-g", str(a.fps),
            "-forced-idr", "1", "-force_key_frames", "expr:gte(t,n_forced*1)"]
    if a.cpu_copy:
        cmd += ["-pix_fmt", "yuv420p"]
    cmd += ["-c:a", "aac", "-b:a", "160k"]
    for i, (name, _) in enumerate(tracks):
        cmd += [f"-metadata:s:a:{i}", f"title={name}"]
    cmd += ["-f", "segment", "-segment_time", "1", "-segment_format", "mpegts", "-reset_timestamps", "0",
            os.path.join(a.out, "c_%06d.ts")]

    flog = open(os.path.join(HERE, "rec_ffmpeg.log"), "w")
    import winsound
    open(os.path.join(HERE, "rec_marks.log"), "w").write(f"start {time.strftime('%H:%M:%S')}" + chr(10))
    winsound.Beep(1500, 150); winsound.Beep(1500, 150)
    t_start = time.time()
    ff = subprocess.Popen(cmd, stdin=subprocess.PIPE, stderr=flog, stdout=flog)
    print(f"recording {a.seconds:.0f} s ...", flush=True)
    try:
        while time.time() - t_start < a.seconds and ff.poll() is None:
            time.sleep(0.5)
    finally:
        if ff.poll() is None:
            ff.stdin.write(b"q"); ff.stdin.flush()
            try: ff.wait(15)
            except subprocess.TimeoutExpired: ff.kill()
        for p in procs:
            try: p.wait(5)
            except subprocess.TimeoutExpired: p.kill()
    open(os.path.join(HERE, "rec_marks.log"), "a").write(f"stop {time.strftime('%H:%M:%S')}" + chr(10))
    winsound.Beep(500, 400)
    time.sleep(10); gpu.terminate()              # 10 s of "after" GPU samples
    chunks = sorted(f for f in os.listdir(a.out) if f.endswith(".ts"))
    print(f"ffmpeg exit {ff.returncode}, {len(chunks)} chunks in {time.time() - t_start:.1f} s")
    if a.clip:
        report(a, tracks, chunks)


def report(a, tracks, chunks):
    joined = os.path.join(HERE, "joined.ts")
    with open(joined, "wb") as o:
        for c in chunks:
            with open(os.path.join(a.out, c), "rb") as i: shutil.copyfileobj(i, o)
    t = time.time()
    subprocess.run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-copyts", "-i", joined, "-map", "0", "-c", "copy", a.clip])
    save_s = time.time() - t
    log = open(os.path.join(HERE, "rec_ffmpeg.log"), errors="replace").read()
    dup = re.findall(r"dup=(\d+)", log); frames = re.findall(r"frame=\s*(\d+)", log)
    lost = "Capture item closed" in log
    print(f"\nclip: {os.path.abspath(a.clip)}  ({os.path.getsize(a.clip) / 1e6:.0f} MB, remux {save_s:.1f} s)")
    if frames:
        f, d = int(frames[-1]), int(dup[-1]) if dup else 0
        print(f"video: {f} frames, {d} duplicates ({100 * d / max(f, 1):.0f}% = the game drew no new frame)")
    if lost:
        print("WARNING: the capture lost the window during the recording")
    probe = json.loads(subprocess.run(["ffprobe", "-v", "error", "-show_entries", "stream=index,codec_type,width,height",
                                       "-of", "json", a.clip], capture_output=True, text=True).stdout)["streams"]
    v = next(s for s in probe if s["codec_type"] == "video")
    print(f"size: {v['width']}x{v['height']}")
    for i, (name, _) in enumerate(tracks):
        out = subprocess.run(["ffmpeg", "-hide_banner", "-i", a.clip, "-map", f"0:a:{i}", "-af", "volumedetect", "-f", "null", "-"],
                             capture_output=True, text=True).stderr
        mean = re.search(r"mean_volume: (-?[\d.]+)", out); peak = re.search(r"max_volume: (-?[\d.]+)", out)
        verdict = "SILENT" if mean and float(mean.group(1)) < -80 else "has sound"
        print(f"track {i + 1} {name:6}: mean {mean.group(1) if mean else '?'} dB, peak {peak.group(1) if peak else '?'} dB  -> {verdict}")


if __name__ == "__main__":
    main()
