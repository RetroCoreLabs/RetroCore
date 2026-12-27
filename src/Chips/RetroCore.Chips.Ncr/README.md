# RetroCore.Chips.Ncr

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Chips.Ncr/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

NCR SCSI host adapter silicon — currently the 53C90 ESP. The chip
implements the SCSI bus arbitration / selection / phase logic and the
DMA engine that hands bytes off to the host bus. The bus-side CDB
decoder + target state machine lives in the partner package
[`RetroCore.Buses.SCSI`](https://retrocorelabs.github.io/RetroCore.Buses.SCSI/).

## What's in the package

| Chip               | File                          | Used by                                     |
|--------------------|-------------------------------|---------------------------------------------|
| NCR 53C90 (ESP)    | `src/SCSI/Ncr53C90.cs` (et al)| Sun-4c / Sun-4m workstations                |

Sun-specific glue (DMA gate, IOMMU integration on Sun-4m) lives in
`Chips.Sun.SunEspBoard`, not here.

## Consumers

- `RetroCore.Machines.Sun4c` (later — at its M3
  milestone for SunOS boot)
- `RetroCore.Machines.Sun4m` (now — blocked on S1)
- (future) NeXT / early Mac packages.

## Status — ACTIVE BLOCKER for Sun4m SunOS boot

The chip core accepts SELECT, but the SCSI target side returns no
data for the CDBs OpenBoot's `boot disk` issues (`INQUIRY`,
`TEST UNIT READY`, `REQUEST SENSE`, `READ CAPACITY`, `READ(6)`,
`READ(10)`). OBP reports `No valid state has been set by load or
init-program`. Full checklist in [`TODO.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Chips/RetroCore.Chips.Ncr/TODO.md) item **S1**.

This is the single biggest blocker for SunOS 4.1.4 boot on Sun-4m.

## Standards

- No LINQ / `foreach` / closures on hot paths.
- Chip metadata follows the `retrocore-chip-cli-decoration` skill.
- Reference for the target-side state machine: QEMU `hw/scsi/esp.c`
  + `hw/scsi/scsi-disk.c`.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Ncr
```

## Usage

```csharp
using RetroCore.Chips.Ncr;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.Ncr/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.Ncr/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.Ncr/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
