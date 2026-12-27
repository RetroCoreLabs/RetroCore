# RetroCore.Machines.MacClassic

Apple Macintosh 128K / 512K / Plus / SE machine emulator — MC68000 @ 7.8336 MHz, 128 KB / 512 KB / 1 MB / 4 MB RAM, 512x342 1-bit display, MOS 6522 VIA, Zilog Z8530 SCC, Apple IWM/SWIM1 floppy controller, Apple keyboard (M0110), MacRTC, NCR5380 SCSI host adapter on a shared SCSI bus (Plus / SE; boots System 7 from a hard disk), and a Sony floppy driver stub that talks to the host (patched-ROM path). Built on the canonical SystemBus + MachineBuilder.

![Macintosh Plus, stock ROM, System booted from the floppy through the IWM controller to the Finder desktop](screenshots/macplus-stock-rom-floppy-finder.png)

*Stock (unpatched) Mac Plus ROM, 800K System floppy, real IWM floppy path: the Finder desktop at about 200M instructions (gate `RealRom_MacPlus_StockRom_BootsFloppy_ToFinderDesktop`). This is the default; the machine option `floppy=patched-rom` picks the faster path where the ROM's floppy driver is replaced at load by a small one that reads the disk image through the host.*

## Floppy and hard disk, machine by machine

Status 2026-11-02. The IIci is in its own package (`RetroCore.Machines.MacIIci`); it is listed so the family reads in one grid.

|                          | Mac 128K `mac128` | Mac 512K `mac512` | Mac Plus `macclassic` | Mac SE `macse` | Mac IIci `macIIci` |
|--------------------------|:-----------------:|:-----------------:|:---------------------:|:--------------:|:------------------:|
| **FLOPPY**               |                   |                   |                       |                |                    |
| Drives                   | 2, 400K (2)       | 2, 400K (2)       | 2, 800K               | 2, 800K (1)    | 2, 800K            |
| New disk / swap detected | yes               | yes               | yes                   | yes            | yes                |
| Untouched ROM on the chip | **boots** (2)    | **boots** (2)     | **boots**             | **boots**      | **boots** (5)      |
| Patched ROM (host-served) | n/a (3)          | n/a (3)           | **boots**             | **boots**      | n/a                |
| Default path             | chip              | chip              | chip                  | chip           | chip               |
| **SOUND**                |                   |                   |                       |                |                    |
| Source                   | buffer + PWM (6)  | buffer + PWM (6)  | buffer + PWM (6)      | buffer + PWM (6) | Apple Sound Chip |
| Start-up sound heard     | **beep** (6)      | **beep** (6)      | yes (6)               | yes (6)        | **chord**          |
| **HARD DISK (SCSI)**     |                   |                   |                       |                |                    |
| Controller               | none              | none              | NCR5380, 7 IDs        | NCR5380, 7 IDs | NCR5380, 7 IDs     |
| New disk detected        | -                 | -                 | at power-on (4)       | at power-on (4) | at power-on (4)   |
| Boot from hard disk      | -                 | -                 | **boots** (System 7)  | **boots** (System 7) | **boots** (System 7) |

**boots** = a test in the default suite watches the screen reach the Finder.
(1) internal upper bay + external; the lower-bay select line is modelled, no second internal drive fitted.
(2) System 1.1 (Finder 1.1g) from a 400K floppy, with the machine's own 64 KB ROM (28BA61CE / 28BA4E50). The 400K drive has no speed control of its own: the board reads the low byte of one sound-buffer word per scan line and powers the motor with that pulse train, the ROM sets a speed per track zone and measures it back on the tachometer. That pulse path is modelled (`MacDiskSpeedControl`); the motor's speed for a given pulse width is an assumption anchored on the ROM's two calibration probes, see `Nuget/BUGS.md`.
(3) the 64 KB ROM has no driver header the patch knows, so the 128K and 512K refuse `floppy=patched-rom` and run the chip path only.
The 128K and 512K read 400K single-sided MFS disks only: an 800K image is double-sided HFS, which the real machine answers with "This is not a Macintosh disk: Do you want to initialize it?". The machine says so before the mount (`IStorageMountable.MediaProblem`, answered from the file size): the mount dialog lists only the disks the drive reads ("Fits this drive" chip, on by default; off shows the others greyed with the reason), a browsed or dropped 800K file is refused with the same words, and the mount itself refuses it too with the reason in the log.

A disk taken out through the Storage window's Eject is the real machine's paper-clip eject: the drive reports no disk, but nothing tells the System, and it keeps showing the disk until it next reads that drive (measured 2026-11-02 on a 512K with System 1.1: a minute of guest time after the eject, no drive access, Finder unchanged). To eject the way the Mac expects, drag the disk to the Trash in the Finder; the host follows the drive's eject and empties the slot.
(4) the ROM scans the SCSI bus when the machine starts, as the real one does; a disk mounted while running is not seen by the System.
(6) one 8-bit sample per scan line out of the sound buffer at the top of RAM, pulse-width modulated by the board, volume from VIA port A bits 0-2, on/off from VIA port B bit 7 (`MacCompactSound`, 2026-11-02; facts in `docs/hardware/MAC-COMPACT-SOUND-SPEC-NOTES.md`). Gates in `MacClassicSoundTests`: a square wave written into the buffer comes out at the board's pitch, PB7 mutes, volume 0 is the network's quietest step; the real 512K ROM's start-up beep is heard at 604 Hz (the ROM's 37-word period gives 601.5). It lasts 0.70 s, the forty frames the ROM plays (about 0.66 s on the machine), now that the 68000 core counts cycles (2026-11-03). The Plus and SE ROMs run the same beep routine; their gate is the shared code, not a separate listen. The volume levels are derived from the 128K/512K schematic, not measured (BUGS.md).
(5) System 6.0.7 "System Tools" (800K) to the Finder, and the System 7.0 Install disk to its Installer's welcome dialog (gate `RealRom_BootsFromFloppy_InstallDisk_ReachesTheInstallerWelcome`), screenshots in the MacIIci package. A IIci needs System 6.0.4 or later: the 1986 System Tools disks give a Sad Mac on it, as on the real machine. The Installer bombed with "bad F-Line instruction" until 2026-11-02: the 68881's FMOVEM direction bit was read backwards, so the ROM's SANE pushed its stack 4 bytes instead of 12 (fixed in CPU.MC68K).

Gates: `RealRom_Mac128_StockRom_BootsFloppy_ToFinderDesktop`, `RealRom_Mac512_StockRom_BootsFloppy_ToFinderDesktop`, `RealRom_MacPlus_StockRom_BootsFloppy_ToFinderDesktop`, `RealRom_MacPlus_BootsToFinderDesktop`, `RealRom_MacPlus_BootsFloppy_WithASecondDiskInserted_MountsBothAndEjectsNeither`, `RealRom_MacSE_BootsFloppy_ToFinderDesktop`, `RealRom_MacSE_StockRom_BootsFloppy_ToFinderDesktop`, `RealRom_MacPlus_BootsFromScsiHardDisk_ToFinderDesktop`, `RealRom_MacSE_BootsFromScsiHardDisk_ToFinderDesktop`; IIci: `RealRom_BootsFromFloppy_ToFinderDesktop`, `RealRom_BootsFromScsiHardDisk_ToFinderDesktop` and the `Storage_*` floppy tests.

**Printer port** (2026-11-18): the modem port (SCC channel A) and the printer port (channel B) can each
be a terminal, a serial printer or offered by the machine's shared serial server (`console.mux`, since
2026-11-18): `--modem-port=terminal|shared|printer` and `--printer-port=terminal|shared|printer`,
also as .ini lines, on the Printers tab and as console ports. On the 128K, 512K, Plus and SE.
The printer to choose is the Apple ImageWriter II (`machine.print.setup printer-port model=imagewriter2 pdf=on`),
the printer Mac software writes for; it drops CTS (HSKi) while it is deselected. Test: the real Plus ROM's
`.BOut` driver writes ImageWriter text and a graphics line, checked on the page, in the drawn pixels and
in the PDF (`PlusRom_SerialDriverWrite_ImageWriterCodes_PrintTextAndGraphics`).

## Where the ROMs and the System disks come from

Nothing is bundled. The host looks for ROMs in the Macintosh machine's `ROMs` folder under the RetroCore media root (and in `unsorted` next to it); the loader matches a ROM by the checksum word in its first four bytes, so the file name is free. The names below are the ones the archive ships.

| Machine | ROM file | Checksum | Size | Source |
|---|---|---|---|---|
| Mac 128K | `28BA61CE - Macintosh-128k.ROM` | 28BA61CE | 64 KB | [Macintosh ROM Archive](https://archive.org/details/mac_rom_archive_-_as_of_8-19-2011) on the Internet Archive (one zip, 55 MB, every classic Mac ROM) |
| Mac 512K | `28BA4E50 - Macintosh-512k.ROM` | 28BA4E50 | 64 KB | same archive |
| Mac Plus | `4D1F8172 - MacPlus v3.ROM` | 4D1F8172 | 128 KB | same archive (v1 `4D1EEEE1` and v2 `4D1EEAE1` are there too) |
| Mac SE | `B2E362A8 - Mac SE.ROM` | B2E362A8 | 256 KB | same archive (`B306E171 - Mac SE FDHD.ROM` is there too) |
| Mac SE | `342s0440-b.bin` | - | 1 KB | the ADB transceiver's PIC firmware; the SE ROM needs it next to the ROM. Kept with the Chips.Apple tests (`tests/Harness/Firmware`); where that dump came from is not recorded here |
| Mac IIci | `368CADFE - Mac IIci.ROM` | 368CADFE | 512 KB | same archive |

**ROM checksums and details** (measured 2026-11-16 on the files in the `Macintosh/ROMs` folder
under the RetroCore machines folder; the user supplies every one, none is in the repository, and
the licence of each is not known - they are Apple's copyright):

| File | Size | MD5 | SHA-1 |
|---|---|---|---|
| `28BA61CE - Macintosh-128k.ROM` | 65,536 | `1d7f52d2d490524954f6afce083d9593` | `9d86c883aa09f7ef5f086d9e32330ef85f1bc93b` |
| `28BA4E50 - Macintosh-512k.ROM` | 65,536 | `db7e6d3205a2b48023fba5aa867ac6d6` | `5b1ced181b74cecd3834c49c2a4aa1d7ffe944d7` |
| `4D1F8172 - MacPlus v3.ROM` | 131,072 | `8a41e0754ffd1bb00d8183875c55164c` | `7d2f808a045aa3a1b242764f0e2c7d13e288bf1f` |
| `4D1F8172 - MacPlus v3 PV-patched.ROM` | 131,072 | `99fc2fb49a59b779434e52d3b1ec5aa8` | `ba5c83072d4f953c0547a0c0b1fb945bdd55fa2e` |
| `B2E362A8 - Mac SE.ROM` | 262,144 | `9fb38bdcc0d53d9d380897ee53dc1322` | `58532b7d0d49659fd5228ac334a1b094f0241968` |
| `342s0440-b.bin` | 1,024 | `862b8598cecdbc934658c4cb599a8142` | `4a35a44605073ae6076a0292e2056ee4d938d1bd` |
| `368CADFE - Mac IIci.ROM` | 524,288 | `aaca403bed2b3870b2327b42d298b5a3` | `b54f9d2ed16b63c49ed55adbe4685ebe73eb6e80` |

- The machine reads the `Macintosh` folder only. It takes `.rom` and `.bin` files of the exact size
  for the model and prefers, in order: the right checksum plus the floppy-driver patch bytes, the
  right checksum, a patched file, any file of that size.
- `4D1F8172 - MacPlus v3 PV-patched.ROM` is not a dump. It is, byte for byte, the 128 KB ROM that
  was built into the old (pre-NuGet) Mac emulator of this repository in 2024 (commit `a4e9033e6`,
  file `Emulated.Machines/Apple/Machintosh/ROMChips/MacPlusV3.cs`, whose header names
  <https://www.macintoshrepository.org/17137-macintosh-rom-archive>). Its patch sends the ROM's
  floppy driver to the emulator for disk sectors and turns off the ROM's power-on checksum test.
  Who made this exact file is not recorded. This package applies its own patch to the stock ROM
  as it loads (`CompactMacFloppyDriverRomPatch.cs`), so the file is no longer needed.
- `342s0440-b.bin` (the ADB transceiver chip's firmware, used by the SE and the IIci): its bytes
  match the CRC32 `cffb33eb` named in `Chips.Apple/DOCS/ADB_Transceiver_Protocol.md`, and the code
  that runs it cites the disassembly at <https://github.com/lampmerchant/macseadb88>. Where the
  file itself was downloaded from is **not recorded** (checked this README, the MacIIci README,
  `TODO.md`, the Chips.Apple docs and test folder, and the code comments).
- Not present and not needed by any model: Plus v1 and v2, SE FDHD, Classic. The folder also holds
  `97221136 - Mac II FDHD & IIx & IIcx.ROM` and `420DBFF3 - Quadra 700&900 & PB140&170.ROM` from
  the same archive; no machine here uses them.

System disks, in the machine's `Media/Disks` folder:

| Disk | Size | Boots to | Source |
|---|---|---|---|
| `System 1.1g (400K).img` | 400K | the Finder on a 128K/512K | Internet Archive item `mac-system-software-1.1g.-7z`, file `System Disk.img` |
| `System 1.0 Finder 1.0 System Disk (400K).img` | 400K | the Finder on a 128K/512K (the January 1984 System 0.97 and Finder 1.0) | Internet Archive item `apple-mac-os-system-1.0-.-97-finder-1.0-macintosh-system-disk-jan-1984-3.5-400k`, file `System Disk.img` |
| `System 2.0 Finder 4.1 System Disk (400K).img` | 400K | System 2.0's MiniFinder (its launcher screen; press Finder to reach the desktop) on a 128K/512K | Internet Archive item `apple-mac-os-system-2.0-finder-4.1-macintosh-system-disk-apr-1985-3.5-400k`, file `System Disk.img` |
| `System 2.0 System Tools Finder 4.x update (400K).img` | 400K | the Finder (4.1) on a 128K/512K | same item, file `System Tools Finder 4.x update.img` |
| `MacWrite 2 (400K).img`, `MacPaint 2 (400K).img`, `Pyramid of Peril v1 (400K).img` | 400K | the Finder (MacWrite, MacPaint) and the Pyramid of Peril game on a 128K/512K | same item, files `Disk_Write_2.dsk`, `Paint_2.dsk`, `Pyramid_of_Peril_v1.dsk` |
| `Macintosh Guided Tour System 0.85 (400K).img` | 400K | the Guided Tour of Macintosh (the tour program, not the Finder) on a 128K/512K | Internet Archive item `apple-mac-os-system-0.85-finder-1.0-guided-tour-mac-128k-jan-1984-3.5-400k`, file `Macintosh Guided Tour.img` |
| `System 2.1 HD20 Startup diagnostic (400K).img` | 400K | RenéDiag, Apple's HD20 service program, not the Finder | Internet Archive item `apple-mac-os-system-2.1-finder-5.0-hd-20-startup-sep-1985-3.5-400k.-7z` |
| `System 6.0.7 System Tools.img` | 800K | the Finder on a IIci (needs 6.0.4 or later); also boots the Plus and SE | Internet Archive item `mac-system-software-6.0.7.7z` |
| `SystemTools.img`, `SystemToolsPlus.img` | 800K | the Finder on a Plus/SE (Finder 5.1 / 5.3, 1986; a Sad Mac on a IIci) | were on this box before the catalogue; origin not recorded |
| `System 7.0 Install 1.img` | 800K | System 7's Installer (welcome dialog) on a IIci, Plus and SE | was on this box; origin not recorded. The 7.0.1 set on the Internet Archive (`mac-system-software-7.0.1.7z`) is 1.44 MB high-density, which the 800K drive model cannot read |

Every 400K disk above was booted on a 512K with its own ROM and the screen saved (diagnostic `Diag_Mac512_BootsThis400KDisk`, run by name) before it went into this table, 2026-11-02. The archive's `.dc42` and `.image` files are Disk Copy 4.2 images (419,284 bytes) and are not raw sectors; only the 409,600-byte `.img`/`.dsk` files were taken.

**Start-up scripts are one per machine.** The host runs `startup-<machine id>.cli` from the Macintosh folder when that machine starts (`startup-mac128.cli`, `startup-mac512.cli`, `startup-macclassic.cli`, `startup-macse.cli`; the IIci has `startup-macIIci.cli`), so the 128K and 512K can mount a 400K System disk while the Plus and SE mount System 7 and a SCSI disk. There is no shared script: one that mounted a System 7 floppy into every model gave the 512K a Sad Mac at every start.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.MacClassic.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.MacClassic
```

## Usage

```csharp
using RetroCore.Machines.MacClassic;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.MacClassic/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.MacClassic/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.MacClassic/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\Macintosh\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\Macintosh\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
