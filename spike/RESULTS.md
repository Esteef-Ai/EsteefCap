# Phase 0 results (2026-11-19)

Test PC: RTX 5070 Ti (driver 621.14), 16 threads, Windows 11, ffmpeg 8.1.1, .NET 10.0.404, NAudio 3.3.0.
Test windows: `target.bat` (ffplay) and `SyncTarget` (a C# window whose flash follows the sound card's play position).

## Verdict

| Criterion | Result |
|---|---|
| Audio drift < 1 frame over 10 min | **Pass.** 0.02 ms/min over 600 s; 601 of 601 flashes matched; the audio tool lost no packets (60,003 packets, 0 late) |
| A/V offset stays the same between recordings | **Pass.** +9, +13, +14, +11, +17 ms (sound slightly late, under one frame at 60 fps) |
| Save < 1 s | **Pass** for normal clips: 10 s = 0.4 s; 10 min (1.3 GB) = 1.4 s without `+faststart` (59 s with it) |
| CPU / encoder cost | 720p60: ffmpeg 17% of one core with a CPU copy, **4% GPU-only**; NVENC 2–4%; audio tool ~0% |
| Capture methods | `gfxcapture` (window) and `ddagrab` (desktop cropped to the window) both work |
| Real game: clip, FPS cost, exclusive fullscreen | **Not yet tested.** Needs a game played while recording |

## What we learned (each one changes the design)

1. **Don't use ffmpeg's concat demuxer to join chunks.** It shifts each chunk by that chunk's length. Audio packets run about 40 ms past the video in every chunk, so audio slid about 35 ms per second. Joining the chunk bytes keeps their continuous timestamps.
2. **Join into a temp file, not a pipe.** Piping 30 chunks into ffmpeg took 5.6 s; the file took 0.4 s.
3. **Capture sources restart time at zero.** `gfxcapture` and `ddagrab` both subtract their first frame's time, and audio pipes start at zero when ffmpeg opens them, so the offset changed by up to 300 ms between recordings. The fix is a shared start moment T0:
   - The audio tool places packets by their QPC timestamps on a timeline that starts at T0.
   - Video uses `setpts=min(RTCTIME−T0, previous + capture spacing)`.
   - Frames are stamped 26 ms after they appear (about 1.5 refreshes); audio is stamped about 93 ms after a game hands it to Windows (output path). Net: sound is +13 ms late on average.
4. **ffplay is not a precise sync reference.** It lets its own picture and sound wander up to 100 ms apart. That made our runs look 100 ms apart when they weren't. Use `SyncTarget` for sync tests.
5. **Measure on the recording's own timeline.** Decoding an MP4 without `-copyts`, and letting ffmpeg enforce a constant frame rate on raw output, produced a fake −256 ms offset. `measure.py` now uses `-copyts` and `-fps_mode passthrough`.
6. **Send `gfxcapture` frames straight to NVENC.** It accepts the GPU frames directly. Dropping `hwdownload` cuts ffmpeg's CPU about 4× at the same output.
7. **Skip `+faststart`.** It rewrites the whole file a second time. Offer "make web-ready" as a separate background step.
8. **Put the buffer on an SSD.** On this PC, I: is a laptop HDD: a plain 1.3 GB copy took 57 s there. The buffer writes all the time.
9. **`gfxcapture` only emits a frame when the window changes**, so ffmpeg fills the gaps with duplicate frames to keep 60 fps (about 20% duplicates for the ffplay window). That's normal for a constant-frame-rate file.

## Still open for phase 0
- Record a real game (borderless and exclusive fullscreen) with game + voice + mic tracks, and check the clip by eye.
- Measure the FPS cost in a demanding game at 1440p.
- The mic track recorded silence (−91 dB). The default capture device may be a muted or unused mic; phase 1 needs a mic picker anyway.
