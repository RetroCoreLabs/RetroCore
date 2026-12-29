# RetroCore.Machines.Sun4m

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Machines.Sun4m/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

> **WORK IN PROGRESS — OBP `0 >` prompt reached (2026-05-18).** Boot
> emits the OpenBIOS banner cleanly, drops to the Forth prompt, and
> accepts host keyboard input (PC F11 = Sun L1 / Stop, F11 + A =
> Stop-A). SCSI disk mounting wired end-to-end; SunOS kernel boot
> depends on ESP/IOMMU completion of the actual `load` data path —
> see [`TODO.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun4m/TODO.md).

Sun-4m family emulator covering SPARCstation 5 / 4 / 10 / 20 / LX /
Classic. The LX and the Classic share the microSPARC board (`Sun4mMicroSparcMachine`), the
SS5 and SS4 the microSPARC-II board (`Sun4mMicroSparc2Machine`); `Sun4mMachine` covers the SS10 and the
SS20, and by itself "Sun-4m with OpenBIOS" (id `sun4m`), a board of no real Sun that OpenBIOS needs. The Classic is
not tested yet, no boot ROM found: without its own PROM (`classic.bin`) the machine shows the missing-ROM
notice. It has no screen yet.

## What works today

- Every model constructs cleanly.
- Canonical bus composition through `MachineBuilder`: SPARC v8 CPU,
  RAM, OpenBIOS PROM (loaded via `ElfReader` from
  `pc-bios/openbios-sparc32`), Z8530 SCCs (one keyboard/mouse +
  one serial console), NCR 53C90 ESP SCSI, AMD Am7990 LANCE,
  cgthree framebuffer (TCX placeholder), MK48T08 NVRAM with a
  CHRP + IDPROM + CHRP env-var layout.
- SRMMU 3-level v8 walk, 36-bit physical addresses (PA bits 35:32
  emitted via `space` output of `IAddressTranslator` so the
  `fw_cfg` device at PA `0xD0000_0510` routes correctly).
- IOMMU, SLAVIO interrupt controller / timer / misc — all
  bus-installed in both flat-bus and `Space(0)` surfaces.
- The `fw_cfg` virtual device at ASI `0x2D` (entry.S path) **and**
  at PA `0xD0000_0510` (C-code MMU-mapped path).
- **OpenBIOS banner + OBP `0 >` Forth prompt** on the SDL framebuffer.
- **Host keyboard → SCC0 channel A** scan-code path via
  `SunKeyboardMapper` + `IInputMachine.KeyDown/KeyUp`. F11 is the L1
  (Stop) key (F12 is reserved by retrocore-cli's overlay toggle);
  F1..F10 → L2..L10.
- **NVRAM CHRP environment variables** seeded by default:
  `input-device=keyboard`, `output-device=screen`. Pass
  `prom-env=…` via `machine.start --args` to add more.
- **SCSI disk mounting via `StorageSlotRegistry`** — slot id
  `scsi0` carries the `SunESPBoard` controller back-reference so
  `machine.GetController("scsi0")` returns the chip (legacy parity
  with `Emulated.HW.MachineBase.GetController`).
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

**OpenBIOS, at the `0 >` prompt** - written by
`Sun4mDisplayDiagnosticTests.SS5_FullDisplayChain_FromBootToHostFramebuffer`:

![SPARCstation 5 OpenBIOS boot screen](./screenshots/ss5-openbios-boot.png)

## Attaching a SunOS 4.1.4 boot disk

Drop the image at
`media/Disks/HD0_SunOS-4-1-4.img` (gitignored — local-only).
Then in retrocore-cli's command overlay:

```
machine.create sun4m
machine.mount scsi0 E:\…\src\Machines\Sun\RetroCore.Machines.Sun4m\media\Disks\HD0_SunOS-4-1-4.img
machine.slots                        # verify scsi0:0 mounted
machine.start                        # boot
```

`machine.slots` reports the controller chip behind each slot:

```
Slot   Controller                  Unit  Category    State          File                    Size
scsi0  NCR 53C90 ESP @0x78800000   0     HardDisks   mounted (ro)   HD0_SunOS-4-1-4.img     2,147,483,136 B
scsi0                              1     HardDisks   empty
…
```

For one-shot boot with the disk mounted at startup, the same flag
works via `--args`:

```
machine.start sun4m --args "scsi0=…/HD0_SunOS-4-1-4.img"
```

(In progress — runtime arg routing wires the existing
`IConfigurableMachine` plumbing.)

## Boot progress (OpenBIOS, MMU on, NVRAM seeded, keyboard input live)

```
Configuration device id QEMU version 1 machine id 32
Welcome to OpenBIOS v1.1 built on Sep 24 2024 19:56
Type help for detailed information
Trying disk:a...
Trying disk...
No valid state has been set by load or init-program

0 >
```

Typing at the prompt now works (scancodes flow from the SDL window
through `SunKeyboardMapper` into SCC0 channel A — same place OpenBIOS
reads them when `input-device=keyboard`).

The diagnostic test that captures the byte stream is
`tests/Sun4mPcHistogramTests.cs::SS5_PcHistogram_RawAddresses`.

## What's missing before SunOS kernel boot

- **ESP SCSI command completion** — INQUIRY / TEST UNIT READY /
  READ-CAPACITY / READ(6/10) responses + Unit-Attention handshake on
  first boot. Without these the OBP `load` returns no data and prints
  `No valid state has been set by load or init-program`.
- **IOMMU + ESP DMA wiring** — once a target answers, the DMA
  destination must land in the right CPU physical address (currently
  flat-bus; IOMMU translation path needs the ESP-side hook).
- **TCX framebuffer FCode** — turn the cgthree placeholder into a
  real graphics console at the real Sun resolution (under OpenBIOS it is
  1024×768, the size OpenBIOS's own card driver maps).
- **NVRAM `output-device=screen` actually rendering OBP output to
  the framebuffer instead of `ttya`** (currently rendering on the
  framebuffer works for the banner; full FCode font-load may diverge).
- **Multi-CPU bring-up** (SS10 / SS20 second CPU; currently `MaxCpus = 1`).
- **SPARCstation 10 / 20 on the real Sun PROM** - both boards run on their own SuperSPARC map (the
  SLAVIO and DMA2 parts at the addresses of the real machines' OpenBoot device trees, the
  MBus-to-SBus bridge with IOMMU translation). The SuperSPARC on-chip cache tag and data
  arrays, the store buffer and the ACTION register are built from the Viking manual, as their
  diagnostic alternate spaces show them (`SuperSparcCaches`, `SuperSparcStoreBuffer`), and so is
  the cached load, store and fetch path on those arrays (`SuperSparcCachePath`). The memory
  controller (EMC / SMC at PA 0xF_00000000), the empty SIMM slots, the bridge fault registers,
  the power register and, on the SS20, the SX soft reset are built (some values are not
  confirmed by a Sun document; BUGS.md lists which), and so are the SBus in space 0xE and the
  on-board DBRI. The NVRAM keeps its contents between runs (`ss10-mk48t08.bin` /
  `ss20-mk48t08.bin` in the Sun4m Nvram folder), so "Incorrect configuration checksum" appears
  only at the first power-on, as on a real machine with a new battery. Both PROMs find
  the SBus slots 0 to 3 empty, print their banner on ttya, test memory and then wait for the
  network. L1-A (F11 and A) brings the `ok` prompt. The first start sets `diag-switch?` to true, as
  a real machine with an empty NVRAM does, so the next starts run the PROM's whole self test first, which
  passes. `setenv diag-switch? false` at `ok` leaves it out. See `Nuget/BUGS.md`, rows "Sun-4m SS10 / SS20 on the real Sun PROM", and
  TODO.md Phase 3.

## Machine options (surfaced via `machine.info sun4m`)

| Option      | Default     | Values                | Purpose |
|-------------|-------------|-----------------------|---------|
| `display`   | `1024x768`  | `1024x768 \| off`     | Framebuffer resolution / disable. |
| `ram`       | `32`        | `16 \| 32 \| 64 \| 128 \| 256` | Main RAM in MB (FW_CFG_RAM_SIZE). |
| `boot`      | `disk`      | `disk \| disk:a \| net \| cdrom` | OBP boot device hint (FW_CFG_BOOT_DEVICE). |
| `prom-env`  | (repeatable)| `K=V`                 | Extra OpenBoot env vars written into the NVRAM CHRP system partition. |

## Sources and references

The documents below are the authority for how this package behaves. Where a
document leaves something open, the code fails loudly and the gap is listed in
[`TODO.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun4m/TODO.md) or `Nuget/BUGS.md`; it is never filled with a guess.
Earlier SS-5 work on OpenBIOS was also compared with another emulator's
source. Such a comparison catches regressions; it does not show that the
behaviour is right.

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
- No microSPARC-II manual has been found, only a short data sheet. That is why
  the SS-5 cannot run its real Sun PROM yet (`Nuget/BUGS.md`).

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
- **`openbios-sparc32`**: the OpenBIOS firmware that `Sun4mMachine` boots to
  its `0 >` prompt today. OpenBIOS cannot boot SunOS 4.1.4.
- Firmware files are loaded from `Documents/RetroCore/Machines/Sun4m/ROMs`
  under the user's profile and are not part of this package.

**Every file, with checksums** (the user's files, measured 2026-11-16; the user supplies all of
them, and the code checks no checksum). PROMs are read from `Sun4m/ROMs`, frame buffer FCode from
`Sun4m/Fcode`, both under the RetroCore machines folder.

| File | Used by | Size | MD5 | SHA-1 | Where it came from | Licence |
|---|---|---|---|---|---|---|
| `lx.bin` | SPARCstation LX (required) | 262,144 | `3e25c8dd05581324492e0b9c128435b6` | `1e7df33ead69120c3dde6cc97a790f990c748df7` | the two GitHub repositories above | not known (NeXTSPARC states "other", the second none) |
| `ss5.bin` | SPARCstation 5 (required) | 262,144 | `6364e9a6f5368e2ecc4e9c1d915a93ae` | `c44e1359b8cc9e01cbfc507c3d9d24fc821324b5` | the same | not known |
| `sunw,501-2253.bin` | the TurboGX+ card in the SPARCstation 5, Sun 501-2253 (not required; without it the SS5 has no screen and uses ttya) | 32,768 | `6b43b40d94ea67ef39c2ef5b6ce6e5a7` | `721fc378d4b952b5cbb271e16bd67bc02439efdc` | see the Sun-4c package's `docs/PROM-IMAGES.md`; the same file goes in both machines' ROMs folders | not known |
| `ss4.bin` | SPARCstation 4 (required) | 524,288 | `1e21573908f36f2318a0bc658bd920ca` | `469ed3e5692aa160bf09bb5fc7851df340353d0d` | the same (listed in NeXTSPARC `ROMs/SPARC/` at this size) | not known |
| `ss20_v2.25_rom` | `prom`, the SPARCstation 20 (first choice since 2026-11-17; it comes to its banner and the network start, BUGS.md "Sun-4m SS20 on the real Sun PROM") | 524,288 | `910bd7306fcec38361fc4c3a2be50fa0` | `ee78312069522094950884d5bcb21f691eb6f31e` | the same | not known |
| `ss10_v2.25_rom` | `prom`, the SPARCstation 10 (first choice since 2026-11-17; it comes to its banner and the network start, BUGS.md "Sun-4m SS10 on the real Sun PROM") | 524,288 | `6ff6507deb8badc25d54d76615e0b167` | `db13d85b02f181eb7fce4c38b11996ff64116619` | the same | not known |
| `classic.bin` | SPARCclassic (required) | 262,144 (801-3137-10: one 256 KB boot PROM) | - | - | **not found**; the machine is not tested yet and does not start without it | - |
| `openbios-sparc32` | the entry "Sun-4m with OpenBIOS" (required). Not used by the SS10 and SS20: since 2026-11-17 those boards have the SuperSPARC map that OpenBIOS was not built for, and their PROM slot is required and lists only the real Sun PROM, so without it they show the missing-ROM notice | 382,080 | `8f04b918cf639ee150dae47a231bc4ce` | `cd873f0073ba135a553af15ceb6b07837bf1661a` | downloaded 2026-05-17 from <https://raw.githubusercontent.com/qemu/qemu/master/pc-bios/openbios-sparc32> (recorded with this SHA-1 in the ROM sources list (kept outside this repository)) | GPL version 2 |
| `QEMU,cgthree.bin` (or `cgthree-fcode.bin`) in `Fcode` | the cgthree frame buffer's FCode under OpenBIOS | 850 | `99133378a8a9e141e133773f6d2480b0` | `619b86fb02faf8f682474be3f0653b58015008ba` | **source not recorded** (checked the READMEs, `TODO.md`, `BUGS.md`, the shared docs and the code comments); a file of this name is in the same QEMU `pc-bios` folder, not compared | not known |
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
- Audio (CS4231) and floppy (i82077). Deferred.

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
    Sun4mKeyboardInputTests.cs    SDL→HostKey→SCC0 scancode path
    Sun4mScsiStorageTests.cs      scsi0 slot + GetController(id) + 2GB image mount
    Sun4mBootTracerTests.cs       PC histogram + boot byte stream
    …
media/
    Disks/                    SunOS / Solaris hard-disk images (gitignored)
    ROMs/                     PROM images (gitignored)
    Fcode/                    SBus FCode device ROMs
TODO.md       phased plan + status block
README.md     this file
CHANGELOG.md
```

## Status

See the pinned status block in [`TODO.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sun/RetroCore.Machines.Sun4m/TODO.md).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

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

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.Sun4m/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.Sun4m/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.Sun4m/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\Sun4m\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\Sun4m\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
