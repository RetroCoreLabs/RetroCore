# PC/AT: Cirrus Logic CL-GD5428 video card - plan

Next: step 10 (step 9, the operating systems, is done).

Plan item: `Nuget/TODO.md` item 6 ("Cirrus Logic 5428 graphics card (PC/AT plan item 11), as an ISA card").
Written 2026-11-18. Built the same day (the finished steps are taken out of the list below):
the VGA chip opened for a subclass (commit e25e06e65); the chip `CirrusGd5428` in
`RetroCore.Chips.Cirrus` with unlock, ID, every extension register, 1 MB, the banks, the CR1B
bits, the hidden DAC register and the 256-colour and 15/16/24-bit pictures (commit 6682ef525);
the card `gd5428` in `RetroCore.Devices.Isa` with BIOS 1.41, picked per slot, one video card at
a time, and the real BIOS posting on the CS4031 board; the extended modes 5Fh, 5Ch, 60h, 64h,
66h and 71h and VESA 4F00h/4F01h/4F02h (mode 101h) set through the real BIOS and shown by the
chip, with the line pitch from CR13 and CR17 bit 6 (TRM 6-27; commit b027e68b2); the BIOS's own
inquiry calls INT 10h AH = 12h, BL = 80h/81h/85h/A0h (TRM appendix E1) answered from the chip;
the hardware cursor, 32 x 32 and 64 x 64, and the three extra DAC colours (TRM appendix D3); BY8/BY16
addressing, extended write modes 4 and 5 and the eight-byte latches (TRM appendix D6); the BitBLT
engine GR20-GR39, run over time on the chip's clock (TRM appendix D8); Windows 3.11 installing the driver v1.43 through its own Setup and running at 800 x 600 and 1024 x 768 (interlaced) with 256 colours, with two hardware cursor faults fixed on the way (its Y in an interlaced mode, and which half of a pattern is plane 0, both now as the driver uses them; BUGS row on the cursor) (test `PcAtWin311CirrusTests`, steps in the PC/AT docs page windows-3.11.md). The Windows 3.1 driver v1.43 is in the
PC/AT media folder under `Drivers/Cirrus-CL-GD5426-5428-Win31-v1.43/` with its SHA-256.
Added 2026-11-20: 2 MB of display memory as the card setting `memory=2M` (the second bank of
DRAMs behind SRF bit 7); BIOS 1.21 finds it, BIOS 1.41 never looks (BUGS row); Windows 95 on 2 MB
runs 1024 x 768 in High Color and 1280 x 1024 in 256 colours; OS/2 Warp 3 runs 800 x 600 in
65536 colours on 1 MB, and 1024 x 768 in 65536 colours on 2 MB with BIOS 1.21 and IBM's driver v0.41 (tests `PcAtWin95CirrusTests`, `PcAtOs2CirrusTests`).

## What the card is

The CL-GD5428 is a Cirrus Logic VGA chip from 1993 with "GUI acceleration": a block-copy engine
(BitBLT), a 32x32 / 64x64 hardware mouse pointer, 1 or 2 MB of display memory, 256-colour modes
up to 1280x1024 and 15/16/24-bit colour at lower resolutions. It came on 16-bit ISA cards and on
VESA local bus cards. It is a superset of the IBM VGA: every standard VGA register behaves as on
the VGA, and the extras sit at register indexes the VGA does not use, locked until software
writes the unlock value.

## Sources found (all checked by opening them)

| What | Where it is now | Source | Notes |
|---|---|---|---|
| CL-GD542X Technical Reference Manual, January 1994 (24.8 MB, has a text layer) | media folder `Machines/PCAT/Manuals/Cirrus-CL-GD542X-TRM-1994/CL-GD542X_Technical_Reference_Manual_Jan1994.pdf` | bitsavers mirror, `components/cirrusLogic/graphics/` | **The main spec.** Covers 5420/22/24/26/28/29. Every register, the BIOS functions, appendices on linear addressing (D2), hardware cursor (D3), colour expansion (D6), BitBLT engine (D8). |
| CL-GD542X Technical Reference Manual, 1995 edition (printed September 1997, 615 pages, 2.5 MB, a clean text PDF), SHA-256 `5519ED82781E201C020B42595841B66F1DDEB83218DA42F43B6527A315792E54` | media folder `Machines/PCAT/Manuals/Cirrus-CL-GD542X-TRM-1995/CL_GD542X_Technical_Reference_Manual_199505.pdf` | bitsavers mirror, `components/cirrusLogic/graphics/CL_GD542X_Technical_Reference_Manual_199505.pdf` | Same content as the 1994 scan with readable tables: it settled the SR16 reset value (9-19), the hidden DAC table and the 3-3-2 and grayscale formats (9-81, B6), and the pattern source alignment (GR30 bit 6, 9-57). |
| CL-GD542X Preliminary Data Book v7.0, May 1995 (1,025,289 bytes, has a text layer), SHA-256 `402E801EB2239B168E0781B72418E3112A676306C74C4042B3C5FC9D6D5C8DE6` | media folder `Machines/PCAT/Manuals/Cirrus-CL-GD542X-DataBook-1995/cl-gd542x_preliminary_data_book.pdf` | vgamuseum.info, `images/doc/upload/cirrus_logic/cl-gd542x_preliminary_data_book.pdf` (downloaded again 2026-11-20, same bytes) | Pin-out and summary level. Read in full 2026-11-20. It settles: the configuration pins read 1 through internal 250 kOhm pull-ups unless a 6.8 kOhm pull-down is fitted (4.2, 3-45); the bus codes (table 4-5: 111 ISA, 110 VL-bus for the CL-GD5428, 100 'VL-bus > 33 MHz' is CL-GD5425/29 only); CF[10:9] = 11 is 37.58523 MHz MCLK and CF[11] = 1 a 6-MCLK RAS cycle (same table, the same as the TRM's table 4-5); the CL-GD5428 has a 32-bit memory interface, up to 2 MB, and the 8-bit gray and 3-3-2 DAC modes (family table). It has no register bit tables: nothing on SRF bits 4:3, CR27 bits 1:0, the hidden DAC codes or power-down code, CR14/CR17 in the extended modes, chain-4 DRAM routing or BitBLT timing. |
| CL-GD543X Applications and Errata Book, April 1994 (11,343,960 bytes), SHA-256 `2A3B152F900592A8BC8BFCF0E3C0B2EA96E0BBF61C9F2B8344ABE1DC26DF525A` | media folder `Machines/PCAT/Manuals/Cirrus-CL-GD543X-Applications-Errata-1994/CL-GD543X_Applications_and_Eratta_Book_Apr94.pdf` | bitsavers mirror, `components/cirrusLogic/graphics/` | Application Alert 5 (February 1994) lists what changes for BitBLT programmers moving from the CL-GD5426/28 to the CL-GD5434; among them the four-byte rule for a display-memory colour-expansion source, so the CL-GD5426/28 takes any byte (used 2026-11-20 for OS/2 at 640 x 480 x 65536). |
| Alpine VGA Family CL-GD543X/4X Technical Reference Manual, 4th edition, February 1995 (28,352,592 bytes), SHA-256 `D3F8F1B9BD4E9B8E9EB398D013934477376E17139FFF9C266D247877CEF9AEE8` | media folder `Machines/PCAT/Manuals/Cirrus-CL-GD543X-4X-TRM-1995/Alpine_VGA_Family_CL-GD543X_4X_Technical_Reference_Manual_4ed_Feb95.pdf` | bitsavers mirror, same folder | The later chips. Read only for the colour-expansion source rule (9-55, D8): eight-byte / four-byte rules for the CL-GD543X; nothing about the CL-GD5428. |
| Cirrus 5428 video BIOS, "CL-GD540x/542x VGA BIOS Version 1.21", 32 KB, SHA-256 `5923C0E8E37511A1D6257C808838261C5AA9BA52488ACC8755498B29530172E4` | media folder `Machines/PCAT/ROMs/Cirrus-CL-GD5428-86Box-roms/5428.bin` | the public 86Box ROM set on GitHub, `video/cirruslogic/5428.bin` (added there in its initial commit, 2020-03-08; card of origin not stated) | Starts 55 AA 40 (32 KB), byte sum 0. Copyright 1992-1994 Cirrus Logic, Quadtel 1987-1990. |
| "CL-GD542X VGA BIOS Version 1.41", 32 KB, SHA-256 `A8A1C6896E270237B0F4410874369A7A7B60C6799955199D002D6368A6BAE06B` | same folder, `SVGA141.ROM` | same ROM set, `video/cirruslogic/SVGA141.ROM` | 55 AA 40, byte sum 0. Newest generic 542x BIOS found. A web page (dosdays.co.uk) lists a "Quadtel CL-GD5428 BIOS v1.41" from a MachSpeed VGA GUI 2100 VLB card, but its download is dead (404, also 404 in the Wayback Machine), so it cannot be compared with this file. |
| Boca Research 5428 BIOS "CL-GD5422/5426/5428 VGA BIOS Version 1.30B", two 16 KB halves | same folder, `boca_gd5428_1.30b_1.bin` and `_2.bin` | same ROM set | The halves are the even and odd bytes of one 32 KB image (two 8-bit EPROMs on a 16-bit card). Joined byte by byte they give 55 AA 40 and byte sum 0, so the join is right. The joined file was not saved. |

Nothing downloaded was run. The ROM files were only hashed and read as text.

Links that were looked at and not used: dosdays.co.uk 5428 page (BIOS link dead; it also has
Windows 3.1 driver zips `CLGD5428.VLB.ZIP` and `CLGD5426/CL_5426.zip` v1.43, which answer 200 but
were not downloaded - see decision Q3); the Alpine CL-GD543X/4X manual (later chips, not the 5428).

## Register facts (from the January 1994 manual, chapter 9 unless said otherwise)

All verified by reading the manual's text; page numbers are the manual's.

- **Unlock (SR6, 9-5).** Writing `xxx1x010` (normally 12h) reads back 12h and enables the
  extension registers; any other value reads back 0Fh and locks them. Locked, the chip must look
  like a plain VGA.
- **Chip ID (CR27, 9-71).** Read-only. Bits 7:2 = `100110` for the CL-GD5428 (so the byte reads
  98h-9Bh; the manual calls bits 1:0 reserved - their value is **not verified**). Drivers and the
  BIOS use this to tell the 5428 from the 5426 (`100100`) and 5429 (`100111`).
- **Extended sequencer SR7-SR1F:** SR7 extended mode (bit 0 = packed 256-colour high-resolution
  mode; bits 2:1 = 16/24-bit pixel clocking; bits 7:4 = linear-address window base on ISA,
  see 2-x address table), SR8 EEPROM control, SR9/SRA and SR14/SR15 scratch pads (the BIOS keeps
  its state there), SRB-SRE + SR1B-SR1E pixel clock numerator/denominator (4 clocks), SRF DRAM
  control (memory size and width), SR10/SR11 hardware cursor X/Y, SR12 cursor attributes, SR13
  cursor pattern address, SR16 performance tuning, SR17 configuration readback (bus type),
  SR18-SR1A signature generator, SR1F BIOS ROM write enable and memory clock.
- **Extended graphics controller GR9-GR39:** GR9/GRA two bank offsets (64 KB window into 1-2 MB,
  4 KB or 16 KB step chosen by GRB), GRB mode extensions (dual bank, extended write modes 4/5,
  8-byte latches, offset granularity), GRC/GRD colour key, GRE miscellaneous (5428/29), GR10/GR11
  16-bit background/foreground colour high bytes, and the **BitBLT engine GR20-GR39**: width
  GR20/21, height GR22/23, destination pitch GR24/25, source pitch GR26/27, destination start
  GR28-2A, source start GR2C-2E, mode GR30, start/status GR31, raster operation GR32,
  transparent colour GR34/35 and mask GR38/39 (the last four are 5426/5428 only).
- **Extended CRTC:** CR19 interlace end, CR1A miscellaneous, CR1B extended display controls
  (start address and offset overflow bits, needed for any mode over 256 KB), CR22/CR24/CR26
  latch and attribute readback, CR25 part status, CR27 ID.
- **Hidden DAC register HDR (9-72):** reached by reading 3C6h four times in a row; selects the
  15/16/24-bit colour formats.
- **Memory-mapped I/O for the BitBLT** is 5429-only (manual line "CL-GD5429 only" on SR17
  bits 6 and 2). On the 5428 the engine is driven through the GR ports only.
- **Extended modes (front of manual, "Extended Video Modes Summary").** Cirrus mode / VESA mode:
  5F/101 640x480x256, 5C/103 800x600x256, 60/105 1024x768x256, 6D/- 1280x1024x256 (interlaced),
  58,6A/102 800x600x16, 5D/104 1024x768x16, 6C/106 1280x1024x16, 64/111 640x480 64K colours,
  65/114 800x600 64K, 66/110 640x480 32K, 67/113 800x600 32K, 68/- 1024x768 32K, 74/- 1024x768
  64K, 71/112 640x480 16M colours, text 14/54/55 (132 columns). The VESA calls (4Fxx) are in the
  Cirrus BIOS; the manual's chapter 10 and appendix E1 list the BIOS functions.

## Which operating systems would use it (verified on our own install media)

- **Windows 95** (our CD `windows-95-oem-a-000-27722.iso`): `msdisp.inf` (inside the WIN95 cabinets)
  has a `Cirrus` install section for `*PNP0905` "Cirrus Logic", copying `cirrus.drv`,
  `cirrus.vxd`, `supervga.drv`, default mode 640x480x256, and using `*vflatd` (the part that makes
  banked memory look flat). The three files are in `WIN95_04.CAB`. Card names in the same file
  that use it: Boca SVGA, Diamond SpeedStar Pro, Orchid, STB and others. Detection by Windows 95
  Setup reads the chip ID - **how exactly is not verified**.
- **OS/2 Warp 3** (our CD `os2-warp3-blue-8200-en.iso`): ships `OS2IMAGE\DISP_2\CIRRUS.DL_` with
  install files `CL54XA.DSP` ("CL54X BASEVID") and `CL54XI.DSP` ("CIRRUS 54XX DSP") plus
  `CLWINDRV` (the Windows-in-OS/2 driver). Which 54xx chips that driver accepts is **not
  verified** (it would need the DLL read).
- **Windows 3.11** (our disks): `SETUP.INF` on disk 1 has no Cirrus entry. Windows 3.11 needs the
  card maker's driver disk (Cirrus "CL-GD5426/5428 Windows 3.1 drivers v1.43" is listed on
  dosdays.co.uk). Not downloaded - decision Q3.
- DOS programs use the BIOS modes and VESA calls directly.

## How the existing VGA code is reused (no copies)

Today (read in the code, 2026-11-18):

- The VGA chip is `IbmVgaCard` in `src/Chips/RetroCore.Chips.Ibm/src/Video/Vga/`
  (four partial files). It is `sealed`, holds exactly 256 KB (64K cells of four planes packed in
  a `uint`), fixed-size register arrays (CRTC 19h, SEQ 5, GC 9, ATC 15h), and renders text,
  mode 13h and planar 16-colour.
- The machine owns that chip (`PcAtMachineBase._video`, made at line ~948 with
  `cgaCompatiblePowerUp: true`) and its screen is the machine's display only while the card is
  fitted (`IGraphicsMachine.Display`). 83 places in Machines.PCAT src and tests use `.Video` as an
  `IbmVgaCard`.
- The card `VgaDisplayAdapterCard` (card id `vga`, slot 5; in the shared card package `RetroCore.Devices.Isa` since 2026-11-18) maps the chip's ports, memory and
  clock through the slot and the model's `vgabios` ROM at C0000h. Only one video card can be
  fitted because there is only one chip.

The plan:

1. **Open `IbmVgaCard` for one subclass** instead of copying it: drop `sealed`, make the memory
   size a constructor value (256 KB stays the default), and add a few protected hooks: an
   "extra register index" hook per register group (SEQ, GC, CRTC) that the base calls for indexes
   past the VGA's own, a hook to turn a CPU address in A0000h-BFFFFh into a display-memory offset
   (for the bank registers), and a hook to pick the render path (packed modes over 256 KB, 15/16/24
   bits). The VGA behaviour with no subclass must not change - the 23 existing VGA tests and the
   PC/AT VGA diagnostic tests are the check.
2. **`CirrusGd5428` chip** in the same package (`Chips.Ibm` is IBM's; a new
   `RetroCore.Chips.Cirrus` package is the house pattern for a new maker - see Q1), deriving from
   the VGA class: unlock, ID, extended registers, banks, packed/hi-colour render, hardware cursor,
   BitBLT, HDR.
3. **`CirrusGd5428Card`** ISA card (card id e.g. `gd5428`), 16-bit, same ports/memory/ROM as the
   `vga` card plus its own BIOS ROM slot (`gd5428.bios`, the shared card ROM folder of decision D2
   in the ISA design). It needs the machine to accept a different chip as its display: the
   machine's chip field becomes "the VGA-compatible chip of whichever video card is fitted"
   (type stays `IbmVgaCard`, so the 83 users keep compiling, because the Cirrus chip is one).

## Steps, each with its tests

Each step ends green on the named tests before the next starts. Long OS runs are `[Explicit]`.

9. OS/2 Warp 3 on the 2 MB card with the driver from its CD: with BIOS 1.21 it falls back to plain VGA (BUGS row "OS/2 Warp 3
   drops to VGA with BIOS 1.21"). Next: trace the calls its display driver makes into the BIOS
   from ring 0 (IBM's later driver v0.41 works on the same model and BIOS, test
   `Os2Warp3_TwoMegabyteCard_IbmDriver041_RunsIn1024x768x65536`, so the CD driver's check is the lead), then 1024 x 768 in 65536 colours (test `Os2Warp3_TwoMegabyteCard_RunsInTheModesOverOneMegabyte`, red).

10. Port status sync (`src/eng/scripts/sync-port-status.ps1`), `Machines.PCAT/TODO.md` fence, README
    card list, the ISA design doc's card table.

## Files

Add:
- `Nuget/<package from Q1>/src/Video/Cirrus/CirrusGd5428.cs` (+ partial files `.Registers`,
  `.Blt`, `.Cursor`, `.Render`), `CirrusEnums.cs`
- `Nuget/<package from Q1>/tests/CirrusGd5428Tests.cs` (and Blt/Cursor test files)
- `src/Devices/RetroCore.Devices.Isa/src/CirrusGd5428Card.cs` (every ISA card is in this shared package since 2026-11-18)
- `src/Machines/IbmPc/RetroCore.Machines.PCAT/tests/PcAtCirrusTests.cs` (+ `[Explicit]` OS tests)

Change:
- `src/Chips/RetroCore.Chips.Ibm/src/Video/Vga/IbmVgaCard.cs`, `.Io.cs`, `.Memory.cs`,
  `.Render.cs` (step 1 only)
- `src/Machines/IbmPc/RetroCore.Machines.PCAT/src/PcAtMachineBase.cs` and
  `PcAtMachineBase.IsaCards.cs` (which chip is the display; the PC/AT's board cards; help text);
  the card-list mechanism itself is in `src/Machines/IbmPc/RetroCore.Machines.PcFamily/src/PcFamilyMachineBase.IsaCards.cs`
- `src/Machines/IbmPc/RetroCore.Machines.PCAT/src/PcAtDefaultCards.cs` only if Q2 says so
- `src/Machines/IbmPc/RetroCore.Machines.PCAT/README.md`, `TODO.md`, `src/PORT-STATUS.md`
- `src/docs/architecture/isa-plugin-cards-design.md` (card table, phase 7 entry)
- machine `.ini` files for the card line

## Known and not verified

Known (read in the manual, on the media, or in the code):
- every register name and index above; SR6 unlock value; CR27 ID bits for the 5428;
- the mode table; MMIO BitBLT is 5429-only;
- the three BIOS images, their versions, hashes, sizes and byte sums; the Boca halves interleave;
- Windows 95 ships `cirrus.drv`/`cirrus.vxd` for `*PNP0905`; OS/2 Warp 3 ships `CIRRUS.DL_`;
  Windows 3.11 has no Cirrus driver;
- the BIOS 1.41 posts on the CS4031 board, takes INT 10h and sets mode 3 (`PcAtCirrusCardTests`).

Not verified (do not build on these without checking):
- which real card each ROM came from (the ROM set does not say for `5428.bin` or `SVGA141.ROM`);
- whether BIOS 1.21 initialises a 5428 correctly (it names "540x/542x");
- CR27 bits 1:0 (revision?) and SR17 bus-type bits a real ISA 5428 card reads back (BUGS rows
  "Cirrus CL-GD5428");
- how fast the BitBLT engine runs (per byte / per pixel clocks) - the manual's DRAM timing
  appendix B19 is the place to look; until then the busy time is a stated estimate in BUGS.md,
  never a silent value;
- how Windows 95 detects the chip; which chips the OS/2 Warp 3 Cirrus driver accepts;
- whether the dosdays Windows 3.1 driver v1.43 runs at the resolutions not tried (only 800x600x256 and 1024x768x256 were run);
- whether a real ISA 5428 card has jumpers (no card manual found; the dosdays "operation manual"
  link is missing).

## Decisions (Ronny, 2026-11-18)

- The Cirrus card is built like every other card: the chip in the shared chip layer (on the shared VGA chip, opened up for one subclass, no copy) and the card in the ONE shared ISA card package used by every PC-family machine. Nothing Cirrus lives in a machine package.
- The IBM VGA stays the default card; Cirrus is picked per slot (or per setup).
- Download the Cirrus 5426/5428 Windows 3.1 driver (v1.43) into the PC/AT media folder with its checksum; a test installs it in Windows 3.11.
- Default card BIOS: version 1.41; the others stay selectable.
- Build after the cards have moved into the shared ISA card package (see the PC/XT plan, section 8).
