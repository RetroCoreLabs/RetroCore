# RetroCore.Machines.Generic68K

Minimal Motorola MC68000 machine — flat 1 MB RAM, no peripherals, reset vectors at $000000 (SSP) and $000004 (PC), big-endian. Built on the canonical SystemBus + MachineBuilder. Intended as the test harness for the complete MC68K CPU + debugger + DAP stack; not for emulating any specific real machine.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.Generic68K.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Generic68K
```

## Usage

```csharp
using RetroCore.Machines.Generic68K;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
