"""Video latency: real flash times (logged by SyncTarget, unix us) vs their video timestamps in the chunks."""
import subprocess, numpy as np, os
t0 = int(open("t0.txt").read())
log = np.array([int(l) for l in open("SyncTarget/bin/Release/net10.0-windows10.0.19041.0/flashes.log")])
a0 = float(subprocess.run(["ffprobe","-v","error","-select_streams","a:0","-show_entries","stream=start_time","-of","csv=p=0","buf/c_000000.ts"],capture_output=True,text=True).stdout.split()[0])
pts = subprocess.run(["ffprobe","-v","error","-select_streams","v:0","-show_entries","frame=best_effort_timestamp_time","-of","csv=p=0","joined.ts"],capture_output=True,text=True).stdout.split()
pts = np.array([float(p) for p in pts if p not in ("","N/A")])
raw = subprocess.run(["ffmpeg","-v","error","-i","joined.ts","-map","0:v:0","-vf","crop=320:320:0:0,scale=1:1:flags=area,format=gray","-f","rawvideo","-"],capture_output=True).stdout
l = np.frombuffer(raw, np.uint8)[:len(pts)]; pts = pts[:len(l)]
on = l > 128; e = np.flatnonzero(on[1:] & ~on[:-1]) + 1
vid = (pts[e] - a0) * 1e6 + t0                       # unix us of each flash per the video stamps
d = [ (v - log[np.argmin(abs(log - v))]) / 1000 for v in vid ]
d = np.array([x for x in d if abs(x) < 500])
print(f"video stamp minus real flash time: mean {d.mean():.1f} ms, sd {d.std():.1f}, n {len(d)}  {np.round(d[:8]).astype(int).tolist()}")
