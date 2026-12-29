# RetroCore.Machines.PCXT

**First start:** [the machine's help](src/Help/Pcxt/about.md) has the ROM files, disks, operating systems, network. In the
program: `machine.help pcxt`.

The IBM PC/XT-class machine: the Intel 8086 CPU with the 8259 PIC, 8253 PIT, 8255
PPI, 8237A DMA, a uPD765 floppy controller, the PC speaker and a POST diagnostic port on the
board, and the display on an ISA card (CGA or MDA). The status and the open work are in
`TODO.md`. This is the PC/XT (machine pcxt).

## BIOS choice

One machine, several BIOSes: the `bios` option (a dropdown in the settings window; on any
host's command line or as a line of an .ini script `--bios=<choice>`; `machine.options` lists
it with its help text). Changing it resets the machine.

| `--bios=` | BIOS | Files (in `PCXT/ROMs` or any folder under it) |
|---|---|---|
| `ibm-1986-05` (default) | IBM 5160 BIOS of 05/09/86 | `BIOS_5160_09MAY86_U19_62X0819_68X4370_27256_F000.BIN` (chip U19, F0000h) and `BIOS_5160_09MAY86_U18_59X7268_62X0890_27256_F800.BIN` (chip U18, F8000h) |
| `ibm-1986-01` | IBM 5160 BIOS of 01/10/86 | `BIOS_5160_10JAN86_U19_62X0854_27256_F000.BIN`, `BIOS_5160_10JAN86_U18_62X0851_27256_F800.BIN` |
| `ibm-1982` | IBM 5160 BIOS of 11/08/82 | `BIOS_5160_08NOV82_U19_5000027_27256.BIN` (the 8 KB chip repeated four times), `BIOS_5160_08NOV82_U18_1501512.BIN` |
| `glabios` | GLaBIOS 0.4.1 | `glabios.rom` (8 KB, FE000h) |
| `turbo-xt` | Turbo XT BIOS 3.1 | `pcxtbios.rom` or `_alt_turbo-xt-bios.bin` (8 KB, FE000h) |
| `own` | your own file | `bios.rom`, or `--rom:bios=PATH` (8, 32 or 64 KB, ending at FFFFFh); the older `--bios=PATH` gives the same |

The IBM files are the minuszerodegrees.net dumps (`docs/pc-xt-machine-plan.md`,
section 3.2); each slot takes only the file with its MD5 sum, so a wrong chip is refused by
name. A BIOS with a chip missing leaves the BIOS window empty (FFh) and the ROM report names
the missing file. Each BIOS has a start-up test that reads its text from the screen and counts
the lit pixels the display card draws (`XtBiosChoiceTests`, Explicit).

## Display cards

The two IBM display adapters are ISA cards in the shared card package
(`RetroCore.Devices.Isa`, `IbmPcDisplayCard.cs`), so the PC/AT can take them too:
`cga` (Color/Graphics Monitor Adapter, ports 3D0h-3DFh, 16 KB buffer at B8000h) and `mda`
(Monochrome Display and Printer Adapter, ports 3B0h-3BFh, 4 KB buffer at B0000h). The buffer is
on the card; nothing on the board answers at A0000h-BFFFFh. Both can be fitted at once; the
MDA is then the screen. The display switches (SW5-6) follow the cards. The older setting
`video=mda|cga` is read as a change to the card list (the card goes in place of the other one).

Renamed on 2026-11-19: the machine id was `generic8086`, the package
`RetroCore.Machines.Generic8086`, the class `Generic8086Machine` and the settings
and media folder `Generic8086`. The old id no longer starts anything (`machine.start generic8086`
answers "No machine with id 'generic8086' in the catalogue."). The machine now uses the folder
`PCXT` under the RetroCore machines folder, with its setups in `Setups/pcxt`; files left in an old
`Generic8086` folder (BIOS ROMs, disks, setups) are not seen until they are moved there.

## ISA slots and cards

Eight 8-bit ISA slots on the PC-family base (`RetroCore.Machines.PcFamily`), with the same card
list as the PC/AT: `--isaN=CARD[,JUMPER=VALUE...]` as a machine argument or a line of an .ini
script, `--isaN=empty` to empty a slot, and `isa.slots` / `isa.cards` in `retrocore-cli`. A
16-bit card is refused. The default card list: the CGA card (`cga`) in slot 1, a parallel
printer adapter (`parallel`, 378h, IRQ 7, as on the PC/AT) in slot 5, and the NE1000 network
card (`ne1000`) in slot 6 at 320h on IRQ 3 (300h is the XT-IDE adapter's); `--net=` picks the
host network its frames go to. PC-DOS 3.30 with the Crynwr `NE1000.COM` packet driver and
mTCP's ping gets three replies from a test gateway (`XtNe1000Tests`, Explicit).

## Operating systems

| OS | Reaches | Test | Disks (`Machines\PCXT\Media\Disks`) | Page |
|---|---|---|---|---|
| PC-DOS 3.30 | the DOS prompt from the floppy | `BootDiagnosticTests.Keyboard_input_drives_dos_to_command_prompt` | `pcdos330.img` | [pc-dos-3.30.md](../RetroCore.Machines.PCAT/docs/pc-dos-3.30.md) (shared with the PC/AT) |
| QNX 2.15C | boots from the floppy, takes the date, `qnx` logs in, `date` answers; with the Boot Utilities disk in the drive `files` lists its drivers and commands | `XtQnx2Tests.Qnx215c_BootsFromTheFloppy_LogsIn_AndRunsCommands` | `qnx-2.15c-boot.img`, `qnx-2.15c-bootutil.img` | [qnx-2.md](../RetroCore.Machines.PCAT/docs/qnx-2.md) (shared with the PC/AT) |
| CP/M-86 1.10 (PC/XT build, 320 KB) | boots to `A>`, `DIR`, `STAT`, `PIP` copies STAT.CMD to a blank disk in B:, `B:STAT` runs | `XtCpm86Tests.Cpm86_PcXt320k_Boots_ListsTheDisk_AndCopiesToB` | `cpm86-1.10-pcxt-320k.img` | [docs/cpm-86.md](docs/cpm-86.md) |
| CP/M-86 1.10 (PC build, 160 KB) | boots to `A>`, `DIR`, `STAT` | `XtCpm86Tests.Cpm86_Pc160k_Boots_ListsTheDisk_AndShowsFreeSpace` | `cpm86-1.10-pc-160k.img` | [docs/cpm-86.md](docs/cpm-86.md) |

No OS starts from the XT's hard disk yet (TODO.md).

## Setups

A setup is a saved, named version of the machine: its settings, its cards and the disks in its
drives. This package has four, in `setups/pcxt/<setup name>/setup.json`:

| Setup | Page | What it starts | Disks | Cards and settings |
|---|---|---|---|---|
| PC-DOS 3.30 | [pc-dos-3.30.md](../RetroCore.Machines.PCAT/docs/pc-dos-3.30.md) | PC-DOS 3.30 from the 360 KB floppy | A: `pcdos330.img` | the standard cards (CGA in slot 1, printer port in slot 5, the NE1000 network card at 320h, IRQ 3, in slot 6); the default BIOS |
| QNX 2.15C | [qnx-2.md](../RetroCore.Machines.PCAT/docs/qnx-2.md) | QNX 2.15C from its boot floppy, the Boot Utilities disk in B: | A: `qnx-2.15c-boot.img`, B: `qnx-2.15c-bootutil.img` | the standard cards; the default BIOS |
| CP-M-86 1.10 - PC-XT 320K | [cpm-86.md](docs/cpm-86.md) | CP/M-86 1.10 for the PC and XT from its 320 KB floppy | A: `cpm86-1.10-pcxt-320k.img` | the standard cards (no hard-disk card: these CP/M builds stop if one is fitted); the default BIOS |
| CP-M-86 1.10 - PC 160K | [cpm-86.md](docs/cpm-86.md) | CP/M-86 1.10 for the IBM PC from its 160 KB floppy | A: `cpm86-1.10-pc-160k.img` | the same |

The PC-DOS and QNX pages are in the PC/AT package's docs folder and have a PC/XT row; the CP/M-86 page is in this package (`docs/cpm-86.md`); what was tested on the
XT is in the table above ("Operating systems") and on those pages.

**How to pick one.** In the desktop app: open the machine's settings window, go to the Setups
tab, pick the setup and load it; the machine gets it when it starts again. In the console:
`machine.setup.list`, `machine.setup.show "<name>"`, `machine.setup.load "<name>" --restart`.
These list the setups in your own `Setups/pcxt/` folder (under the `PCXT` machine folder). The
package's setups are not copied there by the program today (only the tests call that copy), so
if one is missing, copy its folder from this package's `setups/pcxt/` there yourself.

**The disks.** The setups name the images in `Machines\PCXT\Media\Disks` by their plain names and
put them in read-only, so nothing a setup does changes them, and the tests use the same files.
No setup has a hard disk, so there is nothing to reset. A hard disk image a test uses would
have a name starting with `unittest-`, beside a plain-named copy for your own use, as on the
PC/AT (see the PC/AT [setups](../RetroCore.Machines.PCAT/docs/README.md#setups-every-one-by-board));
the XT tests open no hard disk image from the XT media folder today. The one XT hard disk
diagnostic (`BootDiagnosticTests`) runs on a temporary copy of the PC/AT's `unittest-hd10.img`.

**BIOS settings.** None to make: the XT has no BIOS setup program and no battery-backed
settings. The BIOS itself is a machine setting (see "BIOS choice"); all four setups leave it at the
default.

## ROMs

No ROM is in the repository: the user supplies both, in the `PCXT/ROMs` folder under the
RetroCore machines folder (or with `--rom:<slot>=PATH`). The machine goes by name and size; it
checks no checksum. Checksums below are of the user's files, measured 2026-11-16.

| Slot | What it is | File (other names accepted) | Size | MD5 | SHA-1 | Where it came from | Licence |
|---|---|---|---|---|---|---|---|
| `glabios` | GLaBIOS 0.4.1 (09/12/25), at FE000h; used with `bios=glabios` | `glabios.rom` (`GLABIOS.ROM`; 8 KB) | 8,192 | `aa299bae8671d0cb4fe55595062af6cf` | `e832d816debd448e94983916eb16e00fab18bac5` | built from the GLaBIOS source, <https://github.com/640-KB/GLaBIOS> (`src/GLABIOS.ASM`) by the user; it is not a release download | GPL version 3 (which is why it is not shipped in this MIT package) |
| `ibm-1986-05-u19`, `-u18`, `ibm-1986-01-u19`, `-u18`, `ibm-1982-u19`, `-u18` | IBM's 5160 BIOS chips (see "BIOS choice") | the file names in the table above | 32,768 each | U19 05/09/86 `df9f29de490d7f269a6405df1fed69b7`, U18 05/09/86 `9696472098999c02217bf922786c1f4a`, U19 01/10/86 `f051b4bbc3b60c3a14df94a0e4ee720f`, U18 01/10/86 `fd9ff9cbe0a8f154746ccb0a33f6d3e7`, U19 11/08/82 `e816a89768a1bf4b8d52b454d5c9d1e1`, U18 11/08/82 `1a2ac1ae0fe0f7783197e78da8b3126c` | see the plan, section 3.2 (SHA-256) | minuszerodegrees.net, `/bios/BIOS_5160_*.zip` | IBM copyright; never shipped |
| `turbo-xt` | Turbo XT BIOS 3.1 (10/28/2017), at FE000h; used with `bios=turbo-xt` | `pcxtbios.rom` (`PCXTBIOS.ROM`, `_alt_turbo-xt-bios.bin`; 8 KB) | 8,192 | `f9d736cc996c4fcb66d89088b009d0f3` | `5848065f9b40e504c02e6930d3602965b2b1bfad` | built from <https://github.com/virtualxt/pcxtbios> | public domain (that project's `readme.txt`) |
| `bios` | your own BIOS; used with `bios=own` | `bios.rom` (`BIOS.ROM`; 8, 32 or 64 KB) | - | - | - | the user's | - |
| `xtide` | XT-IDE hard-disk option ROM: XTIDE Universal BIOS, "XUB210 (XT) r631 (2025-02-01)"; used only with `--hdd-bios=rom` | `ide_xt.bin` (`xtide.bin`, `idexub.bin`, and upper-case forms; 8, 12 or 16 KB) | 8,192 | `21110ceb683d33154de3c55e7be5190c` | `f7cc6fea4a310666d40e2098d48795208fccc269` | the same bytes as `hdd/xtide/ide_xt.bin` in the 86Box ROM set, <https://github.com/86Box/roms> (named in `TODO.md`); the project's home is <https://www.xtideuniversalbios.org/> | GPL version 2 or later (stated on the project's site) |

One more BIOS file is in the folder under a name no slot uses (only reached by an override):

- `_alt_glabios-dram-refresh.bin` (8,192 bytes, MD5 `fbec8c1bb2115ff6aa723c0daeac7857`, SHA-1
  `bbfb55bda3b772a070bb28643a684d554129dbb3`): reports itself as GLaBIOS 0.4.1, but how it was
  built is **not recorded** (it matches neither the GLaBIOS build above nor any file in the 86Box
  ROM set). Licence: GPL version 3 if it is GLaBIOS.

The MDA and CGA character fonts are in `RetroCore.Chips.Ibm`; see its README.
The character ROM `IBM_5788005_AM9264_1981_CGA_MDA_CARD.BIN` in the ROM folder is not read yet
(`Nuget/BUGS.md`, "PC/XT display cards").

## License

The package code is MIT — see the repository root. That licence does not cover the ROM images.

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\PCXT\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\PCXT\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
