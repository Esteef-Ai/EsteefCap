# EsteefCap user guide

EsteefCap is a retroactive game clipper for Windows. It keeps the last few minutes of your game in a rolling buffer on disk, and when something good happens you press a key and it saves what **already happened**. Nothing is drawn over the game: you hear a short sound instead.

The pictures in this guide come from the app itself, with sample data.

**Contents**

1. [Install and first start](#1-install-and-first-start)
2. [The tray icon](#2-the-tray-icon)
3. [Saving clips: the keys](#3-saving-clips-the-keys)
4. [Discord audio keys: clips of your friends](#4-discord-audio-keys-clips-of-your-friends)
5. [Record from now: any window or the desktop](#5-record-from-now-any-window-or-the-desktop)
6. [Voice commands](#6-voice-commands)
7. [Clips and moments window](#7-clips-and-moments-window)
8. [Sharing: Discord, vertical, ClipMint](#8-sharing-discord-vertical-clipmint)
9. [Which window gets recorded](#9-which-window-gets-recorded)
10. [Video quality and H.265](#10-video-quality-and-h265)
11. [Audio tracks](#11-audio-tracks)
12. [Buffer and clip folders](#12-buffer-and-clip-folders)
13. [Sounds, startup and updates](#13-sounds-startup-and-updates)
14. [Problems and logs](#14-problems-and-logs)
15. [Questions](#15-questions)

---

## 1. Install and first start

1. Download `EsteefCap-<version>-portable.zip` from [Releases](https://github.com/Esteef-Ai/EsteefCap/releases).
2. Unzip it anywhere, for example into a folder in Documents. Keep `EsteefCap.exe` and the `ffmpeg` folder together.
3. Run `EsteefCap.exe`. There is no installer. Windows SmartScreen may warn about a new app: *More info > Run anyway*.

The first start opens the settings window. The defaults work for most people, so you can just press **Save**. From then on EsteefCap lives in the **system tray** (the icons next to the clock; it may be under the `^` arrow).

Needs Windows 10 2004 or newer, or Windows 11. NVIDIA graphics cards are the most tested. AMD, Intel and plain software encoding work too.

## 2. The tray icon

- **Double-click** the tray icon to open *Clips and moments* (your saved clips and bookmarks).
- **Right-click** it for the menu:

| Menu item | What it does |
|---|---|
| (status line) | What EsteefCap is doing now, e.g. *Recording Civilization VII* or *Waiting for a game* |
| Clips and moments… | Opens the clips window |
| Settings… | Opens the settings window |
| Open clips folder | Opens the folder your clips are saved in |
| Record the window in front | Starts *record from now* (see [5](#5-record-from-now-any-window-or-the-desktop)); while recording it reads *Stop recording …* |
| Pause recording | Stops the buffer until you resume (for example while you type a password) |
| Logs | Save the logs as a zip on your Desktop, open the log file or folder, open the buffer folder |
| Check for updates | Looks for a new version now |
| Quit EsteefCap | Stops recording and closes the app |

While a *record from now* recording runs, the tray icon gets a red dot.

## 3. Saving clips: the keys

All keys can be changed on the **Hotkeys** tab: click a key box and press the keys you want. Backspace clears a box (turns that key off). If another program already uses a key, the tab shows it in red at the top.

![Hotkeys tab](images/settings-hotkeys.png)

### Tap key (default Ctrl+F9)

Each tap adds time: one tap saves the last 15 seconds, two taps 30 seconds, three taps 45 seconds, and so on, up to your buffer length. The clip **ends at your first tap**, so the second or two you spend tapping is never lost. Taps count together while they are less than 400 ms apart; both numbers can be changed.

You hear a tick per tap, then a chime when the clip is saved, and the length is spoken ("forty-five seconds") if that's turned on.

### Fixed-length keys (defaults Ctrl+F10 = 60 s, Ctrl+F11 = 5 min)

One press saves that many seconds. Add as many as you like with **Add a key**, and remove the ones you don't need.

### Extend key (default Ctrl+F12)

Saved too little? Press the extend key within 30 seconds of a save. The last clip gets one tap-step (15 s) longer **backwards**: its end stays where it was, it starts earlier, and the file is replaced. Press it again to go further back.

### Bookmark key (default Ctrl+F8)

Marks the moment without saving a file. You pick it later in *Clips and moments* and choose how much to keep (15, 30 or 60 seconds before it, plus 5 after), as long as it is still in the buffer.

### Clip and share key (off by default)

Saves the voice-command length (30 s by default, *Voice* tab) and posts it straight to your Discord channel. Needs a webhook (see [8](#8-sharing-discord-vertical-clipmint)).

### Where clips go

Clips are saved as MP4 in your clips folder (by default `Videos\EsteefCap`), with a subfolder for each game. Names look like `Civilization VII_2026-12-01_21-42-10_15s.mp4`: game, date, time and length.

## 4. Discord audio keys: clips of your friends

A **Discord audio key** (default **Ctrl+Shift+F10** = the last 60 seconds) is a Discord voice recorder. One press saves what you **heard in your Discord voice call**: your friends, bots and soundboards. It never includes the game or an open mic. If you set your **push-to-talk key** on the Audio tab, your own voice is mixed in, but only while you held that key: exactly what your friends heard.

- It saves an audio file in a `Discord` folder inside your clips folder, e.g. `Discord_2026-12-01_22-10-48_20s_audio.m4a`.
- Choose the format under the keys on the Hotkeys tab: **.m4a** (smaller, no quality loss) or **.mp3** (plays anywhere).
- Add more keys with **Add a Discord audio key**, each with its own length.
- The voice command **"Cap, audio clip"** does the same (see [6](#6-voice-commands)).

It records the program named on the **Audio** tab under *Voice chat app* (Discord.exe by default) and everything that program starts, so a different voice app works too if you put its program name there.

**Without a game running:** normally EsteefCap keeps only a few seconds of sound when no game is open. To save Discord audio while you are just hanging out in a call, turn on *Keep Discord voice chat when no game is running* on the **Audio** tab. The Discord audio keys can then reach back as far as your buffer.

In *Clips and moments* these files show a ♪ instead of a picture:

![A Discord audio clip in Clips and moments](images/clips-audio.png)

## 5. Record from now: any window or the desktop

The **record key** (default **Ctrl+F7**) is not retroactive: press it once to **start** recording, press it again to **stop and save**. A recording can be any length. You can also start and stop it from the tray menu (*Record the window in front*).

What gets recorded depends on what is in front when you press it:

| In front | Picture | Sound |
|---|---|---|
| The game EsteefCap is already recording | The game, no mouse pointer | Like any game clip (see [Audio](#11-audio-tracks)) |
| Any other window (a browser, an editor, a video) | That window, with the mouse pointer | **All audio**: everything you hear on track 1, Discord chat and your push-to-talk mic on their own tracks |
| The desktop (nothing in front) | The whole screen the mouse is on, with the pointer | **All audio**, the same way |

- The tray icon has a red dot while recording.
- If the window you are recording is closed, the recording stops and saves by itself.
- Windows that don't change (a paused video, a still page) are still recorded at full length.
- Recordings go into a folder named after the window's title (`Desktop` for the whole screen), with the other clips.

## 6. Voice commands

Off by default. Turn them on on the **Voice** tab. You say the wake word first, then the command:

![Voice tab](images/settings-voice.png)

| Say | It does |
|---|---|
| "Cap, clip that" | Saves the last 30 seconds (change it on the Voice tab) |
| "Cap, clip one minute" | Saves that length: fifteen, twenty, thirty, forty-five or ninety seconds; one, two, three, five or ten minutes. "Clip the last …" works too |
| "Cap, clip and share" | Saves 30 seconds and posts it to your Discord channel |
| "Cap, extend that" | Makes the last clip longer, like the extend key |
| "Cap, mark that" or "Cap, bookmark" | Bookmarks the moment |
| "Cap, audio clip" | Saves your Discord voice chat (plus you, while push-to-talk was held), the length of your first Discord audio key. "Cap, audio clip one minute" (or any length above) works too |

Good to know:

- EsteefCap listens to **your microphone only**, never to voice chat, so a friend can't trigger it. It hears your **open mic all the time**, whether you use push-to-talk or voice activity in Discord, and whether or not you hold the key. Listening is not recording: nothing it hears is saved.
- Speech is recognised **on your PC** by Windows' own recogniser. Nothing is sent anywhere. It needs the English speech recogniser that comes with Windows (*Settings > Time & language > Speech*).
- The clip ends where you **started** speaking, not when you finished, so saying the command doesn't cut off the moment.
- Short, distinct wake words work best: Cap, Clipper, Replay. If it triggers by itself, raise *How sure it must be*; if it misses you, lower it.

**Loud moments** (on the same tab, on by default): when you or your friends laugh or shout, EsteefCap bookmarks a *loud moment* in *Clips and moments* so you can save it afterwards. Nothing is saved by itself.

- **Discord chat** is always automatic: EsteefCap learns how loud your friends usually are and marks a big jump.
- **Your mic**: choose **Automatic** (the same, for you) or **My threshold**. The meter shows your mic live; drag the slider to put the line where you want it. Anything louder than the line for a third of a second becomes a loud moment (at most one every 15 seconds). Talk and laugh as usual while you watch the meter, and set the line just above your normal talking.
- Your mic is only **listened to** for how loud it is (open mic, push-to-talk or not), never recorded.

## 7. Clips and moments window

Double-click the tray icon (or *Clips and moments…* in its menu).

![Clips and moments](images/clips.png)

**Moments** (top left): your bookmarks (⚑) and loud moments (★) that are still in the buffer, newest first. Press **15 s**, **30 s** or **60 s** to save that much before the moment, plus 5 seconds after. **×** dismisses one.

**Saved clips** (left): every clip and audio file in your clips folder, newest first, with the game, when, length and size. *vertical*, *trimmed* and *sound only* show what kind of file it is.

**Player** (right): play the selected clip and drag the bar to move through it.

**Tracks**: one tick box for the **Picture** and one for each sound track (**Game**, **Discord chat**, **You (push-to-talk)**). Untick a track to hear the clip without it, tick it again to bring it back; the player keeps its place. Windows' player only plays one sound track, so for playback EsteefCap mixes the ticked tracks into a temporary copy (deleted when the window closes). **Export**, **Share to Discord** and **Make vertical** use the ticked tracks too: for example, untick *You* to share a clip without your voice.

**Trim**: play or drag to where it should start, press **Start here**; go to where it should end, press **End here**; then **Save trimmed copy**. Cuts land on the nearest second. The original is kept, and the copy gets `_trim` in its name.

**File**:

- **Rename** keeps the file type.
- **Copy (paste into Discord / chat)** copies the file itself, so you can paste it into a Discord message, a chat or a folder.
- **Show in folder** opens Explorer with the file selected.
- **Delete (Recycle Bin)** moves it to the Recycle Bin, so you can get it back.

**Export the ticked tracks**: saves a new file next to the clip with only the ticked parts. The sound is *mixed into one track* (plays everywhere) or kept *as separate tracks* (for an editor).

| Ticked | You get |
|---|---|
| Picture and some sound tracks | an `.mp4` (`_tracks`, or `_copy` with all of them; the picture is copied, not re-encoded) |
| Picture, no sound | an `.mp4` with no sound (`_nosound`) |
| Sound only, mixed | an `.mp3` (`_audio`) |
| Sound only, separate | an `.m4a` with the tracks apart (`_audio`) |

## 8. Sharing: Discord, vertical, ClipMint

![Sharing tab](images/settings-sharing.png)

### Share to Discord

EsteefCap posts clips to a Discord channel through a **webhook**:

1. In Discord, open the channel's settings: *Edit Channel > Integrations > Webhooks > New Webhook > Copy Webhook URL*. (You need the *Manage Webhooks* permission on that server.)
2. Paste it into *Webhook URL* on the **Sharing** tab and press **Send a test message**. A message should appear in the channel.
3. Type **Your name on posts**: your Discord name, so friends see who shared the clip. Posts show that name with the **EsteefCap monitor** as the picture. Empty: the webhook's own name. Discord doesn't allow "Discord" or "Clyde" in it.
4. Save.

Treat the webhook like a password: anyone who has it can post to that channel. EsteefCap never writes it to the log and removes it from the logs zip.

Then use **Share to Discord** in *Clips and moments*, the clip-and-share key, or "Cap, clip and share". Discord's upload limit is 10 MB without Nitro (50 or 500 MB with it; set *Upload limit*). A clip that is too big is shrunk to fit. The copy that is posted is always H.264 with the sound mixed into one track (from *Clips and moments*: the ticked tracks; otherwise all of them), because Discord only plays the first track and not every phone can play H.265. *Message* is the text posted with it; `{game}` and `{seconds}` fill in.

### Vertical (Shorts / TikTok)

**Make vertical** writes a 1080×1920 copy of the left, centre or right of the picture, with the ticked sound tracks mixed, as `…_vertical.mp4`.

### Send to ClipMint

If ClipMint is installed, a *Send to ClipMint* button opens it with your clip ready to drop in. If it isn't found automatically, point to `ClipMint.exe` on the Sharing tab; without it the button stays hidden.

## 9. Which window gets recorded

![Capture tab](images/settings-capture.png)

**Follow the game I'm playing** (the default): EsteefCap records the window in front when it is a game. A program counts as a game when:

- it covers the whole screen (*Treat any full-screen program as a game*, on by default), or
- it is in the **Games** list. Games that run **in a window** must be added once: start the game, pick it from the running programs, press **Add**. Use **Refresh list** if it isn't there yet.

Browsers, video players and chat apps are never picked automatically. When you switch away from the game (Alt+Tab), EsteefCap keeps recording it until you close it or another game comes to the front.

**Always this program**: record one program whenever it is running, even when it is not in front.

**Per-game settings**: frames per second and quality for one game (0 = use the settings above), or **Never record** for a program you never want captured.

## 10. Video quality and H.265

- **Frames per second**: 30, 60 (default), 120 or 144.
- **Quality (Mbps)**: 40 Mbps suits 1440p at 60 fps. Use about 25 for 1080p60 and 80 for 4K60.
- **Encoder**: leave it on **Automatic**. EsteefCap tests your graphics card at every start:
  - **H.265 (HEVC)** when the card can encode it **and** Windows can play it. H.265 gives about the same picture as H.264 in 30 to 40% less space.
  - **H.264** otherwise: still on the graphics card (NVIDIA, AMD or Intel), or in software as a last resort.

The line under the encoder says what is in use and why. If it says your card can record H.265 but Windows can't play it yet, install **HEVC Video Extensions** from the Microsoft Store; EsteefCap switches to H.265 by itself at the next start.

Copies that leave your PC (Discord posts, vertical clips) are always made in H.264 so they play everywhere. You can also choose an encoder by hand, including AV1 on cards that have it (NVIDIA RTX 40 and newer, AMD RX 7000, Intel Arc).

## 11. Audio tracks

![Audio tab](images/settings-audio.png)

**What game clips record** is your choice:

- **Game sound only**: one track, just the game.
- **Game + Discord chat** (the default): separate tracks, so you can turn the chat down or off afterwards in any video editor.

| Track | What's in it |
|---|---|
| 1. Game | Only the game's sound, nothing else |
| 2. Discord chat | Everything your voice chat app plays (Discord.exe by default, and the programs it starts): your friends, bots, soundboards |
| 3. You (push-to-talk) | Only if you set a push-to-talk key: your mic, **only while that key is held**, silent the rest of the time |

**EsteefCap never records an open mic.** Discord doesn't play your own voice back to you, so your voice can't be taken from Discord's sound. Instead, type your Discord **push-to-talk key** on the Audio tab (click the box, then press the key or mouse button: Mouse 4, Mouse 5 and the middle button work). EsteefCap only watches whether that key is held, so Discord still gets it, and records your mic only while it's down: what your friends heard. Leave the box empty and your voice is never recorded (also the right choice if you use voice activity in Discord). *Microphone* picks which mic; *Automatic* picks the mic of the headset your sound plays on.

Most players play only the **first** track (the game). In *Clips and moments* you hear the tracks you tick, and *Export*, *Share to Discord* and *Make vertical* mix them.

*When no game is running*: see [Discord audio keys](#4-discord-audio-keys-clips-of-your-friends).

## 12. Buffer and clip folders

![Buffer & clips tab](images/settings-buffer.png)

- **Keep the last … minutes**: how far back you can save (10 minutes by default). The tab shows how much disk space that needs at your quality, about 3 GB for 10 minutes at 40 Mbps. Older parts are deleted all the time, so it never grows past that.
- **Buffer folder**: written all the time, so put it on an SSD, not a hard drive.
- **Clips folder**: where clips are saved; *A subfolder for each game* keeps them sorted.

Saving settings restarts recording, which clears the buffer. The window stays open after **Save**; close it when you're done.

## 13. Sounds, startup and updates

![Sounds & app tab](images/settings-sounds.png)

| Sound | Means |
|---|---|
| Tick | A key press counted |
| Chime | The clip is saved |
| Three notes and "only … recorded" | The buffer didn't have as much as you asked for (the game just started, or settings were just saved); it saved what there is |
| Low tone | It could not save (the reason is in the log) |
| Bookmark | A bookmark was set |

Use the buttons to hear each one, and the slider to set the volume. *Say the clip length after saving* speaks the length after the chime.

- **Start EsteefCap with Windows** starts it in the tray when you sign in.
- **Tell me when a new version is out** checks GitHub every 6 hours and shows a notice; click it to update. *Check for updates* in the tray menu looks right away.

## 14. Problems and logs

**Right-click the tray icon > Logs > Save logs to Desktop** makes a zip with the log and your settings (the webhook removed) to send to the developer, for example in a [GitHub issue](https://github.com/Esteef-Ai/EsteefCap/issues). Say what you pressed and what happened.

| Problem | Try |
|---|---|
| Nothing is recorded in a game | If the game runs in a window, add it on the Capture tab. The status line in the tray menu says what EsteefCap is doing. |
| A key does nothing | Another program may use it: the Hotkeys tab shows clashes in red. Pick another key. |
| The clip has no sound from my friends | Most players play only track 1 (the game). Check the other tracks in an editor, or use a Discord audio key for the voice chat alone. |
| The mic track is silent | Pick your mic by hand on the Audio tab. Your track is silent on purpose except while your push-to-talk key is held. |
| My voice isn't in clips | Set your Discord push-to-talk key on the Audio tab. Without one, EsteefCap never records your mic. |
| Clips don't play or have no thumbnails | They may be H.265 on a PC without HEVC Video Extensions. Install them from the Microsoft Store, or set the encoder to an H.264 one. |
| Voice commands don't work | The Voice tab says why (for example, no English speech recogniser). Check that your mic is the one picked on the Audio tab. |
| A clip is shorter than asked | The buffer only has what was recorded since the game started (or since settings were saved). |

Settings and the log are in `%APPDATA%\EsteefCap`; the buffer defaults to `%LOCALAPPDATA%\EsteefCap\buffer`.

## 15. Questions

**Can anticheat flag EsteefCap?** EsteefCap doesn't inject anything into the game and draws no overlay. It captures with Windows Graphics Capture, the screen-capture API built into Windows, and listens to keys with `RegisterHotKey`.

**Does it slow my game down?** Encoding runs on the graphics card's video encoder, which is separate from the part that draws the game. In testing, a game running at about 240 FPS kept that frame rate while recording.

**Does it record when I'm not playing?** Only games (and windows you record with the record key on purpose). Outside games it keeps no picture, and only a few seconds of sound unless you turn on *Keep Discord voice chat when no game is running*.

**Is anything uploaded?** Only what you share to Discord yourself, to your own webhook. Voice commands are recognised on your PC. The update check reads the public releases page on GitHub.
