# RetroCore.UI.Sdl2

SDL2 glue between the `RetroCore.Cli.*` framework and runners
that own an SDL window (`GraphicsMachineRunner` today, future
SDL-hosted tools tomorrow). Thin classes — the heavy lifting lives in
`RetroCore.UI.TextOverlay` (pure-C# state models) and
`Emulated.SDL2Wrapper` (SDL2-CS P/Invoke).

## What it provides

- `Sdl2DisplaySurface` — `IDisplaySurface` implementation that wraps an
  `IntPtr` SDL window handle owned by the runner. `Open` calls
  `SDL.SDL_ShowWindow` / `SDL.SDL_RaiseWindow`; `Close` calls
  `SDL.SDL_HideWindow`.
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

## What it does NOT do

- **No pixel rendering.** No bitmap font, no SDL texture blits. The
  runner paints the scrollback + line editor however it wants. That
  avoids a hard choice between SDL_ttf / bitmap-font / SDL2_gfx.
- **No event pump.** The runner owns `SDL_PollEvent` and feeds
  keycodes / text input into `Sdl2OverlayState`.
- **No prompter.** `ICommandPrompter` is runner-scoped UI; a
  SDL-rendered picker ships later.

## Dependencies

- `RetroCore.Commands.Abstractions` — contracts.
- `RetroCore.Hosting.Abstractions` — `IDisplaySurface`.
- `RetroCore.UI.TextOverlay` — state models.
- `Emulated.SDL2Wrapper` — SDL2-CS P/Invoke binding (local).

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
