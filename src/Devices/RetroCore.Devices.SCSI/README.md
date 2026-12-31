# RetroCore.Devices.SCSI

SCSI target devices for the RetroCore ecosystem. Ships the data-driven SCSIConfigurableHDD that subclasses SCSIFullDevice from RetroCore.Buses.SCSI and exposes ISCSIConfigurable for runtime introspection. Storage flows through the ISCSIStorageBackend plug-in supplied by the host machine. Sibling devices (SCSIFloppy, SCSIHDD+Micropolis, SCSICDROM, SCSITape) land in subsequent commits.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Devices.SCSI.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Devices.SCSI
```

## Usage

```csharp
using RetroCore.Devices.SCSI;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

Parts of this package come from [MAME](https://github.com/mamedev/mame), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

<!-- END nuget-template-sections -->
