# RetroCore.CPU.Z80

Zilog Z80 CPU emulator for the RetroCoreLabs Emulation ecosystem. Inherits from CPU.Base with the Musashi-style dual register surface (CpuStateZ80 struct + [Register]-decorated property wrappers). Supports the full Z80 register file: main + shadow AF/BC/DE/HL, IX, IY, I, R, SP, PC, IFF1/IFF2, interrupt modes 0/1/2.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.CPU.Z80.html) for the full surface area exposed by this NuGet package.

## Hardware that holds the processor back

Some machines stop the clock of the Z80 for a few T-states, as the ULA of the ZX Spectrum does while it reads the picture memory. Such a machine gives the CPU a clock with `cpu.AttachBusClock(clock)`, an `IZ80BusClock`. The CPU then runs every instruction as its bus cycles: it tells the clock of each opcode fetch, memory read, memory write, port cycle, interrupt acknowledge and T-state without data before it begins, with the address on the bus and the T-states that have passed, and the clock answers with the T-states to wait. They are added at that point of the instruction, so every later cycle comes that much later. Data moves at the T-state of the cycle in which a real Z80 moves it. The order, length and address of the cycles are those of Zilog's *Z80 CPU User Manual* (UM0080).

Without a clock the CPU runs as before: whole instructions, with the T-states of the table.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.Z80
```

## Usage

```csharp
using RetroCore.CPU.Z80;

using RetroCore.CPU.Base;

CpuZ80 cpu = new CpuZ80(bus);
cpu.Reset();
int cycles = cpu.ExecuteOne();

// The options are the same for every CPU. This one has no JIT, so it runs without and says so.
cpu.Use(new CpuOptions { Jit = CpuJit.On });
Console.WriteLine(cpu.RunsAs.Why);
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
