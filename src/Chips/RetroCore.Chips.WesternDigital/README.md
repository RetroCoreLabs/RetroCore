# RetroCore.Chips.WesternDigital

Western Digital peripheral chip family. Currently ships: WD17XX/WD27XX floppy-disk controller (FD1791-FD1797/WD2791-WD2797 — used by Tiki-100, Dragon 32/64 via DragonDOS, many CP/M machines), the WD1010 MFM hard-disk controller and the WD33C93A SCSI bus controller. Machines consume chips via IIODevice attachment on SystemBus. Interrupt generation surfaces as events — the host wires the chip's IRQ line to the CPU so chip packages stay CPU-agnostic.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.WesternDigital.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.WesternDigital
```

## Usage

```csharp
using RetroCore.Chips.WesternDigital;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.WesternDigital/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.WesternDigital/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.WesternDigital/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
