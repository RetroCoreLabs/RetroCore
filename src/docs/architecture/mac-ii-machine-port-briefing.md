# Mac II Family Machine Port — LLM Briefing

Self-contained brief for porting the **Macintosh II family** — IIci as
the v1 target, with IIx / IIcx / IIfx / IIsi / II / Quadra-class
deferred — into the RetroCoreLabs NuGet ecosystem. Read this end-to-
end before writing any code. The companion `mac-classic-machine-port-
briefing.md` covers the compact-Mac family; the Sun briefings
(`sun2-/sun3-/sun4c-machine-port-briefing.md`) are the structural
template this brief mirrors.

> **Status when this brief was written (2026-05-17):**
> - **No `Machines.MacII` (or similar) NuGet package exists yet.**
>   This brief is a from-scratch port plan.
> - The legacy `Emulated.Machines/Apple/MacII/MachineMacIIci.cs` (432
>   lines) + `MacIIciMemory.cs` (546 lines) boot the real IIci ROM
>   through POST + into the Memory Manager via 8 hand-tuned boot
>   patches (BP0..BP8). Those patches compensate for unimplemented
>   ADB CUDA shift-register protocol, slow checksum loops, and NuBus
>   slot probes. Reaching the same "scribbles to ScrnBase, framebuffer
>   captured for ~200 frames" state in the NuGet port IS the
>   regression gate.
> - Many of the silicon chips the IIci needs **already exist** in the
>   NuGet packages, but several Mac-specific chips do not:
>   - **RBV** (RAM-Based Video + pseudo-VIA2 interrupt controller) —
>     `Emulated.HW/Apple/Video/RBV.cs` (724 lines) — **not ported**.
>   - **Apple Sound Chip (ASC)** — `Emulated.HW/Apple/Sound/AppleSoundChip.cs`
>     (422 lines) — **not ported**.
>   - **SWIM1** floppy controller — `Emulated.HW/Apple/FDD/SWIM/SWIM1Controller.cs`
>     (160 lines) — **not ported**.
>   - **ADB bus + PIC1654S modem** — `Emulated.HW/Apple/ADB/ADBBus.cs`
>     (892 lines) + `ADBModem.cs` (435 lines) — **not ported**.
>   - **MacSCSI** Mac-specific NCR5380 wrapper (stride-0x200 decode,
>     DRQ window, RBV-routed IRQ) — `Emulated.Machines/Apple/Machintosh/IO/MacSCSI.cs`
>     (283 lines) — **not ported**.
> - The MC68030 + 68882 + PMMU stack lives in
>   `RetroCore.CPU.MC68K` and is the same plug-in used
>   by Mac SE/30 in the companion brief (`Mc68030Pmmu`, commit
>   `5a3b2363b`).
> - NuBus expansion bus has **no `Buses.NuBus` package today**. The
>   IIci ROM probes slots 9 / A / B and the legacy uses boot patch
>   BP6 to short-circuit the probe loop. v1 keeps the BP6-equivalent
>   bypass; a real `Buses.NuBus` is future work.

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `MyMemory : ISystemBus`. No `SystemBusAdapter`. The PMMU plugs
   into the CPU via `cpu.State.Translator`.
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/Apple/MacII/` or `Emulated.HW/Apple/`. Memory-
   map tables, MAME cross-references, the BP0..BP8 boot-patch
   explanations, datasheet citations — all stay.
3. **Never modify the existing MC68K test suite** to make this code
   compile. If a test would fail, the new code is wrong (memory
   `feedback_never_change_unit_tests`).
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`.
5. **No Claude / AI attribution in git commits.**
6. **Mac IIci ROM "reaches POST + captures ScrnBase for 200 frames"
   is the regression gate**, same milestone the legacy emulator
   reaches today via the BP0..BP8 boot patches. Full System 7 boot
   on IIci is OUT OF SCOPE for v1.
7. **Mac IIx / IIcx / IIfx / IIsi / IIvi / IIvx / Quadra are
   deferred.** Do NOT widen scope without explicit user signoff.
   Each is roughly the same effort as IIci (different memory
   controller, different sound chip, possibly different VIA2
   wrapper). v1 ships IIci only.
8. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`.

## Skills required reading (in this order)

- `retrocore-cpu-mmu` — the IAddressTranslator plug-in pattern, the
  per-machine playbook. IIci uses the integrated 68030 PMMU via
  `Mc68030Pmmu` (already shipped). No FC=3 chip wrappers because
  PMMU registers live on `CpuState` and are mutated by PMOVE
  instructions in `CPU.MC68K`.
- `retrocore-machine-integration` — canonical machine pattern,
  `[Machine]` attribute, debugger wiring, sound / display discovery,
  storage. §"Layer 6" — the within-family Mac II variants would all
  be configIds of a single class once they exist.
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions.
- `retrocore-debugger-spaces` — DAP wire protocol for memory spaces.
  No specialized watchpoint manager needed.
- `mac-classic-machine-port-briefing.md` — same VIA1 + SCC + NCR5380
  wiring at the chip layer; the IIci adds VIA2/RBV + ASC + SWIM +
  ADB on top.

## What you're porting — variant table

**1 `[Machine]`-decorated class total** (`MacIIMachine`) covering the
Mac II family. v1 ships exactly **one** configId (`"IIci"`); the
table below lists the rest as **future variants** so the enum is
correctly shaped from day one.

| configId | Model | CPU | Clock | RAM default | ROM size | ROM checksum | Built-in video | Memory controller | NuBus slots | Sound | Status |
|---|---|---|---|---|---|---|---|---|---|---|---|
| `"IIci"` | Macintosh IIci   | MC68030 + 68882 | 25 MHz | 8 MB  | 512 KB | `0x368CADFE` | RBV (built-in) | RBV + glue | 3 (slots 9/A/B) | ASC | **v1 target** — boot-patched, reaches POST + ScrnBase capture |
| `"II"`     | Macintosh II     | MC68020 + 68881 (or 68030 upgrade) | 16 MHz | 1-8 MB | 256 KB | `0x97851DB6` / `0x9779D2C4` | none (NuBus card) | DAFB (NuBus) | 6 | ASC | future |
| `"IIx"`    | Macintosh IIx    | MC68030 + 68882 | 16 MHz | 1-8 MB | 256 KB | `0x97221136` | none (NuBus card) | NuBus card | 6 | ASC | future |
| `"IIcx"`   | Macintosh IIcx   | MC68030 + 68882 | 16 MHz | 1-8 MB | 256 KB | `0x97221136` | none (NuBus card) | NuBus card | 3 | ASC | future |
| `"IIfx"`   | Macintosh IIfx   | MC68030 + 68882 | 40 MHz | 4-32 MB | 512 KB | `0x4147DD77` | none (NuBus card) | OSS + FMC | 6 | ASC | future — fastest 68030 Mac |
| `"IIsi"`   | Macintosh IIsi   | MC68030 + 68882 | 20 MHz | 1-17 MB | 512 KB | `0x36B7FB6C` | RBV-like (Eagle) | Eagle | 1 (LC PDS) | ASC | future |
| `"IIvi"`   | Macintosh IIvi   | MC68030 | 16 MHz | 4-68 MB | 1 MB | TBD | DAFB-like | Sonora | 3 | ASC | future |
| `"IIvx"`   | Macintosh IIvx   | MC68030 | 32 MHz | 4-68 MB | 1 MB | TBD | DAFB-like | Sonora | 3 | ASC | future |

All variants share:
- MC68020 or MC68030 CPU at varying clocks
- MOS 6522 **VIA1** at `$50000000` (compact-Mac VIA, repackaged)
- Z8530 **SCC** at `$50004000` (variant offsets differ)
- **NCR5380 SCSI** at `$50010000` via the `MacSCSI` Mac-specific
  wrapper (stride-0x200 register decode, separate DRQ window at
  `$50006000`, IRQ routed through the VIA2-equivalent — RBV on IIci,
  Eagle on IIsi)
- Apple Sound Chip (ASC) at `$50014000`
- SWIM1 floppy at `$50016000`
- MacRTC accessed via VIA1 Port B (same pin protocol as compact Mac)
- ADB via PIC1654S "modem" bridging VIA1 ORB bit-bang to the ADB bus

What differs across Mac II variants:
- **Video/VIA2 hybrid chip**: RBV (IIci, IIsi) vs DAFB (II/IIx/IIcx) vs
  OSS+FMC (IIfx) vs Sonora (IIvi/IIvx)
- **NuBus slot count + addressing** (3 to 6)
- **Memory controller** (RBV / Eagle / OSS / Sonora / DJMEMC)
- **ROM size + version**

v1 scope = IIci only. The enum + variant table covers the others so
the next port doesn't have to reshape the class.

## Dependency status (as of 2026-05-17)

| Chip | Package | Status | Notes |
|---|---|---|---|
| MC68030 CPU | `RetroCore.CPU.MC68K` (CpuLevel.M68030) | ✅ | |
| MC68882 FPU | `RetroCore.CPU.MC68K.MC68881/MC68882` | ✅ | IIci ROM takes FPU path when present |
| Mc68030 PMMU | `RetroCore.CPU.MC68K.Mc68030Pmmu` | ✅ landed `5a3b2363b` | Plug into `cpu.State.Translator` |
| MOS 6522 VIA | `RetroCore.Chips.MOS.VIA.MOS6522` | ✅ | Audited `e0883755b` |
| Zilog Z8530 SCC | `RetroCore.Chips.Zilog.SCC.Z8530` | ✅ | Wave 3 step 1 |
| NCR 5380 SCSI silicon | `RetroCore.Chips.Ncr.SCSI.NCR5380` | ✅ | Faithful port `9f89d3eeb` |
| MacRTC | `RetroCore.Chips.Apple.RTC.MacRTC` | ✅ | `a96510fda` |
| MacKeyboard (M0110) | `RetroCore.Chips.Apple.Keyboard.MacKeyboard` | ✅ | Not used by IIci directly — ADB-only |
| **RBV** (RAM-Based Video + VIA2 interrupt controller) | not yet ported | ❌ MISSING | Legacy: `Emulated.HW/Apple/Video/RBV.cs`, 724 LOC. **Critical for IIci.** Belongs in `Chips.Apple.Video.RBV` per existing namespace pattern. |
| **AppleSoundChip (ASC)** | not yet ported | ❌ MISSING | Legacy: `Emulated.HW/Apple/Sound/AppleSoundChip.cs`, 422 LOC. Belongs in `Chips.Apple.Sound.AppleSoundChip`. POST writes to ASC during sound-test; can stub for boot gate but ASC absence may cause IIci POST hang at the sound test phase. |
| **SWIM1** floppy controller | not yet ported | ❌ MISSING | Legacy: `Emulated.HW/Apple/FDD/SWIM/SWIM1Controller.cs`, 160 LOC. Belongs in `Chips.Apple.FDD.SWIM`. Shared with Mac SE/30 (see classic brief). |
| **ADBBus + ADBModem (PIC1654S)** | not yet ported | ❌ MISSING | Legacy: `Emulated.HW/Apple/ADB/ADBBus.cs` (892 LOC) + `ADBModem.cs` (435 LOC). v1 relies on boot patch BP1 (skip CUDA init); a faithful ADB port is a larger follow-up. **Could belong in either `Chips.Apple.ADB` or in a new `Buses.ADB` package** per the planned `nuget_buses_namespace_family` shape — decide before starting. |
| **MacSCSI** (Mac-specific NCR5380 wrapper) | not yet ported | ❌ MISSING | Legacy: `Emulated.Machines/Apple/Machintosh/IO/MacSCSI.cs`, 283 LOC. Wraps NCR5380 with the stride-0x200 register decode + DRQ window + RBV-routed IRQ. Belongs in `Chips.Apple.SCSI.MacSCSI` (or stays at the machine layer as a thin wrapper — decide). |
| **NuBus** expansion bus | no package | ❌ N/A for v1 | BP6 patches around the slot-probe loop. Real NuBus card support is a multi-week follow-up — see "Honest unknowns" |
| DAFB (II/IIx/IIcx framebuffer) | not yet ported | ❌ MISSING — future | Only needed when those configIds land |

**Net new chip ports needed for v1 (IIci):**
1. **RBV** (large — combined video + VIA2 + interrupt controller)
2. **AppleSoundChip** (medium — POST may exercise it)
3. **SWIM1** (small — also unblocks Mac SE/30 in the classic brief)
4. **ADBBus + ADBModem** (large, OR rely on BP1 boot patch in v1)
5. **MacSCSI** wrapper (medium — port from legacy)

Plus the boot-patch port itself: BP0..BP8 lift cleanly because they're
PC-driven CPU-state mutations (read PC, mutate `_cpu.State.PC` /
registers / RAM bytes); no chip dependency beyond `_cpu.State` access
and `_bus.ReadMemory` / RAM-byte access for ScrnBase capture.

## Regression gate

The legacy emulator's gate is **"PROM reaches POST, captures
ScrnBase, renders ~200 frames"** with BP0..BP8 active. The port
must match. Specifically:

1. After Reset(), the IIci ROM at `$40800000+` (CPU sees PC =
   `$40800000` from the reset vector at `$00800000` once overlay is
   on) executes ~5-10 M instructions through POST.
2. BP0..BP8 fire at the legacy-documented PCs; their effects (skip
   CUDA, force checksum PASS, redirect slot probes) propagate.
3. The ROM writes the framebuffer base address to low-memory global
   `0x0824` (32-bit mode) or `0x02F4` (24-bit mode).
4. The display chip pulls that base address and renders the boot
   screen for at least 200 frames without crashing.

The legacy `MachineMacIIci.GetDisplayBuffer()` shows the exact
ScrnBase decode at `MachineMacIIci.cs:202-228`. Lift that decode
into the IIci's `IGraphicsMachine.Display` surface in the new
package.

A **full Happy Mac + Finder splash** is a v2 target — requires
working SWIM disk reads (BP-bypassed in v1) + faithful ADB to
unblock the System 7 boot loader.

## Package layout — one package, one `[Machine]` class

```
Nuget/RetroCore.Machines.MacII/
  RetroCore.Machines.MacII.sln
  Directory.Build.props
  global.json
  nuget.config
  Roms/                              ← empty; hosts ship ROMs separately
  src/
    RetroCore.Machines.MacII.csproj
    docs/README.md
    AssemblyInfo.cs
    MacIIVariant.cs                  ← enum + ForConfigId(...) resolver
                                       (8 entries — IIci active, rest "future")
    MacIIMachineConfig.cs            ← struct carrying per-variant tunables
                                       (CPU level, clock, RAM default, ROM size,
                                        video chip type, sound chip presence,
                                        NuBus slot count, has-PMMU)
    MacIIMachine.cs                  ← sealed, [Machine] (Id="macii")
                                       MC68020/030 + Mc68030Pmmu plug-in
                                       (when CPU is 68030)
    BootPatches/
      MacIIciBootPatches.cs          ← BP0..BP8 ported from legacy
                                       MachineMacIIci.cs:258-407 verbatim
    Roms/
      MacIIRomLoader.cs              ← thin wrapper over MacClassic's
                                       MacRomLoader (shared checksum table)
                                       OR: extract MacRomLoader into
                                       Chips.Apple.Roms shared package
  tests/
    RetroCore.Machines.MacII.Tests.csproj
    MacIIMachineVariantTests.cs      ← construction smoke (IIci only — others throw NotSupportedException)
    MacIIciBootTests.cs              ← regression gate fixture
    BootPatches/
      MacIIciBootPatchesTests.cs     ← per-patch unit tests with fake CPU
```

Chip ports land in their existing packages, NOT in this machine
package. Specifically:

| Chip | Lands in | Format |
|---|---|---|
| RBV | `Chips.Apple/src/Video/RBV.cs` | New `IMemoryDevice` chip |
| ASC | `Chips.Apple/src/Sound/AppleSoundChip.cs` | New `IMemoryDevice` chip |
| SWIM1 | `Chips.Apple/src/FDD/SWIM/SWIM1Controller.cs` | New `IMemoryDevice` chip |
| ADBBus + ADBModem | `Chips.Apple/src/ADB/` OR new `Buses.ADB` package | Decide first |
| MacSCSI wrapper | `Chips.Apple/src/SCSI/MacSCSI.cs` OR keep at machine layer | Decide first |

## Class hierarchy (1 [Machine] class, 1 active variant in v1)

```
MachineBase                                       (Machines.Base)
 └── MacIIMachine            sealed, [Machine(Id="macii", DisplayName="Macintosh II")]
       — Single class covers the Mac II family.
       — CPU level + PMMU selected from config:
           "II" / "IIx" → 68020 (II) or 68030 (IIx). Only IIx is 68030.
           "IIcx" / "IIci" / "IIfx" / "IIsi" / "IIvi" / "IIvx" → 68030 + PMMU
       — IIci-specific wiring (v1):
           VIA1 at $50000000, SCC at $50004000, SCSI DRQ at $50006000,
           MacSCSI registers at $50010000-$50013FFF / $50018000-$5001FFFF,
           ASC at $50014000, SCC write window at $50016000, SWIM1 at $50016000-$50017FFF,
           RBV at $50024000 (video + VIA2 interrupt controller),
           VIA1 mirror at $50040000.
       — ROM at $40000000 with MAME-style mirroring (mirror mask 0x0FF80000).
       — Boot patches BP0..BP8 active by default; per-test toggle.
       — Takes configId; v1 only "IIci" succeeds. Other variants throw
         NotSupportedException("IIx variant not yet implemented") so
         the future configIds reserve the slot.
```

## Bus composition — MachineBuilder

```csharp
// Inside MacIIMachine.ctor for "IIci":
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.MC68000)   // MC68030 family — selected via CpuLevel below
    .Memory()
        .Ram(0x00000000, _config.RamSizeBytes - 1, "Main RAM")

        // ROM at $40000000 with MAME-style mirroring (legacy mask 0x0FF80000).
        // The IIci's ROM is 512 KB; the visible window stretches across
        // $40000000..$4FFFFFFF via mirroring.
        .ROM(0x40000000, 0x4FFFFFFF, "ROM")
            .LoadArray(romBytes)

        // Reset-time overlay — ROM also visible at $00000000 until first
        // ROM-area access disables it. The legacy implements
        // DisableOverlay() inside ReadMemory at MacIIciMemory.cs:204-209.
        // In the NuGet port this is a toggleable overlay on $00_0000.
        .Chip(_via1,    "VIA1")          // $50000000 + mirror at $50040000
        .Chip(_scc,     "SCC")           // $50004000 + write window $50016000
        .Chip(_scsi,    "MacSCSI")       // $50010000..$5001FFFF except ASC/SCC-write/SWIM
        .Chip(_scsiDrq, "SCSI-DRQ")      // $50006000..$50007FFF
        .Chip(_asc,     "ASC")           // $50014000..$50015FFF
        .Chip(_swim,    "SWIM1")         // $50016000..$50017FFF (overlaps SCC-write — verify chip-priority)
        .Chip(_rbv,     "RBV")           // $50024000..$50027FFF
    .Build();
bus.SetEndian(Endian.BigEndian);

// PMMU plug-in.
MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68030);
Mc68030Pmmu pmmu = new Mc68030Pmmu(cpu);
cpu.State.PhysicalBus = bus;
cpu.State.Translator  = pmmu;

// 68882 FPU.
MC68882 fpu = new MC68882();
fpu.AttachTo(cpu);

// Boot patches.
_bootPatches = new MacIIciBootPatches(cpu, bus, _ram);
```

Notes:

1. **SCC write window overlaps SWIM1.** The legacy
   `MacIIciMemory.cs:331` and `:363` both decode the same `$50016000`
   range — to SCC for SCC-write and to SWIM1 for floppy I/O. The
   resolution in legacy is: SCC handles `$50016000..$50017FFF` for
   read+write of the SCC, and SWIM1 lives at the same address but is
   probably never accessed because the ROM uses MAME-style mirrored
   decode. **Verify** by reading the legacy `WriteIO` switch order
   carefully — there's a high chance one of the two chips is actually
   at a different address and a comment got out of sync. **Stop and
   ask if the legacy is genuinely ambiguous.**
2. **VIA1 mirror at `$50040000`.** Legacy
   `MacIIciMemory.cs:330-331` remaps the alt window by subtracting
   `0x40000`. The new package needs an `OverlayDecoder`-shaped chip
   wrapper or two attaches with the same chip instance.
3. **MacSCSI register layout.** The legacy
   `MachineMacIIci.cs:172-174` sets `_scsi = new MacSCSI(0x50010000,
   0x5001FFFF, ...)` and toggles `UseIIciDecode = true` for stride-
   0x200 register decode. The NuGet `NCR5380` chip doesn't have that
   toggle today; **MacSCSI wraps NCR5380 with stride-0x200 decode**
   the same way `GappedAddressDecoder` wraps MOS6522VIA in the
   compact-Mac brief (`MacClassicMachine.cs:893-933`).
4. **RBV combines video + VIA2 functions.** It serves the 60.15 Hz
   VBL → VIA1 CA1 edge (legacy `MacIIciMemory.cs:108-116`), the
   pseudo-VIA2 interrupt register, AND the framebuffer base. Port
   it as a single `IMemoryDevice` chip in `Chips.Apple.Video.RBV`.

## CPU + PMMU plug-in wiring

```csharp
// IIci ctor:
MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68030);
Mc68030Pmmu pmmu = new Mc68030Pmmu(cpu);
cpu.State.PhysicalBus = bus;
cpu.State.Translator  = pmmu;
```

No FC=3 chip wrappers (PMMU registers live on CpuState and are
mutated by `PMOVE` handlers in `CPU.MC68K`). At reset, TC.E = 0
(translation disabled), so the reset vector reads physical
addresses through the bus — the PMMU only kicks in after the ROM
writes `PMOVE TC,...` with E=1.

## ROM loading

The IIci's 512 KB ROM has checksum `0x368CADFE`. Use
`MacRomLoader.TryLoadRomByChecksum(romsDir,
MacRomLoader.CHECKSUM_MAC_IIci, out byte[] data)` from the
already-shipped classic-Mac `MacRomLoader`.

**Decision point**: `MacRomLoader` currently lives in
`Machines.MacClassic`. Two options:
1. **Reference it from `Machines.MacII`** (creates a package-to-package
   dependency).
2. **Extract `MacRomLoader` into `Chips.Apple.Roms`** (or a new
   `Common.Roms.Apple` package) and reference from both machine
   packages.

Recommend option 2 for symmetry with the planned `Roms` separation,
but option 1 is acceptable for v1 if the user prefers minimum churn.

## NuBus dependency

The IIci has 3 NuBus slots (9, A, B). At boot the ROM probes each
slot by reading from `$F0000000+slot*0x1000000`. Each slot probe
runs a multi-million-cycle RAM-fill into the slot's address space.
Without backing memory at NuBus addresses, the fill stalls forever.

**Legacy resolution**: boot patch BP6 fires once per slot probe (3
times max) and redirects to the return address with D6=0 (PASS),
short-circuiting the fill. v1 keeps the BP6 equivalent.

**v2 future work**: build a real `Buses.NuBus` package that handles
slot address decoding and the slot-card discovery protocol. Then
BP6 can be removed. **Out of scope for this brief.**

## ADB dependency

The IIci uses ADB (Apple Desktop Bus) for keyboard + mouse via the
PIC1654S "modem" bridging VIA1 ORB bit-bang to the ADB bus. Legacy
chip files:
- `Emulated.HW/Apple/ADB/ADBBus.cs` (892 LOC) — the bus + device
  protocol state machine
- `Emulated.HW/Apple/ADB/ADBModem.cs` (435 LOC) — PIC1654S bit-bang
  translation

**Legacy resolution**: boot patch BP1 fires once at ROM+0x01224, skips
the JSR into CUDA init, fakes D0=0 (success), and sets MemSysLock
bit 0 = 1 so the Memory Manager uses 32-bit address mode.

v1 keeps the BP1 equivalent. v2 ports `ADBBus` + `ADBModem` to a real
chip and removes BP1. The host plumbs keyboard + mouse through the
ADB bus.

**Decide before starting v2**: does ADB belong in `Chips.Apple.ADB`
(chip-style) or in a new `Buses.ADB` (bus-style) per the planned
`nuget_buses_namespace_family` shape? If hosts will ever swap in
ADB devices from different machines (Mac SE/30, Apple IIgs, IIci),
`Buses.ADB` is the cleaner home.

## Display strategy

The IIci's built-in video lives inside the RBV chip. The
framebuffer base address comes from the ROM-managed low-memory
global `0x0824` (32-bit mode) or `0x02F4` (24-bit mode). The
display chip reads RAM bytes via a callback to render pixels.

Resolution depends on the connected monitor; the legacy defaults to
13" RGB (640×480). Per `MachineMacIIci.cs:163-165`,
`ScreenWidth = _mem.RBV.HorizontalResolution`,
`ScreenHeight = _mem.RBV.VerticalResolution`. The RBV chip carries
both dimensions.

`IGraphicsMachine.Display` returns the RBV instance once the chip
implements `IDisplayChip`. Inspection of the existing `MacVDC` chip
in `Chips.Apple.Video` shows the canonical shape.

## Variants — config-driven inside the `[Machine]` class

```csharp
[Machine(
    Id = "macii",
    DisplayName = "Macintosh II",
    FolderName = "MacintoshII",
    WindowTitle = "Macintosh II Emulator",
    Description = "Apple Macintosh II family — IIci (v1), IIx/IIcx/IIfx/IIsi/IIvi/IIvx/II (future). MC68020/030 + 68882, RBV/DAFB/Sonora video, NuBus.",
    Family = "MC68K",
    Vendor = "Apple",
    ScreenWidth = 640, ScreenHeight = 480,
    XFactor = 1, YFactor = 1,
    Tags = new[] { "apple", "macintosh", "macii", "maciici", "mc68030", "nubus", "color-mac" })]
[MediaDirectory(MachineMediaType.Disks,     "Disks",     "Floppy disk images")]
[MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk images (.img, .hfv)")]
public sealed class MacIIMachine : MachineBase, IGraphicsMachine, IInputMachine
{
    /// <summary>Default = IIci (the only currently-supported configId).</summary>
    public MacIIMachine() : this("IIci") { }

    public MacIIMachine(string configId)
        : base(BuildBus(configId), BuildCpu(configId))
    {
        MacIIVariant variant = MacIIVariant.ForConfigId(configId);
        if (variant != MacIIVariant.IIci)
            throw new NotSupportedException(
                $"Mac II variant '{configId}' resolved to {variant} which is not yet implemented in this package. " +
                $"Only IIci is supported in v1. Track future support in mac-ii-machine-port-briefing.md.");

        // PMMU.
        Mc68030Pmmu pmmu = new Mc68030Pmmu(_cpu);
        _cpu.State.PhysicalBus = _bus;
        _cpu.State.Translator  = pmmu;

        // Boot patches.
        _bootPatches = new MacIIciBootPatches(_cpu, _bus, _ram);
    }
}
```

## Boot patches — port verbatim from legacy

`MachineMacIIci.cs:258-407` is the source. **Lift the entire
ApplyBootPatches method into `BootPatches/MacIIciBootPatches.cs`
verbatim**, including the comment block at lines 46-104 documenting
each patch. The wiring:

```csharp
public sealed class MacIIciBootPatches
{
    public MacIIciBootPatches(MC68KCpu cpu, ISystemBus bus, byte[] ram) { ... }
    public bool Active { get; set; } = true;
    public void OnInstructionExecuted() { /* the 408-line block */ }
}
```

`MacIIMachine.Run()` calls `_bootPatches.OnInstructionExecuted()`
after every CPU step while `_bootPatches.Active`. Once all patches
exhaust their fire counts, `Active` flips to false and the call is
skipped.

**Per-patch unit tests** drive a fake CPU at the targeted PC with the
right register state and assert that the patch produces the
documented mutation. Each BP is ~30 lines including test, totalling
~250 lines of test code.

## Tests required

### Construction + variant rejection

```csharp
[TestFixture]
public class MacIIMachineVariantTests
{
    [Test]
    public void Construct_IIci_SucceedsAndPlugsPmmu()
    {
        MacIIMachine m = new MacIIMachine("IIci");
        Assert.That(m.Cpu, Is.Not.Null);
        Assert.That(m.Cpu.State.Translator, Is.InstanceOf<Mc68030Pmmu>());
        Assert.That(m.Cpu.State.PhysicalBus, Is.SameAs(m.Bus));
    }

    [TestCase("II")]
    [TestCase("IIx")]
    [TestCase("IIcx")]
    [TestCase("IIfx")]
    [TestCase("IIsi")]
    [TestCase("IIvi")]
    [TestCase("IIvx")]
    public void Construct_FutureVariant_Throws(string configId)
    {
        Assert.Throws<NotSupportedException>(() => new MacIIMachine(configId));
    }
}
```

### Per-patch unit tests

One fixture per patch (BP0..BP8). Each test:
1. Builds a `MacIIciBootPatches` instance pointed at a fake `MC68KCpu`.
2. Forces the CPU into the targeted PC + register state.
3. Calls `OnInstructionExecuted()` once.
4. Asserts the patch fired (state mutation observable) and the fire
   counter incremented.

### Mac IIci boot regression gate

```csharp
[TestFixture]
public class MacIIciBootTests
{
    [Test]
    [Timeout(180_000)]   // POST is slower than Sun POST — give it 3 minutes
    public void IIci_BootsToScrnBaseCapture_WhenRomAvailable()
    {
        byte[] rom = TryLoadIIciRomFromArchive();
        if (rom is null) Assert.Ignore("Mac IIci ROM (0x368CADFE) not in archive");

        MacIIMachine machine = new MacIIMachine("IIci");
        machine.LoadRom(rom);
        machine.Reset();

        // Run until ScrnBase low-memory global at $0824 is non-zero
        // (the ROM writes it after POST + display initialization).
        const long MaxInstructions = 50_000_000;
        long executed = 0;
        bool scrnBaseValid = false;
        while (executed < MaxInstructions && !scrnBaseValid)
        {
            executed += machine.Run(10_000);
            uint scrnBase = ReadBE32(machine.Bus, 0x0824);
            if (scrnBase > 0 && scrnBase < machine.RamBytes) scrnBaseValid = true;
        }
        Assert.That(scrnBaseValid, Is.True,
            $"Mac IIci PROM must write a valid ScrnBase within {MaxInstructions} instructions");
    }
}
```

### What you MUST NOT add as tests

- Tests that pin System 7 Finder behaviour — v1 doesn't get there.
- Tests that exercise SWIM real-disk reads — those need a faithful
  SWIM port (v2).
- Tests that drive ADB keyboard input — those need a faithful ADB
  port (v2).
- Tests that depend on a specific Mac ROM file path on the host —
  always check the archive directory and skip if absent.
- Tests that depend on the Avalonia host or any UI.

## Per-machine perf gate

Mirror the Sun-3 brief shape: 1 M-instruction perf gate, hard floor
`> 1_000_000 instr/sec` on the IIci boot inner loop with boot
patches active. Records to
`Nuget/RetroCore.Machines.MacII/perf/perf-history.jsonl`.

The boot-patches call adds ~20 ns/instruction overhead (branch +
PC compare). Verify that overhead doesn't tip the gate.

## What you can defer

- **Mac IIx / IIcx / IIfx / IIsi / IIvi / IIvx / II.** All listed as
  future variants in the enum; the ctor throws `NotSupportedException`.
- **Faithful ADB** (replaces BP1).
- **Faithful NuBus** (replaces BP6).
- **Faithful slow ROM checksum + RAM walk** (BP3 + BP5 — these are
  ~50 M-cycle delay loops the patches skip; running them honestly
  would push boot to 5+ minutes).
- **SWIM real disk reads** (replaces the lack-of-disk-source for the
  ROM after POST).
- **Mac IIci A/UX boot.**
- **Color framebuffer rendering quality** beyond a black background
  with screen text — the IIci's RBV supports 1/2/4/8/16-bit depths.
  v1 supports whatever the legacy supports today (review RBV.cs).
- **Audio output** from ASC. Stub-grade ASC is enough for POST.
- **Mac IIci CUDA protocol.** v1 BP1-skips it.

## What you MUST NOT defer

- **The RBV port.** Without RBV, the IIci ROM dies the first time it
  touches `$50024000` for VIA2-like interrupt setup. There's no
  shortcut — RBV is the largest chip dependency.
- **Boot patches BP0..BP8.** Without them, the IIci ROM hangs at
  DiagMon, the CUDA init, the slow checksum, the RAM walk, or the
  NuBus slot probes — each delay loop is millions of cycles long
  and the ROM never escapes.
- **`MacSCSI` wrapper around `NCR5380`.** The stride-0x200 register
  decode is required; the bare NCR5380 chip decodes consecutive
  bytes only.
- **VIA1 mirror at `$50040000`.** The ROM uses both windows.

## Honest unknowns to flag before committing

Survey first, then ask the user if any of these block progress:

1. **Decision: ADB as `Chips.Apple.ADB` vs `Buses.ADB`.** Affects
   the chip-port LLM's queue and the future Mac SE/30 integration
   (the SE/30 also uses ADB but through a different bridge —
   PIC1654S on IIci vs ADB-via-VIA-shift-register on SE/30; verify).
2. **Decision: `MacSCSI` as chip in `Chips.Apple.SCSI` vs machine-
   layer wrapper.** Symmetry argues for chip; reuse argues for chip
   too (other Mac II family members use the same NCR5380 wrapper).
3. **Decision: extract `MacRomLoader` to a shared package or
   package-to-package reference from MacII to MacClassic.** Both are
   defensible.
4. **RBV's pseudo-VIA2 interrupt model.** The legacy
   `MacIIciMemory.cs:104-116` wires the RBV's 60.15 Hz tick to VIA1
   CA1; verify the falling-edge / rising-edge convention against
   MAME (`src/mame/apple/rbv.cpp`).
5. **SCC write window vs SWIM1 address collision** at
   `$50016000..$50017FFF`. Read the legacy `WriteIO` switch
   carefully — one of the two addresses is probably wrong in the
   header comment, or they actually share the window and the
   higher-priority chip wins per access pattern.
6. **Whether `MacClassic`'s `LoadRom` overlay shape generalizes to
   the IIci.** The IIci ROM is 512 KB at `$40000000` with MAME-style
   mirroring (mirror mask `0x0FF80000`). The classic's
   `InstallOverlay` accepts a `(start, end)` range; the IIci needs
   that same shape plus the mirror. Verify `MachineBuilder.ROM(...)`
   handles the 256 MB mirror-window correctly, or extend it.
7. **PMMU enable timing.** Confirm the IIci ROM enables PMMU
   translation early in POST (within the first ~10 000 instructions);
   if it doesn't, the boot path is entirely physical and the
   `Mc68030Pmmu` is dormant. Either way, plug it in; the cost when
   `TC.E=0` is one branch per access.
8. **Whether the boot patches assume the legacy `Cpu680xx` register
   surface or the NuGet `MC68KCpu.State` surface.** The legacy uses
   `((Cpu680xx)cpu).NugetCpu.State.PC` (a pass-through to the same
   underlying CPU). The port simplifies to `_cpu.State.PC` directly.
   Verify the patches' register access patterns map 1:1.
9. **MAME cross-reference**: `src/mame/apple/maciici.cpp` +
   `src/mame/apple/rbv.cpp` per memory `reference_mame_location.md`.
   Read both before porting RBV.

## Stop and ask

- The MC68K + MOS + Zilog + Ncr test suite fails after any of your
  commits — the new code is wrong.
- The IIci boot test fails persistently and the PC at the hang
  doesn't match a documented BP target — there's a new boot patch
  needed, or a chip is misbehaving. Don't invent a new BP without
  user signoff.
- The IIci ROM file isn't in the archive AND the user wants IIci
  boot proven — that's an ROM-acquisition blocker, not an emulator
  bug.
- You find yourself wanting to subclass `ISystemBus` to make the
  $50040000 mirror or the stride-0x200 decode work. The answer is
  always "wrap the chip with an `IMemoryDevice` adapter", as
  `GappedAddressDecoder` does in the classic brief.
- The decision points listed in "Honest unknowns" #1, #2, #3 don't
  have an obvious answer — ask the user.

## Commit cadence

Long sequence because the chip ports are real work. A reasonable
14-commit plan:

1. `Chips.Apple: port AppleSoundChip from legacy` — `Chips.Apple/src/Sound/AppleSoundChip.cs` + tests
2. `Chips.Apple: port SWIM1 floppy controller from legacy` — also unblocks SE/30 + Classic
3. `Chips.Apple: port MacSCSI wrapper around NCR5380` — stride-0x200 decode + DRQ window
4. `Chips.Apple: port RBV (RAM-Based Video + VIA2)` — the big one. Verify VBL → VIA1 CA1 wiring.
5. `Chips.Apple: port ADBBus + ADBModem (PIC1654S)` — large port. OR `Buses.ADB` per decision #1.
6. `Machines.MacII: scaffold package skeleton` — empty csproj + sln + README + global.json.
7. `Machines.MacII: MacIIVariant enum + MacIIMachineConfig struct + ForConfigId resolver`
8. `Machines.MacII: MacIIMachine [Machine] class — IIci wiring only` — variants other than IIci throw NotSupportedException.
9. `Machines.MacII: port BP0..BP8 boot patches into MacIIciBootPatches with per-patch unit tests`
10. `Machines.MacII: wire boot patches into MacIIMachine.Run + add Active/inactive lifecycle`
11. `Machines.MacII: per-machine perf gate + variant tests`
12. `Machines.MacII: Mac IIci boot-to-ScrnBase regression test`
13. `Machines.MacII: README + CHANGELOG`
14. `Audit: verify legacy MachineMacIIci.cs faithfully ported — no semantic drift`

Status update after each commit — one-paragraph summary in chat:
what landed, test count + green/red, what's next. Don't push to
remote without explicit user authorization.

## Final deliverable

When you've completed the v1 scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across the new fixtures (RBV + ASC + SWIM1 + MacSCSI +
   ADB chip tests + variant smoke + per-patch + boot-to-ScrnBase +
   perf gate).
3. Mac IIci boot-to-ScrnBase result (PASS expected with all 8 patches
   active and a real IIci ROM in the archive).
4. Construction-only result for future variants (all throw
   NotSupportedException as designed).
5. Per-patch test results (all 9 patches assert their state mutations).
6. Perf gate measurement on the IIci boot loop.
7. Honest list of unknowns / blockers encountered.
8. Recommended next package / next port — likely faithful ADB
   replacing BP1, or faithful SWIM disk reads replacing the post-POST
   stall, or Mac IIx port (second active variant in the enum).

## Cross-references

- **Companion brief**: `DOCS/Architecture/mac-classic-machine-port-briefing.md`
  — compact Mac family (128/512/Plus/SE/SE30/Classic). Shares VIA,
  SCC, NCR5380, MacRTC, MacKeyboard, and now SWIM1.
- **Legacy machine wiring reference**:
  `Emulated.Machines/Apple/MacII/MachineMacIIci.cs` (432 lines) —
  source of truth for BP0..BP8 and CPU + memory + FPU wiring.
- **Legacy memory routing reference**:
  `Emulated.Machines/Apple/MacII/MacIIciMemory.cs` (546 lines) —
  read for the I/O address map; DO NOT lift its `: MachineMemory`
  shape (pre-Option-E pattern).
- **Legacy chip implementations** to port:
  - `Emulated.HW/Apple/Video/RBV.cs` (724 LOC)
  - `Emulated.HW/Apple/Sound/AppleSoundChip.cs` (422 LOC)
  - `Emulated.HW/Apple/FDD/SWIM/SWIM1Controller.cs` (160 LOC)
  - `Emulated.HW/Apple/ADB/ADBBus.cs` (892 LOC) + `ADBModem.cs` (435 LOC)
  - `Emulated.Machines/Apple/Machintosh/IO/MacSCSI.cs` (283 LOC)
- **Existing NuGet chip ports**:
  `src/CPU/RetroCore.CPU.MC68K/src/Mc68030Pmmu.cs`,
  `src/Chips/RetroCore.Chips.MOS/src/VIA/MOS6522/`,
  `src/Chips/RetroCore.Chips.Zilog/src/SCC/`,
  `src/Chips/RetroCore.Chips.Ncr/src/SCSI/NCR5380/`,
  `src/Chips/RetroCore.Chips.Apple/src/{Keyboard,RTC,Video,FDD/IWM}/`.
- **MAME cross-reference**: `src/mame/apple/maciici.cpp`,
  `src/mame/apple/rbv.cpp`, `src/mame/apple/macscsi.cpp`,
  `src/devices/sound/asc.cpp`, `src/devices/machine/swim1.cpp` per
  memory `reference_mame_location.md`.
- **TME has nothing relevant** — TME is 68K Sun, not Mac.
- **Memory entries to consult**: `feedback_never_subclass_isystembus`,
  `feedback_use_machinebuilder_for_all_machines`,
  `feedback_never_change_unit_tests`,
  `feedback_preserve_comments_on_migration`,
  `feedback_no_ilogger_use_purpose_built_logger`,
  `mac_se30_specs` (ADB context),
  `reference_mame_location` (RBV / IIci source paths).
