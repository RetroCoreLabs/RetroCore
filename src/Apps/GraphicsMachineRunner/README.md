# GraphicsMachineRunner (SDL2)

> See [`src/machine-run.md`](../../machine-run.md) for the full inventory of machine-launch entry points, and the `src/Makefile` for `make graphics` / `make graphics-<id>` shortcuts (auto-builds the machine package first).

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\GraphicsMachineRunner\`

SDL2-based graphical front-end for the new NuGet Tiki100 machine.  Generic enough to be reused for future graphical machines (C64, Spectrum, Dragon 32, etc.) by swapping the machine type and the native resolution constants.

## Architecture

- **`Program.cs`** — SDL2 init, window + renderer + streaming ARGB texture, event loop, frame pacing.
- SDL keycode translation lives in `RetroCore.UI.Sdl2.Sdl2KeyTranslation` (`SDL_Keycode → RetroCore.Abstractions.Input.HostKey` table).  The machine itself has no SDL2 dependency; translation happens at the runner boundary only.

## Usage

From the repo root:

```bat
cd E:\Dev\Repos\Ronny\RetroCore\src\Apps\GraphicsMachineRunner
dotnet run -- [--dir PATH] [--floppy=N=image.dsk] [--hdd=N=disk.img]
```

- `--dir PATH` — base directory for subsequent relative paths.
- `--floppy=N=file` — mount floppy file as drive N (0..3).
- `--hdd=N=file` — mount hard-disk image as drive N (0..1).

Keyboard:
- `Shift+Esc` — quit.
- `Esc` on its own is mapped to the TIKI BRYT (break) key.

## Phase 7 scope (first cut)

- ✅ Window + framebuffer blit at 1024×256 native → 1024×512 window (2× Y scaling).
- ✅ Key translation table — full ANSI + Nordic (Å / Æ / Ø) + numeric keypad + function keys + navigation cluster.
- ⏳ **Audio** — AY-3-8912 output via `SDL_OpenAudioDevice` + mixer ring buffer.  Deferred to follow-up (machine emits audio samples via `SoundMixer.Render` — just needs a queue-based callback wiring).
- ⏳ **Joystick** — TIKI-100 joystick ports.  Not in the first cut.

## Known follow-ups before TIKO boot is confirmed

- Floppy BIOS probe may need cycle-accurate CTC timing to tick at 50 Hz VBlank rate — current Run loop uses per-instruction `cycles` accumulation which is approximate.
- Display's `HasFrame` latch + VSYNC event wiring from the machine's `OnCycle` hook through to the runner's frame pace (currently runs at fixed 50 Hz via `SDL_Delay`, independent of emulated VSYNC).

## License

MIT.
