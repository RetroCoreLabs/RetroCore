# RetroCore.Machines.Sun4m

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Machines.Sun4m/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

The SPARCstation 4, 5, 10, 20 and LX run their own Sun boot PROMs and start SunOS 4.1.4 from a hard
disk to a login (`Sun4mSunOsFromDiskTests`, on request only).

**To set up a new machine and install SunOS on it, follow [INSTALL-SUNOS.md](../INSTALL-SUNOS.md):** the
ROM files, a new disk, the CD, the settings memory (NVRAM), the installation and the first login, step
by step.

**Network** (telnet, ftp, the internet, the real network): [NETWORK.md](../NETWORK.md).

The real SPARCstation 10 and 20 have a cgfourteen screen on their board, which is not built yet. Until it
is, a new machine has a TurboGX+ card in SBus slot 0 as its screen.

**Screen cards.** Every free SBus slot is a setting, `slot0` to `slot3`, with the values `empty`, `cgthree` and
`turbogx+`. Each card is a screen of its own with its own tab. `slot0=empty` on the SPARCstation 10 and 20 leaves
no screen: the text then comes on Terminal 1 (ttya), and the keyboard is still the Sun keyboard of the Display tab.

| Machine | Slots for a card | A new machine has |
|---|---|---|
| SPARCstation LX | `slot0`, `slot1` | the GX on the board |
| SPARCstation 4 | `slot0` | the TCX on the board |
| SPARCstation 5 | `slot1`, `slot2`, `slot3` | a TurboGX+ in slot 1 |
| SPARCstation 10, 20 | `slot0` to `slot3` | a TurboGX+ in slot 0 |

A card needs its own ROM file in the ROMs folder: `sunw,501-2253.bin` (TurboGX+) or `sunw,501-1415.bin`
(cgthree). Without the file the card is refused, with the file's name.

Sun-4m family emulator covering SPARCstation 5 / 4 / 10 / 20 / LX /
Classic. The LX and the Classic share the microSPARC board (`Sun4mMicroSparcMachine`), the
SS5 and SS4 the microSPARC-II board (`Sun4mMicroSparc2Machine`); `Sun4mMachine` covers the SS10 and the
SS20, and by itself "Sun-4m with OpenBIOS" (id `sun4m`), a board of no real Sun that OpenBIOS needs. The Classic is
not tested yet, no boot ROM found: without its own PROM (`classic.bin`) the machine shows the missing-ROM
notice. It has no screen yet.

## What works today

- Every model constructs cleanly.
- The board is put together with `MachineBuilder`: SPARC v8 CPU, RAM, boot PROM, two Z8530 serial
  chips (keyboard and mouse; ttya and ttyb), NCR 53C90 SCSI, AMD Am7990 LANCE and an MK48T08 with the
  settings, the ID PROM and the clock.
- Screens: the GX of the LX board, the TCX of the SPARCstation 4 board, and a TurboGX+ card in the
  SPARCstation 5, 10 and 20. "Sun-4m with OpenBIOS" has a cgthree card.
- SRMMU 3-level v8 walk, 36-bit physical addresses (PA bits 35:32
  emitted via `space` output of `IAddressTranslator` so the
  `fw_cfg` device at PA `0xD0000_0510` routes correctly).
- IOMMU, SLAVIO interrupt controller / timer / misc — all
  bus-installed in both flat-bus and `Space(0)` surfaces.
- The `fw_cfg` virtual device at ASI `0x2D` (entry.S path) **and**
  at PA `0xD0000_0510` (C-code MMU-mapped path).
- **"Sun-4m with OpenBIOS"** comes to the OpenBIOS banner and its `0 >` prompt, and typing works there.
  OpenBIOS cannot start SunOS 4.1.4.
- **Host keyboard → SCC0 channel A** scan-code path via
  `SunKeyboardMapper` + `IInputMachine.KeyDown/KeyUp`. F11 is the L1
  (Stop) key (F12 is reserved by retrocore-cli's overlay toggle);
  F1..F10 → L2..L10.
- **NVRAM settings for OpenBIOS** (the entry with OpenBIOS only), set by default:
  `input-device=keyboard`, `output-device=screen`. Pass
  `prom-env=…` via `machine.start --args` to add more.
- **Sound on the LX, SPARCstation 10 and 20**: `cat file.au > /dev/audio` plays, and `/dev/audio` records from the
  computer's microphone or line input when one is given to the machine. SunOS 4.1.4 takes u-law and A-law at 8000 Hz
  mono only, and 16-bit samples, mono or stereo, from 5.5 to 48 kHz; it answers other kinds with "Invalid argument".
  - Tried with SunOS on the LX, every sample compared: playing u-law, A-law and 16 bits at 8 to 48 kHz, playing after
    `reboot`, a second program that waits for the first, and recording u-law at 8 kHz and 16-bit stereo at 44.1 kHz.
  - Tried on the 10: playing u-law, and recording it at 8 kHz. Recording 16-bit stereo at 44.1 kHz on the 10 lost
    samples or put them in the wrong place in the one run so far.
  - Not tried: a play stopped in the middle, and SunOS sound on the 20.
- **SCSI disks and a CD-ROM** on targets 0 to 6, slot `scsi0`: mounted and made in the Disks window, or
  with `machine.mount` and `machine.newdisk`.
- **Settings memory** (NVRAM): each machine keeps its settings in a file of its own.
- **Printer port** (2026-11-18): the LX, Classic, SS-5, SS-10 and SS-20 have a Centronics printer on
  the parallel port of the DMA2 chip, fed by DMA and by programmed I/O; it is port `parallel` on
  the Printers tab, before ttyb (which can also be set to printer, or to `shared` for the machine's shared serial server). DMA to memory, the P-FIFO
  prefetch and memory clear are not built and fail loudly.

## Screenshots

These pictures are written by the unit tests, not by hand. A boot-screen test saves the
guest's own frame (taken from the emulated display chip, never from the host screen),
measures it, and copies it into [`screenshots/`](https://github.com/RetroCoreLabs/RetroCore/tree/main/src/Machines/Sun/RetroCore.Machines.Sun4m/screenshots) only when it passes. A black,
blank or one-colour screen fails and leaves the old picture in place. Run the test again and
the picture is updated.

**SPARCstation 5 on its own PROM, at `ok` on the TurboGX+ card** - written by
`Sun4mSs5CardTests.SunProm_DrawsOnTheCard_AndTakesTypedTextAtOk` (run by name, about four minutes):

![SPARCstation 5 at ok on the TurboGX+ card](./screenshots/ss5-turbogxplus-ok.png)

**SPARCstation 10 and 20 on their own PROMs, at `ok` on the TurboGX+ card** - written by
`Sun4mScreenCardTests.ANewMachine_ShowsThePromsPicture`:

![SPARCstation 10 at ok on the TurboGX+ card](./screenshots/ss10-turbogxplus-ok.png)

![SPARCstation 20 at ok on the TurboGX+ card](./screenshots/ss20-turbogxplus-ok.png)

**SunView of SunOS 4.1.4 on the SPARCstation 10 and 20, with the pointer moved by the mouse** - written by
`Sun4mSunOsFromDiskTests.SunView_ThePointerFollowsAHand` (run by name, about six minutes a model):

![SunView on the SPARCstation 10](./screenshots/ss10-sunview-pointer.png)

![SunView on the SPARCstation 20](./screenshots/ss20-sunview-pointer.png)

**OpenBIOS, at the `0 >` prompt** - written by
`Sun4mDisplayDiagnosticTests.SS5_FullDisplayChain_FromBootToHostFramebuffer`:

![SPARCstation 5 OpenBIOS boot screen](./screenshots/ss5-openbios-boot.png)

## The SPARCstation 10 and 20

- Both boards run on their own SuperSPARC map (the
  SLAVIO and DMA2 parts at the addresses of the real machines' OpenBoot device trees, the
  MBus-to-SBus bridge with IOMMU translation). The SuperSPARC on-chip cache tag and data
  arrays, the store buffer and the ACTION register are built from the Viking manual, as their
  diagnostic alternate spaces show them (`SuperSparcCaches`, `SuperSparcStoreBuffer`), and so is
  the cached load, store and fetch path on those arrays (`SuperSparcCachePath`). The memory
  controller (EMC / SMC at PA 0xF_00000000), the empty SIMM slots, the bridge fault registers,
  the power register and, on the SS20, the SX soft reset are built (some values are not
  confirmed by a Sun document), and so are the SBus in space 0xE and the
  on-board DBRI. The NVRAM keeps its contents between runs (`ss10-mk48t08.bin` /
  `ss20-mk48t08.bin` in the Sun4m Nvram folder; every other model has its own file there too), so "Incorrect configuration checksum" appears
  only at the first power-on, as on a real machine with a new battery. Both PROMs find
  the TurboGX+ card in SBus slot 0 and slots 1 to 3 empty, print their banner on the card (on ttya
  without it), test memory and then wait for the network. L1-A (F11 and A) brings the `ok` prompt. The first start sets `diag-switch?` to true, as
  a real machine with an empty NVRAM does, so the next starts run the PROM's whole self test first, which
  passes. `setenv diag-switch? false` at `ok` leaves it out, and the machine then starts from its disk.

## Machine options (surfaced via `machine.info sun4m`)

| Option      | Default     | Values                | Purpose |
|-------------|-------------|-----------------------|---------|
| `display`   | `1024x768`  | `1024x768 \| off`     | Framebuffer resolution / disable. |
| `display` (SS10, SS20) | `cgsix` | `cgsix \| none` | The TurboGX+ card, or no screen. |
| `jit` (SS10, SS20) | `auto` | `auto \| true \| false` | Run the CPU's instructions as generated x86-64 code. The machine runs the same with it off, only slower. `auto` is on for x86-64 Linux and off for Windows, where it has not been tried yet; `true` switches it on there. macOS, ARM64 and a computer that gives no memory for code always run without it. |
| `ram`       | `32`        | `16 \| 32 \| 64 \| 128 \| 256` | Main RAM in MB (FW_CFG_RAM_SIZE). |
| `boot`      | `disk`      | `disk \| disk:a \| net \| cdrom` | OBP boot device hint (FW_CFG_BOOT_DEVICE). |
| `prom-env`  | (repeatable)| `K=V`                 | Extra OpenBoot env vars written into the NVRAM CHRP system partition. |

## Sources and references

The documents below are the authority for how this package behaves. Where a
document leaves something open, the code fails loudly; it is never filled with a guess.

### Machine and CPU manuals

- **SPARCclassic Engine OEM Technical Manual**, Sun part 801-3137-10, Parts
  One to Three. The SPARCstation LX and Classic board.
  - Part One, section 5: the three DRAM banks of two SIMMs, 4 MB or 16 MB
    SIMMs, 8 MB to 96 MB (`Sun4mLxMachine` bank layout).
  - Part One, Figures 6-2 to 6-4: the physical address map used by
    `Sun4mLxMachine`.
  - Part Two is the TI microSPARC Reference Guide below.
  - Part Three (Revision A, April 1993), Appendix M: the NCR data sheets
    for the NCR89C100 (MACIO, M.1) and NCR89C105 (SLAVIO, M.2).
- **Texas Instruments TMS390S10 microSPARC Reference Guide**, Revision 02,
  15 December 1992 (Part Two of 801-3137-10). The microSPARC-I CPU, MMU,
  IOMMU, caches and memory controller.
  - Chapter 4: MMU and TLB (Tables 4.1, 4.6, 4.22, 4.23; Figures 4.7, 4.8,
    4.27, 4.28) for `MicroSparcMmu`; IOMMU registers (Table 4.18, Figures
    4.16, 4.21, 4.24, Table 4.19, sections 4.0.6.1 to 4.0.6.10) for
    `Sun4mIommu`.
  - Chapter 5 (data cache) and chapter 6 (instruction cache) for
    `MicroSparcCacheArrays`. Chapter 11 gives the data cache ASI range as
    0x3FF; chapter 5 gives 2 KB, and the LX PROM tests 0 to 0x7FF, so chapter
    5 is followed.
  - Chapter 7: memory controller, Table 7.1 (memory operations), Table 13
    (physical address decode) and section 7.0.2.2 (unused and empty banks) for
    the LX DRAM banks, `MicroSparcEmptyDramBank` and
    `MicroSparcMemoryDataBus`.
  - Table 10.1 (error summary) for the access error and access exception
    traps; Table 11.1 (ASIs) for the LX alternate-space map.
  - An archived copy is on the Internet Archive:
    <https://ia904607.us.archive.org/1/items/SPARCDocs/TMS390S10_microSPARC-Ref.Guide_hocr.html>
    (OCR text; check against the scan).
- **The SPARC Architecture Manual, Version 8.** Reset state, Table 7-1 (trap
  types and priorities: instruction_access_error 0x21, data_access_error
  0x29, against the access exceptions 0x01 and 0x09), section 7.6, and
  Appendix H (the SPARC Reference MMU, used by `Srmmu`).
- **microSPARC-IIep User's Manual**, Sun part 802-7100, April 1997:
  <https://datasheets.chipdb.org/Sun/msIIep-manual-802-7100.pdf>. A different
  chip from the SS-5's microSPARC-II. Read for the MFSR (section 5.9.3, same
  wording as the TI guide) and the TLB (it holds no IOPTEs). It settles
  neither open point, and nothing in this package is built from it.
- **microSPARC-II User's Manual**, Sun Microsystems, Rev 1.1, July 1994. The CPU, MMU, IOMMU, caches and
  memory control of the SPARCstation 5 and 4 (`Sun4mMicroSparc2Machine`).

### I/O chips

- **NCR89C105 Slave I/O (SLAVIO) data sheet** (801-3137-10 Part Three, M.2), Figure 6-11 and Table 6-24:
  the interrupt controller sources and levels, counters and timers, and the
  miscellaneous registers (`Slavio*`).
- **NCR89C100 Master I/O (MACIO) data sheet** (801-3137-10 Part Three, M.1),
  DMA2 "Memory Errors": an IOMMU translation
  failure ends the ESP DMA with D_ERR_PEND (`SunESPBoard`).
- The SCSI controller (NCR 53C90 family), the Ethernet controller (AMD
  Am7990 LANCE), the serial controllers (Zilog Z8530 SCC) and the NVRAM and
  clock (Mostek MK48T08) come from their own chip packages. Their data sheets
  are listed in those packages' READMEs.

### Firmware

- **`lx.bin`**: the Sun OpenBoot PROM of the SPARCstation LX, run by
  `Sun4mLxMachine`.
- **`ss5.bin`**: the Sun OpenBoot PROM of the SPARCstation 5 (OBP 2.15).
- Both come from two public GitHub repositories with identical copies of the
  files they share: <https://github.com/itomato/NeXTSPARC> (`ROMs/SPARC/`)
  and <https://github.com/andarazoroflove/sparc>.
- **`openbios-sparc32`**: the OpenBIOS firmware of the entry "Sun-4m with OpenBIOS".
- Firmware files are loaded from `Machines/Sun4m/ROMs` in the RetroCore data folder and are not part of
  this package.

**Every file, with checksums** (the user's files, measured 2026-11-16; the user supplies all of
them, and the code checks no checksum). PROMs are read from `Sun4m/ROMs`, frame buffer FCode from
`Sun4m/Fcode`, both under the RetroCore machines folder.

| File | Used by | Size | MD5 | SHA-1 | Where it came from | Licence |
|---|---|---|---|---|---|---|
| `lx.bin` | SPARCstation LX (required) | 262,144 | `3e25c8dd05581324492e0b9c128435b6` | `1e7df33ead69120c3dde6cc97a790f990c748df7` | the two GitHub repositories above | not known (NeXTSPARC states "other", the second none) |
| `ss5.bin` | SPARCstation 5 (required) | 262,144 | `6364e9a6f5368e2ecc4e9c1d915a93ae` | `c44e1359b8cc9e01cbfc507c3d9d24fc821324b5` | the same | not known |
| `sunw,501-2253.bin` | the TurboGX+ card in the SPARCstation 5, 10 and 20, Sun 501-2253 (not required; without it they have no screen and use ttya) | 32,768 | `6b43b40d94ea67ef39c2ef5b6ce6e5a7` | `721fc378d4b952b5cbb271e16bd67bc02439efdc` | see the Sun-4c package's `docs/PROM-IMAGES.md`; the same file goes in both machines' ROMs folders | not known |
| `ss4.bin` | SPARCstation 4 (required) | 524,288 | `1e21573908f36f2318a0bc658bd920ca` | `469ed3e5692aa160bf09bb5fc7851df340353d0d` | the same (listed in NeXTSPARC `ROMs/SPARC/` at this size) | not known |
| `ss20_v2.25_rom` | `prom`, the SPARCstation 20 (first choice since 2026-11-17; it comes to its banner and the network start) | 524,288 | `910bd7306fcec38361fc4c3a2be50fa0` | `ee78312069522094950884d5bcb21f691eb6f31e` | the same | not known |
| `ss10_v2.25_rom` | `prom`, the SPARCstation 10 (first choice since 2026-11-17; it comes to its banner and the network start) | 524,288 | `6ff6507deb8badc25d54d76615e0b167` | `db13d85b02f181eb7fce4c38b11996ff64116619` | the same | not known |
| `classic.bin` | SPARCclassic (required) | 262,144 (801-3137-10: one 256 KB boot PROM) | - | - | **not found**; the machine is not tested yet and does not start without it | - |
| `openbios-sparc32` | the entry "Sun-4m with OpenBIOS" (required). Not used by the SS10 and SS20: since 2026-11-17 those boards have the SuperSPARC map that OpenBIOS was not built for, and their PROM slot is required and lists only the real Sun PROM, so without it they show the missing-ROM notice | 382,080 | `8f04b918cf639ee150dae47a231bc4ce` | `cd873f0073ba135a553af15ceb6b07837bf1661a` | downloaded 2026-05-17 from <https://raw.githubusercontent.com/qemu/qemu/master/pc-bios/openbios-sparc32> (recorded with this SHA-1 in the ROM sources list (kept outside this repository)) | GPL version 2 |
| `QEMU,cgthree.bin` (or `cgthree-fcode.bin`) in `Fcode` | the cgthree frame buffer's FCode under OpenBIOS | 850 | `99133378a8a9e141e133773f6d2480b0` | `619b86fb02faf8f682474be3f0653b58015008ba` | **source not recorded** (checked the READMEs, the shared docs and the code comments); a file of this name is in the same QEMU `pc-bios` folder, not compared | not known |
| `QEMU,tcx.bin` in `Fcode` | nothing loads it today | 1,402 | `cc4d512c65fb42a0ac5d0fa38747d310` | `5f1792a73ee47d78b2160191ecb2c92f353f93ad` | source not recorded; the same name is in QEMU `pc-bios`, not compared | not known |

The `ROMs` folder also holds `cpu10.bin`, `cpu24.bin`, `lx564.bin`, `ross225r.bin`, `ss5-170.bin`,
`ss600mp.bin` and `voyager.bin`, all listed in NeXTSPARC `ROMs/SPARC/` at the same sizes; no
model reads them. The ID PROM is not a file: `Sun4mNvramLayout.Seed` writes it into the NVRAM.

## Out of scope

- **Sun-4c** (SS1, SS1+, SS2, IPC, IPX, ELC, SLC). Use
  [`RetroCore.Machines.Sun4c`](https://retrocorelabs.github.io/RetroCore.Machines.Sun4c/).
  Passing a sun4c configId throws.
- Multi-CPU bring-up (SS10 / SS20 second CPU). Listed in `MaxCpus`
  but not wired.

## Package layout

```
src/
    Sun4mMicroSparcMachine.cs board of the LX and the Classic (microSPARC-I)
    Sun4mLxMachine.cs         LX: its GX and DBRI cards
    Sun4mClassicMachine.cs    Classic
    Sun4mMicroSparc2Machine.cs  board of the SS5 and SS4 (microSPARC-II)
    Sun4mSs5Machine.cs        the SS5, with its TurboGX+ card
    Sun4mMachine.cs           SS10, SS20, and the board for OpenBIOS
    Sun4mMachineConfig.cs     variant table + parser
tests/
    Sun4mMachineConfigTests.cs
    Sun4mMachineVariantTests.cs
    Sun4mKeyboardInputTests.cs    host key to Sun key code
    Sun4mScsiStorageTests.cs      scsi0 slot + GetController(id) + 2GB image mount
    Sun4mSunOsFromDiskTests.cs    SunOS from disk to the login, two starts (on request)
    …
README.md     this file
CHANGELOG.md
```

## Installation

```bash
dotnet add package RetroCore.Machines.Sun4m
```

## Usage

```csharp
using RetroCore.Machines.Sun4m;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `RetroCoreTestReports\Sun4m\Reports\<test name>.md` in the computer's temporary folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Screenshots\` beside `Reports\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
