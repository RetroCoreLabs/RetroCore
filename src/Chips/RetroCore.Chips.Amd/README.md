# RetroCore.Chips.Amd

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Chips.Amd/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

AMD silicon used in 1980s–90s workstations.

## What's in the package

| Chip          | File                      | Used by                                        |
|---------------|---------------------------|------------------------------------------------|
| Am7990 LANCE  | `src/Am7990Lance.cs`      | Ethernet on Sun-3 / Sun-4c / Sun-4m, DECstations, early Macs |
| Am9513 STC    | `src/Am9513STC.cs`        | System Timing Controller — programmable counter/timer used in various early systems |
| Am29F040B     | `src/Am29F040.cs`         | 512 KB flash memory — the EasyFlash cartridge of the C64 |

The Am7990 is the boot-relevant chip for the Sun port — the `SunLance`
wrapper in [`Chips.Sun`](https://retrocorelabs.github.io/RetroCore.Chips.Sun/) drives
it and adds Sun-specific DMA glue.

## Consumers

- `RetroCore.Machines.Sun3`
- `RetroCore.Machines.Sun4c`
- `RetroCore.Machines.Sun4m`
- (future) Mac68k / DECstation packages.

## Status

Chip cores are ported and unit-tested. Boot-side DMA wiring is
machine-specific — Sun-4m's LANCE DMA path goes through the IOMMU
once enabled; tracked in
[`Machines.Sun4m/TODO.md`](https://github.com/RetroCoreLabs/RetroCore.Machines.Sun4m/blob/master/TODO.md)
M-section.

## Standards

- No LINQ / `foreach` / closures on hot paths
  (`DOCS\CSharp_Coding_Standards.md`).
- Chip metadata follows the `retrocore-chip-cli-decoration` skill.

The package has no boot-blocking gaps today.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Amd
```

## Usage

```csharp
using RetroCore.Chips.Amd;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
