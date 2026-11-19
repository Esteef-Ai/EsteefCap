"""A/V offset on the recording's own timeline: decode with -copyts, keep every frame (no CFR fix-ups)."""
import subprocess, sys, numpy as np
clip = sys.argv[1]; track = int(sys.argv[2]) if len(sys.argv) > 2 else 0
def first(entry, sel):
    return float(subprocess.run(["ffprobe","-v","error","-select_streams",sel,"-show_entries",entry,"-of","csv=p=0",clip],capture_output=True,text=True).stdout.split()[0])
pts = subprocess.run(["ffprobe","-v","error","-select_streams","v:0","-show_entries","frame=best_effort_timestamp_time","-of","csv=p=0",clip],capture_output=True,text=True).stdout.split()
pts = np.array([float(p) for p in pts if p not in ("","N/A")])
raw = subprocess.run(["ffmpeg","-v","error","-copyts","-i",clip,"-map","0:v:0","-fps_mode","passthrough","-vf","crop=320:320:0:0,scale=1:1:flags=area,format=gray","-f","rawvideo","-"],capture_output=True).stdout
l = np.frombuffer(raw, np.uint8); n = min(len(l), len(pts)); l, pts = l[:n], pts[:n]
on = l > 128; e = np.flatnonzero(on[1:] & ~on[:-1]) + 1
vid=[]; last=-1e9
for i in e:
    if pts[i]-last > 0.5: vid.append(pts[i]); last=pts[i]
s0 = first("stream=start_time", f"a:{track}")
raw = subprocess.run(["ffmpeg","-v","error","-copyts","-i",clip,"-map",f"0:a:{track}","-ac","1","-ar","48000","-f","f32le","-"],capture_output=True).stdout
x = np.abs(np.frombuffer(raw, np.float32)); env = np.convolve(x, np.ones(48)/48, mode="same")
on = env > 0.3*np.percentile(env, 99.5); e = np.flatnonzero(on[1:] & ~on[:-1]) + 1
aud=[]; last=-1e9
for i in e:
    if i-last > 24000: aud.append(i/48000 + s0); last=i
aud = np.array(aud)
d = np.array([(aud[np.argmin(abs(aud-v))] - v)*1000 for v in vid]); d = d[abs(d) < 400]
t = np.array(vid[:len(d)])
slope = np.polyfit(np.arange(len(d)), d, 1)[0]*60 if len(d) > 2 else 0
print(f"{clip}: {len(vid)} flashes, {len(aud)} beeps; audio-minus-video mean {d.mean():+.1f} ms, sd {d.std():.1f}, drift {slope:+.2f} ms/min")
