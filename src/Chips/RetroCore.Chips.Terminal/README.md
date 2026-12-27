# RetroCore.Chips.Terminal

Software terminal as a display chip — an ANSI-aware character grid with bitmap-font rasteriser that satisfies IDisplayChip. Drop-in default UI for machines that don't bring their own VDG/CRTC: a UART byte goes in, an ARGB framebuffer comes out. Ships TerminalBase (cursor + grid + ANSI CSI decoder), TerminalAnsi (minimal ANSI subclass), AnsiDecoder, Termcap, FontVT100 bitmap font (16×20 glyphs, 80×25 grid), and TerminalDisplay (the IDisplayChip wrapper). UI-toolkit agnostic — keyboard input arrives as HostKey from Abstractions.Input.

## Fonts (no ROM files)

This package loads no ROM file. Its fonts are glyph tables typed into the source
(`src/FontBitmaps/`), not dumps of a chip, so a file checksum does not apply. Where each came from,
as recorded:

| Font | Where it came from | Licence |
|---|---|---|
| `FontVT100` (16 x 20) | the code says it was rebuilt from the VT100's character ROM, and names <https://www.masswerk.at/nowgobang/2019/dec-crt-typography> | the code says public domain; not checked |
| `FontVT220_small` | <https://vt100.net/dec/vt220/glyphs> | not known |
| `FontVT320` | <https://vt100.net/dec/vt320/glyphs> (named in `TerminalFont.cs`) | not known |
| `FontTDV2200` | the ND wiki and <https://sites.google.com/site/tingox/tdv2200> | not known |
| `FontVDU301` | source not recorded (checked the file header, this README and the file's git history) | not known |
| `FontBedstead` | Bedstead 3.261 by Ben Harris, <https://bjh21.me.uk/bedstead/>, mirror <https://github.com/glxxyz/bedstead>; see `docs/FontBedstead.md` | public domain (mirror: CC0-1.0) |

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.Terminal.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Terminal
```

## Usage

```csharp
using RetroCore.Chips.Terminal;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.Terminal/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.Terminal/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.Terminal/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
