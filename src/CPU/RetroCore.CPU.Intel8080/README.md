# RetroCore.CPU.Intel8080

Intel 8080 / 8085 CPU emulator for the RetroCoreLabs Emulation ecosystem. Inherits from CPU.Base (typed Registers, Instructionset, Disassembler fields — no casts, no generics). Supports attachable debugger, tracer, and the machine-adaptive perf harness out of the box.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.CPU.Intel8080.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.Intel8080
```

## Usage

```csharp
using RetroCore.CPU.Intel8080;

using RetroCore.CPU.Base;

Cpu8080 cpu = new Cpu8080(bus);                              // an 8080
Cpu8080 cpu85 = new Cpu8080(bus, Cpu8080.CpuType.CPU8085);

cpu.Reset();
int cycles = cpu.ExecuteOne();

// The options are the same for every CPU. This one has no JIT, so it runs without and says so.
cpu.Use(new CpuOptions { Jit = CpuJit.On });
Console.WriteLine(cpu.RunsAs.Why);
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
