# RetroCoreLabs Emulation Ecosystem Architecture

## Hybrid Dependency Graph

Packages are organised by **domain** (what subject matter they cover) below a thin shared root. Domain-separated base packages keep the blast radius of breaking changes small: a change to `CPU.Base` does not force `Chips.*` packages to rebuild, and vice versa.

```
                RetroCore.Abstractions          Tier 0 — pure contracts
                  (ISystemBus, IChip, IMemoryDevice,                    zero internal deps
                   IIODevice, Endian, DataSize,
                   MemoryAccessType, ReadFlags,
                   CartridgeType, CpuLevel,
                   OperationSize, AddressMode, FpuType)
                              │
                RetroCore.Common                Tier 1 — shared utilities
                  (purpose-built static Logger                          depends on Abstractions only
                   for HW/CPU/device debug output,
                   Numeric, NumericPresentation)
                              │
          ┌───────────────────┼───────────────────────┐
          │                   │                       │
  RetroCoreLabs.     RetroCoreLabs.         RetroCoreLabs.
  Emulation.CPU.Base  Emulation.Chips.Base    Emulation.Machines.Base
  (CpuBase,           (ChipBase)              (MachineBase,
   RegistersBase,                              MachineDescriptionAttribute,
   IrqType, StopMode,                          MachineRunState,
   InstructionBase,                            AttachDebugger wiring)
   FetchedInstructionBase,
   IInstructionset,
   DisassemblerBase,
   ICpuTracer + CpuTraceEvent,
   IDebuggerHost,
   Perf/ harness + ProcessorInfo)
          │
          │
    RetroCore.Debugger.Abstractions
    (MemoryHookInfo, IMemoryHookProvider,
     InstructionMetadataAttribute,
     ICallStackTracker,
     IWatchpointManager [physical + virtual],
     DebuggerStopReason)
          │                   │                       │
  ┌───────┼───────┐   ┌───────┼───────┐               │
  │       │       │   │       │       │               │
  CPU.   CPU.   CPU.  Chips.  Chips.  Chips.          │    Tier 2 — domain packages
  MC68K  SPARC  PowerPC  Zilog  Motorola  MOS         │       + per-vendor chip packages
  CPU.Intel8080 (in flight)                           │
          │                   │                       │
          └─────────┬─────────┘                       │
                    ├───────────────────────────────┬─┘
                    │                               │
        Emulation.Machines.Generic8080    Emulation.Machines.CPM80        Tier 3 — concrete machines
        Emulation.Machines.C64 (future)   Emulation.Machines.ND100 (future)
                    │
    Emulation.Diagnostics.Perf                       Cross-cutting (may reference any layer)
      (cross-CPU report, report-only — never fails the build)
    Emulation.Debugger.Dap (future)                  JSON-RPC DAP server, implements
      (DapServer + DapDebuggerHost)                  Debugger.Abstractions contracts
```

## Dependency Rules

1. A package may only depend on packages in a **layer strictly below its own**.
2. No sideways dependencies within a layer.
3. No package may depend on `Emulated.HW` or `Emulated.Lib` (the monorepo monolith).
4. External dependencies are restricted to:
   - `Microsoft.SourceLink.GitHub` (inherited via `eng/build`).
   - `NUnit` + test SDK (test layer only).
   - `BenchmarkDotNet` (benchmarks layer only).
   - **Not allowed:** `Microsoft.Extensions.Logging.Abstractions`. See PACKAGE-STANDARD.md §4 for why (hardware debug logger lives in `Common` and is purpose-built, not an ILogger bridge).
5. **No circular dependencies** — ever.

## Why domain + tier (not tier only)?

An earlier draft used a single `Emulation.Core` tier holding every base class. That forced every CPU change and every chip change to cut the same package version, and it required each CPU package to pull in chip infrastructure it never used.

The hybrid layout splits base classes by domain (`CPU.Base`, `Chips.Base`, …) so that:
- `CPU.MC68K` depends only on `Abstractions + Common + CPU.Base`.
- `Chips.Zilog` depends only on `Abstractions + Common + Chips.Base`.
- A change inside `CPU.Base` does not bump `Chips.*` packages.
- Future per-domain bases (`Formats.Base`, `Storage.Base`) can be added without touching existing packages.

The thin shared root (`Abstractions`, `Common`) holds only the truly cross-cutting types — contracts used by every domain (`ISystemBus`, `IChip`, endianness enums) and utilities referenced by every domain (`Logger`, `Numeric`).

## Current State

During development in the RetroCore monorepo:
- New foundation packages use `ProjectReference` to each other within `Nuget\`.
- `Emulated.HW` and `Emulated.Lib` remain the source of truth for code that has not yet been ported to NuGet packages. They are not referenced by any package in the new hierarchy.
- The three existing CPU packages (`CPU.MC68K`, `CPU.SPARC`, `CPU.PowerPC`) still carry legacy `ProjectReference` entries to `Emulated.HW` and `Emulated.Lib`. Those will be rewired to the new foundation packages in follow-up work — one CPU at a time.
- When a package is stable, it is extracted to its own GitHub repo, and `ProjectReference` becomes `PackageReference`.

## GitHub Organisation

All packages live under `github.com/RetroCoreLabs/`:
- Repo name = NuGet PackageId minus the `RetroCoreLabs.` prefix.
- Example: `RetroCore.CPU.MC68K` → repo `Emulation.CPU.MC68K`.
