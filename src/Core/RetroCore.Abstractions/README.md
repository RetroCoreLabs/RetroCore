# RetroCore.Abstractions

Tier 0 of the RetroCoreLabs Emulation ecosystem — pure contracts, zero implementation, zero internal dependencies.

## What's in here

- `ISystemBus` — unified memory + IO bus contract consumed by every CPU and chip package.
- Chip contracts — `IChip`, `IMemoryDevice`, `IIODevice`, `IIODevice16`, `IEnhancedSchedulableDevice`, plus `ChipConfigAttribute` and `ScheduledChipInfo`.
- Bus contracts — `ICartridge`, `IMemoryView`, `CartridgeType`, plus named delegates for bus events (`MemoryAccessedHandler`, `IOAccessedHandler`, `IOPortLogHandler`, `CartridgeChangedHandler`).
- Memory enums — `Endian`, `DataSize`, `MemoryAccessType`, `ReadFlags`.
- Diagnostics — `IMemoryStreamer` minimal hook for debug frontends.
- Operator panel — `IOperatorPanelMachine`, `OperatorPanelElement`, `OperatorKey`, `OperatorLamp`, `OperatorPanels` (`Machines/OperatorPanel/`): a machine describes its panel keys and lamps as data; the hosts show them (window app strip) and run them (`panel.*` commands). `OperatorPanelShape` and `OperatorPanelLayout.IsOriginal` draw a panel in the proportions of the original. Design: `docs/architecture/operator-panel.md`.

## What's not in here

No base classes (those live in `RetroCore.CPU.Base` and `RetroCore.Chips.Base`). No logging (that's in `RetroCore.Common`). No concrete CPU state — each CPU package owns its own `CpuState` struct.

## Printers

`Printing/` holds the printer layers (port, printer model, outputs), the page model, our own PDF
writer and the printer models. The plan is `src/docs/architecture/printer-emulation-plan.md`.

### Epson FX-80 (`EpsonFx80Printer`)

Built from the Epson FX-80 User's Manual, P8294014-0 (1983, 355 pages), downloaded from the
bitsavers mirror at
`ftp.mirrorservice.org/sites/www.bitsavers.org/pdf/epson/printer/P8294014-0_FX80_Users_Manual_1983.pdf`.
Every command in the code cites its page in that manual.

Read on 2026-11-17 for what the FX-80 does with an escape letter it does not have (Windows 3.11's
EPSON9 driver sends `ESC t 1`), with no answer found; the model still stops there (BUGS.md, FX-80
row, item 3):

- the Epson FX-80 Operation Manual, P8294010-3 (1983), from
  <https://minuszerodegrees.net/manuals/Epson%20FX-80%20Operation%20Manual.pdf>; its ESC I entry
  (p.3-72) says undefined single control codes (0-31, 128-159) are ignored when ESC I 0 is set,
  and the model does so (NUL outside a tab list, 1-6, 16, 21-23, 25, 26, 28-31 and their mirrors);
- the FX-80/100 User's Manual on Epson's support site,
  <https://files.support.epson.com/pdf/fx80__/fx80__u1.pdf> and `fx80__uv.pdf`;
- the Epson ESC/P Reference Manual (December 1997),
  <https://files.support.epson.com/pdf/general/escp2ref.pdf>: `ESC t` on 9-pin printers (p.C-79),
  for a list of printers that does not include the FX-80.

**Character ROM: NOT FOUND.** No dump of the FX-80's own character generator ROM was found
(searched 2026-11-16). Places searched, none of which has one:

- the AtariAge forum;
- the hoard-of-bitfonts collection: it has an FX-80 style font, but it says itself that it was not
  read from the printer, so it is not used;
- the abzman rom-dumps repository on GitHub: no FX-80 files.

So text is drawn with a Courier stand-in, sized to the FX-80 pitch, and the printer window says the
font is a stand-in. Characters a program defines itself (ESC &) and all bit-image graphics are drawn
as real dots. If a real dump of the FX-80 character ROM turns up, it will be loaded like any other
ROM and this section will say where it came from.

### Epson FX-850 (`EpsonFx850Printer`)

Built 2026-11-18 from the Epson ESC/P Reference Manual (December 1997),
<https://files.support.epson.com/pdf/general/escp2ref.pdf>, for the later 9-pin printers that
Windows 3.x's EPSON9 driver writes for: the command pages marked "9-Pin ESC/P" (C-nn), the FX-850
column of the 9-pin Command Table (p.T-22 to T-35), the FX-850 Feature Summary (p.F-99, its DIP
switches) and the character tables (p.A-2). Every command in the code cites its page. The commands
the FX-850 shares with the FX-80 run the FX-80 code in `EpsonNinePinPrinter`; the FX-850 adds the
character tables (`ESC t`), the international sets 9-12, NLQ, `ESC SP`, `ESC $`, `ESC \`, `ESC ?`
and graphics density 7. What the manual leaves open fails loudly (BUGS.md, FX-850 row).

The FX-850 was picked over the LX-800 because its column of the command table has nearly every
FX-80 command (it lacks only ESC i and ESC j), while the LX-800's lacks ESC #, =, >, I, Z, p, w,
ESC SP, ESC $ and most of the user-defined characters.

**Character ROM: NOT FOUND.** No dump of the FX-850's character ROM was found (searched
2026-11-18: a web search for an FX-850 character generator dump; the hoard-of-bitfonts `epson`
folder has FX-80 style fonts only, not read from an FX-850). Its draft, NLQ Roman and NLQ Sans Serif
text is drawn with the Courier stand-in, as for the FX-80.

### Apple ImageWriter II (`ImageWriter2Printer`)

Built 2026-11-18 from the Apple ImageWriter II Technical Reference Manual (Apple, 1986, 227 pages),
from the Apple II Documentation Project mirror
<https://mirrors.apple2.org.za/Apple%20II%20Documentation%20Project/Peripherals/Printers/Apple%20ImageWriter%20II/Manuals/Apple%20ImageWriter%20II%20Technical%20Reference%20Manual.pdf>
(SHA-256 ff6dd764cb295acd6fa5efcb847480e2164ebe427990fc49791015739536af8a), kept in the media folder
`Machines/Macintosh/Manuals` with the Quick Reference Card from the same folder. Every command in the
code cites its page; Appendix A (p.133-146) is the command list. The model has the three fonts, the
eight pitches, double width, underline, bold, half height, super- and subscript, the eight language
groups, slashed zero, the software switches, margins, tabs, `ESC F`, line spacing, forward and
reverse feeding, forms and perforation skip, graphics (`ESC G`, `ESC S`, `ESC g`, `ESC V`) in every
pitch, custom characters, `ESC R`, CTRL-X and `ESC c`. Its DIP switches are `ImageWriter2Switches`.
With the hardware handshake its DTR goes false while it is deselected (p.193); the model says so
through `IPrinterOnLine`, `PortPrinter.IsReady` follows it, and the SCC printer line drives CTS from
it. What the manual leaves open, text in the proportional pitches, MouseText and colour fail loudly
(BUGS.md, ImageWriter II row).

**Character ROM: NOT FOUND.** No dump of the ImageWriter II's firmware or character ROM was found
(searched 2026-11-18: a web search for an ImageWriter II ROM or font dump found only fonts drawn by
hand after printouts, not read from the printer). Its text is drawn with the Courier stand-in at the
ImageWriter pitch, and the printer window says so. Appendix C (p.153-182) draws every character of
the draft, correspondence and NLQ fonts dot by dot; building those in is open work. Graphics and
custom characters are drawn as real dots.

### HP LaserJet II (`LaserJet2Printer`)

Built from the HP LaserJet series II Printer Technical Reference Manual, part 33440-90905 (First
Edition May 1987, the August 1989 printing scanned by bitsavers), downloaded from the Internet
Archive item `bitsavers_hpprinterl090905HPLaserJetseriesIITechnicalReferen_9225175`
(<https://archive.org/details/bitsavers_hpprinterl090905HPLaserJetseriesIITechnicalReferen_9225175>).
Every command in the code cites its page in that manual. Three more documents were read for single
points, each named where it is used:

- the HP PCL 5 Printer Language Technical Reference Manual, as the chapter files of
  `ftp://ftp.icm.edu.pl/packages/lprng/RESOURCES/HP/PCLTecRf.zip` (the files carry no part
  number); used only to compare, never as the authority for the LaserJet II;
- the HP PCL 5 Comparison Guide, part 5961-0702: note 1 of Table 2-7 says the series II ignores a
  typeface number above 255;
- HP's "The PCL Implementor's Guide", version 6.0 (May 1995), downloaded from
  <https://pic.hallikainen.org/techref/printer/pbpclimp.pdf> (found 2026-11-17). Its "DEVICE NOTE"
  paragraphs say how each LaserJet model differs. Section 8.1 ("CAP for Text") and its figure
  "Negative Left Offset (Side Bearing)" show a soft font character whose dots start left of the
  reference point and of the character cell, and the LaserJet II device note on the character
  descriptor's left offset says only that a value outside -4200 to 4200 discards the character.
  So such characters are printed; Windows 3.11's HPPCL driver sends five of them in the Write job.

Saved 2026-11-17 for later work and not yet cited by the code: the LaserJet IID Printer Technical
Reference Manual, part 33447-90905 (October 1988), and the LaserJet III Printer Technical Reference
Manual, part 33449-90903 (March 1990), from the bitsavers mirror at
`ftp.mirrorservice.org/sites/www.bitsavers.org/pdf/hp/printer/laserjet/series_II/` and `series_III/`.
Every manual named in this section is kept outside the repository in the media root's
`Machines/Printers/Manuals` folder.

**Internal font ROM: NOT FOUND.** No dump of the LaserJet II's own fonts (Courier 10, Courier Bold
10, Line Printer 16.66, Table 8-5 p.8-18) was found (searched 2026-11-16). Places searched, none of
which has one:

- web searches for a LaserJet II firmware or font ROM dump;
- pagetable.com, "PostScript Cartridge for HP LaserJet" and the page at
  <https://www.pagetable.com/?p=1850>: dumps of PostScript cartridges only, and the author asks
  whether anyone has ever dumped a LaserJet's own ROMs;
- the cctalk mailing list thread "ISO Laserjet I/II/III firmware" (August 2021): no image;
- the bitsavers `bits/HP` folder: no LaserJet files found;
- the Internet Archive search "laserjet II rom": only driver collections;
- the hoard-of-bitfonts collection on GitHub: HP terminal and instrument fonts, no LaserJet font;
- the abzman rom-dumps repository on GitHub: no HP printer files.

So text in the internal fonts is drawn with a Courier stand-in, sized to the font's pitch, and the
font names say which LaserJet II font it stands for. Soft fonts (downloaded by the guest), raster
graphics and rules are drawn as real dots. If a real dump turns up, it will be loaded like any
other ROM and this section will say where it came from.

**Test files.**

- In the repository, `tests/TestData/gs-ljetplus-3page.pcl` and `gs-ljet2p-3page.pcl`: our own
  three-page PostScript test page printed to file by Ghostscript with its `ljetplus` and `ljet2p`
  devices. The page and the output are ours; no outside licence applies.
- Kept OUTSIDE the repository (in the media root, `Machines/Printers/TestFiles/PCL`), read only by
  tests marked `[Explicit]` that fail when the files are missing:
  - the nine CJet sample files, from the cjet 0.8.9 source, `samples/` folder
    (<https://sources.debian.org/src/cjet/0.8.9-11/samples/>), copyright 1995 Michael Huijsmans,
    GPL version 2 or later, which cannot be mixed into this MIT repository; `legalp.pcl` has
    SHA-256 `9123f96be0105956e68ebddbdbe2ea2b10ee60fafcb74eb9203aad6dac3fd7c2`;
  - `testfile.pcl` from <https://www.cups.org/test/testfile.pcl>, no licence stated with the file;
    SHA-256 `5900cb0eeefe1fd36993758d565d7d0df8adf0cee41abb5a6c509048220cae22`.

## License

MIT License — see [LICENSE](LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Abstractions
```

## Usage

```csharp
using RetroCore.Abstractions;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Abstractions/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Abstractions/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Abstractions/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Controller ports

The `Controllers` namespace is the shared controller code: game pad states with one sign rule (Y negative is up), the pad inbox, controller ports and their list, the mapping of a pad or the keyboard joystick onto a port, the `machine.controller.setup` and `machine.controller.keyboard` settings, the router a program runs once per frame, and the keeper that gives a machine its saved settings. `AnalogInput` is the one analog conversion every machine uses: a stick position to a resistance or a voltage, a resistance to a timer's time, a voltage to a converter's count. See `src/docs/architecture/controller-input-design.md`.

Virtual pads (`VirtualGamepads`) are pads only commands move. They go into the same pad inbox the SDL reader writes, take the lowest free pad number and are used by a port like any pad (`source=padN`), so a test or an MCP client can move a machine's joystick with no pad plugged in.
