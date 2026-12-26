# IBM System/360 and System/370 operator panels - research

Written 2026-12-02 as research. The panels are built since: the generic System/370 panel and
the Model 50 and Model 65 panels are drawn by `RetroCore.Machines.S370` (setting `panel`; see its
README), from section 8 of this page.

Purpose: find out what the real operator panels held (lamps, switches, keys), what each
element shows or does, and which of them our emulator can drive truthfully. Our CPU
(`RetroCore.CPU.S370`) runs the instruction set directly. It does **not** run IBM
microcode, so it has no read-only-storage (ROS) address, no ALU latches, no internal A/B
registers and no machine cycles. Any lamp that shows that kind of state must stay dark or be
left off the drawing. A plausible fake value is not allowed.

Marks used in the tables:

- **ARCH** - shows or uses architectural state that we have: PSW, general / floating-point /
  control registers, main storage, wait / stopped / load state, the IPL device address,
  interrupt requests. We can drive this truthfully.
- **BUS** - shows a value on a storage or channel bus. We can drive it only where our code
  really makes that access (a CPU or channel storage reference). What the real lamp also showed
  in between, from microcode-internal accesses, we do not have. Usable with care; see each row.
- **MICRO** - needs microcode-level or circuit-level state (ROS address, micro-order fields,
  internal registers, machine cycle, ALU, parity check latches). We do NOT have it. Leave dark
  or leave out.
- **CE** - customer-engineer (maintenance) control. Most have no meaning without the real
  circuits. Draw as a fixed switch that does nothing, or leave out; never pretend.
- **(unverified)** - I have not checked this against an IBM document.

---

## 1. Sources

All IBM manuals below are on bitsavers.org. Local copies are under
`%USERPROFILE%\OneDrive\Documents\RetroCore\Machines\S370\Downloads\bitsavers\<form>\`
with a `SOURCE.txt` (URL, date, size, MD5) beside each.

| Form | Title | Panel pages (printed numbers) |
|---|---|---|
| A22-6821-7 | IBM System/360 Principles of Operation (Dec 1967) | "System Control Panel", pp. 122-126 |
| GA22-7000-4 | IBM System/370 Principles of Operation (Sep 1975) | "System Console", pp. 243-248 |
| A24-3373-2 | IBM System/360 Model 30 Operating Guide (Dec 1966) | pp. 6-18 (OCP, console controls, displays) |
| GA24-3231-7 | System/360 Model 30 Functional Characteristics | p. 35: panel chapter withdrawn, points to A24-3373 |
| A22-6881-2 | System/360 Model 40 Functional Characteristics | "System Control Panel", pp. 11-17, Figure 3 |
| A22-6898-1 | System/360 Model 50 Functional Characteristics (1967) | pp. 11-18, Figures 3-8 (sections B, F, L, M, N) |
| A22-6908-0 | System/360 Model 50 Operating Procedures (1966) | pp. 5-16 (controls, rollers p. 10, Figure 6 section K p. 11, PSW / storage / local-storage procedures pp. 14-16); Appendix E pp. 36-41 bit meanings (read, tabled in section 5) |
| SR20-4460-2 | System/370 Operator's Reference Guide (Dec 1976) | Model 158 section (from GC38-0025; page number not recorded), Model 168 pp. 3-18 to 3-20 (from GC38-0030), display console pp. 5.50-5.51 |
| GA22-6884-3 | System/360 Model 65 Functional Characteristics (Sep 1968) | pp. 13-19, Figure 5; Appendix B p. 35 (roller summary read) |
| Y25-0501-2 | System/360 Model 65 Field Engineering Handbook (Oct 1969) | pp. 16-19: roller indicator charts and logic references |
| GA22-6942-1 | System/370 Model 155 Functional Characteristics (Jan 1971) | "System Control Panel", pp. 20-25, Figure 6 |
| GA22-6935-0 | System/370 Model 165 Functional Characteristics (Jun 1970) | "System Controls", pp. 21-26, Figures 11-12 |
| GC38-0015-2 | System/370 Model 145 Operating Procedures (Sep 1972) | pp. 11-16 (roller switches, toggles); only skimmed |
| GA22-7011-4 | System/370 Model 158 Functional Characteristics (Apr 1976) | "System Console" pp. 13-18 (control panel, keyboard, bezel indicators, display frames) |
| GA22-7010-4 | System/370 Model 168 Functional Characteristics (Jul 1976) | pp. 24-25 (indicator viewer, check stop), Appendix B "Controls and Indicators" pp. 32-37 |
| GA24-3557-3 | System/370 Model 145 Functional Characteristics | not read for panels |

The model operating procedures for the 158 (GC38-0025) and 168 (GC38-0030) were not found on
bitsavers or by web search (2026-12-02); their operator procedures are quoted in SR20-4460-2.

Other sources:

- Ken Shirriff, "Iconic consoles of the IBM System/360 mainframes"
  (https://www.righto.com/2019/04/iconic-consoles-of-ibm-system360.html) and
  "IBM System/360 Model 50" (https://www.righto.com/2022/01/ibm360model50.html). The Model 50
  post states the four roller knobs with 8 positions each and 36 lamps per row (32 bits plus
  4 parity). It says the System/360 Principles of Operation, pp. 117-121 (an edition other than
  -7), defines the common operator controls. https://static.righto.com/360/ holds no panel
  documents (checked 2026-12-02).
- A **reference implementation** (a microcode-level 360 simulator by R. Cornwell, MIT licence,
  copyright 2021; local clone beside the Hercules sources). It draws Model 30 and Model 50
  panels. It is used here as a cross-check only. Nothing in this document is copied from it.
  Where a fact below comes only from it, the row says "from a reference implementation, not
  verified against IBM documents". RetroCore code must never copy it or name it.

---

## 2. Controls common to every model (Principles of Operation)

The Principles of Operation splits the panel into **operator control**, **operator
intervention** and **customer-engineer** sections (S/360 PoO A22-6821-7 p. 122; S/370 PoO
GA22-7000-4 p. 243). The operator-control section is the same on every S/360 model "except for
the nomenclature" (Model 30 Operating Guide p. 6; Model 40 FC p. 11: "the controls in area H are
identical in all models").

### 2.1 Operator control section

| Element | Kind | What it shows / does | Source | Drive |
|---|---|---|---|---|
| EMERGENCY PULL | pull switch, latches out | Cuts all power; only maintenance can push it back; while out, POWER ON does nothing | 360 PoO p. 124; 370 PoO p. 245 | ARCH (as "machine off"; no reset back from the UI except a deliberate host action) |
| POWER ON | key, backlit | Starts power-on sequence, does a system reset. 360: lit when power-on complete. 370: lens red during sequence or partial power, white when complete, dark when off | 360 PoO p. 124; 370 PoO p. 246 | ARCH (white = machine built and reset; red only during our own start-up; never invent a power fault) |
| POWER OFF | key | Starts power-off; storage kept if CPU stopped | 360 PoO p. 124 | ARCH |
| INTERRUPT | key | Requests an external interruption; bit 25 of the interruption code (360: in the PSW; 370: external interruption code) marks the key as source; stays pending while masked or stopped | 360 PoO p. 124; 370 PoO p. 245 | ARCH |
| WAIT | lamp | CPU in wait state (PSW bit 14 = 1) | 360 PoO p. 124 | ARCH |
| MANUAL | lamp | CPU in stopped state | 360 PoO p. 124 | ARCH |
| SYSTEM | lamp | CPU usage meter or CE meter is running: CPU running, or any channel working (the 8-row table on p. 124 links it to wait/manual) | 360 PoO p. 124 | ARCH (on when CPU operating and not waiting, or any channel has an operation in progress) |
| TEST | lamp | Some manual control is not in its normal position, or a maintenance function is active | 360 PoO p. 124; 370 PoO p. 247 | ARCH (computed from our own switch positions: rate not PROCESS, address compare not normal, interval timer disabled, etc.) |
| LOAD | lamp | On from pressing LOAD until the IPL PSW is loaded; stays on if IPL fails | 360 PoO p. 124 | ARCH |
| LOAD UNIT | 3 rotary switches | 360: leftmost 0-7, two more 0-F = 11-bit I/O address. 370: three hex digits = 12 bits. Model 165: leftmost has 16 positions | 360 PoO p. 124; 370 PoO p. 246; 165 FC p. 23 | ARCH |
| LOAD | key | System reset, LOAD lamp on, MANUAL off, then IPL read from LOAD UNIT device | 360 PoO p. 123 | ARCH |
| PREFIX SELECT | key switch | Multisystem feature only: main or alternate prefix for IPL | 360 PoO p. 125 | ARCH if multiprocessing is ever built; else leave out |
| ALTERNATE PREFIX | lamp | Multisystem feature only | 360 PoO p. 126 | same |

### 2.2 Operator intervention section

| Element | Kind | What it shows / does | Source | Drive |
|---|---|---|---|---|
| SYSTEM RESET | key | System reset; always active | 360 PoO p. 125 | ARCH |
| STOP | key | Stopped state at end of current instruction (after pending interruptions); MANUAL lights | 360 PoO p. 125 | ARCH |
| RATE | rotary, 2 or more positions | PROCESS (vertical) = normal; INSTRUCTION STEP (left of vertical) = one instruction per START, then pending interruptions, then stop; timer not updated in step. Models add SINGLE CYCLE (one machine cycle) | 360 PoO p. 125; 370 PoO p. 246 | PROCESS and INSN STEP: ARCH. SINGLE CYCLE and other positions: MICRO (draw the position; selecting it must not pretend to single-cycle - see section 8) |
| START | key | Start in the manner set by RATE; only when stopped | 360 PoO p. 125 | ARCH |
| STORAGE SELECT | rotary or key switches | Main storage, general registers, floating-point registers, sometimes instruction address | 360 PoO p. 126 | ARCH for those choices; model-specific CE choices (local store, MPX) are MICRO |
| ADDRESS | toggle row | Address for store/display and for address compare | 360 PoO p. 126 | ARCH |
| DATA | toggle row | Data to store; width = model's physical storage word | 360 PoO p. 126 | ARCH (width per model, see below) |
| STORE | key | Store DATA at selected place; protection ignored; only when stopped | 360 PoO p. 126 | ARCH |
| DISPLAY | key | Show the selected place in the model's data lamps; only when stopped | 360 PoO p. 126 | ARCH (needs a lamp row to show it in - on real models that row is often an internal register, see per-model notes) |
| SET IC | key | Put address switches (some models: data switches) into PSW bits 40-63; only when stopped | 360 PoO p. 126 | ARCH |
| ADDRESS COMPARE | rotary or key switch | NORMAL/PROCESS or STOP; stop when the instruction address (all models) or any address (some models) matches the ADDRESS switches; TEST lamp on when not normal | 360 PoO p. 126; 370 PoO p. 244 | ARCH for instruction-address and CPU data-address compare; I/O-reference compare is ARCH only if our channels report their storage references |
| 370 additions | | RESTART key (restart interruption; works stopped or operating), STORE STATUS, ENABLE SYSTEM CLEAR (with LOAD or SYSTEM RESET = clear reset), TOD CLOCK key/switch (SET CLOCK allowed only while held / in "set"), CHECK STOP indicator, THERMAL/CB POWER CHECK lamp, IMPL controls, display-and-enter of control registers and storage keys | 370 PoO pp. 244-248 | ARCH for all except IMPL (MICRO: there is no microcode to load) and THERMAL/CB (no such event in our machine: stays dark) |

---

## 3. System/360 Model 30 (2030)

Source: Model 30 Operating Guide A24-3373-2 pp. 6-18, Figure 2 (whole panel), Figure 3
(display-storage selection dial), Figure 4 (display indicators). The Model 30 FC (GA24-3231-7
p. 35) withdrew its own panel chapter and points to this guide.

**Operator control panel (OCP), lower right**: "four push buttons, three 16-position rotary
switches, and six indicators" (p. 6). It holds the common section 2.1 controls; on the Model 30
the load unit is set on rotaries G, H, J (p. 9).

### Switches

| Element | Kind | Positions / function | Drive |
|---|---|---|---|
| A, B, C, D | 4 rotary, 16 positions (one hex digit, plus parity) | Address for store/display of main or auxiliary storage; compare address for SAR or ROS compare (p. 9) | ARCH for main storage; auxiliary storage = MICRO (it is the microcode's own store) |
| F, G, H, J | 4 rotary, 16 positions | Instruction start address (SET IC), ROS start address, load unit (G, H, J), data byte (H, J) for STORE (p. 9) | ARCH except ROS address use |
| E | dual concentric rotary ("display-storage selection dial") | Picks main storage (MS), auxiliary storage (AS), or one of many internal registers for display/store (p. 9, Figure 3) | MS only: ARCH. Every register position: MICRO |
| RATE | rotary, 3 positions | INSN STEP, PROCESS, SINGLE CYCLE (= one ROS cycle) (p. 10) | INSN STEP/PROCESS ARCH; SINGLE CYCLE MICRO |
| CHECK CONTROL | rotary | DIAGNOSTIC, DISABLE, PROCESS, STOP, RESTART (p. 10) | CE/MICRO |
| ADDRESS COMPARE | rotary | PROCESS, ROAR SYNC, ROAR STOP, EARLY ROAR STOP, ROAR RESTART, ROAR RESTART WITHOUT RESET, ROAR RESTART STORE BYPASS, SAR RESTART, SAR STOP, SAR DELAYED STOP (pp. 10-12) | SAR DELAYED STOP (stop at end of the instruction that touches the address): ARCH. SAR STOP (stop at end of the storage cycle): MICRO. All ROAR positions: MICRO |
| ROS CONTROL | rotary | ROS SCAN, INHIBIT CF STOP, PROCESS (p. 12) | CE/MICRO |
| INT TMR | toggle | Interval timer on/off (p. 13) | ARCH |

### Keys

POWER ON, POWER OFF, EMERGENCY PULL, INTERRUPT, LOAD (OCP); SYSTEM RESET, ROAR RESET (MICRO),
START, SET IC (from F-J), CHECK RESET, STOP, STORE (byte from H, J), DISPLAY, LAMP TEST (all
lamps on, a little dimmer; usable while running) (pp. 12-14).

Note: on the Model 30, SET IC and STOP leave the address of the next instruction in the B and A
register lamps (p. 13). Those are internal registers. To show the instruction address
truthfully we would have to put it into a lamp row the real machine uses for something else -
which is itself a fake. Decision needed later; see section 8.

### Lamps (Figure 4, pp. 14-15, read from the page images)

Read from the rendered page images `model30/A24-3373-2_M_pdfpage14.png` (part 1) and
`model30/A24-3373-2_M_pdfpage15.png` (part 2), not from the scanned text. Left to right; "P" =
parity lamp; "|" = a printed divider. Byte-wide registers are labelled twice: bit weight 8 4 2 1
8 4 2 1 on top, bit number 0-7 below.

| Row (as printed) | Lamps, left to right | Drive |
|---|---|---|
| READ ONLY STORAGE, row 1 | CN: P, 0 1 2 3 4 5 · ADR: P · LP · W REGISTER: P, bits 3 4 5 6 7 (weights 1 8 4 2 1) · X-REGISTER: P, bits 0-7 (8 4 2 1 8 4 2 1) | MICRO (CN = next-address field; W/X = the 13-bit ROS address) |
| READ ONLY STORAGE, row 2 | SA: P · CH: 0 1 2 3 · CL: 0 1 2 3 · CA: A 0 1 2 3 · CB: 0 1 · CM: 0 1 2 · CU: 0 1 · CK: A P 0 1 2 3 | MICRO (micro-order fields) |
| READ ONLY STORAGE, row 3 | CR: P · CD: 0 1 2 3 · (gap) · CF: 0 1 2 · CG: 0 1 · CV: 0 1 · CC: 0 1 2 · CS: A 0 1 2 3 | MICRO |
| COUNT REGISTER | P, 0-7 · P, 0-7 (two bytes, 16 bits + 2 P) | Selector channel 1 byte count: ARCH only if our channel exposes the live residual count (it is a CCW count) |
| CHANNEL NUMBER ONE: DATA REGISTER, KEY, COMMAND | DATA: P, 0-7 · KEY: P, 0-3 · COMMAND: 4-7 (the KEY/COMMAND byte shares one parity lamp) | Data register: MICRO (byte in flight). KEY (CAW key) and COMMAND (CCW command code low part): ARCH if the channel exposes them (unverified which 4 bits of the command are shown) |
| CHANNEL ONE: FLAGS, TAGS, CHECKS | FLAGS: CD CC SLI SKIP PCI · TAGS: OP IN, ADR IN, STAT IN, SERV IN, SEL OUT, ADR OUT, CMND OUT, SERV OUT, SUP OUT · CHECKS: IL, PROG, PROT, CHNL DATA, CHNL CTRL, INT FACE | FLAGS: ARCH (CCW flags). TAGS: MICRO (interface wires). CHECKS: IL, PROG, PROT are channel-status conditions we have: ARCH; CHNL DATA, CHNL CTRL, INT FACE: dark (no hardware errors) |
| CHANNEL NUMBER TWO | same layout as channel one | same |
| MPX CHANNEL TAGS · MPX CHANNEL BUS-OUT REGISTER | 9 tags (OP IN ... SUP OUT) · P, bits 0-7 | MICRO |
| MAIN STORAGE ADDRESS REGISTER | P, 0-7 · P, 0-7 (16 bits + 2 P) · MAIN STOR / AUX STOR lamps | BUS; MAIN/AUX STOR: AUX is microcode storage, so only MAIN is honest |
| MAIN STORAGE DATA REGISTER · ALU OUTPUT | P, 8 4 2 1 8 4 2 1 · 8 4 2 1 8 4 2 1 (no parity lamp) | MSDR: BUS. ALU: MICRO |
| B-REGISTER · A-REGISTER | P, 0-7 · P, 0-7 | MICRO (A/B hold the next instruction address after a stop: see note above) |
| CPU STATUS (3 x 3 block) | EX, MATCH, ALLOW WRITE / 1050 INTV, (blank), 1050 REQ / MPX CHNL, SEL CHNL, COMP MODE | EX: on at end of each instruction, stays on when stopped at end of instruction (p. 15): ARCH. MATCH: compare switches A-D equal the MSAR or ROAR: ARCH for the MSAR case. ALLOW WRITE, COMP MODE: MICRO. 1050 INTV / REQ: ARCH if the console device reports them. MPX / SEL CHNL: unverified meaning (text not read) |
| CPU CHECKS (3 x 3 block) | STOR ADR, STOR DATA, (blank) / B REG, A REG, ALU / ROS ADR, ROS SALS, CTRL REG | dark (no parity checks in our machine) |
| SYS, MAN, WAIT, TEST, LOAD (OCP) | 5 | ARCH |

**Summary for Model 30:** almost the whole top two-thirds is microcode state. Only the OCP,
the rotaries, RATE (two positions), SAR DELAYED STOP, STORE/DISPLAY to main storage and the
CPU status lamps EX/MATCH can be honest.

---

## 4. System/360 Model 40 (2040)

Source: Model 40 FC A22-6881-2 pp. 11-17, Figure 3 (sections B, C, D, F, G, H).
Operator controls in area H (emergency pull in B); intervention in F and G; C and D mainly CE.

| Element | Kind | Detail | Drive |
|---|---|---|---|
| Operator section H | | as section 2.1; "all keys have momentary action" (p. 11) | ARCH |
| RATE | rotary, 3 positions | PROCESS, INSN STEP, SINGLE CYCLE (p. 14) | 2 ARCH, SINGLE CYCLE MICRO |
| STORAGE SELECT | rotary, 6 positions | MS, GP, FP, IC, PSW, SP (storage protection key register) (pp. 14-15) | ARCH, all six |
| ADDRESS | 18 lever switches, colour-coded by hex digit; down = 1, centre = 0 | Main storage: 18 low bits of address (Model 40 max 256 KB). GP: switches 0-3 of byte 1 = register, switch 7 = halfword. FP: 0-3 = register (0, 2, 4, 6), 6-7 = halfword. PSW: 6-7 = which halfword (p. 15) | ARCH |
| DATA | 18 lever switches (16 data + 2 not used for store) in panel F | Halfword to store (p. 15-16) | ARCH |
| STORAGE DATA lamps | 18 (16 data + 2 parity) | Show the stored / displayed halfword (p. 16) | ARCH for the 16 data bits after STORE/DISPLAY. The 2 parity lamps: we would have to compute parity; real parity is correct after a store, so computing odd parity per byte is truthful (unverified that it is odd parity on this row) |
| STORAGE ADDRESS lamps | (count not stated in text I read) | Show the address used by STORE/DISPLAY (p. 16) | ARCH after a manual operation; live while running = BUS |
| STORE, DISPLAY, SET IC (via IC position + STORE), START, STOP, SYSTEM RESET, CHECK RESET | keys | as section 2.2; CHECK RESET resets error indicators | ARCH (CHECK RESET has nothing to reset: harmless) |
| LOG-OUT | key | Runs the log-out microprogram, then the CPU checkout microprogram, then system reset + machine-check interruption (p. 16) | MICRO - leave out or make it do nothing visible; do not fake a log-out |
| PSW RESTART | key | Load PSW from location 0 and run (p. 16) | ARCH |
| ADDRESS COMPARE | rotary | PROCESS (normal), STOP ON MS (stop at end of instruction when instruction or data fetch touches the address), other positions CE (p. 17) | PROCESS, STOP ON MS: ARCH; others CE |
| CPU CHECK | rotary | PROCESS, STOP, DISABLE, CHECK RESTART (p. 17) | CE/MICRO (we raise no machine checks) |
| Key switch and meters | key switch + 2 hour meters | Usage meter or CE meter runs; CE position turns TEST on (p. 17) | ARCH (a running time counter) |
| TEST lamp list | | Rate, diagnostic control, address compare, channel test, reverse data parity, display lever not at ROBAR, MPX store, disable interval timer, CPU check, meter key to CE, manual interface, DSAB IRPT (p. 13) | compute from the switches we draw |
| Lamp rows in C/D (ROS, local store, data flow) | many | Not described in the FC ("intended primarily for customer engineer use") | MICRO; content of these rows not researched (unverified) |

---

## 5. System/360 Model 50 (2050)

Sources: Model 50 FC A22-6898-1 pp. 11-18, Figures 3-8; Shirriff 2022.

Layout (FC p. 11, Figure 3): operator controls in sections C (emergency pull) and N; intervention
in L, M, N; A, B, F, G, K mainly CE. Upper half: roller lamp rows; lower half: switch rows.

### Roller lamp rows

Source: Model 50 Operating Procedures A22-6908-0 p. 10 and Figure 6 "Section K Panel" (p. 11,
image `model50/A22-6908-0_pdfpage11.png`). The status indicators on panel G are **144 lamps in
four rows of 36**, each row split in the middle (18 + 18). Each row has a roller select switch
on panel K that also turns a printed legend. Appendix E (pp. 36-41) gives the bit meanings
(not yet read). Shirriff's "8 positions each" is true only for roller 4: the manual lists six
positions for rollers 1-3 and eight for roller 4.

| Roller (legend group) | Pos. | Shows (A22-6908-0 p. 10) | Drive |
|---|---|---|---|
| 1 (common channel / multiplexor) | 1 | Common channel: I/O instruction | MICRO |
| | 2 | Common channel: I/O routine | MICRO |
| | 3 | Common channel: control registers, buffers | MICRO |
| | 4 | Multiplexor channel: data buffers | MICRO |
| | 5 | Multiplexor channel: interface and control | MICRO |
| | 6 | Multiplexor channel: control triggers | MICRO |
| 2 (selector channel) | 1 | B register | MICRO |
| | 2 | C register | MICRO |
| | 3 | Byte counter, miscellaneous registers, channel checks | byte count partly ARCH; rest MICRO |
| | 4 | Position, control and request registers | MICRO |
| | 5 | A clock and control registers | MICRO |
| | 6 | General purpose and flag registers, MP latches | MICRO |
| 3 (CPU 1) | 1 | L register (local storage read-out; first half of current PSW when displayed) | ARCH only right after a DISPLAY of a register or PSW (the documented procedure shows them here); MICRO while running |
| | 2 | R register | MICRO |
| | 3 | M register | MICRO |
| | 4 | H register | MICRO |
| | 5 | SAR, byte stats, byte store stats | SAR: BUS; stats MICRO |
| | 6 | ROS group 3 (bits 56-89) | MICRO |
| 4 (CPU 2) | 1 | ROS group 1 (bits 0-30) | MICRO |
| | 2 | ROS group 2 (bits 31-55) | MICRO |
| | 3 | ROAR, external interrupt register, stats; the "PSW" part = first byte of the second PSW word | PSW byte (ILC, CC, program mask): ARCH; ROAR MICRO; external interrupt register: ARCH-able (unverified bit meanings, Appendix E) |
| | 4 | Byte counters, F register (storage protect key of PSW), edit and GP stats, storage ring | F register = PSW key: ARCH; rest MICRO |
| | 5 | LSAR, J register, MD, G1, G2 | MICRO |
| | 6 | Error register | dark |
| | 7 | Current ROS address | MICRO |
| | 8 | Previous ROS address | MICRO |

#### Bit meanings of each roller position (A22-6908-0 Appendix E, pp. 36-41)

Read from the PDF text layer and checked against the page images of p. 36. Bit positions count
from the left of the 36-lamp row. Names are as printed. Everything in this table is
microcode or channel-hardware state unless the last column says otherwise.

| Roller / pos. | Bits | Name | Meaning (short) | Drive |
|---|---|---|---|---|
| 1/1 common channel instruction status | 0-3 | I/O INSTRUCTION | SIO, TIO, HIO or TCH issued; on until the channel answers | MICRO |
| | 4-6 | CHAN NUMBER | selected channel, binary | MICRO (we know it, but only during the instruction) |
| | 7-10 | INSTRUCTION REPLY | condition code the channel answered with | MICRO |
| | 11 | REPLY | reply received | MICRO |
| | 12 | BCHI | branch on channel interrupt (unmasked channel wants to interrupt) | MICRO |
| | 13 | PRCD ON IRPT | proceed on interrupt (CPU reply to BCHI) | MICRO |
| | 14 | TIME OUT | no reply within 74 us | MICRO |
| | 15 | TIME OUT CHK | no answer after time-out | MICRO |
| | 16 | FOUL | program check on SIO found by microprogram | MICRO |
| 1/2 common channel I/O routine status | 0 | RTNE RCVD | request to break into CPU granted | MICRO |
| | 1 | PCI ENABL | during a PCI routine | MICRO |
| | 2 | BREAK IN | break-in happening | MICRO |
| | 3 | I/O RTNE | I/O routine running | MICRO |
| | 4 | EARLY FIRST CYCLE | | MICRO |
| | 5 | FIRST CYCLE | | MICRO |
| | 6 | CHAIN FIRST CYCLE | | MICRO |
| | 7 | LS RD | local store read (B register to local store buffer) | MICRO |
| | 8 | LS WR | local store write | MICRO |
| | 9 | CHAL DTC | channel to adder latch transfer | MICRO |
| | 10 | ALCH DTC | adder latch to channel transfer | MICRO |
| | 11 | CHAIN | last cycle, another routine follows | MICRO |
| | 12 | LAST CYCLE | last cycle, no chaining | MICRO |
| | 13 | BREAK OUT | routine done, CPU and ROS restored | MICRO |
| | 14-17 | SBCR | storage byte control register (selector channel read store) | MICRO |
| | 18 | - | spare | dark |
| | 19-20 | ROS BITS 33, 34 | timing signals to channel | MICRO |
| | 21-22 | ROS BITS 47, 48 | control signals to channel | MICRO |
| | 23 | FIRST CYCLE CHK | | MICRO |
| 1/3 common channel control registers | 0-11 | BUFFER 1, 2, 3 | channels using the CPU; control and error gating | MICRO |
| | 12-16 | I/O STATS | five I/O stats for microprogram branching | MICRO |
| | 17 | - | spare | dark |
| | 18 | I/O CHECK MODE | channel using CPU; CPU errors may be the channel's | MICRO |
| | 19-21 | LOGS 1, 2, 3 | selector channel being logged | MICRO |
| | 22 | LOG GATE STATUS | | MICRO |
| | 23 | LOG RESET | | MICRO |
| 1/4 multiplexor data buffers | 0-8 | BUFFER 1 | contents + parity | MICRO |
| | 9-17 | BUFFER 2 | contents + parity | MICRO |
| | 23 | REQ LOG-OUT | multiplexor error asks for log-out | dark |
| 1/5 multiplexor interface and control | 0-10 | SEL OUT, SEL IN, OP IN, SUP OUT, REQ IN, SVC OUT, ADR OUT, CMND OUT, SVC IN, ADR IN, STAT IN | interface tag lines | MICRO |
| | 11-12 | - | spare | dark |
| | 13-21 | BUS OUT | bus-out byte + parity | MICRO |
| | 22 | PRGM CHK | storage boundary violation | MICRO (event, not held state) |
| | 23 | STOR PROT CHK | protection key mismatch on store | MICRO (as above) |
| 1/6 multiplexor control triggers | 0-3 | CONTROLLED EMIT | ROS emit field at DTC | MICRO |
| | 4-8 | ROUTINE | first micro-address of requested/running routine | MICRO |
| | 9-10 | REQUEST TGRS PRIORITY | | MICRO |
| | 11 | PCI | PCI routine requested | MICRO |
| | 12 | CC | current CCW has command chaining flag | MICRO |
| | 13 | DTC | | MICRO |
| | 14 | UCW | store new count/address into UCW | MICRO |
| | 15 | IB FULL | interrupt pending in the channel | ARCH-able (a multiplexor interrupt is pending) |
| | 16 | POLL | channel idle | ARCH-able (no operation in progress on the multiplexor) |
| | 17 | BURST MODE | | MICRO |
| | 18-21 | MPX I/O STAT | | MICRO |
| | 22 | DATA XFR CTRL | byte moving on the interface | MICRO |
| | 23 | CC RESET CTRL | | MICRO |
| 2/1 selector B register | 0-35 | B register, parity at 0, 9, 18, 27 | channel word buffer next to the CPU adder latch | MICRO |
| 2/2 selector C register | 0-35 | C register, parity at 0, 9, 18, 27 | byte assembly/disassembly at the interface | MICRO |
| 2/3 selector byte counter | 0-2, 3-5 | BYTE COUNTER A, B | phase A/B + parity | MICRO |
| | 6-7 | END REG | last byte + 1 | MICRO |
| | 8-10 | LAST WORDS | last-three-words latches | MICRO |
| | 11-14 | EOR COUNT, INTLK, EOR1, EOR2 / EOR READ INTLK | end-of-record control | MICRO |
| | 15 | BAC | B register almost changed (local store bypassed) | MICRO |
| | 16 | LS ENABL | | MICRO |
| | 17-19 | REGS FULL | local store, B, C hold data | MICRO |
| | 20-26 | READ BACKWARD, READ OP, READ RDY, READ IF, WRITE OP, WRITE RDY, WRITE IF | decoded op and readiness | READ/WRITE/READ BACKWARD op decoded: ARCH-able (we know the CCW command of the running operation); RDY/IF: MICRO |
| | 27 | CD=PC TYPE CHK | program check in write data chaining | MICRO |
| | 28 | SIM CHK | simulated check (interrupt without unit status) | MICRO |
| | 29 | ILI CHK | incorrect length | ARCH (CSW channel-status bit) |
| | 30 | PRGM CHK | program check | ARCH (CSW bit) |
| | 31 | STOR PROT CHK | protection check | ARCH (CSW bit) |
| | 32 | CHAN DATA CHK | | dark (no hardware errors) |
| | 33 | CHAN CTRL CHK | | dark |
| | 34 | IF CTRL CHK | interface control check | dark |
| | 35 | CHAIN CHK | channel overrun in input chaining | dark |
| 2/4 selector position register | 0-8 | POSITION REGISTER | routine being processed: UA fetch, CCW1 type, CCW2 type, unit sel, rd store, wr fetch, end up, comp, irpt | MICRO |
| | 9-12 | CYCLE COUNTER | | MICRO |
| | 13-15 | CLOCK | A clock position | MICRO |
| | 16-17 | LS REQ, PCI REQ | | MICRO |
| | 18-20 | PRIORITY | | MICRO |
| | 21-26 | REQUEST REGISTER | | MICRO |
| | 27-30 | STAT | I/O stats | MICRO |
| | 31-34 | COM CHAN DETECT | | MICRO |
| | 35 | CCD INH RTNE | | MICRO |
| 2/5 selector control registers | 0-1 | POS REG TRF, INH RD STOR | | MICRO |
| | 2-5 | A CLOCK | | MICRO |
| | 6-7 | SPD1, SPD2 | special purpose latches | MICRO |
| | 8 | INSN SCAN | channel idle, ready | ARCH-able (selector channel not busy) |
| | 9 | CHAN IN USE | channel doing an operation | ARCH-able (selector channel busy) |
| | 10-24 | POLL, POLL IRPT END, INSN INH, BC RDY, UA TO BUS O, U SEL ADR OUT, COMPARE (2 bits), STOP, IF CDA FIRST BYTE, CD (chain data), BC MOD ENABL, WR CHAIN RDY, REC END, OP IN TEST | sequencing latches | MICRO (CD latch = data chaining in use: ARCH-able, unverified) |
| | 25 | channel stop condition | | MICRO |
| | 26-35 | SEL OUT, stop routine, SEL IN, OP IN, SVC OUT, ADR OUT, CMND OUT, SVC IN, ADR IN, STAT IN | interface lines (bit 27 = stop routine) | MICRO |
| 2/6 selector registers | 0 | - | spare | dark |
| | 1-7 | GENERAL PURPOSE REGISTER | prefetched control info / byte control | MICRO |
| | 8-10 | - | spare | dark |
| | 11-15 | FLAG REG | CSW-associated flag bits active (CD, CC, SLI, SKIP, PCI order not printed) | ARCH-able (flags of the current CCW; bit order unverified) |
| | 16-22 | FIN, FIRST WORD, (18 spare), FIRST BYTE, TOTAL REC FETCH, WR CHAIN PRCD, STOP REL | | MICRO |
| | 23-25 | - | spare | dark |
| | 26 | STAT NEXT | | MICRO |
| | 27 | - | spare | dark |
| | 28-31 | MP | multipurpose latches C1-C4 | MICRO |
| | 32-35 | SUP OUT, REQ IN, SVC OUT HOLD, BLOCK STAT IN | | MICRO |
| 3/1 CPU L register | 0-35 | L register, parity at 0, 9, 18, 27 | adder X input, local store buffer | see roller table above (ARCH only after a register/PSW DISPLAY) |
| 3/2 CPU R register | 0-35 | R register | adder Y input, local store buffer | MICRO |
| 3/3 CPU M register | 0-35 | M register | alternate Y input, mover V input | MICRO |
| 3/4 CPU H register | 0-35 | H register | alternate Y input | MICRO |
| 3/5 CPU SAR and byte stats | 0-26 | SAR, parity at 0, 9, 18 | storage address register (main and bump storage) | BUS |
| | 28-31 | BYTE STATS 0-3 | | MICRO |
| | 32-35 | BYTE STORE STATS 0-3 | | MICRO |
| 3/6 ROS word bits 56-89 | 0-33 | P, CE (emit), LX, TC, RY, AD (CPU) / CL (I/O), AB, BB, SS | adder inputs and function, branch tests, stat setting | MICRO |
| 4/1 ROS word bits 0-30 | 0-31 | P, LU, MV, ZP, ZF, ZN, TR, WS, CS, SA, SF | mover inputs, next ROS address, adder latch destination, local store control | MICRO |
| 4/2 ROS word bits 31-55 + mover function | 0-31 | P, IV, CT, AL, WM, WL, HC, UP, MD, MS, LB, MB, CG, DG, MG, UL, UR, MOVER FUNCTION CPU (26-28), MOVER FUNCTION I/O (29-31) | | MICRO |
| 4/3 CPU ROAR | 0 | ONE SYL OP | halfword instruction | MICRO |
| | 1 | REFETCH | | MICRO |
| | 6-11 | ROS BASE ADR | ROAR bits 0-5 | MICRO |
| | 12-15 | FUNCTION BIT | ROAR bits 6-9 | MICRO |
| | 16-17 | BRANCH A, B | ROAR bits 10, 11 | MICRO |
| | 18-23 | EXT IRPT REG | external interrupt register | ARCH-able (pending external interruption sources; bit order unverified) |
| | 24-31 | PSW | PSW bits 32-39 (ILC, CC, program mask) | ARCH |
| 4/4 CPU byte counters | 0 | I/O MODE | in an I/O routine | MICRO |
| | 1-3 | I/O REG | + parity | MICRO |
| | 4 | TIMER IRPT | timer interrupt stat (timer reached zero) | ARCH (interval timer interruption pending) |
| | 5 | CONS IRPT | console interrupt stat (INTERRUPT key) | ARCH (interrupt-key interruption pending) |
| | 6-8, 9-11 | L BYTE CNTR, M BYTE CNTR | + parity | MICRO |
| | 12-16 | F REG | 4-bit shift spill/enter + parity | MICRO (note: p. 14 of the same manual uses roller 4 position 4 to show the storage protect key in the F register after a store-key operation; only then is it ARCH) |
| | 17 | Q REG | 1-bit shift spill | MICRO |
| | 18-19 | EDIT STATS | | MICRO |
| | 20-27 | GP STATS 0-7 | | MICRO |
| | 28-29 | L SIGN, R SIGN | | MICRO |
| | 30 | CARRY | | MICRO |
| | 31 | RTL | retry threshold latch | MICRO |
| | 32-35 | STORAGE RING | R1, R2, R3, W1 | MICRO |
| 4/5 CPU LSAR | 0-6 | LSAR | local store address + parity | MICRO |
| | 7-8 | FN LS | local store function | MICRO |
| | 9-13 | J REG | + parity | MICRO |
| | 14-18 | MD | MD counter + parity | MICRO |
| | 19 | - | spare | dark |
| | 20-25, 26-31 | G1, G2 | length counters + sign + parity | MICRO |
| 4/6 CPU error register | 0-26 | half sum 0-7 ... 24-31, sum bytes, carry, L/M byte counters, MD, G1, G2, mover inputs/output, local store address, SAR bytes, ROS 1-30 / 32-55 / 57-89, storage protect, LCS summary check, log request | error latches | dark (no hardware errors) |
| | 27-31 | - | spare | dark |
| 4/7 current ROS address | 6-17 | | | MICRO |
| 4/8 previous ROS address | 6-17 | | | MICRO |

"ARCH-able" = a lamp whose meaning matches state our emulator has, but which the real machine
set and cleared at microcode moments we do not reproduce; showing our value is close to the real
meaning, not identical. These are candidates, not decisions.

**Fixed rows:** "The instruction counter is always on display in the instruction address
register" (A22-6908-0 p. 15): a fixed INSTRUCTION ADDRESS REGISTER row, read when stopped.
This row is **ARCH**: we can show the PSW instruction address. While running the real lamps
changed with every instruction, which our value also does. Main storage DISPLAY shows the word
"in the storage data register" (p. 15): ARCH after DISPLAY, BUS while running. MASTER CHECK lamp
(p. 10): dark. Other fixed-row labels (DATA BUS, SAR COMPARE, ROS ADDRESS) come only from the
reference implementation, not verified against IBM documents.

**Register store/display on the Model 50** goes through local storage: address switches 22-23
pick the sector (00 multiplexor channel, 01 working storage, 10 floating-point registers, 11
general registers), 24-27 the word; result in the L register (roller 3 position 1). The current
PSW first half is local-storage address 170 (hex) (pp. 15-16). So STORAGE SELECT LOCAL with
sectors 10 and 11 is ARCH; sectors 00 and 01 are MICRO.

### Switches and keys (FC pp. 13-18)

| Element | Panel | Kind | Detail | Drive |
|---|---|---|---|---|
| Operator section N | N | | section 2.1, "identical in all models of the System/360" | ARCH |
| ADDRESS | L | 24 key (toggle) switches | 24-bit address; low 2 bits not used for storage (word access); colour-coded hex groups; changing them with IAR compare on STOP can cause a machine check | ARCH |
| DATA | L | 32 key switches (+ leftmost not used) | one word | ARCH |
| REV DATA PTY | L | toggle | store with inverted parity; TEST on | MICRO (we keep no parity) - leave out |
| STORAGE SELECT | L | rotary, 4 positions | MAIN, PROTECT (storage key), LOCAL (CE), MPX (CE) (p. 18) | MAIN, PROTECT: ARCH. LOCAL (general/floating registers live in local storage; address is a local-store address), MPX: MICRO as labelled; a LOCAL position that maps the 360-documented register numbers would be our invention |
| RATE | M | rotary, 3 positions | PROCESS, INSN STEP, SINGLE CYCLE (pp. 16-17) | 2 ARCH, 1 MICRO |
| ADDRESS COMPARE (IAR) | M | key switch | STOP (stop after the addressed instruction), PROCESS, SYNC (CE scope pulse); adds about 3 microseconds per instruction (p. 16) | STOP, PROCESS ARCH; SYNC CE |
| ADDRESS COMPARE (ROS) | M | | stop/sync on ROS address | MICRO |
| SAR COMPARE | M | key switch | STOP on data-address match against data switches 8-31; data switches 0-1 pick CPU, channel or both references (p. 17) | ARCH for CPU references; channel references ARCH if channels report them |
| SET IC, START, STOP, STORE, DISPLAY, SYSTEM RESET, CHECK RESET, PSW RESTART | M | keys | as section 2.2 | ARCH |
| FLT MODE / FLT CONTROL, ROS mode, repeat instruction, stop-on-check, etc. | M, B, F | | CE (p. 15 test-light list: rate, FLT mode, IAR compare, ROS compare, meter switch, SAR compare) | CE/MICRO |
| Key switch and meters | M | | as Model 40 (p. 18) | ARCH |
| Three hex dials, lower right | N | | Load unit (Shirriff) | ARCH |
| Voltmeter, marginal check knobs | upper left | | CE (Shirriff) | leave out or draw inert |

---

## 6. System/360 Model 65 (2065)

Source: Model 65 FC GA22-6884-3 pp. 13-19, Figure 5. Sections: G (operator, lower right),
C (emergency pull), E and F (intervention + CE), A and B (CE only).

| Element | Kind | Detail | Drive |
|---|---|---|---|
| Operator section G | | section 2.1. POWER ON backlit white; changes to red on a power fault. 5-second delay on POWER OFF | ARCH |
| RATE | rotary, 4 positions | PROCESS, INSN STEP, SINGLE CYCLE (one 200 ns cycle), SINGLE CYCLE STORAGE INHIBIT (CE) | 2 ARCH, 2 MICRO |
| DATA | 64 toggles, hex groups | one doubleword; switches 53-63 also a count for pulse mode | ARCH |
| ADDRESS | 24 toggles, hex groups | storage address; switches 2-20 for address compare; 0-11 for ROS compare sync | ARCH (ROS use MICRO) |
| STORAGE SELECT | toggle, 3 positions | MAIN, LOCAL, MAIN BYTE. LOCAL: address switch 19 = 0 general / 1 floating; five low switches = register; 19 and 20 both 1 = a working register | MAIN, MAIN BYTE: ARCH. LOCAL with the documented GR/FR mapping: ARCH. Working register: MICRO |
| STORE, DISPLAY | keys | DISPLAY MAIN shows in the ST and AB registers (rollers 1-4 position 3); LOCAL shows in T register (roller 2 position 3) | ARCH, if those roller rows are drawn to show only that value after the key (see section 8) |
| SET IC | key | sets PSW bits 40-63, does an instruction fetch, stops; instruction address then shown in the D register | ARCH |
| PSW RESTART | key | load PSW from 0-7; run if RATE = PROCESS | ARCH |
| ADDRESS COMPARE STOP | toggle | centre = sync pulse, down = stop at end of instruction on storage-address-bus match with address bits 2-20 | ARCH for CPU references |
| CPU CHECK | toggle | PROC, STOP, DSAB | MICRO/CE |
| LOG OUT | key | stores machine status (44 words at 128) | MICRO - leave out |
| STOP ON STORAGE CHECK, STORAGE INDICATE, DEFEAT INTERLEAVING, PULSE MODE, REPEAT INSN, REPEAT ROS ADDRESS, TEST MODE, DISABLE INTERVAL TIMER | toggles | TEST-light list p. 16 | DISABLE INTERVAL TIMER: ARCH; REPEAT INSN: possibly ARCH (unverified what it does); rest CE |
| ROS TRANSFER, RESTART FLT I/O | keys | CE | leave out |
| Roller indicators | section E: **6 rows x 36 lamps**, each with a 6-position roller, knob at the right | p. 18 | mostly MICRO. Documented ARCH positions: in wait or stopped state, roller 4 position 1 shows the current PSW except the instruction address (D register, roller 1 position 2) and ILC (E register bits 0-1, roller 5 position 3) |
| Key switch and meters | section F | | ARCH |

The 65 rollers show the PSW **only in wait or stopped state** (p. 19). While running they show
live data-flow registers. So an honest drawing shows the PSW positions when stopped or waiting
and keeps those lamps dark while running.

### Model 65 roller positions

Sources:
- IBM chart: Model 65 Field Engineering Handbook Y25-0501-2 (Oct 1969), printed pp. 17-18,
  "2065 Indicators - Roller 1, 2, 3" and "Roller 4, 5, 6". These pages have the full 36-lamp
  legend for every position, rendered to `model65/Y25-0501-2_pdfpage18.png` and
  `..._pdfpage19.png`. Page 16 and page 19 of the handbook give the logic-page (ALD)
  references.
- FC GA22-6884-3 p. 35 (Appendix B): "six 6-position roller switches and 36 indicators
  associated with each switch ... Position 6 of roller 6 is used to test the remaining indicators
  on the system control panel and on the 2150 console".
- Cross-check: the printed knob labels on the colour photo `model65/IBM_System_360_Model_65_console.jpg`
  match the IBM chart. For example, the label for roller 4 starts with PSW and roller 6 ends with
  LAMP TEST.

Each row has 36 lamps split into a left half (18) and a right half (18). The roller turns a
legend for each half separately. Below, "left | right" gives the two halves of each position as
printed in the IBM chart (main headings only; bit numbers in the chart).

| Roller | Pos. | Left half | Right half | Drive |
|---|---|---|---|---|
| 1 | 1 | segmented clock A-D, SEL, INH; RELOCD REQ | MAIN PREFIX; G register 0-7; LCS CHECK SUMMARY (unit 1-4, SAR, MARK, SPF, SDR) | MICRO (clock, G); LCS checks dark |
| | 2 | D register 0-15 | D register 16-23, F register 0-7 | D = instruction address **when stopped** (FC p. 19): ARCH when stopped/waiting, MICRO while running; F: MICRO |
| | 3 | S register 0-15 | S register 16-31 | ST = main storage word after DISPLAY: ARCH after DISPLAY; MICRO while running |
| | 4 | read only storage address register 0-11, ROS previous 0-5 | ADDRESS REGISTER A, ROS previous address register B | MICRO |
| | 5 | storage 1 or 5 address register | storage protect frame 1 or 3 (key out), storage 1 or 5 checks | address: BUS; checks dark |
| | 6 | (blank) | (blank) | - |
| 2 | 1 | H register 0-7; TIME CLOCK STEP; TIME CLOCK OFLO 1-2; MACH CHK | (blank) | MICRO (H); TIME CLOCK STEP/OFLO: interval timer stepping, MICRO (unverified) |
| | 2 | E REG PTY; PA FULL SUM; H REG PTY | MPLR DECODE; PA HALF SUM; ERROR TGR; ROS PTY; SADD HALF/FULL SUM | MICRO / dark |
| | 3 | T register 32-47 | T register 48-63 | T = local store (register) word after DISPLAY LOCAL (FC p. 19): ARCH after DISPLAY |
| | 4 | AB, IC ingates; B LS-T; LS-S; ST, D, Q, G, PSW ingates; D FLT | INGT & EOP; A FIELD SD; E, R INGATES; MISC CONTROL PART 2 / PART 1; FLT B FIELD; FLT C FIELD | MICRO |
| | 5 | storage 2 or 6 address register | storage protect frame 1 or 3 key out; storage 2 or 6 checks | BUS; checks dark |
| | 6 | (blank) | (blank) | - |
| 3 | 1 | STORAGE REQ (IC, D, FLT, SET KEY, INSERT KEY, 3 CYCLE, NO ADV, STOR CHK, STOR DATA CHK); MANUAL CONTROLS (RPT INSN, PULSE MODE, STOP, PASS, BLOCK IRPT, FORCE ADR) | INSN STEP, SINGLE CYCLE, CHK SUMM, INHIB CLOCK, REPEAT TEST, FLT TEST, ROS TEST, SCC, SYNC; FLT CONTROLS (DEFEAT INVLG, NO REV, REV RESTART, CNSL LOG, SOROS, DIAG, DIAG LOAD, TIC, GAP) | MICRO; manual-control lamps echo our own switch positions: ARCH (INSN STEP, SINGLE CYCLE, RPT INSN etc. = the switch states) |
| | 2 | Q register 0-15 | Q register 16-31 | MICRO |
| | 3 | A register 0-15 | A register 16-31 | AB = main storage word after DISPLAY: ARCH after DISPLAY |
| | 4 | LS LAR CONTROL, STOR REQ SET MARK, NA/AD, NEXT ROS BASE ADDRESS | Y BRANCH, X OR Z BRANCH, PREV ADR A, FLT MODE | MICRO |
| | 5 | (blank) | (blank) | - |
| | 6 | (blank) | (blank) | - |
| 4 | 1 | **PSW**: SYSTEM MASK (channel 0-6, EXT), PROTECTION KEY 0-3, ASCII, MACH CHK, WAIT, PROB (PSW bits 0-15) | NO RETRY, IN LSWR; **ILC** (displayed in E bits 0-1 per FC); COND CODE; PROGRAM MASK (FXP OFLO, DEC OFLO, EXP UFLO, LOST SIG); MACH CHK IRPT; SUPV CALL IRPT; PROGRAM IRPT (8 4 2 1); IRPT PRIOR | **ARCH when stopped or waiting** (FC p. 19: "all but two parts of the current PSW are identified on roller 4, position 1"); interrupt-class lamps: MICRO |
| | 2 | Q register 32-47 | Q register 48-63 | MICRO |
| | 3 | B register 32-47 | B register 48-63 | AB after DISPLAY: ARCH after DISPLAY |
| | 4 | A SIDE CTL SERIAL ADDR; B SIDE CTL SERIAL ADDR; PADDL CONTROL; Q GATE ONES PA; RAB | T AB, IC, F -> PB; U ST DA -> PA; V E, Q -> PB; EDIT (RT DIG, S, LEAVE, STEP ABC) | MICRO |
| | 5 | STATUS TRIGGERS A-H, BLOCK; INSTRUCTION FETCH CONTROLS (1-3, EXEC, PS CMPR, IN FETCH, STO BR ADR, INVLD ADR) | IL NOT AVAIL; TC AT LIMIT; CNSL SGL; EXTERNAL INTERRUPT SIGNAL 2-7; CHANNEL INTERRUPT REQUEST 0-6; TIME LOAD; GATE TGR | Status/fetch: MICRO. External interrupt signals and channel interrupt requests: ARCH-able (pending interruption sources; bit order in chart) |
| | 6 | (blank) | (blank) | - |
| 5 | 1 | ROS FIELDS ODD: T (86-90), U (92-95), V (97-99) | (blank) | MICRO |
| | 2 | RSFSP, RMRKP, RSARP, RSARP, LOGCT; CHANNEL SELECT, RDATP, RBYCP, SSDCK; CPU TEST ADDRESS; LFTHF; UNCT CONDT ERSLT; CHAN SEL; ADR SEQUENCE; FLT COUNTER | FLT CHK; ROS TEST SEQ; CHECK COUNTER; PASS, FAIL, INTRM, UDC, CCC, MMSC, BFR | MICRO / CE |
| | 3 | R register 0-15 | E register: OPERATION CODE 0-7, then 8-15 | R: MICRO. E bits 0-7 = op code of the current instruction; ILC in E 0-1 when stopped (FC p. 19): ARCH when stopped (unverified exact bit mapping) |
| | 4 | ST/DT/ONES/IC source select (S00-31, T32-63, D00-23, PA, PB, IC 40-63 ...) | A00-31 ... E08-11 ... Q52-63 gate lines | MICRO |
| | 5 | storage 3 or 7 address register | storage protect frame 2 or 4 key out; storage 3 or 7 checks | BUS; checks dark |
| | 6 | (blank) | (blank) | - |
| 6 | 1 | PADDL 32-47 | PADDL 48-63 | MICRO (parallel adder output) |
| | 2 | CPU MARK 0-7; ST PAR; LS ADDRESS REG 0-4; INHIB LS WRITE, STORE WRITE, TX TGR | B register 64-67; ABC 0-2; PADDL 64-67; LS SIGN; STC 0-2 | MICRO |
| | 3 | INSTRUCTION COUNTER 0-15 | SADDL 0-7; INSTRUCTION COUNTER (continued; chart shows P 16-23) | IC: MICRO while running (it runs ahead of the PSW address because of prefetch: FC p. 18 note "one or two doublewords more"); SADDL: MICRO |
| | 4 | STORAGE CHECKS: FRAME 1-4, ADR/DATA 1-8 | STORAGE PROTECT CHECK FRAME 1-4 | dark |
| | 5 | storage 4 or 8 address register | storage protect frame 2 or 4 key out; storage 4 or 8 checks | BUS; checks dark |
| | 6 | LAMP TEST (FC p. 35) | LAMP TEST | ARCH: all panel lamps on |

Positions where the chart is blank have no legend and their lamps show nothing useful. Draw them
dark.

**Photo legend transcription** (knob labels on the colour photo, checked against the chart). The
photo labels give one short line per position:

| Roller | 1 | 2 | 3 | 4 | 5 | 6 |
|---|---|---|---|---|---|---|
| 1 | FEATURES, D REG, LCS CHECK SUMMARY | D REG, F REG | S REGISTER 0-31 | ROSAR, ROSPAR A & B | STOR 1 OR 5 SUMMARY | STORAGE PROTECT |
| 2 | TIME CLOCK, FEATURES | PROCESSOR CHECKS | T REGISTER 32-63 | ROSDR 0-35 | STOR 2 OR 6 SUMMARY, STORAGE PROTECT | FEATURES |
| 3 | STOR REG, MAN CTRLS, FLT CONTROLS | Q REGISTER 0-31 | A REGISTER 0-31 | ROSDR 36-68 | EMULATOR | EMULATOR |
| 4 | PSW | Q REGISTER 32-63 | B REGISTER 32-63 | ROSDR 69-99, EDIT | STATUS, INSN FETCH, INTERRUPT | (none visible) |
| 5 | FEATURES | MCW & FLT CONTROL | R REG, E REG | GATE CONTROL TGRS | STOR 3 OR 7 SUMMARY | STORAGE PROTECT |
| 6 | PADDL 32-63 | MARK, LAR, B REG, ABC, PADDL, STC | IC, SADDLE | STORAGE CHECKS | STOR 4 OR 8 SUMMARY, STORAGE PROTECT | LAMP TEST |

The photo labels show positions the 1969 chart leaves blank: "FEATURES" (rollers 1/2/5),
"EMULATOR" (roller 3 positions 5-6) and "STORAGE PROTECT". The labels on this machine were
printed for installed features (for example the emulator option), so the panel may be a later
level than the 1969 chart. Where the two disagree, the chart is the documented source and the
photo shows one real machine. The line breaks on the photo labels are partly read by eye: roller
2 has seven printed lines for six positions, so its position numbers 1-2 and 5-6 are unverified.

---

## 7. System/370 models

### 7.1 Model 155 - lamp-and-roller panel (best 370 choice for a lamp panel)

Source: 155 FC GA22-6942-1 pp. 20-25, Figure 6. "Display of the machine registers and triggers is
provided by roller charts and fixed indicators. The roller charts are similar to those used on
System/360 Model 50" (p. 20). No remote operator panel on the 155 (p. 22). Console I/O device on a
reading-board extension.

| Element | Kind | Detail | Drive |
|---|---|---|---|
| Operator section, subpanel D | | section 2.1 plus TOD CLOCK security lever (momentary; normally SECURE; SET CLOCK works only while held in ENABLE SET) | ARCH |
| DATA ROTARIES A-H | 8 rotary, 16 positions | Data entry: 32-bit word, A/B, C/D... pairs give byte parity. Storage address: C-H. Load unit: F, G, H. Disk address (microdiagnostics): A, B. Local storage address: G, H (p. 25) | data, address, load unit: ARCH. Disk, local store: MICRO |
| STORAGE SELECT | rotary, 6 positions | MAIN STORAGE, CPU LOCAL STORAGE, I/O LOCAL STORAGE, I/O BUFFER, STORAGE PROTECT (SP), UCW. Panel store/display is "backup" to the console's alter/display; displayed data appears in the A register (GA22-6942-1 p. 24) | MAIN, SP: ARCH. CPU local storage: the general and floating-point registers live there (64-word CPU local storage, GA22-6942-1 "Local Storage" in the system description; page number not recorded), but no document I could find gives their word addresses: GA22-6942-1, the 155 system guide GC20-1720-0 and the bitsavers 370 `fe/` folder (no 3155 manuals) were checked, plus a web search, 2026-12-02. Without that map this position stays MICRO. I/O local, I/O buffer, UCW: MICRO |
| Alter/display from the console I/O unit | console keyboard function | IBM's documented operator path to registers on the 155: key A (alter) or D (display), then G (general registers 0-F), F (floating 0, 2, 4, 6), C (control registers 0, 2, 8, E, F), P (current PSW) or M (main storage) and an address (GA22-6942-1 p. 35) | ARCH: this is the truthful way to give the 155 register display/alter, in a console window rather than on the lamp panel |
| RATE | rotary, 2 positions | INSTRUCTION STEP, PROCESS | ARCH |
| ADDRESS COMPARE | rotary, 5 positions | ANY, STORE, FETCH, I/O, IAR (instruction address, byte resolution). Bits 29-31 ignored except IAR | ARCH for CPU references; I/O needs channel reporting |
| SAR ADDRESS COMPARE | lever, 2 positions | SYNC (scope pulse), STOP (soft stop at end of instruction; IAR match stops before the instruction) | STOP ARCH, SYNC CE |
| CHECK CONTROL | rotary, 6 positions | PROCESS, DISABLED, CONTINUOUS RETRY, AUTO-RESTART, NO RETRY, HARD STOP | CE/MICRO |
| INTERVAL TIMER | lever | disable stops timer updates, TEST on | ARCH |
| CHANNEL SELECT | 6 interlocked keys | pick channel shown in fixed indicators on subpanel A | channel status: partly ARCH (unverified which fields) |
| ENABLE SYSTEM CLEAR | key | with SYSTEM RESET or LOAD = clear storage and keys | ARCH |
| SET ADDRESS AND DISPLAY, SET IC, STORE, START, STOP, SYSTEM RESET, CHECK RESET, PSW RESTART, RESTART, REGISTER SELECT | keys | p. 24 list | ARCH (REGISTER SELECT content unverified) |
| Fixed rows (Figure 6 OCR): I/O STATS, CHANNEL OUT TAGS / IN TAGS, DATA, MAIN STORAGE ADDRESS, ROS ADDRESS / UCW REAL ADDRESS, CONSOLE FILE ADDRESS, BCU CHECKS, CHAN CHECKS, PSW, SP KEY | many | | MAIN STORAGE ADDRESS: BUS. PSW, SP KEY: ARCH (unverified when they are valid). ROS ADDRESS, tags, checks, console file: MICRO |

### 7.2 Model 145 (unverified detail)

145 Operating Procedures GC38-0015-2 pp. 11-16: two roller switches - DISPLAY ASSEMBLER OUT
(continuous display; position 2 = SDBO, used to show the storage word after store/display) and
A-REGISTER DISPLAY (position 1 = next instruction address after instruction step). Toggle
switches, address compare and storage select are on the same pages. Most display needs the
3145 display console (CRT). Not tabled here.

### 7.3 Models 158, 165, 168 - CRT consoles

The 165 (FC GA22-6935-0 pp. 21-26, Figure 12) keeps the operator section as lamps and keys (panel
A5: SYSTEM, MANUAL, WAIT, TEST, LOAD lamps; POWER ON/OFF, INTERRUPT, LOAD, LOAD UNIT rotaries,
TOD CLOCK lever, INTERVAL TIMER lever, SYSTEM ACTIVITY METER on A1), but store/display goes
through a hex data keyboard, a MANUAL ENTRY SELECT switch, cursor and a CRT that shows the
maintenance registers MCAR (32-bit address), MCDR (64-bit data), MCER (8-bit entry). ADDRESS
COMPARE is a 4-mode rotary (CPU, channel, CPU or channel, instruction counter) plus a stop-on-
compare switch. RATE has PROCESS, INSN STEP, REPEAT INSN STEP, SINGLE CYCLE (from Figure 12 OCR,
unverified).

**Model 158** (GA22-7011-4 pp. 13-18, Figure 5; SR20-4460-2 p. 5.51). The 3158 console is a CRT
display console with keyboard and light pen; the hardware control panel is small:
EMERGENCY PULL, POWER ON (backlit red during power-on, white when done), POWER OFF, TOD CLOCK
(spring-return lever), IMPL pushbutton, LAMP TEST, REMOTE/LOCAL clock switch with indicator,
REMOTE pushbutton/indicator, POWER CHECK lamp, and a security key lock. **No LOAD UNIT dials and
no LOAD key**: the load unit is typed or picked with the light pen, then LOAD and EXECUTE are
picked on the screen (SR20-4460-2 p. 5.51). LEDs on the display bezel: MASTER CHECK, CONSOLE
CHECK, ISC1 / ISC2 IMPL CHECK, four SEQUENCE LIGHTS (diagnostic; two combinations have a stated
meaning). SYSTEM / MANUAL / WAIT / TEST state is shown as text on the CRT frames ("MAN WAIT TEST"
on the configuration frame, p. 16). For RetroCore: the few physical items are ARCH except IMPL
(MICRO) and the check LEDs (dark); everything else belongs in a console-screen window, not a
lamp panel.

**Model 168** (GA22-7010-4 pp. 24-25 and Appendix B pp. 32-37; SR20-4460-2 pp. 3-18 to 3-20).
The 3066 system console is like the 165's: document viewer, storage configuration control
panel, console file, indicator viewer (rows of lamps seen through a viewer; image A3 shows the
first PSW word and bits 32-39), CRT, main control panel, operator's console. Register display:
CRT MODE SELECT to CE, STORAGE SELECT to GEN PUR / MAIN STOR, MANUAL ENTRY SELECT to MCAR or
MCDR, hex data keys, DISPLAY; the instruction address is shown on the CRT as IC. Extra keys:
SET PSW, ADV ADDRESS, TSLT ADR & DISPLAY MAIN (translate a virtual address). ADDRESS
COMPARE/SYNC rotary: IC (logical), CHAN, CPU/CHAN, CPU (REAL), CPU (LOGICAL); CS/MS lever;
stop-on-compare NORM/STOP. There is no separate check-stop lamp: check stop = SYSTEM, MANUAL,
LOAD and WAIT all off with one or more red "gross error" lamps in row A of the indicator viewer
(GA22-7010-4 p. 25). For RetroCore: the operator section and the CRT register view are ARCH
(MCAR/MCDR are just a way to show address and data); the indicator viewer rows other than the
PSW image are MICRO.

For the 158, 165 and 168 a lamp panel is small; the register view belongs in a console window.

---

## 8. What we can drive truthfully - summary

**Always truthful (ARCH):** every control in section 2 (power, interrupt, load, load unit,
wait / manual / system / test / load lamps, system reset, stop, start, rate PROCESS and INSN STEP,
storage select for main storage / registers / PSW / storage key, address and data switches,
store, display, set IC, PSW restart, restart, store status, enable system clear, TOD clock
switch, interval timer switch, instruction-address compare and CPU data-address compare).

**Truthful only with care (BUS):** storage address / storage data lamps. After a STORE or
DISPLAY they hold that manual value: truthful. While running, the real register changed on every
microcode storage cycle; we can show the address of our own last CPU or channel reference, but
the real flicker pattern is not reproducible. Recommended: show the value of the last real
reference and say so in the tool tip.

**Must stay dark or be left out (MICRO / CE):** ROS address and every micro-order field, ROAR
compare / restart, SINGLE CYCLE and SINGLE CYCLE STORAGE INHIBIT, A / B / ALU / L / R / M / T /
ST / AB / D / E data-flow registers while running, local store and auxiliary storage display,
channel interface tag lamps, CPU and channel check lamps, log-out, check control positions
other than PROCESS, reverse data parity, ROS scan, marginal check, IMPL, thermal/CB lamp.

### 8.1 The drawn Model 50 and Model 65: source per section (2026-12-02)

Positions are read off the figures, in figure pixels.

| Panel | Sections | Source |
|---|---|---|
| 50 | whole layout, sections A-N | A22-6898-1 Figure on PDF page 13; A22-6908-0 PDF page 11; photo `model50/IBM_system_360-50_console_-_MfK_Bern.jpg` |
| 50 | G roller legends and lamp places | A22-6908-0 Appendix E, pages 36-41 |
| 50 | L, M, N keys, switches, dials | A22-6898-1 pages 13-18 |
| 65 | whole layout, sections A-G | GA22-6884-3 PDF page 15; photo `model65/IBM360-65-1.corestore.jpg` |
| 65 | E roller legends and lamp places | Y25-0501-2 pages 17-18 |
| 65 | F, G keys, switches, dials | GA22-6884-3 and the photo |

Inferred, not read: the lit lamp colour, the text of the cards beside the rollers, that the PSW lamps
follow while running, a control operation counted as a write type on the Model 50 selector lamps.
The generic panel is no IBM model: it has the controls every model has (section 2).

### 8.2 Lamps that stay dark

| Panel | Lamps | What would be needed |
|---|---|---|
| 50, 65 | ROS, ROAR, micro-order and gate fields; LSAR, J, MD, G1, G2, STATS; clocks | running that model's microcode |
| 50 | L, R, M, H, F registers, byte counters while running | the Model 50 data flow, cycle by cycle |
| 65 | Q, R, F, G, H, MARK, LAR, PADDL, SADDL while running; IC (the prefetch address) | the Model 65 data flow and prefetch |
| 65 | storage 1-8 summary and address rows, key out | the interleave mapping, not in the sources read |
| 50 | common-channel instruction lamps, B and C registers, interface lines (SEL OUT, OP IN ...) | the channel's circuits and bus lines |
| all | check lamps, MASTER CHK, STOR CHK, PROC CHK, thermal, power check | hardware errors, which do not happen here |
| 50, 65 | parity lamps | parity in storage and registers |
| 50 | EXT IRPT REG 18-23 | the bit order (not in the sources) |
| 65 | EXTERNAL INTERRUPT SIGNAL 2-7 | pending bits in the CPU for the external signals |
| 65 | STOP and PULSE manual-control triggers | a description of their meaning |
| 50, 65 | FLT rows, scan mode | the fault locating tests (microcode) |

Channel data moves straight between device and storage, not over the bus, so SAR and SDR do not see it.

**Open questions for later (decisions for Ronny, not taken here):**

1. Where a model shows a value we have (for example the instruction address) **only through an
   internal register lamp row** (Model 30 A/B registers, Model 65 D register), is lighting that
   row with our value allowed, given the real row showed other things at other times? It is true
   when stopped and false while running.
2. Rate positions we cannot honour (SINGLE CYCLE): draw them and refuse (a status message), or
   leave them off the drawing?

---

## 9. Element kinds a generic panel interface must support

From all panels above:

| Kind | Examples | Needs |
|---|---|---|
| Single lamp | WAIT, MANUAL, LOAD, TEST, SYSTEM, CHECK STOP | on/off, colour (white, red, amber - colour per model unverified) |
| Lamp row, N bits | 8+P, 16+2P, 18, 32+4P, 36 (rollers), 64 | bit count, parity bit positions, group marks (hex nibbles, bytes) |
| Roller lamp row | Model 50 (4 rollers x 8 pos, 36 lamps), Model 65 (6 x 6, 36 lamps), 155 | row of lamps + a position selector whose printed legend changes; each position names its source or "dark" |
| Toggle switch, 2 or 3 positions | INT TMR, ADDRESS COMPARE STOP, STORAGE SELECT (65: 3 positions), spring-return (TOD CLOCK) | positions, normal position (for TEST lamp), momentary flag |
| Toggle row | ADDRESS (18/24), DATA (18/32/64) | bit count, hex colour groups, down = 1 / centre = 0 |
| Rotary switch with named positions | RATE, ADDRESS COMPARE, STORAGE SELECT, CHECK CONTROL | list of labelled positions, normal position, angle per position |
| Hex rotary | LOAD UNIT (0-7, 0-F), Model 30 A-J, 155 A-H | 8 or 16 positions |
| Dual concentric rotary | Model 30 switch E | two linked selectors |
| Push key (momentary) | START, STOP, STORE, DISPLAY, SET IC, SYSTEM RESET, LOAD, INTERRUPT | press event, "effective only when stopped" rule |
| Key with lamp | POWER ON (backlit white/red/dark), STOP (370 "pushbutton, backlighted") | key + lamp state |
| Interlocked key set | 155 CHANNEL SELECT (6 keys, one down at a time) | radio group |
| Key switch (lock) | meter key switch (customer / CE), PREFIX SELECT | positions |
| Pull switch | EMERGENCY PULL | latching, one-way from the UI |
| Hour meter | usage meter, CE meter | running time |
| Analog meter | 165 system activity meter, Model 50 voltmeter | value 0-100 % (activity: ARCH-able as CPU busy ratio, unverified definition) |
| Lamp test | Model 30 LAMP TEST key | all lamps on, a little dimmer (A24-3373-2 p. 13) |

Each element should carry: id, label text as printed, kind, position on the panel (from a
photo or drawing), and a source (which emulator value drives it, or "dark").

---

## 10. Update rate

Real lamps were driven straight by latches, so they showed the live value. A lamp bit that
changes faster than the eye can follow looked dim or half-lit (Shirriff's photos show this;
I have not found an IBM statement on it). The human eye fuses flicker above roughly 50-60 Hz.
Suggestion (not measured): sample the panel state 30-60 times a second in the UI thread; for
fast-changing rows (storage address, data), keep a per-bit "on" fraction since the last frame
and set lamp brightness to that fraction. This gives the real "glow" of busy bits without
inventing values. Lamps for slow states (WAIT, MANUAL, LOAD) can be updated on change.

---

## 11. Pictures for drawing the panels

| Panel | Picture | Licence |
|---|---|---|
| Model 30 | A24-3373-2 Figure 2 (whole panel), Figure 3 (dial), Figure 4 (indicator layout) | IBM 1965 publication; reproduced on bitsavers; copyright status not checked (unverified) |
| Model 30 | Computer History Museum catalogue; Glenn's Computer Museum (glennsmuseum.com/items/ibm_s360_mod30_console); Shirriff 2019 post | not stated (unverified) |
| Model 40 | A22-6881-2 Figure 3 | as above (unverified) |
| Model 50 | A22-6898-1 Figures 3-8 (sections) | as above (unverified) |
| Model 50 | Wikimedia Commons photo by "Sandstein" (control panel) | CC BY-SA 3.0 (Commons metadata, checked 2026-12-02) |
| Model 65 | GA22-6884-3 Figure 5 | as above (unverified) |
| Model 65 | Wikimedia Commons "IBM360-65-1.corestore.jpg", photo Mike Ross, corestore.org | CC BY-SA 3.0 (Commons metadata, checked 2026-12-02) |
| Model 91 | Wikimedia Commons "360-91-panel.jpg" | not checked |
| Model 155 | GA22-6942-1 Figure 6 | as above (unverified) |
| Model 165 | GA22-6935-0 Figures 11-12 | as above (unverified) |
| Models 30 and 50 | images in the reference implementation (`doc/Model30_front_panel.png`, `doc/Model50_front_panel.png`) | MIT (that project). They are a reconstruction, not a photo; do not use them as layout truth |

### 11.1 Images collected (checked by eye, 2026-12-02)

All saved under `%USERPROFILE%\OneDrive\Documents\RetroCore\Machines\S370\Downloads\panel-images\<model>\`,
each with a `<file>.SOURCE.txt` beside it (document + PDF page, or Commons page URL, author,
licence). "Ship?" means: may the file itself go into the RetroCore repository or installer.
IBM manual scans: copyright IBM, no licence given, so **no**; use them only as reference for
positions and labels. Creative Commons files: **yes, with conditions** (BY = name the author and
licence; SA = a changed version, such as a traced panel drawing based on the photo, must carry
the same licence). CC0 and public domain: **yes**.

**Common operator section**

| File | Shows | Source | Licence | Ship? |
|---|---|---|---|---|
| `common/IBM_System_360_operator_controls.png` | Clean colour drawing of the operator control section: POWER ON (grey), POWER OFF (red), three LOAD UNIT dials (0-7, 0-F, 0-F), INTERRUPT (red), SYSTEM / MANUAL / WAIT / TEST / LOAD lamps (TEST amber, others white), LOAD (green) | Wikimedia Commons, user John Sauter | Public domain | Yes |

**Model 30**

| File | Shows | Source | Licence | Ship? |
|---|---|---|---|---|
| `model30/A24-3373-2_M_pdfpage7.png` | Figure 2, whole 2030 panel drawing (printed sideways) | A24-3373-2, PDF page 7 | IBM, no licence | No |
| `model30/A24-3373-2_M_pdfpage9.png` | Figure 3, display-storage selection dial (switch E) | A24-3373-2, PDF page 9 | IBM | No |
| `model30/A24-3373-2_M_pdfpage14.png` | Figure 4 part 1, ROS / channel lamp rows with bit labels | A24-3373-2, PDF page 14 | IBM | No |
| `model30/A24-3373-2_M_pdfpage15.png` | Figure 4 part 2, channel 2, MPX tags, MSAR, MSDR, ALU, A/B registers, CPU status and checks | A24-3373-2, PDF page 15 | IBM | No |
| `model30/IBM_System_360-30_front_panel.agr.jpg` | Colour photo, whole front panel, straight on | Commons, ArnoldReinhold | CC BY-SA 4.0 | Yes, with attribution + share-alike |
| `model30/IBM_S_360_Model_30_Operator_Panel_24493686278_.jpg` | Colour photo, panel in a museum room, at an angle | Commons (from Flickr) | CC0 | Yes |

**Model 40**

| File | Shows | Source | Licence | Ship? |
|---|---|---|---|---|
| `model40/A22-6881-2_3_pdfpage12.png` | Figure 3, panel photo with section letters | A22-6881-2, PDF page 12 | IBM | No |
| `model40/IBM_360_model_40_control_panel.jpg` | Colour photo, whole panel, straight on (Commons also has close-ups of each area by the same author) | Commons, Bubba73 | CC BY-SA 4.0 | Yes, with conditions |

**Model 50**

| File | Shows | Source | Licence | Ship? |
|---|---|---|---|---|
| `model50/A22-6898-1_3_pdfpage13.png` | Figure 3, whole panel photo with section letters | A22-6898-1, PDF page 13 | IBM | No |
| `model50/A22-6898-1_3_pdfpage14.png` | Figure 4, section N (operator section) | PDF page 14 | IBM | No |
| `model50/A22-6898-1_3_pdfpage15.png` | Figures 5-7, sections M, B, F | PDF page 15 | IBM | No |
| `model50/A22-6898-1_3_pdfpage16.png` | Figure 8, section L (address / data switches) | PDF page 16 | IBM | No |
| `model50/A22-6908-0_pdfpage11.png` | Figure 6, section K: the four roller-select legends (common channel, selector channel, CPU 1, CPU 2) | A22-6908-0, PDF page 11 | IBM | No |
| `model50/IBM_system_360-50_console_-_MfK_Bern.jpg` | Colour photo, panel with 1052 console, Museum fuer Kommunikation Bern | Commons, Sandstein | CC BY-SA 3.0 | Yes, with conditions |

**Model 65**

| File | Shows | Source | Licence | Ship? |
|---|---|---|---|---|
| `model65/GA22-6884-3_pdfpage15.png` | Figure 5, line drawing of whole panel, sections A-G, roller rows | GA22-6884-3, PDF page 15 | IBM | No |
| `model65/Y25-0501-2_pdfpage18.png` | "2065 Indicators - Roller 1, 2, 3": full legend of every roller position | Y25-0501-2, PDF page 18 (printed p. 17) | IBM | No |
| `model65/Y25-0501-2_pdfpage19.png` | "2065 Indicators - Roller 4, 5, 6" | Y25-0501-2, PDF page 19 (printed p. 18) | IBM | No |
| `model65/IBM360-65-1.corestore.jpg` | Colour photo, whole panel straight on | Commons, Michael J. Ross | CC BY-SA 3.0 | Yes, with conditions |
| `model65/IBM_System_360_Model_65_console.jpg` | Colour photo, panel at an angle | Commons, Living Computers: Museum+Labs | CC BY-SA 4.0 | Yes, with conditions |

**Other models**

| File | Shows | Source | Licence | Ship? |
|---|---|---|---|---|
| `model91/CHM_Artifacts_IBM_System_360_control_panel_model_91_2375800585_.jpg` | Close-up of three hex dials only (useful for dial look) | Commons (Flickr, CHM artefact) | CC BY 2.0 | Yes, with attribution |
| `model145/Panel_370-145.png` | 370/145 panel, black with coloured keys; it looks like a computer rendering, not a photo | Commons, Oliver.obi | CC BY-SA 3.0 | Yes, with conditions; do not use as layout truth |
| `model155/GA22-6942-1_pdfpage21.png` | Figure 6, Model 155 panel photo | GA22-6942-1, PDF page 21 | IBM | No |
| `model165/GA22-6935-0_pdfpage23.png` | Figure 11, 165 console desk photo | GA22-6935-0, PDF page 23 | IBM | No |
| `model165/GA22-6935-0_pdfpage26.png` | Figure 12, 165 main control panel drawing | GA22-6935-0, PDF page 26 | IBM | No |

Not downloaded: the reference implementation's panel PNGs (a reconstruction, not a photo), Shirriff's
blog photos (no licence stated on the page), Computer History Museum catalogue images (rights not
checked).

### 11.2 Colours (from the colour photos above, checked by eye 2026-12-02)

No IBM document read so far states the panel colours; everything here is from photos, so the
exact shades are not known.

- Panel face: light warm grey; the operator section and key areas a slightly different grey
  box; white printed lines and labels; lamp-row legend strips white with black text (Model 30,
  40, 65 photos).
- Lamps: small round lamps. On the Model 30 operator section they look dark grey when off; on
  the Model 65 roller rows they are clear / white domed lenses (close look at
  `model65/IBM_System_360_Model_65_console.jpg`), and the separate STOR CHK lamp has a red lens.
  In the public-domain drawing the operator lamps are white and TEST is amber
  (`common/IBM_System_360_operator_controls.png`). **Lit colour: not confirmed.** A search on
  2026-12-02 (Commons, righto.com consoles post, classiccmp, general web) found no photo of a
  powered 360 or 370 panel with lamps lit. Every museum photo checked shows the lamps off, and
  Shirriff's consoles post does not state a lamp colour. Clear lenses over incandescent bulbs
  would give a warm white, but that is an inference, not a measurement. Leave it as an open
  item.
- The Model 65 photo `model65/IBM_System_360_Model_65_console.jpg` also shows the printed
  legend strips beside the six roller knobs; they are transcribed in section 6.
- Keys (square, backlit plastic caps): most intervention keys blue-green (teal); START green;
  STOP red; INTERRUPT red; POWER OFF red; POWER ON grey (lit white when on, per PoO); LOAD
  teal/green; spare positions cream/white blanks (Model 30 and Model 65 photos).
- Rotary switches: black knob in a clear/silver numbered dial (load unit, data rotaries).
- Toggle switches: chrome bat levers (Model 40, 50, 65).
- System/370 Model 145: black panel (Commons rendering, not a photo; unverified against a real
  photo). 370 POWER ON lens red during power-up and on power fault, white when complete (370 PoO
  p. 246).
