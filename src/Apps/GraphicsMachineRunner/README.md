# GraphicsMachineRunner (SDL3)

> See [`src/machine-run.md`](../../machine-run.md) for the full inventory of machine-launch entry points, and the `src/Makefile` for `make graphics` / `make graphics-<id>` shortcuts (auto-builds the machine package first).

Path in the repository: `src\Apps\GraphicsMachineRunner\`

SDL3-based graphical front-end for the new NuGet Tiki100 machine.  Generic enough to be reused for future graphical machines (C64, Spectrum, Dragon 32, etc.) by swapping the machine type and the native resolution constants.

## Architecture

- **`Program.cs`** — SDL3 init, window + renderer + streaming ARGB texture, event loop, frame pacing.
- SDL keycode translation lives in `RetroCore.UI.Sdl3.Sdl3KeyTranslation` (`SDL_Keycode → RetroCore.Abstractions.Input.HostKey` table).  The machine itself has no SDL3 dependency; translation happens at the runner boundary only.

## Usage

From the repo root:

```bat
cd src\Apps\GraphicsMachineRunner
dotnet run -- [--dir PATH] [--floppy=N=image.dsk] [--hdd=N=disk.img]
```

- `--dir PATH` — base directory for subsequent relative paths.
- `--floppy=N=file` — mount floppy file as drive N (0..3).
- `--hdd=N=file` — mount hard-disk image as drive N (0..1).

Keyboard:
- `Shift+Esc` — quit.
- `Esc` on its own is mapped to the TIKI BRYT (break) key.

## License

MIT.
