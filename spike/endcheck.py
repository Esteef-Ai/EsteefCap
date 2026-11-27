"""Does a tap clip end at the first tap? Uses SyncTarget's flash log (real times) and the self-test's first-tap time.
    python endcheck.py <selftest dir>"""
import sys, glob, re, subprocess, numpy as np, os
d = sys.argv[1]
tap = int(re.search(r"first-tap-unix-us (\d+)", open(os.path.join(d, "selftest.txt")).read()).group(1))
flashes = np.array([int(l) for l in open(os.path.join(os.path.dirname(__file__), "SyncTarget/bin/Release/net10.0-windows10.0.19041.0/flashes.log"))])
clip = sorted(glob.glob(os.path.join(d, "clips", "*", "*.mp4")))[-1]         # the extended tap clip (same end)
pts = subprocess.run(["ffprobe","-v","error","-select_streams","v:0","-show_entries","frame=best_effort_timestamp_time","-of","csv=p=0",clip],capture_output=True,text=True).stdout.split()
pts = np.array([float(p) for p in pts if p not in ("","N/A")])
raw = subprocess.run(["ffmpeg","-v","error","-i",clip,"-map","0:v:0","-fps_mode","passthrough","-vf","crop=320:320:0:0,scale=1:1:flags=area,format=gray","-f","rawvideo","-"],capture_output=True).stdout
l = np.frombuffer(raw, np.uint8)[:len(pts)]; pts = pts[:len(l)]
on = l > 128; e = np.flatnonzero(on[1:] & ~on[:-1]) + 1
last = pts[e[-1]]                                            # last flash onset in the clip (clip time)
dur = float(subprocess.run(["ffprobe","-v","error","-select_streams","v:0","-show_entries","stream=duration","-of","csv=p=0",clip],capture_output=True,text=True).stdout.split()[0])
real = flashes[flashes < tap + 2_000_000]
real_last = real[np.argmin(abs(real - (tap - (dur - last) * 1e6)))]      # that flash's real time
clip_end_real = real_last + (dur - last) * 1e6 - 26_000                   # minus the 26 ms capture delay measured in phase 0
print(f"{os.path.basename(clip)}: clip ends {(clip_end_real - tap)/1000:+.0f} ms from the first tap (duration {dur:.2f}s)")
