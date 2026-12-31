# RetroCore.CPU.PowerPC

PowerPC CPU emulator for the RetroCoreLabs emulation ecosystem

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.CPU.PowerPC.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.PowerPC
```

## Usage

```csharp
using RetroCore.CPU.PowerPC;

using RetroCore.CPU.Base;

PowerPCCpu cpu = new PowerPCCpu(bus, CpuLevel.G3_750);
cpu.Reset();
int cycles = cpu.ExecuteOne();

// The options are the same for every CPU. This one has no JIT, so it runs without and says so.
cpu.Use(new CpuOptions { Jit = CpuJit.On });
Console.WriteLine(cpu.RunsAs.Why);
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
