# RetroCore.Chips.GeneralInstruments

General Instrument chip family (AY-3-8910 lineage). Currently ships AY-3-8910 / AY-3-8912 / AY-3-8913 programmable sound generator — 3 square-wave tone channels, noise generator, envelope generator with 16 shapes, 0 / 1 / 2 parallel I/O ports depending on variant. Used by Amstrad CPC, MSX, ZX Spectrum 128+, Oric, Tiki-100, SAM Coupé. Also ships the ER3400 EAROM (1024 x 4-bit electrically alterable ROM, MNOS: read / write-clears-bits / word erase / block erase, with a 512-byte packed persistence image; the TDV-2215 terminal's setup memory). Also ships Yamaha YM2149 (the 8910-licensed variant on Atari ST, MSX, NDR Klein-Computer 84) — exposes the chip as a memory-mapped pair (address latch + data) at the Atari ST $FF8800 wiring, with named-delegate Port A / Port B write events used for floppy drive select on the ST.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.GeneralInstruments.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.GeneralInstruments
```

## Usage

```csharp
using RetroCore.Chips.GeneralInstruments;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.GeneralInstruments/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.GeneralInstruments/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.GeneralInstruments/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
