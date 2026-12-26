# Apple II Mockingboard (Phase 6) — Implementation Plan

**Goal:** an audible, IRQ-driven Mockingboard sound card for the Apple II slot bus.
**Scope (this pass):** full card — slot-bus `$Cn00` I/O plumbing + card→CPU IRQ +
2× `MOS6522` + 2× `AY-3-8910` + stereo mixing + tests.
**Out of scope:** SSI-263 / Mockingboard "Speech", Phasor mode, the `.bin` speech
ROM variants. (Hooks left where natural, not built.)

---

## 1. What we reuse (already in the tree — verified)

| Component | Location | Surface used |
|---|---|---|
| `AY38910` (PSG) | `Chips.GeneralInstruments\src\AY38910.cs` | `: ISoundChip, IIODevice`; `Read/Write`, `SetSampleRate`, `Render`, `RegisterWithSoundMixer` |
| `MOS6522VIA` | `Chips.MOS\src\VIA\MOS6522\MOS6522VIA.cs` | full VIA: ports A/B, Timer 1/2, shift reg, interrupt flags |
| `ISoundMixer` | `Abstractions\src\Chips\ISoundMixer.cs` | **stereo** — renders interleaved stereo frames; `AddChip` |
| Slot bus | `AppleII\src\AppleIISlotManager.cs` + `IAppleIICard.cs` | install in slot, device-I/O + ROM routing |
| Audio host | `AppleIIMachine` is `IAudioMachine` with a live `SoundMixer` | speaker already mixed |

So the card is mostly **composition** — the new work is two slot-bus capabilities
the card needs that don't exist yet (§3).

---

## 2. Hardware the card must model

**Target configuration:** the common config to emulate is a **Mockingboard
C-compatible** card, typically installed in **slot 4**, with **two 6522 VIAs and two
AY-3-8910** sound generators. Some software **assumes slot 4**; other software
**detects** the card (probes the VIA at the slot's `$Cn00` page). So: default to
slot 4, but keep the card slot-agnostic (decode from the installed slot number) so
detection-based software also works in another slot.

Mockingboard = two independent channels, each = **one 6522 VIA driving one AY-3-8910
PSG** (3 square-wave voices + noise + envelope per AY → 6 voices, stereo).

### Address map (slot 4 by convention; generalise to slot *n*)
The two VIAs live in the slot's **`$Cn00` page** (read **and** write), *not* the
16-byte `$C0n0` device window:
- **VIA #1** (left): `$Cn00–$Cn0F` (the 6522's 16 registers; the page mirrors them).
- **VIA #2** (right): `$Cn80–$Cn8F`.
- For slot 4: `$C400`/`$C480`. No card boot ROM (Mockingboard is software-driven;
  `SlotRom` stays null/empty).

### 6522 ↔ AY wiring (per channel)
- **VIA Port A (ORA)** → AY data bus **DA0–DA7**.
- **VIA Port B (ORB)** low bits → AY bus-control **BDIR / BC1** (+ AY **/RESET**).
  The AY latches a register address or reads/writes data based on the BDIR/BC1
  state the VIA drives.
  > ⚠️ The exact ORB-bit → BDIR/BC1/RESET mapping and the control-state encoding
  > **will be taken from a hardware reference** (Mockingboard manual + AY-3-8910 and
  > 6522 datasheets / a reference emulator's register map) — **not guessed**. Per the
  > project clean-room rule, shipped comments cite the datasheet behaviour, never a
  > reference emulator by name.
- **VIA Timer 1** runs in free-run/IRQ mode; its IRQ is the music player's tick
  (~every N cycles the player writes the next AY frame). **This is why the card
  needs a CPU-IRQ path (§3.2).**

### Clocking
- AY master clock ≈ 1.0227 MHz (≈ the 6502 φ0). Drives PSG tone/noise/envelope.
- 6522 timers count φ2 cycles.
- The machine already emits audio samples at 44.1 kHz; the AYs render into the mixer
  at that rate (`Render`), while their internal divisors run off the AY clock.

---

## 3. Architecture prerequisites (the real work)

These are slot-bus capabilities the current model lacks. Both are generic (benefit
any future I/O card, e.g. Super Serial), so they belong in the slot infrastructure,
not the Mockingboard class.

### 3.1 Writable I/O in the `$Cn00` page
Today: `AppleIIMemoryMap.ReadCxRom` routes `$C100–$CFFF` reads to
`SlotManager.ReadRom` (read-only ROM); **writes to `$C100–$CFFF` are dropped**
(`WriteByte` comment: "Slot firmware / CxROM is read-only"). The Mockingboard needs
read **and** write at `$Cn00/$Cn80`.

Plan:
- Extend `IAppleIICard` with optional **slot-page I/O**: e.g. `bool HasSlotIo`,
  `byte ReadSlotIo(byte offset)`, `void WriteSlotIo(byte offset, byte value)`
  (offset `0x00–0xFF` within `$Cn00`). Default `HasSlotIo=false` so existing cards
  (Disk II) are unaffected — they keep serving ROM.
- `AppleIISlotManager`: add `ReadSlotIo(addr)` / `WriteSlotIo(addr, value)` that
  resolve slot *n* from the address and dispatch to the card when `HasSlotIo`.
- `AppleIIMemoryMap`:
  - `ReadCxRom`: if the slot's card `HasSlotIo`, return `card.ReadSlotIo` instead of
    ROM bytes.
  - `WriteByte` for `$C100–$CFFF`: dispatch to `SlotManager.WriteSlotIo` (instead of
    dropping) when the target slot's card `HasSlotIo`.
- Respect `INTCXROM` exactly as the ROM path does (II+ never sets it → slots live).

### 3.2 Card → CPU IRQ aggregation
Today: no card can raise an interrupt (`IAppleIICard`/`AppleIISlotManager` have no
IRQ; grep confirms). The 6502 IRQ is asserted via the base CPU interrupt latch
(`CpuBase` — the same `RaiseInterrupt`/clear path the C64 machine uses after reset).

Plan:
- `IAppleIICard`: expose an IRQ line — a `bool IrqAsserted` polled each tick, or an
  `event` the card raises. Polling is simplest and matches the batched run loop.
- `AppleIISlotManager`: `bool AnyIrqAsserted()` = OR of installed cards' lines.
- `AppleIIMachine.Run`: each cycle/quantum, set the CPU IRQ line to
  `slots.AnyIrqAsserted()` (assert when any card pulls /IRQ, deassert when none).
  The 6522 clears its own IRQ flag on the standard register access, which drops the
  line — so the level-sensitive IRQ follows the VIA automatically.

### 3.3 Ticking the card
`AppleIIMachine.Run` currently steps the CPU + speaker sample accumulator. Add:
- Tick both VIAs by elapsed φ2 cycles each quantum (drives Timer 1 → IRQ flag).
- Render both AYs into the mixer at the sample rate (they're `ISoundChip`).

---

## 4. Audio path

- Construct 2× `AY38910`, `SetSampleRate(44100)`, add both to the machine's
  `SoundMixer` (alongside the speaker).
- **Stereo:** AY #1 → left, AY #2 → right. The mixer renders interleaved stereo, so
  if it supports **per-chip pan/channel placement**, pan the two AYs hard L/R.
  > ⚠️ **Unknown to confirm:** whether `SoundMixer.AddChip` supports per-chip pan. If
  > not, the first pass sums both AYs to centre (fully audible, mono-positioned) and
  > a small mixer enhancement adds true L/R separation as a follow-up. Flagged, not
  > assumed.

---

## 5. Implementation steps (ordered; each ships with tests)

1. **Slot-page I/O plumbing (§3.1)** — `IAppleIICard.HasSlotIo`/`ReadSlotIo`/
   `WriteSlotIo` + `AppleIISlotManager` + `AppleIIMemoryMap` read/write routing.
   *Tests:* a fake `HasSlotIo` card sees reads/writes at `$Cn00`; Disk II still
   serves ROM (no regression).
2. **Card IRQ aggregation (§3.2)** — `IAppleIICard.IrqAsserted` +
   `SlotManager.AnyIrqAsserted()` + `AppleIIMachine` IRQ wiring.
   *Tests:* a fake card asserting IRQ drives the 6502 into its IRQ vector; deassert
   clears it.
3. **`AppleIIMockingboard : IAppleIICard`** — compose 2×6522 + 2×AY; decode
   `$Cn00`/`$Cn80` → VIA1/VIA2 registers; wire PortA/PortB → AY (control map from
   reference); expose `IrqAsserted = via1.Irq || via2.Irq`; `HasSlotIo=true`;
   `SlotRom=null`.
   *Tests:* writing the AY-address-then-data sequence through the VIA lands in the
   AY register file (read back via `PeekIndirectRegister`); Timer 1 IRQ surfaces.
4. **Tick + audio (§3.3, §4)** — clock VIAs + render AYs in `Run`; add to mixer.
   *Tests:* after programming a tone, the mixer output is non-silent (peak-to-peak
   threshold, like the MacIIci ASC chord test).
5. **Install + host** — `InstallCard(4, new AppleIIMockingboard())`; config/CLI
   (`--slot4=mockingboard`) — ties into the Phase-3 leftover (card-by-config).
6. **End-to-end** — drive a known Mockingboard player (e.g. a small test player or a
   real program) and assert audible output / correct IRQ cadence.

---

## 6. Testing plan

- **Unit:** slot-page I/O routing; IRQ aggregation; VIA→AY register programming;
  Timer-1 IRQ cadence; AY tone → non-silent render.
- **Regression:** Disk II ROM serving unchanged; existing 93 Apple II tests stay
  green; the DOS 3.3 boot still boots (the new IRQ wiring must not perturb a
  machine with no Mockingboard installed).
- **Audio smoke:** program voice A, render N samples, assert pk-pk above a floor.
- See `testing-guide.md` for how the suites run; new tests live in
  `AppleII\tests\AppleIIMockingboardTests.cs`.

---

## 7. Risks / unknowns (no guessing — resolve before/while coding)

| Item | Resolution |
|---|---|
| Exact ORB → BDIR/BC1/RESET bit map + control encoding | Pull from Mockingboard manual + AY/6522 datasheets / a reference register map; cite datasheet in comments (clean-room). |
| Per-chip stereo pan in `SoundMixer` | Verify `AddChip` capability; fall back to centre-sum + follow-up mixer enhancement if absent. |
| Level- vs edge-sensitive IRQ follow | The 6502 IRQ is level-sensitive; assert from the OR of VIA IRQ flags each quantum so clearing the VIA flag drops the line. |
| AY/VIA clock vs sample-rate divisor accuracy | Run AY divisors off the ~1.0227 MHz clock; render at 44.1 kHz — same model as the speaker. |
| Contention with the concurrent agent on `AppleIIMemoryMap.cs` / `AppleIIMachine.cs` | Coordinate / isolate before editing those shared files (the slot-IO + IRQ wiring touch them). |

---

## 8. Files

**New**
- `AppleII\src\AppleIIMockingboard.cs` — the card.
- `AppleII\tests\AppleIIMockingboardTests.cs` — unit + audio tests.

**Modified**
- `AppleII\src\IAppleIICard.cs` — `HasSlotIo` + `ReadSlotIo`/`WriteSlotIo` + `IrqAsserted`.
- `AppleII\src\AppleIISlotManager.cs` — slot-page I/O dispatch + `AnyIrqAsserted()`.
- `AppleII\src\AppleIIMemoryMap.cs` — `$Cn00` read/write routing to card I/O.
- `AppleII\src\AppleIIMachine.cs` — install card, tick VIAs, render AYs, wire slot IRQ → CPU.

**Reuse (unchanged):** `Chips.GeneralInstruments\AY38910`, `Chips.MOS\MOS6522VIA`,
`SoundMixer`.
