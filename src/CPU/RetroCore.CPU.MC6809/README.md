# RetroCore.CPU.MC6809

Motorola 6809 CPU emulator for the RetroCoreLabs Emulation ecosystem.

## Installation

```bash
dotnet add package RetroCore.CPU.MC6809
```

## Usage

```csharp
using RetroCore.CPU.Base;
using RetroCore.CPU.MC6809;

CpuMC6809 cpu = new CpuMC6809(systemBus);
cpu.Reset();
int cycles = cpu.ExecuteOne();

// The options are the same for every CPU. This one has no JIT, so it runs without and says so.
cpu.Use(new CpuOptions { Jit = CpuJit.On });
Console.WriteLine(cpu.RunsAs.Why);
```

## License

MIT License - see [LICENSE](LICENSE)
