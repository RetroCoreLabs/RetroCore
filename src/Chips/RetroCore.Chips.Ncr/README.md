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
- `RetroCore.Machines.Sun4m`
- (future) NeXT / early Mac packages.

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

Parts of this package come from [MAME](https://github.com/mamedev/mame), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

<!-- END nuget-template-sections -->
