# RetroCore.Chips.Apple

Apple peripheral chip emulations: IWM (Integrated Woz Machine) floppy controller and related support chips.

## ROMs

This package holds no ROM data. `AppleADBModemPic` runs the ADB transceiver chip's firmware
(342S0440-B, `342s0440-b.bin`, 1,024 bytes, CRC32 `cffb33eb`), which the machine using it hands
over; where that file comes from is written in the MacClassic and MacIIci READMEs (source not
recorded). The tests read their own copy from `tests/Harness/Firmware`, which is not committed.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.Apple.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Apple
```

## Usage

```csharp
using RetroCore.Chips.Apple;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.Apple/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.Apple/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.Apple/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
