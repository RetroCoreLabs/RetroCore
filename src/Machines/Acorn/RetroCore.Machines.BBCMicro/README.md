# RetroCore.Machines.BBCMicro

**First start:** [the machine's help](src/Help/Bbc/about.md) has the ROM files, disks, tapes. In the program: `machine.help
bbcmicro`.

Acorn **BBC Micro** (Model A / Model B) for the RetroCore emulation framework.

MOS6502 @ 2 MHz, 16 KB (Model A) / 32 KB (Model B) RAM, 16 sideways ROM sockets,
and the SHEILA I/O block driving the machine's custom chips. The Model B boots
**OS 1.20 + BASIC II** to the MODE 7 banner, renders MODE 7 **and the bitmap
MODES 0-6**, takes keyboard input, plays sound, and reads real DFS floppy discs.

## Status

| Area | State |
|---|---|
| Boot | ✅ Model B boots OS 1.20 + BASIC II to `BBC Computer 32K` (MODE 7) |
| Display | ✅ Composite output: SAA5050 teletext (MODE 7) + Video ULA bitmap MODES 0-6 → host framebuffer (`IGraphicsMachine`) |
| Bitmap modes 0-6 | ✅ Video ULA (`$FE20`/`$FE21`) + CRTC-driven renderer; 16-colour palette + flash |
| Keyboard | ✅ Scanned 10×8 matrix, CA2 auto-scan interrupt, typed text echoes |
| Joystick | ✅ Analogue (uPD7002 ADC `$FEC0`, on the Master `$FE18`, 4 channels) + 2 fire buttons (VIA PB4/PB5), via the shared controller ports |
| Sound | ✅ SN76489 via the system-VIA sound latch → mixer (`IAudioMachine`) |
| Cassette | ✅ UEF tape through the MC6850 ACIA |
| Floppy / DFS | ✅ Acorn 1770 (WD1770), single + double-sided (`.dsd`/`.adl`, `*DRIVE 2`); `*DISC` + `*CAT` read a real `.ssd` (Exile) |
| Cartridge | ✅ sideways `.rom` insert (`ICartridgeMachine`) |
| Econet | ✅ 68B54 ADLC (`$FEA0`) → frame-routed `EconetBus` (+ AUN/UDP transport); Econet raises **NMI** via INTON/INTOFF. The Model B client is **DNFS** (`*NET` registers + `*HELP` lists NFS); ANFS is the Master ROM. HLE file server still to build |
| Printer port | ✅ Centronics printer on port A of the user VIA (strobe CA2, ACK CA1) on the Model B, both B+ models and the Master 128 (B+ and Master since 2026-11-18); port `parallel` on the Printers tab. The Model A has no user VIA, so no printer port |

## Chips

| Subsystem | Chip | Package |
|---|---|---|
| CPU | MOS6502 (NMOS) | `CPU.MOS6502` |
| Video timing | HD6845 CRTC | `Chips.Motorola` |
| MODE 7 teletext | SAA5050 | `Chips.Mullard` |
| Bitmap video (MODES 0-6) | Video ULA (VIDPROC) | in-package (`BbcVideoUla`) |
| Analogue joystick | uPD7002 ADC | in-package (`Upd7002Adc`) |
| System + User I/O | 2× MOS6522 VIA | `Chips.MOS` |
| Sound | SN76489 PSG | `Chips.TexasInstruments` |
| Cassette / RS-423 | MC6850 ACIA | `Chips.Motorola` |
| DFS floppy | Acorn 1770 (WD17XX) | `Chips.WesternDigital` |

The Video ULA + the composite display (`BbcVideoOutput`, the single `IDisplayChip`
the host pulls) live in this package — they are Acorn-custom and BBC-specific rather
than catalogue parts; they can be promoted to a shared package when the Model B+ /
Master successors arrive.

## How it fits together

Built on the canonical `SystemBus` + `MachineBuilder`. The CPU sees a flat 64 KB
space; the **SHEILA** dispatcher at `$FE00-$FEFF` fans I/O out to the chips above.
16 sideways ROM sockets at `$8000-$BFFF` are selected by ROMSEL (`$FE30`).
Interrupts: the two VIAs + ACIA wire-OR onto **IRQ**; the floppy /INTRQ + /DRQ
**and the Econet ADLC** wire-OR onto **NMI** (no floppy DMA — the NMI handler moves
each byte). The Econet NMI is masked by the INTON (`$FE20`) / INTOFF (`$FE18`)
flip-flop, so turning INTON on with the ADLC IRQ pending fires a delayed NMI.

See **[`ARCHITECTURE.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Acorn/RetroCore.Machines.BBCMicro/ARCHITECTURE.md)** for full diagrams (memory map, SHEILA
decode, interrupt topology, keyboard scan, run loop).

## ROMs

No copyrighted ROMs ship in the package. Drop OS / BASIC / DFS / ADFS / Econet ROMs
into the machine's `ROMs/` folder (under `<MyDocuments>/RetroCore/Machines/BBCMicro/`);
the RomManager resolves them by filename + size. **The DFS ROM must be a Model B Acorn
1770 DFS** (drives the WD1770 at `$FE80/$FE84`) — the Master 128 DFS uses
`$FE24/$FE28` and will not work on a Model B. Disc filing system is selected with
**`*DISC`**.

ROM choice is **machine-type-specific** (matching BeebEm's `Roms.cfg`): the Model A/B
Econet client is **DNFS** (`dnfs.rom`, the `nfs` slot — `*NET` / `*I AM`); **ANFS**
(`anfs.rom`, the `anfs` slot) is a Master-128 ROM and de-registers itself on a Model B,
so it is loaded only for the Master variant. See the machine-home `README.md` for the
full ROM table and download links.

### Every ROM, with checksums and sources

The user supplies every file; all variants read the `BBCMicro/ROMs` folder under the RetroCore
machines folder (or `--rom:<slot>=PATH`). The machine goes by name and size; it checks no checksum.
Checksums are of the user's files, measured 2026-11-16. Unless a row says otherwise, each file has the same bytes
as the file named in the row in the ROM folders (`BBC`, `BPLUS`, `M128`) of the `UserData/BeebFile`
folder of <https://github.com/stardot/beebem-windows> (compared with a local copy of those files;
the public folders list every name). Where the user's copies were downloaded from is not recorded. Licence of every ROM:
**not known** (Acorn's and Acornsoft's copyright).

Model A / Model B:

| Slot | What it is | File | MD5 | SHA-1 | Where it came from |
|---|---|---|---|---|---|
| `os` | OS 1.20 | `os12.rom` | `0a59a5ba15fe8557b5f7fee32bbd393a` | `0d9bcaf6a393c9ce2359ed700ddb53c232c2c45d` | `BBC/OS12.rom`; also `Emulated.Machines/ROMS/BBC/Os12.rom` in this repository |
| `basic` | BASIC II | `basic2.rom` | `2cc67be4624df4dc66617742571a8e3d` | `4a7393f3a45ea309f744441c16723e2ef447a281` | `BBC/BASIC2.rom`; also `Emulated.Machines/ROMS/BBC/Basic2.rom` |
| `dfs` | Acorn 1770 DFS 2.26 | `dfs.rom` (`dfs_modelb.rom` and `dfs226_bplus.rom` are the same bytes) | `f083f49d6fe66344c650d7e74249cb96` | `cf2ebc422a8d24ec6f1a0320520c38a0e704109a` | `BPLUS/DFS-2.26.rom` |
| `adfs` | ADFS (1.50 or 1.53; `adfs153_reference.rom` is the same bytes) | `adfs.rom` | `ca5b3d96db9756f70f06e69401f286f5` | `7644791afe65766911721088afa4baa81cb32448` | **source not confirmed**: the machine-home README names `ROMS02.zip` of the flaxcottage collection; the zip was not opened, and the bytes match neither ADFS 1.53 file checked (BeebEm `M128/ADFS1-53.rom`, the repository's `ADFS1-53.rom`); a search by checksum found nothing |
| `anfs` | ANFS 4.21 (not loaded on a Model B) | `anfs421.rom` | `03371d224a8f048c129335682434d025` | `563cfb77b46cb12ba924416479a6157e6597eca1` | **source not confirmed**: the machine-home README names `ROMS04.zip` of the flaxcottage collection; the zip was not opened; a search by checksum found nothing |
| `nfs` | DNFS 1.2 (Econet client) | `dnfs.rom` (`DNFS_8271_reference.rom` and `dfs12_8271_INCOMPATIBLE_with_WD1770.rom` are the same bytes) | `5daed103918277e2065dd7e8d23e57a5` | `7e3c536baeae84d6498a14e8405319e01ee78232` | `BBC/DNFS.rom` |

Model B+ 64K and B+ 128K (BASIC II as above):

| Slot | What it is | File | MD5 | SHA-1 | Where it came from |
|---|---|---|---|---|---|
| `os` | B+ MOS | `bpos.rom` | `978370cc7ab8589a137ada34388a6e32` | `d9426dd7454ca199cdef9435daa332cdf405c965` | `BPLUS/B+MOS.rom`; also `Emulated.Machines/ROMS/BBC/ALL/bpos.rom`, whose link file names <https://github.com/mattgodbolt/jsbeeb/tree/master/roms> |
| `dfs` | DFS 2.26 | `dfs226_bplus.rom` | `f083f49d6fe66344c650d7e74249cb96` | `cf2ebc422a8d24ec6f1a0320520c38a0e704109a` | `BPLUS/DFS-2.26.rom` |
| `adfs` | ADFS 1.30 | `adfs130_bplus.rom` | `831ee90ac5d49ba5507252faf0c12536` | `301fd05c475a629c4bec70510d4507256a5b00d8` | `BPLUS/ADFS-1.30.rom` |
| (`dfs`, also accepted) | WDFS | `wdfs_1770_dfs.rom` | `1d250b0242e447e9106e8bfd1f27ea84` | `387d2468c6e1360f5b531784ce95d5f71a50c2b5` | `BBC/wdfs.rom` |

Master 128 (all from the `M128` folder):

| Slot | What it is | File | MD5 | SHA-1 | File name there |
|---|---|---|---|---|---|
| `os` | MOS 3.20 | `mos320_master.rom` | `9087f772447038a00178488b3591347b` | `04d5876999f93fc61a18f172b1fbb3b75db733ac` | `MOS.rom` |
| `basic` | BASIC IV | `basic4_master.rom` | `63a6f43cbf491533cb03ceca2d2728d4` | `c45fd3c0abdcd32b78d2288addd2a777b19e9a1d` | `BASIC4.rom` |
| `dfs` | Master DFS (`dfs224_master_INCOMPATIBLE_FE28.rom` is the same bytes) | `dfs_master.rom` | `865a0f7a5d6f10f48798801bf514d761` | `cff80460954b3b9f75c83bd6a301c45d24d118a6` | `DFS.rom` |
| `adfs` | Master ADFS | `adfs_master.rom` | `10f08b255d6a6e3e888631946b628f1a` | `7557e99be10d81c0395df2dc6c2f8e2f95896c29` | `ADFS.rom` |
| `terminal` | Terminal | `terminal_master.rom` | `7e053353b78b4631c274280931d96f02` | `d990f41a3a0605127083a3cf7a3a676dd30423ef` | `Terminal.rom` |
| `view` | View | `view_master.rom` | `178d09285727d596f8863f94a2fc8dad` | `14820174e8ea802f1ae95186285a4592fd519699` | `View.rom` |
| `edit` | Edit | `edit_master.rom` | `cb3d762eaab6130d1360e1ac575589de` | `96d209441f4cabacf3d4e8e9da68cce918ea923e` | `Edit.rom` |
| `viewsheet` | ViewSheet | `viewsheet_master.rom` | `7d5a80a8ce929d0a0f6ca8626cb9f436` | `b7e85a55f517959912422b02248a03a4d32f6998` | `ViewSheet.rom` |
| `anfs` | ANFS 4.25 | `anfs425_master.rom` | `306cb8ff6622dbfc79dc487ac4e407e1` | `14f75d36ffe9af14aaac42df55b4fe3729ba75cf` | `ANFS-4.25-2201351.rom` |

Each ROM is 16,384 bytes. `dfs09_8k.rom` (DFS 0.9, 8 KB) in the folder is used by no slot.

## Start-up settings of the Master 128

The Master 128 has these settings, in the settings window, with `machine.option NAME VALUE` and as `--NAME=VALUE` at the
start. They count from the next start of the machine.

| Setting | Values | Default | As Acorn delivered it | `*CONFIGURE` |
|---|---|---|---|---|
| `disk-system` | `dfs`, `adfs` | `dfs` | `adfs` | `FILE 9`, `FILE 13` |
| `start-from-disk` | `on`, `off` | `off` | `off` | `BOOT`, `NOBOOT` |
| `capitals` | `shift-small`, `on`, `off` | `shift-small` | `on` | `SHCAPS`, `CAPS`, `NOCAPS` |
| `bell` | `loud`, `quiet` | `loud` | `quiet` | `LOUD`, `QUIET` |
| `screen-mode` | `0` to `7`, `128` to `135` | `7` | `7` | `MODE` |
| `interlace` | `on`, `off` | `on` | `off` | `TV 0,0`, `TV 0,1` |
| `second-processor` | `on`, `off` | `on` | `off` | `TUBE`, `NOTUBE` |
| `printer` | `none`, `parallel`, `serial`, `user`, `network` | `parallel` | `none` | `PRINT 0` to `PRINT 4` |
| `serial-speed` | `75`, `150`, `300`, `1200`, `2400`, `4800`, `9600`, `19200` | `1200` | `1200` | `BAUD 1` to `BAUD 8` |
| `serial-format` | `7e2`, `7o2`, `7e1`, `7o1`, `8n2`, `8n1`, `8e1`, `8o1` | `8n1` | `8n2` | `DATA 0` to `DATA 7` |

The defaults are RetroCore's. Acorn's are in its Application Note 203, "Master Series Configuration Guidelines".

The settings are kept in the battery memory of the machine, which `*CONFIGURE` changes too. A change made with
`*CONFIGURE` stays. A setting is written into the memory only when another value is chosen for it, and then only that one.
The settings window shows what was last chosen there, `*STATUS` in the machine shows what is in the memory.

A second processor and a device on the serial port are not there in RetroCore.

## License

MIT — see the repository root.

## Controller ports

Joysticks: analog controller ports `joystick1` and `joystick2` (the names on the analogue port) through the shared controller code. Until 2026-11-18 they were `joystick0` and `joystick1`; settings saved with those names still load onto the same stick and are saved again with the new names. A single hand-written `.ini` line that names only `joystick1` means the first stick. Each stick is a voltage on two uPD7002 channels, full left / up = Vref (1.8 V), and a conversion takes the time the machine's book gives: 4 ms (8 bits) or 10 ms (10 bits) on the Model A / B (Advanced User Guide, chapter 26), 8 ms or 10 ms on the Master (Master Reference Manual F.4-3). See `src/docs/architecture/controller-input-design.md`.

`machine.screen.text` prints the MODE 7 screen (the SAA5050's 40 x 25 codes as text; nothing in MODES 0-6).

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `RetroCoreTestReports\BBCMicro\Reports\<test name>.md` in the computer's temporary folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Screenshots\` beside `Reports\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
