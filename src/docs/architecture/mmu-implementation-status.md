# MMU Architecture — Implementation Status

Companion to `DOCS/Architecture/mmu-bus-pattern-review.md` (the design
review) and the `retrocore-cpu-mmu` + `retrocore-debugger-spaces` skills
(the architectural specifications). This document captures what has
actually landed in the repository — the descriptive snapshot, not the
prescriptive design.

## Summary

The Option E MMU architecture from `mmu-bus-pattern-review.md` is being
landed in phases. Phases 1–3 are complete; subsequent phases gate on
external work (Sun chips port, ND-100 CPU port).

| Phase | Commit | Status |
|---|---|---|
| 1. `IAddressTranslator` interface + enums in `Abstractions.Cpu` | `fbe541dda` | done |
| 2. `Mc68030Pmmu` plug-in + `CpuState.Translator/PhysicalBus` + `MemoryAccess.cs` patch | `5a3b2363b` | done |
| 3. Bus event `int space` + watchpoint manager overloads + DAP libdap alignment | `4c5b9f20f` | done |
| 4. Sun-3 machine port using the plug-in | — | blocked on Sun chips batches 2–6 |
| 5. ND-100 CPU port + `Nd100WatchpointManager` | — | blocked on ND-100 CPU NuGet not yet existing |
| 6. Deletion of legacy `MmuTranslator` static helper | — | gated on all 68030 PMMU consumers adopting the plug-in |

## What landed

### Phase 1 — `IAddressTranslator` contract

`src/Core/RetroCore.Abstractions/src/Cpu/IAddressTranslator.cs`

Defines the four supporting types and the interface every MMU emulator
implements:

| Type | Role |
|---|---|
| `enum AccessKind { Read, Write, InstructionFetch }` | Why the CPU is reaching the bus on this access |
| `enum TranslationFault { None, PageFault, ProtectionError, WriteToReadOnly, SupervisorViolation, BusError }` | Result classification of a failed translation |
| `enum FlushScope { All, ByContext, ByVirtualAddress, NonGlobal }` | Granularity for `Flush(...)` |
| `interface IAddressTranslator` | The plug-in contract |

The interface has five methods:

- `Translate(va, kind, sideChannel, out pa, out space, out fault)` — hot path. `AggressiveInlining`. Never throws.
- `TranslateAtContext(va, kind, sideChannel, contextOverride, out pa, out space, out fault)` — cold-path inspection for DAP `readMemory` / `writeMemory` / `disassemble`. Honours a context override (-1 = current context). MUST NOT mutate PTE ref/mod bits.
- `TestAddress(va, kind, sideChannel, out pa, out space, out fault)` — dry-run for PTEST. Same semantics as `TranslateAtContext(..., -1, ...)` but conceptually separate so PTEST handlers don't depend on context-override semantics.
- `Flush(scope, context, virtualAddr)` — TLB invalidation for PFLUSH-family instruction handlers.
- `Reset()` — power-on reset.

Plus one optional event:

- `event MemoryAccessedHandler? VirtualMemoryAccessed` — for virtual watchpoints. CPU's `MemoryAccess` will fire it before each `Translate` call once that wiring lands.

**Important contract:** the translator is owned by the machine and
constructed once at startup. Translation state lives either on the
translator (Sun-3 segmap/pagemap, Sun-4 PMEG tables, ND-100 per-PIL
tables) or on `CpuState` reached via a back-reference (68030 PMMU
reads `cpu.TC / cpu.SRP / cpu.CRP` directly).

### Phase 2 — Mc68030Pmmu plug-in alongside legacy MmuTranslator

`src/CPU/RetroCore.CPU.MC68K/src/`

**New fields on `CpuState`:**

```csharp
public IAddressTranslator? Translator;                  // null = no MMU plugged in
public SystemBus? PhysicalBus;                          // concrete type, devirtualisable
```

**New class:** `Mc68030Pmmu : IAddressTranslator` (sealed, 370 lines).
The page-table walker lifted from the previous static `MmuTranslator`
helper, with the algorithm preserved verbatim (TTR check → MMU-disabled
identity fast path → 4-level table walk for descriptor types
DT_INVALID/DT_PAGE/DT_VALID_4BYTE/DT_VALID_8BYTE). The walker is now
non-throwing — faults are returned via the `out` enum, and
`MemoryAccess.cs`'s wrapper raises `Cpu68KTrapException(TrapVector.BusError)`
on the cold path only.

Mc68030Pmmu reads its MMU register state from `CpuState` on every
translation, so existing PMOVE / PFLUSH / PTEST instruction handlers in
`Templates/MMU.template.cs` continue to mutate `cpu.TC / cpu.SRP /
cpu.CRP` etc. directly. No instruction-handler changes were made in
this phase.

**`MemoryAccess.cs` dispatch precedence** (every Fetch/Read/Write
method follows the same shape):

```csharp
IAddressTranslator? t = cpu.Translator;
if (t != null)
{
    if (!t.Translate(addr, kind, cpu.FunctionCode, out pa, out space, out fault))
        throw new Cpu68KTrapException(FaultToTrap(fault), …);
    return cpu.PhysicalBus!.ReadPhysical*(pa, space);
}
if (cpu.MmuEnabled != 0)
    addr = MmuTranslator.TranslateAddress(ref cpu, addr, isRead);
return cpu.Bus.ReadMemory*(addr);
```

Three-tier dispatch:

1. **Translator plugged in** → `PhysicalBus.ReadPhysical*(pa, space)` — Option E plug-in path.
2. **Legacy `MmuEnabled` set** → static `MmuTranslator.TranslateAddress`, then `Bus.ReadMemory*(translated)` — current 68030 PMMU implementations (no plug-in adopted yet).
3. **Neither** → direct `Bus.ReadMemory*(addr)` — flat machines (Atari ST, Mac 128).

The legacy `MmuTranslator` static helper is retained because none of
the existing 1505 MC68K tests plug in a translator; they all run path
(2) or (3). Tier (1) is exercised by machines that *opt in*. When
Sun-3x / Mac IIci / Mac SE-30 ports adopt the plug-in path, tier (2)
becomes unused and `MmuTranslator.cs` can be deleted.

**Project reference added:** MC68K NuGet now references the SystemBus
NuGet so `CpuState.PhysicalBus` can be concrete-typed (the
`ReadPhysical*` methods are AggressiveInlined on the SystemBus
concrete class).

**Helper added:** `FaultToTrap(TranslationFault) → TrapVector`
AggressiveInlined switch expression. All current 68K fault kinds map
to `BusError` (the 68030 signals page faults via bus-error frames).

**Test impact:** zero regression. 1524 passed / 1 skipped / 0 failed,
same as baseline before Phase 2.

### Phase 3 — Bus event + watchpoint manager + DAP wire protocol

#### Bus event delegate (BREAKING change)

`src/Core/RetroCore.Abstractions/src/Bus/BusDelegates.cs`:

```csharp
public delegate void MemoryAccessedHandler(
    uint address, int space, byte value, bool isWrite,
    string deviceName, MemoryAccessType accessType);
```

New `int space` slot. Flat machines pass `0`. `SystemBus.RaiseMemoryAccessed`
helper updated to match. All subscribers across the repo updated:

- `ProgrammableBus.cs` (DAP server tests) — 4 invoke sites
- `FlatRamBus.cs` (Generic8080) — 4 invoke sites
- `MachineBaseTests.cs` — 1 invoke site

(`MemoryMapper.cs` has a different 3-arg event of type `IOPortLogHandler`
that is unrelated — left untouched.)

#### IWatchpointManager extensions

`src/Debugger/RetroCore.Debugger.Abstractions/src/IWatchpointManager.cs`:

- Added space-aware overloads alongside the existing ones:
  - `AddPhysical(uint addr, int space, MemoryAccessType)`
  - `AddPhysicalRange(uint start, uint end, int space, MemoryAccessType)`
  - `AddVirtual(uint addr, int space, MemoryAccessType)`
  - `AddVirtualRange(uint start, uint end, int space, MemoryAccessType)`
- Old two-arg overloads delegate to `WatchpointSpace.Any`.
- Updated `OnPhysicalMemoryAccessed` and `OnVirtualMemoryAccessed`
  signatures with the `int space` slot.
- Added capability flag `bool SupportsPilFiltering { get; }` (default
  `false`). Machine-specific subclasses (`Nd100WatchpointManager`
  when it lands) override to `true`.

New static class:

```csharp
public static class WatchpointSpace
{
    public const int Default = 0;     // single-space machines
    public const int Any     = -1;    // wildcard match
}
```

`DapDebugSession.cs` (which implements `IWatchpointManager`) updated
with the new overloads; the simple two-arg ones delegate to space =
`WatchpointSpace.Any`.

#### DAP protocol — libdap alignment

`src/Debugger/RetroCore.Debugger.Dap.Protocol/`:

**`Enums/DapDataAddressSpace.cs`** — extended from 2 to 4 values:

```csharp
public enum DapDataAddressSpace
{
    [EnumMember(Value = "virtual")]  Virtual  = 0,
    [EnumMember(Value = "physical")] Physical = 1,
    [EnumMember(Value = "ispace")]   ISpace   = 2,   // ND-100 PT
    [EnumMember(Value = "dspace")]   DSpace   = 3,   // ND-100 APT
}
```

Integer ordinals match libdap's C enum
`DAPDataBreakpointAddressSpace` at `~/repos/libdap/libdap/include/dap_types.h:451-456`
exactly so structs round-trip cleanly between libdap-compiled clients
and RetroCore-native ones.

**New `Pil` field on four request types** (matches libdap's
`int8_t pil` field on every memory-touching command context):

- `Types/DataBreakpoint.cs`
- `Requests/DisassembleRequest.cs`
- `Requests/ReadMemoryRequest.cs`
- `Requests/WriteMemoryRequest.cs`

```csharp
[JsonPropertyName("pil")]
public sbyte Pil { get; set; } = -1;
```

`-1` = current PIL / "any". `0..15` = specific Program Interrupt Level.

#### DAP server — parser + dispatch upgrade

`src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`:

**New method `TryParseMemoryReference`** — port of libdap's
`parse_memory_reference` at `dap_server_cmds.c:213-247`. Accepts:

| Form | Result |
|---|---|
| `0x1000` | Virtual, no PIL |
| `phys:0x1000` / `P:0x1000` | Physical, no PIL |
| `ispace:0x1000` / `I:0x1000` | ISpace, no PIL |
| `dspace:0x1000` / `D:0x1000` | DSpace, no PIL |
| `virt:0x1000` / `V:0x1000` | Virtual, no PIL |
| `I:0x1000@5` | ISpace at PIL 5 |

**Upgraded `HandleSetDataBreakpoints`:**

- Uses `TryParseMemoryReference` to extract `(addr, parsedSpace, parsedPil)` from `dataId`.
- Falls back to structured `bp.AddressSpace` / `bp.Pil` fields when the string form lacks them — structured wins on conflict.
- Rejects `pil != -1` at request time with `verified: false, message: "Machine does not support PIL filtering"` if the watchpoint manager's `SupportsPilFiltering` is `false`. Better UX than silent never-match.
- Dispatches by libdap-aligned `DapDataAddressSpace`:
  - `Physical` → `wm.AddPhysical(addr, Any, access)`
  - `ISpace` / `DSpace` → `wm.AddVirtual(addr, (int)effectiveSpace, access)` — the manager's machine-aware subclass interprets the space id
  - `Virtual` → `wm.AddVirtual(addr, Any, access)`

The existing `TryParseInstructionReference` (the simple hex-only
parser) is retained for instruction-stream references — code BPs
have no `addressSpace` field per libdap's design (they're implicitly
I-space).

#### Performance characterisation

| Scenario | Cost |
|---|---|
| Bus event fire, no subscriber | 1 null-check + skip. Adding `int space` costs nothing off-path. |
| Bus event fire, manager attached, no watchpoints | `count == 0` early-return. Effectively zero. |
| Bus event fire, manager + 10 watchpoints, no match | One match per watchpoint. Space filter = one int compare or wildcard. |
| Bus event fire, ND-100 specialized manager (when it lands) | Same as above + one direct field read for PIL. |

No `CpuBase` changes. ND-100 PIL knowledge stays in `Nd100WatchpointManager`
(specialized subclass, ships with the ND-100 machine package).

## Test surface

All affected suites green:

| Suite | Count | Phase 2 | Phase 3 |
|---|---|---|---|
| MC68K | 1524 / 1 skipped / 0 failed | ✓ (17:01 run) | ✓ (17:01 run) |
| DAP server | 121 passed | ✓ | ✓ |
| Machines.Base | 43 passed | ✓ | ✓ |
| Machines.Generic8080 | 17 passed | ✓ | ✓ |
| Dap.Parity | 13 passed | ✓ | ✓ |

Umbrella `Nuget/RetroCore.slnx` builds 0 errors with only the
pre-existing NU1504 BenchmarkDotNet duplicate-PackageReference warning
on `Debugger.Dap.Protocol.Benchmarks.csproj`.

## What's deferred and why

| Item | Trigger to land |
|---|---|
| Sun-3 / Sun-3x / Sun-4 / Mac IIci machine ports adopting `cpu.Translator = …` | Sun chips port batches 2–6 land (BwTwo / KeyboardMapper / SerialMouse / NCR5380 / Sun3SIBoard / Am7990 / SunLance / Bt458 / SunCgSix / NCR53C9x / SunESP) |
| `Nd100WatchpointManager` specialized subclass | ND-100 CPU NuGet port begins (currently legacy at `Emulated.Machines/ND/ND100/`) |
| `MachineBase.GetMemorySpaces` / `ResolveDapSpace` / `SupportsPil` virtual methods | An IDE or DAP client needs the `getMemorySpaces` custom request — currently no consumer |
| Bus event firing from `SystemBus.ReadPhysical*` fast path | Perf measurement of the null-check overhead on non-MMU machines; not blocking anything until first MMU machine adopts the plug-in |
| Deletion of legacy `MmuTranslator` static path in MC68K | All 68030 PMMU consumers (Sun-3x, Mac IIci, Mac SE-30, etc.) adopt the plug-in |
| `Mc68030Pmmu.Flush` filling in TLB invalidation | Software TLB added to `Mc68030Pmmu` (currently page tables walk every access — see `retrocore-cpu-mmu` §"Software TLB" for the trigger) |

## What new code reviewers should check

When the first Sun-3 / Sun-4 machine port lands and plugs in its
translator, verify against this checklist:

- [ ] Machine constructs the bus via `MachineBuilder().Memory().Space(int, name)...Build()` — no `ISystemBus` subclass anywhere.
- [ ] Machine assigns `cpu.State.PhysicalBus = bus` and `cpu.State.Translator = mmu`.
- [ ] Translator class is `sealed` (for guarded devirtualisation).
- [ ] Translator's `Translate` method is `[MethodImpl(AggressiveInlining)]`.
- [ ] Translator never throws on the hot path — all faults via `out TranslationFault`.
- [ ] Page-table walks read via `cpu.State.PhysicalBus!.ReadPhysical32(addr, 0)`, never `cpu.State.Bus.ReadMemory32`.
- [ ] FC / ASI / context side-channel propagation matches the per-architecture playbook in `retrocore-cpu-mmu`.
- [ ] All 1505 MC68K tests still pass after the machine adopts the plug-in.

## Cross-references

- **Design review** that established Option E: `DOCS/Architecture/mmu-bus-pattern-review.md`
- **Architecture skill** (the prescriptive spec): `C:\Users\ronny\.claude\skills\retrocore-cpu-mmu\skill.md`
- **DAP / watchpoint skill** (debugger side): `C:\Users\ronny\.claude\skills\retrocore-debugger-spaces\skill.md`
- **libdap reference** (C, WSL): `~/repos/libdap/libdap/include/dap_types.h`, `~/repos/libdap/libdap/src/dap_server_cmds.c`
- **Machine-side rules** (canonical bus + builder): `C:\Users\ronny\.claude\skills\retrocore-machine-integration\skill.md`
