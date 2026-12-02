# Testing EsteefCap

Thanks for testing. This is an early build (0.3.3): it works on the developer's PC, and your PC is the real test.

## What you need

- Windows 10 (version 2004 or newer) or Windows 11
- Any recent graphics card. **NVIDIA** (GTX 10-series or newer) is the tested path. **AMD and Intel are new in 0.2.0 and untested**, so reports from those cards are especially useful (say which card).
- Nothing else: .NET and ffmpeg come with EsteefCap.

## Install

**Already on 0.2.0 or newer?** Right-click the tray icon, then **Check for updates**. **On 0.1.x?** Quit it from the tray, unzip 0.3.3 over the old folder (or anywhere), and start it: your settings are kept. From 0.2.0 on, right-click the tray icon, then **Check for updates** installs new versions for you.

1. Download **`EsteefCap-0.3.3-portable.zip`** from the [Releases page](https://github.com/Esteef-Ai/EsteefCap/releases) (143 MB).
2. Unzip it anywhere, for example to your Desktop. You get an `EsteefCap` folder: **keep it together**, because `EsteefCap.exe` needs the `ffmpeg` folder beside it. Double-click `EsteefCap.exe`.
3. Windows may say *"Windows protected your PC"* because the exe isn't signed yet. Click **More info**, then **Run anyway**.
4. EsteefCap sits in the **system tray** (the icons by the clock; you may need to click the `^` arrow). The first start opens the settings window.

## Set it up (2 minutes)

- **Audio tab:** choose *Game sound only* or *Game + Discord chat*. To put your own voice in clips, enter your **Discord push-to-talk key** (click the box, press the key or mouse button) and check the microphone. EsteefCap never records an open mic: without a push-to-talk key your voice is never recorded.
- **Capture tab:** games that run **full screen** are picked up by themselves. If your game runs **in a window**, start it, choose it from the running programs and click **Add**.
- Click **Save**, then close the window when you're done (it stays open so you can change more).

## Keys

| Key | What it does |
|---|---|
| **Ctrl+F9** (tap) | 1 tap = last 15 s, 2 taps = 30 s, 3 taps = 45 s… The clip ends at your first tap. |
| **Ctrl+F10** | Last 60 seconds |
| **Ctrl+F11** | Last 5 minutes |
| **Ctrl+F12** (extend) | Within 30 s after a save: makes that clip 15 s longer backwards (press more for more) |
| **Ctrl+F8** (bookmark) | Marks the moment; save it later from *Clips and moments* |
| **Ctrl+Shift+F10** (Discord audio) | Last 60 s of your Discord voice call only (friends, bots, soundboards, plus you while push-to-talk was held; never the game), as .m4a or .mp3 (Hotkeys tab) |
| **Ctrl+F7** (record from now) | Starts recording the window in front; press again to stop and save. Red dot on the tray icon meanwhile |
| *(no key yet)* clip and share | Set one under *Hotkeys* to save and post to Discord in one press |

You can change all of these in the settings. Sounds: **tick** = key counted, **chime** (and a voice saying the length) = saved, **two rising notes** = bookmarked, **three rising notes** = posted to Discord, **three beeps** = buffer limit, **low tone** = could not save. If you ask for more than has been recorded so far, the voice says "only N seconds".

## New in 0.3.3

- **Clips and moments: track tick boxes** (Picture, Game, Discord chat, You). Untick to hear the clip without that track; **Export**, **Share to Discord** and **Make vertical** use the ticked ones.
- **Discord posts show your name** (*Sharing* tab: *Your name on posts*) with the EsteefCap monitor as the picture.
- **Loud moments on your mic:** *Automatic* or **your own threshold** with a live mic meter (*Voice* tab).
- Voice commands hear your open mic all the time, push-to-talk or not.

## New in 0.3.2

- **Boof Launcher:** while EsteefCap is running, its tile moves to the top of the Boof Launcher. Right-click the tray icon > **Open the Boof Launcher** (or press *Show when running* on the tile) and let the browser talk to apps on this PC when it asks. EsteefCap only answers "running, version x" on this PC (127.0.0.1:47933); nothing the page sends makes it do anything.

## New in 0.3.1

- **No open mic, ever.** Your mic is recorded only while your **Discord push-to-talk key** is held (Audio tab), so clips hold what your friends heard. No key set = your voice is never recorded. Upgrading turns any open-mic recording off.
- **Game sound only** or **Game + Discord chat** for game clips (Audio tab).
- The settings window stays open after **Save**.

## New in 0.3.0

- **H.265 by default** when your graphics card can encode it and Windows can play it: about 30-40% smaller files for the same picture. *Capture* tab says what's in use and why. If it says Windows can't play H.265 yet, install **HEVC Video Extensions** from the Microsoft Store. Discord posts and vertical copies are still H.264.
- **Discord audio keys** (Ctrl+Shift+F10) and the voice command **"Cap, audio clip"**: clips of your friends in a Discord call. The voice chat (plus you while push-to-talk was held), never the game, in a `Discord` folder. **Export audio** in *Clips and moments* saves the sound of any clip (separate tracks or one mixed MP3).
- **Keep Discord voice chat when no game is running** (*Audio* tab, off by default) so a Discord audio key can save your friends without a game open.
- **Record from now** (Ctrl+F7): the window in front, or the whole screen when you're on the desktop, until you press it again. The game you're playing is recorded as usual without the mouse pointer. Other windows and the desktop show the pointer and get **all audio**: everything you hear on track 1, Discord chat and your push-to-talk mic on their own tracks. Starting sound: two low notes going up; stopping: the usual chime.
- The app's windows have a new mark: a monitor with Philibert on the screen and a record button.

## New in 0.2.0

- **Clips and moments:** double-click the tray icon. Play, trim, rename, copy (paste straight into Discord or a chat), delete (goes to the Recycle Bin), make vertical, share. Your bookmarks and **suggested loud moments** are at the top, with 15 / 30 / 60 s save buttons, while they're still in the buffer.
- **Voice commands** (*Voice* tab, off by default): say **"Cap, clip that"**, "Cap, clip one minute", "Cap, clip and share", "Cap, extend that", "Cap, mark that" or (0.3) "Cap, audio clip". It listens to your mic only, and runs offline with Windows' own speech recogniser (English). If it fires by itself, raise "how sure"; if it misses you, lower it.
- **Discord** (*Sharing* tab): paste a channel webhook (Edit Channel > Integrations > Webhooks). **Treat the webhook like a password.** EsteefCap never writes it to the log and removes it from the logs zip.
- **Per-game settings** and the **encoder** choice are on the *Capture* tab; **Start with Windows** and **updates** on *Sounds & app*.

Clips are saved to **Videos\EsteefCap\\<game name>**. Right-click the tray icon, then **Open clips folder**.

## What to try

1. Play for a few minutes, then press each key at least once. Try the bookmark key and a voice command too.
2. Watch the clips: is the sound in sync with the picture, is the length right, is the picture sharp?
3. Open a clip in an editor (or VLC: *Audio → Audio Track*): with *Game + Discord chat* there should be tracks for **Game**, **Discord chat** and (with a push-to-talk key) **You (push-to-talk)**, silent except while you held the key. With *Game sound only*, just the game.
4. Note your game's FPS with EsteefCap running and without.
5. In *Clips and moments*: trim a clip, make one vertical, share one to a test Discord channel.

## Sending a report (with logs)

When something goes wrong, or when you're done testing:

1. **Right-click the EsteefCap tray icon, then Logs, then "Save logs to Desktop".**
   A file called `EsteefCap-logs-<date>.zip` appears on your Desktop, and File Explorer opens with it selected.
2. Open a new issue at **https://github.com/Esteef-Ai/EsteefCap/issues**, describe what happened (which game, which key, what you expected), and drag the zip into it. Or send the zip to the person who gave you the build.

The zip holds `log.txt` (what EsteefCap did: which window it recorded, each save, errors) and `settings.json` (with your Discord webhook blanked out). They contain your Windows user name in folder paths, window titles, and the names of your audio devices. Nothing else. Look inside before posting it publicly if that matters to you.

Other things under **right-click tray icon, then Logs**:

| Menu item | Opens |
|---|---|
| Open log file | `log.txt` in Notepad |
| Open log folder | `%APPDATA%\EsteefCap` (log, older log, settings) |
| Open buffer folder | The rolling recording (deleted and refilled all the time) |

## Known limits in 0.3.3

- Record from now: if a game restarts its capture during a recording (window resized, or it crashed and came back), only the part after that is saved. A window that is resized keeps its first size (scaled to fit).
- Recording another window while a game is also running records that window's picture, but not its sound (the game keeps its track).

- AMD, Intel and the Windows (Media Foundation) encoder are untested on real AMD/Intel cards.
- Voice commands are English only and need the Windows English speech recogniser (most English Windows installs have it; the *Voice* tab says if it's missing).
- Discord previews only the first audio track, so shared clips have all audio mixed into one.
- If a game is **minimized**, the video pauses (Discord chat and your push-to-talk mic keep recording).
- The microphone track can start a few hundredths of a second into a clip.
- Saving settings restarts recording, which clears the buffer.
- An FPS counter or other in-game overlay that the *game itself* draws (RTSS, Steam's counter) appears in clips.
