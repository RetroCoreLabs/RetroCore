# RetroCore.CPU.RiscV

RISC-V CPU emulator for RetroCore. Today: RV32I and RV64I, with M, A, F, D, C, Zba, Zbb,
Zbs, Zicsr, Zifencei, Zicntr, Zihpm and Sstc, in machine, supervisor (Sv32, Sv39) and user mode.
F and D compute through `Common.SoftFloat` (Berkeley SoftFloat-3e) on raw bits, never host
floating point.

`RunAhead` runs decoded runs: straight lines of instructions in one 4 KiB page, decoded once.
A JIT to x86-64 is being built (`CpuOptions.Jit`; automatic means off; x86-64 Windows and Linux only,
through the `RetroCore.NativeCode` package). So far it translates I and M on RV64 and RV32, their C
forms, branches, jumps, Zbb, and integer loads and stores and the atomics straight in RAM
through inline page tables; every other instruction ends the block and runs as with the JIT
off. The first 2 billion desktop-boot instructions run
1.8 to 2.2 times as fast with it on (measured 2026-10-31).

On a computer that cannot run generated code the hart runs with its own routines, and `RunsAs.Why`
says so. Generated code is not used while a debugger client is connected or while a breakpoint, a
watch, a trace or a listener on the bus is set. One that is set while generated code runs ends it at
the end of the block, or at the next turn of a loop in it.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.CPU.RiscV.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.RiscV
```

## Usage

```csharp
using RetroCore.CPU.Base;
using RetroCore.CPU.RiscV;

CpuRiscV hart = new CpuRiscV(bus, CpuLevel.RV32I_MAFD_None, new CpuOptions { Jit = CpuJit.On });
hart.Reset();
Console.WriteLine(hart.RunsAs.Why);      // empty, or why the JIT is off

// As many instructions as may run before a device is due, or one.
int ran = hart.RunAhead(1000);
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
