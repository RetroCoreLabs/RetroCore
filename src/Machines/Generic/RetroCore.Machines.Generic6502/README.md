# RetroCore.Machines.Generic6502

Minimal MOS 6502 machine — flat 64 KB RAM, no peripherals, reset vector at $FFFC/$FFFD pointing to $F000. Built on the canonical SystemBus + MachineBuilder. Intended as the test harness for the complete CPU + debugger + DAP stack; not for emulating any specific real machine.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.Generic6502.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Generic6502
```

## Usage

```csharp
using RetroCore.Machines.Generic6502;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
