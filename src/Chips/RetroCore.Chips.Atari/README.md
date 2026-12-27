# RetroCore.Chips.Atari

Atari custom chips used by the Atari ST family. Currently ships: AtariSTDMA (custom DMA controller routing the WD1772 floppy controller through the system bus at $FF8604/$FF8606), AtariSTShifter (the GLUE/MMU/Shifter video chip — 320x200x16 / 640x200x4 / 640x400x2 mono modes, palette + scrollwidth, framebuffer rendering), IKBDController (HD6301-based keyboard / mouse / joystick controller emulated at the protocol level — the 8-bit Atari ST keyboard packet format).

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.Atari.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Atari
```

## Usage

```csharp
using RetroCore.Chips.Atari;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.Atari/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.Atari/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.Atari/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
