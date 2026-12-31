# RetroCore.CPU.MOS6502

MOS Technology 6502 and WDC 65C02 CPU emulator package.

See `src/docs/README.md` (the packed NuGet readme) for current port status and variant coverage. Authoritative layout and coding rules for this package live in:

- `..\docs\PACKAGE-STANDARD.md` (§6.12 + §6.12a — dual-surface registers, typed Registers / Instructionset / Disassembler fields, non-virtual `ExecuteOne()`).
- `..\..\DOCS\CSharp_Coding_Standards.md`
- `..\..\DOCS\CpuEmulation_CodingStandards.md`

## Cycle / bus-trace accuracy

Measured against the Tom Harte SingleStepTests corpus: **256/256 opcodes correct** (~2.56M cases); the per-cycle bus trace is exact for **96/256** opcodes. The other 160 differ by missing internal "dummy" cycles.
Current decision: measure + document only — no in-tree machine needs sub-instruction
bus timing yet.

## Build

From this folder:

```
dotnet build RetroCore.CPU.MOS6502.sln
```

## Test

```
dotnet test RetroCore.CPU.MOS6502.sln
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.MOS6502
```

## Usage

```csharp
using RetroCore.CPU.MOS6502;

using RetroCore.CPU.Base;

CpuMOS6502 cpu = new CpuMOS6502(bus);                                 // an NMOS 6502
CpuMOS6502 cmos = new CpuMOS6502(bus, CpuLevel6502.CMOS_65C02);

// A machine whose chips have to see each access in its own clock.
CpuMOS6502 exact = new CpuMOS6502(bus, CpuLevel6502.NMOS, new CpuOptions { Timing = CpuTiming.Accurate });
exact.AttachAccessClock(clock);                                       // without it the first run is an error

cpu.Reset();
int cycles = cpu.ExecuteOne();
```

<!-- END nuget-template-sections -->
