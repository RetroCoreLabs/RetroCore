# Sun-2 Machine Port — LLM Briefing

Self-contained brief for porting the Sun-2 machine family into the
RetroCoreLabs NuGet ecosystem. Read this end-to-end before writing
any code. The companion `sun3-machine-port-briefing.md` is the
canonical template — this brief reuses its shape and points at it for
shared mechanics.

> **Status when this brief was written (2026-05-16):** Sun2MMU is
> ported, perf-gated (~81 M translates/sec at 12.3 ns/translate), and
> on master at commit `bd7b09d94`. The Phase 1-3 Option E architecture
> is stable. Most Sun-2 chip dependencies are on master; remaining
> gaps are listed in §"Dependency status".

## Hard rules — non-negotiable

Same as `sun3-machine-port-briefing.md` §"Hard rules":

1. Use canonical `SystemBus` + `MachineBuilder` everywhere.
2. Preserve every comment verbatim from `Emulated.Machines/Sun/Sun2/`.
3. Never modify pre-existing unit tests to make this code compile.
4. No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`. Use
   `RetroCore.Common.Logger`.
5. No Claude / AI attribution in git commits.
6. Sun-2/120 boot to PROM is the regression gate (Sun-2/50 is a
   stretch — VMEbus variant may not yet boot in the legacy emulator;
   verify before committing).
7. Use PowerShell on Windows for builds.

## Skills required reading (in this order)

- `retrocore-cpu-mmu` — MMU plug-in pattern. Sun-2 uses Sun2MMU.
- `retrocore-machine-integration` — canonical machine pattern,
  `[Machine]` attribute, debugger wiring. **§"Layer 6 — Variant
  pattern" is the rule that puts this brief on the enum-variant track.**
- `retrocore-csharp` — coding standards.
- `retrocore-debugger-spaces` — DAP memory-space contract. Sun-2 does
  not need a specialized watchpoint manager.
- `sun3-machine-port-briefing.md` — the canonical Sun-machine
  template. This brief documents the deltas; Sun-3's brief covers
  the shape they share.

## What you're porting — variant table

**1 `[Machine]`-decorated class total** (`Sun2Machine`) covering 2
silicon variants via configId. Per
`retrocore-machine-integration` §"Layer 6", Sun-2/50 and Sun-2/120
share CPU + MMU + chip set + protection model; the only real
differences are the system bus type (VMEbus vs Multibus) and the
boot ROM image — both config-driven. Enum-variant pattern fits.

| configId | Model | Bus | Boot ROM | RAM default | Notes |
|---|---|---|---|---|---|
| `"50"`  | Sun-2/50  | VMEbus    | VME_Q     | 4 MB | Desktop, 5.25" disk + QIC tape. The 1983 debut model. |
| `"120"` | Sun-2/120 | Multibus  | Multi_10f | 4 MB | Multibus deskside — **default for `new Sun2Machine()`**. Boots NetBSD/SunOS in the legacy emulator (verify current status). |

Both: MC68010 @ 10 MHz, 24-bit VA via Sun2MMU, 4 MB RAM ceiling, bwtwo
mono framebuffer (66 Hz refresh), Z8530 keyboard/mouse/serial,
NCR5380 SCSI, 3C400 Ethernet, MM58167B RTC.

## Dependency status (as of 2026-05-16)

Sun-2 boot requires these chips. Most are on master:

| Chip | Package | Status |
|---|---|---|
| MC68010 CPU | `RetroCore.CPU.MC68K` (CpuLevel.M68010) | ✓ |
| Sun-2 MMU | `Chips.Sun.Sun2MMU` | ✓ shipped today (`bd7b09d94`) |
| Z8530 SCC | `Chips.Zilog.SCC.Z8530` | ✓ |
| NCR5380 SCSI silicon | `Chips.Ncr.NCR5380` | ✓ |
| 3C400 Ethernet silicon | `Chips.ThreeCom` | ✓ |
| MM58167B RTC | `Chips.NationalSemi` | ✓ |
| `Buses.SCSI` (canonical SCSI bus) | `RetroCore.Buses.SCSI` | ✓ |
| **SunBwTwo** monochrome framebuffer | `Chips.Sun` | ⏳ pending (needs "Path C compose pattern" per chip-port LLM) |
| **SunKeyboardMapper** | `Chips.Sun` | ⏳ pending |
| **SunSerialMouse** | `Chips.Sun` | ⏳ pending |
| **Sun-2 SCSI controller** (Sun wrapper around NCR5380) | `Chips.Sun` or `Devices.SCSI` | ⏳ pending |
| **SunOBIE** (Sun-2 wrapper around 3C400) | `Chips.Sun` | ⏳ pending |
| **EthernetE3C400** (Multibus 3C400 variant — already in legacy as separate file) | (assess vs Chips.ThreeCom) | ⏳ pending — could be config of the existing 3C400 chip |

When the four ⏳ pending chips land, this brief can fire. The
Sun-3/Sun-2 chip set overlaps significantly — anything ported for
Sun-3 (SunBwTwo, SunKeyboardMapper, SunSerialMouse) immediately
unblocks Sun-2.

## Package layout — one package, one `[Machine]` class

```
src/Machines/Sun/RetroCore.Machines.Sun2/
  RetroCore.Machines.Sun2.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Machines.Sun2.csproj
    docs/README.md
    Sun2MachineConfig.cs         ← struct + Sun2MachineVariant enum (2 entries)
    Sun2Machine.cs               ← sealed, [Machine] (Id="sun2")
                                   MC68010 + Sun2MMU + per-variant bus type
                                   selection (VMEbus / Multibus) + ROM swap
    Mmu/
      Sun2SegmapRegister.cs      ← IMemoryDevice, FC=3 SEGMAP chip wrapper
      Sun2PagemapRegister.cs     ← IMemoryDevice, FC=3 PGMAP chip wrapper
      Sun2ContextUserRegister.cs ← IMemoryDevice, FC=3 contextUser chip wrapper
      Sun2ContextSystemRegister.cs ← IMemoryDevice, FC=3 contextSystem chip wrapper
      Sun2IdpromChip.cs          ← IMemoryDevice, FC=3 IDPROM byte vector
      Sun2DiagRegister.cs        ← FC=3 diagnostic register (if needed for boot)
      Sun2BusErrRegister.cs      ← FC=3 bus-error latch (auto-clears on read)
    Roms/
      Sun2BootRomVme.cs          ← VME_Q boot ROM (Sun-2/50)
      Sun2BootRomMulti.cs        ← Multi_10f boot ROM (Sun-2/120)
  tests/
    RetroCore.Machines.Sun2.Tests.csproj
    Sun2MachineVariantTests.cs   ← exercises both configIds
    Sun2_120BootTests.cs         ← the regression gate fixture
    Mmu/
      ... one per chip wrapper ...
```

Two register-difference notes vs Sun-3's FC=3 layout:

1. **Sun-2 has TWO context registers** (contextUser, contextSystem)
   exposed at separate FC=3 byte addresses (`mmu_context` and
   `mmu_context_lo` per `HelperEnum.cs:30-31` in legacy). Sun-3
   collapsed to one. → Two chip wrappers, not one.
2. **Pagemap byte addressing is high-byte-first.** Legacy code at
   `Emulated.HW/Sun/MMU/Sun2/Sun2MMU.cs:329-340` decodes byte
   offset as `(address & 0x0F) - 0x00` mapping to high byte of PTE.
   Sun2MMU's `ReadPagemapByte` / `WritePagemapByte` helpers in
   `Chips.Sun` already match this; the chip wrapper just translates
   FC=3 byte-address → byte index.

## Class hierarchy (1 [Machine] class)

```
MachineBase                       (existing, Machines.Base)
 └── Sun2Machine    sealed, [Machine(Id="sun2", DisplayName="Sun-2")]
       — MC68010 + Sun2MMU plug-in
       — Takes configId ∈ {"50", "120"}; maps to Sun2MachineVariant;
         constructs from Sun2MachineConfig.ForVariant(...)
       — Per-variant: VMEbus vs Multibus selection drives ROM choice
         and any bus-specific device install in the MBMEM/MBIO spaces
       — PROM region at 0xEF0000 in OBIO space (verify in legacy)
       — Installs Z8530, NCR5380, MM58167B, 3C400 (or its Sun-2
         wrapper), SunBwTwo, SunKeyboardMapper, SunSerialMouse
       — Installs the 4-6 FC=3 chip wrappers in ControlSpace
```

Single class is correct per Layer 6: same chipset + same MMU +
config-driven differences (RAM size, bus type, ROM). No abstract
intermediate layer needed because there's no architecture-level
split inside Sun-2.

## Bus composition

```csharp
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.MC68000)              // MC68010 uses MC68000 family
    .Memory()
        .Space((int)Sun2MemorySpace.OBMEM, "OBMEM")
            .Ram(0x00000000, _config.RamSizeBytes - 1, "Main RAM")
            .ROM(0xEF0000, 0xEFFFFF, "PROM")
                .LoadArray(_promBytes)                  // per-variant ROM
            .Chip(_framebuffer, "BwTwo")               // bwtwo at TBD address — verify

        .Space((int)Sun2MemorySpace.OBIO, "OBIO")
            .Chip(_scc, "SCC")
            .Chip(_rtc, "RTC")                         // MM58167B
            .Chip(_idprom, "IDPROM")
            .Chip(_sunDevices, "SunDeviceRegisters")   // Enable / SysEnable / etc.

        .Space((int)Sun2MemorySpace.MBMEM, "MBMEM")
            // VMEbus or Multibus memory window — installed per variant.
            // For Sun-2/120 (Multibus): expansion RAM cards.
            // For Sun-2/50 (VMEbus): empty unless VME RAM card configured.

        .Space((int)Sun2MemorySpace.MBIO, "MBIO")
            // VMEbus or Multibus I/O — per-variant device install.
            // Both variants: NCR5380 SCSI controller, 3C400 Ethernet, etc.
            .Chip(_scsiController, "SCSI")
            .Chip(_ethernet, "Ethernet")

        .Space((int)Sun2MemorySpace.ControlSpace, "CTRL")
            .Chip(_segmap,         "Segmap")
            .Chip(_pagemap,        "Pagemap")
            .Chip(_contextUser,    "ContextUser")
            .Chip(_contextSystem,  "ContextSystem")
            .Chip(_diagRegister,   "Diag")
            .Chip(_busErrRegister, "BusErr")
    .Build();
```

Notes:

1. **`Sun2MemorySpace.ControlSpace`** — pick an int value > 3 (the
   bus-routing spaces) so the FC=3 chips don't collide. The Sun-3
   port used 7 for the same purpose; consistency suggests Sun-2 also
   uses 7. The space number is internal — DAP users target FC=3
   memory via `phys:` prefix with the appropriate physical address.
2. **MBIO device install differs per bus type.** Sun-2/120 puts
   Multibus devices at one set of addresses; Sun-2/50 puts VMEbus
   devices at another. The `Sun2MachineConfig` struct carries the
   bus-type flag; the ctor branches on it when installing the SCSI /
   Ethernet chips.
3. **`MMUSR` equivalent.** Sun-2 has no MMUSR-style status register
   (no PTEST instruction on the 68010). The Diag register fills a
   similar role for boot-time MMU debugging.

## CPU + MMU plug-in wiring

```csharp
MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68010);
Sun2MMU mmu = new Sun2MMU();

cpu.State.PhysicalBus = bus;
cpu.State.Translator  = mmu;

// Construct the FC=3 register chip wrappers — each holds a back-
// reference to the MMU so writes flow through public helpers on
// Sun2MMU (ReadSegmap / WriteSegmap / ReadPagemapByte /
// WritePagemapByte / ContextUser / ContextSystem properties).
_segmap         = new Sun2SegmapRegister(mmu);
_pagemap        = new Sun2PagemapRegister(mmu);
_contextUser    = new Sun2ContextUserRegister(mmu);
_contextSystem  = new Sun2ContextSystemRegister(mmu);
_diagRegister   = new Sun2DiagRegister();
_busErrRegister = new Sun2BusErrRegister();

// CPU clock: 10 MHz, but ClockSpeed = 0 because bwtwo VSYNC paces
// the run loop. cycles_pr_frame = 10_000_000 / 66 ≈ 151_515 for a
// 66 Hz refresh.
cpu.ClockSpeed = 0;
```

## The FC=3 chip wrappers — Sun-2 layout

Sun-2 control-space register format (from `Emulated.HW/Sun/MMU/Sun2/HelperEnum.cs:20-33`):

```
Register address bits [3:0]:
  0x0  pagemap_24  (PTE byte 0, bits 31:24)
  0x1  pagemap_16  (PTE byte 1, bits 23:16)
  0x2  pagemap_8   (PTE byte 2, bits 15:8)
  0x3  pagemap_0   (PTE byte 3, bits 7:0)
  0x4  segmentmap     (high byte — always 0 on Sun-2)
  0x5  segmentmap_lo  (low byte — PMEG number 0-255)
  0x6  context        (high byte — contextSystem)
  0x7  context_lo     (low byte — contextUser)
```

The high bits of the FC=3 address select the VPN (for PGMAP /
SEGMAP); the low 4 bits select the register. The Sun-3 layout uses
the upper 4 bits to select register class; Sun-2 uses the low 4
bits — **different from Sun-3, watch out when porting the chip
wrappers**.

Each chip wrapper is ~30 lines, calling Sun2MMU's public helpers.

## ROM loading

Two ROM images, one per bus type (`MachineSun2.cs:200` shows
`BootRomVersion.VME_Q` vs `Multi_10f`). Lift both byte arrays
from the legacy `Emulated.Machines/Sun/Sun2/ROMChips/` folder into
the new package's `Roms/` subdirectory. `Sun2MachineConfig.ForVariant`
selects which array gets `LoadArray()`-ed.

## Storage / disk

Sun-2 uses NCR5380 SCSI for both variants. The "Sun-2 SCSI controller"
wrapper (`Emulated.HW/Sun/SCSI/Sun2/`) is a Sun-2-specific board
sitting on top of NCR5380 — different DMA address layout from
Sun3SIBoard. Mount via `Buses.SCSI` per the canonical Sun-3 pattern;
controller IDs:

| Slot | Controller ID | Type |
|---|---|---|
| 0 | `scsi0` | Sun-2 SCSI disk (5.25" QIC tape on Sun-2/50) |

## Display, keyboard, mouse, network

Use Sun-3's wiring shape — `sun3-machine-port-briefing.md` §"Display,
keyboard, mouse, network" applies directly. **BwTwo framebuffer
address differs from Sun-3** — verify in legacy
`Emulated.Machines/Sun/Sun2/MachineSun2Memory.cs` (search for the
bwtwo install).

Ethernet: 3C400 wrapper is Sun-2-specific (SunOBIE).
EthernetE3C400.cs in legacy may be a 3C400 variant or config —
assess whether it's truly a separate silicon model or a
configuration of `Chips.ThreeCom.E3C400`. If it's the latter, no
new chip needed; just configure the existing one.

## Variants — configId-driven differences

```csharp
[Machine(
    Id = "sun2",
    DisplayName = "Sun-2",
    FolderName = "Sun2",
    WindowTitle = "Sun-2 Workstation Emulator",
    Description = "Sun-2 family (MC68010 + Sun-2 MMU, 24-bit VA). Variants: 50 (VMEbus desktop), 120 (Multibus deskside).",
    Family = "MC68K",
    Vendor = "Sun Microsystems",
    ScreenWidth = 1152, ScreenHeight = 900,
    XFactor = 1, YFactor = 1,
    Tags = new[] { "sun", "sun-2", "mc68010", "workstation" })]
[MediaDirectory(MachineMediaType.Disks, "Disks", "Sun disk images")]
[MediaDirectory(MachineMediaType.Roms,  "Roms",  "PROM images")]
public sealed class Sun2Machine : MachineBase
{
    /// <summary>Default = Sun-2/120 Multibus (the more capable model that boots NetBSD/SunOS in the legacy emulator).</summary>
    public Sun2Machine() : this("120") { }

    public Sun2Machine(string configId)
        : base(/* compose via MachineBuilder per variant; see body */)
    {
        Sun2MachineVariant variant = Sun2MachineConfig.ParseConfigId(configId);
        Sun2MachineConfig config = Sun2MachineConfig.ForVariant(variant);

        // Sun-2 specific wiring: Sun2MMU + FC=3 chip wrappers + bus-type-conditional install
        Sun2MMU mmu = new Sun2MMU();
        Cpu.State.PhysicalBus = Bus;
        Cpu.State.Translator  = mmu;
        InstallFc3ChipWrappers(mmu);
        InstallBusSpecificDevices(config.BusType);   // VMEbus vs Multibus per variant
    }
}
```

## Tests required

### Variant-driven smoke fixture

```csharp
[TestFixture]
public class Sun2MachineVariantTests
{
    [TestCase("50")]
    [TestCase("120")]
    public void Construction_BuildsBusAndCpuForEveryVariant(string configId)
    {
        Sun2Machine machine = new Sun2Machine(configId);
        Assert.That(machine.Bus, Is.Not.Null);
        Assert.That(machine.Cpu, Is.Not.Null);
        Assert.That(machine.Cpu.State.Translator, Is.InstanceOf<Sun2MMU>());
        Assert.That(machine.Cpu.State.PhysicalBus, Is.SameAs(machine.Bus));
    }

    [Test]
    public void Sun2_50_UsesVMEbus()
    {
        Sun2Machine machine = new Sun2Machine("50");
        Assert.That(machine.Config.BusType, Is.EqualTo(Sun2BusType.VMEbus));
    }

    [Test]
    public void Sun2_120_UsesMultibus()
    {
        Sun2Machine machine = new Sun2Machine("120");
        Assert.That(machine.Config.BusType, Is.EqualTo(Sun2BusType.Multibus));
    }

    [Test]
    public void Reset_LoadsInitialPcFromResetVector()
    {
        Sun2Machine machine = new Sun2Machine();   // default = "120"
        machine.Reset();
        // PROM at 0xEF0000 in OBIO. Reset vector at 0..7 reads SSP+PC.
        // After Reset(), PC must be inside the PROM region.
        Assert.That(machine.Cpu.State.PC, Is.InRange(0x00EF0000u, 0x00EFFFFFu));
    }
}
```

### FC=3 chip wrapper unit tests

One fixture per wrapper. Sun-2 has TWO context registers — make sure
the tests exercise that `Sun2ContextUserRegister` writes only
`ContextUser` (and vice versa for system). Easy to swap them
accidentally during the port — the chip wrapper test fixture is
where that bug catches.

### Sun-2/120 boot regression gate

```csharp
[TestFixture]
public class Sun2BootTests
{
    [Test]
    [Timeout(60_000)]
    public void Sun2_120_Boot_ReachesPromMonitor()
    {
        Sun2Machine machine = new Sun2Machine("120");
        machine.Reset();

        // Sun-2/120 PROM should print a "Sun Microsystems Sun-2/120"
        // banner via SCC channel A. The exact PC range where the
        // monitor loop sits has to be lifted from the legacy
        // emulator's trace logs — there's no boot-status memory
        // entry tracking Sun-2 today (see honest unknowns).
        const uint MonitorLow  = /* verify in legacy */;
        const uint MonitorHigh = /* verify in legacy */;
        bool reached = false;
        for (int i = 0; i < 200_000_000 && !reached; i++)
        {
            machine.Cpu.ExecuteOneSafe();
            if (machine.Cpu.State.PC >= MonitorLow
                && machine.Cpu.State.PC <= MonitorHigh)
            {
                reached = true;
            }
        }
        Assert.That(reached, Is.True,
            "Sun-2/120 PROM must reach the monitor loop within 200 M instructions");
    }

    [Test, Ignore("Sun-2/50 VMEbus boot status not verified — confirm legacy first")]
    public void Sun2_50_Boot_ReachesPromMonitor() { /* … */ }
}
```

## What you can defer

- **Color frame buffers** — Sun-2 had a `SunCgTwoBoard` VME color
  board (optional). Don't port it for the first pass; bwtwo is the
  console.
- **VMEbus expansion devices** beyond the on-board chipset.
- **Sun-2 Multibus expansion** beyond NCR5380 + 3C400.
- **Software TLB on Sun2MMU** — current implementation walks the
  table on every access; 81 M translates/sec on baseline hardware.
- **EthernetE3C400 vs Chips.ThreeCom.C3400 dedup.** If they're the
  same silicon at a different address, prefer reusing `Chips.ThreeCom`.

## Honest unknowns to flag

1. **Sun-2/120 current boot status.** No memory file tracks it (only
   Sun-3/60 and Sun-3x have boot-status entries). Read
   `MachineSun2.cs` for any `Logger.Log` landmarks the legacy emits
   during PROM boot; that's the source of truth for monitor PC range.

2. **Sun-2/50 VMEbus boot status.** Same — likely worse than 2/120
   in the legacy emulator. The variant test for "50" should be
   `[Ignore]` until verified.

3. **`EthernetE3C400.cs` legacy file** — is it a duplicate of
   `Chips.ThreeCom.E3C400`, or a Multibus-specific variant? Assess
   before deciding whether to port it as a new chip or reuse the
   shipped one with bus-type config.

4. **SunOBIE vs 3C400 layering.** SunOBIE is described in the chip-
   port LLM's queue as "Sun board wrapper, not silicon." Confirm
   what the Sun-2 OBIE wrapper actually does on top of the 3C400 —
   address decoding only, or DMA glue?

5. **BwTwo framebuffer base address on Sun-2.** Sun-3 puts it at
   `0xFE600000` (verified in `reference_sun_display_memmap.md`).
   Sun-2 uses a different OBMEM offset — read the legacy memory
   class for the answer.

6. **Sun-2 PROM base address.** Legacy says `0xEF0000` in some
   places and there's an `# if _map_rom_` block that special-cases
   OBIO page 0 to redirect to PROM at `0xEF_0000` in
   `Sun2MMU.cs:548-552`. Verify which is canonical for normal
   (post-boot) MMU translation vs the boot-mode redirect.

7. **`MachineSun2Memory.ISystemBus.cs`** — the current Sun-2 hybrid
   shape uses `MachineSun2Memory : ISystemBus`. The Option E
   migration replaces this entirely; the new `Sun2Machine` uses
   canonical `SystemBus` + `MachineBuilder` + plugged-in `Sun2MMU`.
   **None of the Pattern B code lifts forward.** The chip selection
   and addresses lift; the bus-class structure does not.

## Stop and ask

- The 1505 MC68K tests fail after any commit — code is wrong.
- The Sun-2/120 boot-to-monitor test fails and the cause isn't
  obvious in 30 minutes of investigation.
- A chip you need is still missing from `Chips.Sun` on master at
  the time you start.
- The Sun-2 PROM image format appears byte-swapped — the legacy's
  working format is the source of truth.
- You find yourself wanting to subclass `ISystemBus` to make
  anything work. The answer is always "use the canonical pattern."

## Commit cadence

7 commits, smaller than Sun-3's because there's only one variant
class and one architecture:

1. Package scaffolding (csproj, README, sln) — empty package builds.
2. `Sun2MachineConfig` struct + `Sun2MachineVariant` enum + `Sun2BusType` enum.
3. The FC=3 chip wrappers (6 of them — pagemap, segmap, contextUser, contextSystem, diag, buserr) + per-wrapper unit tests.
4. `Sun2Machine` sealed `[Machine]` class + `Sun2MachineVariantTests`.
5. ROM images (`Sun2BootRomVme.cs` + `Sun2BootRomMulti.cs`) — embedded byte arrays from legacy.
6. Sun-2/120 boot-to-monitor regression test.
7. Per-machine perf gate + README + CHANGELOG.

## Final deliverable

1. Table of commits with SHAs and one-line subjects.
2. Test count: per-variant smoke fixtures + chip wrapper tests + boot-to-monitor + perf gate.
3. Boot-to-monitor result for Sun-2/120 (passed / failed with explanation).
4. Boot-to-monitor result for Sun-2/50 (likely deferred; document why).
5. Perf gate measurement on Sun-2/120 boot loop.
6. Honest list of unknowns / blockers encountered.

## Cross-references

- Canonical Sun-machine template: `DOCS/Architecture/sun3-machine-port-briefing.md`
- Code-reviewer checklist (use after the port): `DOCS/Architecture/mmu-implementation-status.md` §"What new code reviewers should check"
- Variant info source of truth: `Emulated.Machines/Sun/Sun2/MachineSun2.cs:140-205`
- Legacy memory routing reference (do NOT lift its `: ISystemBus` shape): `Emulated.Machines/Sun/Sun2/MachineSun2Memory.cs`
- Sun2MMU translator (shipped): `src/Chips/RetroCore.Chips.Sun/src/Sun2MMU.cs` (commit `bd7b09d94`)
- Sun display memory map reference: `reference_sun_display_memmap.md` memory entry
- 68010 bus-error feedback: `feedback_68010_bus_error.md` memory entry
- Memory entries to consult: `feedback_never_subclass_isystembus.md`, `feedback_use_machinebuilder_for_all_machines.md`, `feedback_never_change_unit_tests.md`, and the new `nuget_buses_namespace_family.md` if the chip-port LLM's `Buses.SCSI` install pattern affects how the Sun-2 SCSI controller chip is wired.
