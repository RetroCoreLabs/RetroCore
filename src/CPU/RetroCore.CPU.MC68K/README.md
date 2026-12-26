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

## Canonical pattern completion

This package implements the full 8-point CPU completion checklist from
`src/docs/PACKAGE-STANDARD.md` §9 / `retrocore-cpu-design` skill:

- `MC68KCpu : CpuBase` — strongly-typed `Registers` / `Bus` / `Endian` /
  `AddressMask` populated by the constructor. `ExecuteOne` /
  `ExecuteOneSafe` / `ExecuteMany` are non-virtual hot-path methods.
- `MC68KRegisters : RegistersBase` — full `[Register]`-decorated dual
  surface. The mutable `CpuState` struct stays the single source of truth
  for the hot path; every architectural register is exposed as a thin
  property wrapper for `GetRegisterInfo()` / `GetRegisterLayout()`
  reflection (debugger UI, register-info DAP).
- `ICpuTracer` wiring inside `MC68KCpu.ExecuteOne` — single
  `TraceActive`-gated branch (`Tracer != null && TracingEnabled`); when
  off, the cost is one field read + one AND + one predictable-not-taken
  branch.
- `CpuBaseInheritanceTests` — proves bus identity, endian, address mask,
  reset semantics, and register-layout ordering match the canonical
  contract.
- 1M-instruction perf gate — `tests/MC68KPerfTests.cs` runs a
  1,000,000-NOP loop through `PerfHarness.RunAndRecord`, asserts a
  machine-agnostic floor of `> 1,000,000 instr/sec`, and appends one
  entry per run to `perf/perf-history.jsonl`. Throughput on a 12th-gen
  i7-12700 has historically ranged 23–50M instr/sec depending on JIT
  tier and machine load.

The 1505-test single-step / disassembly / EA / FPU / MMU coverage is
preserved verbatim — none of the canonical-pattern wiring changed any
existing test.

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

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.CPU.MC68K/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.CPU.MC68K/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.CPU.MC68K/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
