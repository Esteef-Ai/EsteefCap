# EsteefCap — Design

**EsteefCap** by Esteef.Ai is a retroactive game clipper for Windows. It records the game window all the time into a rolling buffer. When you press a hotkey, it saves the footage that came *before* the press.

Most clippers save one fixed length (always the last 30 s, for example). EsteefCap lets you choose the length when you press the key:

- **Fixed-length hotkeys.** Example: F9 = 15 s, F10 = 60 s, F11 = 5 min. You can define as many as you want.
- **The tap hotkey.** Each tap adds one increment. With a 15 s increment, one tap = 15 s, two taps = 30 s, three taps = 45 s, up to the buffer length.
- **The extend hotkey.** Pressing it shortly after a save makes that clip longer *backwards*. The clip's end point stays the same.

Feedback is **sound only**. There is no overlay, because some anticheat systems flag overlays.

## Decisions (agreed 2026-11-18)

| Question | Decision |
|---|---|
| Where does a tap clip end? | At the **first** tap. Tapping takes time, and that time is never lost |
| GPU | **NVIDIA (NVENC) first.** AMD (AMF) comes later. The encoder sits behind one setting, so adding AMD is a small change |
| Separate audio tracks and the "extend last clip" key | **In the first version** |
| What gets captured | The **game window**, not the whole monitor |
| Overlay | **None.** Confirmation comes from sounds and an optional spoken length |
| Name | EsteefCap |

## Phase 1 changes to the design (2026-11-27)
- **Video and audio are two ffmpeg processes**, each writing its own 1 s chunks on the shared clock, plus a CSV list (`-segment_list`). A still or minimized game only pauses the picture (`gfxcapture` sends no frames then); voice chat and mic keep recording. The audio ffmpeg runs for the whole session; the video ffmpeg restarts when the game window changes.
- **Audio sources swap underneath a running track** (new game, Discord restarted) without restarting the pipe or ffmpeg.
- **Saves cut on the input side:** video `-t <length>` (the joined video starts on a keyframe), audio `-ss <gap>` (ffmpeg shifts that input by exactly the gap) and `-itsoffset -1024/48000` for AAC's priming samples, which MPEG-TS doesn't record. Output `-ss/-to` with `-copyts` does not cut stream-copied data at absolute times.
- The segment list gives a capture's first chunk a start of 0, so saves skip that chunk. Audio is pruned 2 s later than video, and saves take one extra audio chunk at the start, because the tracks interleave slightly out of step.
- Clips are named by what they hold (`_6s` when only 6 s existed) and carry track names (Game, Voice chat, Microphone, Everything).

## After the owner's first session (2026-11-27)
- **Microphone, automatic by default:** with no mic chosen, EsteefCap records the mic of the same device the sound plays on ("Headphones (X Game)" goes with "Headset Microphone (X Chat)"), else Windows' default. The owner's Windows default was an unused headset, and the first real clips had a silent mic track.
- **Silent-mic warning:** if the mic track has stayed at digital silence (peak under -60 dBFS) for 2 minutes, a tray notice says so.
- **Clear notices** when ffmpeg is missing or too old (no `gfxcapture`), when audio recording stops, and when video capture fails 3 times.
- **Logs for testers:** tray menu, then Logs: *Save logs to Desktop* (zip of log.txt, log.old.txt, settings.json), *Open log file*, *Open log folder*, *Open buffer folder*. The log rotates at 2 MB.
- **Portable release (0.1.1):** a zip with the self-contained exe (.NET inside) and an **LGPL v3 shared build of ffmpeg 9.0** (BtbN, unmodified) in an `ffmpeg` folder beside it, plus README.txt and THIRD-PARTY-NOTICES.txt. The exact FFmpeg source is attached to the same GitHub release. ffmpeg runs as a separate program and its DLLs can be swapped. EsteefCap no longer uses ffprobe. Built by `packaging/package.py`.

## 0.1.2: one clock for long sessions (2026-11-30)
A tester's clip, saved after EsteefCap had run for about 50 hours, had the **sound about 0.4 s ahead of the picture**. Cause: video was stamped from Windows' **wall clock** (ffmpeg `RTCTIME`) but kept on QPC spacing by a `min()` anchor that could only move earlier, while audio was placed by **QPC** elapsed since start. Windows keeps correcting the wall clock, so the two drift apart: 2.3 ppm on the tester's PC and **8.4 ppm on the developer's** (measured over 10 minutes), which is about 30 ms an hour.

The fix puts everything on the wall clock:
- **Audio:** a packet's wall time = wall time now minus the packet's age (QPC, a few ms, so no drift there). The writer is paced by the wall clock too.
- **Video:** `min(W, C)` where `C` = previous stamp + capture spacing × 1.001. The 0.1% creep makes the stamps keep re-touching the least-delayed frame, so they follow the wall clock in both directions while still rejecting pull delays. A wall-clock jump forward of 2 s or more re-anchors at once.
- **Log:** `clock: … wall clock minus performance counter …` every 10 minutes.

Verified by injecting 500 ppm of drift into the video clock for 12 minutes (`--selftest --soak 12 --skew-ppm 500`, against SyncTarget): the old anchor (`--legacy-clock`) drifted +99, +186, +285, +372 ms at 3/6/9/12 min; the fix stayed at +14, +13, +17, +11 ms.

## 0.2.0: library, sharing, voice, more encoders (2026-12-02)
- **Moments** (`Moments.cs`): a bookmark key, a voice "mark that", and **loud-moment suggestions**. Every audio track reports its level every 100 ms; `LoudDetector` keeps a slow baseline and fires when a track is 15 dB over it and above −35 dBFS for 0.6 s (30 s warm-up, 15 s cooldown). Mic and voice chat only, since game audio is loud by design. Moments live only while they're in the buffer; saving one takes N s before it and 5 s after (or up to now), and removes it from the list.
- **Voice commands** (`Voice.cs`): System.Speech in-process, a fixed grammar (wake word + phrases, no dictation), fed 16 kHz mono from the mic track through an endless stream. SAPI treats a short read as the end of the stream, so the stream blocks until it can fill each read. A clip ends at the moment speech **began**, mapped onto the shared clock. Mic only, so voice chat can't trigger it.
- **Discord** (`ClipTools.ShareToDiscordAsync`): webhook multipart upload. The clip is re-encoded with a bitrate computed from the length and the upload limit, all tracks mixed with `amix` (Discord plays only the first). A 413 retries once at 70 %. The webhook is never logged and is blanked in the logs zip.
- **Library** (`LibraryWindow`): thumbnails cached in `%LOCALAPPDATA%\EsteefCap	humbs`; trim is a stream copy (cuts snap to keyframes, so up to 1 s); delete goes to the Recycle Bin; vertical is a 9:16 crop to 1080×1920 (left, centre, right).
- **Encoders** (`Encoders.cs`): `auto` probes NVENC, AMF, QSV, Media Foundation, OpenH264 in that order with a one-frame test encode. NVENC takes GPU frames from `gfxcapture`; the others get them via `hwdownload,format=bgra`. Per-game profiles override FPS and bitrate or skip a game entirely.
- **Updater** (`Updater.cs`): GitHub releases API every 6 h (and on demand from the tray), downloads the portable zip, and a small `install.cmd` waits for EsteefCap to exit, copies the files over and restarts it.

Verified by `--features-test` (17/17 against SyncTarget, with a fake Discord server that refuses the first upload), `--voice-test` (11/11 phrases), `--updater-test` (0.1.0 → 0.1.2 into a scratch folder), and the regression self-test (sync +4.5/+5.8 ms, tap clip end +21 ms).

## 0.3.0: audio only, record from now (2026-12-02)
The owner's four ideas from 2026-12-01, with their answers: separate tracks with a mixed option; voice chat recorded without a game only when an option is on; the mark is a monitor and a record button with Philibert's face, in the app only (tray icon unchanged); record the front window, cursor on the desktop but not in a game.
- **Audio-only saves** (`ClipSaver.SaveAudioAsync`): the audio chunks for the span, copied into an .m4a (tracks apart, named) or mixed with `amix` into a 192k MP3. **Export audio** does the same from a saved clip.
- **Sound without a game:** audio was always recorded for the whole session. Now, with *keep* off, `Prune` drops audio older than the oldest video (or 10 s when there is no video), so outside games only a few seconds are kept.
- **Record from now** (`Engine.RecordToggle`): if the window in front is the game in the buffer, its chunks are simply held from the start (`Prune(holdFrom)`) and the recording is saved like a long clip, no second capture, no cursor; the engine stays on that game while recording. Any other window (or the monitor under the mouse, on the desktop) gets its own `gfxcapture` (cursor on, `resize_mode=scale_aspect`) writing chunks to its own folder; at stop those video chunks are joined with the held audio chunks by a second `ClipSaver`. With no game running, the game track follows that window's process (or the whole output mix for the desktop) and is named "Window sound" / "Desktop sound".
- **Still windows:** Windows only hands out a captured frame when a window changes, so a still window gave no frames and ffmpeg couldn't even stop. EsteefCap asks the window to repaint (`RedrawWindow`) once a second and every 200 ms while stopping.
- **The first chunk** of a capture is listed from 0 in the segment CSV. The buffer drops it; a forward recording reads its real start from the file, minus the MPEG-TS mux delay (1.4 s here, measured on the second chunk), so only ffmpeg's start-up (about 0.3 s) is lost.

**After the owner's first try (same day):**
- **The audio key's "blank" file** wasn't blank: the voice track held the Discord bot (peak −0.3 dB), but track 1 was the silent game track, and players play only track 1. The key is now a **Discord audio key**: it saves only the voice chat track (`AudioOutArgs(only: k)`), as .m4a (copied) or .mp3, in a folder named after the voice app. "Cap, audio clip" (optionally with a length) does the same; with no length it uses the first Discord audio key's seconds.
- **Window and desktop recordings take all audio:** track 1 switches to the whole output mix ("Everything you hear") for the recording, voice chat and mic stay separate, and the game track goes back to the game afterwards. `SwitchTo` and `ClearTarget` leave track 1 alone while a recording owns it.
- **H.265 by default** (`Encoders.Resolve("auto")`): hevc_nvenc / hevc_amf / hevc_qsv when a one-frame test passes **and** Windows has an HEVC decoder (`MFTEnumEx` for a Media Foundation HEVC decoder MFT: without the HEVC Video Extensions the Clips window, Media Player and Explorer can't show the clips). Otherwise the H.264 chain as before. MP4s get `-tag:v hvc1`. Shared copies (`FileArgs`) always use the H.264 encoder on the same hardware, and *Share to Discord* only posts a clip as is when it is already H.264. Settings saved before 0.3 with 0.1's `h264_nvenc` default become `auto` (`SettingsVersion`).
- **Guide pictures:** `--demo` makes the screenshot modes show made-up microphones, programs, moments and status; `docs/images` is rendered from a scratch data folder with made-up paths.

**0.3.1, no open mic (owner: "the open mic audio should never be recorded, it must come through discord"):**
- Discord never plays your own voice back, so it can't come from Discord's loopback. The mic track exists only when a **push-to-talk key** is set (`PttKey`), and `AudioTrack.Gate` keeps it silent unless `PushToTalk.IsDown` (GetAsyncKeyState, so Discord still gets the key; RegisterHotKey would swallow it). 5 ms fades, no clicks. Mouse 4/5 and middle button work. `Peak` is measured before the gate, so the silent-mic warning still means a wrong device.
- `ClipAudio`: "game" (one track) or "game+discord" (game, Discord chat, you on push-to-talk: separate tracks, the owner's choice over mixing). The voice chat track is always buffered for the Discord audio keys; `ClipSaver.SaveAsync(streams)` maps only the chosen ones. Window/desktop recordings keep all audio.
- Discord audio keys mix the voice chat with the push-to-talk mic (amix, re-encoded AAC or MP3).
- The *Everything you hear* track option is gone (it held the voice chat, which "Game sound only" must not). SettingsVersion 4 migrates: VoiceTrack off → ClipAudio "game"; MicTrack is ignored, so upgrading stops any open mic at once.
- Settings stay open after Save (Cancel became Close).

**0.3.3:**
- Discord posts: `username` = the player's name (Settings > Sharing; Discord refuses names with "discord"/"clyde"), `avatar_url` = docs/images/discord-avatar.png on GitHub raw (rendered by `--mark-png`). Webhook posts can set both per message, no bot needed.
- Clips window track tick boxes: MediaElement plays only the first audio track, so playback with more than one track (or anything unticked) plays a temp copy from `ClipTools.Preview` (video copied, ticked tracks amixed to AAC; %TEMP%\EsteefCap\preview, cleared on close). `ExportParts`, `ForDiscord(audio)`, `MakeVertical(audio)` take the ticked tracks.
- Loud moments on the mic come from `MicMonitor` (open mic, level only, never recorded), not the push-to-talk track: `LoudMode` auto (LoudDetector) or threshold (`ThresholdDetector`: over LoudThresholdDb for 0.3 s, 15 s apart). Live meter on the Voice tab. Discord chat stays auto.
- Voice commands already used their own open-mic capture (not the gated track): confirmed, now said in the app.

Verified by `--record-test` (0.3.1: 15/15 with the no-open-mic and game-only checks, features 18/18; 0.3.0: 13/13 after the changes; 12/12 before, 20 s buffer): 35 s game recording (+16 ms), other window 14.8 of 15 s (+13.6 ms), a still WPF window 7.8 of 8 s with a clean stop, the whole screen, audio keys and export, no-game audio 10.8 s (off) / 20 s (on); plus `--features-test` 17/17 and the regression self-test (+9.5 ms, tap end +23 ms).

## How it works

```
 game window ──► gfxcapture (Windows Graphics Capture, nothing injected)
                       │
 game audio  ─┐        ▼
 Discord     ─┼──► ffmpeg ──► NVENC ──► 1 s MPEG-TS chunks ──► buffer folder
 mic         ─┘   (one process,             (keyframe every chunk)      │
                   separate audio tracks)                               │
                                                                        ▼
 hotkey ──► EsteefCap app ──► choose chunks covering [press − N, press]
                    │                │
                    │                └─► ffmpeg concat, -c copy ──► clip.mp4
                    └─► tick / chime / spoken length
```

### Rolling buffer
- ffmpeg encodes all the time and writes **1-second MPEG-TS chunks**. A keyframe at every chunk boundary (`-g <fps>`, forced IDR) means any chunk can start a clip.
- The app keeps an index of chunks with their wall-clock start times. It deletes chunks older than the buffer length.
- **Saving a clip copies the chunks without re-encoding.** The app joins the chosen chunks byte for byte into a temp `.ts` file, then remuxes it with `-copyts -c copy` into an MP4 (no `+faststart`: it rewrites the whole file and turned a 1.4 s save of 10 minutes into 59 s; "make web-ready" can be a separate background step). A save takes well under a second, and the clip keeps the exact recorded quality.
  - *Phase 0 finding:* do **not** use ffmpeg's concat demuxer. It shifts each chunk by that chunk's length, and audio packets run about 40 ms past the video in every chunk, so audio slid about 35 ms per second. Joining the bytes keeps the chunks' own continuous timestamps.
  - *Phase 0 finding:* write the joined file to disk, don't pipe it. Piping into ffmpeg took 5.6 s for 30 chunks; the file took 0.4 s.
- The start of a clip snaps to the keyframe just before it, so a clip may begin up to 1 s early. The end is cut exactly at the press. The app waits for the current chunk to close, at most 1 s, before saving.

### Capture (anticheat-safe)
- The video comes from ffmpeg's `gfxcapture` source, sent straight to NVENC as GPU frames (no copy through system memory: 4x less CPU in phase 0), (Windows Graphics Capture) aimed at the game's window. This is the same capture path the Windows Snipping Tool and Xbox Game Bar use. **Nothing is injected into or hooks the game process.**
- The fallback is `ddagrab` (Desktop Duplication) cropped to the window's rectangle, for games where `gfxcapture` gives a black or frozen picture.
- The window is chosen in one of two ways:
  - **Follow game (default):** follows the foreground window when it matches a game in the game list, or when it is fullscreen or borderless.
  - **Pinned:** a specific window picked from a list.
- When the game closes, or the window changes size, the app restarts the capture. The buffer survives the restart: chunks from before and after it can be joined.

### Audio, on separate tracks
| Track | Source |
|---|---|
| 1 | Game only, via WASAPI **process loopback**: just the game's own process tree (Windows 10 2004 and later) |
| 2 | Voice chat, also via process loopback: Discord or any app picked in settings |
| 3 | Microphone |
| 4 | Optional full mix of everything, for players who want one track |

The app captures audio itself, with NAudio 3.3 (`WasapiRecorderBuilder.WithProcessLoopback`). It sends raw PCM to ffmpeg over named pipes, so all tracks land in the same chunks as the video.

### Keeping audio and video on one clock (phase 0)
Both `gfxcapture` and `ddagrab` reset time to zero at their first frame, and the audio pipes start at zero when ffmpeg opens them. Left alone, the offset between them changed by up to 300 ms from one recording to the next. The fix:
- The app picks a start moment **T0** (wall clock, microseconds) before launching anything.
- **Audio:** the audio tool maps T0 onto the Windows performance counter (QPC). It places every packet on a timeline by the packet's own QPC timestamp, fills gaps with silence, and streams that timeline at a steady pace. A silent game or a drifting sound card can't move the audio.
- **Video:** `setpts` stamps each frame `min(wallclock − T0, previous stamp + capture spacing)`. The spacing comes from Windows' capture timestamps, and the `min` settles on the least-delayed frame, so ffmpeg's startup backlog doesn't push the video late.
- The hotkey press is measured against the same T0, so "the last N seconds" is exact.
- **Measured in phase 0:** sound is +9 to +17 ms behind the picture (under one frame), the same in every recording, with 0.02 ms/min drift over 10 minutes. Details in `spike/RESULTS.md`.

### Hotkeys
- Global hotkeys are registered with `RegisterHotKey`. This is the standard Windows hotkey API. It does not hook the keyboard, and anticheat does not care about it.
- **Tap logic:**
  - The first tap records the anchor time T and plays a tick.
  - Each later tap within the tap window (default 400 ms) adds one increment, plays a tick and restarts the window.
  - When the window runs out, the app saves `min(taps × increment, buffer length)` seconds ending at T, and plays the save chime.
  - Reaching the buffer length plays a different "maxed" sound.
- **Extend:** within 30 s of a save (adjustable), each press of the extend key adds one increment to the start of the last clip. The end point stays the same, and the file is replaced. If the buffer no longer holds the earlier footage, an error sound plays.
- Controller buttons (XInput) are planned for later.

### Sounds
| Event | Sound |
|---|---|
| Tap counted | Short tick |
| Clip saved | Chime. Optionally, a voice says the length ("forty-five seconds") using Windows speech |
| Buffer limit reached | "Maxed" tone |
| Save failed, or the extend window has passed | Low error tone |
| Capture lost or recovered | Optional tones |

Everything plays through the default output device, or a device picked in settings, with its own volume slider.

## Admin panel

EsteefCap runs as a tray app with a settings window in the Esteef.Ai look: dark theme, muted traditional colors.

| Section | Settings |
|---|---|
| Capture | Follow game / pinned window, game list (exe names), capture method (gfxcapture / ddagrab), FPS (30/60/120/144), output resolution (native or scaled) |
| Encoder | NVENC H.264 / HEVC / AV1 (AV1 needs RTX 40 or newer), bitrate or quality (CQ), preset |
| Buffer | Length (up to the limit set by disk space), buffer folder (default on an SSD; warn if it is on a hard drive). A live estimate shows the space needed: for example, 1440p60 at 50 Mbps ≈ 6 MB/s, so a 10-minute buffer ≈ 3.7 GB |
| Output | Clip folder, a subfolder per game, filename template (default `{game}_{date}_{time}_{len}s.mp4`) |
| Audio | Which tracks are on, the voice-chat app, the mic device, mix track on/off |
| Hotkeys | Fixed-length keys (list), tap key + increment + tap window, extend key + extend window |
| Feedback | Sound set, volume, output device, spoken length on/off, optional Windows notification |
| General | Start with Windows, pause recording (tray), open the clip folder |

Settings are stored in `%APPDATA%\EsteefCap\settings.json`.

## Stack

- **App:** C# / .NET 10 (LTS; .NET 8 support ended 2026-11-10), WPF for the settings window, a tray icon, NAudio 3.3 for audio capture and the sounds, `System.Speech` for the spoken length.
- **Engine:** ffmpeg 8+ (`gfxcapture`, `ddagrab`, `h264_nvenc` / `hevc_nvenc` / `av1_nvenc`), run as a child process. The release ships an **LGPL v3 shared** ffmpeg 9.0 build (BtbN) next to the exe. LGPL builds still include NVENC.
- **Packaging:** a portable exe plus ffmpeg in a zip at first, with an installer later.

## Phases

| Phase | What | Done when |
|---|---|---|
| 0 — Spike (mostly done 2026-11-19) | Script-level proof: gfxcapture + NVENC writing 1 s chunks, process-loopback audio through pipes, a lossless concat save | A 60 s clip from a real game plays with audio in sync (drift < 1 frame over 10 min), and a save takes < 1 s |
| 1 — MVP (built 2026-11-27, `src/EsteefCap`) | Tray app; fixed, tap and extend hotkeys; all sounds; separate audio tracks; follow-game window; settings window; per-game folders | Self-test passes: sync +4..+14 ms, tap clip ends within 34 ms of the first tap, extend replaces the clip, game switch and pruning work. Not yet used by the owner in a real session |
| 2 — Library | Clip browser with thumbnails, quick trim, rename, delete to the Recycle Bin, open in Explorer | Built in 0.2.0, with bookmarks, suggestions, Discord, vertical |
| 3 — More hardware | AMD AMF, Intel QSV, controller hotkeys (XInput) | Encoders built in 0.2.0, untested on AMD/Intel; controller keys open |
| 4 — Extras | Highlight reel from several clips, optional auto-upload, replay markers | Voice commands and Discord sharing in 0.2.0 |

## Risks and open questions

- **Audio/video sync** across separate capture paths. This is the reason for phase 0.
- **Exclusive fullscreen games:** Windows Graphics Capture can show black or a frozen picture in some of them. The fallback is `ddagrab`, or recommending borderless mode.
- **Process loopback** misses audio from games whose sound runs in a separate helper process. The fix is a "capture this process tree" option.
- **Encoder load:** NVENC is a separate chip on the GPU, but the capture still copies frames. Measure the FPS cost in a demanding game during phase 0.
- **Disk wear:** the buffer writes all the time (about 22 GB an hour at 50 Mbps). Let the user put the buffer folder on a drive that can take it.
