# Chip `[ChipRegisterMap]` Decoration — Audit & Plan

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\chip-registermap-decoration-plan.md`
**Date:** 2026-05-27
**Trigger:** Z8530 SCC has no `[ChipRegisterMap]`; suspected more chips are missing it.
**Governing skill:** `retrocore-chip-cli-decoration`

---

## 0. TL;DR

The audit of every `Nuget\RetroCore.Chips.*` package found **three
distinct problems**, not one:

1. **Flat-mapped chips that just lack the attribute** — the real
   `[ChipRegisterMap]` gap. ~10 chips. Mechanical to fix.
2. **Chips missing `[Chip]` entirely** — 6 chips don't even show a friendly
   name in `chip.list`. Must fix first (cheap).
3. **Indirect-access chips** (Z8530, AY-3-8910, YM2149, Am7990 LANCE, …) —
   **cannot** use the current flat `[ChipRegisterMap]`. The Z8530 you spotted
   falls here. These need a NEW attribute + browser command
   (`[ChipIndirectRegisterMap]`), which is an architectural addition, not a
   decoration tweak.

> **Honest caveat:** the per-chip register *contents* (offsets, bit meanings)
> below are drawn from the existing source/enums where present. Where a chip
> has NO existing enum, I have **not** invented register layouts — those rows
> are marked **"needs datasheet/legacy research"** and list the source to
> consult. Do not treat unmarked register details as authoritative until the
> implementer confirms against the cited datasheet.

---

## 1. How the Cli resolves a register (verified)

From `src\Commands\RetroCore.Commands.BuiltIn\src\Modules\ChipBrowserCommandModule.cs`
(lines 518–541) and `ChipRegisterMapAttribute.cs`:

```
offset       = (int) MyRegisterEnum.SomeReg          // GetRawConstantValue
peek read    = chip.PeekByte(StartAddress + offset)  // IMemoryDevice
           or  chip.PeekPort(StartPort   + offset)   // IIODevice
live read    = ReadByte/ReadPort (with --live)
```

**Consequence:** the enum value MUST equal the **bus byte/port offset from the
chip's base address**. This is the definition of a *flat* register map. Any
chip whose bus offset does NOT linearly select the logical register (an
address-latch or register-pointer protocol) is **incompatible** with this
attribute and will return wrong/misleading bytes if force-decorated. The skill
calls this out explicitly ("When NOT to apply `[ChipRegisterMap]`").

---

## 2. Full audit matrix

Legend — **Action:** `MAP` = add `[ChipRegisterMap]`; `CHIP` = add missing
`[Chip]`; `INDIRECT` = needs new indirect mechanism (§5); `NONE` = correctly
has no register window (display/DMA/serial); `PARTIAL` = only a sub-region is
register-mapped.

| Package | Chip | `[Chip]` | `[ChipRegisterMap]` | Reg enum (vis.) | Access model | Action |
|---|---|---|---|---|---|---|
| Zilog | **Z8530SCC** | ✅ | ❌ | `ReadRegister`/`WriteRegister` (**private**) | INDIRECT (WR0 reg-pointer, 4 bus ports, host-configurable pins) | **INDIRECT** |
| Zilog | **Z80PIO** | ❌ | ❌ | `PioRegisterMap` (**public**) | FLAT (4 ports) | **CHIP + MAP** ⭐ easy |
| Zilog | **Z80CTC** | ❌ | ❌ | none | FLAT (4 ports, 1 per channel) | **CHIP + MAP** (needs enum) |
| Zilog | **Z80SIO2** | ❌ | ❌ | `Registers` (**internal**) | FLAT (4 ports A/B × data/ctrl) | **CHIP + MAP** (public-ize enum) |
| Motorola | **MC6850ACIA** | ✅ | ✅ | public | FLAT | ✅ DONE (reference impl) |
| Motorola | **MC6821PIA** | ✅ | ✅ | public | FLAT | ✅ DONE (reference impl) |
| Motorola | **MC6883SAM** | ✅ | ✅ (logical view) | public | INDIRECT (handled via PeekByte synth) | ✅ DONE (special pattern) |
| Motorola | **MC6847VDG** | ✅ | ❌ | n/a | NONE (display, no bus regs) | NONE |
| Motorola | **MC68901MFP** | ❌ | ❌ | internal `Registers` class | FLAT (~24 byte regs) | **CHIP + MAP** (needs enum) |
| MOS | **MOS6522VIA** | ✅ | ❌ | internal `Registers` class | FLAT (16 regs) | **MAP** (needs public enum) ⭐ high value |
| Apple | **RBV** | ✅ | ❌ | none | FLAT (RAMDAC stride + pseudo-VIA) | **MAP** (needs enum; complex) |
| Apple | **AppleSoundChip** | ✅ | ❌ | none | FLAT (FIFO @ 0x800) | **MAP** (needs enum) |
| Apple | **MacVDC** | ✅ | ❌ | n/a | NONE (framebuffer via DRAM callback) | NONE |
| Apple | **MacRTC** | ✅ | ❌ | n/a | INDIRECT (serial bit-bang via VIA PB) | INDIRECT (or NONE — see §5) |
| Apple | **SWIM1Controller** | ✅ | ✅ | `SwimRegister` | FLAT (16 soft-switches, stride 0x200) | MAP done (the IWMController skeleton it replaced was deleted 2026-11-01) |
| Sun | **Sun4cCounterTimer** | ✅ | ❌ | none | FLAT (4×32-bit @ 0/4/8/C) | **MAP** (needs 4-entry enum) ⭐ easy |
| Sun | **Sun4cAuxIO** | ✅ | ❌ | bare `const byte` | FLAT (1 reg) | optional — 1 reg, low value |
| Sun | **Sun4cInterruptRegister** | ✅ | ❌ | none | FLAT (bit-mapped) | optional |
| Sun | **SunBwTwo / CgTwo/Three/Four/Six** | ✅ | ❌ | none | FLAT but variant-specific CSR + nested VRAM | defer (variant complexity) |
| Sun | **SunESPBoard / SunLance / SunOBIE / Sun*SCSIBoard / EthernetE3C400 / Slavio* / FwCfg** | ✅ | ❌ | none | FLAT board windows | per-board MAP later (low priority) |
| Sun | SunSerialMouse / Sun4cSystemEnable | ✅ | n/a | n/a | not IMemoryDevice | NONE |
| Ncr | **NCR53C90** | ✅ | ❌ | internal `Registers` class | FLAT (16-reg window) | **MAP** (needs public enum) ⭐ high value |
| Ncr | **NCR5380SCSI** | ✅ | ❌ | none (regs in `SCSIDevice`) | FLAT (8-reg window) | **MAP** (needs enum) ⭐ high value |
| Ncr | **NCR5380** (base) | ❌ | ❌ | internal `Registers` | FLAT (8-reg) | **CHIP** then MAP |
| Amd | **Am7990Lance** | ✅ | ❌ | `LANCERegisters` + CSR flags (**internal**) | INDIRECT (RAP/RDP latch) | **INDIRECT** |
| Amd | **Am9513STC** | ✅ | ❌ | `Register` (**internal**) | FLAT 4-byte window — **VERIFY**: STC normally uses cmd/data port pair (indirect) | **VERIFY** then MAP or INDIRECT |
| Intel | **Intel82586** | ✅ | ❌ | n/a | NONE (command/DMA via shared mem, documented) | NONE |
| NationalSemi | **MM58167B** | ✅ | ❌ | none | FLAT (32-reg, 5-bit) | **MAP** (needs enum) |
| Intersil | **Intersil7170** | ✅ | ❌ | `REG_*` const ints | FLAT (18 regs) | **MAP** (consts → enum) |
| Mostek | **Mostek48T02** | ✅ | ❌ | none | FLAT (2KB NVRAM + clock @ 0x7F8) | **PARTIAL** (clock subset only) |
| Mostek | **Mostek48T08** | ❌ | ❌ | inherits 48T02 | FLAT (8KB variant) | **CHIP** then PARTIAL |
| ThreeCom | **E3C400** | ✅ | ❌ | public CSR `const`s | FLAT (CSR @ 0 + buffers) | **PARTIAL** (CSR only) |
| GeneralInstr | **AY38910** | ✅ | ❌ | `AY38910Register` + bit enums (public) | INDIRECT (address-latch, documented) | **INDIRECT** |
| GeneralInstr | **YM2149** | ✅ | ❌ | none | INDIRECT (address-latch, same as AY) | **INDIRECT** (+ add doc comment) |
| Atari | **AtariSTShifter** | ✅ | ❌ | none | FLAT (palette + control) | NONE-ish (display) / optional MAP |
| Atari | **AtariSTDMA** | ❌ | ❌ | none | FLAT (0xFF8604–0D) | **CHIP + MAP** (needs enum) |
| Atari | IKBDController | n/a | n/a | n/a | protocol via delegates | NONE |
| WesternDigital | **WD17XXFDC** | ✅ | ❌ | `Registers` (**public**) + status flags (public, no `[Description]`) | FLAT (4 regs) | **MAP** ⭐ easiest of all |
| WesternDigital | **WD1010HDC** | ❌ | ❌ | none | INDIRECT (calculated offset via SDH bits) | INDIRECT / NONE |
| Terminal | TerminalDisplay | ❌ | ❌ | n/a | NONE (serial-in/framebuffer-out) | NONE |

---

## 3. Work item A — add missing `[Chip]` (do FIRST, cheap, unblocks `chip.list`)

These chips have no identity at all. Add `[Chip(freq, Name=…, Description=…,
Manufacturer=…, PartNumber=…, Year=…)]` per skill §1. All values below are
established part facts (safe):

| Chip | File | Suggested `[Chip]` core fields |
|---|---|---|
| Z80PIO | `…Chips.Zilog\src\Z80PIO.cs` | Zilog, Z8420, 1976, "Parallel I/O — 2×8-bit ports" |
| Z80CTC | `…Chips.Zilog\src\Z80CTC.cs` | Zilog, Z8430, 1976, "Counter/Timer Circuit — 4 channels" |
| Z80SIO2 | `…Chips.Zilog\src\SIO\Z80SIO2.cs` | Zilog, Z8440, 1977, "Serial I/O — dual channel" |
| MC68901MFP | `…Chips.Motorola\src\MFP\MC68901\MC68901MFP.cs` | Motorola, MC68901, 1983, "Multi-Function Peripheral" |
| NCR5380 (base) | `…Chips.Ncr\src\SCSI\NCR5380\NCR5380.cs` | NCR, NCR5380, 1983, "SCSI Protocol Controller" |
| Mostek48T08 | `…Chips.Mostek\src\Mostek48T08.cs` | Mostek/SGS-Thomson, MK48T08, 1987, "8KB Timekeeper NVRAM" |
| AtariSTDMA | `…Chips.Atari\src\DMA\AtariSTDMA.cs` | Atari, "ST DMA/FDC controller", 1985 |

> WD1010HDC `[Chip]` is optional (it's indirect; decorate only for `chip.list`
> visibility, do NOT add a register map).

---

## 4. Work item B — flat chips: add `[ChipRegisterMap]`

Ordered by effort. Each row: what already exists, what to build, where the
register truth comes from.

### Tier 1 — DONE (2026-05-27)

| Chip | Outcome | Notes |
|---|---|---|
| **WD17XXFDC** ✅ | `[ChipRegisterMap(typeof(Registers))]` added; `[Description]` on all 4 registers; both `StatusForType1Commands`/`StatusForType23Commands` made `[Flags]` + per-bit `[Description]`; Status + Data marked `ReadHasSideEffects` (status read clears INTRQ, data read advances transfer); `PeekPort` override via single `Read(uint,bool peek)` impl. Fixed a pre-existing bug: `StatusForType23Commands` was declared OUTSIDE the namespace; removed banned `using System.Linq`. 3 regression tests added; 20/20 pass. | Status register has NO single bit-decode enum — meaning is command-context-dependent (Type I vs II/III); documented in the register `[Description]`. |
| **Z80PIO** ⚠️ RECLASSIFIED | `[Chip]` added (item A). **NOT** given `[ChipRegisterMap]`: `PioRegisterMap` is a layout *selector* (Standard/Alternate), not an offset enum — and the offset→register decode is runtime-configurable, so a static flat map would be wrong for one layout. Documented in a code comment; belongs with the configurable/indirect surface (§5). | The original audit mislabeled `PioRegisterMap` as a register enum. |

> **General insight from Tier 1:** "has a public enum" is not sufficient — the
> enum must be a true *offset* enum AND the offset decode must be fixed (not
> runtime-configurable). Z80PIO, Z80SIO2, and Z8530 all have configurable or
> indirect decode and belong in §5, not the flat-map tiers. Verify decode
> fixedness for every remaining candidate.

### Tier 2 — DONE (2026-05-27)

| Chip | Outcome | Notes |
|---|---|---|
| **NCR53C90** ✅ | The public `RegisterAddress` enum already existed (16 ESP registers). Added `[Description]` + `[ChipRegisterBits]` (wired `StatusFlags`/`InterruptFlags`/`Config1/2/3Flags`) + `[ChipRegisterMap]`. FIFO (2) and Interrupt-Status (5) marked `ReadHasSideEffects`; `PeekByte` via single `Read(byte,bool peek)` (FIFO head no-pop, ISR no-clear). 2 regression tests; 102/103 pass (1 pre-existing skip). | — |
| **MOS6522VIA** ✅ | The public `Register` enum (16 selectors) + `[Flags]` `IrqFlags`/`ACRFlags` already existed. Added `[Description]` + `[ChipRegisterBits]` + `[ChipRegisterMap]`. RB/RA/T1CL/T2CL/SR marked `ReadHasSideEffects`; `PeekByte` via single `ReadByte(uint,bool peek)`; added `Timer.PeekCounterLow()` (live read clears underflow flag). 2 regression tests; 37/37 pass. | — |
| **Z80SIO2** ⚠️ MOVED → §5 / task #6 | Uses the WRn register-pointer scheme (same family as Z8530). INDIRECT — not flat-mappable. | Decorate via the indirect mechanism. |

### Tier 3 — partial DONE (2026-05-27)

**Decorated ✅** (offset = addr − base, stride 1; peek paths added where reads mutate):

| Chip | Outcome |
|---|---|
| **Intersil7170** ✅ | New public `Icm7170Register` (indices 0x00-0x11) + `[Flags] Icm7170InterruptBits` + map. CentiSeconds (read increments) and Interrupt (read clears/acks) marked `ReadHasSideEffects`; `PeekByte` via `Read(uint,bool peek)`. Documented that the flat map assumes `addrShift = 0` (Sun-3 byte-addressed; the only deployment). |
| **Sun4cCounterTimer** ✅ | New public `Sun4cCounterTimerRegister` (Counter10=0, Limit10=4, Counter14=8, Limit14=0xC) + map. Reads are side-effect-free → default peek is correct. |
| **AppleSoundChip** ✅ | New public `AppleSoundRegister` (byte offsets 0x800-0x807; FIFO buffers 0x000-0x7FF not mapped) + map. FifoStatus read clears flags + IRQ → `ReadHasSideEffects` + `PeekByte`. |
| **AtariSTDMA** ✅ | New public `AtariSTDMARegister` (DataPort=0, StatusMode=2, AddrHigh=5, AddrMid=7, AddrLow=9) + map. Data-port read routes to the FDC → `ReadHasSideEffects`; `PeekByte` forwards to `WD17XX.PeekPort`. |

**Deferred — not flat (documented in code) ⚠️:**

| Chip | Why it cannot use the flat map |
|---|---|
| **MM58167B** | Own `Read()` does `(addr & 0x2F) >> 1` — register R is at byte 2R (16-bit lanes), and read/write masks/window are inconsistent. Strided. Also a latent bug noted: Interrupt-Status read should clear IRQ but doesn't. |
| **RBV** | Multi-region: BT478 RAMDAC at 4-byte stride (`offset>>2`) + pseudo-VIA (direct low + `addr>>9` high) + read/write aliasing at 0x10. |
| **IWM / SWIM1** | Soft-switch: register = `(addr>>9)&0x0F` (0x200-byte spacing), not stride 1. Both are stubs. |

> All four carry a `// NOTE on chip browser metadata` comment pointing at the
> future strided/multi-region/configurable surface (same family as §5).

**NCR5380 — DONE ✅:** Both the base `NCR5380` and the `NCR5380SCSI` wrapper got
a shared new public `Ncr5380Register` enum (R0..R7, combined read/write names +
descriptions). `mode_mask`/`csstat_mask`/`bas_mask` made public with per-bit
`[Description]` and wired as bit-decode (R2/R4/R5). R7 read (Reset
Parity/Interrupts — clears parity/busy + de-asserts IRQ) marked
`ReadHasSideEffects`; `PeekByte` via `ReadRegister(byte,bool peek)` on both
classes. Ncr suite 102/103 (1 pre-existing skip).

**MC68901 MFP — DEFERRED ⚠️ (strided):** `map2register()` does
`(addr-base) >> 1` (register R at byte 2R — odd-address wiring). Same class as
MM58167B. Documented in code.

### Strided-map enhancement (recommended — unlocks all deferred RTC/MFP chips)

The recurring blocker across MM58167B, MC68901, IWM/SWIM1 and (potentially)
Intersil7170 is that the chip's own read applies a fixed **stride/shift**, so
`enum value ≠ byte offset`. Rather than hand-bake doubled/strided enum values
per chip, add optional properties to `ChipRegisterMapAttribute`:

```csharp
public sealed class ChipRegisterMapAttribute : Attribute
{
    public Type RegisterEnum { get; }
    /// <summary>Byte distance between consecutive register indices (default 1).</summary>
    public int Stride { get; set; } = 1;
    /// <summary>Byte offset of register index 0 from the chip base (default 0).</summary>
    public int BaseOffset { get; set; } = 0;
}
```

The Cli resolver then computes `offset = BaseOffset + (int)enumValue * Stride`.
This single change lets the strided chips reuse their existing logical-index
enums:
- MM58167B / MC68901 → `Stride = 2`
- IWM / SWIM1 → `Stride = 0x200`
- Intersil7170 (if a shifted host appears) → `Stride = 1 << addrShift`
- AppleSoundChip → `BaseOffset = 0x800` (instead of baking 0x800 into values)

This is the cleaner long-term fix; the per-chip flat maps already landed remain
valid (Stride defaults to 1).
| **Sun board chips** (ESP/Lance/OBIE/SCSI boards/Ethernet) | Per-board, low priority; TME sun source. |

### Tier 4 — DONE (2026-05-27)

| Chip | Outcome |
|---|---|
| **E3C400** ✅ | New public `E3C400Register` (CsrHigh=0, CsrLow=1, BackoffHigh=2, BackoffLow=3) + `[ChipRegisterMap]`. CSR/BACKOFF are 16-bit accessed as byte pairs; BACKOFF marked `ReadOnly`. Reads benign → default peek. Buffers/MAC ROM (0x400+) not mapped. 29/32 (3 pre-existing skips). |
| **Mostek48T02 / 48T08** ⚠️ DEFERRED | Clock base is variant-dependent (`nvramSize - 8` → 0x7F8 on 2KB, 0x1FF8 on 8KB) and clock reads refresh from host time. A single static offset enum can't serve both variants; needs the per-variant `BaseOffset` from the strided-map enhancement. Documented in code. |

---

## 5. Work item C — INDIRECT-access chips (the real Z8530 answer)

**This is the architectural piece.** The chips below cannot use
`[ChipRegisterMap]` because their bus offset does NOT linearly map to the
logical register:

| Chip | Indirection mechanism |
|---|---|
| **Z8530 SCC** | WR0 holds a "register pointer"; a control-port access targets whichever of ~16 RR/WR registers the pointer selects. Only 4 bus ports, and the channel/data-control **pins are host-configurable** (`channelPin`/`dataCommandPin` ctor args — Sun-2 A2/A1, Sun-4m A1/A2, Mac A1/A2). |
| **AY-3-8910 / YM2149** | 3-port window (addr latch / data / control) → 16 logical registers. |
| **Am7990 LANCE** | RAP (offset 2) selects CSR0–3, RDP (offset 0) reads/writes it. |
| **Am9513 STC** | (verify) command/data port pair selecting internal counters/registers. |
| **MacRTC** | serial bit-bang over VIA Port B — arguably not register-mapped at all (treat as NONE). |
| **WD1010HDC** | offset computed from SDH/track/sector bits. |

### BUILT ✅ (2026-05-27) — `[ChipIndirectRegisterMap]` + `chip.ireg`

The mechanism below is implemented and the **Z8530 SCC is fully decorated**
(the chip that triggered this whole effort):

- `Abstractions/src/Chips/ChipIndirectRegisterMapAttribute.cs` —
  `[ChipIndirectRegisterMap(enum, ChannelCount)]`.
- `Abstractions/src/Chips/IIndirectRegisterFile.cs` —
  `byte PeekIndirectRegister(int channel, int registerIndex)` (side-effect free).
- `ChipBrowserCommandModule` — `chip.iregs [name]` (list logical registers /
  every indirect chip) and `chip.ireg <name> <register> [--channel N]` (read one,
  with `[ChipRegisterBits]` decode, always via the peek path).
- **Z8530 SCC** ✅ — `ReadRegister` + RR0/RR1/RR3/R15 flag enums made public with
  `[Description]`; `[ChipIndirectRegisterMap(typeof(ReadRegister), ChannelCount=2)]`
  + `IIndirectRegisterFile`. The boot-critical `ReadByteImpl` switch is untouched
  (the peek-by-index mirrors its peek values). 3 tests; Zilog 42/42.

**Other indirect chips:**

| Chip | Status |
|---|---|
| **AY-3-8910** ✅ | `[ChipIndirectRegisterMap(typeof(AY38910Register))]` + `IIndirectRegisterFile`; reads via `_state.Regs.ReadReg` without the I/O-port callback. |
| **YM2149** ✅ | AY-compatible; same decoration reusing `AY38910Register`, reads via `GetRegister`. |
| **Am7990 LANCE** ⚠️ DEFERRED | RAP/RDP indirect, but the 4 CSRs are 16-bit and `PeekIndirectRegister` returns a byte. Needs a 16-bit read variant (`PeekIndirectRegister16`) on the capability before CSR0 can be shown losslessly. Documented in code. |
| **Z80 SIO/2** ⚠️ DEFERRED | Same WRn protocol as the SCC, but a faithful MAME port whose reads interleave with the channel state machine. The side-effect-free per-(channel,RRn) peek must be verified against MAME first (boot-critical interrupt logic). Documented in code. |

### Mostek 48T02 / 48T08 — DONE (2026-06-04)

The last leftover from the program is now decorated. Shared public enum
`Mostek48TxxClockRegister` (`Mostek48TxxRegisters.cs`) declares the 8 clock
register indices 0..7 with `[Description]` and bit-decode (`Mostek48TxxControlBits`
on Control, `Mostek48TxxSecondsBits` on Seconds — `RegisterAccess.ReadWrite`
and `ReadHasSideEffects` respectively). Each variant pins its own clock
window via its own `[ChipRegisterMap]` (`Inherited=false` requires it):
MK48T02 `BaseOffset=0x7F8`, MK48T08 `BaseOffset=0x1FF8`. `Mostek48T02`
overrides `IMemoryDevice.PeekByte` to return the live snapshot without
refreshing from `DateTime.Now`, locking down the chip-browser invariant
that peek is side-effect free. Mostek suite 30/30 (was 23/23; +7 tests).

### FINAL STATUS (2026-06-04) — program complete

All previously-deferred chips are now decorated, with debug-only peek paths and
unit tests. The key reframing (from the user): **peek is debug-only** — never
called on the boot/execution path — so adding the metadata + a peek path
**cannot change emulation behaviour**; correctness is proven by unit tests, no
live boot required.

| Chip | How |
|---|---|
| MC68901 MFP | `Stride=2`; peek skips RSR/TSR/UDR read side effects |
| Z80 SIO/2 | `[ChipIndirectRegisterMap]` RR0-RR2, `ChannelCount=2` |
| SWIM1 | `Stride=0x200` soft-switch; peek skips the IwmControl toggle |
| MM58167B | `Stride=2`; peek skips the wall-clock refresh/Thread.Sleep |
| RBV | **multi-region**: RAMDAC `Stride=4` + pseudo-VIA `BaseOffset=0x2000` |

Infra added: `[ChipRegisterMap]` is now repeatable (`AllowMultiple` + `RegionName`)
for multi-region chips; the peek contract is spelled out on `IMemoryDevice` /
`IIODevice`. The Mostek 48T02/08 leftover landed 2026-06-04 (see section above).
Phase C is done.

### Follow-up enhancements (historical — now all implemented)
1. ✅ **`ChipRegisterMapAttribute.Stride` / `.BaseOffset`** — BUILT (2026-05-27).
   Resolver computes `BaseOffset + enumValue*Stride`; defaults (1/0) leave all
   existing maps unchanged. Validated by a strided fake (Stride=2, BaseOffset
   0x40) + **IWM decorated with `Stride=0x200`** (soft-switch, Apple 212/224).
   Still to apply: MM58167B (Stride=2 — blocked on its mask bug + Thread.Sleep
   peek), MC68901 (Stride=2 — needs verified peek on its USART state machine),
   SWIM1 (Stride=0x200 — NOT trivial after all: its ReadByte is a soft-switch
   that calls IwmControl(reg,0), mutating phase/control state on every read, so
   it needs a PeekByte that returns the current-mode value without toggling,
   plus a 16-entry soft-switch enum), Mostek clock (per-variant BaseOffset).
   AppleSoundChip could migrate its baked 0x800 values to BaseOffset=0x800
   (cosmetic).
2. ✅ **`IIndirectRegisterFile.PeekIndirectRegister16`** (16-bit) — BUILT
   (2026-05-27). Default method + `RegisterWidthBytes` on the attribute; the
   `chip.ireg` renderer reads/decodes the full word when width ≥ 2. **Am7990
   LANCE decorated** (CSR0..3, `RegisterWidthBytes=2`); Amd 55/59.
3. **Verified peek-by-index read on Z80 SIO/2** — then decorate like the Z8530.
4. **Multi-region / 4-byte-stride support** — unlocks RBV's RAMDAC + pseudo-VIA.

### Original proposed solution — `[ChipIndirectRegisterMap]`

A new attribute + a new browser command, designed alongside the existing flat
one. **This needs your sign-off on the design before coding** (memory
`feedback_analyse_reuse_before_coding`). Sketch:

```csharp
// Abstractions\src\Chips\ChipIndirectRegisterMapAttribute.cs
[AttributeUsage(AttributeTargets.Class)]
public sealed class ChipIndirectRegisterMapAttribute : Attribute
{
    public Type RegisterEnum { get; }       // logical registers (RR0..RR15 / WR0..WR15)
    public ChipIndirectRegisterMapAttribute(Type registerEnum) { ... }
}

// The chip implements a tiny capability so the browser can read a logical
// register WITHOUT disturbing the live register pointer:
public interface IIndirectRegisterFile
{
    byte PeekRegister(int channel, int logicalRegister);   // debug-safe
    int  ChannelCount { get; }
}
```

New Cli commands (peers of `chip.read`): `chip.ireg <chip> <channel> <regname>`
listing/reading logical registers via `IIndirectRegisterFile.PeekRegister`,
decoded with the same `[ChipRegisterBits]` machinery.

**For the Z8530 specifically**, this lets the existing (currently `private`)
`ReadRegister`/`WriteRegister` enums and the rich `RR0Flags`/`RR3Flags`/
`WR1Flags`/`WR3Flags`/`WR9Flags`/… flag enums (already in `HelperEnum.cs`)
become the decode source — they only need to be made `public` and given
`[Description]` text. **No register layout invention required** — the data
already exists in the chip.

### Decision (taken 2026-05-27)
- ✅ **Option 1 chosen:** build `[ChipIndirectRegisterMap]` +
  `IIndirectRegisterFile` + `chip.ireg`. Solves Z8530, AY, YM, LANCE uniformly.
- ✅ **Scope: ALL tiers** (A + B Tier 1–4 + indirect) approved for execution.
  Tracked as tasks #1–#6.

---

## 6. Suggested execution order

1. **Item A** (missing `[Chip]`) — 1 commit, unblocks `chip.list`.
2. **Tier 1** (WD17XX, Z80PIO) — proves the per-chip pattern end-to-end incl.
   integration test in `Cli.IntegrationTests\…\MachineIntegration\CliCommandMatrixTests.cs`.
3. **Tier 2** (NCR53C90, MOS6522, Z80SIO2) — highest user value (these chips
   are central to running machines).
4. **Decision on §5**, then implement indirect mechanism + Z8530/AY/YM/LANCE.
5. **Tier 3 / Tier 4** as time allows, datasheet-by-datasheet.

Per repo rule (`CLAUDE.md` PORT-STATUS / `feedback_todo_in_same_commit`): each
chip's behavioural change updates its package TODO.md + the relevant status
index **in the same commit**, and every chip gets the §9 skill verification
(build + a `chip.ports`/`chip.read` integration assertion).

---

## 7. Per-chip checklist (apply to every MAP item)

- [ ] Register enum is `public`, in the chip's namespace, `[Description]` per value.
- [ ] `[ChipRegisterMap(typeof(Enum))]` on the class.
- [ ] `[Flags]` bit enum (correct backing width) + `[Description]` per bit for every control/status register; `[ChipRegisterBits(typeof(Bits), Access=…)]` on the enum value.
- [ ] `RegisterAccess.ReadHasSideEffects` on every register whose read mutates state, paired with a `PeekPort`/`PeekByte` override (DRY: single `ReadImpl(bool peek)`).
- [ ] Regression test: peek-doesn't-mutate (skill §4 template).
- [ ] Integration test in `CliCommandMatrixTests`.
- [ ] Package TODO.md + status index updated in same commit.

---

## 8. Items requiring verification before coding (do not assume)

- **Z80SIO2** access model: does the internal `Registers` enum encode the 4
  physical bus ports (FLAT → MAP) or internal WRn (INDIRECT → §5)? Read
  `Z80SIO2.cs` ReadPort/WritePort.
- **Am9513 STC**: confirm whether the 4-byte window is truly flat or a
  command/data indirect pair (datasheet says STC uses a pointer). One agent
  read it as FLAT; the part is classically indirect — **verify in source.**
- **MacRTC**: confirm it should be NONE (serial) vs INDIRECT.
- Every Tier-3 register layout: confirm against the cited datasheet/NetBSD/MAME
  source **before** writing the enum. No invented offsets.
