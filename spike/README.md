# Phase 0 spike

Throwaway proof-of-concept scripts. The real app (phase 1) replaces all of this.

| File | What it does |
|---|---|
| `target.bat` | Stand-in game: an ffplay window titled `EsteefCapTarget`, a moving test pattern that flashes white top-left and beeps (1 kHz) for 0.1 s every second |
| `CapAudio/` | C# (.NET 10, NAudio 3.3): captures one process's audio (`--pid`), the whole output mix (`--system`) or the mic (`--mic`) and streams 48 kHz float stereo to a named pipe, on a QPC timeline that starts at `--t0` (unix µs) |
| `rec.py` | Records the window plus audio tracks into 1 s MPEG-TS chunks in `buf/` (`--seconds`, `--mic`, `--system`, `--capture ddagrab`) |
| `SyncTarget/` | Precise sync reference (C# window): beeps once a second and flashes exactly while the sound card plays the beep. Logs flash and beep times next to the exe |
| `measure.py` | Audio-minus-video offset, spread and drift of a recording, on its own timeline (`-copyts`, every frame kept) |
| `vlat.py` / `alat.py` | With SyncTarget: video stamp vs real flash time, audio stamp vs real beep hand-off time |
| `latdiag.py` | How late ffmpeg pulls each captured frame |
| `winrect.py` | Prints a window's client area on screen (for the `ddagrab` crop) |

Typical run:

```
SyncTarget/bin/Release/net10.0-windows10.0.19041.0/SyncTarget.exe   (leave it open)
python rec.py --title EsteefCapSync --seconds 60
cat buf/*.ts > joined.ts
python measure.py joined.ts
```

Build the tools: `dotnet build -c Release` in `CapAudio/` and `SyncTarget/`.

Results: [RESULTS.md](RESULTS.md).
