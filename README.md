# EsteefCap

**Retroactive game clipping that lets you choose the clip length when you press the key.** By Esteef.Ai.

**New here? Read the [user guide](docs/GUIDE.md)**: every feature, with pictures.

![Clips and moments](docs/images/clips.png)

EsteefCap records your game window into a rolling buffer and saves what *already happened*:

- **Tap key** (default **Ctrl+F9**): one tap = 15 s, two taps = 30 s, three = 45 s… up to your buffer length. The clip ends at your **first** tap, so the time you spend tapping is never lost.
- **Fixed keys** (defaults **Ctrl+F10** = last 60 s, **Ctrl+F11** = last 5 min). Add as many as you like.
- **Extend key** (default **Ctrl+F12**): saved too little? Press it within 30 s of a save, and the last clip gets one step longer *backwards*. Its end stays the same and the file is replaced.
- **Game only, or game + Discord chat** (your choice, separate tracks). **Never an open mic:** your own voice is recorded only while your Discord push-to-talk key is held, so clips hold exactly what your friends heard.
- **No overlay:** you hear a tick per key press, then a chime (and optionally the length, spoken). Nothing is drawn over or injected into the game. Capture uses Windows Graphics Capture; hotkeys use `RegisterHotKey`.
- **Discord audio keys** (default **Ctrl+Shift+F10** = last 60 s): a Discord voice recorder for clips of your friends. Saves only what you heard in the voice call (friends, bots, soundboards), never the game or an open mic (you're mixed in only while push-to-talk was held), as .m4a or .mp3. Optionally keeps the voice chat while no game is running. Also by voice: "Cap, audio clip".
- **Record from now** (default **Ctrl+F7**): press to start recording the window in front (the whole screen on the desktop), press again to stop. Any length. The game you're playing is recorded as usual, without the mouse pointer; other windows and the desktop with the pointer and **all audio** (everything you hear, plus Discord chat and your push-to-talk mic on their own tracks). The tray icon gets a red dot while recording.
- **Bookmark key** (default **Ctrl+F8**): marks the moment without saving; pick it later in *Clips and moments*.
- **Voice commands** (optional, off by default): "Cap, clip that", "Cap, clip one minute", "Cap, clip and share", "Cap, extend that", "Cap, mark that", "Cap, audio clip". Mic only, recognised offline by Windows, and the clip ends where you *started* speaking.
- **Clips and moments window** (double-click the tray icon): thumbnails, play with **track tick boxes** (picture, game, Discord chat, you: hear any mix, export, share or make vertical with just those), trim, rename, copy to clipboard, delete to the Recycle Bin, bookmarks and **loud moments** (laughing or shouting in Discord chat or on your mic: automatic, or over your own threshold on a live mic meter) ready to save.
- **Share to Discord** in one step through a channel webhook: posted under your name with the EsteefCap picture, shrunk to fit the upload limit, H.264, the sound mixed into one track. A *clip and share* key and voice command do it straight from the game.
- **Vertical 9:16** (left, centre or right crop) for Shorts/TikTok, and *Send to ClipMint* when ClipMint is installed.
- **H.265 by default** when your graphics card can encode it and Windows can play it (about 30-40% smaller than H.264 for the same picture); H.264 otherwise. NVIDIA NVENC (H.264 / H.265 / AV1), AMD AMF, Intel Quick Sync, or Windows Media Foundation, picked automatically. Copies for Discord and vertical clips are always H.264. Per-game FPS, quality or *never record*.
- **Updates from the tray**, and *Start with Windows*.

## Status

**0.3.0, December 2026** (pre-release). Tested on Windows 11 with an RTX 5070 Ti:

| Check | Result |
|---|---|
| Sound vs picture in saved clips | +4 to +17 ms (under one frame at 60 fps), also in long sessions since 0.1.2 |
| Tap clip ends at the first tap | within 31–34 ms |
| Save time | 1–1.5 s for a 10–25 s clip; a 10 min clip remuxes in about 1.4 s |
| Real game (Civilization VII, 2560×1440) | game still at 237–252 FPS while recording, NVENC 15% |
| Voice commands (test script, 13 phrases) | 13/13 recognised, speech start timed within 20–45 ms |
| Features self-test (moments, voice, Discord with 413 retry and an H.264 copy, vertical, trim, Recycle Bin, loud detector, startup) | 18/18 |
| Record-from-now and audio self-test (20 s buffer: 35 s game recording, other window with all audio, still window, whole screen, Discord audio key, export, no-game audio) | 13/13 |
| H.265 (automatic on this PC: NVIDIA HEVC) | sync +13.7 / +14.5 ms, tap end +19 ms |

AMD and Intel encoders are written and probed but not yet tested on AMD/Intel hardware: reports welcome.

Design and measurements: [DESIGN.md](DESIGN.md), [spike/RESULTS.md](spike/RESULTS.md).

## Try it

**Testers: download `EsteefCap-<version>-portable.zip` from [Releases](https://github.com/Esteef-Ai/EsteefCap/releases), unzip, and follow [TESTING.md](TESTING.md)** (setup, keys, and how to send logs).

Needs Windows 10 2004+ / 11. NVIDIA is the tested path; AMD, Intel and plain software encoding also work but are less tested. The zip includes .NET (inside the exe) and an LGPL build of ffmpeg 9 (the `ffmpeg` folder; see `THIRD-PARTY-NOTICES.txt`, with the matching FFmpeg source attached to each release).

The [user guide](docs/GUIDE.md) explains every feature and setting. In short: EsteefCap lives in the system tray. The first start opens the settings window. Double-click the tray icon for *Clips and moments*; right-click it for settings. **Right-click the tray icon, then Logs** to save the logs as a zip on your Desktop, or to open the log file or folder.

- Games that run **full screen** are picked up automatically. Games in a **window** must be added once under *Capture → Games*.
- The buffer is cleared whenever you save settings.
- Settings and a log are in `%APPDATA%\EsteefCap`. The buffer defaults to `%LOCALAPPDATA%\EsteefCap\buffer`; keep it on an SSD.

## Build it

Needs the .NET 10 SDK, Python, and an LGPL **shared** FFmpeg build (8+, with `gfxcapture` and NVENC) from [BtbN/FFmpeg-Builds](https://github.com/BtbN/FFmpeg-Builds/releases) plus its matching source:

```
python packaging/package.py --ffmpeg <unzipped ffmpeg-*-win64-lgpl-shared-* folder> --source <ffmpeg source .tar.gz>
```

This publishes the self-contained exe and writes `release/EsteefCap-<version>-portable.zip` (exe, `ffmpeg` folder, README.txt, THIRD-PARTY-NOTICES.txt). It refuses a non-LGPL ffmpeg. Attach the zip **and** the FFmpeg source tarball to the GitHub release. `src/EsteefCap/make_icon.py` redraws the icon (Pillow).

The pictures in `docs/images` are made by the app with sample data, never from a real setup: `EsteefCap.exe --demo --data <folder> --screenshot <folder>` renders every settings tab at full height, and `--demo --data <folder> --screenshot-library <png>` the clips window (a video clip, then a sound-only file as `<name>_audio.png`). The data folder's `settings.json` should hold made-up folders; `--demo` replaces the microphones, running programs and moments with examples.

## Test without playing

`EsteefCap.exe --selftest --data <folder> --exe <program.exe>` records a window, makes a fixed clip, a tap clip and an extended clip, and writes `<folder>\selftest.txt`. With `spike\SyncTarget` as the window, `python spike/measure.py <clip>` measures sync and `python spike/endcheck.py <folder>` checks where the tap clip ends.

Add `--record-test` for the Discord audio key and recording from now (it opens a still window of its own and records the whole screen for 4 s, deleting that file at once), `--features-test` for the 0.2 features (it runs a fake Discord server on 127.0.0.1), `--voice-test` for the voice grammar (spoken by Windows' own voice into the recogniser), or `--updater-test` (pretends to be 0.1.0 and installs the latest release into `<folder>\fake-install`).
