# Sun-3 / Sun-3x Machine Port — LLM Briefing

Self-contained brief for porting the Sun-3 and Sun-3x machine families
into the RetroCoreLabs NuGet ecosystem. Read this end-to-end before
writing any code. The companion skills and architecture docs cited
inline are authoritative — when this brief disagrees with a skill, the
skill wins.

> **Status when this brief was written (2026-05-16):** the Option E MMU
> architecture (Phases 1–3) is in master, Sun3MMU is ported and
> perf-gated at 80 M translations/sec on baseline hardware, and the
> Chips.Sun / Chips.Intersil / Chips.Mostek packages plus several
> vendor-generic chip packages (Chips.Amd, Chips.Ncr, Chips.Intel) are
> on master. Remaining gating chips (SunBwTwo, SunKeyboardMapper,
> SunSerialMouse, Sun3SIBoard, SunLance, possibly more) may or may not
> have landed by the time you start — survey the repo first.

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `MyMemory : ISystemBus`. No `SystemBusAdapter`. The MMU is plugged
   into the CPU via `cpu.State.Translator`, not built into the bus.
   See `retrocore-cpu-mmu` and `retrocore-machine-integration`.
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/Sun/Sun3/`. Datasheet citations, hardware
   references, Musashi cross-references, history all stay.
3. **Never modify the existing 1505 MC68K tests** to make this code
   compile. If a test would fail, the new code is wrong.
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`.
5. **No Claude / AI attribution in git commits.**
6. **Sun-3/60 boot to SunOS POST is the regression gate.** The legacy
   emulator boots SunOS today; the port must reach the same milestone
   before we declare Sun-3 done. Sun-3x is known to stop at 15/33 POST
   tests; that limitation can persist — don't burn the schedule
   trying to fix it during the port.
7. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d`.

## Skills required reading (read in this order)

- `retrocore-cpu-mmu` — the IAddressTranslator plug-in pattern, the
  per-machine playbook for Sun-3 / Sun-3x, software TLB notes,
  side-channel propagation (FC).
- `retrocore-machine-integration` — the canonical machine pattern,
  `[Machine]` attribute, debugger wiring, sound / display discovery,
  storage. The `>` callout above the canonical-pattern section
  explicitly directs MMU machines to `retrocore-cpu-mmu`.
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions.
- `retrocore-debugger-spaces` — DAP wire protocol for memory spaces
  and PIL contexts. Sun-3 does not need a specialized watchpoint
  manager (no PIL); the base manager filters by space automatically
  when the bus event carries the right space discriminator. Read this
  one so you know how the DAP server resolves a `phys:0x07000000`
  request to the OBIO space.
- `retrocore-cpu-test`, `retrocore-cpu-design` — apply per the
  relevant unit-test patterns.

## What you're porting — the variant table

The variant table is authoritative at
`Emulated.Machines/Sun/Sun3/Sun3MachineConfig.cs:104-145`. There are
**2 `[Machine]`-decorated classes total** (`Sun3Machine` and `Sun3xMachine`)
covering 9 silicon variants between them via configId. See
"Class hierarchy" below for the architectural rationale (it's the
enum-variant pattern per `retrocore-machine-integration` §"Layer 6").
Variant table:

All 7 Sun-3 variants are silicon configs of the single `Sun3Machine`
`[Machine]` class (MC68020 + Sun custom MMU, 28-bit VA, PROM at
`0x0FEF0000`). User selects via `new Sun3Machine(configId)`:

| configId | CPU | RAM default | IDPROM | Notes |
|---|---|---|---|---|
| `"50"`  | 68020 @ 16.67 | 8 MB  | 0x12 | Desktop, no VME |
| `"60"`  | 68020 @ 16.67 | 24 MB | 0x17 | Desktop, no VME — **default for `new Sun3Machine()`, boots SunOS today** |
| `"75"`  | 68020 @ 16.67 | 16 MB | 0x11 | Desktop + VME |
| `"110"` | 68020 @ 16.67 | 16 MB | 0x14 | Desktop + VME |
| `"140"` | 68020 @ 16.67 | 16 MB | 0x11 | Carrera deskside |
| `"160"` | 68020 @ 25    | 16 MB | 0x11 | Carrera deskside |
| `"260"` | 68020 @ 25    | 16 MB | 0x13 | VME rackmount |

All 2 Sun-3x variants are silicon configs of the single `Sun3xMachine`
`[Machine]` class (MC68030 + integrated PMMU, 32-bit VA, PROM at
`0xFEFE0000`). User selects via `new Sun3xMachine(configId)`:

| configId | CPU | RAM default | IDPROM | Notes |
|---|---|---|---|---|
| `"3x80"`  | 68030 @ 20 | 16 MB | 0x42 | Hydra desktop. Clock at EEPROM+0x7F8 |
| `"3x460"` | 68030 @ 33 | 32 MB | 0x41 | Pegasus VME. pa_CLOCK 0x64002000 |

The 28 / 32-bit VA difference, the different PROM bases, the
different IDPROM bytes, and the **different MMU implementations**
(Sun3MMU custom segmap/pagemap vs Mc68030Pmmu on-chip) are why we
split at the `Sun3Machine` / `Sun3xMachine` layer.

## Package layout — one package, two `[Machine]` classes

ONE package covers both families because they share many chips
(Z8530 SCC, Intersil7170 for Sun-3 / Mostek48T02 for Sun-3x clocks,
Sun keyboard / mouse / framebuffer, etc.). Per the
`retrocore-machine-integration` skill §"Layer 6 — Variant pattern",
the **enum-variant** shape applies inside each architecture family
because the within-family models differ only in config-driven
tunables (RAM, clock, IDPROM byte, VME presence). The 28-bit-vs-
32-bit VA split between Sun-3 and Sun-3x is a real architectural
difference, so those two families remain separate `[Machine]`
classes — host UI gets one entry per family ("Sun-3", "Sun-3x"),
user picks the within-family model via a `configId` string.

```
src/Machines/Sun/RetroCore.Machines.Sun3/
  RetroCore.Machines.Sun3.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Machines.Sun3.csproj
    docs/README.md
    Sun3MachineConfig.cs         ← struct + Sun3MachineVariant enum (9 entries),
                                   lifted from Emulated.Machines/Sun/Sun3/
    Sun3MachineBase.cs           ← abstract: shared across Sun-3 + Sun-3x
                                   (Z8530, IDPROM, BwTwo, Lance, SCSI, ROM probe)
    Sun3Machine.cs               ← sealed, [Machine] (Id="sun3")
                                   MC68020 + Sun3MMU, 7 configId variants
    Sun3xMachine.cs              ← sealed, [Machine] (Id="sun3x")
                                   MC68030 + Mc68030Pmmu, 2 configId variants
    Mmu/
      Sun3SegmapRegister.cs      ← IMemoryDevice, FC=3 SEGMAP chip wrapper
      Sun3PagemapRegister.cs     ← IMemoryDevice, FC=3 PGMAP chip wrapper
      Sun3ContextRegister.cs     ← IMemoryDevice, FC=3 CONTEXT chip wrapper
      Sun3EnableRegister.cs      ← IMemoryDevice + boot-mode redirect gate
      Sun3IdpromChip.cs          ← IMemoryDevice, FC=3 IDPROM byte vector
    Roms/
      Sun3BootRom.cs             ← lifted from legacy ROMChips/Sun3BootRom.cs
  tests/
    RetroCore.Machines.Sun3.Tests.csproj
    Sun3MachineBaseTests.cs
    Sun3MachineVariantTests.cs   ← exercises each of the 7 Sun-3 configIds
    Sun3xMachineVariantTests.cs  ← exercises each of the 2 Sun-3x configIds
    Sun3_60BootTests.cs          ← the regression gate fixture
    Mmu/
      Sun3SegmapRegisterTests.cs
      ... one per chip wrapper ...
```

## Class hierarchy (3 classes, not 12)

```
MachineBase                                    (existing, Machines.Base)
 └── Sun3MachineBase            abstract
      │   — Shared across both families: Z8530 SCC wiring, IDPROM,
      │     keyboard / mouse routing, BwTwo framebuffer, Lance
      │     Ethernet, SCSI controller attach, ROM probe. Holds the
      │     SystemBus + 68K CPU instance. Takes a Sun3MachineConfig
      │     struct in the ctor so the per-variant tunables flow
      │     through (RAM size, clock, IDPROM byte, VME flag, PROM
      │     base/size).
      │
      ├── Sun3Machine            sealed, [Machine(Id="sun3", DisplayName="Sun-3")]
      │     — Installs Sun3MMU (from Chips.Sun) as cpu.State.Translator.
      │     — Installs the four FC=3 register chip wrappers
      │       (Sun3SegmapRegister, Sun3PagemapRegister,
      │       Sun3ContextRegister, Sun3EnableRegister) in
      │       Sun3MemorySpace.ControlSpace.
      │     — PROM region 0x0FEF0000..0x0FEFFFFF (64 KB).
      │     — Boot-mode redirect logic via Sun3EnableRegister.
      │     — Takes configId ∈ {"50","60","75","110","140","160","260"};
      │       maps to Sun3MachineVariant; constructs from
      │       Sun3MachineConfig.ForVariant(...).
      │
      └── Sun3xMachine           sealed, [Machine(Id="sun3x", DisplayName="Sun-3x")]
            — Installs Mc68030Pmmu (from CPU.MC68K) as cpu.State.Translator.
            — No FC=3 register chip wrappers (PMMU registers are CPU
              control registers managed by PMOVE instruction handlers).
            — PROM region 0xFEFE0000..0xFEFFFFFF (128 KB).
            — PMMU-disabled-at-reset means early boot is direct
              physical (the translator's MMU-disabled fast path).
            — Takes configId ∈ {"3x80","3x460"}; maps to
              Sun3MachineVariant; constructs from
              Sun3MachineConfig.ForVariant(...).
```

Two `[Machine]`-decorated classes — Sun-3 and Sun-3x — because the
real hardware split between them is architecture-level (different
CPU, different MMU, different PROM base, different VA width). The
within-family variants are all config-driven, so the enum-variant
pattern applies inside each: pass a configId string and the
`Sun3MachineConfig` struct does the rest.

Host UI gets two clearly-named entries; user picks "Sun-3/60" or
"Sun-3x/80" from a variant dropdown the host catalogue surfaces
from the `Sun3MachineVariant` enum.

## Bus composition — MachineBuilder for both families

```csharp
// Inside Sun3MachineBase.ctor:
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.MC68020)   // override to MC68030 in Sun3xMachine
    .Memory()
        // Memory spaces from Sun3MemorySpace enum (Chips.Sun):
        .Space((int)Sun3MemorySpace.OBMEM, "OBMEM")
            .Ram(0x00000000, _config.RamSizeBytes - 1, "Main RAM")
            .ROM(_config.PromBase, _config.PromBase + _config.PromSize - 1, "PROM")
                .LoadArray(promBytes)
            .Chip(_framebuffer, "BwTwo")   // memory-mapped at 0xFE600000 etc.

        .Space((int)Sun3MemorySpace.OBIO, "OBIO")
            .Chip(_scc2,   "SCC2")          // keyboard / mouse
            .Chip(_scc3,   "SCC3")          // serial console
            .Chip(_idprom, "IDPROM")
            .Chip(_clock,  "Clock")          // Intersil7170 (Sun-3) or Mostek48T02 (Sun-3x)
            .Chip(_lance,  "Lance")          // SunLance Ethernet
            .Chip(_si,     "SCSI")           // Sun3SIBoard (NCR5380 wrapper)

        .Space((int)Sun3MemorySpace.ControlSpace, "CTRL")
            // Sun-3 only — the four FC=3 register chips. Sun3xMachine
            // does NOT install these (PMMU instead).
            .Chip(_segmap,  "Segmap")
            .Chip(_pagemap, "Pagemap")
            .Chip(_context, "Context")
            .Chip(_enable,  "Enable")

        .Space((int)Sun3MemorySpace.VME_D16, "VME16")
            // VME bus 16-bit data — installed per variant when HasVmeSlots

        .Space((int)Sun3MemorySpace.VME_D32, "VME32")
            // VME bus 32-bit data — installed per variant when HasVmeSlots
    .Build();
```

Notes:

1. **OBMEM RAM size comes from `Sun3MachineConfig.RamSizeBytes`** —
   different per variant (8 MB / 16 MB / 24 MB / 32 MB).
2. **PROM region** differs between Sun-3 (`0x0FEF0000..0x0FEFFFFF`,
   64 KB) and Sun-3x (`0xFEFE0000..0xFEFFFFFF`, 128 KB). The base /
   size come from `Sun3MachineConfig.PromBase` / `PromSize`.
3. **ControlSpace is Sun-3 only.** Sun-3x's PMMU registers (TC, SRP,
   CRP, ITT0/1, MMUSR) live on `CpuState` and are mutated by PMOVE
   instruction handlers in the MC68K NuGet — no chip wrappers needed.
4. **The fifth potential space `Sun3MemorySpace.ControlSpace = 7`**
   doesn't clash with the four PTE-encoded spaces (0–3). It's a
   bus-only routing channel for FC=3 accesses.

## CPU + MMU plug-in wiring

```csharp
// Sun3Machine.ctor (the MC68020 family):
MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68020);
Sun3MMU mmu = new Sun3MMU();

cpu.State.PhysicalBus = bus;
cpu.State.Translator  = mmu;

// Construct the four FC=3 chip wrappers — each holds a back-reference
// to the MMU so writes flow through the public helpers exposed on
// Sun3MMU (ReadSegmap / WriteSegmap / ReadPagemapByte / WritePagemapByte
// / Context property).
_segmap  = new Sun3SegmapRegister(mmu);
_pagemap = new Sun3PagemapRegister(mmu);
_context = new Sun3ContextRegister(mmu);
_enable  = new Sun3EnableRegister();   // owns the Enable register state

// Wire BwTwo's VSYNC for display events. Chip ticking is automatic via
// MachineBuilder.RegisterScheduledChip — DO NOT add a Cpu_OnClockOut
// handler that manually calls bwtwo.Tick() / scc.Tick() / scsi.Tick();
// see retrocore-machine-integration §"Layer 7" and the anti-pattern
// list there.
```

```csharp
// Sun3xMachine.ctor (the MC68030 family):
MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68030);
Mc68030Pmmu pmmu = new Mc68030Pmmu(cpu);   // back-reference to CPU for CpuState access

cpu.State.PhysicalBus = bus;
cpu.State.Translator  = pmmu;

// No ControlSpace chip wrappers — PMMU registers live on CpuState
// and are mutated by PMOVE handlers inside CPU.MC68K.
```

## The four FC=3 chip wrappers — Sun-3 only

Each is a small `IMemoryDevice` (15–40 lines) that translates FC=3
control-space byte reads / writes into calls on Sun3MMU's public
helpers. Reference for the FC=3 register format:
`Emulated.HW/Sun/MMU/Sun3/HelperEnum.cs:14-115`. The four register
types are selected by the upper 4 bits of the 32-bit FC=3 address.

### Sun3SegmapRegister — type 0x2

- Address range: `0x20000000..0x2FFFFFFC` (mod 4-byte for the 8-bit segmap value)
- On read: `byte v = mmu.ReadSegmap(address & 0x0FFFFFFC); return v;`
- On write: `mmu.WriteSegmap(address & 0x0FFFFFFC, value);`

### Sun3PagemapRegister — type 0x1

- Address range: `0x10000000..0x1FFFFFFF` (byte-addressed within a 32-bit PTE)
- On read: `return mmu.ReadPagemapByte(address);`
- On write: `mmu.WritePagemapByte(address, value);`

### Sun3ContextRegister — type 0x3

- Address range: `0x30000000..0x30000003`
- On read: `return mmu.Context;`
- On write: `mmu.Context = value;` (the property masks to 3 bits)

### Sun3EnableRegister — type 0x4 + the boot-mode redirect

This one is **the only chip that owns Sun-specific state** beyond
the MMU itself. It holds the 8-bit Enable register (per
`EnableFlags` enum at `HelperEnum.cs:104-115`):

```
bit 7  NOTBOOT     — when 0, FC=6 supervisor-program fetches bypass MMU to PROM
bit 6  FPP         — floating-point present
bit 5  SDVMA       — DVMA enable
bit 4  CACHE       — instruction cache enable
bit 3  VIDEO       — video subsystem enable
bit 2  COPY        — block copy enable
bit 1  FPA         — floating-point accelerator
bit 0  DIAG        — diagnostic mode
```

- Address range: `0x40000000..0x40000003`
- On read: return the packed byte
- On write: store the byte; the machine's CPU-fetch path consults
  the NOTBOOT bit to decide whether to redirect

**Where the boot-mode redirect lives:** NOT in the MMU. The MMU
sees an FC=6 instruction fetch and tries to translate it. For the
redirect to work, the MACHINE has to short-circuit the access
BEFORE it reaches the MMU. Two clean ways to do this:

**Option (a)** — install the PROM in OBMEM at its real physical
location and let the bus dispatch handle it. When boot mode is
active, the machine's startup logic preloads page-table entries
that translate the PC range to the PROM range. Then normal
translation works. The Enable register's NOTBOOT bit is the gate
that controls whether those bootstrap PTEs are valid.

**Option (b)** — override the CPU's MemoryAccess path with a
machine-specific pre-translation hook that checks NOTBOOT and FC=6
before calling `Translator.Translate`. This means subclassing
something or adding a callback on CpuBase — both are off-pattern.

**Use Option (a).** It keeps the MMU and the CPU clean. The Sun-3
machine's `Reset()` populates segmap context 0 with the PMEG that
maps PC=PROM-base, and the Enable register's NOTBOOT clear simply
locks the segmap so PROM code can't change it until ready. Confirm
this approach by reading
`Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs` and the comment
block at line 902 in `MachineSun2Memory.cs` which describes the
analogous Sun-2 mechanism.

### Sun3IdpromChip — type 0x0

- Address range: `0x00000000..0x000007FF` (within FC=3)
- Returns 32 bytes of IDPROM data: machine type, MAC address, serial
  number, etc. The first byte is the `IdpromMachineType` from the
  variant config (`Sun3MachineConfig.IdpromMachineType`).
- Format is documented in
  `Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs` (search for
  IDPROM). 32 bytes total, byte 0 = type, bytes 1–3 = machine
  flavor, byte 31 = checksum, MAC address at bytes 16–21.
- Each variant supplies its IDPROM via the resolved `Sun3MachineConfig` struct.

## ROM loading

The Sun-3 PROM image is 6,200 lines of data in
`Emulated.Machines/Sun/Sun3/ROMChips/Sun3BootRom.cs`. Lift the
embedded byte array into `Roms/Sun3BootRom.cs` in the new package.
The variants share one ROM image for Sun-3 family; Sun-3x ships its
own image (verify in legacy code — look for separate Sun3x ROM
class).

ROM loading order during ctor:

1. Build the SystemBus with the PROM region declared but loaded
   from a byte array.
2. Construct the CPU.
3. Plug in the MMU.
4. Call `cpu.Reset()` AFTER the ROM is in place — Reset reads the
   initial SSP and PC from the reset vector at VA `0xFEF0000` /
   `0xFEFE0000` per Motorola spec, which is satisfied by the PROM.

## Storage / disk

Sun-3 uses NCR5380 SCSI via the Sun3SIBoard wrapper (`Chips.Sun`).
Mount via `StorageManager` per the storage contract at
`src/docs/storage.md`. Controller IDs:

| Slot | Controller ID | Type |
|---|---|---|
| 0 | `scsi0` | Sun-3 SCSI disk |
| 1 | `scsi1` | second SCSI disk if present |

The Sun3SIBoard chip wrapper handles DMA into OBMEM directly through
`SystemBus.WritePhysical32` — no extra machine logic needed beyond
attaching the storage backend.

## Display, keyboard, mouse, network

Reference Sun-2 (`Emulated.Machines/Sun/Sun2/MachineSun2.cs`) for
the analogous wiring shape. Specifically:

- **Display**: BwTwo at OBMEM `0xFE600000` (Sun-3) /
  `0xFE800000` (Sun-3x). Verify both addresses against the legacy
  config. Cgfour/cgthree/cgsix are optional second framebuffers
  installed when `Sun3MachineConfig.HasColorDisplay /
  HasCgSixDisplay` is set.
- **Keyboard / mouse**: Sun keyboard on SCC2 channel A,
  Sun3-shape mouse on SCC2 channel B. The SunKeyboardMapper and
  SunSerialMouse chips are character / stream devices that bridge
  host UI input into the SCC. Wire via `ConnectionManager` per
  `feedback_*` memory entries.
- **Network**: SunLance at OBIO `0xFA000000` (verify). Optional
  per machine — disable when the user runs without networking.
- **Audio**: none on Sun-3.

## Variants — config-driven inside each `[Machine]` class

Each of the two `[Machine]` classes takes a `configId` string ctor
parameter that selects the variant via `Sun3MachineConfig.ParseConfigId`,
mirroring the MacClassic + Apple II + Tiki-100 shape. Default = the
canonical model for the family ("60" for Sun-3, "3x80" for Sun-3x).

```csharp
[Machine(
    Id = "sun3",
    DisplayName = "Sun-3",
    FolderName = "Sun3",
    WindowTitle = "Sun-3 Workstation Emulator",
    Description = "Sun-3 family (MC68020, Sun custom MMU). Variants: 50, 60, 75, 110, 140, 160, 260.",
    Family = "MC68K",
    Vendor = "Sun Microsystems",
    ScreenWidth = 1152, ScreenHeight = 900,
    XFactor = 1, YFactor = 1,
    Tags = new[] { "sun", "sun-3", "mc68020", "workstation" })]
[MediaDirectory(MachineMediaType.Disks, "Disks", "Sun disk images")]
[MediaDirectory(MachineMediaType.Roms,  "Roms",  "PROM images")]
public sealed class Sun3Machine : Sun3MachineBase
{
    /// <summary>Default = Sun-3/60 (the model that boots SunOS in the legacy emulator).</summary>
    public Sun3Machine() : this("60") { }

    /// <summary>Construct a Sun-3 with the given variant configId. See <see cref="Sun3MachineConfig.ValidConfigIds"/>.</summary>
    public Sun3Machine(string configId)
        : base(Sun3MachineConfig.ForVariant(Sun3MachineConfig.ParseConfigId(configId)))
    {
        if (Config.IsSun3x)
            throw new ArgumentException(
                $"configId '{configId}' resolved to a Sun-3x variant; use Sun3xMachine instead.",
                nameof(configId));

        // Sun-3 specific wiring: Sun3MMU + 4 FC=3 chip wrappers + boot-mode redirect.
        Sun3MMU mmu = new Sun3MMU();
        Cpu.State.PhysicalBus = Bus;
        Cpu.State.Translator  = mmu;
        InstallFc3ChipWrappers(mmu);
    }
}

[Machine(
    Id = "sun3x",
    DisplayName = "Sun-3x",
    FolderName = "Sun3x",
    WindowTitle = "Sun-3x Workstation Emulator",
    Description = "Sun-3x family (MC68030, integrated PMMU). Variants: 3x80 (Hydra), 3x460 (Pegasus).",
    Family = "MC68K",
    Vendor = "Sun Microsystems",
    ScreenWidth = 1152, ScreenHeight = 900,
    XFactor = 1, YFactor = 1,
    Tags = new[] { "sun", "sun-3x", "mc68030", "pmmu", "hydra", "pegasus", "workstation" })]
[MediaDirectory(MachineMediaType.Disks, "Disks", "Sun disk images")]
[MediaDirectory(MachineMediaType.Roms,  "Roms",  "PROM images")]
public sealed class Sun3xMachine : Sun3MachineBase
{
    /// <summary>Default = Sun-3x/80 Hydra (the more common Sun-3x model).</summary>
    public Sun3xMachine() : this("3x80") { }

    public Sun3xMachine(string configId)
        : base(Sun3MachineConfig.ForVariant(Sun3MachineConfig.ParseConfigId(configId)))
    {
        if (!Config.IsSun3x)
            throw new ArgumentException(
                $"configId '{configId}' resolved to a Sun-3 (non-3x) variant; use Sun3Machine instead.",
                nameof(configId));

        // Sun-3x specific: Mc68030Pmmu, no FC=3 chip wrappers.
        Mc68030Pmmu pmmu = new Mc68030Pmmu(Cpu);
        Cpu.State.PhysicalBus = Bus;
        Cpu.State.Translator  = pmmu;
    }
}
```

Notes:

- The `[Machine]` attribute's `DisplayName` is "Sun-3" / "Sun-3x" —
  the host catalogue surfaces ONE entry per architecture. The
  catalogue UI offers a variant chooser populated from
  `Sun3MachineConfig.ValidConfigIds` filtered by family. (Hosts that
  don't have variant UX yet just default to the canonical model.)
- Each ctor cross-validates the configId — passing a Sun-3 model id
  to Sun3xMachine (or vice versa) throws at construction. The
  `IsSun3x` flag on the config struct is the discriminator.
- Per-variant tunables (RAM size, clock, IDPROM byte, PROM base,
  HasVmeSlots) flow through `Sun3MachineConfig` to the base — the
  same config struct that already exists in
  `Emulated.Machines/Sun/Sun3/Sun3MachineConfig.cs`. Lift verbatim
  into the new package.
- The `Sun3MachineConfig` struct + `Sun3MachineVariant` enum MUST
  live in the `Machines.Sun3` package (not in `Chips.Sun`) because
  they're machine-port concerns, not chip concerns.

This is the **enum-variant** pattern per
`retrocore-machine-integration` §"Layer 6 — Variant pattern" — the
Sun-3 within-family models differ only in RAM / clock / IDPROM /
VME-flag (config-driven), so a single class with a configId string
is the right shape. The Sun-3 ↔ Sun-3x split happens at the
`[Machine]` class level because the architecture genuinely differs
(CPU + MMU + PROM base + VA width).

## Tests required

Minimum test fixtures per the canonical-pattern + the regression
gate:

### Variant-driven smoke fixtures (one per family)

```csharp
[TestFixture]
public class Sun3MachineVariantTests
{
    [TestCase("50")]  [TestCase("60")]  [TestCase("75")]  [TestCase("110")]
    [TestCase("140")] [TestCase("160")] [TestCase("260")]
    public void Construction_BuildsBusAndCpuForEveryVariant(string configId)
    {
        Sun3Machine machine = new Sun3Machine(configId);
        Assert.That(machine.Bus, Is.Not.Null);
        Assert.That(machine.Cpu, Is.Not.Null);
        Assert.That(machine.Cpu.State.Translator, Is.InstanceOf<Sun3MMU>(),
            "every Sun-3 variant must plug in Sun3MMU");
        Assert.That(machine.Cpu.State.PhysicalBus, Is.SameAs(machine.Bus));
    }

    [Test]
    public void Construction_RejectsSun3xConfigId()
    {
        Assert.Throws<ArgumentException>(() => new Sun3Machine("3x80"));
    }

    [TestCase("60", 24u * 1024 * 1024)]   // Sun-3/60 ships 24 MB
    [TestCase("50", 8u  * 1024 * 1024)]   // Sun-3/50 ships 8 MB
    public void Construction_ResolvesRamSizeFromVariant(string configId, uint expected)
    {
        Sun3Machine machine = new Sun3Machine(configId);
        Assert.That(machine.Config.RamSizeBytes, Is.EqualTo(expected));
    }

    [Test]
    public void Reset_LoadsInitialPcFromResetVector_DefaultVariant()
    {
        Sun3Machine machine = new Sun3Machine();   // default = "60"
        machine.Reset();
        // Reset SSP at 0x0FEF0000, PC at 0x0FEF0004 per Motorola spec.
        // PC must land inside the Sun-3 PROM region.
        Assert.That(machine.Cpu.State.PC, Is.InRange(0x0FEF0000u, 0x0FEFFFFFu));
    }
}

[TestFixture]
public class Sun3xMachineVariantTests
{
    [TestCase("3x80")]
    [TestCase("3x460")]
    public void Construction_BuildsBusAndCpuForEveryVariant(string configId)
    {
        Sun3xMachine machine = new Sun3xMachine(configId);
        Assert.That(machine.Cpu.State.Translator, Is.InstanceOf<Mc68030Pmmu>(),
            "every Sun-3x variant must plug in Mc68030Pmmu");
    }

    [Test]
    public void Construction_RejectsSun3ConfigId()
    {
        Assert.Throws<ArgumentException>(() => new Sun3xMachine("60"));
    }
}
```

### FC=3 chip wrapper unit tests

One test fixture per wrapper, each covering:
- read / write round-trip
- correct dispatch via the upper 4 bits of the address
- correct interaction with the underlying Sun3MMU helper

### Sun-3/60 boot-to-POST regression gate

```csharp
[TestFixture]
public class Sun3BootTests
{
    [Test]
    [Timeout(60_000)]   // PROM should reach POST in well under 60s
    public void Sun3_60_Boot_ReachesPostMainInit()
    {
        Sun3Machine machine = new Sun3Machine("60");   // the default configId
        machine.Reset();

        // Run the CPU until either PC enters the post_main_init range
        // or we time out / loop.
        const uint PostMainInitLow  = /* lift from legacy boot status memory */;
        const uint PostMainInitHigh = /* idem */;
        bool reached = false;
        for (int i = 0; i < 200_000_000 && !reached; i++)
        {
            machine.Cpu.ExecuteOneSafe();
            if (machine.Cpu.State.PC >= PostMainInitLow
                && machine.Cpu.State.PC <= PostMainInitHigh)
            {
                reached = true;
            }
        }
        Assert.That(reached, Is.True,
            "Sun-3/60 PROM must reach post_main_init within 200 M instructions");
    }
}
```

The exact PC range comes from the same Ghidra analysis that produced
the Sun-4 boot milestone table in `retrocore-machine-integration`
SPARC section. For Sun-3 specifically, consult
`Emulated.Machines/Sun/Sun3/MachineSun3.cs` for any `Logger.Log`
landmarks the legacy emulator already emits during PROM boot.

### What you MUST NOT add as tests

- Tests that pin SunOS userland behaviour — out of scope.
- Tests that rely on a real SCSI disk image — keep the boot-to-POST
  fixture image-free if possible (boot only requires PROM + IDPROM).
- Tests that depend on the Avalonia host or any UI.

## Per-machine perf gate

Per the canonical CPU-completion checklist, every machine package
ships a 1 M-instruction perf gate. Mirror
`MC68KPerfTests.Perf_TightNopLoop_MeetsFloorAndRecordsHistory` but
running the Sun-3/60 PROM boot loop instead of a synthetic NOP
window. Hard floor: `> 1,000,000 instr/sec` on the boot inner loop.
Records to `src/Machines/Sun/RetroCore.Machines.Sun3/perf/perf-history.jsonl`.

## What you can defer

These are explicitly NOT in scope for the first port — leave them
for follow-up commits or future LLM sessions:

- **Sun-3x boot fixes** beyond what the legacy emulator already
  passes (15/33 POST tests). `Sun3xMachine` with either configId
  may construct cleanly but fail the 60-second boot test. Document
  the failure in the test's `[Ignore]` or `[Category("KnownBroken")]`
  attribute with a pointer to `sun3x_boot_status.md`.
- **Cgthree / Cgfour / Cgsix color framebuffers** beyond a stub. The
  bwtwo monochrome console is enough for boot-to-POST. Color is a
  follow-up.
- **VME slot expansion**. The `HasVmeSlots` config flag is wired
  but actually emulating VME devices is its own multi-week task.
- **Software TLB on Sun3MMU**. Current implementation walks the
  table on every access; at 80 M/sec on baseline hardware that's
  fast enough for boot. Add a TLB only if perf gate fails on real
  hardware.
- **Multiple SunOS userspace fixtures**. Boot-to-POST is the gate;
  full SunOS boot is a separate downstream concern.

## Honest unknowns to flag before committing

Survey first, then ask the user if any of these block progress:

1. **Sun-2 ROMChips dependency** in
   `Emulated.Machines/Sun/Sun3/MachineSun3*.cs`. The legacy code
   references `Emulated.Machines.Sun.Sun2.ROMChips` for some shared
   IDPROM utility. Verify the actual usage and decide whether the
   shared utility belongs in `Chips.Sun` or in a new `Roms.Sun`
   package. If unclear, ask.

2. **OBMEM physical addresses for BwTwo / Lance / SCSI** — verify
   in the legacy code rather than trusting memory addresses I cited
   in this brief. The Sun-3 memory map at
   `https://www.bitsavers.org/.../sun-3-architecture-manual.pdf` is
   authoritative; the legacy code follows it but may have model-
   specific exceptions.

3. **Whether `MachineBuilder` already supports the
   `Sun3MemorySpace.ControlSpace` value (= 7)**. The space numbers
   are arbitrary ints; verify
   `src/Core/RetroCore.SystemBus/src/SpaceMemoryBuilder.cs`
   doesn't impose an upper bound that would reject `7`.

4. **Whether `cpu.State.Translator` and `cpu.State.PhysicalBus` are
   present in CpuState** at the time you start. They were added in
   commit `5a3b2363b` (Phase 2). If git log shows that commit has
   been merged, you're good. If not, stop and report.

5. **Whether `Sun3MMU` is in Chips.Sun on master** when you start.
   It landed in commit `0cf9e0923`. If absent, stop and report.

## Stop and ask

Do not guess. Stop and ask when:

- The 1505 MC68K tests fail after any of your commits — the new code
  is wrong (memory `feedback_never_change_unit_tests`).
- The Sun-3/60 boot-to-POST test fails persistently and you can't
  identify the divergence from legacy behaviour in 30 minutes of
  investigation.
- A chip you need (SunBwTwo, SunKeyboardMapper, SunSerialMouse,
  Sun3SIBoard, SunLance, Bt458 if separate) is still missing from
  `Chips.Sun` on master at the time you start.
- You find yourself wanting to subclass `ISystemBus` to make
  something work. The answer is always "use the canonical pattern;
  if the canonical pattern is missing a verb, extend it."
- The PROM image format in `Sun3BootRom.cs` is unclear or appears
  byte-swapped — the legacy emulator's working format is the source
  of truth.

## Commit cadence

One commit per logical unit:

1. Package scaffolding (csproj, README, sln) — empty package builds.
2. `Sun3MachineConfig` struct + `Sun3MachineVariant` enum lifted from legacy.
3. The four FC=3 chip wrappers + per-wrapper unit tests.
4. `Sun3MachineBase` abstract class with the shared wiring shape (takes a `Sun3MachineConfig` ctor argument).
5. `Sun3Machine` sealed `[Machine]` class (MC68020 + Sun3MMU plug-in) + `Sun3MachineVariantTests` exercising all 7 configIds.
6. `Sun3xMachine` sealed `[Machine]` class (MC68030 + Mc68030Pmmu plug-in) + `Sun3xMachineVariantTests` exercising both configIds.
7. Sun-3/60 boot-to-POST regression test.
8. Per-family perf gate (one for Sun-3, one for Sun-3x).
9. README + CHANGELOG.

Status update after each commit — one-paragraph summary in the
chat: what landed, test count + green/red, what's next. Don't push
to remote without explicit user authorization.

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across the new tests fixture (per-leaf smoke tests
   + chip wrapper tests + boot-to-POST + perf gate).
3. Boot-to-POST result for each Sun-3 variant (passed / failed
   with explanation).
4. Boot-to-POST result for each Sun-3x variant (likely failed; cite
   `sun3x_boot_status.md` baseline).
5. Perf gate measurement on the Sun-3/60 boot loop.
6. Honest list of unknowns / blockers encountered.
7. Recommended next package / next port.

## Cross-references

- Code reviewer checklist (use after the port): `DOCS/Architecture/mmu-implementation-status.md` §"What new code reviewers should check"
- Variant table source of truth: `Emulated.Machines/Sun/Sun3/Sun3MachineConfig.cs`
- Legacy memory routing reference: `Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs` (2799 lines — DO read for the OBMEM addresses, but DO NOT lift its `: ISystemBus` shape)
- Legacy machine wiring reference: `Emulated.Machines/Sun/Sun3/MachineSun3.cs` (610 lines)
- Sun-2 hybrid reference (the closest working analogue, but its hybrid pattern is being deprecated): `Emulated.Machines/Sun/Sun2/MachineSun2.cs`
- Sun3MMU ported: `src/Chips/RetroCore.Chips.Sun/src/Sun3MMU.cs` (commit `0cf9e0923`)
- Mc68030Pmmu ported: `src/CPU/RetroCore.CPU.MC68K/src/Mc68030Pmmu.cs` (commit `5a3b2363b`)
- Memory entries to consult: `sun3_carrera_architecture.md`, `sun3x_boot_status.md`, `sparc_sun4_status.md`, `feedback_never_subclass_isystembus.md`, `feedback_use_machinebuilder_for_all_machines.md`, `feedback_never_change_unit_tests.md`.
