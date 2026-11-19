"""EsteefCap phase 0: record a window + separate audio tracks into 1 s chunks.

    python rec.py --title EsteefCapTarget --seconds 60 [--mic] [--system] [--codec h264_nvenc]

Game audio comes from CapAudio --pid <pid of the window's process>.
Chunks land in buf/, the ffmpeg log in rec_ffmpeg.log.
"""
import argparse, ctypes, ctypes.wintypes as wt, os, shutil, subprocess, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
CAPAUDIO = os.path.join(HERE, "CapAudio", "bin", "Release", "net10.0-windows10.0.19041.0", "CapAudio.exe")


def find_window_pid(title):
    user32 = ctypes.windll.user32
    found = []
    def cb(hwnd, _):
        n = user32.GetWindowTextLengthW(hwnd)
        if n:
            buf = ctypes.create_unicode_buffer(n + 1)
            user32.GetWindowTextW(hwnd, buf, n + 1)
            if buf.value == title and user32.IsWindowVisible(hwnd):
                pid = wt.DWORD()
                user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
                found.append(pid.value)
        return True
    user32.EnumWindows(ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)(cb), 0)
    return found[0] if found else None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--title", default="EsteefCapTarget")
    ap.add_argument("--seconds", type=float, default=60)
    ap.add_argument("--fps", type=int, default=60)
    ap.add_argument("--bitrate", default="20M")
    ap.add_argument("--codec", default="h264_nvenc")
    ap.add_argument("--capture", default="gfxcapture", choices=["gfxcapture", "ddagrab"])
    ap.add_argument("--mic", action="store_true")
    ap.add_argument("--system", action="store_true")
    ap.add_argument("--out", default=os.path.join(HERE, "buf"))
    a = ap.parse_args()

    pid = find_window_pid(a.title)
    if not pid:
        sys.exit(f"no visible window titled {a.title!r}")
    print(f"window {a.title!r} -> pid {pid}")

    tracks = [("game", ["--pid", str(pid)])]
    if a.mic: tracks.append(("mic", ["--mic"]))
    if a.system: tracks.append(("system", ["--system"]))

    shutil.rmtree(a.out, ignore_errors=True); os.makedirs(a.out)
    t0 = time.time_ns() // 1000          # shared start, unix microseconds
    open(os.path.join(a.out, "..", "t0.txt"), "w").write(str(t0))
    procs = []
    for name, extra in tracks:
        log = open(os.path.join(HERE, f"rec_{name}.log"), "w")
        procs.append(subprocess.Popen([CAPAUDIO, *extra, "--pipe", f"esteefcap_{name}", "--t0", str(t0)], stderr=log, stdout=log))
    time.sleep(1.0)

    if a.capture == "gfxcapture":
        vsrc = f"gfxcapture=window_title=^{a.title}$:max_framerate={a.fps}:capture_cursor=0,setpts='if(isnan(PREV_OUTPTS),(RTCTIME-{t0})/(TB*1000000),min((RTCTIME-{t0})/(TB*1000000),PREV_OUTPTS+PTS-PREV_INPTS))',hwdownload,format=bgra[v]"
    else:
        vsrc = f"ddagrab=output_idx=0:framerate={a.fps},setpts='if(isnan(PREV_OUTPTS),(RTCTIME-{t0})/(TB*1000000),min((RTCTIME-{t0})/(TB*1000000),PREV_OUTPTS+PTS-PREV_INPTS))',hwdownload,format=bgra[v]"
    cmd = ["ffmpeg", "-hide_banner", "-loglevel", "info", "-y", "-copyts"]
    for name, _ in tracks:
        cmd += ["-thread_queue_size", "4096", "-f", "f32le", "-ar", "48000", "-ac", "2", "-i", rf"\\.\pipe\esteefcap_{name}"]
    cmd += ["-filter_complex", vsrc, "-map", "[v]"]
    for i, (name, _) in enumerate(tracks):
        cmd += ["-map", f"{i}:a"]
    cmd += ["-c:v", a.codec, "-preset", "p4", "-rc", "vbr", "-b:v", a.bitrate, "-g", str(a.fps),
            "-forced-idr", "1", "-force_key_frames", "expr:gte(t,n_forced*1)", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "160k"]
    for i, (name, _) in enumerate(tracks):
        cmd += [f"-metadata:s:a:{i}", f"title={name}"]
    cmd += ["-f", "segment", "-segment_time", "1", "-segment_format", "mpegts", "-reset_timestamps", "0",
            os.path.join(a.out, "c_%06d.ts")]

    flog = open(os.path.join(HERE, "rec_ffmpeg.log"), "w")
    t_start = time.time()
    ff = subprocess.Popen(cmd, stdin=subprocess.PIPE, stderr=flog, stdout=flog)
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
    n = len([f for f in os.listdir(a.out) if f.endswith(".ts")])
    print(f"ffmpeg exit {ff.returncode}, {n} chunks in {time.time() - t_start:.1f} s")


if __name__ == "__main__":
    main()
