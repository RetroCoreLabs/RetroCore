# IBM PC/XT (5160) machine - plan

Status (2026-11-20): partly built in `Machines.PCXT` (package `RetroCore.Machines.PCXT`, id
`pcxt`) rather than as a new `PcXt5160Machine`: the BIOS choice (option `bios`: IBM 05/09/86 by
default, IBM 01/10/86, IBM 11/08/82, GLaBIOS, Turbo XT; each starts to cassette BASIC or its
banner in `XtBiosChoiceTests`), the `cga` and `mda` cards (`RetroCore.Devices.Isa`), the
parallel card in the default cards, and the NE1000. Not built yet: the board chips as cards or
in a shared base (step 2 below), the IBM Fixed Disk Adapter (step 7), the 8088 bus cost (step 1).
The text below is the plan as written on 2026-11-18. It answers `Nuget/TODO.md`
item 9 ("XT machine onto 8-bit ISA slots with the same cards ... with the NE1000 network card")
and phase 6 of `docs/architecture/isa-plugin-cards-design.md`.

Every fact below is marked **Verified** (read in a named document, a ROM file or the code, on
2026-11-18) or **Not verified**. Nothing unmarked is meant as a fact.

---

## 1. What exists today (read in the code, 2026-11-18)

### 1.1 The XT-like machine already in the tree: `Machines.PCXT`

`src/Machines/IbmPc/RetroCore.Machines.PCXT/src/PcXtMachine.cs` (1,916 lines),
id `pcxt`, folder `PCXT`. Verified:

- CPU: `new Cpu8086(bus)` with the default level, which is the **8086** (16-bit bus), not the
  8088. The class says 4.77 MHz.
- Chips: one 8259 at 20h, 8253 at 40h, 8255 PPI at 60h-63h, 8237A at 00h-0Fh plus page latches,
  `IbmPcVideoCard` twice (MDA and CGA, picked by the `video` option and the DIP switch bits),
  uPD765 at 3F0h, POST port at 80h, PC speaker. All built into the machine; **no ISA slots**.
- XT keyboard: machine-local code (scan code in 8255 port A, armed again after the read).
- Hard disk: an XT-IDE register file (`XtIdeAdapter`, 300h, IRQ 5) with two ways to run INT 13h:
  `hdd-bios=rom` (the real XTIDE Universal BIOS option ROM) and `hdd-bios=hle` (the default),
  where `PcXtHardDiskBios.cs` answers INT 13h in C# and a made-up 512-byte option ROM at
  D0000h moves INT 19h. **The `hle` path is a C# stand-in for guest code and breaks global rule
  #0c.** Its `TODO.md` also records that the hard disk boot does not reach DOS on either path.
- No NMI mask register at A0h (searched the machine file for `0xA0`/`NMI`: only the video RAM
  range and a comment match).
- No `IIoBusTiming`: I/O ports cost what the CPU's own tables say, not the XT's 5-clock I/O cycle.
- BIOS: user-supplied GLaBIOS 0.4.1 (GPL v3) or Turbo XT BIOS 3.1; no IBM BIOS is wired.
- Boots PC-DOS 3.30 from floppy to the prompt (its `TODO.md` status fence, tests named there).

### 1.2 The CPU: `RetroCore.CPU.Intelx86`

Verified in `src/CpuLevel.cs` and `src/CycleTiming/CycleTables.cs`:

- `CpuLevel.Intel8088` exists. It shares the 8086 instruction set and the 8086 cycle table.
- The 8088's narrow bus is modelled only as a per-instruction fetch charge
  (`PrefetchBaseFor` = 4, `PrefetchPerByteFor` = 4 clocks per code byte). The code itself calls
  these "INITIAL ESTIMATE" and "an APPROXIMATION, not a BIU".
- **Not modelled:** the 4-byte prefetch queue, and the extra 4-clock bus cycle that every 16-bit
  data read or write costs on an 8088 (a word becomes two byte cycles). The comment in
  `CycleTables.cs` says this is "modelled separately"; I found no code that does it (searched
  `MemoryAccess.cs` and `Cpu8086.cs` for bus width / word split). So 8088 timing is an estimate
  today. Instruction results are checked against the SingleStepTests 8088 corpus (named in
  `Cpu8086.cs`).

### 1.3 The PC/AT package: `Machines.PCAT`

Verified in `src/`:

- (As found before 2026-11-18; the card-list part and the printers have since moved to
  `RetroCore.Machines.PcFamily`, see section 8.) `PcAtMachineBase` (3,558 lines) +
  `PcAtMachineBase.IsaCards.cs` (1,418) + `PcAtMachineBase.Printers.cs` (153). It implements `IIsaBoard` (what a board gives a slot:
  memory, option ROMs, IRQ lines, DMA, clocks, sound) and `IIsaCardMachine` (the card list,
  defaults, old settings, problems). `IIsaBoard.SetIrqLine` turns line 2 into IRQ 9 (AT only).
- AT-only parts in that base: second 8259 at A0h, second 8237 at C0h, MC146818 clock, 8042
  keyboard controller, `IbmVgaCard`, the AT disk cards, `PcAtIoBusTiming` (abstract, 8-bit and
  16-bit cycles) with `IbmAtIoBusTiming` and `Cs4031IoBusTiming`.
- ISA cards and their width (from each class's `[IsaCard]`):

| Card class | Id | Width | Fits an XT slot as it is? |
|---|---|---|---|
| `PcSerialCard` | `serial` | 8 | yes |
| `AstFourPortCard` | `fourport` | 8 | yes |
| `ParallelPrinterAdapterCard` | `parallel` | 8 | yes |
| `AdLibCard` | `adlib` | 8 | yes |
| `GameControlAdapterCard` | `game` | 8 | yes |
| `VgaDisplayAdapterCard` | `vga` | 8 | slot fits; whether our VGA BIOS runs on an 8088 is **not verified** |
| `Ne2000Card` | `ne2000` | 16 | no - the NE1000 is the XT's network card |
| `AtFixedDiskDisketteCard` | `atdisk` | 16 | no |
| `SecondIdeChannelCard` | `ide2` | 16 | no |

- `RetroCore.Buses.Isa`: `IsaBus(IIsaBoard, IsaSlotWidth[])` already refuses a 16-bit card in an
  8-bit slot (`IsaBus.cs` line 271). `IsaSlotWidth.Bits8` documents IRQ 2-7 and DMA 1-3.

---

## 2. The real IBM 5160 (from the Technical Reference)

Source: *IBM Personal Computer XT Technical Reference*, revised edition April 1984 (6361459),
and the April 1983 edition (1502237), both from bitsavers, text layer read with `pdftotext`.
Verified unless marked.

- **CPU and bus:** 8088 at 4.77 MHz; memory bus cycle 4 clocks (840 ns); "I/O cycles take five
  210-ns clocks" (1984 ed., System Board section, the paragraph starting "At the 4.77-MHz clock rate").
  A card can stretch a cycle with I/O CH RDY by whole clocks.
- **Slots:** eight, J1-J8, all 8-bit. J8 is special: a card there must drive "card selected"
  (meant for the expansion unit receiver card). IRQ 2-7 and DRQ 1-3 on the slots; DACK0 is the
  memory refresh.
- **I/O map (1984 ed., p. 1-22):** 000-00F DMA 8237A-5; 020-021 8259A; 040-043 8253-5;
  060-063 8255A-5; 080-083 DMA page registers; 0A0 NMI mask (write 80h = enable NMI, 00h =
  disable; NMI is masked at power-on); 200-20F game; 210-217 expansion unit; 2F8-2FF COM2;
  300-31F prototype card; **320-32F fixed disk**; 378-37F printer; 3B0-3BF monochrome display /
  printer; 3D0-3DF colour/graphics; 3F0-3F7 diskette; 3F8-3FF COM1.
- **8255 bit map (1984 ed., p. 1-26):** port A (60h) = keyboard scan code, or the switch bits;
  port B (61h): bit 0 timer 2 gate, 1 speaker data, 3 read high / low switches, 4 RAM parity
  check enable (0 = on), 5 I/O channel check enable (0 = on), 6 hold keyboard clock low, 7 clear
  keyboard; port C (62h): low nibble = switches 1-4 or 5-8 (picked by port B bit 3), bit 5 timer
  channel 2 out, bit 6 I/O channel check, bit 7 RAM parity check. Mode word 99h.
- **DIP switches (same page):** SW1 loop on POST, SW2 coprocessor fitted, SW3-4 planar memory
  (64/128/192/256 KB), SW5-6 display at power-up (reserved / colour 40x25 / colour 80x25 /
  monochrome), SW7-8 number of 5.25-inch drives (1-4). "PA bit = 0 implies switch ON."
- **Interrupts (1983 ed., "8088 Hardware Interrupt Listing", p. 1-9):** NMI parity; 0 timer;
  1 keyboard; 2 reserved; 3 COM2; 4 COM1; 5 fixed disk; 6 diskette; 7 printer.
- **IBM Fixed Disk Adapter (1983 ed., Storage Devices):** status + data registers, DMA request 3,
  IRQ 5, its own ROM ("the device level control ... is contained on a ROM module on the
  adapter"); the 1983 edition's Appendix A has the listing of that ROM as well as the system BIOS.
- **System BIOS listing:** 1984 edition, section 5, "System BIOS Listing", p. 5-23.

---

## 3. Downloads (2026-11-18)

Nothing downloaded was run. Every file sits in its own folder.

### 3.1 Manuals - `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCXT\Manuals`

| File | Pages | SHA-256 | From |
|---|---|---|---|
| `6361459_PC_XT_Technical_Reference_Apr84\6361459_PC_XT_Technical_Reference_Apr84.pdf` | 307 | `4fe77810232abe07078097d2ced181705ae05ec88744d9cf01bcdf02afae34c4` | bitsavers.org `/pdf/ibm/pc/xt/` |
| `1502237_PC_XT_Technical_Reference_Apr83\1502237_PC_XT_Technical_Reference_Apr83.pdf` | 628 | `78a2044c65dfba81ca6b3032dfc496bed0a64c29cb2a95e6813e5bb23c39aee1` | bitsavers.org `/pdf/ibm/pc/xt/` |

The 1983 edition has the options and adapters part (Fixed Disk Adapter, diskette adapter,
display adapters) and Appendix A with the ROM listings.

### 3.2 ROMs - `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCXT\ROMs`

All from minuszerodegrees.net (`/bios/BIOS_5160_*.zip`, `/rom/bin/`). The zip files were
unpacked and deleted. The date and model byte were read from each image's last 16 bytes
(`JMP F000:E05B`, then the date, then the model byte).

| Folder \ file | Size | Date in ROM | Chip | SHA-256 |
|---|---|---|---|---|
| `BIOS_5160_08NOV82\BIOS_5160_08NOV82_U18_1501512.BIN` | 32 KB | 11/08/82, model FE | U18 (F8000-FFFFF) | `545aeea288235c36be53f23422efb32e9230dadce4b19d4b21682b36c3e86fb2` |
| `BIOS_5160_08NOV82\BIOS_5160_08NOV82_U19_5000027.BIN` | 8 KB | - | U19 (cassette BASIC part) | `9f5716f27665516f1fa98b8aa8dfbf49d8f7441ec3ef1be0c736826e247bc1ae` |
| `BIOS_5160_08NOV82\BIOS_5160_08NOV82_U19_5000027_27256.BIN` | 32 KB | - | same, repeated 4 times | `1904ef4c9faa845711bf7f4c6417a2391b109cd6082d91659fdfd4ba76c6e8e9` |
| `BIOS_5160_10JAN86\BIOS_5160_10JAN86_U18_62X0851_27256_F800.BIN` | 32 KB | 01/10/86, model FB | U18 | `d55c92a5af0e3b5fa5f726dfdeafc405915b35302e3db66bb68afdfcf3d9a7f0` |
| `BIOS_5160_10JAN86\BIOS_5160_10JAN86_U19_62X0854_27256_F000.BIN` | 32 KB | - | U19 (F0000-F7FFF) | `305308f86f9d5c8f17fc12118f5bca720ec254f1a9107aa610832a5375db0b89` |
| `BIOS_5160_09MAY86\BIOS_5160_09MAY86_U18_59X7268_62X0890_27256_F800.BIN` | 32 KB | 05/09/86, model FB | U18 | `f96a33e42173a87336a96ea97fad2df0e8b55bc7962f84be1d5a3d85b2690799` |
| `BIOS_5160_09MAY86\BIOS_5160_09MAY86_U19_62X0819_68X4370_27256_F000.BIN` | 32 KB | - | U19 | `db7105778118441bd39bb5554335b4b90a87fefe1ef1171afc370822e271ae91` |
| `IBM_XEBEC_fixed_disk\IBM_XEBEC_5000059_1982.BIN` | 8 KB | "5000059 (C)COPYRIGHT IBM 1982", 08/16/82; header 55 AA 10 (8 KB) | Fixed Disk Adapter ROM | `63119ba238f27a602ef893f447fae96e138d3e59803a298ee678b7b4fbdfe2db` |
| `IBM_XEBEC_fixed_disk\IBM_XEBEC_6359121_1982.BIN` | 8 KB | byte-identical to 5000059 (same SHA-256) | same | same as above |
| `IBM_XEBEC_fixed_disk\IBM_XEBEC_62X0822_1985.BIN` | 8 KB | "59X7291 ... 1982, 1985. 10/28/85"; header 55 AA 08 (says 4 KB) | later Fixed Disk Adapter ROM | `5d7b9a96ea13dc42607bcd92a0c9adc3f1bcf1aa5b4bd48dcd3494cc12ecf92d` |
| `IBM_MDA_CGA_charrom\IBM_5788005_AM9264_1981_CGA_MDA_CARD.BIN` | 8 KB | MDA/CGA character ROM 5788005 | display adapters | `37527f661580e5a09710051cec67422abfadf31c61b841537a91e7f27be19304` |

The minuszerodegrees README for each BIOS states the 8-bit checksums (11/08/82: 00 + 00;
01/10/86: 00 + 00; 05/09/86: 19 + E7 = 00) and the four revisions (08/16/82, 11/08/82,
01/10/86, 05/09/86). The 08/16/82 image was not downloaded: the same site says it may never have
been released. Licence: IBM copyright; like the other machines' ROMs these are user-supplied and
never committed. Not verified: whether these dumps match every chip IBM shipped under each part
number (one dump each).

Not found yet: the ROM of the later 8-bit "IBM 20 MB Fixed Disk Adapter" (WD), the XT keyboard's
8048 ROM (the XT keyboard is modelled from its serial protocol today, not its MCU).

---

## 4. What becomes shared with the PC/AT (no copies)

Rule: one class per thing. These are the moves; names are proposals for Ronny to accept.

1. **`PcMachineBase`** (new abstract, in `Machines.PCAT`), taken out of `PcAtMachineBase`
   (built 2026-11-18 as `PcFamilyMachineBase` in its own package `RetroCore.Machines.PcFamily`,
   with the slots, card list, serial lines, printers and NE2000 addresses; the chips listed
   below - floppy storage slots, master 8259, 8253, first 8237, POST port, speaker, mixer - are
   still in `PcAtMachineBase` and move when the XT is built):
   - the whole `IIsaBoard` implementation except `SetIrqLine` (which differs: AT turns line 2
     into IRQ 9, XT drives master input 2 directly) - that becomes one abstract method;
   - the whole `IIsaCardMachine` part (`PcAtMachineBase.IsaCards.cs`), with the default card
     list, the slot widths and the "old settings" table given by the subclass;
   - `PcAtMachineBase.Printers.cs`, the serial lines / console host, the NE2000/NE1000 station
     address store, the floppy storage slots, the master 8259, 8253, first 8237 + page latches,
     POST port, PC speaker and sound mixer;
   - `PcAtMachineBase` keeps only AT parts: slave 8259, second 8237, MC146818, 8042, A20,
     shadow / chipset hooks.
2. **`PcAtIoBusTiming` renamed `PcIoBusTiming`**, plus a new **`IbmXtIoBusTiming`** (8-bit only,
   5-clock I/O cycle, 4-clock memory cycle; Technical Reference, System Board section).
3. **The XT keyboard interface and 8255 DIP-switch logic** move out of `PcXtMachine`
   into one class (`XtKeyboardPpi`, proposal) used by both the 5160 and PC/XT, so the
   keyboard code is not copied.
4. **`IbmPcVideoCard` (Chips.Ibm)** stays the chip; two new card classes wrap it: `MdaCard`
   (`mda`, 3B0h-3BFh, B0000h, also the printer port at 3BCh - **not verified** whether our chip
   has it) and `CgaCard` (`cga`, 3D0h-3DFh, B8000h). Both 8-bit; the AT can take them too.
5. **The diskette half of `AtFixedDiskDisketteCard`**: the uPD765 + DOR + DMA 2 + IRQ 6 wiring
   becomes one shared piece used by the AT card and a new 8-bit **`IbmDisketteAdapterCard`**
   (`floppy`, 3F0h-3F7h without the AT's 3F7h data-rate register - **not verified** what reads at
   3F7h on the XT adapter; to be read in the 1983 edition).
6. **`XtIdeAdapter`** moves from PC/XT into a card class `XtIdeCard` (`xtide`, 8-bit,
   300h, IRQ 5, option ROM through `IsaCardRom`), usable by both XT machines.
7. **NE1000** - built 2026-11-19: `NovellEthernetCard` holds the NE2000's code, and
   `Ne2000Card` and `Ne1000Card` (`ne1000`, 8-bit, 8 KB RAM) are its two boards. Proven in the
   AT's 8-bit slot 7 with the Crynwr packet driver, and on the PC/XT (machine pcxt) since 2026-11-19: that machine now has the shared slots (`PcFamilyMachineBase`,
   eight 8-bit slots), its default card list puts the NE1000 in slot 1 at 320h on IRQ 3, and
   PC-DOS 3.30 with Crynwr `NE1000.COM` and mTCP's ping gets three replies (`XtNe1000Tests`).

Not shared (XT-only, new): NMI mask latch at A0h, 4-bit DMA page latches at 80h-83h with the
XT's channel order, the 8-bit slot widths, the IBM Fixed Disk Adapter.

---

## 5. Steps, each with its tests

Each step ends with targeted tests run by name; the long boot tests are `[Explicit]` (house
rule). "POST anchor" = a fact read from the screen or a known BIOS address, never a sleep.

1. **8088 bus cost in the CPU.** Charge the extra bus cycle for each 16-bit data access when the
   level is `Intel8088`, from Intel's 8088 data sheet (to be found and cited). Tests: unit tests
   on `MOV AX,[BX]` vs `MOV AL,[BX]` cycle counts against the data sheet; the SingleStepTests 8088
   corpus stays green. The prefetch queue stays an estimate and gets a `BUGS.md` row naming it.
2. **`PcMachineBase` taken out of `PcAtMachineBase`** (section 4, items 1-2). No behaviour change.
   Tests: the existing PC/AT tests named in `Machines.PCAT/TODO.md` for POST, DOS, MINIX, the card
   list and the NE2000 ping, run before and after; all must give the same result.
3. **`PcXt5160Machine`** (id `pcxt`, folder `PCXT`), 8088 at 4.77 MHz, eight 8-bit slots,
   8255 + DIP switches + XT keyboard (item 3), NMI mask at A0h, `IbmXtIoBusTiming`, ROM slots
   `u18` and `u19` (32 KB each, SHA-256 from section 3 so the right chip is named). No cards
   except an `mda` card. Tests: the BIOS reaches its POST code at `F000:E05B` after reset; the
   8253/8237/8259 checks pass (POST port codes in order, read from the BIOS listing); POST anchor
   = the memory count written to the MDA screen, then the "no boot device" message, which on an
   IBM XT with no disk drops into cassette BASIC (the BASIC sign-on text on screen). With SW1 set,
   the BIOS loops on POST (switch test).
4. **`cga` card** and the display DIP switches. Test: SW5-6 = colour 80x25 gives the POST screen
   in CGA memory at B8000h.
5. **`floppy` card** (item 5). Tests: PC-DOS 3.30 (`pcdos330.img`, already in the PCXT
   media folder) boots to `A>` on the 11/08/82 and 05/09/86 BIOS; `DIR` lists the disk; 720 KB
   only on the 1986 BIOS (minuszerodegrees: 11/08/82 supports 360 KB only).
6. **`serial`, `parallel`, `game`, `adlib`, `fourport` cards in XT slots.** Tests: BIOS data area
   at 40:00 lists the COM and LPT ports the cards set; IRQ 3/4/7 reach the single 8259.
7. **IBM Fixed Disk Adapter** (`xtdisk`, 320h-323h, IRQ 5, DMA 3, ROM at C8000h). Build the
   controller from the 1983 Technical Reference (status/data register, command blocks) and run
   the real IBM ROM - no INT 13h in C#. Tests: the ROM's own POST message; `FDISK` and `FORMAT C:/S`
   on a 10 MB image (live boot, per the interactive-install rule); DOS boots from `C:` with no
   floppy.
8. **`xtide` card** (item 6) with the real XTIDE Universal BIOS. Test: DOS boots from the IDE disk.
   Then decide whether PC/XT's `hle` path is deleted (it is a C# island; see D3).
9. **NE1000** (item 7). Tests: the ISA design section 5b list - Crynwr `NE1000.COM` packet driver
   pings the test gateway; ELKS 0.9.2 `ne0` pings.
10. **Default card list, .ini line and help line** (house rule: option in .ini and help, same
    commit), registration in `retrocore-cli` and both hosts, `PORT-STATUS.md` sync.

---

## 6. Known vs not verified

Known (read 2026-11-18): the I/O map, IRQ use, 8255 bits, DIP switches, bus cycle lengths, slot
count, the four BIOS dates and the ROM bytes listed in section 3, the code facts in section 1.

Not verified:

- That our `Cpu8086` at `Intel8088` passes the IBM POST (it has only been run under GLaBIOS).
- The 8088 cycle cost per 16-bit access in Intel's own data sheet (not yet read).
- The XT diskette adapter's port 3F7h behaviour.
- The Fixed Disk Adapter's register details and drive table - the 1983 edition has them, not yet
  read past the first page of the chapter.
- Which jumper settings the Fixed Disk Adapter ROM 62X0822 expects (its header says 4 KB in an
  8 KB file).
- Whether the VGA card's BIOS runs on an 8088.
- That the MDA chip has the parallel port at 3BCh.
- NE1000 I/O and IRQ jumper choices (already "NOT VERIFIED" in the ISA design, section 5b).

---

## 7. Decisions for Ronny

**D1. One machine or two?** Today there is "Generic 8086", a PC/XT-like machine that runs a free
BIOS (GLaBIOS) with an 8086 CPU.
- (Recommended) Build a new IBM PC/XT machine that runs IBM's own BIOS on an 8088 with eight
  8-bit slots, and keep Generic 8086 as the "free BIOS" machine, moved onto the same slots and
  cards. Cost: two machines to keep green.
- Turn Generic 8086 itself into the IBM PC/XT. Cost: GLaBIOS users lose the 8086 speed, old
  saved settings and tests must move.

**D2. Where does the XT machine live?**
- (Recommended) In the PC/AT package (`Machines.PCAT`), beside the AT models, with its own ROM
  folder `PCXT`. The cards are already there, so nothing is copied and no new package is needed.
- A new package for the XT, with the cards moved out of the PC/AT package into a shared card
  package. Cost: a larger move of working code before the XT does anything.

**D3. The hard disk on the XT.** Today Generic 8086 can answer the guest's disk calls in C#
instead of running a disk ROM (the default `hle` setting). That is the kind of stand-in the global
rules forbid.
- (Recommended) The new XT only runs real disk ROMs: IBM's Fixed Disk Adapter ROM and the XTIDE
  Universal BIOS. Generic 8086's `hle` path gets a `BUGS.md` row now and is removed once the
  XTIDE ROM path boots DOS.
- Keep `hle` as an option on Generic 8086 only. Cost: a known stand-in stays in the tree.

**D4. The NE1000's default address.** `Nuget/TODO.md` item 9 says 320h, to stay clear of the
XT-IDE card at 300h. The IBM Fixed Disk Adapter uses 320h-32Fh (Technical Reference I/O map), so
an XT with IBM's disk card and the NE1000 at 320h would clash.
- (Recommended) Default 340h, IRQ 3, when the default card set has the IBM disk card; 320h only
  when it has the XT-IDE card. Cost: the default depends on the disk card.
- Keep 320h always and let the clash warning show. Cost: a new XT with the IBM disk card shows
  a warning out of the box.

**D5. Which BIOS is the default?**
- (Recommended) 05/09/86 (the last IBM release, 720 KB support). Tests also run on 11/08/82.
- 11/08/82 (the classic XT, 360 KB only, cassette BASIC in ROM).

**D6. Default cards** (same style as the PC/AT list). Which display card is in the default set?
- (Recommended) CGA in slot 1, floppy in slot 2, IBM Fixed Disk Adapter in slot 3, COM1 serial
  in slot 4, parallel in slot 5, NE1000 in slot 6; slots 7 and 8 empty (slot 8 is the
  "card selected" slot on a real XT). Cost: CGA hides the MDA's sharp text by default.
- The same with MDA in slot 1 (as IBM most often sold it). Cost: no graphics out of the box.

---

## 8. Sources

- IBM Personal Computer XT Technical Reference, April 1984 (6361459) and April 1983 (1502237):
  https://www.bitsavers.org/pdf/ibm/pc/xt/
- IBM 5160 BIOS revisions and part numbers: http://www.minuszerodegrees.net/5160/bios/5160_bios_revisions.htm
- BIOS images: http://www.minuszerodegrees.net/bios/bios.htm (files `BIOS_5160_*.zip`)
- Fixed Disk Adapter and display character ROMs: http://www.minuszerodegrees.net/rom/rom.htm
- In this repository: `Nuget/TODO.md` item 9; `docs/architecture/isa-plugin-cards-design.md`
  (phases, section 5b); `Machines.PCXT/TODO.md` and `docs/xt-hdd-boot-analysis.md`.

## 8. Decisions (Ronny, 2026-11-18)

These replace D1, D2 and the recommendations above where they differ.

- **One XT machine, several BIOSes.** There is ONE IBM PC/XT machine. The BIOS is a choice on it, like a ROM choice on any machine: IBM 05/09/86 (default), IBM 01/10/86, IBM 11/08/82, and the free GLaBIOS. Generic 8086 is folded into it (its saved settings and tests move over); no second XT-like machine.
- **Generic, own packages.** The ISA cards (serial, FourPort, parallel, AdLib, game port, Sound Blaster, network, disk, video cards) move out of the PC/AT package into ONE shared card package that every PC-family machine uses. The XT is its own machine package; the PC/AT keeps its own. Common board code (slots, card list, printers, serial, common chips) goes into a shared PC-family base, not copied.
- D3: real disk ROMs only; the C# disk stand-in on Generic 8086 gets a BUGS.md row and is removed once the ROM path boots DOS.
- D4: NE1000 default 340h when the IBM disk card is fitted.
- D5: default BIOS IBM 05/09/86.
- D6: CGA in the default card set.
- Build order: first move the cards into the shared card package (no behaviour change, PC/AT suite green), then the XT.
- Done 2026-11-18: the cards are in `RetroCore.Devices.Isa`, the board base is `RetroCore.Machines.PcFamily` (`PcFamilyMachineBase`). The XT derives from it and gives its slot widths (eight 8-bit slots), its default card list, its board cards and its slot wiring (one 8259, one 8237).
