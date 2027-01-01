# BBC Micro (Model B) — Machine Architecture

This document describes how `RetroCore.Machines.BBCMicro` is wired:
the CPU, the memory map, the SHEILA I/O block and its chips, the interrupt
topology, the keyboard, and the emulation run loop. All diagrams are
[Mermaid](https://mermaid.js.org/).

> **Reference:** the SHEILA layout follows the documented BBC hardware
> (<https://tobylobster.github.io/mos/mos/S-s3.html>); the WD1770 floppy follows
> Western Digital's data sheet, and the keyboard follows the *Advanced User Guide*
> (chapter 23) and the *Advanced Reference Manual* for the Master (pages 37-40).

---

## 1. Top-level component topology

The machine is composed through the canonical `MachineBuilder` → `SystemBus`. The
CPU sees a flat 64 KB space; the **SHEILA** dispatcher (`$FE00-$FEFF`) fans I/O
out to the individual chips instead of installing eight overlapping bus slots.

```mermaid
graph TD
    CPU["CpuMOS6502 (NMOS) @ 2 MHz"]
    BUS["SystemBus (MachineBuilder)"]
    CPU <--> BUS

    BUS --> RAM["RAM $0000-$7FFF (32K)"]
    BUS --> SWR["SidewaysRomBank<br/>$8000-$BFFF (16 banks)"]
    BUS --> OSL["OS ROM $C000-$FBFF"]
    BUS --> OSH["OS ROM $FF00-$FFFF + vectors"]
    BUS --> SHEILA["SHEILA dispatcher<br/>$FE00-$FEFF"]

    SHEILA --> CRTC["MC6845 CRTC"]
    SHEILA --> ACIA["MC6850 ACIA (cassette)"]
    SHEILA --> ROMSEL["ROMSEL $FE30"]
    SHEILA --> SVIA["System VIA (MOS6522)"]
    SHEILA --> UVIA["User VIA (MOS6522)"]
    SHEILA --> FDC["Acorn 1770 / WD1770"]

    ROMSEL -. selects bank .-> SWR
    CRTC -- OnVSync --> SVIA
    SVIA -- "PA latch + /WE" --> PSG["SN76489 PSG"]
    SVIA <--> KBD["BbcKeyboardMatrix 10x8"]
    SAA["SAA5050 teletext"] -. reads MODE 7 RAM $7C00 .-> RAM
    ULA["Video ULA $FE20/$FE21<br/>mode + palette"] --> VID
    CRTC -- geometry + start addr --> VID["BbcVideoOutput (composite)"]
    VID -. reads bitmap RAM .-> RAM
    SAA --> VID
    ACIA <--> CAS["BbcCassette (UEF)"]
    FDC <--> DRV["WD1770 drives x2"]

    VID --> GFX["IGraphicsMachine → host framebuffer"]
    PSG --> AUD["SoundMixer → IAudioMachine"]
    KBD --> INP["IInputMachine / IMatrixKeyboardMachine"]
```

Capability interfaces the host pulls: **`IGraphicsMachine`** (the `BbcVideoOutput`
composite framebuffer — MODE 7 via the SAA5050 + bitmap MODES 0-6 via the Video ULA),
**`IAudioMachine`** (SoundMixer), **`IInputMachine`** + **`IMatrixKeyboardMachine`**
(keyboard).

---

## 2. CPU memory map

```mermaid
graph TD
    subgraph addr["6502 address space (64 KB)"]
        direction TB
        A0["$0000-$00FF  Zero page"]
        A1["$0100-$01FF  Stack"]
        A2["$0200-$07FF  OS workspace + vectors"]
        A3["$0800-$7BFF  User RAM"]
        A4["$7C00-$7FFF  MODE 7 screen RAM"]
        A5["$8000-$BFFF  Paged (sideways) ROM — 1 of 16 banks"]
        A6["$C000-$FBFF  OS ROM (MOS 1.20)"]
        A7["$FE00-$FEFF  SHEILA I/O"]
        A8["$FF00-$FFFF  OS ROM tail + reset/IRQ/NMI vectors"]
    end
    A0 --- A1 --- A2 --- A3 --- A4 --- A5 --- A6 --- A7 --- A8
```

- RAM end is `config.RamEndAddress`: `$7FFF` on Model B (32 K), `$3FFF` on Model A (16 K).
- The **sideways ROM** window holds whichever of 16 banks ROMSEL (`$FE30`) last
  selected — BASIC (language), DFS, ADFS, etc. live here.
- `$FC00-$FDFF` (FRED/JIM) sit inside the OS-ROM read region; they are not
  separately decoded in v1.

---

## 3. SHEILA I/O decode ($FE00-$FEFF)

SHEILA decodes on the high nibble `(address & 0xF0)` (with an A0/A3 sub-decode
for the CRTC vs ACIA pair that share nibble 0).

```mermaid
graph LR
    SH["SHEILA write/read<br/>(address & 0xF0)"]
    SH --> C0["$FE00-07 → MC6845 CRTC"]
    SH --> C0b["$FE08-0F → MC6850 ACIA"]
    SH --> C1["$FE10-17 Serial ULA (stub)"]
    SH --> C2["$FE20-2F Video ULA (BbcVideoUla: $FE20 ctrl, $FE21 palette)"]
    SH --> CADC["$FEC0-DF uPD7002 ADC (analogue joystick)"]
    SH --> C3["$FE30-3F ROMSEL"]
    SH --> C4["$FE40-5F System VIA"]
    SH --> C6["$FE60-7F User VIA"]
    SH --> C8["$FE80-9F Acorn 1770 floppy"]
    SH --> CA["$FEA0-BF 68B54 ADLC / Econet (stub)"]
    SH --> CC["$FEC0-DF uPD7002 ADC / joystick (stub)"]
    SH --> CE["$FEE0-FF Tube (stub)"]
```

The floppy block: low 3 bits decode `$FE80-83` = drive-control latch (write-only;
reads return the floating bus `0xFE`) and `$FE84-87` = WD1770 registers.

---

## 4. Interrupt topology

Two separate CPU pins. **IRQ** is the wired-OR of the two VIAs and the ACIA;
**NMI** is the wired-OR of the floppy controller's /INTRQ and /DRQ (the BBC has no
floppy DMA — the NMI handler moves each disc byte).

```mermaid
graph TD
    VSYNC["CRTC vsync"] -- CA1 --> SVIA["System VIA"]
    KEY["Keyboard auto-scan"] -- CA2 --> SVIA
    T1["100 Hz Timer1"] --> SVIA
    SVIA -- OnInterruptChanged --> MERGE{{"IRQ merge (wire-OR)<br/>SetIrq()"}}
    UVIA["User VIA"] -- OnInterruptChanged --> MERGE
    ACIA["MC6850 ACIA"] -- OnIRQ --> MERGE
    MERGE -- "level, re-asserted every instruction" --> IRQ["6502 IRQ"]

    INTRQ["WD1770 /INTRQ"] --> NMIOR{{"NMI wire-OR (ungated)<br/>UpdateNmi()"}}
    DRQ["WD1770 /DRQ"] --> NMIOR
    NMIOR -- edge --> NMI["6502 NMI"]
```

**Why the IRQ is re-asserted every instruction:** the 6502 clears its IRQ latch
when it services the interrupt. If a second source (e.g. a held keyboard CA2)
asserts while another (vsync) is already pending, it would be dropped the moment
the first is serviced. The run loop re-asserts the merged level each instruction
so the IRQ behaves level-sensitively, as the pin does (MCS6500 Hardware Manual,
section 1.4.1.2.10).

---

## 5. Keyboard (scanned matrix + CA2 auto-scan)

10 columns × 8 rows, scanned by the system VIA — **not** memory-mapped.

```mermaid
sequenceDiagram
    participant OS as MOS keyboard ISR
    participant VIA as System VIA
    participant M as BbcKeyboardMatrix
    Note over M: a key is "pressed" (typed char held a few frames)
    M-->>VIA: CA2 high (any key in rows 1-7)
    VIA-->>OS: CA2 interrupt
    OS->>VIA: clear auto-scan (latch bit3=0)
    loop columns 9..0
        OS->>VIA: write column on PA0-3
        VIA->>M: KeyUpdate() — CA2 = key in THIS column (rows 1-7)
        OS->>VIA: BIT IFR — did CA2 re-edge?
    end
    OS->>VIA: read PA7 for the addressed key
    OS->>VIA: re-enable auto-scan (latch bit3=1)
```

Key points of the model:
- Auto-scan ON (latch bit 3 = 1): CA2 = any key down in **rows 1-7** of any column.
  Auto-scan OFF: CA2 = key in the column the CPU just drove. **Row 0** (SHIFT / CTRL
  / DIP links) is excluded from the interrupt, like the 74LS30 on real hardware.
- CA2 is recomputed on **every** Port A access so it re-edges per column — that
  per-column low→high edge is how MOS finds which column holds the key.
- The matrix is **10 columns wide**, so all sampling uses a per-cell `PeekKey`
  (a byte-wide row read can't represent columns 8-9 — they would read as a stuck
  phantom key).
- Typed characters run through the matrix's queued-key state machine, advanced
  **once per 50 Hz frame** (a rate chosen for the emulator); the OS's interrupt scan
  only PEEKs, so it can't burn that queue.

---

## 6. Emulation run loop

```mermaid
flowchart TD
    START["Run(maxInstructions)"] --> LVL{"_irqMask != None?"}
    LVL -- yes --> RA["re-assert IRQ level"] --> EXE
    LVL -- no --> EXE["cpu.ExecuteOne() (1 instruction)"]
    EXE --> CHIP{"chip-tick accum >= 2 cycles?"}
    CHIP -- yes --> TICK["CRTC + VIAs tick @ 1 MHz<br/>PSG x4 @ 4 MHz<br/>floppy.Clock(emulated ns)"]
    TICK --> CHIP
    CHIP -- no --> CAS["cassette: feed tape byte if motor running"]
    CAS --> FRAME{"frame accum >= 1/50 s?"}
    FRAME -- yes --> RENDER["BbcVideoOutput.RenderFrame()<br/>(MODE 7 via SAA5050 OR bitmap via Video ULA)<br/>keyboard NotifyScanned() + KeyUpdate()"]
    RENDER --> LOOP
    FRAME -- no --> LOOP{"more instructions & not stopped?"}
    LOOP -- yes --> LVL
    LOOP -- no --> END["return executed"]
```

Clock relationships: CPU **2 MHz**; CRTC + system/user VIAs **1 MHz** (half CPU,
the MODE 7 character clock); SN76489 **4 MHz**; display + keyboard housekeeping
**50 Hz**. The floppy is advanced by feeding monotonic emulated nanoseconds into
`WD1770.Clock` so its Accurate-mode /DRQ + /INTRQ fire on real-time cadence.

---

## 7. Boot + disc bring-up (verified path)

1. Reset vector (`$FFFC`) → MOS 1.20 → ROM scan populates the type table and gives
   each service ROM its workspace.
2. Keyboard start-up DIP links (row 0, cols 2-9) select **MODE 7**; the banner
   `BBC Computer 32K` renders from `$7C00` via the SAA5050.
3. With a **Model B** Acorn 1770 DFS ROM in the `dfs` slot, the DFS sign-on
   `Acorn 1770 DFS` appears; `*DISC` selects the disc filing system and `*CAT`
   reads a real `.ssd` end-to-end (catalogue + NMI-paced sector reads).

---

## 8. Video paths (MODE 7 teletext + bitmap MODES 0-6)

The host pulls a single `IDisplayChip` — the **`BbcVideoOutput`** composite — which
routes between the two BBC video paths each 50 Hz field based on the **Video ULA**
control register (`$FE20`, bit 1 = teletext):

```mermaid
flowchart TD
    RF["BbcVideoOutput.RenderFrame()"] --> TT{"Video ULA bit 1<br/>(teletext)?"}
    TT -- yes --> M7["SAA5050.RenderFrame()<br/>reads $7C00, copy → framebuffer"]
    TT -- no --> BM["bitmap decode"]
    BM --> GEO["CRTC R1/R6/R9 + R12/R13 start"]
    GEO --> ADDR["addr = ((ma<<3) | (sc&7)) & 0xFFFF<br/>if addr&0x8000: addr -= screenlen[scrsize]"]
    ADDR --> PIX["Video ULA: de-interleave byte → logical colour<br/>palette + flash → ARGB"]
    PIX --> SCALE["nearest-neighbour → 640×500 framebuffer"]
    M7 --> OUT["IGraphicsMachine.Display"]
    SCALE --> OUT
```

Key facts (*The Advanced User Guide for the BBC Microcomputer*, chapters 18 and 19, and the HD6845 data sheet):

- **Screen-start wrap.** A display byte's address is `((ma << 3) | (sc & 7)) & 0xFFFF`,
  and when bit 15 is set the hardware wraps by subtracting `screenlen[scrsize]`
  (`{0x4000, 0x5000, 0x2000, 0x2800}`). `scrsize` comes from the **system-VIA
  addressable latch bits 4-5** (the same latch that holds sound /WE and keyboard
  auto-scan); the OS sets it per mode so the screen base lands at $3000 / $4000 /
  $5800 / $6000.
- **Pixel format.** BBC bitmap bytes pack pixels with the bit-planes interleaved.
  `BbcVideoUla.DecodeLogical(mode, byte, column)` turns a byte into 8 (high-frequency)
  or 16 (low-frequency) logical colours; the control register
  bits 2-3 select the colour depth and bit 4 the pixel clock.
- **Palette + flash.** `$FE21` programs one of 16 logical colours; the stored physical
  colour is the **one's complement** of the displayed one (`(value & 7) ^ 7`), and a
  flashing entry (bit 3) swaps to the complement while the control flash bit (bit 0)
  is set. The 8 physical colours are the same RGB set as the teletext palette.
- **Per-scanline raster splits.** The bitmap path captures the live Video ULA state
  (control register + the 16 resolved physical colours + the screen-size index) per
  displayed scanline as the CRTC walks the field — driven off `MC6845CRTC.OnFrameComplete`
  (which seeds scanline 0) + `OnDisplayEnable` (scanlines 1..N). A completed field is
  promoted into a double-buffered "ready" set that `RenderFrame` draws from, so a mid-frame
  palette / mode / screen-size change (status panels, colour bars, smooth scroll) lands on
  the correct scanlines. A cold force-render (no CRTC ticks — e.g. the direct-call unit
  tests) falls back to a full-frame render from the live registers. The CRTC character
  clock is gated on the Video ULA clock-rate bit (`$FE20` bit 4: 2 MHz 80-column / 1 MHz
  40-column + MODE 7) so an 80-column field completes one field per 50 Hz frame.
- **Hardware text cursor + interlace.** The renderer folds in the 6845 hardware cursor
  (inverts up to four character cells from R14/R15 on, within the R10/R11 raster range, selected
  by Video ULA control bits 5-7, delayed by R8 bits 6-7, gated by the blink phase). With R8
  bits 0-1 = 3 (interlace sync and video) one field shows the even lines of a character and
  the other the odd ones.

See `README.md` (ROM requirements; Model B vs Master DFS).
