# RetroCore.UI.TextOverlay

Zero-dependency, pure-C# state models for text-overlay Cli surfaces. The
state machines inside this package drive:

- SDL2 runner's dropdown overlay (`src/UI/RetroCore.UI.Sdl2/`
  consumes them).
- Avalonia runner's terminal / REPL pane.
- Any other host that wants line-editor / scrollback logic without
  tying itself to `System.Console`.

## What's in here

- `ScrollbackBuffer` — fixed-capacity ring buffer of text lines with
  line-kind tagging (command / machine-IO / trace / async).
- `LineEditorState` — insert/backspace/delete/navigation/history/tab
  state machine. Renders by exposing `Text` / `Caret` / completion
  state; the host draws.

## Non-goals

- No rendering. No `System.Console` calls, no SDL calls, no Avalonia
  bindings. Host adapters render the exposed state.
- No input event types. The state methods take primitive values
  (`char`, `int`); the host translates its native events.
- No async. Per `feedback_no_async.md`, every method is synchronous.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.UI.TextOverlay
```

## Usage

```csharp
using RetroCore.UI.TextOverlay;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.UI.TextOverlay/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.UI.TextOverlay/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.UI.TextOverlay/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
