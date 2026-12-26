# RetroCore NuGet Architecture Restructuring — Master Plan

**Date:** 2026-03-25
**Status:** Proposed (Final Revision)

## Context

The RetroCore emulator monorepo has grown organically. NuGet CPU packages depend on the entire `Emulated.HW` (500+ files) for a handful of interfaces. CPU wrappers duplicate integration logic. Custom static logging ignores .NET standards. Chip implementations are locked inside the monolith. Namespaces are inconsistent (66+ files on old patterns, underscore issues, mixed file-scoped/block-scoped). Support utilities (filesystems, format parsers, drives, assemblers) have no clear packaging strategy. This plan addresses all of it.

---

## Naming Convention (Following Microsoft .NET Best Practices)

Based on Microsoft Framework Design Guidelines and the `Microsoft.Extensions.*` pattern:

- **`.Abstractions`** suffix for interface-only/contract packages (NOT `.Core` — Microsoft doesn't use `.Core` for this)
- **No `.Framework`** — too vague per Microsoft guidelines; use the product name directly
- **Package ID format:** `RetroCore.{Category}.{Name}`
- **Namespace matches Package ID** (mandatory per NuGet best practices)
- **Block-scoped namespaces everywhere** (per project coding standards)
- **PascalCase only** — no underscores in namespaces

**Sources:**
- [Microsoft Package Authoring Best Practices](https://learn.microsoft.com/en-us/nuget/create-packages/package-authoring-best-practices)
- [Microsoft Framework Design Guidelines — Namespace Naming](https://learn.microsoft.com/en-us/dotnet/standard/design-guidelines/names-of-namespaces)
- [Microsoft.Extensions.Logging.Abstractions pattern](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Abstractions/)

---

## Architecture Diagram

```
RetroCore.Abstractions        TIER 0: Pure contracts (zero impl, zero deps)
  |
RetroCore                     TIER 1: Shared implementation
  |                                           (CpuBase, RegistersBase, ILogger, Numeric)
  |
  +-- RetroCore.CPU.*         TIER 2: CPU packages (inherit CpuBase directly)
  +-- RetroCore.Chips.*       TIER 2: Chip packages (per vendor)
  +-- RetroCore.Formats       TIER 2: File format parsers
  +-- RetroCore.Storage       TIER 2: Storage backends
  |
  +-----------+------------------+
              |                  |
        Emulated.HW        Emulated.Machines    MONOREPO: RetroCore-specific
              |                  |
        (native CPUs,      (machine compositions,
         remaining chips,   MachineBase infra,
         SCSI bus,          connection mgr,
         display/terminal)  debugger, UI, tools)
```

---

## Complete Package Map

### NuGet Packages (Reusable Libraries)

| Package | Purpose | Dependencies | Files |
|---------|---------|-------------|-------|
| `RetroCore.Abstractions` | ISystemBus, IChip, enums — pure contracts | None | ~8 |
| `RetroCore` | CpuBase, RegistersBase, debugger, Numeric, ILogger | Abstractions + M.E.Logging.Abstractions | ~30 |
| `RetroCore.CPU.MC68K` | Motorola 68K CPU (inherits CpuBase) | Emulation | ~276 |
| `RetroCore.CPU.SPARC` | SPARC CPU (inherits CpuBase) | Emulation | ~31 |
| `RetroCore.CPU.PowerPC` | PowerPC CPU (inherits CpuBase) | Emulation | ~29 |
| `RetroCore.Chips.Motorola` | ACIA, PIA, SAM, MFP, CRT, VDG | Emulation | ~24 |
| `RetroCore.Chips.Zilog` | Z8530 SCC, Z80 SIO | Emulation | ~7 |
| `RetroCore.Chips.Intel` | i8259 PIC, i8253 PIT, i8255 PPI | Emulation | ~7 |
| `RetroCore.Chips.MOS` | CIA (3 variants), VIA, SID, VIC-II, VDC | Emulation | ~49 |
| `RetroCore.Chips.NCR` | NCR5380/5386 SCSI | Emulation | ~7 |
| `RetroCore.Chips.AMD` | Am7990 LANCE, Am9513 Timer | Emulation | ~4 |
| `RetroCore.Chips.Apple` | IWM, SWIM, RTC, Keyboard, Sound, Video | Emulation | ~7 |
| `RetroCore.Chips.Sun` | MMU, Display, Clock, Ethernet wrappers | Emulation | ~16 |
| `RetroCore.Formats` | SRecord, AOUT, D64, Cartridge, Cassette parsers | Abstractions | ~15 |
| `RetroCore.Storage` | IStorageBackend, FileSystem, Memfs backends | Abstractions | ~6 |

### Small Vendors — Evaluate Case-by-Case

| Vendor | Files | Decision |
|--------|-------|----------|
| NEC (UPD765 Floppy) | 1 | Stay in monorepo or fold into Chips.NEC |
| WesternDigital (FD179X, WD1010) | 9 | Stay in monorepo (currently unused) |
| GeneralInstruments (AY-3-8910) | 8 | `Chips.GeneralInstruments` or fold into Chips.Sound |
| TikiData (7 chips) | 11 | Stay in monorepo (single machine, currently unused) |
| DragonData (1 sound chip) | 1 | Fold into Chips.Motorola or stay |
| SMC (COM5025 serial) | 6 | Stay in monorepo (unused) |
| NationalSemiconductor (RTC) | 1 | Stay in monorepo (unused) |
| 3Com (E3C400) | 1 | Fold into Chips.Sun (wrapped by Sun ethernet) |
| TI (TMS9927) | 1 | Stay in monorepo (unused) |

### Stays in Monorepo (RetroCore-Specific)

| Project | Reason |
|---------|--------|
| **Emulated.HW** (remainder) | Native CPUs, SCSI bus, display/terminal, scheduler, machine memory |
| **Emulated.Machines** | Machine compositions, MachineBase infrastructure |
| **Emulated.Debugger** | 45+ command classes, RetroCore interactive debugger |
| **Emulated.DAP** | Debug Adapter Protocol, RetroCore-specific |
| **Emulated.Romulus** | Machine configuration management |
| **Emulated.SDL2Wrapper** | SDL2 P/Invoke graphics |
| **Emulated.Drives** | Commodore C1541/C1571 — future Chips.Commodore.Drives |
| **Emulated.Assembler.*** | ND100/ND500/MOS6502 assemblers — future NuGet per-arch |
| **UI projects** | Avalonia, Blazor, SDL2, RetroCore CLI, RetroCommander |
| **Emulated.Lib** (vestigial) | FPP, CRC, Parity — dissolve into Emulated.HW eventually |

---

## Key Design Decisions

### 1. Wrapper Elimination

NuGet CPUs inherit CpuBase directly. Wrapper classes deleted. Their logic merges into NuGet packages:

| Logic | Wrapper (delete) | Target NuGet Package |
|-------|-----------------|---------------------|
| Interrupt controller | `Cpu680xx.CheckAndFeedInterrupts()` | CPU.MC68K |
| Register bridge | `Cpu680xxRegisters.cs` | CPU.MC68K |
| Stop mode sync | `Cpu680xx.SyncStopMode()` | CPU.MC68K |
| SPARC registers | `SparcCpuAdapter.SparcRegisters` | CPU.SPARC |
| SPARC interrupt | `SparcCpuAdapter.SetIrqFlag()` | CPU.SPARC |

### 2. Logger → ILogger Migration

- `RetroCore` depends on `Microsoft.Extensions.Logging.Abstractions` (~50KB)
- CpuBase accepts `ILogger` in constructor
- `LegacyLoggerAdapter` bridges old `Logger.Log()` → `ILogger` during transition
- 628 files migrate incrementally (not big bang)

### 3. Namespace Standardization

All NuGet packages: `RetroCore.{Category}.{Name}`
All monorepo code: `Emulated.{Project}.{Vendor}.{Product}`
Block-scoped namespaces everywhere.

### 4. Zero Compiler Warnings

`TreatWarningsAsErrors=true` for all NuGet packages. No `<NoWarn>` suppressions. No `#pragma warning disable`. XML doc comments on all public APIs. `dotnet format` before commit.

---

## Namespace Cleanup Required (66+ files)

### Old `EmulatedMachines.*` → `Emulated.Machines.*`

| Old Namespace | New Namespace | Count |
|---------------|---------------|-------|
| `EmulatedMachines.Machine` (68K folder) | `Emulated.Machines.Motorola.MC68000` | 7 |
| `EmulatedMachines.Machine` (generic CPUs) | `Emulated.Machines.{Vendor}.{Product}` | 8 |
| `EmulatedMachines.AcornBBC` | `Emulated.Machines.Acorn.BBC` | 5 |
| `EmulatedMachines.CPM.GenericZ80` | `Emulated.Machines.CPM.GenericZ80` | 9 |
| `EmulatedMachines.CPM.Tiki100` | `Emulated.Machines.TikiData.Tiki100` | 6 |
| `EmulatedMachines.Commodore.*` | `Emulated.Machines.Commodore.*` | 9 |
| `EmulatedMachines.DragonData.*` | `Emulated.Machines.DragonData.*` | 5 |
| `EmulatedMachines.Sinclair.*` | `Emulated.Machines.Sinclair.*` | 8 |
| `EmulatedMachines.Commodore.C128` | `Emulated.Machines.Commodore.C128` | 2 |
| `RetroCore` (WRONG!) | `Emulated.Machines.Commodore.C64` | 1 |

### Namespace Bugs

| File | Bug | Fix |
|------|-----|-----|
| `Sun\Sun3\ROMChips\Sun3BootRom.cs` | Uses `Sun.Sun2.ROMChips` | `Sun.Sun3.ROMChips` |
| `Commodore\C64\C64OldKeyboardMapping.cs` | Uses `RetroCore` | `Emulated.Machines.Commodore.C64` |
| `68K\ROMChips\TinyBasic68kROM.cs` | Uses `Machine.ROMChips` | `Emulated.Machines.Motorola.MC68000.ROMChips` |

### Naming Fixes

| Current | Fix |
|---------|-----|
| `Emulated.HW._3Com.Ethernet.E3C400` | Fold into `Chips.Sun` or `ThreeCom` |
| `AY_3_8910` | `AY38910` |
| `AY_3_8910_MAME` | `AY38910Mame` |
| `TikiData.Periperhals` | `TikiData.Peripherals` (typo) |

### File-Scoped → Block-Scoped Fixes

| Package | Files to fix |
|---------|-------------|
| SPARC NuGet (all src) | ~31 |
| PowerPC NuGet (all src) | ~29 |
| `ND500\Sintran\FileSystem\SintranPath.cs` | 1 |

---

## Migration Phases

### Phase 1: Create Abstractions Package
### Phase 2: Create Main Emulation Package
### Phase 3: Rewire + Merge NuGet CPU Packages (eliminate wrappers)
### Phase 4: Create Chip Packages (by vendor, priority order)
### Phase 5: Create Support Packages (Formats, Storage)
### Phase 6: Rewire Emulated.HW
### Phase 7: Namespace Cleanup (66+ files)
### Phase 8: Logger Migration (incremental, ongoing)
### Phase 9: Documentation Update

---

## Verification

1. Each NuGet package builds via its own .sln — zero warnings
2. Each NuGet package's tests pass
3. Full RetroCore.sln builds
4. Full test suite passes
5. Emulated.HW breakage does NOT affect NuGet package builds
6. Debugger/breakpoints/trace work with NuGet CPUs (no wrapper)
7. `dotnet format --verify-no-changes` passes on all NuGet packages
