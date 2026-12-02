EsteefCap {version} by Esteef.Ai
==============================

Retroactive game clipping: press a key and save what already happened.

START
  1. Keep this whole folder together: EsteefCap.exe needs the "ffmpeg" folder beside it.
  2. Double-click EsteefCap.exe. If Windows says "Windows protected your PC",
     click "More info", then "Run anyway" (the exe isn't signed yet).
  3. EsteefCap sits in the system tray (by the clock; click the ^ arrow if you don't see it).
     The first start opens the settings window.

NEEDS
  Windows 10 (2004 or newer) or Windows 11. NVIDIA is the tested path;
  AMD and Intel cards work too but are new and less tested.
  Nothing else to install: .NET and ffmpeg are included.

KEYS (change them in the settings)
  Ctrl+F9   tap: 1 tap = last 15 s, 2 taps = 30 s, 3 taps = 45 s ... (ends at your first tap)
  Ctrl+F10  last 60 seconds
  Ctrl+F11  last 5 minutes
  Ctrl+F12  within 30 s after a save: make that clip 15 s longer, backwards
  Ctrl+F8   bookmark the moment (save it later)
  Ctrl+Shift+F10  last 60 seconds of sound only
  Ctrl+F7   record the window in front from now; press again to stop

  Clips go to Videos\EsteefCap\<game>.
  Double-click the tray icon for Clips and moments: play, trim, share to Discord,
  vertical 9:16, bookmarks and suggested loud moments.
  Voice commands ("Cap, clip that") are off by default: Settings > Voice.
  Updates: right-click the tray icon > Check for updates.

PROBLEMS?
  Right-click the tray icon > Logs > "Save logs to Desktop".
  Attach the zip to an issue: https://github.com/Esteef-Ai/EsteefCap/issues
  Full tester guide: https://github.com/Esteef-Ai/EsteefCap/blob/main/TESTING.md

Third-party software (FFmpeg under the LGPL v3): see THIRD-PARTY-NOTICES.txt.
