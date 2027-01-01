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

Parts of this package come from [MAME](https://github.com/mamedev/mame), each under its own licence: see
`THIRD-PARTY-NOTICES.txt`.

<!-- END nuget-template-sections -->
