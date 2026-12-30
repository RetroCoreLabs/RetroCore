# RetroCore.UI.Sdl2

SDL3 glue between the `RetroCore.Cli.*` framework and a runner
that owns an SDL window (`retrocore-cli`), and the sound output and recording devices of both
`retrocore-cli` and the window program. The project and its classes
keep the name `Sdl2` from the time they used SDL2. Thin classes — the heavy lifting lives in
`RetroCore.UI.TextOverlay` (pure-C# state models) and
the package `SDL3-CS`.

## What it provides

- `Sdl2DisplaySurface` — `IDisplaySurface` implementation that wraps an
  `IntPtr` SDL window handle owned by the runner. `Open` calls
  `SDL.ShowWindow` / `SDL.RaiseWindow`; `Close` calls
  `SDL.HideWindow`.
- `Sdl2OverlayState` — composes `ScrollbackBuffer` + `LineEditorState`,
  tracks the F12 toggle, classifies incoming SDL_Keycodes into
  "machine input" / "overlay navigation" / "text input". The runner
  feeds SDL events in, queries `IsOpen` and the exposed state to
  render, and subscribes to `OnLineSubmitted` to forward typed lines
  to the Cli dispatcher.
- `Sdl2ScrollbackSink` — `ICommandOutputSink` that routes every write
  into a `ScrollbackBuffer` with the appropriate `ScrollbackLineKind`
  tag. Pair it with `Sdl2OverlayState.Scrollback` so command output
  lands where the runner renders it.
- `Sdl2AudioOutput` — `IAudioOutput`: plays the machine's sound on the default sound device. A
  thread keeps about 46 ms of it waiting in SDL, so the sound goes on while the .NET runtime
  clears its memory. That time is part of the engine's sound buffer, not extra delay.
- `Sdl2AudioInputs` — `IHostAudioInputs`: the computer's recording devices.
- `Sdl2TextPainter` — draws text with the terminal font inside the
  program, so no font library and no font file is needed.

## What it does NOT do

- **No layout of the overlay.** The runner paints the scrollback + line
  editor where it wants, with `Sdl2TextPainter` for the text.
- **No event pump.** The runner owns `SDL_PollEvent` and feeds
  keycodes / text input into `Sdl2OverlayState`.
- **No prompter.** `ICommandPrompter` is runner-scoped UI; a
  SDL-rendered picker ships later.

## Dependencies

- `RetroCore.Commands.Abstractions` — contracts.
- `RetroCore.Hosting` — `IAudioOutput`, `AudioPump`.
- `RetroCore.Hosting.Abstractions` — `IDisplaySurface`, `IHostAudioInputs`.
- `RetroCore.UI.TextOverlay` — state models.
- `RetroCore.Chips.Terminal` — the letters of `Sdl2TextPainter`.
- `RetroCore.Hosting.Gamepads` — brings SDL3-CS and the SDL3 library.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.UI.Sdl2
```

## Usage

```csharp
using RetroCore.UI.Sdl2;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->


## Controller ports

Game pads are no longer read here: the SDL2 joystick manager and its translation were removed on 2026-11-18. Both programs read pads through SDL3 in `RetroCore.Hosting.Gamepads`. See `src/docs/architecture/controller-input-design.md`.
