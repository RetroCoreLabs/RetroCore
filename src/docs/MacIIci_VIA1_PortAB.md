# Mac IIci — VIA1 Port A / Port B Bit Reference

**Chip:** VIA1 = MOS 6522 at `0x50000000` (mirror `0x50F00000`), stride `0x200`.
**Purpose:** Per-bit meaning of the two 8-bit GPIO ports on VIA1,
how the Mac IIci ROM drives them, and the reference sources.

## Sources

1. **Guide to the Macintosh Family Hardware**, 2nd edition, Apple: Table 4-6 (Port A, page 164),
   Table 4-8 (machine ID, page 165), Table 4-14 (Port B, page 171), Tables 4-24 to 4-26
   (interrupt flag register, pages 185-186).
2. **NetBSD** `sys/arch/mac68k/include/viareg.h` — names of the bits
   (`DB1O_rTCData`, `DB1O_rTCCLK`, `DB1O_rTCEnb`).
3. **Our implementation** `Machines/Apple/RetroCore.Machines.MacIIci/src/MacIIciMachine.cs`
   — the `_via1.OnPortBOutput` handler, `UpdateVia1PortBInput()` and the strap in Reset.

> ⚠️ The generic "classic Mac" VIA1 Port B map (mouse quadrature on PB3/PB4,
> head-select on PB5, PFW on PB6) in older notes/`MacIIci_BIOS_POST_Analysis.md`
> is the **Mac SE/II-era** assignment. The IIci replaced the mouse-quadrature
> and PWM-sound lines with **ADB** (through the ADB transceiver) and moved
> floppy head-select to **Port A bit 5**. Use the table below for the IIci.

---

## Port A — model-ID strap + floppy head-select

Port A is read by the ROM as a **hardware configuration strap**. On the IIci the machine-ID
pins are wired to fixed levels (Table 4-8, page 165: ID3 = 1, ID2 = 0, ID1 = 1, ID0 = 1; ID2 is 1
when the parity option is fitted). Our `MacIIciMachineConfig.Via1PortAStrap` is `0xC7`.

**PA5 and PA3 are outputs**, the others are inputs (Table 4-6, page 164).

| Bit | Dir | Our strap (0xC7) | Meaning on the IIci |
|-----|-----|-------------------|---------|
| PA0 | in  | 1 | Reserved (see the note ‡ below) |
| PA1 | in  | 1 | Machine ID bit 0 |
| PA2 | in  | 1 | Machine ID bit 1 |
| PA3 | **out** | 0 | `vSync`: synchronous modem support |
| PA4 | in  | 0 | Machine ID bit 2 (0 = IIci, 1 = IIci with the parity option) |
| PA5 | **out** | 0 | Floppy **head select** (`vHeadSel`) |
| PA6 | in  | 1 | Machine ID bit 3 |
| PA7 | in  | 1 | `vSCCWrReq`: wait/request from the SCC |

`0xC7 = 1100 0111` = PA0|PA1|PA2|PA6|PA7 set, PA3=PA4=PA5=0.

> ‡ Apple's table calls PA0 reserved. Our code uses PA0 = 0 as a way to ask for the serial
> Test Manager (`ForceDiagnostic()` clears it). No document found for that use. The IIci ROM
> chooses its diagnostic monitor with another test, the `POST_BootFlags` (`0x3900`) bits in
> `POST_RouteResult` (see `MacIIci_BIOS_POST_Analysis.md`). Do not
> assume PA0 alone selects the diagnostic path on this ROM.

---

## Port B — RTC (343-0042-B) + ADB serial

| Bit | Dir | Meaning (Table 4-14, page 171) |
|-----|-----|---------|
| PB0 | in/out | **RTC serial DATA** (`rtcData`) |
| PB1 | out | **RTC CLOCK** (`rtcClk`) |
| PB2 | out | **RTC ENABLE — ACTIVE LOW** (`rTCEnb`, 0 = chip selected) |
| PB3 | in  | **ADB interrupt** — 0 = interrupt, 1 = none |
| PB4 | out | ADB state bit 0 (`ADB.ST0`) |
| PB5 | out | ADB state bit 1 (`ADB.ST1`) |
| PB6 | out | `/Par.En`: 0 = parity checking enabled |
| PB7 | in  | `/Par.Err`: 0 = parity error |

**Port B read value** (`UpdateVia1PortBInput`) = the RTC data on PB0, `0x08` on PB3
when no ADB interrupt is pending, and the state of the ADB transceiver on PB4-PB7. Seeded at
Reset so PB3 reads 1 from power-on.

> The last part is what our code does, not what Apple's table says: there PB7 is the parity
> error input (1 = no error) and PB6 is an output. The ROM reads Port B with all
> bits as inputs to recognise the machine; our code gives `0x48` there. No document found for the
> levels on PB4-PB7 in that read.

### How the ROM drives Port B

- **RTC / PRAM (1-wire serial):** the ROM bit-bangs PB2 (enable, active-low),
  PB1 (clock), PB0 (data) to clock command/data bits in and out of the
  343-0042-B RTC/PRAM. Chip is selected by driving **PB2 = 0**.
- **ADB:** the IIci talks to the ADB transceiver through the VIA
  **shift register** (CB1 clock / CB2 data) plus the PB4–PB5 state
  bits. The transceiver gives the clock on CB1 (`SetCb1`) and the data on CB2
  (`SetCb2Input`), bit by bit, and reads what the VIA puts out (`OnCb2Output`);
  modem IRQ → PB3 (active LOW).

---

## Interrupt wiring (context)

VIA1 is the **Level-1** interrupt source. CA1 is wired to the 60.15 Hz
vertical-blank tick (`_via1.SetCa1(true/false)` in the machine), setting VIA1
IFR bit 1 (pages 185-186); the VIA1 timer (T1) and ADB/shift-register also raise Level 1.
See `MacIIci_post.md` §"Interrupt Priority Map".

---

## Quick map vs. emulator API

| Bit | Emulator hook |
|-----|---------------|
| PA strap | `MacIIciMachineConfig.Via1PortAStrap` (0xC7); `SetVia1PortAStrap` / `ForceDiagnostic` |
| PA5 out (head select) | routed to the SWIM floppy controller by the Port A output handler |
| PB0/1/2 (RTC) | `_rtc.SetDataIn` / `_rtc.SetClock` / `_rtc.SetEnable` (note PB2 inverted) |
| PB3 in (ADB IRQ) | `_adbModem.OnIrqChanged` → `UpdateVia1PortBInput` |
| PB4-5 out (ADB state) | `_adbModem.SetViaState((PB>>4)&3)` |
| Shift reg | CB1 and CB2: `_via1.SetCb1`, `_via1.SetCb2Input`, `_via1.OnCb2Output` |
