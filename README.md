# EsteefCap

**Retroactive game clipping that lets you choose the clip length when you press the key.** By Esteef.Ai.

EsteefCap records your game window into a rolling buffer and saves what *already happened*:

- **Tap key** (default **Ctrl+F9**): one tap = 15 s, two taps = 30 s, three = 45 s… up to your buffer length. The clip ends at your **first** tap, so the time you spend tapping is never lost.
- **Fixed keys** (defaults **Ctrl+F10** = last 60 s, **Ctrl+F11** = last 5 min). Add as many as you like.
- **Extend key** (default **Ctrl+F12**): saved too little? Press it within 30 s of a save, and the last clip gets one step longer *backwards*. Its end stays the same and the file is replaced.
- **Separate audio tracks:** game, voice chat (Discord by default) and mic, each its own track, so you can mute yourself afterwards.
- **No overlay:** you hear a tick per key press, then a chime (and optionally the length, spoken). Nothing is drawn over or injected into the game. Capture uses Windows Graphics Capture; hotkeys use `RegisterHotKey`.
- **NVIDIA NVENC** hardware encoding (H.264 / HEVC / AV1). Support for AMD is planned.

## Status

**Phase 1 (first working app), November 2026.** Tested on Windows 11 with an RTX 5070 Ti:

| Check | Result |
|---|---|
| Sound vs picture in saved clips | +4 to +17 ms (under one frame at 60 fps), also in long sessions since 0.1.2 |
| Tap clip ends at the first tap | within 31–34 ms |
| Save time | 1–1.5 s for a 10–25 s clip; a 10 min clip remuxes in about 1.4 s |
| Real game (Civilization VII, 2560×1440) | game still at 237–252 FPS while recording, NVENC 15% |

Design and measurements: [DESIGN.md](DESIGN.md), [spike/RESULTS.md](spike/RESULTS.md).

## Try it

**Testers: download `EsteefCap-<version>-portable.zip` from [Releases](https://github.com/Esteef-Ai/EsteefCap/releases), unzip, and follow [TESTING.md](TESTING.md)** (setup, keys, and how to send logs).

Needs Windows 10 2004+ / 11 and an NVIDIA GPU. The zip includes .NET (inside the exe) and an LGPL build of ffmpeg 9 (the `ffmpeg` folder; see `THIRD-PARTY-NOTICES.txt`, with the matching FFmpeg source attached to each release).

EsteefCap lives in the system tray. The first start opens the settings window. Double-click the tray icon to open it again. **Right-click the tray icon, then Logs** to save the logs as a zip on your Desktop, or to open the log file or folder.

- Games that run **full screen** are picked up automatically. Games in a **window** must be added once under *Capture → Games*.
- The buffer is cleared whenever you save settings.
- Settings and a log are in `%APPDATA%\EsteefCap`. The buffer defaults to `%LOCALAPPDATA%\EsteefCap\buffer`; keep it on an SSD.

## Build it

Needs the .NET 10 SDK, Python, and an LGPL **shared** FFmpeg build (8+, with `gfxcapture` and NVENC) from [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds/releases) plus its matching source:

```
python packaging/package.py --ffmpeg <unzipped ffmpeg-*-win64-lgpl-shared-* folder> --source <ffmpeg source .tar.gz>
```

This publishes the self-contained exe and writes `release/EsteefCap-<version>-portable.zip` (exe, `ffmpeg` folder, README.txt, THIRD-PARTY-NOTICES.txt). It refuses a non-LGPL ffmpeg. Attach the zip **and** the FFmpeg source tarball to the GitHub release. `src/EsteefCap/make_icon.py` redraws the icon (Pillow).

## Test without playing

`EsteefCap.exe --selftest --data <folder> --exe <program.exe>` records a window, makes a fixed clip, a tap clip and an extended clip, and writes `<folder>\selftest.txt`. With `spike\SyncTarget` as the window, `python spike/measure.py <clip>` measures sync.
