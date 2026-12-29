# RetroCore.Machines.Generic8080

Minimal Intel 8080 machine for complete-stack validation of the RetroCoreLabs Emulation ecosystem — composes an 8080 CPU, a flat 64KB RAM bus, and a MachineBase Run loop. Intended as the thin smoke-test harness for the CPU.Intel8080 package; CP/M-specific machinery (BDOS intercepts, disk controllers) lives in a separate Machines.CPM80 package.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.Generic8080.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Generic8080
```

## Usage

```csharp
using RetroCore.Machines.Generic8080;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
