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

Parts of this package come from [MAME](https://github.com/mamedev/mame), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

<!-- END nuget-template-sections -->
