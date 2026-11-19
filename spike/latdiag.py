"""Per-frame: Windows capture spacing vs wall-clock pull time. Shows how late ffmpeg pulls frames."""
import subprocess, sys, time, numpy as np
secs = float(sys.argv[1]) if len(sys.argv) > 1 else 15
t0 = time.time_ns() // 1000
fc = ("gfxcapture=window_title=^EsteefCapTarget$:capture_cursor=0,hwdownload,format=bgra,scale=16:16,split[a][b];"
      f"[a]setpts='(RTCTIME-{t0})/(TB*1000000)'[w];[b]null[q]")
cmd = ["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-copyts", "-filter_complex", fc,
       "-map", "[w]", "-fps_mode", "passthrough", "-t", str(secs + 2), "-f", "framecrc", "wall.txt",
       "-map", "[q]", "-fps_mode", "passthrough", "-t", str(secs), "-f", "framecrc", "qpc.txt"]
subprocess.run(cmd, timeout=secs + 60)
def read(p):
    rows = [l.split(",") for l in open(p) if l[0] != "#"]
    tb = [l for l in open(p) if l.startswith("#tb")][0].split(":")[1].strip().split("/")
    return np.array([int(r[2]) for r in rows]) * int(tb[0]) / int(tb[1])
w, q = read("wall.txt"), read("qpc.txt")
n = min(len(w), len(q)); d = (w[:n] - q[:n]) * 1000
lat = d - d.min()
print(f"{n} frames; pull delay after the least-delayed frame: first {lat[0]:.0f} ms, "
      f"median {np.median(lat):.1f}, p90 {np.percentile(lat,90):.1f}, max {lat.max():.0f}")
print("first 20 (ms):", np.round(lat[:20]).astype(int).tolist())
print("frame at which delay first < 5 ms:", int(np.argmax(lat < 5)))
