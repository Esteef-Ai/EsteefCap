# EsteefCap

**Retroactive game clipping that lets you choose the clip length when you press the key.** By Esteef.Ai.

EsteefCap records your game window into a rolling buffer and saves what *already happened*:

- **Tap key** (default **Ctrl+F9**): one tap = 15 s, two taps = 30 s, three = 45 s… up to your buffer length. The clip ends at your **first** tap, so the time you spend tapping is never lost.
- **Fixed keys** (defaults **Ctrl+F10** = last 60 s, **Ctrl+F11** = last 5 min). Add as many as you like.
- **Extend key** (default **Ctrl+F12**): saved too little? Press it within 30 s of a save, and the last clip gets one step longer *backwards*. Its end stays the same and the file is replaced.
- **Separate audio tracks:** game, voice chat (Discord by default) and mic, each its own track, so you can mute yourself afterwards.
- **No overlay:** you hear a tick per key press, then a chime (and optionally the length, spoken). Nothing is drawn over or injected into the game. Capture uses Windows Graphics Capture; hotkeys use `RegisterHotKey`.
- **Audio-only keys** (default **Ctrl+Shift+F10** = last 60 s of sound): separate tracks in an .m4a, or everything mixed into an .mp3. Optionally keeps voice chat and mic while no game is running, to save a Discord conversation.
- **Record from now** (default **Ctrl+F7**): press to start recording the window in front (the whole screen on the desktop), press again to stop. Any length. Games without the mouse pointer, other windows with it, plus the window's own sound. The tray icon gets a red dot while recording.
- **Bookmark key** (default **Ctrl+F8**): marks the moment without saving; pick it later in *Clips and moments*.
- **Voice commands** (optional, off by default): "Cap, clip that", "Cap, clip one minute", "Cap, clip and share", "Cap, extend that", "Cap, mark that". Mic only, recognised offline by Windows, and the clip ends where you *started* speaking.
- **Clips and moments window** (double-click the tray icon): thumbnails, play, trim, rename, copy to clipboard, delete to the Recycle Bin, export the sound only, bookmarks and **loud-moment suggestions** (laughing or shouting on your mic or in voice chat) ready to save.
- **Share to Discord** in one step through a channel webhook: shrunk to fit the upload limit, all audio mixed into one track. A *clip and share* key and voice command do it straight from the game.
- **Vertical 9:16** (left, centre or right crop) for Shorts/TikTok, and *Send to ClipMint* when ClipMint is installed.
- **Encoders:** NVIDIA NVENC (H.264 / HEVC / AV1), AMD AMF, Intel Quick Sync, or Windows Media Foundation, picked automatically. Per-game FPS, quality or *never record*.
- **Updates from the tray**, and *Start with Windows*.

## Status

**0.3.0, December 2026** (pre-release). Tested on Windows 11 with an RTX 5070 Ti:

| Check | Result |
|---|---|
| Sound vs picture in saved clips | +4 to +17 ms (under one frame at 60 fps), also in long sessions since 0.1.2 |
| Tap clip ends at the first tap | within 31–34 ms |
| Save time | 1–1.5 s for a 10–25 s clip; a 10 min clip remuxes in about 1.4 s |
| Real game (Civilization VII, 2560×1440) | game still at 237–252 FPS while recording, NVENC 15% |
| Voice commands (test script, 11 phrases) | 11/11 recognised, speech start timed within 20–45 ms |
| Features self-test (moments, voice, Discord with 413 retry, vertical, trim, Recycle Bin, loud detector, startup) | 17/17 |
| Record-from-now and audio self-test (20 s buffer: 35 s game recording, other window, still window, whole screen, audio keys, export, no-game audio) | 12/12; sync +13..+16 ms |

AMD and Intel encoders are written and probed but not yet tested on AMD/Intel hardware: reports welcome.

Design and measurements: [DESIGN.md](DESIGN.md), [spike/RESULTS.md](spike/RESULTS.md).

## Try it

**Testers: download `EsteefCap-<version>-portable.zip` from [Releases](https://github.com/Esteef-Ai/EsteefCap/releases), unzip, and follow [TESTING.md](TESTING.md)** (setup, keys, and how to send logs).

Needs Windows 10 2004+ / 11. NVIDIA is the tested path; AMD, Intel and plain software encoding also work but are less tested. The zip includes .NET (inside the exe) and an LGPL build of ffmpeg 9 (the `ffmpeg` folder; see `THIRD-PARTY-NOTICES.txt`, with the matching FFmpeg source attached to each release).

EsteefCap lives in the system tray. The first start opens the settings window. Double-click the tray icon for *Clips and moments*; right-click it for settings. **Right-click the tray icon, then Logs** to save the logs as a zip on your Desktop, or to open the log file or folder.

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

`EsteefCap.exe --selftest --data <folder> --exe <program.exe>` records a window, makes a fixed clip, a tap clip and an extended clip, and writes `<folder>\selftest.txt`. With `spike\SyncTarget` as the window, `python spike/measure.py <clip>` measures sync and `python spike/endcheck.py <folder>` checks where the tap clip ends.

Add `--record-test` for audio-only saves and recording from now (it opens a still window of its own and records the whole screen for 4 s, deleting that file at once), `--features-test` for the 0.2 features (it runs a fake Discord server on 127.0.0.1), `--voice-test` for the voice grammar (spoken by Windows' own voice into the recogniser), or `--updater-test` (pretends to be 0.1.0 and installs the latest release into `<folder>\fake-install`).
