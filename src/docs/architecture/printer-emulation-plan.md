# Printer emulation plan

Status: planned 2026-11-16. Decisions by Ronny the same day. The layers, the raw-file and
PDF-folder outputs and the drawn printer window are built.

## Goal

Every machine with a printer port (LPT, a serial port used for a printer, the Commodore IEC bus,
Centronics, a special controller) gets, in the machine configuration window and as `.ini` lines:

- a choice of printer model;
- one or more outputs: raw file, a drawn printer window, a PDF folder with one auto-numbered file
  per print job.

Built so a new laser or line printer model is one new class.

## What exists today

The three layers below and the raw-file and PDF-folder outputs (built 2026-11-16):

- `Abstractions/src/Printing`: the port side `IPrinterByteReceiver`; the printer model
  `IPrinterEmulation` with its page model (`PrinterPage`, `PrinterPageItem`: text run, bit image,
  filled rectangle; points from the top left); models found by `[PrinterModel]`
  (`PrinterModelCatalogue`); outputs `IPrintOutput` (`RawFilePrintOutput`,
  `PdfFolderPrintOutput`); `PortPrinter` joins a port, a model and its outputs and splits the
  print jobs; `PrinterPortSettings` is the shared settings code for the window, the
  `machine.print.setup` command and the `.ini` line. `PrinterPdf` writes several pages, real page
  sizes, the four Courier fonts (a stand-in for every printer font until the models choose their
  own), bit images and rectangles.
- Models: `TextPrinterCapture` (plain text, id `text`), `CommodoreMpsPrinter` (MPS-803, id
  `mps803`, rewritten against the MPS-803 user's guide; its open points are BUGS.md rows) and
  `EpsonFx80Printer` (Epson FX-80, id `fx80`, built 2026-11-16 from the FX-80 User's Manual: the
  ESC codes of Appendix D, every pitch and print mode, line spacing, forms, margins, tabs, all
  graphics densities, international sets, user-defined characters; its DIP switches in
  `EpsonFx80Switches`). No dump of the FX-80 font ROM was found, so its text is drawn in the
  Courier stand-in at the FX-80 pitch; graphics and user-defined characters are real dots. What
  the manual leaves open fails loudly and is a BUGS.md row. `EpsonFx850Printer` (Epson FX-850,
  id `fx850`, built 2026-11-18 from the Epson ESC/P Reference Manual, 1997, for the later 9-pin
  printers at FX-850 / LX-800 level): the FX-80 commands, which both run from the shared
  `EpsonNinePinPrinter`, plus the italic and graphic character tables (`ESC t`), `ESC 6` / `ESC I`
  on the graphic table, the international sets 0-12, NLQ Roman and Sans Serif (`ESC x`, `ESC k`),
  extra character space (`ESC SP`), absolute and relative head moves (`ESC $`, `ESC \`), graphics
  density 7 and `ESC ?`; its switches in `EpsonFx850Switches`. It prints Windows 3.11's EPSON9.DRV
  jobs. The FX-850 was chosen over the LX-800 because its column of the manual's command table
  has nearly every FX-80 command, while the LX-800 lacks several (ESC #, =, >, I, Z, p, w,
  ESC SP, ESC $ and most user-defined characters). `LaserJet2Printer` (HP LaserJet II,
  id `laserjet2`, built 2026-11-16 from the LaserJet series II Technical Reference, 33440-90905):
  page sizes and orientation, margins, text length, perforation skip, HMI / VMI, cursor in
  columns, rows, decipoints and dots, font selection by characteristics and by ID, symbol sets
  (`LaserJet2SymbolSets`), underline, soft fonts drawn as real dots, raster at 75-300 dpi, rules,
  macros with overlay, copies, display functions. No dump of its font ROM was found, so the
  internal fonts are drawn in the Courier stand-in at their pitch. Shaded and pattern fills,
  landscape raster and compressed raster fail loudly (BUGS.md row). `ImageWriter2Printer` (Apple
  ImageWriter II, id `imagewriter2`, serial only, built 2026-11-18 from the ImageWriter II Technical
  Reference Manual, 1986): the three fonts, eight pitches, the type styles, language groups,
  software switches, margins, tabs, line spacing, forms, graphics in every pitch, custom characters,
  CTRL-X and `ESC c`; its DIP switches in `ImageWriter2Switches`. Its DTR follows its selected state
  (`IPrinterOnLine`, p.193), so the Mac's CTS drops while it is deselected. No font ROM dump was
  found, so its text is drawn in the Courier stand-in; graphics and custom characters are real dots.
- Ports: PC/AT parallel printer card (`parallel1`...), a PC/AT serial port set to printer
  (`--ttyN=printer`, port `tty0`...), Tiki-100 Centronics (`centronics`), the Commodore IEC printer
  (`iec4`..., model fixed), the TDV-2215 printer line (`printer`, the printer ACIA now clocked by
  the 8253), the Dragon 32/64 Centronics port (`parallel`) and the BBC Model B, B+ and Master 128
  Centronics port on the user VIA (`parallel`; the B+ and the Master from the October 1985 Service
  Manual section 2 and the Master circuit diagram, 2026-11-18), the Atari ST and Mega ST
  Centronics port (`parallel`: YM2149 port B data, port A bit 5 strobe, MFP GPIP0 busy, from
  Atari ST Internals section 2.3, pages 59-60 and the BIOS printer listing, 2026-11-18), the Sun-4m Centronics port on the DMA2 (`parallel`, LX, SS5, SS10
  and SS20: `Sun4mParallelPrinter` on `Dma2ParallelPort`, DMA to the printer and programmed I/O,
  built 2026-11-18 from the SPARCclassic Engine OEM Technical Manual part 3, pages 3-37 to 3-60),
  and ttyb of the Sun-2, Sun-3, Sun-4c and Sun-4m set to printer
  (`--ttyb=printer`, port `ttyb`; the printer sits on the SCC channel through the shared
  `Z8530ChannelConsole` and `Z8530PrinterPorts`, the choice is `SerialConnectionSetting`'s
  terminal, shared or printer list; `shared` was added 2026-11-18 for the shared serial server). Built 2026-11-17 from each machine's manual; what the manuals leave
  open is in BUGS.md. Each machine lists them through
  `IPrinterPortMachine`; hosts end idle jobs with `MachineBase.PollPrinters` on the machine thread.
- A print job ends on the model's own end (the text printer: a form feed), a closed port (IEC
  `CLOSE`), or 5 seconds with no byte (our value, measured on the host clock).
- UI: the configuration window's Printers section; `PrinterWindow.cs` with a Pages tab (the
  drawn printer window, built 2026-11-16) and a Text tab (the text view, kept for reading and
  copying text). The Pages tab draws each page at its real paper size (zoom 1 = 96 screen pixels
  per inch) from the page model, pages back and forth, zooms, follows the printer while it prints
  (`PortPrinter.PagesChanged`), says when text is drawn in the Courier stand-in, and saves the
  drawn pages as PDF with `PrinterPdf`. The front-end neutral parts are shared in
  `Abstractions/src/Printing`: `PrinterPageBrowser` (pages, paging, zoom, following) and
  `PrinterPageDrawing` (sizes, underline, bit image pixels, the stand-in note); `PortPrinter`
  keeps the finished pages and copies the page in progress for another thread. CLI:
  `machine.print.list`, `.save`, `.clear`, `.setup`, `.models`.
- Shared port code (checked on every machine 2026-11-17, Ronny's "integrated into common code"):
  `CentronicsPort` (data lines, the strobe edge the printer takes a byte on, busy, acknowledge;
  used by the Tiki-100, the Dragon 32/64, the BBC and the Sun-4m; the ISA parallel printer card (`RetroCore.Devices.Isa`, used by the PC/AT) keeps its own because its
  handshake is timed to the IBM manual), `SerialLinePrinter` (a printer on a serial line: on or
  off the line, only the programmed data bits; used by the PC-family serial cards (`RetroCore.Devices.Isa`), the TDV-2215 and
  every Sun ttyb through `Z8530ChannelConsole`), `PrinterPortList` (the two printer lists a
  machine hands out, the same `PortPrinter` objects in both, built again when a port comes or
  goes; used by every machine and the IEC drive bay), `PortPrinter.WithTextPrinter`.
- Settings path, one for every machine: the window and the `.ini` line go through
  `PrinterPortSettings` only. On Save the host keeps the saved settings of ports the window does
  not show now (`PrinterPortSettings.Merge`: ttyb set back to terminal, a detached IEC printer).
  At start the host attaches `PrinterSettingsKeeper`, which sets up the ports there and gives the
  saved settings to every port that comes later (`ApplyToNewPorts`: an IEC printer the saved
  device list restores after the start, a serial port set to printer at run time); when the
  machine stops it ends the job in progress on every port. The window's "no printer port" text
  says how each machine gets one (`PrinterPortSettings.NoPortsHelp`). Tests:
  `PrinterPortsEveryMachineTests` (UI tests: one set of checks for every machine with a port) and
  `PrinterSharedHelpersTests` (Abstractions).

## Design: three layers

1. **Port** - delivers bytes and the busy / acknowledge handshake; knows nothing about the model.
   One shared byte-receiver interface so any machine can expose a printer slot.
2. **Printer model** (`IPrinterEmulation`) - turns bytes into pages using one page model:
   page size + resolution, placed items (text run with font / size / style, bit image, filled
   rectangle). Models are found by attribute, like ISA cards. Each language is built from the
   maker's manual with page citations; what the manual leaves open fails loudly + BUGS.md row.
3. **Output** (`IPrintOutput`, several per printer) - raw byte file, drawn window, PDF folder.
   A model reports page-done and job-done (form feed, port closed, or idle time); outputs act on it.
   PDF file names: `<machine>-<printer>-NNNN.pdf`, number counting up; default folder
   `Printouts` in the machine folder.

## Decisions (Ronny, 2026-11-16)

- PDF: grow our own writer (multi-page, embedded fonts, images). No outside PDF library.
- Order of printer languages: Epson dot matrix (ESC/P, FX-80 / LX-800 level) first, then
  HP LaserJet II (PCL 4).
- Fonts: the real printer font ROM when a dump is found (loaded like other ROMs); otherwise a
  close free font, and the window says it is a stand-in.

## Order of work

1. Remaining ports, from the survey of 2026-11-17 (every other machine package was checked; the
   ones not listed have no printer port):
   - Mac: built 2026-11-18 on the 128K, 512K, Plus, SE and IIci: `modem-port` (SCC channel A)
     and `printer-port` (channel B), each `terminal` or `printer` (`MacSccSerialPorts`; the
     machines are now console hosts for the two ports). The shared `Z8530ChannelConsole` takes
     `Z8530PrinterHandshake`, the inputs the printer's cable drives: the Sun ttyb cable both CTS
     and DCD, every Mac CTS only (Guide to the Macintosh Family Hardware, 2nd ed., pp.360-362:
     HSKi reaches CTS; on the Plus and earlier DCD is the mouse). Test: the real Plus ROM's
     `.BOut` serial driver, opened and written by a small program, prints through the port, and
     prints ImageWriter II text and a graphics line on the ImageWriter II model. Left for the
     ImageWriter II (BUGS.md row): the Appendix C dot patterns as the real font, the proportional
     widths, MouseText, colour (`ESC K 1-6`, needs colour on page items, in the PDF and in the
     window), and a real Mac application printing through the ImageWriter driver of System 6 or 7
     (an `[Explicit]` test with a saved page PNG). Also left: the GPi cable question in BUGS.md.
   - Apple II: printer and Super Serial cards; no manuals or card ROMs (only the SSC ROM) on disk,
     and the 6551 chip is a stub. Big.
   - CoCo 1/2/3: the serial "bit banger" on PIA1 PA1 needs a decoder of timed bits. Big.
   - Dragon 64 RS-232 as printer: the serial chip is wrong (BUGS.md row), fix that first.
   - ZX Spectrum: ZX Printer (a stylus printer on port $FB) and the 128K AUX serial; no manual for
     the second. Big.
   - VIC-20, ND-100, ND-500, PDP-11: when the machines are ported (the VIC-20 can use the IEC
     printer as it is).

### A port with nothing plugged in

Not built yet (added 2026-11-23). A real machine often has its printer port with no printer on the
cable: the status lines then float and nothing answers STROBE or INIT. Today the PC/AT parallel
card always has the IBM 80 CPS printer on its cable. A choice "no printer" for the port, in the
machine configuration window and as an `.ini` line with its help line, would let a machine run as
it does with an empty port. It is a feature of its own, not a way round a printer gap: the short
INIT pulse SCO UNIX 3.2.0 sends is a printer question (Nuget/BUGS.md, "Parallel printer", item 6)
and is answered in the printer model. What the status port reads with nothing plugged in has to
come from the adapter's logic diagram (IBM Technical Reference, p.D-22) before it is built.

## Test data

Kept outside the repository in the media root, folder `Machines/Printers` (`Manuals` for the HP and
Epson manuals, `TestFiles` for print files). Found 2026-11-16:

- PCL text and fonts: the CUPS `testfile.pcl` (licence not checked) and nine CJet sample files
  (GPL v2; symbol sets, font selection, cursor moves, rules, page setup).
- PCL raster: Ghostscript (WSL) `ljetplus` output, 3 pages, uncompressed rows as a plain LaserJet II
  takes them; `ljet2p` output uses mode 2 compression (LaserJet IIP).
- Epson raster: Ghostscript `epson` output, 3 pages.
- Manuals found 2026-11-16: the LaserJet II Technical Reference (33440-90905, Internet Archive
  bitsavers item) and the PCL 5 Technical Reference as chapter files (no part number); sources in
  the Abstractions package README. Found 2026-11-17: HP's PCL Implementor's Guide 6.0 (1995), whose
  device notes say how the LaserJet II differs from later printers; source in the same README. Also
  saved 2026-11-17 in `Manuals`: the LaserJet IID (33447-90905) and LaserJet III (33449-90903)
  technical references, the FX-80 Operation Manual P8294010-3, the FX-80/100 User's Manual from
  Epson's site and the Epson ESC/P Reference Manual; sources in the same README.
- ImageWriter II, saved 2026-11-18 in the media folder `Machines/Macintosh/Manuals` (the Mac
  machines' folder): the Apple ImageWriter II Technical Reference Manual (1986, 227 pages, 6,947,549
  bytes, SHA-256 ff6dd764cb295acd6fa5efcb847480e2164ebe427990fc49791015739536af8a) and the Apple
  ImageWriter II Quick Reference Card (SHA-256
  ea5166a975b14fa7fe7007b09a261591a9e9b64252bbf148c97ece96797bd64f), both from
  `https://mirrors.apple2.org.za/Apple%20II%20Documentation%20Project/Peripherals/Printers/Apple%20ImageWriter%20II/Manuals/`.
- Missing: Epson text-mode files, real PCL macro and soft font files, HP-GL/2, ImageWriter jobs
  from real Mac software.

The manuals decide what a page must look like. A captured file is test INPUT; a saved result only
catches later changes, it never proves the first version right.

### Real driver output from Windows 3.11 on our PC/AT (decided by Ronny 2026-11-16)

Captured 2026-11-17. The `[Explicit]` test `PcAtWin311PrintCaptureTests` (PC/AT package) boots a
copy of the installed Windows 3.11 disk on the 486 CS4031 board, installs "HP LaserJet Series II"
(HPPCL.DRV) and "Epson FX-80" (EPSON9.DRV) from Windows' own disk 6 in Control Panel, all by
keyboard, and prints from Write (a three-page document: TrueType fonts in several sizes, bold,
italic, underline, the printer's own fonts, a table on tab stops with underlined rows) and from
Paintbrush (WINLOGO.BMP) on each; the parallel card's raw-file output keeps every byte. The four
jobs are named `win311-*` and are read by `Win311PrintCaptureTests` from the data folder
(`TestData/Win311Printer`); they are kept outside the repository.

The Epson jobs print all their pages on the FX-850 model (`fx850`); on the FX-80 model they stop
at the job's `ESC t 1`, by Ronny's decision of 2026-11-17 (BUGS.md, FX-80 row, item 3).

What is left:

- Epson FX-850: build in the 9-pin proportional widths (ESC/P Reference Manual p.A-26 to A-29), so
  text in Proportional Mode prints instead of failing (BUGS.md, FX-850 row, item 1).
- PDF output: the characters outside WinAnsi (the FX-850 graphic table's box-drawing lines,
  shading, Greek letters and symbols) come out as spaces; they need drawing or an embedded font
  (BUGS.md, FX-850 row, the PDF defect).
