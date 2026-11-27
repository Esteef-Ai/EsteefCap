# Testing EsteefCap

Thanks for testing. This is an early build (0.1.0): it works on the developer's PC, and your PC is the real test.

## What you need

- Windows 10 (version 2004 or newer) or Windows 11
- An **NVIDIA** graphics card (GTX 10-series or newer). AMD and Intel are not supported yet.
- **ffmpeg 8 or newer.** Install it once from a PowerShell or Command Prompt window:
  ```
  winget install Gyan.FFmpeg
  ```
  Then sign out and back in (or restart), so Windows finds it. Without ffmpeg, EsteefCap shows a notice that says so.

## Install

1. Download **`EsteefCap-0.1.0-portable.exe`** from the [Releases page](https://github.com/Esteef-Ai/EsteefCap/releases). It is a single file; you don't need to install .NET.
2. Put it anywhere, for example in a folder called `EsteefCap` on your Desktop, and double-click it.
3. Windows may say *"Windows protected your PC"* because the exe isn't signed yet. Click **More info**, then **Run anyway**.
4. EsteefCap sits in the **system tray** (the icons by the clock; you may need to click the `^` arrow). The first start opens the settings window.

## Set it up (2 minutes)

- **Audio tab:** check the microphone. *Automatic* picks the mic of the headset your sound plays on. If that's wrong, pick yours from the list.
- **Capture tab:** games that run **full screen** are picked up by themselves. If your game runs **in a window**, start it, choose it from the running programs and click **Add**.
- Click **Save**.

## Keys

| Key | What it does |
|---|---|
| **Ctrl+F9** (tap) | 1 tap = last 15 s, 2 taps = 30 s, 3 taps = 45 s… The clip ends at your first tap. |
| **Ctrl+F10** | Last 60 seconds |
| **Ctrl+F11** | Last 5 minutes |
| **Ctrl+F12** (extend) | Within 30 s after a save: makes that clip 15 s longer backwards (press more for more) |

You can change all of these in the settings. Sounds: **tick** = key counted, **chime** (and a voice saying the length) = saved, **three beeps** = buffer limit, **low tone** = could not save.

Clips are saved to **Videos\EsteefCap\\<game name>**. Right-click the tray icon, then **Open clips folder**.

## What to try

1. Play for a few minutes, then press each key at least once.
2. Watch the clips: is the sound in sync with the picture, is the length right, is the picture sharp?
3. Open a clip in an editor (or VLC: *Audio → Audio Track*): there should be separate tracks for **Game**, **Voice chat** (Discord) and **Microphone**.
4. Note your game's FPS with EsteefCap running and without.

## Sending a report (with logs)

When something goes wrong, or when you're done testing:

1. **Right-click the EsteefCap tray icon, then Logs, then "Save logs to Desktop".**
   A file called `EsteefCap-logs-<date>.zip` appears on your Desktop, and File Explorer opens with it selected.
2. Open a new issue at **https://github.com/Esteef-Ai/EsteefCap/issues**, describe what happened (which game, which key, what you expected), and drag the zip into it. Or send the zip to the person who gave you the build.

The zip holds `log.txt` (what EsteefCap did: which window it recorded, each save, errors) and `settings.json`. They contain your Windows user name in folder paths, window titles, and the names of your audio devices. Nothing else. Look inside before posting it publicly if that matters to you.

Other things under **right-click tray icon, then Logs**:

| Menu item | Opens |
|---|---|
| Open log file | `log.txt` in Notepad |
| Open log folder | `%APPDATA%\EsteefCap` (log, older log, settings) |
| Open buffer folder | The rolling recording (deleted and refilled all the time) |

## Known limits in 0.1.0

- NVIDIA only.
- If a game is **minimized**, the video pauses (voice chat and mic keep recording).
- The microphone track can start a few hundredths of a second into a clip.
- Saving settings restarts recording, which clears the buffer.
- An FPS counter or other in-game overlay that the *game itself* draws (RTSS, Steam's counter) appears in clips.
