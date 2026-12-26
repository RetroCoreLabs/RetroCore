# Commodore 64 Machine Port — LLM Briefing

Self-contained brief for porting the **Commodore 64** machine family
into the RetroCoreLabs NuGet ecosystem. Read this end-to-end before
writing any code. The companion skills and architecture docs cited
inline are authoritative — when this brief disagrees with a skill, the
skill wins.

> **Status when this brief was written (2026-05-17):**
> - `RetroCore.CPU.MOS6502` is on master (concrete class
>   `CpuMOS6502` lives at
>   `src/CPU/RetroCore.CPU.MOS6502/src/CpuMOS6502.cs`).
> - `RetroCore.Chips.MOS` exists on master but currently
>   contains **only `VIA/MOS6522`**. Survey shows the C64-required
>   chips **VIC-II (MOS6569 / MOS6567)**, **SID (MOS6581 / MOS8580)**,
>   **CIA (MOS6526)**, and the **MOS6510 CPU port** (the on-CPU I/O
>   port at $0000/$0001 that drives the PLA bank-switch latch) are
>   **NOT on master**. The PLA-equivalent logic in the legacy lives in
>   `C64Memory.cs` itself, not as a separate chip.
> - `RetroCore.Machines.Base` is on master with
>   `MachineBase`, `DefaultExpansionHost`, `IExpansionCard`,
>   `RomCartridge`, `StorageSlotRegistry`, `SoundMixer`.
> - `src/Machines/Commodore/RetroCore.Machines.C64/` folder exists with
>   `TODO.md` (status: Not started) — the package itself is not yet
>   scaffolded.
> - Legacy reference boots **C64 BASIC `READY.` prompt** and runs
>   most non-fast-loader software today (PAL/NTSC, cartridge load,
>   keyboard, SID audio).
>
> **What this brief covers**: porting `C64Machine` from
> `Emulated.Machines/Commodore/C64/` into the canonical `MachineBase`
> + `SystemBus` + `MachineBuilder` pattern. **The four chip ports
> (VIC-II, SID, CIA, MOS6510 CPU port) are prerequisites** — file
> chip-port TODOs and STOP if any are missing when you start.

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `C64Memory : ISystemBus`. No `SystemBusAdapter`. The legacy
   `C64Memory.cs` (1 200+ lines, owns RAM + ROMs + IO + bank
   switching + cartridge fan-out) **must be decomposed** — its
   responsibilities split across `Bus.Ram` / `Bus.ROM` / chip wrappers /
   a bank-switch controller. See `retrocore-machine-integration` §"Layer 4".
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/Commodore/C64/`. Bank-switching tables, datasheet
   citations, c64-wiki references, MOS6510 port semantics — all stay
   (per `feedback_preserve_comments_on_migration.md`).
3. **Never modify the existing MOS6502 tests** to make this code
   compile. If a test would fail, the new code is wrong (per
   `feedback_never_change_unit_tests.md`).
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger` (per
   `feedback_no_ilogger_use_purpose_built_logger.md` and the
   `retrocore-csharp` skill).
5. **No Claude / AI attribution in git commits.**
6. **C64 BASIC `READY.` prompt is the regression gate.** Boot from
   reset vector at $FFFC, run through KERNAL init + BASIC cold start,
   reach the BASIC main input loop with `READY.` printed to screen
   memory. See "Boot regression gate" below for the exact assertion.
7. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d` (per project CLAUDE.md).
8. **No `async/await/Task`** anywhere in the new code (per
   `feedback_no_async.md`). All APIs are sync.

## Skills required reading (read in this order)

- `retrocore-machine-integration` — the canonical machine pattern,
  `[Machine]` attribute, debugger wiring, sound / display discovery,
  storage. Sections §"Layer 4 — Decomposing the legacy", §"Layer 6 —
  Variant pattern", §"Layer 7 — Path C compose" (anti-patterns) are
  all directly applicable.
- `retrocore-csharp` — coding standards, member ordering, naming,
  performance prohibitions. Hot-path rules apply to VIC-II / SID /
  CIA wrappers because they're called per CPU cycle.
- `retrocore-cpu-design` — for context on the `CpuMOS6502` class
  shape and how the CPU exposes interrupt + RDY pins.
- `retrocore-cpu-test` — only relevant if you end up adding 6502
  instruction tests; usually not in scope for a machine port.

The C64 has **no MMU** (the 6510 is a flat 16-bit address space with
on-chip port-driven bank switching, not a translation unit), so
`retrocore-cpu-mmu` and `retrocore-debugger-spaces` are **not**
required reading for this port.

## What you're porting — the variant table

The real Commodore 64 had several silicon revisions, but they differ
only in **clock crystal (PAL vs NTSC)**, **VIC-II part number**
(6569 PAL / 6567 NTSC / 8562 NTSC HMOS-II), **SID part number** (6581
NMOS / 8580 HMOS-II), and **PCB rev** (250407 / 250425 / 250466). The
**CPU is always MOS6510**, the **memory map is identical**, the **PLA
bank switching is identical**, the **CIAs are identical**.

Per `retrocore-machine-integration` §"Layer 6", a within-family
difference that is purely clock / chip-variant / PCB rev is
**config-driven** — one `[Machine]` class, one `configId` string. Do
NOT create `C64PalMachine` / `C64NtscMachine` / `C64CMachine` leaf
classes. The legacy already uses `IsPAL` as a simple boolean
(`C64Machine.cs:102`); we promote that to a full `C64MachineConfig`
struct + `C64MachineVariant` enum.

All variants are silicon configs of the single `C64Machine`
`[Machine]` class. User selects via `new C64Machine(configId)`:

| configId  | Region | VIC-II | SID  | CPU clock (Hz) | PCB rev / notes |
|-----------|--------|--------|------|----------------|------------------|
| `"pal"`   | PAL    | 6569   | 6581 | 985 248        | Original 250407 — **default for `new C64Machine()`**; boots `READY.` in legacy |
| `"ntsc"`  | NTSC   | 6567   | 6581 | 1 022 727      | Original 250407 NTSC |
| `"c64c"`  | PAL    | 8565   | 8580 | 985 248        | C64C "breadbin" replacement, HMOS-II silicon (audible filter difference; same memory map) |
| `"sx64"`  | NTSC   | 6567   | 6581 | 1 022 727      | SX-64 portable; integrated 1541 (deferred — boots same KERNAL ROM) |

These clock numbers come directly from
`Emulated.Machines/Commodore/C64/C64Machine.cs:105-112`:

```
PAL  (6569 VIC-II): 17.73447 MHz master ÷ 18 ≈ 0.985248 MHz
NTSC (6567 VIC-II): 14.31818 MHz master ÷ 14 ≈ 1.022727 MHz
```

The SX-64 variant is included for parity with the legacy `[MachineMediaDirectory]`
list at `C64Machine.cs:57-63` but its integrated 1541 drive is
**deferred** (treated as a stock C64 boot until the IEC bus port lands).

> **Why one class, not four?** Per
> `retrocore-machine-integration` §"Layer 6 — Variant pattern":
> different clock crystal + different VIC-II part = config-driven;
> identical CPU + identical memory map + identical PLA + identical
> CIA = no architectural difference. The `[Machine]` class split is
> reserved for architectural divergence (CPU change, MMU change,
> address width change). The C64 family has none of those.

## Package layout

ONE package, ONE `[Machine]`-decorated class. The IO wrappers (PLA
bank latch, IO-area dispatcher) and the cartridge factory live in
this package because they're machine-port concerns, not chip
concerns. The chips themselves (VIC-II, SID, CIA, MOS6510 CPU port)
live in `Chips.MOS` and are prerequisites.

```
src/Machines/Commodore/RetroCore.Machines.C64/
  RetroCore.Machines.C64.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Machines.C64.csproj
    docs/README.md
    C64MachineConfig.cs         ← struct + C64MachineVariant enum (4 entries),
                                  lifted from the IsPAL boolean and the
                                  clock constants in C64Machine.cs:102-112
    C64Machine.cs               ← sealed, [Machine(Id="c64")]
                                  CpuMOS6502 + PLA + VIC-II + SID + CIA×2,
                                  4 configId variants
    C64IODispatcher.cs          ← IMemoryDevice covering $D000-$DFFF —
                                  routes by sub-page to VIC-II / SID /
                                  Color RAM / CIA1 / CIA2 / I/O area.
                                  Equivalent of the legacy
                                  CommodoreIODeviceMapping but C64-only
                                  (no VDC, no MMU; that lives in
                                  Machines.C128 when it ports later).
    C64BankSwitch.cs            ← The PLA logic. Owns the latch state,
                                  consumes MOS6510 CPU port writes via
                                  event, decides which of RAM / BASIC /
                                  CHARGEN / KERNAL / IO / cartridge
                                  appears in each of the 7 banked
                                  regions for each of the 32 latch
                                  states. Lifted from C64Memory.cs:
                                  InitMemoryConfiguration (lines
                                  156-193) + FindMemoryBank (267-389)
                                  + SwitchMemoryBank (217-250).
    Cartridge/
      C64CartridgeBase.cs       ← Lifted from
                                  C64Cartridge/CartridgeCommon/
                                  CartridgeBase.cs
      C64CartridgeHeader.cs
      ChipContents.cs
      C64CartridgeFactory.cs    ← Identifies .crt files by header
                                  CartridgeHW enum (20 known types),
                                  returns an IExpansionCard.
                                  Default v1: NormalCartridge only;
                                  AtomicPower / Ocean / Zaxxon are
                                  deferred (see "What you can defer").
      NormalC64Cartridge.cs     ← IExpansionCard wrapping RomCartridge
                                  for the simple "ROM at $8000/$A000/
                                  $E000 with GAME/EXROM lines" case.
    Hooks/
      C64ConsoleIO.cs           ← Lifted from C64/ROMHooks/ConsoleIO.cs
                                  (CHROUT/CHRIN/GETIN at $FFD2/$FFCF/
                                  $F13E). Optional — only attached when
                                  the machine runs headless. Default:
                                  not attached (visual + keyboard path
                                  is the real C64 experience).
      C64FileIO.cs              ← Lifted from C64/ROMHooks/FileIO.cs
                                  (SETLFS/SETNAM/LOAD/SAVE/OPEN at
                                  $FFBA-$FFC0). Used for direct file
                                  injection until the IEC bus + 1541
                                  port lands.
    Roms/
      C64BasicRom.cs            ← 8 KB byte array, lifted verbatim
                                  from C64/ROMChips/BasicChip.cs
      C64KernalRom.cs           ← 8 KB byte array, lifted verbatim
                                  from C64/ROMChips/KernalChip.cs
                                  (use c64kernalR03, per
                                  C64Machine.cs:133)
      C64CharRom.cs             ← 4 KB byte array, lifted verbatim
                                  from C64/ROMChips/ChargenChip.cs
  tests/
    RetroCore.Machines.C64.Tests.csproj
    C64MachineVariantTests.cs   ← exercises each of the 4 configIds
    C64BankSwitchTests.cs       ← all 32 latch states map correctly
                                  to the 7 banked regions
    C64IODispatcherTests.cs     ← $D000-$DFFF sub-page dispatch
    C64BootTests.cs             ← the READY. regression gate
  perf/
    perf-history.jsonl          ← (created by first perf run)
```

## Class hierarchy (1 class, not 4)

```
MachineBase                                    (existing, Machines.Base)
 └── C64Machine            sealed,
                           [Machine(Id="c64", DisplayName="Commodore 64")]
       — Single class covers all 4 within-family variants.
       — Instantiates CpuMOS6502.
       — Wires MOS6510 CPU port ($0000/$0001) → C64BankSwitch.
       — Installs RAM $0000-$FFFF (with C64 power-on pattern),
         BASIC ROM at $A000-$BFFF, KERNAL ROM at $E000-$FFFF,
         CHARGEN ROM at $D000-$DFFF (banked).
       — Installs C64IODispatcher at $D000-$DFFF as bus chip
         (covers VIC-II / SID / Color RAM / CIA1 / CIA2 / I/O area;
         visible only when latch_state selects MemoryType.IO).
       — Installs C64BankSwitch as a non-memory controller that
         enables/disables overlays based on the 5-bit latch
         (3 bits MOS6510 port + GAME + EXROM from cartridge).
       — Takes configId ∈ {"pal","ntsc","c64c","sx64"};
         maps to C64MachineVariant; constructs from
         C64MachineConfig.ForVariant(...).
       — Default ctor = "pal" (the legacy default; matches IsPAL
         baseline at C64Machine.cs:102).
       — Implements IGraphicsMachine (VIC-II display),
         IAudioMachine (SID via SoundMixer),
         IInputMachine + IMatrixKeyboardMachine (keyboard matrix
         through CIA1 Port A/B).
```

## Bus composition — MachineBuilder

```csharp
// Inside C64Machine.ctor (Path C compose, per retrocore-machine-integration §Layer 7):
private static (SystemBus.SystemBus bus, CpuMOS6502 cpu) BuildComponents()
{
    SystemBus.SystemBus bus = new MachineBuilder()
        .WithCpuType(CpuArchitecture.MOS6502)
        .Memory()
            // The C64 is a flat 16-bit address space. The PLA toggles
            // ROM/IO overlays in/out of the same physical RAM-backed
            // window — that's modelled here as bus overlays, NOT as
            // separate memory spaces.
            //
            // RAM covers the full 64 KB. The C64 power-on pattern
            // (64 bytes of $00 then 64 bytes of $FF, repeating) is
            // applied by C64Machine.ctor after construction — see
            // C64Memory.cs:195-208 for the legacy implementation.
            .Ram(0x0000, 0xFFFF, "Main_RAM_64KB")
        .Build();

    CpuMOS6502 cpu = new CpuMOS6502(bus);
    return (bus, cpu);
}

// Then in the instance ctor body, after base(bus, cpu):
//
//   1) Install BASIC ROM overlay at $A000-$BFFF (initially enabled).
//   2) Install KERNAL ROM overlay at $E000-$FFFF (initially enabled).
//   3) Install CHARGEN ROM overlay at $D000-$DFFF (initially DISABLED;
//      banked in only when latch selects MemoryType.Character).
//   4) Install C64IODispatcher overlay at $D000-$DFFF (initially
//      ENABLED; banked OUT when latch selects Character or RAM at
//      $D000-$DFFF).
//   5) Install cartridge LO overlay at $8000-$9FFF (disabled until cart).
//   6) Install cartridge HI overlay at $A000-$BFFF or $E000-$FFFF
//      (disabled until cart; Ultimax mode and GAME/EXROM combos).
//
// The C64BankSwitch controller subscribes to MOS6510 CPU port writes
// (the $0000/$0001 zero-page registers driven by the CPU's on-die
// port) and calls bus.SetOverlayEnabled(...) to flip overlays on
// every latch change.
_bus.InstallOverlay(0xA000, 0xBFFF, C64BasicRom.Bytes,   readOnly: true, "BASIC",   enabled: true);
_bus.InstallOverlay(0xE000, 0xFFFF, C64KernalRom.Bytes,  readOnly: true, "KERNAL",  enabled: true);
_bus.InstallOverlay(0xD000, 0xDFFF, C64CharRom.Bytes,    readOnly: true, "CHARGEN", enabled: false);
_bus.AttachMemoryDevice(_ioDispatcher); // $D000-$DFFF I/O fan-out

_bankSwitch = new C64BankSwitch(_bus, _cpuPort, ioOverlayName: "CHARGEN", ioDispatcher: _ioDispatcher);
_cpuPort.OnLatchChanged += (oldLatch, newLatch) => _bankSwitch.OnLatchChanged(newLatch);
```

Notes:

1. **No memory spaces.** The C64's "PLA banking" is overlay
   enable/disable, not separate address spaces. The MMU plug-in
   pattern (`cpu.State.Translator`) is NOT applicable here.
2. **Overlay shadowing.** Per `feedback_vram_fastpath_shadow.md`,
   when a memory-mapped chip (the I/O dispatcher) shares address
   space with RAM, the RAM MUST be declared with
   `useFastPath: false` or it silently swallows the chip's writes.
   Verify the `Ram(...)` signature — if it doesn't expose
   `useFastPath`, the overlay-based approach above already
   sidesteps the issue because the chip is installed as an overlay,
   not as a co-resident region.
3. **The `[D000-DFFF]` region has THREE possible occupants** depending
   on latch state: RAM (no overlays enabled), CHARGEN ROM (CHARGEN
   overlay enabled), or I/O dispatcher (I/O attach enabled). The
   `C64BankSwitch` toggles these mutually-exclusive overlays.
4. **The `[E000-FFFF]` region** is RAM, KERNAL, or cartridge HI. Same
   pattern — mutually-exclusive overlay enable.

## CPU + PLA wiring

```csharp
// In C64Machine.ctor body:
_cpu = (CpuMOS6502)Cpu;        // base class CPU is already typed

// The MOS6510 CPU port lives at $0000/$0001 (DDR + data). On a real
// 6510 it's an on-die GPIO. We model it as a small IMemoryDevice that:
//   - occupies $0000-$0001 (highest-priority overlay; wins over RAM)
//   - exposes OnLatchChanged event when bits 0-2 of $0001 change
//   - drives the LORAM / HIRAM / CHAREN bank-switch lines
// See legacy: Emulated.HW/MOS/MMU/MOS6510CpuPort.cs
_cpuPort = new MOS6510CpuPort(startAddress: 0x0000, length: 2);
_bus.InstallOverlay(0x0000, 0x0001, _cpuPort, "CPU_PORT", enabled: true);

// CPU IRQ + NMI + RDY (badline) wiring:
//   - CIA1.IRQ → CPU IRQ
//   - CIA2.IRQ → CPU NMI (CIA2 is NMI-wired on the C64)
//   - VIC-II.IRQ → CPU IRQ (raster + sprite collisions)
//   - VIC-II.BA (bus-available) → CPU RDY (badline freezes CPU)
//
// Per legacy C64Machine.cs:395-408 (ClockIO):
//   if (ii.IRQ)  cpu.SetIrqFlag(IrqType.IRQ);
//   if (ii.NMI && !ii.LastNMI) cpu.SetIrqFlag(IrqType.NMI);   // edge-sensitive
//   cpu6502.SetRdyFlag(ii.Badline);                            // VIC-II BA pin
//
// In the new code, each chip raises an event directly. No InterruptInfo
// aggregator struct is needed — Dragon32Machine shows the canonical
// per-chip event-to-CPU wiring (Dragon32Machine.cs:317-330).

_cia1.OnInterrupt += active =>
{
    if (active) _cpu.RaiseInterrupt(IrqType.IRQ);
    else        _cpu.ClearInterrupt(IrqType.IRQ);
};
_cia2.OnInterrupt += active =>
{
    // CIA2 wired to NMI on the C64. NMI is EDGE-sensitive (active->inactive
    // does nothing). See http://6502.org/tutorials/interrupts.html and the
    // legacy comment at C64Machine.cs:399-401.
    if (active) _cpu.RaiseInterrupt(IrqType.NMI);
};
_vicII.OnInterrupt += active =>
{
    if (active) _cpu.RaiseInterrupt(IrqType.IRQ);
    else        _cpu.ClearInterrupt(IrqType.IRQ);
};
_vicII.OnBadline += isBadline => _cpu.SetRdyFlag(isBadline);
```

## Per-chip wiring

### VIC-II (MOS6569 PAL / MOS6567 NTSC) at $D000-$D3FF

- **Address range:** $D000-$D03F (registers), repeated through $D3FF
  (mirror). Per legacy `CommodoreIODeviceMapping.cs:69-71`.
- **Inputs:** VIC bank-select (from CIA2 Port A bits 0-1, inverted) →
  selects which 16 KB of RAM the VIC-II sees as character/bitmap data.
- **Outputs:** display pixels (320×200 / 160×200, 16-colour palette),
  VSYNC event, IRQ (raster compare / sprite collision), BA pin.
- **Wiring:**
  - CIA2 `OnPortWrite` (PORT_A) → `_vicII.SetBankSelect((byte)(~value & 0x03))`
    (legacy `C64Memory.cs:125-128`).
  - VIC-II `MemoryFetcher` callback → reads from C64BankSwitch-aware
    bus view (the VIC sees 16 KB of RAM + the CHARGEN ROM via the
    CHAREN bit, regardless of the CPU's current bank state — this is
    the legacy `VicMemoryFetch` at the bottom of `C64Memory.cs`;
    verify line range when porting).
  - VIC-II `OnVsync` → routed through `MachineBase.EnableDisplayChipAutoEvents()`.
  - VIC-II `OnInterrupt` → CPU IRQ.
  - VIC-II `OnBadline` → CPU RDY.

### SID (MOS6581 NMOS / MOS8580 HMOS) at $D400-$D7FF

- **Address range:** $D400-$D41C (registers), repeated through $D7FF.
  Per legacy `CommodoreIODeviceMapping.cs:74-76`.
- **Inputs:** CPU clock (`cpu.ClockSpeed`) for sample-rate generation.
- **Outputs:** mono audio sample stream pushed to `SoundMixer`.
- **Wiring:**
  - Construct with `cpuClock = config.CpuClockHz`.
  - Register on `SoundMixer` via `_soundMixer.AddChip(_sid)`.
  - `SoundMixer.Render(...)` pulled by the host audio driver.
  - Per legacy `C64Machine.cs:178-186`: sample rate 44100,
    buffer 512 frames. Use the same defaults.

### CIA1 (MOS6526) at $DC00-$DCFF

- **Address range:** $DC00-$DC0F (registers), mirrored to $DCFF. Per
  `CommodoreIODeviceMapping.cs:81-83`.
- **Function:** keyboard matrix scan, joystick port 2, timer A/B
  drives 60 Hz / 50 Hz IRQ for KERNAL clock + cursor flash.
- **Wiring:**
  - Port A (write): keyboard column select.
  - Port B (read): keyboard row sense + joystick 2 (bits combined
    by hardware OR).
  - `OnInterrupt` → CPU IRQ (timer overflow / TOD / serial / FLAG).
  - Keyboard matrix is exposed via `MatrixKeyboardBase` (per
    Dragon32 reference at `Dragon32Machine.cs:141`); host calls
    `KeyDown(HostKey)` / `KeyUp(HostKey)` and the matrix is fed
    into CIA1 Port B reads.

### CIA2 (MOS6526) at $DD00-$DDFF

- **Address range:** $DD00-$DD0F (registers), mirrored to $DDFF. Per
  `CommodoreIODeviceMapping.cs:84-86`.
- **Function:** VIC bank select (Port A bits 0-1), serial IEC bus
  (Port A bits 3-7), RS-232 (Port B), NMI source.
- **Wiring:**
  - Port A (write) → VIC bank select event (see VIC-II wiring above)
    + IEC bus (deferred until IEC port lands).
  - Port B → RS-232 user port (deferred).
  - `OnInterrupt` → CPU **NMI** (not IRQ — this is the difference
    from CIA1).

### Color RAM at $D800-$DBFF

- **Address range:** $D800-$DBFF (1 024 nibbles, lower 4 bits valid).
  Per legacy `CommodoreIODeviceMapping.cs:88-90`.
- 4-bit color cells co-fetched by VIC-II with each character cell.
- Implement as a small `IMemoryDevice` inside `C64IODispatcher`, or
  as a 1 KB nibble-masked RAM region. Backing storage is
  separate from main RAM.

### PLA bank switching at $0000/$0001 + 32 latch states

The MOS6510 CPU port at $0000 (DDR) / $0001 (data) holds the LORAM,
HIRAM, CHAREN, CASS_DATA, CASS_SWITCH, CASS_MOTOR bits. Bits 0-2 of
$0001 (LORAM, HIRAM, CHAREN) combine with the cartridge's GAME and
EXROM lines to form a 5-bit latch = 32 possible memory configurations.

- **Latch encoding** (per legacy `C64Memory.cs:217-242`):
  - bits 0-2: from `_cpuPort.Read(1) & 7` (CPU LORAM/HIRAM/CHAREN)
  - bit 3: `!cartridge.GAME` (default HIGH = no cart)
  - bit 4: `!cartridge.EXROM` (default HIGH = no cart)
- **32-entry config table**: `memoryMap[0..31]` is hard-coded in
  `C64Memory.cs:156-193`. Lift the table **verbatim** into
  `C64BankSwitch.cs`. Each entry maps the 7 banked regions ($0000-$0FFF,
  $1000-$7FFF, $8000-$9FFF, $A000-$BFFF, $C000-$CFFF, $D000-$DFFF,
  $E000-$FFFF) to one of {RAM, BASIC, CHARGEN, IO, KERNAL, Cartridge_LO,
  Cartridge_HI, None}.
- **Default at reset = mode 31** (BASIC + IO + KERNAL all enabled, no
  cart), which is what the KERNAL reset code expects.

`C64BankSwitch.OnLatchChanged(newLatch)` translates each region's
target memory type into `bus.SetOverlayEnabled(name, true/false)`
calls. This is the single hot mutation point — make it allocation-free.

### Cartridge handling

Per memory `nuget_expansion_card_pattern.md` + the Dragon32 reference
implementation at `Dragon32Machine.cs:436-453`:

- A passive `.crt` ROM cartridge installs as a `RomCartridge`
  (`Machines.Base.Expansion.RomCartridge`) — a bus overlay at
  $8000-$9FFF and/or $A000-$BFFF and/or $E000-$FFFF.
- An active cartridge (Action Replay, Atomic Power, etc.) needs a
  custom `IExpansionCard` that hooks bus writes to $DE00-$DEFF
  (I/O1) and $DF00-$DFFF (I/O2) — those are exposed through
  `C64IODispatcher` as forwardable address ranges.
- `DefaultExpansionHost` (in `Machines.Base.Expansion`) is the
  bus + raise-IRQ/NMI host handed to `IExpansionCard.Install(...)`.
- **v1 scope: NormalCartridge only.** The 19 other cartridge
  types in `CartridgeHW` enum at `CartridgeBase.cs:43-66` are
  deferred (see "What you can defer").
- **Storage slot registration** (mirrors Dragon32 verbatim):

```csharp
Storage.RegisterSlot(
    new StorageSlotDescriptor("cart", MachineMediaType.Cartridges, 1,
        "C64 cartridge slot", new[] { ".crt" }),
    mountHandler: (_, stream, name, _) =>
    {
        byte[] bytes = ReadAllBytes(stream);
        if (bytes.Length == 0) return false;
        _installedCart?.Uninstall();
        _installedCart = C64CartridgeFactory.Identify(bytes, name);
        _installedCart.Install(_expansionHost);
        // Cartridge GAME/EXROM lines now propagate into the bank
        // switch on the next CPU-port write or via direct
        // _bankSwitch.OnCartridgeChanged(...).
        _bankSwitch.OnCartridgeChanged(
            game: _installedCart.GameLine,
            exrom: _installedCart.ExromLine);
        return true;
    },
    unmountHandler: _ =>
    {
        _installedCart?.Uninstall();
        _installedCart = null;
        _bankSwitch.OnCartridgeChanged(game: true, exrom: true);
        return true;
    });
```

The `IExpansionCard.GameLine` / `ExromLine` properties are an extension
to the interface — **verify these exist** on master before relying on
them (see "Honest unknowns" #4). If not, expose them on `IExpansionCard`
in this commit (it's an additive change with no breakage).

## ROM loading

The three ROM byte arrays come from the legacy `ROMChips/` folder
(`BasicChip.cs`, `KernalChip.cs`, `ChargenChip.cs`). Each is a single
`public static readonly byte[] cXXXrom` declaration. Lift verbatim
into the new `Roms/C64*.cs` files.

- **BASIC ROM**: 8 KB at $A000-$BFFF. Source:
  `BasicChip.c64basic` (per `C64Machine.cs:124`).
- **KERNAL ROM**: 8 KB at $E000-$FFFF. Source: `KernalChip.c64kernalR03`
  (per `C64Machine.cs:133`). The legacy has alternates
  `c64jiffyDos` (fast-loader) and `c64sxkernal` (SX-64); v1 ships
  only R03.
- **CHARGEN ROM**: 4 KB at $D000-$DFFF (banked). Source:
  `ChargenChip.c64chargen` (per `C64Machine.cs:125`).

ROM loading order during ctor:

1. `MachineBuilder.Build()` creates the bus with 64 KB RAM declared.
2. Construct the `CpuMOS6502`.
3. Install ROM overlays (BASIC, KERNAL, CHARGEN) via
   `bus.InstallOverlay(...)`.
4. Apply the C64 power-on RAM pattern (alternating 64-byte $00/$FF
   blocks per `C64Memory.cs:195-208`) — call `bus.WriteMemory(...)`
   in a tight unrolled loop, no `foreach`.
5. Install MOS6510 CPU port overlay at $0000-$0001.
6. Construct + attach VIC-II, SID, CIA1, CIA2, C64IODispatcher.
7. Wire `C64BankSwitch` to CPU-port and cartridge events.
8. Call `cpu.RaiseInterrupt(IrqType.RESET)` followed by `cpu.Reset()`
   so PC loads from the KERNAL reset vector at $FFFC/$FFFD.

## Variants — config-driven inside the `[Machine]` class

```csharp
[Machine(
    Id = "c64",
    DisplayName = "Commodore 64",
    FolderName = "Commodore64",
    WindowTitle = "C64 Emulator",
    Description = "Commodore 64 (MOS6510 @ 1 MHz, 64 KB RAM, VIC-II graphics, SID audio). Variants: PAL, NTSC, C64C, SX-64.",
    Family = "MOS6502",
    Vendor = "Commodore Business Machines",
    ScreenWidth = 384, ScreenHeight = 272,    // VIC-II full PAL frame; verify against MOS6569.DisplayWidth/Height
    XFactor = 2, YFactor = 2,
    Tags = new[] { "micro", "6502", "6510", "commodore", "c64", "home-computer", "1982" })]
[MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.d64, .d71, .d81)")]
[MediaDirectory(MachineMediaType.Cartridges, "Cartridges", "C64 cartridges (.crt)")]
[MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette tapes (.tap, .t64)")]
[MediaDirectory(MachineMediaType.Programs, "Programs", "PRG files (.prg, .p00)")]
[CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".crt")]
public sealed class C64Machine : MachineBase, IGraphicsMachine, IAudioMachine, IInputMachine, IMatrixKeyboardMachine
{
    /// <summary>Default = PAL (matches legacy default at C64Machine.cs:102).</summary>
    public C64Machine() : this("pal") { }

    /// <summary>Construct a C64 with the given variant configId. See <see cref="C64MachineConfig.ValidConfigIds"/>.</summary>
    public C64Machine(string configId)
        : this(BuildComponents(C64MachineConfig.ForVariant(C64MachineConfig.ParseConfigId(configId))))
    {
    }

    private C64Machine((SystemBus.SystemBus bus, CpuMOS6502 cpu, C64MachineConfig config) c)
        : base(c.bus, c.cpu)
    {
        Config = c.config;
        _bus = c.bus;
        _cpu = c.cpu;
        _cpu.ClockSpeed = c.config.CpuClockHz;

        // ... ROM install, chip construction, bank-switch wiring per
        // sections above.
    }

    public C64MachineConfig Config { get; }
}
```

`C64MachineConfig.ForVariant` returns a struct holding:

```csharp
public readonly struct C64MachineConfig
{
    public C64MachineVariant Variant { get; init; }
    public bool   IsPal { get; init; }
    public float  CpuClockHz { get; init; }         // 985_248 PAL, 1_022_727 NTSC
    public byte   VicIIVariant { get; init; }       // 0x69 = 6569, 0x67 = 6567, 0x65 = 8565, ...
    public byte   SidVariant { get; init; }         // 0x81 = 6581, 0x80 = 8580
    // ... etc, all values lifted from the legacy IsPAL boolean + the
    //     clock constants at C64Machine.cs:102-113.
}
```

This is the **enum-variant** pattern per
`retrocore-machine-integration` §"Layer 6 — Variant pattern" — every
within-family difference (clock, VIC-II part, SID part, PCB rev) is
config-driven, so a single class with a configId string is the right
shape.

> **Layer 6 anti-pattern callout:** do NOT create `C64PalMachine` and
> `C64NtscMachine` subclasses just because the clock differs. The
> legacy already uses a boolean for this; we're upgrading to an enum,
> not exploding the class count. The host UI gets ONE Commodore-64
> entry; the variant dropdown surfaces the four configIds.

## Boot regression gate — the `READY.` prompt

The legacy emulator reaches the BASIC `READY.` prompt today. The
new port must do the same.

**Mechanics of the gate:**

1. `Reset()` → CPU loads PC from $FFFC/$FFFD (KERNAL reset vector,
   points into the KERNAL ROM cold-start routine).
2. KERNAL initialises hardware (CIAs, VIC-II, screen RAM).
3. KERNAL hands off to BASIC cold start at $A000 (NMI-vector-equivalent
   for BASIC; the exact entry point is $E394 → $A000 per the C64
   skoolkid disassembly at https://skoolkid.github.io/sk6502/c64rom/).
4. BASIC prints `**** COMMODORE 64 BASIC V2 ****` and `READY.` to
   screen memory at $0400-$07E7, then enters the main input loop.

**Assertion** (uses two complementary checks because the BASIC main
loop has multiple legal idle PC values):

```csharp
[TestFixture]
public class C64BootTests
{
    [Test]
    [Timeout(60_000)]
    public void Pal_Boot_ReachesReadyPrompt()
    {
        C64Machine machine = new C64Machine("pal");   // default
        machine.Reset();

        // The legal "BASIC is idle waiting for input" PC range. The
        // BASIC main loop lives at $A483 (call to MAIN, then loop
        // through $A480-$A4A4 reading keyboard via CHRIN at $FFCF).
        // The exact PC bounce range needs to be confirmed by running
        // the legacy emulator with a trace dump — DO NOT hard-code
        // a single PC value, BASIC main loop spans a small range.
        const ushort BasicMainLow  = 0xA480;
        const ushort BasicMainHigh = 0xA4A4;

        bool reached = false;
        for (int i = 0; i < 50_000_000 && !reached; i++)
        {
            machine.Cpu.ExecuteOneSafe();
            ushort pc = (ushort)machine.Cpu.State.PC;
            if (pc >= BasicMainLow && pc <= BasicMainHigh)
            {
                // Also verify screen RAM contains "READY." (decoded
                // to PETSCII screen-codes: R=0x12 E=0x05 A=0x01 D=0x04
                // Y=0x19 .=0x2E). Find it anywhere in the 1 KB
                // screen-RAM at $0400-$07E7.
                if (ScreenRamContainsReady(machine)) reached = true;
            }
        }
        Assert.That(reached, Is.True,
            "C64 PAL boot must print READY. and reach BASIC main loop within 50 M instructions");
    }

    private static bool ScreenRamContainsReady(C64Machine m)
    {
        // PETSCII screen codes for "READY"
        ReadOnlySpan<byte> ready = stackalloc byte[] { 0x12, 0x05, 0x01, 0x04, 0x19 };
        for (uint a = 0x0400; a <= 0x07E7 - 5; a++)
        {
            bool match = true;
            for (int j = 0; j < ready.Length; j++)
            {
                if (m.Bus.ReadMemory((ushort)(a + j)) != ready[j])
                { match = false; break; }
            }
            if (match) return true;
        }
        return false;
    }
}
```

**Verification before this assertion is final:** run the legacy
`Emulated.Machines/Commodore/C64/C64Machine.cs` with a PC tracer
attached, dump the first 50 M instructions, identify the actual
steady-state PC bounce-range of the BASIC main loop. The $A480-$A4A4
range above is **the documented C64 ROM map address** (from
https://skoolkid.github.io/sk6502/c64rom/maps/all.html) but the
exact range is one of the honest unknowns flagged below.

## Tests required

### Variant smoke fixture

```csharp
[TestFixture]
public class C64MachineVariantTests
{
    [TestCase("pal")]
    [TestCase("ntsc")]
    [TestCase("c64c")]
    [TestCase("sx64")]
    public void Construction_BuildsBusAndCpuForEveryVariant(string configId)
    {
        C64Machine machine = new C64Machine(configId);
        Assert.That(machine.Bus, Is.Not.Null);
        Assert.That(machine.Cpu, Is.Not.Null);
        Assert.That(machine.Cpu, Is.InstanceOf<CpuMOS6502>(),
            "every C64 variant must use CpuMOS6502");
    }

    [TestCase("pal",  985_248f)]
    [TestCase("ntsc", 1_022_727f)]
    [TestCase("c64c", 985_248f)]
    [TestCase("sx64", 1_022_727f)]
    public void Construction_PicksClockByVariant(string configId, float expectedHz)
    {
        C64Machine m = new C64Machine(configId);
        Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(expectedHz));
    }

    [Test]
    public void Construction_DefaultIsPal()
    {
        C64Machine m = new C64Machine();
        Assert.That(m.Config.Variant, Is.EqualTo(C64MachineVariant.Pal));
    }

    [TestCase("plus4")]
    [TestCase("vic20")]
    [TestCase("c128")]
    public void Construction_RejectsUnknownConfigId(string configId)
    {
        Assert.Throws<ArgumentException>(() => new C64Machine(configId));
    }
}
```

### `C64BankSwitch` unit tests

```csharp
[TestFixture]
public class C64BankSwitchTests
{
    // For each of the 32 latch states, verify that the 7 banked regions
    // resolve to the correct MemoryType per C64Memory.cs:156-193.
    [TestCase(31, /*region $A000*/ MemoryType.Basic, /*region $D000*/ MemoryType.IO, /*region $E000*/ MemoryType.Kernal)]
    [TestCase(30, MemoryType.RAM,   MemoryType.IO,        MemoryType.Kernal)]
    [TestCase(29, MemoryType.RAM,   MemoryType.IO,        MemoryType.RAM)]
    [TestCase(28, MemoryType.RAM,   MemoryType.RAM,       MemoryType.RAM)]
    // ... full table from C64Memory.cs:156-193 (32 entries)
    public void Latch_ResolvesRegionsCorrectly(byte latch, MemoryType a000, MemoryType d000, MemoryType e000)
    {
        // ...
    }

    [Test]
    public void CartridgeGameExromHigh_AddsBits3And4ToLatch()
    {
        // With no cart, latch always has bits 3+4 = 1 (per C64Memory.cs:236-241).
        // Verifies the bit composition that drives memoryMap[] indexing.
    }
}
```

### `C64IODispatcher` unit tests

- $D000-$D03F → VIC-II.
- $D400-$D41C → SID.
- $D800-$DBFF → Color RAM (lower 4 bits valid).
- $DC00-$DC0F → CIA1.
- $DD00-$DD0F → CIA2.
- $DE00-$DEFF, $DF00-$DFFF → cartridge I/O1 / I/O2 (forwarded to
  `IExpansionCard` if installed, else open bus).

### What you MUST NOT add as tests

- Tests that rely on the Avalonia host or any UI.
- Tests that depend on a real `.d64` disk image (boot-to-READY runs
  from ROM only).
- Tests that exercise the JiffyDOS fastloader or SX-64 KERNAL
  (deferred).
- 6502 instruction-level tests — those belong in `CPU.MOS6502.Tests`,
  not here.

## Per-machine perf gate

Per the canonical CPU-completion checklist + memory
`feedback_perf_gate_machine_adaptive.md`:

- File: `src/Machines/Commodore/RetroCore.Machines.C64/perf/perf-history.jsonl`.
- Drive the BASIC main loop for 1 M instructions, measure throughput.
- Hard floor: **`> 1 000 000 instr/sec`** on the inner loop. With
  CpuMOS6502 baselined around 30 M instr/sec on the cold path, this
  gives ~30× headroom and detects regressions due to VIC-II /
  CIA / bank-switch hot-path allocations.
- The gate is processor-local median per
  `feedback_perf_gate_machine_adaptive.md` — no absolute baseline
  JSON file.

## What you can defer

These are explicitly NOT in scope for the first port — leave them
for follow-up commits or future LLM sessions:

- **All cartridge types except NormalCartridge.** The legacy supports
  AtomicPower, OceanType1, Zaxxon, and the factory enumerates 19 more.
  Ship `NormalCartridge` only in v1; the factory returns it for any
  `CartridgeHW.NormalCartridge` header and falls back to a logged
  "unsupported cart type" warning for the rest.
- **REU (RAM Expansion Unit)** at $DF00-$DFFF I/O2. The legacy doesn't
  emulate this fully either.
- **IEC bus + 1541 floppy drive.** The legacy uses ROM hooks at
  $FFBA-$FFC0 (`fileio.SETLFS` / `SETNAM` / `LOAD` / `SAVE`) to
  short-circuit the serial bus and load directly from host disk;
  port these as `C64FileIO` for backwards compatibility, then
  defer the real CIA2-driven serial-IEC implementation.
- **Datasette** at PIA1-PA0-like CPU-port-bit reads. The legacy has
  `tape_sense` / `tape_motor` flags but the actual `.tap` parser is
  not wired (per `C64Memory.cs:58-64`). Defer.
- **JiffyDOS / SX-64 KERNAL variants.** Ship only `c64kernalR03`.
- **Fast-loaders** (Epyx, Action Replay, etc.).
- **Console-mode ROM hooks** (`AddHooksConsole` at `C64Machine.cs:325-348`).
  Port `C64ConsoleIO` but don't auto-attach — only the host runner
  explicitly opting into headless mode pulls them in.
- **RS-232 / user port** through CIA2 Port B.
- **Light-pen** input via VIC-II.
- **VIC-II sprite-sprite / sprite-background collision IRQs** beyond
  basic raster IRQ. Required for many games but not for `READY.`.

## What you MUST NOT defer

These are required for the BASIC ROM to even reach `READY.`:

- **PLA bank switching** — the KERNAL writes to $0001 before it
  reaches BASIC; without correct latch decoding the ROM disappears
  mid-init and the CPU lands in RAM full of $00s (BRK loop).
- **MOS6510 CPU port at $0000/$0001** — same reason.
- **CIA1 timer A** at 50 Hz (PAL) / 60 Hz (NTSC) — drives the KERNAL
  jiffy clock and the cursor IRQ. Without it BASIC's main loop never
  re-enters CHRIN to read the keyboard.
- **CIA1 → CPU IRQ wiring** — without it the KERNAL ISR at $EA31
  never runs.
- **VIC-II raster counter** at $D012 (and the $D011 high bit) — the
  KERNAL polls this during init. A static $00 value will hang.
- **VIC-II screen RAM fetch** at $0400-$07E7 (default base) — without
  it the `READY.` text BASIC writes is invisible to the regression
  test. The fetch must at minimum return whatever the bus shows;
  full video output can stub.
- **CHARGEN ROM banking** at $D000-$DFFF — KERNAL reads from CHARGEN
  during screen init.
- **KERNAL reset vector at $FFFC/$FFFD** — the CPU must load PC from
  this address; the KERNAL ROM overlay at $E000-$FFFF must be enabled
  at reset.

## Honest unknowns to flag before committing

Survey first, then ask the user if any of these block progress:

1. **Whether VIC-II (MOS6569), SID (MOS6581 / 6582 / 8580), CIA
   (MOS6526), and MOS6510 CPU port are on master in `Chips.MOS`** at
   the time you start. Survey from this brief showed
   `Chips.MOS/src/` contains only `VIA/MOS6522` as of 2026-05-17.
   **Stop and ask** — these chip ports are pre-requisites, each is a
   substantial port in its own right (VIC-II alone is 8 source files
   in legacy: `BorderUnit.cs`, `ColorMap.cs`, `CrtState.cs`,
   `GraphicsUnit.cs`, `MemoryUnit.cs`, `MOS6569.cs`, `RasterUnit.cs`,
   `Registers.cs`, `SpriteUnit.cs`, `VicStateStructure.cs`,
   `VideoMatrix.cs`). The C64 machine port cannot proceed without
   them.

2. **Exact BASIC main-loop PC bounce range.** The
   $A480-$A4A4 range cited in the boot test is from the C64 ROM
   disassembly at https://skoolkid.github.io/sk6502/c64rom/maps/all.html
   but the legacy hasn't been instrumented to confirm the actual
   range under the new CPU's timing. Confirm by running the legacy
   to `READY.`, dumping `cpu.State.PC` at 1 kHz for 5 seconds,
   identifying the unique PC set, citing the range in the boot test
   commit message.

3. **MOS6510 CPU port location.** Legacy puts it in
   `Emulated.HW/MOS/MMU/MOS6510CpuPort.cs`. This is the **CPU's
   on-die GPIO**, so in the new architecture it could live either
   in `CPU.MOS6502` (as part of an optional `Cpu6510` subclass) or
   in the machine package (as a machine-installed bus overlay).
   Recommend the latter (machine-installed) because the port is only
   present on 6510-variant silicon and is a machine concern.
   **Confirm with the user** before lifting.

4. **`IExpansionCard.GameLine` / `ExromLine` properties.** Dragon
   doesn't need these (its cart bus has different control lines).
   Verify on master:
   `src/Core/RetroCore.Machines.Base/src/Expansion/IExpansionCard.cs`.
   If absent, the additive change to add `bool GameLine { get; }` and
   `bool ExromLine { get; }` is its own commit. The default
   implementation returns `true` for both (matches "no cart" =
   bits 3+4 HIGH per `C64Memory.cs:236-241`).

5. **`bus.InstallOverlay` + `bus.SetOverlayEnabled` availability.**
   Confirmed in Dragon32 reference at
   `src/Machines/DragonData/RetroCore.Machines.Dragon/src/Dragon32Machine.cs:180-190`
   and the `ISystemBus` xml-doc per memory
   `nuget_expansion_card_pattern.md`. Verify both verbs are public on
   `ISystemBus` (not just on the concrete `SystemBus`) so unit tests
   can mock the bus if needed.

6. **`MOS6569.DisplayWidth()` / `DisplayHeight()`** — the legacy uses
   these for window sizing at `C64Machine.cs:154-155`. The
   `[Machine]` attribute's `ScreenWidth=384, ScreenHeight=272` is
   the PAL full-frame value (incl. borders); verify against the
   ported VIC-II chip's actual output dimensions before committing.

7. **C64 power-on RAM pattern.** Legacy applies the alternating
   64-byte $00/$FF pattern in `C64Memory.cs:195-208`. In the new
   architecture the bus owns the RAM, so this pattern must be
   written into RAM via `bus.WriteMemory(...)` after the bus is
   built but before the first CPU execute. Verify there's no
   `RamPattern` parameter on `MachineBuilder.Ram(...)` that would
   express this more cleanly — if there is, prefer that.

8. **VIC-II memory fetcher signature.** Legacy
   `_VicII.SetMemoryFetcher(VicMemoryFetch)` at `C64Memory.cs:110`.
   The new chip needs an equivalent — confirm the ported `MOS6569`
   exposes a `MemoryFetcher` delegate property OR fetches via
   `ISystemBus` directly with bank-select pre-applied. The Dragon32
   VDG model uses an `OnReadMemory` event (`Dragon32Machine.cs:308-312`);
   prefer that shape for consistency.

## Stop and ask

Do not guess. Stop and ask when:

- VIC-II, SID, CIA, or MOS6510 CPU port are not on master in
  `Chips.MOS` (per "Honest unknowns" #1). File `Chips.MOS` TODOs and
  stop — the C64 port cannot proceed until they land.
- The existing MOS6502 tests fail after any of your commits — the
  new code is wrong (memory `feedback_never_change_unit_tests`).
- The `READY.` boot test fails persistently and you can't identify
  the divergence from legacy behaviour in 30 minutes of
  investigation. Compare PC traces against the legacy.
- You find yourself wanting to subclass `ISystemBus` or write a
  `C64Memory : ISystemBus` class. The answer is always "use the
  canonical pattern; if the canonical pattern is missing a verb,
  extend it" (per `feedback_never_subclass_isystembus.md`).
- The cartridge factory needs to handle a CRT type other than
  NormalCartridge for the regression gate to pass. (It shouldn't —
  `READY.` boots with no cart.)
- The user asks you to widen scope to VIC-20 or C128. Refuse
  politely — VIC-20 has its own briefing
  (`vic20-machine-port-briefing.md`); C128 has its own briefing
  (`c128-machine-port-briefing.md`).
- You're tempted to lift `CommodoreIODeviceMapping.cs` verbatim.
  It mixes C64 and C128 concerns (VDC at $D600, MMU at $D500 — both
  C128-only); the C64 IODispatcher is a strict subset. Lift only
  the C64 lines (VIC-II, SID, Color RAM, CIA1, CIA2).

## Commit cadence

One commit per logical unit. If chip prerequisites are missing,
stop after step 0 and surface the chip-port TODOs.

0. **Chip-prerequisite survey** (no code commit — output a status
   report). If any of {VIC-II, SID, CIA, MOS6510 CPU port} missing
   from `Chips.MOS`, file per-chip TODOs and STOP.
1. **Package scaffolding** (csproj, README, sln, Directory.Build.props,
   global.json, nuget.config) — empty package builds.
2. **`C64MachineConfig` struct + `C64MachineVariant` enum** lifted
   from the legacy `IsPAL` + clock constants. Unit-tested
   `ForVariant` / `ParseConfigId` round-trips.
3. **ROM byte arrays** in `Roms/C64BasicRom.cs`, `C64KernalRom.cs`,
   `C64CharRom.cs`. Lifted verbatim from legacy `ROMChips/`.
4. **`C64BankSwitch`** with the 32-entry table + `C64BankSwitchTests`
   exercising all 32 latch states.
5. **`C64IODispatcher`** with sub-page routing + `C64IODispatcherTests`.
6. **`C64Machine` sealed `[Machine]` class** (CPU + bus + ROMs +
   bank-switch + IO dispatcher + chip wiring) + `C64MachineVariantTests`
   for all 4 configIds.
7. **NormalCartridge + `C64CartridgeFactory`** + storage-slot
   registration + minimal cartridge round-trip test (load a known
   .crt header, verify GAME/EXROM lines).
8. **`READY.` boot regression test** for the PAL default configId.
9. **Per-machine perf gate** + `perf/perf-history.jsonl` first entry.
10. **README + CHANGELOG**.

Status update after each commit — one-paragraph summary in chat:
what landed, test count + green/red, what's next. Don't push to
remote without explicit user authorization.

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across the new fixtures (variant smoke + bank-switch +
   IO dispatcher + cartridge + boot + perf gate).
3. `READY.` boot result for PAL (PASS expected).
4. Construction-only result for NTSC / C64C / SX-64 (PASS expected
   for all; boot test for NTSC also OK to run if PROM differences
   are nil, which they are for stock KERNAL R03).
5. Perf gate measurement on the PAL boot loop.
6. Honest list of unknowns / blockers encountered, especially any
   chip-port shortfalls discovered.
7. Recommended next package / next port — likely VIC-20 (same CPU,
   smaller chip set) or BBC Micro (same CPU, different system bus).

## Cross-references

- **Companion briefs**:
  - `DOCS/Architecture/vic20-machine-port-briefing.md` — VIC (not
    VIC-II), VIA×2 instead of CIA×2; reuses MOS6502.
  - `DOCS/Architecture/c128-machine-port-briefing.md` — dual-CPU
    (MOS8502 + Z80), VIC-II + VDC 8563, MOS8722 MMU; the C64
    IODispatcher is a strict subset of the C128 one.
  - `DOCS/Architecture/bbcmicro-machine-port-briefing.md` — same
    CPU, different chip set.
- **Variant source of truth** (such as it is — currently just an
  `IsPAL` boolean + two clock constants):
  `Emulated.Machines/Commodore/C64/C64Machine.cs:102-112`.
- **Bank-switching table source of truth**:
  `Emulated.Machines/Commodore/C64/C64Memory.cs:156-193`
  (`InitMemoryConfiguration`).
- **PLA latch logic**:
  `Emulated.Machines/Commodore/C64/C64Memory.cs:217-250`
  (`SwitchMemoryBank`).
- **Region resolver**:
  `Emulated.Machines/Commodore/C64/C64Memory.cs:267-389`
  (`FindMemoryBank`).
- **Legacy IO mapping (mixed C64+C128 — extract C64 subset only)**:
  `Emulated.Machines/Commodore/CommodoreIODeviceMapping.cs:67-100`.
- **Cartridge base class**:
  `Emulated.Machines/Commodore/C64/C64Cartridge/CartridgeCommon/CartridgeBase.cs:43-66`
  (`CartridgeHW` enum, 20 types).
- **Cartridge factory**:
  `Emulated.Machines/Commodore/C64/C64Cartridge/CartridgeFactory.cs`.
- **ROM hooks (file + console)**:
  `Emulated.Machines/Commodore/C64/ROMHooks/FileIO.cs`,
  `Emulated.Machines/Commodore/C64/ROMHooks/ConsoleIO.cs`.
- **Legacy MOS6510 CPU port**:
  `Emulated.HW/MOS/MMU/MOS6510CpuPort.cs`.
- **Legacy VIC-II chip** (port target for `Chips.MOS`):
  `Emulated.HW/MOS/Video/VIC-II/` (11 source files including
  `MOS6569.cs`, `BorderUnit.cs`, `GraphicsUnit.cs`, `RasterUnit.cs`,
  `SpriteUnit.cs`, `VideoMatrix.cs`).
- **Legacy SID chip** (port target for `Chips.MOS`):
  `Emulated.HW/MOS/Sound/SID/` (5 source files) and
  `Emulated.HW/MOS/Sound/CadaverSID/` (the actually-used implementation
  per `CommodoreIODeviceMapping.cs:33`).
- **Legacy CIA chip** (port target for `Chips.MOS`):
  `Emulated.HW/MOS/CIA/` (10 source files, including
  `MOS6526.cs`).
- **Dragon32 reference port** (same shape — single class, expansion
  cart slot, multiple IExpansionCard types via factory):
  `src/Machines/DragonData/RetroCore.Machines.Dragon/src/Dragon32Machine.cs`.
- **MAME reference**: `E:\Dev\Emulators\mame\src\mame\commodore\c64.cpp`
  (per memory `reference_mame_location.md`) — chip register layouts,
  PLA truth table, exact memory map.
- **VICE reference**: the canonical open-source C64 emulator; useful
  for cross-checking VIC-II raster timing, SID filter quirks, and
  CIA edge-case behaviour. Source not bundled with this project but
  available at https://vice-emu.sourceforge.io/.
- **C64 documentation**:
  - https://www.c64-wiki.com/wiki/Bank_Switching — the 32-mode table.
  - https://sta.c64.org/cbm64mem.html — the C64 memory map.
  - https://skoolkid.github.io/sk6502/c64rom/maps/all.html — KERNAL
    + BASIC ROM disassembly with labelled entry points.
  - https://github.com/mist64/c64ref — Ultimate Commodore 64
    Reference.
- **Memory entries to consult**:
  `nuget_expansion_card_pattern.md`, `feedback_never_subclass_isystembus.md`,
  `feedback_use_machinebuilder_for_all_machines.md`,
  `feedback_never_change_unit_tests.md`,
  `feedback_preserve_comments_on_migration.md`,
  `feedback_vram_fastpath_shadow.md`,
  `feedback_perf_gate_machine_adaptive.md`,
  `feedback_no_ilogger_use_purpose_built_logger.md`,
  `feedback_zero_alloc_hot_path.md`,
  `feedback_analyse_reuse_before_coding.md`,
  `nuget_machine_file_drop.md`.
