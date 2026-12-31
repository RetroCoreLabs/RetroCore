# RetroCore.CPU.MC68K

Motorola 68000-family CPU emulator (68000 / 68010 / 68020 / 68030 / 68040 / 68060)
for the RetroCoreLabs emulation ecosystem.

## Based on Musashi

This package is based on a port to C# of [Musashi](https://github.com/kstenerud/Musashi), the
portable Motorola 680x0 emulator written in C by **Karl Stenerud**
(Copyright © 1998-2001 Karl Stenerud, MIT licence). The flag handling, the shift tables, the
instruction handlers and the idea of generating handlers from templates come from Musashi. The
code has been changed and extended since; faults in it are ours.

[C# templates compared with Musashi's](src/docs/CSharp-Templates.md) explains how the C# version is
built and where it differs.

## Installation

```bash
dotnet add package RetroCore.CPU.MC68K
```

## Usage

```csharp
using RetroCore.Abstractions.Bus;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;

ISystemBus bus = /* canonical SystemBus from MachineBuilder */;
MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
cpu.Reset();
int cycles = cpu.ExecuteOne();

// A machine whose chips have to see each access in its own clock (68000 to 68030).
MC68KCpu exact = new MC68KCpu(bus, CpuLevel.M68000, options: new CpuOptions { Timing = CpuTiming.Accurate });
exact.AttachAccessClock(clock);      // without it the first run is an error
```

## Features

- 68000 / 68010 / 68020 / 68030 / 68040 / 68060 instruction sets, with
  CPU-level filtering on every dispatch entry.
- Full FPU emulation (68881 / 68882 / integrated 68040) and 68030 / 68040
  MMU translation.
- 65,536-entry flat dispatch table built once from `[Opcode]` metadata.
- Musashi-style individual flag fields for branch-free CCR / SR
  reconstruction.
- Two NuGet variants from the same source:
  - `RetroCore.CPU.MC68K` — cycle-accurate (`#if
    CYCLE_ACCURATE`).
  - `RetroCore.CPU.MC68K.Fast` — throughput-optimised, no
    cycle accounting.

## Building

```bash
dotnet build RetroCore.CPU.MC68K.sln
dotnet test  RetroCore.CPU.MC68K.sln
```

## License

MIT License — see [LICENSE](LICENSE).

The licences of the code this package is based on, Musashi (MIT) and parts of MAME's 68030 memory
management (BSD-3-Clause), are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Keep that file
with every copy.
