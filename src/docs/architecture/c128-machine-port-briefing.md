# Commodore 128 Machine Port — LLM Briefing

Self-contained brief for porting the **Commodore 128** machine
family (C128 flat / C128D / C128DCR) into the RetroCoreLabs NuGet
ecosystem. Read this end-to-end before writing any code. The
companion skills and architecture docs cited inline are
authoritative — when this brief disagrees with a skill, the skill
wins.

> **Status when this brief was written (2026-05-17):**
> - `RetroCore.Machines.C128` exists as a folder
>   with `TODO.md` only — no .csproj, no scaffolding yet.
> - `RetroCore.CPU.MOS6502` and
>   `RetroCore.CPU.Z80` are both on master (Z80
>   has the full Load / Arithmetic / Control / IO / CB / DDFD /
>   ED / DDCB-FDCB instruction-set families with passing tests
>   and a perf gate).
> - `RetroCore.Chips.MOS` contains ONLY the MOS6522
>   VIA at this time. **Every chip the C128 needs is absent**:
>   VIC-II (MOS6569), VDC (MOS8563), SID (MOS6581/8580), CIA
>   (MOS6526), MMU (MOS8722), CPU port (MOS6510CpuPort). All exist
>   in `Emulated.HW/MOS/...` and have to be lifted into
>   `Chips.MOS`. **This is the dominant prerequisite cost** of the
>   C128 port — bigger than any single Sun-3/Sun-4c chip wave.
> - `RetroCore.Machines.C64` is also empty (TODO
>   only). The C128 and C64 ports overlap on every shared chip
>   (VIC-II, SID, CIA, 6510 CPU port), so coordinate with whoever
>   takes the C64 brief — the chip ports should be done **once**
>   and consumed by both machines.
> - `RetroCore.Machines.CpmZ80` is on master and
>   is the canonical reference for **how a Z80 machine wires
>   I/O port handlers, ROM overlays, and disk** through the new
>   stack. Read its `CpmZ80Machine.cs` before designing the
>   C128's CP/M mode.
> - **Legacy reality check:** `Emulated.Machines/Commodore/C128/
>   C128Machine.cs:122` instantiates `new Cpu6502(systemBus)` and
>   the comment on `cpu_z80` is `// Doesnt seem to work, it boots
>   up with 128`. The legacy C128 **never actually ran the Z80**;
>   CP/M mode is unimplemented in legacy. This brief treats CP/M
>   mode as a stretch goal — see "What you can defer".

## Hard rules — non-negotiable

1. **Use canonical `SystemBus` + `MachineBuilder` everywhere.** No
   `C128Memory : ISystemBus` (the legacy shape — DO NOT lift).
   No `SystemBusAdapter`. Memory composition is done by
   `MachineBuilder` with overlays for the MMU-driven bank
   switches. See `retrocore-machine-integration`.
2. **Preserve every comment verbatim** when lifting code from
   `Emulated.Machines/Commodore/C128/` and `Emulated.HW/MOS/`.
   The C128 memory map / MMU register documentation is dense
   and load-bearing — keep every URL citation, every datasheet
   reference, every cubic.org / pagetable.com / klasek.at link
   (memory `feedback_preserve_comments_on_migration`).
3. **Never modify the existing MOS6502 / Z80 CPU tests** to make
   this code compile. If a test would fail, the new code is
   wrong (memory `feedback_never_change_unit_tests`).
4. **No LINQ, no `foreach`, no closures on hot paths, no
   `Microsoft.Extensions.Logging`.** Use
   `RetroCore.Common.Logger`.
5. **No Claude / AI attribution in git commits.**
6. **C128 native mode boot-to-`READY.` is the regression gate.**
   The legacy emulator boots C128 BASIC 7.0 to the `READY.`
   prompt with the bundled Norwegian KERNAL; the port must
   match. C64 compat mode and CP/M mode are bonus / stretch.
7. **Use PowerShell on Windows for builds** — never bare bash with
   `cd /d` (the user has been emphatic about this).
8. **Shared chips MUST go in `Chips.MOS`, not in the C128 package.**
   VIC-II, SID, CIA, MMU 8722, VDC 8563, 6510 CPU port all live
   in `Chips.MOS` so the C64 / VIC-20 ports can reuse them.
   Machine-specific glue (the CommodoreIODeviceMapping-style
   register-router) stays in the machine package, or moves into
   a shared `Chips.MOS.Commodore` helper if the C64 and C128
   genuinely need the same router shape (analyse first —
   memory `feedback_analyse_reuse_before_coding`).

## Skills required reading (read in this order)

- `retrocore-machine-integration` — the canonical machine
  pattern, `[Machine]` attribute, debugger wiring, sound /
  display discovery, storage, expansion cards (the C128
  cartridge port is an `IExpansionCard` per
  `nuget_expansion_card_pattern`).
- `retrocore-csharp` — coding standards, member ordering,
  naming, performance prohibitions (no LINQ, no foreach, no
  closures on hot paths, ring buffers, Span, ArrayPool).
- `retrocore-cpu-test`, `retrocore-cpu-design` — apply per the
  relevant unit-test patterns. The C128 port itself does NOT
  port a CPU (both already exist), but the chip ports it
  prerequisites must follow the chip-test patterns.
- `retrocore-cpu-mmu` — **read for context only**. The MOS8722
  is NOT an MMU in the `IAddressTranslator` sense (no VA→PA
  paged translation, no TLB). It's a bank-switching register
  file. **Do NOT plug 8722 into `cpu.State.Translator`** — that
  surface is for machines with hardware page tables (Sun-3,
  Sun-4c, Mac IIci). The 8722's bank-switch logic lives in the
  bus-overlay composition path.
- `retrocore-debugger-spaces` — DAP wire protocol for memory
  spaces. The C128 doesn't need PIL filtering, but it DOES need
  multiple distinct address spaces because the MMU exposes
  bank 0 / bank 1 / bank 2 / bank 3 / ROM bank 0..3 / IO at
  different windows. Survey whether `phys:0x010000`-style space
  prefixes work for bank discrimination, or whether the bus
  needs a new space discriminator.

## What you're porting — the variant table

The legacy code at `Emulated.Machines/Commodore/C128/C128Machine.cs`
hardcodes one variant: 128 KB RAM, flat C128 (Carl-style).
The real Commodore 128 family had three physical incarnations,
all with **identical logic boards** — the differences are
case + drive + monitor packaging:

| configId | RAM | Drive | Display | Video output | Notes |
|---|---|---|---|---|---|
| `"flat"`   | 128 KB | external 1571 | external monitor | composite + RGBI | "Commodore 128" — the hang, 1985 launch. **Default for `new C128Machine()`** — matches the legacy. |
| `"d"`      | 128 KB | internal 1571 | external monitor | composite + RGBI | "C128D" — desktop case with built-in 1571, plastic, 1985–86 |
| `"dcr"`    | 128 KB | internal 1571 | external monitor | composite + RGBI | "C128DCR" — metal case, cost-reduced board, 1987 |

The configId selects **case-level tunables only** (built-in
drive presence, internal-vs-external 1571 wiring). The CPU,
MMU, VIC-II, VDC, SID, CIA-1, CIA-2, and ROM contents are
identical across all three. A **single `[Machine]` class**
covers all three — config-driven per `retrocore-machine-
integration` §"Layer 6 — Variant pattern".

> **Why not split `c128` and `c128d` into separate `[Machine]`
> classes?** Per the same Layer 6 guidance: the difference is
> entirely "internal 1571 enabled/disabled" — pure config
> tunable. No memory map change, no chip change, no ROM
> change. A separate class would be cargo-culted.

> **Why no `"c128cr"` cost-reduced flat variant?** The "CR"
> motherboard ships in the DCR case only; there was no flat
> CR. Don't invent variants the hardware didn't make
> (memory `feedback_port_legacy_dont_invent`).

There is no 256 KB variant in the official lineup. The
legacy `C128Memory(256*1024)` ctor branch (Memory.cs:289)
exists but has a comment "Doesnt seem to work, it boots up
with 128" — leave the 256 KB code-path defensible in
`C128MachineConfig` (`MemoryKb` field) but default to 128 KB
and DO NOT ship a 256 KB configId.

## Package layout — one package, one `[Machine]` class

```
src/Machines/Commodore/RetroCore.Machines.C128/
  RetroCore.Machines.C128.sln
  Directory.Build.props
  global.json
  nuget.config
  src/
    RetroCore.Machines.C128.csproj
    docs/README.md
    C128MachineConfig.cs         ← struct + C128MachineVariant enum
                                   (Flat / D / DCR), MemoryKb tunable
    C128Machine.cs               ← sealed, [Machine(Id="c128")]
                                   single class covers all 3 variants
    Modes/
      C128Mode.cs                ← enum: Native | C64Compat | CpM
      C128ModeSelector.cs        ← runtime mode switch (see "Dual-CPU pattern")
    Rom/
      C128KernalRom.cs           ← lifted from C128/ROMChips/KernalChip.cs
      C128BasicRom.cs            ← lifted from C128/ROMChips/BasicChip.cs (lo + hi)
      C128CharRom.cs             ← lifted from C128/ROMChips/ChargenChip.cs
      C128Z80BiosRom.cs          ← lifted from C128/ROMChips/Z80Bios.cs (4 KB)
    Cartridge/
      C128Cartridge.cs           ← IExpansionCard implementation, lifted
                                   from C128/C128Cartridge/* (4 files)
      C128CartridgeFactory.cs    ← .crt parser, lifted verbatim
  tests/
    RetroCore.Machines.C128.Tests.csproj
    C128MachineVariantTests.cs   ← exercises 3 configIds + 128/256 KB rejection
    C128NativeBootTests.cs       ← regression gate: BASIC 7.0 READY. prompt
    C128C64CompatBootTests.cs    ← bonus gate: GO 64 / cart-triggered C64 mode
    Cpm/
      C128CpmBootTests.cs        ← stretch gate: Z80 takes initial control
```

Chip prerequisites land in their own package (`Chips.MOS`)
with their own commits — **not** inside this package. The
C128 port consumes them.

## Class hierarchy (1 class, not 3)

```
MachineBase                                    (existing, Machines.Base)
 └── C128Machine            sealed,
                            [Machine(Id="c128", DisplayName="Commodore 128")]
       — Single class covers all 3 within-family variants.
       — Holds: SystemBus _bus,
                Cpu6502 _cpu6502  (the 8502, always present),
                CpuZ80  _cpuZ80   (always constructed, may be idle),
                ICpuBase _activeCpu  (one of the above, swapped by
                                      MMU register write + mode selector),
                MOS6569 _vicII, MOS8563 _vdc, MOS6581 _sid,
                MOS6526 _cia1, _cia2, MOS8722 _mmu, MOS6510CpuPort _cpuPort,
                C128Mode _mode  (Native / C64Compat / CpM).
       — Wires VIC-II → IRQ to active 6502, CIA-1 → IRQ, CIA-2 → NMI.
       — Wires VSYNC from VIC-II AND VDC (both display chips via
         EnableDisplayChipAutoEvents on MachineBase).
       — Takes configId ∈ {"flat","d","dcr"}; maps to
         C128MachineVariant; constructs from
         C128MachineConfig.ForVariant(...).
```

One `[Machine]`-decorated class because every within-family
difference is config-driven (internal 1571 presence, that's
literally the only board-level delta). No `C128MachineBase`
abstract — there's nothing to share with, and a one-deep
sealed class is cleanest.

Host UI gets ONE entry ("Commodore 128"); user picks
"Flat" / "D" / "DCR" from a variant dropdown the host
catalogue surfaces from `C128MachineVariant`.

## Bus composition — the MMU-driven overlay dance

The C128 memory map is **the worst-case overlay scenario**
covered by `nuget_expansion_card_pattern`. Every 16 KB / 8 KB /
4 KB block from `0x0000`..`0xFFFF` can be either RAM (from one
of two 64 KB blocks), ROM (one of four ROMs: BASIC lo, BASIC
hi, KERNAL, character), or I/O (the `0xD000`..`0xDFFF` chip
window), gated by the **MOS8722 MMU Configuration Register
($FF00)** + the **Pre-Configuration Registers ($FF01..$FF04)**
+ the **RAM Configuration Register ($D506)** + the per-CPU
zero-page-and-stack relocation pointers.

```csharp
// Inside C128Machine.ctor:
SystemBus bus = new MachineBuilder()
    .WithCpuType(CpuArchitecture.MOS6502)   // 8502 is API-compatible with 6502
    .Memory()
        // RAM blocks 0 + 1 (always present), 2 + 3 (only if MemoryKb == 256).
        // The MMU's bit 7-6 of MMUCR selects which 64 KB block the CPU sees.
        // The 8722 owns the bank-select decision; the bus uses overlays
        // gated by the MMU's bank-select state.
        .Ram(0x0000, 0xFFFF, "RAM0", useFastPath:false)   // bank 0
        // RAM1 is installed via overlay keyed on MMUCR bits [7:6]

        // 6510-style on-chip I/O port (the 8502 has the same: $00/$01).
        // Per cubic.org/~doj/c64/mapping128.pdf, this is wired to the
        // CPU itself, not the bus. The MOS6510CpuPort chip wrapper
        // handles the read/write at $00/$01 and exposes bits to the
        // address dispatch (color-RAM bank selector bits 0/1).
        .Chip(_cpuPort, "CPUPort", 0x0000, 0x0001)

        // I/O block window — $D000..$DFFF — only visible when MMUCR
        // bit 0 == 0. When the bit flips, this block becomes either
        // RAM or character ROM depending on MMUCR bits [5:4].
        // The InstallOverlay verb on ISystemBus is the right
        // mechanism — see nuget_expansion_card_pattern.
        .Chip(_vicII,   "VIC-II", 0xD000, 0xD03F)
        .Chip(_vdc,     "VDC",    0xD600, 0xD601)   // 2-reg interface
        .Chip(_sid,     "SID",    0xD400, 0xD41F)
        .Chip(_cia1,    "CIA1",   0xDC00, 0xDC0F)
        .Chip(_cia2,    "CIA2",   0xDD00, 0xDD0F)
        .Chip(_mmu,     "MMU",    0xD500, 0xD50B)
        // Color RAM at $D800..$DBFF — 1 KB nybble RAM, two banks
        // (CPU-visible bank selected by CPU-port bit 0, VIC-visible
        // bank selected by CPU-port bit 1).
        .Chip(_colorRam, "ColorRAM", 0xD800, 0xDBFF)

        // ROMs — installed as overlays keyed on MMUCR bits.
        // ROM bank composition (when enabled):
        //   $4000..$7FFF — BASIC low (16 KB)
        //   $8000..$BFFF — BASIC high (16 KB)
        //   $C000..$CFFF — Screen editor (4 KB, part of "KERNAL complete")
        //   $D000..$DFFF — Character ROM (when IO disabled)
        //   $E000..$FFFF — KERNAL (8 KB, part of "KERNAL complete")
        // The "KERNAL complete" is one 16 KB chip mapped $C000..$FFFF.
        // Each ROM overlay is installed but starts DISABLED; MMU
        // writes flip overlay.Enabled.

        // MMU $FF00..$FF04 — these five registers are mirrored to
        // EVERY bank so an MMU register write is reachable regardless
        // of current bank selection. The 8722 chip wrapper installs
        // a 5-byte chip surface globally on the bus, and the
        // bank-select overlay does NOT cover $FF00..$FF04.
    .Build();
```

Notes:

1. **The MMU is a chip, not a translator.** It exposes 11
   registers ($D500..$D50B + the mirrored $FF00..$FF04
   pre-configuration set). Writes to those registers update
   internal bank-select state; the chip then calls
   `bus.SetOverlayEnabled(...)` to flip the ROM / RAM / IO
   overlays for the affected windows. The CPU never sees a
   translator — every address it produces is dispatched by
   the bus directly. **Do NOT set `cpu.State.Translator`** on
   either CPU.

2. **`useFastPath:false` on RAM0 is mandatory** because the
   bus overlays the VIC-II / SID / CIA / MMU on top of the
   `$D000..$DFFF` window when IO is enabled; the fast-path
   RAM would swallow chip writes (memory
   `feedback_vram_fastpath_shadow`).

3. **Color RAM at $D800..$DBFF is two physical banks of 1 KB
   each** — the CPU-port bits 0/1 select which one the CPU
   and the VIC-II see. Implement as a single `ColorRam` chip
   that internally holds `byte[2,1024]` and looks at the
   CPU-port register on every read/write.

4. **`$FF00..$FF04` mirroring** is the 8722's "I'm always
   reachable" guarantee. The chip wrapper installs this
   5-byte region as a global chip surface that wins
   precedence over bank-select overlays — verify
   `MachineBuilder` overlay-precedence rules support this,
   or extend the API if not (memory
   `feedback_capability_contracts_in_abstractions`).

5. **Common RAM** (1K/4K/8K/16K at bottom and/or top of the
   address space) is governed by the **RAM Configuration
   Register ($D506)**. When common RAM is enabled at the
   bottom, addresses in the common range hit RAM bank 0
   regardless of which bank the MMU is otherwise mapping.
   Implement as a thin RAM bank 0 overlay that the 8722
   enables/disables on $D506 writes.

6. **Zero-page and stack relocation** — the 8722 can move
   page 0 and page 1 to any 256-byte boundary within either
   RAM block. Reference: `C128Memory.cs:135-207`
   `TranslatePageAddress`. This is per-CPU-fetch translation
   and the legacy implements it inline in
   `FindMemoryBank`. In the new stack, it belongs on the
   MMU chip itself: expose `MOS8722.GetZeroPageBase()` /
   `GetStackBase()` and have the bus dispatch consult them
   on every access to `$0000..$01FF` via an overlay that
   the MMU enables on `$D507/$D508` writes. Alternative:
   make the 8722 register an `IAddressTranslator` after
   all, but only for the page-0/1 case — discuss before
   coding (see "Honest unknowns" #4).

## Dual-CPU pattern — THE big decision

The C128 has TWO CPUs on the same bus:

- **MOS 8502** — a 6502 variant with on-chip I/O port (the
  same `MOS6510CpuPort` chip used by the C64). Runs at
  ~1 MHz (slow) or ~2 MHz (fast, with VIC-II clock
  stretching). API-compatible with the existing
  `RetroCore.CPU.MOS6502.Cpu6502`.
- **Zilog Z80A** — 4 MHz. Runs CP/M Plus 3.0. Boots first
  on power-on (per cubic.org mapping128.pdf: "the computer
  always starts out in CP/M mode. When you first turn on
  power, the Z80 microprocessor has control before the
  8502 is allowed to take over"); the Z80 BIOS at
  `$0000..$0FFF` (4 KB Z80 BIOS ROM) runs the boot
  handshake and then surrenders control to the 8502.

The MMU's **Configuration Register bit [0] of $D505** is the
CPU-select bit: 0 = 8502, 1 = Z80. Writing this bit halts
the active CPU and starts the other. Reset places the bit
at "Z80 active".

**The two patterns we have to choose between:**

### Option A — one `CpuBase` pointer, swap on MMU write

```csharp
public sealed class C128Machine : MachineBase
{
    private readonly Cpu6502 _cpu6502;
    private readonly CpuZ80  _cpuZ80;
    private CpuBase _activeCpu;   // = base.Cpu

    // MMU subscribes: when $D505 bit 0 flips, the MMU raises
    // CpuSwitched(byte newCpuId); the machine handler swaps
    // _activeCpu and copies any shared bus-affecting state.
}
```

Pros:
- Only one CPU executes per dispatcher tick — no two-CPU
  schedule juggling, no race on the bus.
- Matches the real hardware (the inactive CPU is electrically
  held in reset / bus-tristated).
- Simpler debugger story: one PC, one register set visible
  at a time (the inactive CPU's state freezes in place).

Cons:
- `MachineBase.Cpu` is single-valued (the canonical
  pattern). The swap has to update `base.Cpu` too, and any
  CLI / DAP code holding the old reference goes stale.
- The "active CPU" concept doesn't exist in any current
  machine in the NuGet ecosystem — this is a new
  capability that may need a small addition to
  `MachineBase` (e.g. `SwapActiveCpu(CpuBase)` virtual).

### Option B — both CPUs tick every dispatcher cycle, one is in HALT

```csharp
// Scheduler ticks both Cpu6502 and CpuZ80 every cycle.
// The inactive one is held in a special "BusOff" state where
// ExecuteOne is a no-op.
```

Pros:
- No `base.Cpu` swap. Both CPUs are independently
  debuggable.
- Closer to MAME-style multi-CPU machines.

Cons:
- Two CpuBase instances on `MachineBase` is off-pattern —
  every existing machine has exactly one.
- Scheduler / clock pacing gets messy because the 6502 and
  Z80 want different ClockSpeed values.
- Wastes cycles on the no-op tick.

### Recommendation: Option A, with one extension

Adopt Option A. Add a single new virtual on `MachineBase`:

```csharp
protected virtual void SwapActiveCpu(CpuBase newCpu)
{
    // Default impl: assign to Cpu, raise OnActiveCpuChanged event.
    // Hosts listen to OnActiveCpuChanged to refresh debugger view.
}
```

The C128Machine ctor wires `_mmu.OnCpuSelectChanged += idx => SwapActiveCpu(idx == 0 ? _cpu6502 : _cpuZ80)`. The DAP server and CLI subscribe to `OnActiveCpuChanged` to know which register set to surface. The inactive CPU's `State` struct stays intact, untouched — it resumes from its last PC when re-selected.

**This Option A choice is the architectural commitment of this brief.** If you discover during implementation that the bus contention is non-trivial (e.g. the Z80 holds DRAM refresh while the 8502 runs), revisit with the user before changing the pattern.

## Three modes: Native / C64 Compat / CP/M

```csharp
public enum C128Mode
{
    Native,      // 8502 active, BASIC 7.0 ROM, full 128 KB visible
    C64Compat,   // 8502 active, C64 BASIC + KERNAL ROMs, 64 KB visible only
    CpM          // Z80 active, CP/M Plus 3.0 from boot disk, 64 KB visible
}
```

Mode selection is **runtime, not construct-time**. The 8722
MMU + the boot logic decide which mode the machine is in:

- **Reset → Z80 takes control** (CpM transition state). The Z80
  BIOS at `$0000..$0FFF` checks a few things, then writes the
  MMU bit to surrender to the 8502.
- **8502 starts → looks at three triggers**:
  - Is a C64 cartridge present (game cart with C64 signature)?
    → switch to C64Compat mode.
  - Is the Commodore key held down? → C64Compat mode.
  - Is a CP/M boot disk present in drive 8? → return control
    to Z80, CpM mode.
  - Otherwise → Native mode, jump to BASIC 7.0 cold start.

Mode switching at runtime requires the bus to swap which set
of ROMs are loaded into the overlay slots:

| Mode | $A000..$BFFF | $D000..$DFFF | $E000..$FFFF |
|---|---|---|---|
| Native | BASIC hi | IO (or char ROM if MMUCR.IO=0) | KERNAL |
| C64Compat | C64 BASIC ROM | IO | C64 KERNAL ROM |
| CpM | RAM | RAM | RAM (Z80 sees flat 64 KB) |

**C64 Compat needs the C64 ROMs.** Lift them from the C64 port
(once that brief lands) or bundle them in `Rom/C64BasicRom.cs`
+ `Rom/C64KernalRom.cs` inside the C128 package. Cross-reference
the C64 brief when it's written — if it ships those ROMs, take
a `ProjectReference` on `Machines.C64` for the ROM byte-arrays
only (no machine logic dependency).

**The configId could ALSO pick a default mode** (e.g. `c128/cpm`),
but the more authentic shape is `configId` = case-style (Flat /
D / DCR) and **mode is runtime-selected by the hardware
triggers**. Brief says: pick runtime-selected. The configId
stays case-only.

## CPU + MMU plug-in wiring

```csharp
// C128Machine.ctor:
_cpuPort = new MOS6510CpuPort(0x0000);   // installed in bus at $00/$01
_mmu     = new MOS8722();
_vicII   = new MOS6569(palMode: _config.IsPal);
_vdc     = new MOS8563(displayMode: _config.IsPal ? VdcDisplayMode.Pal : VdcDisplayMode.Ntsc);
_sid     = new MOS6581();   // or 8580 per variant if needed
_cia1    = new MOS6526();
_cia2    = new MOS6526();
_colorRam = new ColorRamChip(_cpuPort);   // reads CPU-port for bank select

SystemBus bus = /* MachineBuilder as above */;

_cpu6502 = new Cpu6502(bus);
_cpuZ80  = new CpuZ80 (bus);
// 8502 clock:
_cpu6502.ClockSpeed = _config.IsPal ? 985_248.0f : 1_022_727.0f;
// Z80 clock (independent — Z80 takes its own ticks):
_cpuZ80.ClockSpeed  = _config.IsPal ? 1_970_000.0f : 2_045_000.0f;  // 2× 8502

// Wire IRQ routing (both CIA-1 and VIC-II IRQ → active CPU):
_cia1.OnIrqChanged   += level => _activeCpu.SetIrq(level);
_vicII.OnIrqChanged  += level => _activeCpu.SetIrq(level);
_cia2.OnNmiChanged   += level => _activeCpu.SetNmi(level);   // RESTORE key / cart

// Wire MMU → bus overlay updates:
_mmu.OnConfigChanged += mmucr => UpdateBankOverlays(mmucr);
_mmu.OnRamConfigChanged += rcr => UpdateCommonRamOverlay(rcr);
_mmu.OnCpuSelectChanged += idx => SwapActiveCpu(idx == 0 ? _cpu6502 : _cpuZ80);

// Reset starts with Z80 active per the real hardware:
_activeCpu = _cpuZ80;
base.Cpu = _activeCpu;

EnableDisplayChipAutoEvents();   // VSYNC from both VIC-II AND VDC
EnableDeviceScheduler();          // auto-ticks all chips
```

**Do NOT add a `Cpu_OnClockOut` handler that manually ticks
chips.** The DeviceScheduler does it (memory
`feedback_use_machinebuilder_for_all_machines` /
`retrocore-machine-integration` §"Layer 7"). The legacy
`Cpu_OnClockOut` at C128Machine.cs:343 manually calls
`mem.Clock(ii)` and then routes interrupts; the equivalent in
the new pattern is event-driven (CIA / VIC-II raise IRQ
events when their internal state asserts the line).

## Per-chip wiring summary

| Chip | Package | Surface | Bus address | Notes |
|---|---|---|---|---|
| MOS6510CpuPort | Chips.MOS (port from `Emulated.HW/MOS/MMU/MOS6510CpuPort.cs`) | IMemoryDevice | $0000-$0001 | DDR + data; bits 0/1 drive color-RAM bank, bit 2 cassette, bits 3-5 LORAM/HIRAM/CHAREN (C64 mode) |
| MOS8722 MMU | Chips.MOS (port from `Emulated.HW/MOS/MMU/MOS8722.cs`) | IMemoryDevice (×2 — $D500-$D50B + $FF00-$FF04 mirror) | as listed | Owns bank-select state; raises events on register writes |
| MOS6569 VIC-II | Chips.MOS (port from `Emulated.HW/MOS/Video/VIC-II/MOS6569.cs` + 8 supporting files) | IMemoryDevice + IDisplayChip | $D000-$D03F | 40-column display, sprite engine, raster IRQ |
| MOS8563 VDC | Chips.MOS (port from `Emulated.HW/MOS/Video/VDC/MOS8563.cs`) | IMemoryDevice + IDisplayChip | $D600-$D601 | 80-column display, separate 16 KB VRAM (NOT in main bus) |
| MOS6581 SID | Chips.MOS (port from `Emulated.HW/MOS/Sound/CadaverSID/...`) | IMemoryDevice + ISoundChip | $D400-$D41F | 3 voices + filter; CadaverSID engine is reference |
| MOS6526 CIA-1 | Chips.MOS (port from `Emulated.HW/MOS/CIAv2/MOS6526v2.cs` + 6 files) | IMemoryDevice | $DC00-$DC0F | Keyboard matrix, joystick, IRQ source |
| MOS6526 CIA-2 | Chips.MOS (same chip, different instance) | IMemoryDevice | $DD00-$DD0F | Serial (IEC) bus, VIC bank-select, NMI source |
| ColorRamChip | Chips.MOS (new — split from CommodoreIODeviceMapping) | IMemoryDevice | $D800-$DBFF | Two 1 KB banks, CPU-port bits select |

The VDC's 16 KB VRAM is **NOT** addressable by the 8502 directly
— the CPU writes the VDC via the 2-register interface at
$D600/$D601 (address + data), and the VDC then performs the
VRAM access on its own. Implement VRAM as a private `byte[16384]`
inside `MOS8563`, not as a bus-attached RAM region. The 80-column
framebuffer is rendered by reading this private VRAM in the
VDC's `Tick`.

## Variants — config-driven inside the `[Machine]` class

```csharp
[Machine(
    Id = "c128",
    DisplayName = "Commodore 128",
    FolderName = "Commodore128",
    WindowTitle = "C128 Emulator",
    Description = "Commodore 128 (8502 + Z80, MMU 8722). Variants: Flat, D, DCR.",
    Family = "MOS6502+Z80",
    Vendor = "Commodore",
    ScreenWidth = 384, ScreenHeight = 272,   // VIC-II default; VDC adds 720x350
    XFactor = 2, YFactor = 2,
    Tags = new[] { "commodore", "c128", "mos6502", "z80", "8-bit", "home-computer" })]
[MediaDirectory(MachineMediaType.Disks,       "Disks",       ".d64 / .d71 / .d81 floppy images")]
[MediaDirectory(MachineMediaType.Cartridges,  "Cartridges",  ".crt cartridge images")]
[MediaDirectory(MachineMediaType.Tapes,       "Tapes",       ".tap / .t64 datasette images")]
[MediaDirectory(MachineMediaType.SaveStates,  "SaveStates",  "Save state files")]
[MediaDirectory(MachineMediaType.Screenshots, "Screenshots", "Screenshot files")]
[MediaDirectory(MachineMediaType.Programs,    "Programs",    ".prg / .p00 program files")]
[CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".crt")]
public sealed class C128Machine : MachineBase, IConfigurableMachine
{
    /// <summary>Default = Flat (the hang C128, 1985 launch model).</summary>
    public C128Machine() : this("flat") { }

    public C128Machine(string configId)
    {
        Config = C128MachineConfig.ForVariant(C128MachineConfig.ParseConfigId(configId));
        _bus    = BuildBus(Config);
        _cpu6502 = BuildSixtyFiveOhTwo(_bus, Config);
        _cpuZ80  = BuildZ80(_bus, Config);
        _activeCpu = _cpuZ80;
        base.Cpu  = _activeCpu;

        WireChips();
        WireRom();
        WireKeyboard();
        WireCartridgePort();
        EnableDisplayChipAutoEvents();
        EnableDeviceScheduler();
    }

    public C128MachineConfig Config { get; }
    public C128Mode CurrentMode { get; private set; }

    public event Action<CpuBase>? OnActiveCpuChanged;
    public event Action<C128Mode>? OnModeChanged;
}
```

The `C128MachineConfig` struct + `C128MachineVariant` enum live
in the `Machines.C128` package (not in `Chips.MOS`) because
they're machine-port concerns, not chip concerns. The struct
carries: `IsPal` (default true — Norwegian KERNAL), `MemoryKb`
(default 128), `HasInternal1571`, `IsCostReduced`.

## Tests required

### Variant-driven smoke fixtures

```csharp
[TestFixture]
public class C128MachineVariantTests
{
    [TestCase("flat")] [TestCase("d")] [TestCase("dcr")]
    public void Construction_BuildsBusAndCpusForEveryVariant(string configId)
    {
        C128Machine m = new C128Machine(configId);
        Assert.That(m.Bus, Is.Not.Null);
        Assert.That(m.Cpu, Is.Not.Null,
            "active CPU must be set (Z80 at reset)");
        Assert.That(m.Cpu, Is.InstanceOf<CpuZ80>(),
            "real hardware: Z80 takes control at power-on");
    }

    [Test]
    public void Construction_RejectsUnknownConfigId()
    {
        Assert.Throws<ArgumentException>(() => new C128Machine("256k"));
    }

    [Test]
    public void Construction_DefaultIsFlat()
    {
        C128Machine m = new C128Machine();
        Assert.That(m.Config.Variant, Is.EqualTo(C128MachineVariant.Flat));
    }
}
```

### Chip-port unit tests (in `Chips.MOS.Tests`, not this package)

One fixture per chip:
- `MOS8722Tests` — MMUCR / RCR / preconfig writes change overlays
- `MOS6569Tests` — raster IRQ at programmed line, sprite collisions
- `MOS8563Tests` — VDC 2-register interface, internal-VRAM round-trip
- `MOS6526Tests` — Timer A / B, TOD clock, keyboard matrix scan
- `MOS6581Tests` — voice 1 envelope, filter cutoff
- `MOS6510CpuPortTests` — DDR / data round-trip, IEC line gating

These tests live with the chip in `Chips.MOS.Tests` and gate
their respective chip commits. The machine port consumes the
chips after they pass.

### C128 native boot-to-`READY.` regression gate

```csharp
[TestFixture]
public class C128NativeBootTests
{
    [Test]
    [Timeout(60_000)]
    public void C128_Native_ReachesReadyPrompt()
    {
        C128Machine machine = new C128Machine();   // default = flat
        // After reset the Z80 runs first; it must surrender to the
        // 8502 within a few hundred cycles, then BASIC 7.0 cold-start
        // proceeds and writes "BASIC 7.0\nREADY.\n" to the screen
        // memory at $0400 (40-col text) within a few million cycles.
        machine.Reset();

        const int MaxInstructions = 50_000_000;
        bool readyDetected = false;
        for (int i = 0; i < MaxInstructions && !readyDetected; i++)
        {
            machine.Cpu.ExecuteOne();
            readyDetected = ScreenContains(machine, "READY.");
        }
        Assert.That(readyDetected, Is.True,
            "C128 native mode must reach BASIC 7.0 READY. prompt within 50M instructions");
    }

    private static bool ScreenContains(C128Machine m, string needle)
    {
        // Read 40 cols × 25 rows = 1000 bytes from $0400 in screen-code
        // and look for the needle (translated to screen codes).
        // Boring — write a helper, don't put it in the test fixture
        // body, and put it in a shared TestUtilities class.
    }
}
```

### C64 compat boot test (bonus, [Ignore]'d if not implemented)

```csharp
[TestFixture, Category("C64Compat")]
public class C128C64CompatBootTests
{
    [Test, Ignore("C64 compat mode pending C64 ROM bundling")]
    public void C128_C64Compat_ReachesC64ReadyPrompt() { ... }
}
```

### CP/M boot test (stretch, [Ignore]'d)

```csharp
[TestFixture, Category("CpM")]
public class C128CpmBootTests
{
    [Test, Ignore("CP/M mode pending Z80 BIOS ROM extraction + CP/M Plus boot disk")]
    public void C128_CpM_Z80TakesInitialControl() { ... }
}
```

### What you MUST NOT add as tests

- Tests that pin real-software behaviour beyond `READY.` —
  out of scope.
- Tests that require external .crt / .d64 files at runtime —
  bundle the boot media as resources or `[Ignore]`.
- Tests that depend on the Avalonia / SDL2 host or any UI.
- Tests that try to verify VDC pixel-exact output — VDC is a
  byzantine chip and pixel-perfect emulation is a separate
  multi-week effort.

## Per-machine perf gate

Mirror the Sun-3 brief shape: 1 M-instruction perf gate, hard
floor `> 1 000 000 instr/sec` on the C128 native boot inner
loop (8502 only, with Z80 inactive). Records to
`src/Machines/Commodore/RetroCore.Machines.C128/perf/perf-history.jsonl`.

Note: the dual-CPU pattern means the "active CPU" is what's
measured. A separate perf gate for CP/M mode (Z80 active) is a
follow-up — only worthwhile if CP/M mode actually boots.

## What you can defer

- **CP/M mode** entirely. The legacy never ran it (the Z80
  CPU was never instantiated). Construct the Z80 and stub the
  CPU-swap surface but mark the boot test `[Ignore]`. Stretch
  goal; reference the `CpmZ80Machine` port for the disk
  interface pattern when you do tackle it.
- **C64 compat mode** beyond construction. The 8502 + the
  C128 KERNAL is enough for the native boot gate. C64 compat
  needs the C64 ROMs and the C64-specific CPU-port semantics
  (LORAM/HIRAM/CHAREN bits) — that's mostly already in the
  `MOS6510CpuPort` chip if it's ported faithfully, but the
  full ROM swap is its own commit.
- **VDC 80-column display** beyond construction and basic
  register I/O. The VDC chip must construct, accept writes
  to its 2 registers, and store its internal VRAM, but
  pixel-accurate scanout can be a follow-up. The native boot
  test reads 40-col text from VIC-II screen memory ($0400),
  not from the VDC.
- **MOS8580 SID variant**. Ship 6581 only; 8580 is a
  follow-up (different filter characteristics).
- **256 KB RAM expansion**. Code-path exists in `C128MemoryConfig`
  but no configId selects it; the legacy comments confirm it
  doesn't actually boot.
- **Datasette tape support**. .tap / .t64 file loading can be
  follow-up; floppy + cart is enough for native boot.
- **REU (RAM Expansion Unit) cartridges** — defer.
- **GeoRAM / SuperCPU / other third-party expansions** —
  defer indefinitely.

## What you MUST NOT defer

- **MOS8722 MMU bank switching.** Without it, nothing boots
  in any mode. The BASIC 7.0 cold-start writes to MMUCR within
  the first dozen instructions to map BASIC ROM into the
  $4000..$BFFF window. The MMU + the bus-overlay verbs are
  the critical path.
- **The `$FF00..$FF04` global mirror.** Without it the very
  first MMU write fails because the boot ROM's MMU write goes
  through $FFxx, not $D5xx. Confirm `MachineBuilder` supports
  global-mirror overlays before the chip commit lands.
- **MOS6510CpuPort ($00/$01 register) on the 8502.** Without
  it the C128 reads garbage at $00/$01 and BASIC stack /
  zero-page relocation breaks instantly.
- **CIA-1 keyboard scan + IRQ at 60 Hz.** Without it BASIC
  thinks the keyboard is dead and never echoes the `READY.`
  prompt cursor. This is the gating piece for the regression
  test, not VIC-II video.
- **VIC-II raster IRQ + screen RAM at $0400.** The boot
  inner loop and the READY. detection both depend on it.
- **Some flavour of disk controller**, even a stub. The
  KERNAL's RAMTAS routine pokes at the IEC bus during boot;
  without at least a no-op CIA-2 PA/PB IEC handler it hangs.

## Honest unknowns to flag before committing

Survey first, then ask the user if any of these block progress:

1. **`MachineBuilder` overlay-precedence semantics.** The 8722's
   `$FF00..$FF04` mirror needs to win over every bank-select
   overlay. Verify
   `src/Core/RetroCore.SystemBus/src/MachineBuilder.cs`
   (or its overlay subsystem) supports a "global / always-on"
   overlay precedence tier, or extend the API. **Unverified.**

2. **`MachineBase.Cpu` swap semantics.** Adding `SwapActiveCpu`
   requires a small API addition. Survey
   `src/Core/RetroCore.Machines.Base/src/MachineBase.cs`
   first; if `Cpu` is `{ get; }` only, the swap needs a
   protected setter or a virtual. **Unverified — I did not
   open MachineBase.cs in this brief.**

3. **Whether `CpuZ80` and `Cpu6502` both share a `CpuBase`
   ancestor that `MachineBase.Cpu` can reference.** The Z80
   port has its own `CpuStateZ80`; the 6502 has its own
   state. The active-CPU swap depends on a common base type.
   **Unverified — quick check would resolve it but I didn't
   read CpuZ80.cs / Cpu6502.cs.**

4. **Zero-page / stack relocation placement.** Option A is
   "implement inline in the MMU chip + bus overlay";
   Option B is "make 8722 register as an
   `IAddressTranslator` for the page-0/1 range only". The
   second option is cleaner but contradicts the "8722 is
   not a translator" rule above. Ask before committing.

5. **VDC display chip vs `IDisplayChip` contract.** The VDC
   has its own private 16 KB VRAM, a programmable display
   resolution (640×200 / 720×350 typical), and a separate
   scanout pace from the VIC-II. Verify the `IDisplayChip`
   interface allows multi-display reporting (the legacy
   `EnableDisplayChipAutoEvents` supports it per the comment
   at C128Machine.cs:174); confirm the canonical host UI
   (Sdl2 / Avalonia) can render two framebuffers.

6. **C128 KERNAL variant selection.** The legacy loads
   `KernalChip.c128kernal_no` (Norwegian) because the original
   `c128kernal` "behaves odd with keyboard (like shift is
   stuck somehow)" (C128Machine.cs:142). The new port should
   default to the Norwegian KERNAL until the keyboard
   handling is debugged; the configId could pick KERNAL
   variant later. **Use the Norwegian ROM for the regression
   gate.**

7. **VIC-II clock-stretching for 2 MHz fast mode.** The 8502
   runs at 2 MHz when the VIC-II is disabled (40-col video
   off) or during VIC-II border / DMA-stolen cycles. The
   legacy C128Machine.cs:124 comment says "Fast mode (2 MHz)
   is handled by VIC-II clock stretching, not base clock"
   and runs the 8502 at the slow base rate. For the regression
   test, the slow rate is fine. Fast mode is a follow-up.

8. **CIA-2 IEC bus stub vs real.** Native boot needs the IEC
   lines to "not return junk" — a no-op handler that always
   reports "not present, no device" may be sufficient. The
   legacy emulator has serial hooks (`SendDataToSerialDevice`
   etc.) that are commented out as broken; the new port should
   try the clean no-op stub first.

9. **`RetroCore.Buses.SCSI`-style "IEC bus"
   package?** Per `nuget_buses_namespace_family`, peripheral
   buses get their own NuGet package. An IEC bus + 1541 / 1571
   drive emulation could be a separate
   `RetroCore.Buses.IEC` package — but for the
   C128 regression gate, a CIA-2-internal IEC stub is enough.
   Don't widen scope to a real IEC bus package without user
   signoff.

10. **C64 cartridge format compatibility.** The C128 accepts
    C64 cartridges (`.crt` format with C64 header) and treats
    them as a trigger to enter C64 compat mode. The
    `C128Cartridge*` files in legacy already handle this; lift
    them and consume the existing `IExpansionCard` infrastructure.

11. **Whether `Chips.MOS` should be split** once it holds
    VIC-II / VDC / SID / CIA / MMU / CPU-port. The package
    could grow to ~50 files. Consider whether
    `Chips.MOS.Video` / `Chips.MOS.Sound` sub-packages
    make sense — but `nuget_buses_namespace_family` precedent
    is **one package per vendor**, so probably keep it
    monolithic for now and split only if it becomes painful.

## Stop and ask

Do not guess. Stop and ask when:

- Any of the MOS chip ports (VIC-II, VDC, SID, CIA, MMU,
  CPU-port) are missing from `Chips.MOS` on master when you
  start. The C128 port can NOT proceed without them. The
  C128 and C64 briefs both depend on the same chip wave;
  coordinate.
- The 8722 MMU register-write → bus-overlay-update wiring
  doesn't fit the existing `ISystemBus.InstallOverlay /
  SetOverlayEnabled` verbs. Stop, describe the mismatch,
  propose the API extension, ask before extending.
- The active-CPU swap requires a `MachineBase.Cpu` setter
  that doesn't exist. Stop and ask for the smallest possible
  base-class extension.
- The DAP server / debugger story for "which CPU is active"
  isn't covered by existing watch / breakpoint surfaces.
  Read `retrocore-debugger-spaces` and ask.
- You find yourself wanting to subclass `ISystemBus` or build
  a `C128Memory : ISystemBus` to make something work. The
  legacy did this; the new pattern explicitly forbids it
  (memory `feedback_never_subclass_isystembus`).
- BASIC 7.0 hangs at a specific PC during boot and you can't
  identify which chip read returned the wrong value within
  30 minutes of investigation. Compare PC traces against
  legacy.

## Commit cadence

The C128 port is the **biggest Wave-1 port** because of the
chip wave. Strongly recommend separate commits per chip,
each gated by the chip's unit tests:

1. **Package scaffolding** — csproj, README, sln; empty
   package builds.
2. **`C128MachineConfig` struct + `C128MachineVariant` enum**
   lifted from legacy.
3. **`MOS6510CpuPort` chip** in `Chips.MOS` + unit tests.
   (Also unblocks C64 / VIC-20.)
4. **`MOS8722` chip** in `Chips.MOS` + unit tests.
5. **`MOS6526` CIA chip** in `Chips.MOS` + unit tests.
   (Also unblocks C64.)
6. **`MOS6581` SID chip** (or wrap the existing CadaverSID)
   in `Chips.MOS` + unit tests.
   (Also unblocks C64.)
7. **`MOS6569` VIC-II chip** in `Chips.MOS` + unit tests.
   (Also unblocks C64. **Largest chip port — split if
   needed**.)
8. **`MOS8563` VDC chip** in `Chips.MOS` + unit tests.
   (C128-specific; new port.)
9. **`ColorRamChip`** in `Chips.MOS` + unit tests.
10. **`C128Machine` sealed `[Machine]` class** — bus
    composition, chip wiring, Z80 + 6502 dual instantiation,
    active-CPU swap, variant smoke tests.
11. **C128 native boot-to-`READY.` regression test** —
    this is the gate.
12. **Per-machine perf gate** (8502-active inner loop).
13. **C128 cartridge IExpansionCard** + cart load test
    (.crt parser lifted from legacy).
14. **README + CHANGELOG**.
15. **(Stretch)** C64 compat mode + boot test.
16. **(Stretch)** CP/M mode + Z80 boot test.

Status update after each commit — one-paragraph summary in
chat: what landed, test count + green/red, what's next.
Don't push to remote without explicit user authorization.

**If the chip-port wave gets too big**, hand off chip ports
to a sibling agent so they can land in parallel — but
coordinate so VIC-II / SID / CIA / 6510-port are done **once**
and consumed by both C128 and C64 (and where applicable,
VIC-20).

## Final deliverable

When you've completed the scope above:

1. Table of commits with SHAs and one-line subjects.
2. Test count across the new fixtures (per-chip tests +
   variant smoke + native boot + perf gate + cart load).
3. Native boot-to-`READY.` result (PASS expected;
   instructions-to-prompt count recorded).
4. Construction-only result for the other 2 variants
   (PASS expected — variant difference is config only).
5. Perf gate measurement on the 8502 boot loop.
6. Per-chip perf measurements (VIC-II rasters/sec,
   CIA timer ticks/sec, SID samples/sec) if implemented.
7. Honest list of unknowns / blockers encountered.
8. Recommended next package / next port — likely the C64
   machine (now that all shared chips are landed) or the
   VIC-20 machine.

## Cross-references

- **Companion brief (when written)**: `DOCS/Architecture/c64-machine-port-briefing.md`
  — same chip wave, simpler memory map, no Z80, no MMU 8722.
  Coordinate so the chip ports are shared.
- **CP/M / Z80 reference**:
  `src/Machines/Generic/RetroCore.Machines.CpmZ80/src/CpmZ80Machine.cs`
  — canonical Z80 port shape, disk controller wiring, I/O port
  handlers. Use as the template for C128's CP/M-mode subsystem.
- **Dragon 32/64 reference**:
  `src/Machines/DragonData/RetroCore.Machines.Dragon/` —
  closest already-ported 8-bit home computer with VIC-style
  display + cartridge slot. Memory entry
  `dragon_nuget_port_complete.md` walks the canonical shape.
- **Variant table source of truth**:
  `Emulated.Machines/Commodore/C128/C128Machine.cs` (the
  legacy emulator's hardcoded 128 KB / Norwegian KERNAL
  defaults).
- **Legacy memory routing reference**:
  `Emulated.Machines/Commodore/C128/C128Memory.cs` (1039
  lines — read for the MMU register dispatch, common-RAM
  area logic, zero-page / stack relocation, but DO NOT lift
  its `MachineMemory` base — that's the off-pattern legacy
  shape).
- **Legacy I/O dispatch reference**:
  `Emulated.Machines/Commodore/CommodoreIODeviceMapping.cs`
  (833 lines — read for the $D000..$DFFF chip-dispatch
  fan-out; replace with `MachineBuilder.Chip(...)` calls
  in the new shape).
- **Legacy machine wiring reference**:
  `Emulated.Machines/Commodore/C128/C128Machine.cs` (463
  lines — note that the Z80 instantiation is commented out
  at line 122).
- **VIC-II legacy**:
  `Emulated.HW/MOS/Video/VIC-II/MOS6569.cs` + 8 supporting
  files (BorderUnit / ColorMap / CrtState / GraphicsUnit /
  MemoryUnit / RasterUnit / Registers / SpriteUnit).
- **VDC legacy**:
  `Emulated.HW/MOS/Video/VDC/MOS8563.cs` (single file —
  smaller than VIC-II).
- **SID legacy**:
  `Emulated.HW/MOS/Sound/CadaverSID/` (preferred engine;
  ReSid / SID alternatives also present).
- **CIA legacy**:
  `Emulated.HW/MOS/CIAv2/MOS6526v2.cs` + 6 supporting files
  (CiaPort / CIATimer / Serial / State / TimeOfDay /
  emu_timer).
- **MMU 8722 legacy**:
  `Emulated.HW/MOS/MMU/MOS8722.cs`.
- **6510 CPU port legacy**:
  `Emulated.HW/MOS/MMU/MOS6510CpuPort.cs`.
- **C128 ROM source code**:
  https://github.com/mist64/cbmsrc/tree/master/KERNAL_C128_03
  (Commodore's own KERNAL source; useful for boot-trace
  comparison).
- **C128 memory map**:
  https://www.cubic.org/~doj/c64/mapping128.pdf — authoritative.
- **C128 ROM listing for boot debugging**:
  https://klasek.at/c64/c128-rom-listing.html.
- **C128 mode-switch documentation**:
  http://commodore128.mirkosoft.sk/go64.html.
- **VICE C128 reference emulator**:
  https://vice-emu.sourceforge.io/ — closest open-source
  reference for the dual-CPU swap + MMU register semantics.
- **Memory entries to consult**:
  `feedback_never_subclass_isystembus.md`,
  `feedback_use_machinebuilder_for_all_machines.md`,
  `feedback_never_change_unit_tests.md`,
  `feedback_preserve_comments_on_migration.md`,
  `feedback_vram_fastpath_shadow.md`,
  `feedback_analyse_reuse_before_coding.md`,
  `feedback_port_legacy_dont_invent.md`,
  `nuget_expansion_card_pattern.md`,
  `nuget_buses_namespace_family.md`,
  `cpm80_machine_complete.md` (for the CP/M-mode shape, when stretched).
