# RetroCore.Buses.SCSI

SCSI bus protocol emulation for the RetroCore ecosystem. Provides the wired-OR control bus, REQ/ACK byte handshake, target FSM (SCSIFullDevice), SCSI message/command/status/sense plumbing, and the ISCSIStorageBackend contract that lets a host machine plug storage into emulated SCSI peripherals.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Buses.SCSI.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Buses.SCSI
```

## Usage

```csharp
using RetroCore.Buses.SCSI;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

Parts of this package come from [MAME](https://github.com/mamedev/mame), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

<!-- END nuget-template-sections -->
