# RetroCore.Machines.CPM80

**First start:** [the machine's help](src/Help/Cpm80/about.md). In the program: `machine.help cpm80`.

Minimal CP/M 2.2 machine for the RetroCoreLabs Emulation ecosystem — Intel 8080 CPU + flat 64KB RAM + BDOS syscall trap at 0x0005. Intended for running CP/M diagnostic binaries (8080PRE.COM, TEST8080.COM, 8080EXM.COM) to validate the 8080 instruction set end-to-end. No disk, no FCB, no CCP command interpreter — just enough BDOS to run a single .COM file and capture its console output.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.CPM80.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.CPM80
```

## Usage

```csharp
using RetroCore.Machines.CPM80;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
