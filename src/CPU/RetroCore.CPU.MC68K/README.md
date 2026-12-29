# RetroCore.CPU.MC68K

Motorola 68000-family CPU emulator (68000 / 68010 / 68020 / 68030 / 68040 / 68060)
for the RetroCoreLabs emulation ecosystem.

## Installation

```bash
dotnet add package RetroCore.CPU.MC68K
```

## Usage

```csharp
using RetroCore.Abstractions.Bus;
using RetroCore.CPU.MC68K;

ISystemBus bus = /* canonical SystemBus from MachineBuilder */;
MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
cpu.Reset();
cpu.ExecuteOne();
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
