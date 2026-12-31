# RetroCore.CPU.Base

Per-domain base for the RetroCoreLabs Emulation CPU.* family of packages.

## What's in here (v0.1.0)

Shared self-contained pieces that every concrete CPU package wants:

- **Runtime enums** — `IrqType`, `StopMode`, `BlockingState`, `BreakpointType`.
- **`InstructionFlags`** + `InstructionFlagsHelper` — cross-architecture instruction-metadata flags used for call-stack tracking, CFG construction, and data-flow analysis. Full behavioural docstrings preserved from `Emulated.HW`.
- **`CpuOptions`**, **`CpuRunsAs`** — how a CPU shall run, and what it makes of it; the same for every CPU package (see Usage).
- **`BreakPoint`** — small data class for identifying a debugger breakpoint.

## Depends on

- `RetroCore.Abstractions`
- `RetroCore.Common`

## License

MIT — see [LICENSE](LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.Base
```

## Usage

```csharp
using RetroCore.CPU.Base;

// Every CPU takes the same options as the last parameter of its constructor. Leave them out for "automatic".
CpuMOS6502 cpu = new CpuMOS6502(bus, CpuLevel6502.NMOS, new CpuOptions { Jit = CpuJit.On });

// What only makes it faster is no error where it is missing: the CPU runs without it and says why.
Console.WriteLine(cpu.RunsAs.Why);   // This processor has no JIT.

// Later, while the CPU stands still.
cpu.Use(cpu.Options with { Jit = CpuJit.Off });
```

<!-- END nuget-template-sections -->
