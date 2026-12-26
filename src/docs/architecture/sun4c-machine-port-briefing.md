# Sun-4c Machine Port — LLM Briefing

Self-contained brief for porting the **Sun-4c** machine family
(SPARCstation 1 / 1+ / 2 / IPC / IPX / ELC / SLC) into the
RetroCoreLabs NuGet ecosystem. Read this end-to-end before writing
any code. The companion skills and architecture docs cited inline are
authoritative — when this brief disagrees with a skill, the skill wins.

> **Status refresh (2026-05-17):**
> - SPARC CPU NuGet package on master, 397 tests passing.
> - **Option E MMU plug-in fully retrofitted on SPARC** (commit
>   `5612f450a`): `CpuState.Translator` + `CpuState.PhysicalBus`
>   declared; `MemoryAccess.cs` does the three-tier dispatch
>   (Translator → PhysicalBus → flat-bus fallback) on every
>   load / store / instruction-fetch with `cpu.ActiveASI` as the
>   side-channel. Faults map to `Trap32(TT_DATA_ACCESS_EXCEPTION)`
>   / `Trap32(TT_INSTRUCTION_ACCESS)`.
> - **`Sun4cMMU` IS extracted** (commit `8a98c6b0a` ships its
>   perf gate; the MMU class itself landed earlier in `Chips.Sun`).
>   The 1 M-translation gate is on master.
> - **Machines.Sun4c package scaffolded through briefing step 8**:
>   skeleton (`641808f17`), config + variant enum (`7881ac02d`),
>   `Sun4cMachine` `[Machine]` class with 7 configIds + sun4m
>   rejection (`8dd2099b1`), per-machine perf gate + README +
>   CHANGELOG (`1d0bda755`).
> - **All gating chips landed in `Chips.Sun`**: `Sun4cMMU`,
>   `Sun4cAuxIO`, `Sun4cCounterTimer`, `Sun4cInterruptRegister`,
>   `Sun4cSystemEnable`, `SunESPBoard` (NCR 53C90 + DMA),
>   `SunBwTwo`, `SunCgThree`, `SunCgFour`, `SunCgSix`,
>   `SunCgTwoBoard`, `SunKeyboardMapper`, `SunSerialMouse`,
>   `SunLance`, `SunOBIE`, `SunIdpromBlob`, `EthernetE3C400`.
> - The legacy `Emulated.Machines/Sun/Sun4/` reaches PROM
>   `post_main_init` (~10 000 cycles) — the regression gate target.
>
> **What's left for this brief's scope** (per the deferred items
> in the `Sun4cMachine.cs` xml-doc):
> 1. Plug `Sun4cMMU` into `cpu.State.Translator` + `cpu.State.PhysicalBus`
>    in `Sun4cMachine.ctor` (currently constructed but not connected).
> 2. Load real SS2 PROM bytes (currently 0xFF placeholder).
> 3. Wire framebuffer chips: `SunBwTwo` for SLC, `SunCgThree` /
>    `SunCgSix` for others.
> 4. Storage-slot registry hookup for `SunESPBoard`.
> 5. Interrupt aggregation: chip IRQ events → `Sun4cInterruptRegister`
>    → `SPARCCpu.PendingInterruptLevel`.
> 6. **SS2 boot-to-POST regression test** (`post_main_init` at
>    PC `0xFFE819A8`).

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `MyMemory : ISystemBus`. No `SystemBusAdapter`. The MMU is plugged
   into the CPU via `cpu.State.Translator`, not built into the bus.
   See `retrocore-cpu-mmu` and `retrocore-machine-integration`.
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/Sun/Sun4/`. Datasheet citations, hardware
   references, TME / QEMU cross-references, history all stay.
3. **Never modify the 397 SPARC tests** to make this code compile.
   If a test would fail, the new code is wrong (see
   `feedback_never_change_unit_tests`).
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`.
5. **No Claude / AI attribution in git commits.**
6. **Sun-4c PROM `post_main_init` is the regression gate.** The
   legacy emulator reaches `post_main_init` at ~10 000 cycles on
   the SS2 default; the port must match that. Full SunOS boot on
   Sun-4c is OUT OF SCOPE for this port — it's a follow-up.
7. **Sun-4m is a sibling port owned by a different agent — DO NOT touch from this scope.** The earlier version of this brief had Sun-4m as "permanently deferred" because the chips don't exist in the legacy emulator. That decision was **overridden 2026-05-17**: a separate LLM is porting Sun-4m using QEMU `hw/sparc/sun4m*.c` as the reference implementation (QEMU has complete SRMMU + IOMMU + SLAVIO support). The Sun-4m package lives at `src/Machines/Sun/RetroCore.Machines.Sun4m/` and is tracked as in-flight in `src/PORT-STATUS.md`. A porting agent working from THIS brief must NOT widen scope into Sun-4m; coordinate via `src/PORT-STATUS.md` and stay in the Sun-4c lane.
8. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`.

## Skills required reading (read in this order)

- `retrocore-cpu-mmu` — the IAddressTranslator plug-in pattern.
  Sun-4c uses **ASI** (Address Space Identifier) as the side-channel
  rather than FC (function code). The translator reads
  `cpu.State.CurrentAsi` instead of `cpu.State.FunctionCode`.
  Software TLB is recommended for Sun-4c because PROM exercises the
  segmap heavily; profile first.
- `retrocore-machine-integration` — the canonical machine pattern,
  `[Machine]` attribute, debugger wiring, sound / display discovery,
  storage. The `>` callout above the canonical-pattern section
  explicitly directs MMU machines to `retrocore-cpu-mmu`.
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions.
- `retrocore-debugger-spaces` — DAP wire protocol for memory spaces.
  Sun-4c does **not** need PIL filtering on watchpoints (SPARC PIL
  semantics differ from ND-100; trap-based, not level-based for
  user code). Use the default `IWatchpointManager`.
- `retrocore-cpu-test`, `retrocore-cpu-design` — apply per the
  relevant unit-test patterns. The SPARC test patterns are at
  `retrocore-cpu-test` §"SPARC Instruction Encoding Helpers" and
  §"Per-Instruction Test Checklist".

## What you're porting — the variant table

Authoritative source: `Emulated.Machines/Sun/Sun4/Sun4MachineConfig.cs:70-197`
(the `Sun4MachineVariant` enum). There is **ONE `[Machine]`-decorated
class total** (`Sun4cMachine`) covering 7 silicon variants via
configId. See "Class hierarchy" below for the rationale (it's the
enum-variant pattern per `retrocore-machine-integration` §"Layer 6"
— Sun-4c variants differ only in config-driven tunables).

All 7 Sun-4c variants are silicon configs of the single `Sun4cMachine`
`[Machine]` class. User selects via `new Sun4cMachine(configId)`:

| configId | CPU level | Clock | RAM default | IDPROM | Default display | Notes |
|---|---|---|---|---|---|---|
| `"ss1"`   | MB86900 (v7)            | 20 MHz | 16 MB | 0x51 | cgthree | SPARCstation 1 (4/60), 7 reg windows, 64 PMEGs |
| `"ss1+"`  | MB86900 (v7)            | 25 MHz | 16 MB | 0x57 | cgthree | SPARCstation 1+ (4/65) |
| `"ss2"`   | CY7C601 (v8)            | 40 MHz | 32 MB | 0x53 | cgthree | SPARCstation 2 (4/75), 8 reg windows, 128 PMEGs — **default for `new Sun4cMachine()`**; this is the variant the legacy currently reaches `post_main_init` on |
| `"ipc"`   | MB86900 (v7)            | 25 MHz | 16 MB | 0x54 | cgthree | SPARCstation IPC (4/40), lunchbox |
| `"ipx"`   | microSPARC (v8)         | 40 MHz | 32 MB | 0x55 | cgsix   | SPARCstation IPX (4/50), lunchbox |
| `"elc"`   | microSPARC (v8)         | 33 MHz | 16 MB | 0x56 | cgthree | SPARCstation ELC (4/25), diskless |
| `"slc"`   | MB86900 (v7)            | 20 MHz | 16 MB | 0x52 | bwtwo   | SPARCstation SLC (4/20), diskless, mono only |

All seven share the same:
- **Bus topology**: OBIO (`0xF0000000..0xF7FFFFFF`) + SBus
  (`0x08000000..0x0BFFFFFF`, 4 × 32 MB slots).
- **MMU architecture**: SPARC Reference MMU (segmap → PMEG → PTE,
  via ASI 0x4 = control space, ASI 0x3 = MMU pass-through, etc.).
  Variant-specific: SS2 has 128 PMEGs and 16 contexts; SS1 has
  64 PMEGs and 8 contexts. Wire this into `Sun4cMachineConfig`.
- **Clock chip**: Mostek MK48T02 NVRAM/TOD at OBIO `0xF2000000`.
- **Serial**: Z8530 SCC × 2 at OBIO `0xF0000000` (keyboard/mouse)
  and `0xF1000000` (serial console).
- **Timer**: Sun4c counter/limit pairs at OBIO `0xF3000000`.
- **Interrupt register**: single 8-bit at OBIO `0xF5000000`.
- **PROM**: OBIO `0xF6000000` (128 KB on SS1/SS1+/SLC/SLC;
  256 KB on SS2).
- **SCSI**: NCR 53C90 (ESP) at SBus `0x08800000` + DMA controller
  at SBus `0x08400000`. **SLC and ELC have no SCSI** (diskless).
- **Display**: SBus slot 3 typically (`0x0B000000`); cgthree by
  default, cgsix on IPX/LX/Classic-class machines, bwtwo on SLC.

The CPU level (v7 vs v8) and the number of PMEGs / contexts are the
only architectural differences. Within the family, everything is
config-driven, so a **single `[Machine]` class** is correct.

> Why not split Sun-4c-v7 and Sun-4c-v8 into separate classes? The
> SPARC v7 ↔ v8 difference is fully expressed by the `CpuLevel` ctor
> parameter on `SPARCCpu` (`MB86900` vs `CY7C601`). No memory map
> changes, no MMU class changes, no chip set changes between them.
> Per `retrocore-machine-integration` §"Layer 6", a CPU-level switch
> alone is config-driven and does NOT warrant a separate `[Machine]`
> class.

## Package layout — one package, one `[Machine]` class

```
src/Machines/Sun/RetroCore.Machines.Sun4c/
  RetroCore.Machines.Sun4c.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Machines.Sun4c.csproj
    docs/README.md
    Sun4cMachineConfig.cs        ← struct + Sun4cMachineVariant enum (7 entries),
                                   lifted + scoped down from Emulated.Machines/Sun/Sun4/
                                   Sun4MachineConfig.cs (DROP the sun4m enum values
                                   and their config rows).
    Sun4cMachine.cs              ← sealed, [Machine(Id="sun4c")]
                                   SPARC + Sun4cMMU plug-in, 7 configId variants
    Roms/
      Sun4cBootRom.cs            ← per-variant PROM byte arrays
                                   (or PROMs loaded from disk by the host —
                                   verify the legacy approach in Sun4/ROMChips/)
  tests/
    RetroCore.Machines.Sun4c.Tests.csproj
    Sun4cMachineVariantTests.cs  ← exercises each of the 7 configIds
    Sun4cSS2BootTests.cs         ← the regression gate fixture
                                   (reaches `post_main_init` within 200 M instr)
```

`Sun4cMMU` is a **chip** (translator), not a machine concern, so it
belongs in `Chips.Sun` alongside `Sun2MMU` and `Sun3MMU` — NOT in
this machines package. The extraction is its own commit (see
"Commit cadence" below).

## Class hierarchy (1 class, not 7)

```
MachineBase                                    (existing, Machines.Base)
 └── Sun4cMachine            sealed,
                             [Machine(Id="sun4c", DisplayName="Sun-4c")]
       — Single class covers all 7 within-family variants.
       — Installs Sun4cMMU (from Chips.Sun) as cpu.State.Translator.
       — Wires Z8530 × 2, MK48T02 clock, Sun4cCounterTimer,
         interrupt register, NCR 53C90 + DMA (when not diskless),
         display chip per Sun4cDisplayType.
       — PROM region 0xF6000000..0xF63FFFFF (size from config).
       — Boot-mode redirect via ASI 0x2 (system bypass) or via
         translator-disabled fast path at reset — verify in legacy.
       — Takes configId ∈ {"ss1","ss1+","ss2","ipc","ipx","elc","slc"};
         maps to Sun4cMachineVariant; constructs from
         Sun4cMachineConfig.ForVariant(...).
       — Default ctor = "ss2" (the legacy's reachable milestone).
```

One `[Machine]`-decorated class because every within-family difference
is config-driven (CPU level, clock, RAM, IDPROM, display type, PMEG /
context counts, SCSI presence). No `Sun4cMachineBase` is needed because
there's nothing to share with — Sun-4m is permanently deferred.

Host UI gets ONE entry ("Sun-4c"); user picks "SS2", "SS1", etc. from
a variant dropdown the host catalogue surfaces from the
`Sun4cMachineVariant` enum.

## Bus composition — MachineBuilder

```csharp
// Inside Sun4cMachine.ctor:
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.SPARC)
    .Memory()
        // Sun-4c uses ASI (Address Space Identifier) as the side-channel,
        // analogous to 68K FC. Two distinct routing paths, BOTH carrying
        // ASI via cpu.ActiveASI (set by the CPU before every bus access):
        //
        //   1) NORMAL accesses (default ASIs 0x08 user-insn / 0x09 super-insn /
        //      0x0A user-data / 0x0B super-data) flow through
        //      SPARCCpu.MemoryAccess → cpu.Translator.Translate(VA, ..., asi)
        //      → cpu.PhysicalBus.ReadPhysical*(pa, space). This is the
        //      VA→PA translation path. Sun4cMMU implements it.
        //
        //   2) ALT-SPACE accesses (LDA / STA / LDUBA / STBA / SWAPA with
        //      explicit ASI ∈ {0x02 system-bypass, 0x03 segment-map,
        //      0x04 page-map, 0x06 segment-flush, 0x20 physical-bypass, ...})
        //      flow through SPARCCpu.LoadStoreAlt → cpu.Bus.ReadMemory*
        //      (the pre-translation bus). The bus dispatches by cpu.ActiveASI
        //      to ASI-aware chips. This is the MMU control-register path
        //      (segmap / pagemap / context-reg writes), the cache-control
        //      path, and the explicit physical-bypass path.
        //
        // Sun4cMMU is registered TWICE on the machine:
        //   - as cpu.State.Translator (consumes path 1)
        //   - as an ASI-aware chip on the bus (consumes path 2)
        // Both surfaces point at the same internal _segmap / _pagemap state,
        // so a control-register write via LDA/STA immediately changes what
        // the next normal load translates to.
        //
        // This is cleaner than Sun-3's FC=3 chip-wrapper approach
        // (four separate IMemoryDevice wrappers, one per register type).
        // SPARC lets the MMU expose its control surface as a single
        // ASI-discriminated chip.

        .Ram(0x00000000, _config.RamSizeBytes - 1, "Main RAM")

        // OBIO chips (0xF0000000..0xF7FFFFFF range)
        .Chip(_scc0,        "SCC0 (kbd/mouse)")      // 0xF0000000
        .Chip(_scc1,        "SCC1 (serial)")          // 0xF1000000
        .Chip(_clock,       "MK48T02")                // 0xF2000000
        .Chip(_counterTimer,"Sun4cCounterTimer")      // 0xF3000000
        .Chip(_intReg,      "InterruptReg")           // 0xF5000000
        .ROM(0xF6000000, 0xF6000000 + _config.PromSize - 1, "PROM")
            .LoadArray(promBytes)

        // SBus slots
        // Slot 0: 0x08000000 — SCSI (53C90 + DMA), if not diskless
        // Slot 3: 0x0B000000 — display framebuffer (cgthree/cgsix/bwtwo)
        // (Verify exact slot addresses in legacy — different per variant.)
    .Build();
```

Notes:

1. **OBMEM RAM size comes from `Sun4cMachineConfig.RamSizeBytes`** —
   different per variant (16 MB / 32 MB).
2. **PROM region** is always at OBIO `0xF6000000`. Size differs by
   variant (128 KB on SS1/SS1+/IPC/SLC, 256 KB on SS2).
3. **No ControlSpace chip family** for Sun-4c — unlike Sun-3, the
   MMU control registers are NOT four separate `IMemoryDevice`
   wrappers. The Sun4cMMU exposes its control surface as a single
   ASI-discriminated chip on the pre-translation bus (`cpu.Bus`),
   reached by SPARC's alt-space load/store path
   (`LoadStoreAlt.ReadAsi` / `WriteAsi`, which set `cpu.ActiveASI`
   and call `cpu.Bus.ReadMemory*` — the bus then dispatches by
   `ActiveASI`). One chip, one surface, less code than Sun-3.
4. **SBus slot routing** — survey the legacy
   `MachineSun4Memory.cs` for the exact slot-to-address mapping
   before wiring. SBus slot bases shift between SS-series variants.

## CPU + MMU plug-in wiring

```csharp
// Sun4cMachine.ctor:
CpuLevel cpuLevel = _config.IsSparcV8 ? CpuLevel.CY7C601 : CpuLevel.MB86900;
SPARCCpu cpu = new SPARCCpu(bus, cpuLevel);
Sun4cMMU mmu = new Sun4cMMU(
    pmegCount: _config.PmegCount,         // 64 on SS1, 128 on SS2
    contextCount: _config.ContextCount);  // 8 on SS1, 16 on SS2

cpu.State.PhysicalBus = bus;
cpu.State.Translator  = mmu;

// Wire SBus chips, OBIO chips. The DeviceScheduler drives every
// chip's Clock(in tick) automatically because ChipBase implements
// ISchedulableDevice (commit 2f193d0e8). DO NOT manually call
// chip.Tick() / scc.Tick() / clock.Tick() from a Cpu_OnClockOut
// handler; see retrocore-machine-integration §"Layer 7" anti-patterns.
```

## Sun4cMMU — the extraction (first commit)

The Sun-4c MMU is currently inline in `MachineSun4Memory.cs`. Extract
it as a new `IAddressTranslator` implementation in
`src/Chips/RetroCore.Chips.Sun/src/Sun4cMMU.cs`. Follow
the shape of `Sun2MMU.cs` and `Sun3MMU.cs`.

Key fields (lifted from `MachineSun4Memory.cs:195-196` and the
surrounding code):

```csharp
public sealed class Sun4cMMU : IAddressTranslator
{
    // [context, segment_index] → PMEG number (8-bit)
    private readonly byte[,] _segmap;

    // [pmeg, page_index] → 32-bit PTE
    private readonly uint[,] _pagemap;

    private byte _contextReg;        // 0..(contextCount - 1)
    private readonly int _pmegCount;
    private readonly int _contextCount;

    // VA layout (SPARC v7/v8 32-bit VA):
    //   bits [31:18]   segment index (within context)
    //   bits [17:13]   page index within PMEG (32 pages per PMEG, 8KB pages)
    //   bits [12:0]    page offset (8KB)
    // PTE format (32 bits):
    //   bit 31         valid
    //   bits [30:29]   acc (rw/rwx/...)
    //   bits [28:27]   type (memory / I/O / SBus)
    //   ...

    public bool Translate(
        uint virtualAddr, AccessKind kind, int sideChannel,
        out uint physicalAddr, out int space, out TranslationFault fault) { ... }
    public bool TranslateAtContext(
        uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
        out uint physicalAddr, out int space, out TranslationFault fault) { ... }
    public bool TestAddress(
        uint virtualAddr, AccessKind kind, int sideChannel,
        out uint physicalAddr, out int space, out TranslationFault fault) { ... }
    public void Flush(FlushScope scope, int context, uint virtualAddr) { ... }
    public void Reset() { ... }
    public event MemoryAccessedHandler? VirtualMemoryAccessed;
}
```

The `sideChannel` parameter carries SPARC's ASI (the
`IAddressTranslator` xml-doc says explicitly: "FC0-FC2 on 68K, ASI
on SPARC, 0 elsewhere"). Read `Sun2MMU.cs` / `Sun3MMU.cs` for the
canonical implementation shape on master. The legacy code in
`MachineSun4Memory.cs:195-906` is the algorithmic source of truth —
preserve every comment verbatim, especially the PTE bit-field
layout citations.

### Software TLB?

The legacy walks `_segmap[context, segIdx]` → `_pagemap[pmeg, pageIdx]`
on every access. At SPARC v8 dispatch rates (37 M instr/sec on the
8080 baseline) this would dominate the cycle budget. **Recommend a
4-way software TLB** keyed on `(context, segment, page)` returning
the physical-page-frame + access bits. Sun-3 doesn't need this
because Sun-3 is MC68020 at lower throughput; Sun-4c does.

The TLB is OK to defer to a follow-up commit IF the regression test
passes at the legacy speed. Profile first — if `post_main_init`
takes more than 60 seconds wall-clock, add the TLB.

## ROM loading

Each Sun-4c variant ships its own PROM image. The legacy code at
`Emulated.Machines/Sun/Sun4/ROMChips/` has the SS2 PROM loaded
(`525-1108-05_1.3_ver_4.bin`). Other variants (SS1, IPC, IPX, ELC,
SLC) need their respective PROMs — these are typically pulled from
**MAME ROM sets** (`sun4_60`, `sun4_65`, `sun4_75`, `sun4_40`,
`sun4_50`, `sun4_20`, `sun4_25`).

Survey the legacy code first:

1. Does it load all 7 PROMs, or only SS2?
2. Are PROMs embedded as byte arrays in `ROMChips/*.cs` (lift verbatim)
   or loaded from disk by the host?
3. If only SS2 has a working PROM, ONLY ship SS2 as fully functional
   for now. The other 6 configIds construct OK but boot is `[Ignore]`'d
   with a "PROM image not available" reason.

ROM loading order during ctor (same as Sun-3):

1. Build the SystemBus with the PROM region declared and loaded
   from the byte array.
2. Construct the SPARC CPU at the appropriate `CpuLevel`.
3. Plug in the Sun4cMMU translator.
4. Call `cpu.Reset()` AFTER the ROM is in place. The SPARC reset
   vector lives at the PROM base; the CPU loads PC from there.

## Storage / disk

Sun-4c uses **NCR 53C90 ESP** (not the NCR5380 of Sun-3). The ESP
chip needs to be on master in `Chips.Ncr` before the Sun-4c port can
finish. Survey first.

Mount via `StorageManager` per `src/docs/storage.md`:

| Slot | Controller ID | Type |
|---|---|---|
| 0 | `scsi0` | Sun-4c SCSI disk (NCR 53C90 / ESP) |
| 1 | `scsi1` | second SCSI disk if present |

**SLC and ELC are diskless** (`Sun4cMachineConfig.HasScsi == false`).
Don't install the SCSI chip on those variants; expose `tape0` /
`netboot` as the boot path instead. Boot-to-POST does NOT require
SCSI — PROM POST runs from ROM and reads IDPROM only.

## Display, keyboard, mouse, network

- **Display**: One of `SunBwTwo` (SLC), `SunCgThree` (most), or
  `SunCgSix` (IPX). Memory-mapped at SBus slot 3. CgThree and CgSix
  may not yet be in `Chips.Sun` — if missing, stub them to a
  black framebuffer and document. The port is NOT blocked on color
  framebuffers; boot-to-POST is mono-friendly.
- **Keyboard / mouse**: Sun-Type-4 keyboard on SCC0 channel A,
  Sun-shape mouse on SCC0 channel B. Same SunKeyboardMapper and
  SunSerialMouse as Sun-3 (per `sun3-machine-port-briefing.md`'s
  pending list). If those chips aren't on master yet, stop and ask.
- **Network**: Sun-4c uses LANCE (AM7990) on the OBIO bus or on
  SBus depending on variant. Survey the legacy. SunLance from the
  Sun-3 port (if landed) should be reusable. Optional per machine.
- **Audio**: AMD AM7910 ("Audio Bell") on Sun-4c. Out of scope for
  the boot-to-POST gate. Stub or skip.

## Variants — config-driven inside the `[Machine]` class

The `Sun4cMachine` ctor takes a `configId` string that selects the
variant via `Sun4cMachineConfig.ParseConfigId`, mirroring the
MacClassic + Apple II + Sun-3 shape. Default = `"ss2"` (the only
variant the legacy reaches `post_main_init` on at the time of
writing).

```csharp
[Machine(
    Id = "sun4c",
    DisplayName = "Sun-4c",
    FolderName = "Sun4c",
    WindowTitle = "Sun-4c Workstation Emulator",
    Description = "Sun-4c family (SPARC v7/v8, SPARC Reference MMU). Variants: SS1, SS1+, SS2, IPC, IPX, ELC, SLC.",
    Family = "SPARC",
    Vendor = "Sun Microsystems",
    ScreenWidth = 1152, ScreenHeight = 900,
    XFactor = 1, YFactor = 1,
    Tags = new[] { "sun", "sun-4c", "sparc", "v7", "v8", "workstation" })]
[MediaDirectory(MachineMediaType.Disks, "Disks", "Sun disk images")]
[MediaDirectory(MachineMediaType.Roms,  "Roms",  "PROM images")]
public sealed class Sun4cMachine : MachineBase
{
    /// <summary>Default = SS2 (the model that reaches post_main_init in the legacy emulator).</summary>
    public Sun4cMachine() : this("ss2") { }

    public Sun4cMachine(string configId)
        : base(BuildBus(configId), BuildCpu(configId))
    {
        Config = Sun4cMachineConfig.ForVariant(Sun4cMachineConfig.ParseConfigId(configId));
        if (Config.IsSun4m)
            throw new ArgumentException(
                $"configId '{configId}' resolved to a Sun-4m variant; Sun-4m is not supported in this package.",
                nameof(configId));

        Sun4cMMU mmu = new Sun4cMMU(Config.PmegCount, Config.ContextCount);
        Cpu.State.PhysicalBus = Bus;
        Cpu.State.Translator  = mmu;
        InstallChips();
    }

    public Sun4cMachineConfig Config { get; }
}
```

Notes:

- The `Sun4cMachineConfig` struct + `Sun4cMachineVariant` enum live
  in the `Machines.Sun4c` package (not in `Chips.Sun`) because
  they're machine-port concerns, not chip concerns.
- The 7 within-family variants are all config-driven. No subclassing.
- The ctor rejects any `Sun4MachineVariant` value whose `IsSun4m`
  flag is true. Sun-4m is permanently out of this package's scope.
- The `IsSparcV8` field on the config determines `CpuLevel.CY7C601`
  vs `CpuLevel.MB86900`.

This is the **enum-variant** pattern per
`retrocore-machine-integration` §"Layer 6 — Variant pattern" — every
within-family difference (CPU level, clock, RAM, IDPROM, display,
PMEG count, context count, SCSI presence) is config-driven, so a
single class with a configId string is the right shape.

## Tests required

### Variant-driven smoke fixtures

```csharp
[TestFixture]
public class Sun4cMachineVariantTests
{
    [TestCase("ss1")]  [TestCase("ss1+")] [TestCase("ss2")]
    [TestCase("ipc")]  [TestCase("ipx")]  [TestCase("elc")] [TestCase("slc")]
    public void Construction_BuildsBusAndCpuForEveryVariant(string configId)
    {
        Sun4cMachine machine = new Sun4cMachine(configId);
        Assert.That(machine.Bus, Is.Not.Null);
        Assert.That(machine.Cpu, Is.Not.Null);
        Assert.That(machine.Cpu.State.Translator, Is.InstanceOf<Sun4cMMU>(),
            "every Sun-4c variant must plug in Sun4cMMU");
        Assert.That(machine.Cpu.State.PhysicalBus, Is.SameAs(machine.Bus));
    }

    [TestCase("ss5")]   [TestCase("ss10")]  [TestCase("ss20")]
    [TestCase("classic")]
    public void Construction_RejectsSun4mConfigId(string configId)
    {
        Assert.Throws<ArgumentException>(() => new Sun4cMachine(configId));
    }

    [TestCase("ss1",  16u * 1024 * 1024)]
    [TestCase("ss2",  32u * 1024 * 1024)]
    [TestCase("slc",  16u * 1024 * 1024)]
    public void Construction_ResolvesRamSizeFromVariant(string configId, uint expected)
    {
        Sun4cMachine m = new Sun4cMachine(configId);
        Assert.That(m.Config.RamSizeBytes, Is.EqualTo(expected));
    }

    [Test]
    public void Construction_DefaultIsSS2()
    {
        Sun4cMachine m = new Sun4cMachine();
        Assert.That(m.Config.Variant, Is.EqualTo(Sun4cMachineVariant.SS2));
    }

    [TestCase("ss1",  CpuLevel.MB86900)]
    [TestCase("ss2",  CpuLevel.CY7C601)]
    [TestCase("slc",  CpuLevel.MB86900)]
    public void Construction_PicksCpuLevelByConfig(string configId, CpuLevel expected)
    {
        Sun4cMachine m = new Sun4cMachine(configId);
        Assert.That(((SPARCCpu)m.Cpu).Level, Is.EqualTo(expected));
    }
}
```

### Sun4cMMU unit tests

In the `Chips.Sun.Tests` project. One fixture covering:
- Segmap read / write round-trip (per context).
- Pagemap read / write round-trip (per PMEG).
- Translation walk: segmap → PMEG → PTE → physical page frame +
  offset.
- Access-bit enforcement (RWX violations trigger faults).
- Context register isolation (writes in context 0 invisible to
  context 1).
- ASI-driven control-space reads (segmap / pagemap via ASI 0x3 / 0x4).
- Flush operations (segment / context / global).
- Software TLB hit / miss (if implemented).

### Sun-4c SS2 boot-to-POST regression gate

```csharp
[TestFixture]
public class Sun4cSS2BootTests
{
    [Test]
    [Timeout(60_000)]
    public void SS2_Boot_ReachesPostMainInit()
    {
        Sun4cMachine machine = new Sun4cMachine("ss2");
        machine.Reset();

        // post_main_init address from PROM Ghidra analysis
        // (per memory `sparc_sun4_status.md` — verify against latest legacy):
        const uint PostMainInit = 0xFFE819A8u;

        bool reached = false;
        for (int i = 0; i < 200_000_000 && !reached; i++)
        {
            machine.Cpu.ExecuteOneSafe();
            if (machine.Cpu.State.PC == PostMainInit) reached = true;
        }
        Assert.That(reached, Is.True,
            "Sun-4c SS2 PROM must reach post_main_init within 200 M instructions");
    }
}
```

### What you MUST NOT add as tests

- Tests that pin SunOS userland behaviour — out of scope.
- Tests that depend on a real SCSI disk image — boot-to-POST runs
  from PROM + IDPROM only.
- Tests that depend on the Avalonia host or any UI.
- Tests that exercise Sun-4m variants. They throw at construction;
  one regression test for the rejection is enough.

## Per-machine perf gate

Mirror the Sun-3 brief shape: 1 M-instruction perf gate, hard floor
`> 1 000 000 instr/sec` on the SS2 boot inner loop. Records to
`src/Machines/Sun/RetroCore.Machines.Sun4c/perf/perf-history.jsonl`.

SPARC at 37 M instr/sec baseline (per 8080 reference) means the
floor is met with ~37× headroom. If perf falls below 10 M instr/sec
during boot, the Sun4cMMU translation path is the suspect; profile
with `dotnet-trace` and add the software TLB.

## What you can defer

- **Color framebuffers (cgthree, cgsix)** beyond a stub. The bwtwo
  variant or a stubbed black-screen cgthree is enough for
  boot-to-POST. Color is a follow-up.
- **Audio (AM7910)**. Stub or skip.
- **LANCE Ethernet** beyond construction. POST does not require
  network.
- **Variant PROMs other than SS2**. The other 6 configIds can
  construct but mark their boot tests `[Ignore("PROM image not
  yet imported from MAME set sun4_NN")]` until images land.
- **Full SunOS boot on Sun-4c**. Boot-to-POST is the regression
  gate; a SunOS shell is a separate downstream effort.
- **SBus expansion slot devices** beyond the framebuffer and SCSI
  controller. Empty slots are the default.

## What you MUST NOT defer

- **Sun4cMMU extraction**. The legacy inline implementation in
  `MachineSun4Memory.cs` is incompatible with the Option E pattern.
  Extract it first, ship as `Chips.Sun/src/Sun4cMMU.cs` with full
  unit tests, THEN start the machine port.
- **The `IsSun4m` rejection check** in the ctor. Without it, users
  passing `"ss5"` get a confusing partial-construction failure deep
  in MMU init. Explicit rejection at the entry point is the cleaner
  failure mode.

## Honest unknowns to flag before committing

Survey first, then ask the user if any of these block progress:

1. **Whether `NCR53C90` (ESP) is on master in `Chips.Ncr`**. If not,
   stop and ask — the chip port is its own scope. SLC / ELC don't
   need it (diskless), so those variants can still construct.

2. **Whether `SunCgThree` and `SunCgSix` are on master in `Chips.Sun`**.
   If not, stub them to a black framebuffer with a TODO comment;
   the legacy is the source of truth for the register interface.

3. **Whether `SunKeyboardMapper` and `SunSerialMouse` are on master**.
   They were listed as the last shared blockers in the Sun-3 brief.
   If not landed yet, the input path stubs out — boot-to-POST still
   passes because PROM POST is keyboard-independent.

4. **(RESOLVED 2026-05-17)** ~~Whether `cpu.State.Translator` accepts
   the SPARC ASI side-channel.~~ Confirmed: the `IAddressTranslator`
   signature takes a generic `int sideChannel` parameter that xml-docs
   call out as "FC0-FC2 on 68K, ASI on SPARC". SPARC `MemoryAccess.cs`
   passes `cpu.ActiveASI` (commit `5612f450a`). No Abstractions change
   needed.

5. **Exact SBus slot-to-address mapping per variant**. The legacy
   `MachineSun4Memory.cs` is the source; map it out before wiring.

6. **PROM image availability for variants other than SS2**. If only
   SS2 has a working PROM, ship the others as construction-only.

7. **PMEG / context counts per variant**. SS1 = 64 PMEGs / 8 contexts;
   SS2 = 128 PMEGs / 16 contexts. Verify the other 5 in the legacy.

8. **How `Sun4cMMU` registers its ASI-discriminated control surface
   on the bus**. The MMU needs to be installed on `cpu.Bus` as an
   ASI-aware chip so alt-space LDA/STA hits its segmap / pagemap
   control registers. Survey `Sun4cMMU.cs` on master to see whether
   it already implements `IIODevice` / `IMemoryDevice` with ASI
   dispatch; if not, decide whether to add that surface to the MMU
   class itself or write a thin separate `Sun4cMmuControlChip`
   wrapper. Recommend: same class, since the control surface and the
   translator share `_segmap` / `_pagemap` state.

## Stop and ask

Do not guess. Stop and ask when:

- The 397 SPARC tests fail after any of your commits — the new code
  is wrong (memory `feedback_never_change_unit_tests`).
- The SS2 boot-to-POST test fails persistently and you can't identify
  the divergence from legacy behaviour in 30 minutes of investigation.
  Compare PC traces against the legacy SS2 boot trace.
- A chip you need (NCR 53C90, SunCgThree / SunCgSix, SunKeyboardMapper,
  SunSerialMouse, SunLance, AM7910) is still missing from `Chips.*`
  on master at the time you start.
- You find yourself wanting to subclass `ISystemBus` to make
  something work. The answer is always "use the canonical pattern;
  if the canonical pattern is missing a verb, extend it."
- The user asks you to widen scope to Sun-4m. Refuse politely and
  cite this brief's "Hard rules" #7.

## Commit cadence

Originally an 8-step plan; steps 1, 2, 3, 4, 5, 7, 8 are done as of
2026-05-17 (SHAs in the status block at the top of this brief). What
remains:

1. ✅ **`Sun4cMMU` extraction** into `Chips.Sun` — landed.
2. ✅ **Sun4cMMU perf gate** — landed (commit `8a98c6b0a`).
3. ✅ **Package scaffolding** — landed (commit `641808f17`).
4. ✅ **`Sun4cMachineConfig`** — landed (commit `7881ac02d`).
5. ✅ **`Sun4cMachine` sealed `[Machine]` class** with construction
   smoke tests — landed (commit `8dd2099b1`). Note: the MMU is
   instantiated but NOT plugged into `cpu.State.Translator` /
   `cpu.State.PhysicalBus`; that's still in step 6 below.
6. ⏳ **Activate the MMU plug-in** + load real PROM bytes + wire
   framebuffer + storage-slot registry + interrupt aggregation +
   SS2 boot-to-POST regression test. This is one logical commit
   ("Sun4cMachine: connect Sun4cMMU + PROM + chips, add SS2
   boot-to-POST test") because each piece is meaningless without
   the others — without the MMU there's no execution path, without
   the PROM there's nothing to execute, without the boot test
   there's no verification.
7. ✅ **Per-machine perf gate** — landed (commit `1d0bda755`).
8. ✅ **README + CHANGELOG** — landed (commit `1d0bda755`).

For commit 6 specifically: if it grows too big in practice, split
along the MMU/PROM/chips boundary, but keep them on one branch and
land them as a sequence so the regression test exists when the
plumbing exists. The deliverable is **SS2 reaching `post_main_init`
at PC `0xFFE819A8`** under the regression test.

Status update after each commit — one-paragraph summary in chat:
what landed, test count + green/red, what's next. Don't push to
remote without explicit user authorization.

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across the new fixtures (Sun4cMMU + variant smoke +
   sun4m rejection + boot-to-POST + perf gate).
3. Boot-to-POST result for SS2 (PASS expected).
4. Construction-only result for the other 6 variants (PASS, even
   if PROM images aren't available — construction must work).
5. Perf gate measurement on the SS2 boot loop.
6. Sun4cMMU perf gate measurement (translations/sec).
7. Honest list of unknowns / blockers encountered.
8. Recommended next package / next port — likely Sun-4c PROM image
   collection for the other 6 variants, or color framebuffer port.

## Cross-references

- **Companion brief**: `DOCS/Architecture/sun3-machine-port-briefing.md`
  — same enum-variant pattern, different MMU side-channel (FC vs ASI).
- **Variant table source of truth**:
  `Emulated.Machines/Sun/Sun4/Sun4MachineConfig.cs:70-197` (with
  IDPROM bytes, RAM defaults, display defaults, IsSun4m flag).
- **Legacy memory routing reference**:
  `Emulated.Machines/Sun/Sun4/MachineSun4Memory.cs` — read for the
  OBIO addresses, SBus slot mapping, and the inline Sun4cMMU shape
  to extract. DO NOT lift its `: ISystemBus` shape.
- **Legacy machine wiring reference**:
  `Emulated.Machines/Sun/Sun4/MachineSun4.cs`.
- **SPARC CPU port reference**:
  `src/CPU/RetroCore.CPU.SPARC/src/` (already on master).
- **Sun2 / Sun3 MMU ports as templates**:
  `src/Chips/RetroCore.Chips.Sun/src/Sun2MMU.cs`,
  `src/Chips/RetroCore.Chips.Sun/src/Sun3MMU.cs`.
- **Sun-4c counter / timer (already ported)**:
  `src/Chips/RetroCore.Chips.Sun/src/Sun4cCounterTimer.cs`.
- **PROM documentation**: `C:\Users\ronny\OneDrive\Documents\RetroCore\
  Machines\Sun4\ROMs\525.md` (per memory `sparc_sun4_status.md`,
  ~120 function labels + boot flow + POST anchors for SS2's
  `525-1108-05_1.3_ver_4.bin`).
- **TME reference**: `E:\Dev\Emulators\68k\SUN\tme-0.8\machine\sun4\`,
  `tme-0.8\ic\sparc\`.
- **MAME reference**: `E:\Dev\Emulators\mame\src\mame\sun\sun4.cpp`
  (per memory `reference_mame_location.md`).
- **Memory entries to consult**: `sparc_sun4_status.md`,
  `reference_tme_location.md`, `reference_mame_location.md`,
  `feedback_never_subclass_isystembus.md`,
  `feedback_use_machinebuilder_for_all_machines.md`,
  `feedback_never_change_unit_tests.md`,
  `feedback_capability_contracts_in_abstractions.md`.
