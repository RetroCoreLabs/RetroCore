# Mac IIci — VIA1 Port A / Port B Bit Reference

**Chip:** VIA1 = MOS 6522 at `0x50000000` (mirror `0x50F00000`), stride `0x200`.
**Purpose:** Authoritative per-bit meaning of the two 8-bit GPIO ports on VIA1,
how the Mac IIci ROM drives them, and the reference sources.

> Full path: `E:\Dev\Repos\Ronny\RetroCore\DOCS\MacIIci_VIA1_PortAB.md`

## Sources (cross-referenced, in priority order)

1. **MAME** `E:\Dev\Emulators\mame\src\mame\apple\maciici.cpp`
   — `via_in_a` / `via_out_a` / `via_in_b` / `via_out_b` (definitive for *this*
   machine). Confirmed values quoted below.
2. **Our implementation** `src\Machines\Apple\RetroCore.Machines.MacIIci\src\MacIIciMachine.cs`
   — the `_via1.OnPortBOutput` handler + `UpdateVia1PortBInput()` + the Reset
   strap block (lines ~452–555, ~982–1010), cross-checked against NetBSD
   `viareg.h`.
3. **NetBSD** `sys/arch/mac68k/.../viareg.h` — historical bit names
   (`DB1O_rTCData`, `DB1O_rTCCLK`, `DB1O_rTCEnb`).
4. **BasiliskII** `E:\Dev\Emulators\68k\macemu_new\BasiliskII` emulates the VIA
   at a higher (trap) level and does **not** bit-bang Port A/B, so it is not a
   bit-level reference — noted for completeness.

> ⚠️ The generic "classic Mac" VIA1 Port B map (mouse quadrature on PB3/PB4,
> head-select on PB5, PFW on PB6) in older notes/`MacIIci_BIOS_POST_Analysis.md`
> is the **Mac SE/II-era** assignment. The IIci replaced the mouse-quadrature
> and PWM-sound lines with **ADB** (via the ADB/CUDA-style modem) and moved
> floppy head-select to **Port A bit 5**. Use the table below for the IIci.

---

## Port A — model-ID strap + floppy head-select

Port A is read by the ROM as a **hardware configuration strap**. On the IIci it
is wired to fixed pull-ups/downs, so `via_in_a()` returns a **constant**:

| Source | Value |
|--------|-------|
| MAME `via_in_a()` (IIci) | `return 0xc7;` |
| MAME `via_in_a_iisi()` (IIsi) | `return 0x97;` |
| Our `MacIIciMachineConfig.Via1PortAStrap` (default) | `0xC7` |

Only **PA5 is a CPU output** (`via_out_a`: `hdsel = BIT(data,5)` → SWIM `ss_w`).
All other Port A bits are inputs (the strap).

| Bit | Dir | IIci strap (0xC7) | Meaning |
|-----|-----|-------------------|---------|
| PA0 | in  | 1 | Boot-path strap. Modelled as: 1 = normal, 0 = serial diagnostic Test Manager (mac68k "ground PA0 to force diagnostic"). See note ‡. |
| PA1 | in  | 1 | Model-ID bit 0 |
| PA2 | in  | 1 | Model-ID bit 1 |
| PA3 | in  | 0 | unused |
| PA4 | in  | 0 | Model-ID bit 2 (0 = IIci, 1 = IIfx; IIsi strap sets it → `0x97`) |
| PA5 | **out** | — | Floppy **head select** (`hdsel` → SWIM `ss_w`) |
| PA6 | in  | 1 | Model-ID bit 3 |
| PA7 | in  | 1 | SCC-related strap |

`0xC7 = 1100 0111` = PA0|PA1|PA2|PA6|PA7 set, PA3=PA4=PA5=0.

> ‡ **Open point / honesty note:** Our code comments describe PA0 as the
> diagnostic boot strap, yet the default strap is `0xC7` (PA0 = 1 = "normal"),
> and the IIci still routes into the diagnostic monitor via the separate
> `POST_BootFlags` (`0x3900`) bit-test in `POST_RouteResult` (see
> `MacIIci_BIOS_POST_Analysis.md`). The two mechanisms are distinct; do not
> assume PA0 alone selects the diagnostic path on this ROM. `ForceDiagnostic()`
> clears PA0 as a convenience hook, but the observed diagnostic routing on the
> real boot is the `0x3900` test, not PA0.

---

## Port B — RTC (343-0042-B) + ADB serial

Only **PB0 and PB3 are inputs** that the machine models; PB1, PB2, PB4–PB7 are
CPU outputs.

| Bit | Dir | Meaning | MAME ref |
|-----|-----|---------|----------|
| PB0 | in/out | **RTC serial DATA** (out: `rtc.data_w`; in: `rtc.data_r` bit 0) | `via_out_b` `BIT(data,0)` / `via_in_b` `m_rtc->data_r()` |
| PB1 | out | **RTC CLOCK** (`rtc.clk_w`) | `via_out_b` `BIT(data,1)` |
| PB2 | out | **RTC CHIP-ENABLE — ACTIVE LOW** (PB2=0 → chip selected) | `via_out_b` `m_rtc->ce_w(BIT(data,2))` |
| PB3 | in  | **ADB interrupt** — reads **1 (0x08) when NO ADB IRQ pending**, 0 when asserted | `via_in_b`: `val |= 0x08` when `!m_adb_irq_pending` |
| PB4 | out | ADB "newaction" state bit 0 | `via_out_b` `set_via_state((data&0x30)>>4)` |
| PB5 | out | ADB "newaction" state bit 1 | (same — bits 4–5 together) |
| PB6 | out | Sound buffer select | (IIci) |
| PB7 | out | Mouse Y (output; not modelled as an input) | (IIci) |

**Port B read value** (`UpdateVia1PortBInput`) = `(RTC DataOut → PB0)` OR
`(0x08 on PB3 when no ADB IRQ is pending)`. Seeded at Reset so PB3 reads 1 from
power-on.

### How the ROM drives Port B

- **RTC / PRAM (1-wire serial):** the ROM bit-bangs PB2 (enable, active-low),
  PB1 (clock), PB0 (data) to clock command/data bits in and out of the
  343-0042-B RTC/PRAM. Chip is selected by driving **PB2 = 0**.
- **ADB:** the IIci talks to the ADB transceiver (CUDA-style) through the VIA
  **shift register** (CB1 clock / CB2 data) plus the PB4–PB5 "newaction" state
  bits. `OnShiftOutput` → modem (host→device byte); modem `OnDataToHost` →
  `QueueShiftInput` (device→host byte); modem IRQ → PB3 (active LOW).

---

## Interrupt wiring (context)

VIA1 is the **Level-1** interrupt source. CA1 is wired to the RBV ~60.15 Hz
vertical-blank tick (`_via1.SetCa1(true/false)` in the machine), setting VIA1
IFR bit 4; the VIA1 timer (T1) and ADB/shift-register also raise Level 1.
See `MacIIci_post.md` §"Interrupt Priority Map".

---

## Quick map vs. emulator API

| Bit | Emulator hook |
|-----|---------------|
| PA strap | `MacIIciMachineConfig.Via1PortAStrap` (0xC7); `SetVia1PortAStrap` / `ForceDiagnostic` |
| PA5 out (hdsel) | not yet routed to SWIM in our build (Port A output handler TBD) |
| PB0/1/2 (RTC) | `_rtc.SetDataIn` / `_rtc.SetClock` / `_rtc.SetEnable` (note PB2 inverted) |
| PB3 in (ADB IRQ) | `_adbModem.OnIrqChanged` → `UpdateVia1PortBInput` |
| PB4-5 out (ADB state) | `_adbModem.SetViaState((PB>>4)&3)` |
| Shift reg | `_via1.OnShiftOutput` ↔ `_adbModem.OnDataToHost` / `QueueShiftInput` |
