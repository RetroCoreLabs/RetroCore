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

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.UI.Sdl2/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.UI.Sdl2/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.UI.Sdl2/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Controller ports

Game pads are no longer read here: the SDL2 joystick manager and its translation were removed on 2026-11-18. Both programs read pads through SDL3 in `RetroCore.Hosting.Gamepads`. See `src/docs/architecture/controller-input-design.md`.
