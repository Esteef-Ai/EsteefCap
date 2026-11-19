# EsteefCap

**Retroactive game clipping that lets you choose the clip length when you press the key.** By Esteef.Ai.

EsteefCap records your game window into a rolling buffer and saves what *already happened*:

- **Fixed keys:** set up as many as you want, for example F9 = last 15 s, F10 = last 60 s, F11 = last 5 min.
- **Tap key:** one tap = 15 s, two taps = 30 s, three = 45 s… up to your buffer length. The clip ends at your first tap, so the time you spend tapping is never lost.
- **Extend key:** saved too little? Press it right after a save, and the last clip gets longer backwards.
- **Separate audio tracks:** game, voice chat and mic are kept apart, so you can mute yourself after the fact.
- **No overlay:** you hear a tick per tap, then a chime (optionally a voice says the length). Nothing is drawn over or injected into the game.
- **NVIDIA NVENC** hardware encoding (H.264 / HEVC / AV1). Support for AMD is planned.

> Status: **design stage.** See [DESIGN.md](DESIGN.md) for the architecture and the phase plan.

Windows 10 2004+ / Windows 11.
