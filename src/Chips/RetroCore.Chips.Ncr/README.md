# RetroCore.Chips.Ncr

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Chips.Ncr/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

The SCSI controller chips of NCR that sit between a computer and its SCSI bus. Each chip does the arbitration, the
selection, the bus phases, DMA and the interrupts itself. The bus and the base of the drives are in the partner package
`RetroCore.Buses.SCSI`, the drives in `RetroCore.Devices.SCSI`.

## What's in the package

| Chip | Folder | Used by |
|------|--------|---------|
| NCR 5380, with the 53C80 and the AMD Am5380 | `src/SCSI/NCR5380` | Sun-3, Macintosh, Apple II SCSI card |
| NCR 53C90 family (ESP) | `src/SCSI/NCR53C90` | Sun-4c and Sun-4m workstations |

What belongs to a board and not to the chip, such as the DMA circuit of the Sun boards, is in the package of that board.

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
