"""Audio latency: when SyncTarget handed each beep to Windows (unix us) vs the beep's audio timestamp in the chunks."""
import subprocess, numpy as np
t0 = int(open("t0.txt").read())
log = np.array([int(l) for l in open("SyncTarget/bin/Release/net10.0-windows10.0.19041.0/beeps.log")])
a0 = float(subprocess.run(["ffprobe","-v","error","-select_streams","a:0","-show_entries","stream=start_time","-of","csv=p=0","buf/c_000000.ts"],capture_output=True,text=True).stdout.split()[0])
s0 = float(subprocess.run(["ffprobe","-v","error","-select_streams","a:0","-show_entries","stream=start_time","-of","csv=p=0","joined.ts"],capture_output=True,text=True).stdout.split()[0])
raw = subprocess.run(["ffmpeg","-v","error","-copyts","-i","joined.ts","-map","0:a:0","-ac","1","-ar","48000","-f","f32le","-"],capture_output=True).stdout
x = np.abs(np.frombuffer(raw, np.float32)); env = np.convolve(x, np.ones(48)/48, mode="same")
on = env > 0.3*np.percentile(env, 99.5); e = np.flatnonzero(on[1:] & ~on[:-1]) + 1
keep=[]; last=-1e9
for i in e:
    if i-last > 24000: keep.append(i); last=i
aud = (np.array(keep)/48000 + s0 - a0) * 1e6 + t0
d = np.array([(v - log[np.argmin(abs(log - v))]) / 1000 for v in aud]); d = d[abs(d) < 500]
print(f"audio stamp minus beep hand-off time: mean {d.mean():.1f} ms, sd {d.std():.1f}, n {len(d)}  {np.round(d[:8]).astype(int).tolist()}")
