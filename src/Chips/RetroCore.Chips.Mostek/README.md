# RetroCore.Chips.Mostek

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Chips.Mostek/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Mostek timekeeper / NVRAM family. BCD real-time clock + battery-backed
NVRAM in a single DIP package, used across Sun, SGI, and other late-
1980s / early-1990s workstations.

## What's in the package

| Chip       | NVRAM size | File                      | Notes                                            |
|------------|------------|---------------------------|--------------------------------------------------|
| MK48T02    | 2 KB       | `src/Mostek48T02.cs`      | Clock window at the top 8 bytes of NVRAM.        |
| MK48T08    | 8 KB       | `src/Mostek48T08.cs`      | Thin subclass; clock window at 0x1FF8..0x1FFF.   |

Both classes share the BCD calendar arithmetic, alarm trigger, and
battery-backed-RAM read/write path.

## IDPROM blob format

Sun systems store a 32-byte IDPROM blob (machine type, hostid, MAC
address, checksum) at the start of the NVRAM region. The helper that
formats it lives in [`Chips.Sun`](https://retrocorelabs.github.io/RetroCore.Chips.Sun/)
as `SunIdpromBlob.Format(...)` — call it once at machine init and
copy the result into `Mostek48T0x.NvramBytes[0..31]`.

## Consumers

- `RetroCore.Machines.Sun3`  (MK48T02)
- `RetroCore.Machines.Sun4c` (MK48T02)
- `RetroCore.Machines.Sun4m` (MK48T08)
- (future) SGI / DECstation / NeXT packages.

## Status

Chip cores are ported and unit-tested. The CHRP-partition checksum
that OBP / SunOS verify on the NVRAM env-var partition is **NOT** yet
computed when env-vars are written — see item **S2** in
[`Chips.Sun/TODO.md`](https://github.com/RetroCoreLabs/RetroCore.Chips.Sun/blob/master/TODO.md).
The helper to compute it will land in either this package or
`Chips.Sun` depending on whether it's Sun-specific.

## Standards

- No LINQ / `foreach` / closures on hot paths.
- Chip metadata follows the `retrocore-chip-cli-decoration` skill.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Mostek
```

## Usage

```csharp
using RetroCore.Chips.Mostek;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.Mostek/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.Mostek/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.Mostek/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
