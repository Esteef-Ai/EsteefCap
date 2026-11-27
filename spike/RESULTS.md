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
| Real game (Civilization VII, DX12, 2560x1440) | **Pass**, windowed and fullscreen: full picture, no black or frozen frames, all three tracks (game, Discord, mic) recorded. The game ran at 237–252 FPS while recording. GPU busy 95% before vs 92–94% during (the game is uncapped, so the GPU is maxed either way); NVENC 5% → 14–15% |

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

## Real-game test (2026-11-27)

`rec.py --exe Civ7_Win64_DX12_FinalRelease.exe --delay 20 --seconds 90 --mic "<mic name>" --voice Discord.exe --bitrate 40M --clip civ_*.mp4`

| | Windowed 2560x1369 | Fullscreen 2560x1440 |
|---|---|---|
| Chunks / frames | 90 / 5397 | 89 / 5360 |
| Duplicate frames | 12% | 11% |
| Remux of 90 s (421–440 MB) | 1.0 s | 1.2 s |
| GPU busy before / during / after | 95 / 92 / 96% | 96 / 94 / 96% |
| NVENC before / during | 5 / 15% | 5 / 14% |
| Game FPS while recording (owner's overlay) | 252 | 237 |

- An odd window height (1369) is rounded down to 1368 (`gfxcapture width=-2:height=-2`); NVENC needs even sizes.
- The owner's FPS overlay (RTSS-style) is drawn inside the game, so it appears in the clip. Window capture records what the game draws.
- Civ VII's DX12 "Fullscreen" is most likely flip-model borderless, not legacy exclusive fullscreen. A DX9/DX11 exclusive-fullscreen game is still untested.
- `gfxcapture` in ffmpeg 8.1.1 **stalls on a still window** (it sends frames only on change; a static Spotify window gave 1 frame and the encoder never wrote a chunk). Games redraw constantly, but a minimized or alt-tabbed game would stall. Phase 1 needs a keep-alive (newer ffmpeg `dup_frames`, or the app's own).
- The silent mic in the first tests was the wrong device: Windows' default mic is a different headset from the one in use. `CapAudio --mic "<name>"` picks by name; phase 1 needs a mic picker.

## Still open for phase 0
- The owner checks the Civ clips by eye and ear (sync, quality) and reports FPS before vs during.
- Optional: a legacy exclusive-fullscreen game (DX9/DX11).
