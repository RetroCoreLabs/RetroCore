# RetroCore.CPU.Intelx86

Intel x86 family CPU emulator (8086 / 8088 / 80186 / 80286 / 80386 /
80486, real mode + protected mode). Silicon level is selected at
construction time via the `CpuLevel` ctor parameter. See
`src/docs/README.md` for scope, architecture overview,
**SingleStepTests/8088 conformance status** (99.30 % across ~3 M
cases — **zero unresolved failures**; remaining 21 K cases are
legacy-parity DIV / IDIV undefined-flag tolerance), and re-run
instructions. **Protected-mode architecture** (segmentation,
paging, gates, task switching) is documented in
`docs/protected-mode.md`. See `CHANGELOG.md` for release history.

Protected mode covers descriptor-walking segmentation
(GDT/LDT), 32-bit paging with PSE/PGE, fault delivery (#GP/#PF/
#NP/#SS/#TS/#DF/triple-fault), CPL transitions with TSS-based
stack switch, conforming code segments, 16- and 32-bit interrupt/
trap/call/task gates, 32-bit IRET with CPL restore, and full
hardware task switching for 32-bit TSS.

**Floating-point unit (2026-11-18):** the i486 DX's on-chip x87 unit can be fitted with
`Cpu8086.FitMathUnit(true)` (80486 only; without it the 486 is the 486 SX). It computes in
the 80-bit format through `RetroCore.Common.SoftFloat`, never through a host
`double`. An unmasked overflow or underflow with a register destination writes the result
with its exponent biased by 24576 and sets ES, the fault following at the next math
instruction (i486 Programmer's Reference Manual 1992, 16.2.5). Code in `src/MathUnit/`, tests
in `tests/Instructions/X87MathUnitTests.cs`.

> Renamed from `RetroCore.CPU.Intel8086`. The original 8086 port came first;
> the dispatch table was then extended to cover the rest of the
> Intel real-mode family, so the package was renamed to reflect the
> broader scope. Silicon-specific type names (`Cpu8086`,
> `Intel8086Registers`, `RealModeSegmenter`, ...) are deliberately
> retained — mirroring the `Chips.MC68K` family-package pattern.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.CPU.Intelx86
```

## Usage

```csharp
using RetroCore.CPU.Intelx86;

using RetroCore.CPU.Base;

Cpu8086 cpu = new Cpu8086(bus);                              // an 8086
Cpu8086 cpu486 = new Cpu8086(bus, CpuLevel.Intel80486);

cpu.Reset();
int cycles = cpu.ExecuteOne();

// The options are the same for every CPU. This one has no JIT, so it runs without and says so.
cpu.Use(new CpuOptions { Jit = CpuJit.On });
Console.WriteLine(cpu.RunsAs.Why);
```

## License

MIT License — see [LICENSE](LICENSE).

Parts of this package come from [MAME](https://github.com/mamedev/mame), each under its own licence: see
`THIRD-PARTY-NOTICES.txt`.

<!-- END nuget-template-sections -->
