# RetroCore.Machines.PCAT

**First start:** [the machine's help](src/Help/Pcat/about.md) has the ROM files, the BIOS settings, disks, operating systems,
network. In the program: `machine.help pcat386`.

IBM **PC/AT**-class machine (Intel **80286 / 80386 / 80486**) for the RetroCore emulation
framework. This is the **AT** platform with AT-type peripherals — distinct from the
PC/XT 8086/8088 box in `RetroCore.Machines.PCXT`.

| Model | Id | CPU | Address bus | Status |
|-------|----|-----|-------------|--------|
| IBM PC/AT (286) | `pcat286` | Intel 80286 | 24-bit (16 MB) | **BOOTS PC-DOS 3.30, MINIX 2.0.4, ELKS 0.9.2, QNX 2 and SCO Xenix 286** with the Award 286 BIOS. |
| IBM PC/AT (386) | `pcat386` | Intel 80386 | 32-bit (4 GB) | **BOOTS PC-DOS 3.30, MINIX 2.0.4, Slackware 3.3, QNX 2, the QNX 4.0 demo and SCO Xenix 386** with the real DTK 386sx BIOS 4.26 (`3cto001.bin`, you supply it). Faithful 386, no `CPUID`. |
| IBM PC/AT (486) | `pcat486` | Intel 80486 | 32-bit (4 GB) | **BOOTS PC-DOS 3.30** from the 360 KB floppy and the hard disk with the LGPL Bochs BIOS. Its processor is the later 486 DX, which has `CPUID`. A 1.44 MB or 1.2 MB floppy does not boot on it (`BUGS.md`, "PC/AT 486, Bochs BIOS: a 1.44 MB or 1.2 MB floppy cannot be read"). |
| PC/AT 486 with the Chips and Technologies CS4031 chipset | `pcat486-cs4031` | Intel 80486 | 32-bit (4 GB) | **BOOTS PC-DOS, Windows 3.11, Windows 95, OS/2 Warp 3, MINIX, ELKS, Slackware, QNX and SCO Xenix 386** with its AMI BIOS. |

All four derive from the shared, unsealed `PcAtMachineBase` (the CoCo / AppleII /
ZXSpectrum multi-id pattern). Built on the canonical `SystemBus` + `MachineBuilder`.
The reusable AT motherboard core mirrors MAME's `at_mb_device` and owns I/O ports
`0x00`–`0xFF`.

### Goal

Boot a real AT BIOS POST → DOS (floppy, then IDE) → extended memory / HIMEM →
Windows 3.x planning; 286 first (real mode + 286 protected mode), then the 386
(32-bit protected mode, paging, virtual-8086). The full hardware specification and
14-phase bring-up plan was written as a separate specification document kept outside this
repository (`PC_AT_286_386_MAME_SPEC.md`). Which operating system boots on which board, and
the tests that prove it, are in [docs/README.md](docs/README.md).

### Hardware (what is wired today)

Built on the canonical `SystemBus` + `MachineBuilder`, scheduler-owned chip ticking:

| Subsystem | Ports | IRQ / DMA | Status |
|-----------|-------|-----------|--------|
| 80286 / 80386 CPU | — | — | ✅ `Cpu8086` at `CpuLevel.Intel80286` / `Intel80386` (protected mode, paging, X386/X486). |
| Dual cascaded 8259 PIC | `0x20`–`0x21` (master), `0xA0`–`0xA1` (slave) | slave → master IRQ2 | ✅ IRQ0–15. |
| 8254 PIT | `0x40`–`0x43` | IRQ0 (ch0) | ✅ ch0 timer, ch1 refresh, ch2 speaker. |
| Dual 8237A DMA | `0x00`–`0x1F` (DMA1 8-bit), `0xC0`–`0xDF` (DMA2 16-bit) | page regs `0x81`–`0x8F` | ✅ FDC on DMA1 ch2; 8-bit + 16-bit address math. |
| PC speaker | `0x61` | — | ✅ via the port-0x61 system-control latch. |
| POST diagnostic port | `0x80` | — | ✅ latched. |
| Board A20 latch | `0x92` (fast A20 / reset) | — | ⚠️ state tracked; does **not** mask address bit 20 yet (CPU has no A20 input). |
| uPD765 floppy | `0x3F0`–`0x3F5`, `0x3F7` | IRQ6, DMA1 ch2 | ✅ 4-drive slot, `.img/.ima/.dsk`. On the ISA card `atdisk` (IBM AT Fixed Disk and Diskette Drive Adapter, default slot 6) since 2026-11-17. |
| NS16450 serial ports | `0x3F8`, `0x2F8`, `0x3E8`, `0x2E8` | IRQ4, IRQ3, IRQ4, IRQ3 | ✅ one ISA card per port (`serial`; COM1 in slot 1 and COM2 in slot 7 by default), or four ports on one AST FourPort card; tty0 to tty3; see [Serial ports](#serial-ports). |
| Memory map | — | — | ✅ 640 KB conv + video hole + BIOS ending at `0xFFFFF` + reset alias + extended RAM at `0x100000` (286 = 1024 KB, 386 = 4096 KB). |
| **8042 keyboard controller** | `0x60`/`0x64` | IRQ1 + A20 + reset | ✅ wired on the board. |
| **MC146818 RTC / CMOS** | `0x70`/`0x71` | IRQ8 | ✅ wired on the board, clocked, battery-backed CMOS. |
| VGA (`IbmVgaCard`) | `0x3B0`–`0x3DF`, memory `0xA0000`–`0xBFFFF`, BIOS `0xC0000` | — | ✅ on the ISA card `vga` (named as the IBM PS/2 Display Adapter, default slot 5) since 2026-11-18, with the model's `vgabios` ROM (none on the 286). `--isa5=empty` takes it out and the screen then says "No video card". Card lists are written with `--isa-list=3`; an older list that names no video card gets it back. What no document gave: the BUGS row "PC/AT video card". |
| Cirrus Logic CL-GD5428 (`CirrusGd5428`, package `RetroCore.Chips.Cirrus`) | `0x3B0`–`0x3DF`, memory `0xA0000`–`0xBFFFF`, BIOS `0xC0000`–`0xC7FFF` | — | ✅ the ISA card `gd5428` (16-bit), picked in place of the VGA card: `--isa5=gd5428` as a machine argument or a line of an .ini script (`machine.start pcat486-cs4031 --args "--isa5=gd5428"`); `isa.cards` lists it. Only one video card at a time: a second one is left out with a problem in plain words. 1 MB of display memory. Video BIOS: Cirrus Logic 1.41 (`SVGA141.ROM`) by default, 1.21 (`5428.bin`) found next; any other with `--rom:gd5428.bios=PATH` (Boca Research 1.30B is two 16 KB chips, even bytes in `_1`; joined as `boca_gd5428_1.30b_joined.bin` in the ROM folder). On the CS4031 board the AMI BIOS runs the Cirrus BIOS, which takes INT 10h and sets mode 3 (test `PcAtCirrusCardTests`); BIOS 1.41 prints no banner of its own. Built: the extended modes, the banks, the hardware cursor, the extended write modes and the BitBLT engine. Not built yet, each stops loudly: the linear window, and the BitBLT forms and CPU write paths the TRM does not describe (BUGS rows "Cirrus CL-GD5428"). Windows 3.11 installs Cirrus Logic's own driver v1.43 through its Setup and runs at 800 x 600 and 1024 x 768 with 256 colours (test `PcAtWin311CirrusTests`, steps in `docs/windows-3.11.md`). |
| IDE / ATA hard disk | `0x1F0`–`0x1F7`, `0x3F6`; second channel `0x170`–`0x177`, `0x376` | IRQ14; IRQ15 | ✅ on the ISA cards `atdisk` (slot 6) and `ide2` (slot 8, the CD-ROM drive's channel) since 2026-11-17. |

**Two documented CPU limitations** (in the shared `Cpu8086`, deliberately not patched
because they would affect the PC/XT which POSTs fine):
the reset CS base is `0xFFFF0` (8086 vector) not the 286 hidden `0xFF0000` — boot still
works because the F-segment BIOS alias carries the same reset byte; and the CPU has no
A20-mask input, so full A20 gating (HMA / HIMEM) is deferred.

**I/O bus timing** (since 2026-11-18): a port access (IN, OUT, INS, OUTS) takes the time of
the board's expansion bus cycle on top of the instruction's own clocks, so the cards see that
time pass. On the 486 CS4031 board every port is an ISA cycle timed by the chipset's registers
05h, 06h and 07h (CS4031 data sheet p.31-32, p.69-73; with the AMI BIOS's settings an 8-bit
access is about 22 CPU clocks, 0.9 microseconds at 25 MHz). On the 286 board it is the IBM AT's
fixed 4 wait states per 8-bit cycle and 1 per 16-bit cycle (AT Technical Reference p.1-7). The
IDE data port is a 16-bit port; every other port is 8-bit. The 386 and plain 486 boards have no
document for their bus and charge nothing (`Nuget/BUGS.md`). Tests: `PcAtIoBusTimingTests`.

**Memory timing** (since 2026-12-28): on the 486 CS4031 board the processor waits for the DRAM
when a read is not in its 8 KB cache or when its four write buffers are full. How long a DRAM
cycle takes comes from the chipset's register 10h as it stands (CS4031 data sheet p.33, p.59-65),
so a program that writes that register, or switches the cache off, changes the machine's speed.
The other boards have no document for their memory and charge nothing. Video memory never makes
the processor wait yet (`Nuget/BUGS.md`). Tests: `Cs4031MemoryBusTimingTests`, `MemoryClock486Tests`.

### ROMs / BIOS

The system BIOS and the VGA option ROM are resolved by the generic `RomManager` from
the machine-home ROMs folder (visible/overridable in the host **ROM Manager**):

```
<RetroCore root>/Machines/PCAT/ROMs/
```

(`<RetroCore root>` is the data root named by `%USERPROFILE%\RetroCore\data-root.json`;
on the first start that is the existing `Documents/RetroCore`.
Both variants share `FolderName = "PCAT"`.)

Accepted files (resolved by `RomManager`):

#### The BIOS used to boot (`pcat286`)

The 286 boots on the **OpenAT BIOS** — a 64 KB AT-class system BIOS:

- **Identity (what it prints at POST):** *"Annabooks AT BiosKit 03/01/90"*, bootstrap
  monitor *"SysVue Copyright (c) FOSCO 1988, 1989"*. It is the **Annabooks / FOSCO**
  AT BIOS, redistributed by the **VARCem** project.
- **Licence:** a BSD-style redistribution grant (see `machines/openat/bios.txt` in the
  86Box ROM set) — the dump may be redistributed with the notice. This is why `pcat286`
  can boot a real AT BIOS that is *not* one of the encumbered IBM/AMI/Phoenix dumps.
- **Source:** `machines/openat/bios.bin` in <https://github.com/86Box/roms>.
- **Install:** drop it in the machine ROMs folder as `atbios.rom` (or `openat.rom`); the
  `RomManager` maps it at `0xF0000`–`0xFFFFF` (a 64 KB image; the reset vector at
  `0xFFFF0` is its `JMP FAR`).
- **What it does:** full POST — RAM / video / equipment / keyboard / memory-size / timer /
  RTC / floppy / hard-disk checks, the 286 protected-mode extended-memory test (returning
  to real mode via the shutdown→reset handoff), and the option-ROM scan — then the
  bootstrap (`SysVue>`), all rendered to the CGA text page via the BIOS's own INT 10h.

The `pcat486` variant loads the LGPL **Bochs rombios** + LGPL **VGABIOS** and boots
PC-DOS 3.30 from floppy. The rombios executes `CPUID` unconditionally in its 32-bit POST
stage, which is why it lives on the 486 and not on `pcat386`: a 386 has no `CPUID` and the
machine does not fake one. `pcat386` waits for a real/clone 386 AT BIOS you supply
(measured sweep and the open items are in `src\docs\pcat386-boot-plan.md`).

#### ROM-slot resolution table

| File | Size | Slot | Used by |
|------|------|------|---------|
| `atbios.rom` / `openat.rom` / `ami286.rom` / `ibm5170.rom` | 64 KB | `bios` | **286** — a real AT BIOS (OpenAT is the redistributable one that boots). |
| `3cto001.bin` / `dtk386.rom` / `ASUS_ISA-386C_BIOS.bin` / ... | 64 KB | `bios` | **386** — a real/clone 386 AT BIOS you supply (no `CPUID` use). |
| `BIOS-bochs-latest.rom` (or `bios.bin`) | 128 KB | `bios` | **486** — LGPL Bochs rombios. Maps `0xE0000`–`0xFFFFF`. |
| `VGABIOS-lgpl-latest.bin` (or `vgabios.bin`) | 32 KB | `vgabios` | **386 / 486** — LGPL VGABIOS at `0xC0000`–`0xC7FFF` (the 286 uses its BIOS's own INT 10h). |

#### Three BIOS strategies (pick per variant)

There are **working** 286 BIOSes in abundance (IBM 5170, AMI, Award, Phoenix) — there
is just **no clean-license open-source** one (every open x86 BIOS targets 386+). So:

- **A — Real ROM dump** (AMI / Award / Phoenix / IBM 5170, ~64 KB). Maximally faithful;
  what MAME / PCem / 86Box do. Copyrighted → **you supply it**, not redistributable.
  Already wired for `pcat286` (drop `atbios.rom` / `ibm5170.rom` in the ROMs folder).
- **B — Bochs rombios + LGPL VGABIOS** (clean license, **486+ only** — the rombios runs
  32-bit code and `CPUID`). Chosen for `pcat486`; per spec §16 the motherboard model is
  identical across 286/386/486, so the 486 variant unblocks free firmware at little cost.
- **C — BIOS-services-in-code** (the DOSBox approach): no ROM, trap INT
  `10h`/`13h`/`16h`/`19h` and service them against the wired hardware. Fully legal,
  skips real POST + option-ROM scan. Spec §18–19 enumerates the hardware each INT needs.

#### Where to get the free ROMs

- **OpenAT** — the redistributable 286 AT BIOS this machine boots (VARCem / Annabooks,
  BSD-style redistribution): `machines/openat/bios.bin` (64 KB) in the 86Box ROM set
  (<https://github.com/86Box/roms>). Drop it in the ROMs folder as `atbios.rom` or `openat.rom`.

#### Other free (LGPL) firmware

- **SeaBIOS** — the firmware QEMU/Bochs use:
  - Project / Wikipedia: <https://en.wikipedia.org/wiki/SeaBIOS>
  - Bochs ROM images doc: <https://bochs.sourceforge.io/doc/docbook/user/rom-images.html>
  - Prebuilt Bochs build (128 KB, used here): <https://raw.githubusercontent.com/bochs-emu/Bochs/master/bochs/bios/BIOS-bochs-latest>
- **LGPL VGABIOS** (Christophe Bothamy) — the open INT 10h provider:
  - Project: <https://www.nongnu.org/vgabios/>
  - Prebuilt (32 KB, used here): <https://raw.githubusercontent.com/bochs-emu/Bochs/master/bochs/bios/VGABIOS-lgpl/VGABIOS-lgpl-latest.bin>
- **GLaBIOS** (XT/8088 only — for the *PC/XT* sibling, not the AT):
  <https://glabios.org/> · <https://github.com/640-KB/GLaBIOS>
- **GLaDISK** (HD floppy option ROM for XT/AT/286/386):
  <https://github.com/640-KB/GLaDISK>

#### Real (copyrighted) BIOS dumps — sourced by the user

- IBM PC BIOS source reconstruction (pcdosretro): <https://pcdosretro.gitlab.io/IBMPCBIOS.htm>
- 86Box ROM set (community archive of real AMI/Award/Phoenix/IBM dumps): <https://github.com/86Box/roms/releases>
- 86Box Phoenix / AMI BIOS platforms (layout reference): <https://deepwiki.com/86Box/roms/6.5-phoenix-and-ami-bios-platforms>
- 86Box ↔ PCem migration guide (ROM layout): <https://86box.net/2022/01/07/pcem-migration-guide.html>
- Vogons "open-source AT BIOS" thread: <https://www.vogons.org/viewtopic.php?t=87999>

#### Every ROM file, with checksums and where it came from

The files in the user's `PCAT/ROMs` folder under the RetroCore machines folder, measured
2026-11-16. The user supplies all of them; none is in the repository. All four models share the
folder (and its `roms.override.json`); no slot checks a checksum, only sizes. "86Box ROM set" means
<https://github.com/86Box/roms>: the file has the same bytes as the file named there (compared with
a local copy of that set at commit `8c2ad1b`, 2025-08-23); where the user's copy was downloaded from
is not recorded unless the row says so. "Joined" means the two chip files (even and odd bytes) of
that set put together byte by byte. That set's LICENSE says only that the files belong to their
copyright owners and are there for preservation, so the licence of each real BIOS is **not known**.

Two points that differ from the text above: the 286 no longer looks for `atbios.rom`/`openat.rom`
(the OpenAT BIOS is a diagnostic BIOS that does not boot a disk; see the slot description in
`PcAt286Machine.cs`), and the CS4031 model (`pcat486-cs4031`) uses the board's own AMI BIOS.

| File | Slot, model | Size | MD5 | SHA-1 | Where it came from |
|---|---|---|---|---|---|
| `sweep_award286.rom` (and `bios.rom`, the same bytes) | `bios`, pcat286 (first choice) | 65,536 | `44e1dfa456043bed47a1a2907bd3bfee` | `c40a15c2636cf734e83ddf22213f637766f6456e` | 86Box ROM set, `machines/award286/award.bin` |
| `ibm5170_15NOV85.rom` | `bios`, pcat286 | 65,536 | `35517c0e7a02e8ac5e63f209cfa9c23a` | `aa6082784334fe2135f94f43f2ae2904052ab702` | 86Box ROM set, joined from `machines/ibmat/BIOS_5170_15NOV85_U27.BIN` and `..._U47.BIN` |
| `ibm5170_10JUN85.rom` | `bios`, pcat286 | 65,536 | `ab137669c457a7c78d3059c01d826f34` | `1ac5c84549673831d65fb7110d1bf446a26ded02` | 86Box ROM set, joined from `machines/ibmat/BIOS_5170_10JUN85_U27.BIN` and `..._U47.BIN` |
| `ami286.rom` (and `sweep_ami286.rom`) | `bios`, pcat286 | 65,536 | `1b1e1b64b3679c52659d5370a059a38d` | `44db8227d35a09e39b93ed944f85dcddb0dd0d39` | 86Box ROM set, `machines/ami286/AMIC206.BIN` |
| `atbios.rom` (and `openat.rom`) | not used (left out of the 286 list on purpose) | 65,536 | `d8d565a52e9af0a49e89c104bec3e1fd` | `3bcf5f1c5db2394484aff04e1dea9cf64032c9b7` | 86Box ROM set, `machines/openat/bios.bin`; its `bios.txt` gives a BSD-style redistribution grant and also says the images are Annabooks (FOSCO) property "for personal enjoyment ONLY" |
| `sweep_amiat.rom` | none (only through the override file) | 65,536 | `158947c41f6b8566b60f90fc5a663dab` | `7d8de3c20b02c16c3815d981970f7869e905ae5a` | 86Box ROM set, joined from `machines/ibmatami/BIOS_5170_30APR89_U27_AMI_27256.BIN` and `..._U47_...` |
| `sweep_ax286.rom` | none | 131,072 | `af07f2203af9b608ca341012d141337c` | `88920ceeed37d7675758c9af862e02695fffc8b3` | 86Box ROM set, joined from `machines/ax286/AM27C512@DIP28_even.BIN` and `_odd.BIN` |
| `sweep_deskmaster.rom` | none | 65,536 | `c7eb7c51258f541128fc3c1b378c4159` | `214a933d8fa86bfdb633fb5e8595a18a58cdba7d` | 86Box ROM set, `machines/deskmaster286/SAMSUNG-DESKMASTER-28612-ROM.BIN` |
| `sweep_gw286ct.rom` | none | 65,536 | `b29a31f57d499555055f2916b331c33b` | `a4898e8c9bc3e2f7fe82d1e0c7550a22f9d41914` | 86Box ROM set, `machines/gw286ct/2ctc001.bin` |
| `3cto001.bin` | `bios`, pcat386 | 65,536 | `9db3481d8fb338e9e79ec0b743a832e3` | `94aefc745b51015426a73015ab7892b88e7c8bcf` | 86Box ROM set, `machines/dtk386/3cto001.bin` (the code comment says to copy 386 BIOSes from that set) |
| `BIOS-bochs-latest.rom` | `bios`, pcat486 | 131,072 | `67a53f67e7f0def84e283ad4a560bf8a` | `d32078fb57caddb6039a4e9af1c8f25b4b212f26` | the Bochs link above; the file there changes: on 28 December 2026 it had MD5 `90151fc9b854f3072cf68bb5c895533c`, and PC-DOS 3.30 starts with it too; licence LGPL |
| `CHIPS_1.AMI` | `bios`, pcat486-cs4031 (required) | 65,536 | `58661a6bdbaf22f3e4c2e27b146bc56d` | `b88d09be66905ed2deddc26a6f8522e7d2d6f9a8` | 86Box ROM set, `machines/cs4031/CHIPS_1.AMI` |
| `VGABIOS-lgpl-latest.bin` | `vgabios`, pcat386, pcat486, pcat486-cs4031 | 32,768 | `dbccba2bc33e19f917ea94cab6a54141` | `85d118f2382fe33f567d3704bdd55eb31d397e60` | the Bochs VGABIOS link above (not compared byte for byte); its ID string says "github-current", and `VGABIOS-lgpl-README.txt` beside it lists that build as of 29 August 2025; licence LGPL |
| `IBM-VGA.rom` | `vgabios`, pcat486-cs4031 (first choice) | 24,576 | `2c8a4e1db93d2cbe148b66122747e4f2` | `c0156607100e377c6c9563f23967409dab3ab92b` | IBM's PS/2 Display Adapter VGA BIOS of 1986-10-27. The same bytes are `ROMs/ibm-vga.bin` in <https://github.com/joncampbell123/dosbox-x> (added there 2022-04-29), and bytes 8,192 to 32,767 of `video/vga/ibm_vga.bin` in the 86Box ROM set; where this copy was downloaded from is not recorded |

Missing names that the slots also accept: `award286.rom`, `award.bin`, `ibm5170.rom` (286) and every
386 name except `3cto001.bin`. `bios.rom` in this folder is the Award 286 BIOS. Since 2026-11-17 the
486 does not look at that name, and its `bios` slot is required: with `BIOS-bochs-latest.rom`
removed the 486 reports a missing BIOS instead of booting the 286 one. No ISA card in this package carries
an option ROM; the NE2000 card's address PROM is made in code. The Sound Blaster's DSP program is
described in the `RetroCore.Chips.Creative` README.

### Disks

What a program writes to a floppy goes into the image file at once; use a copy of an image that must
stay as it is. A file marked read-only is a write-protected diskette.

Floppy images (`.img` / `.ima` / `.dsk`) mount into the 4-drive uPD765 slot. Put them
in the machine-home disks folder:

```
<RetroCore root>/Machines/PCAT/Media/Disks/
```

CD images go in the `cdrom` drive slot once the `cdrom` setting has fitted the IDE CD-ROM
drive (second IDE channel). The slot takes an `.iso`, or a `.cue` sheet with the BIN files
it names beside it (data and audio tracks). A BIN file picked or dropped on its own is
refused with a plain message naming the `.cue` beside it to mount instead (the Media tab,
a drop and retrocore-cli `machine.mount` all show it). A
`.cue` is mounted from its file on disk; one whose BIN file is missing is refused with that
file's name. DOS programs read the data track; CD music does not play yet. Keep CD images in:

```
<RetroCore root>/Machines/PCAT/Media/CD/
```

### Operating systems that work, and where to get them

**Every OS on every board, with its media and checksums, how to start it yourself, how its hard
disk was built, its drivers, its known problems and pictures: [docs/README.md](docs/README.md).**
The tables below are the short version.

Only operating systems that a test proves are listed. The OS tests are `[Explicit]` (they run
for minutes), so run them by name; the PC-DOS ones run in the normal suite. Apart from PC-DOS, no disk image is in the repository: put each
file in the PC/AT media folder (`Machines/PCAT/Media/Disks/` for floppies,
`Machines/PCAT/Media/HardDisks/` for hard disks) under the name given, and a test fails, never
skips, when its file is missing.

**`pcat286`** (Award 286 BIOS):

| OS | Reaches | Test | File(s) | Where to get it |
|---|---|---|---|---|
| PC-DOS 3.30 | the DOS start-up from floppy, and from the IDE disk | `PcAtFloppyBootTests.Boot_286_from_pcdos_floppy`, `PcAtHardDiskBootTests.Boot_with_hdd_reaches_dos_prompt_without_dying` | `pcdos330.img` | commercial software, not in this repository. Size and checksum: [docs/pc-dos-3.30.md](docs/pc-dos-3.30.md) |
| MINIX 2.0.4 | `login:`, from floppy and from hard disk | `PcAtMinixBootTests.Minix_BootsFromTheFloppy_ToLogin_On286`, `Minix_BootsFromTheHardDisk_ToLogin_On286` | `Disks/minix-2.0.4-1440kB.img`, `HardDisks/minix-2.0.4-64MB.img` | github.com/davidgiven/minix2, release v1: `combo-1440kB.img.gz` and `hd-64MB.img.gz`, unpacked and renamed |
| ELKS 0.9.2 (Linux for 8086 and 286) | root logs in, the shell answers | `PcAtOtherOsBootTests.Elks092_On286_BootsToLoginAndRootGetsAShell` | `elks-0.9.2-fd1440-minix.img` | github.com/ghaerr/elks, release v0.9.2: `fd1440-minix.img`, renamed. Download it by hand in a browser: GitHub's rules forbid programs from fetching release files, so the RetroCore online media list does not offer it |
| QNX 2.15C and QNX 2.21 | boots from the floppy, `qnx` logs in, `date` and `files` answer | `PcAtQnx2Tests.Qnx215c_On286_BootsFromTheFloppy_LogsIn_AndRunsCommands`, `Qnx221_On286_BootsFromTheFloppy_LogsIn_AndRunsCommands` | `qnx-2.15c-boot.img`, `qnx-2.15c-bootutil.img`, `qnx-2.21-at.img` | WinWorld, product "QNX 2.2" (see [docs/qnx-2.md](docs/qnx-2.md)) |

**`pcat386`** (DTK 386 BIOS 4.26, `3cto001.bin`):

| OS | Reaches | Test | File(s) | Where to get it |
|---|---|---|---|---|
| PC-DOS 3.30 | the DOS start-up from floppy and from the IDE disk | `PcAtSeaBiosBootTests.Boot_386_from_pcdos_floppy`, `Boot_386_from_ide_harddisk` | `pcdos330.img` | as for the 286 |
| MINIX 2.0.4 | `login:`, from floppy and from hard disk; login on a serial terminal | `PcAtMinixBootTests.Minix_BootsFromTheFloppy_ToLogin`, `Minix_BootsFromTheHardDisk_ToLogin`, `Minix_HardDisk_GetsALoginPromptOnASerialTerminal` | as for the 286 | as for the 286 |
| SCO Xenix 386 2.3.4 | installs from its floppies onto a 62 MB disk, root logs in, the Development System compiles and runs C; login on a serial terminal | `PcAtScoXenix386InstallTests.ScoXenix386_InstallsFromFloppies_StartsFromTheHardDisk_AndCompilesC`, `ScoXenix386_StandardDisk_StartsAndLogsIn`, `ScoXenix386_StandardDisk_LogsInOnASerialTerminal` | `sco-xenix-386-2.3.4-n1.img`, `-b1`, `-x1` to `-x4`; `sco-xenix-386-devsys-2.3.0d-d1.img` to `-d6.img` | Internet Archive item `sco-xenix-86-286-3860-collection` (the 3.5-inch 1.44 MB set) for the operating system; WinWorld, "SCO Xenix Development System 2.3.0d", 3.5-inch folder, for D1-D6. Each WinWorld image is 1024 bytes longer than a 1.44 MB disk (a note added by the copy program); cut those last 1024 bytes off. The test's remarks give the serial numbers used |
| QNX 4.0 demo | Photon desktop and the demo's web browser; a serial mouse on COM1 moves the pointer and clicks a link | `PcAtOtherOsBootTests.Qnx4Demo_On386_ShowsTheDemoBrowser`, `Qnx4Demo_SerialMouse_MovesThePointerAndClicksALink` | `qnx-4.0-demo.img` | Internet Archive item `qnx-v4.0-demo-disc` (a raw 1.44 MB floppy); also offered in the RetroCore online media list |
| QNX 2.15C and QNX 2.21 | boots from the floppy, `qnx` logs in, `date` and `files` answer ; QNX 2.21 installs on the IDE disk and starts from it in protected mode | `PcAtQnx2Tests.Qnx215c_On386_BootsFromTheFloppy_LogsIn_AndRunsCommands`, `Qnx221_On386_BootsFromTheFloppy_LogsIn_AndRunsCommands`, `Qnx221_On386_BootsFromTheInstalledHardDisk_InProtectedMode` | as for the 286 | as for the 286 |
| Slackware 3.3 (Linux 2.0.30) | root shell from the boot and root floppies; full install from floppies onto the IDE disk, then boots from it to a root shell | `PcAtOtherOsBootTests.Slackware33_On386_BootsToLoginAndRootGetsAShell`, `Slackware33_On386_InstallsOnTheHardDiskAndBootsFromIt` | `slackware-3.3-boot-bare.img`, `slackware-3.3-root-color.img`, `slackware-3.3-a1.img` to `-a9.img` | mirrors.edge.kernel.org/slackware/slackware-3.3/ (see below) |

Sound: on the 486 CS4031 board, Windows 3.11 (`HardDisks/msdos-6.22-windows-3.11-ami486.img`)
installs its own "Creative Labs Sound Blaster 1.5" driver for a Sound Blaster 2.0 in slot 3
(`--isa3=sb20`, 220h, IRQ 7) from `Disks/windows-3.11-disk4.img` and `disk5.img`, restarts and
plays its start sound through the card: `PcAtWin311SoundBlasterTests` (explicit, about four
minutes; needs the DSP program, see the `RetroCore.Chips.Creative` README). It saves what the
card played as `Recordings/win311-sb20-chimes.wav` in the PC/AT machine folder.
Windows 95 (`HardDisks/windows-95-ami486.img` with `CD/windows-95-oem-a-000-27722.iso`) finds the
card with Add New Hardware and installs its driver from the CD: `PcAtWin95SoundBlasterTests`
(explicit, about 5 minutes in a Release build), restarts and plays its start sound through the
card at 22 222 Hz; it saves the sound as `Recordings/win95-sb20-start.wav` in the PC/AT machine
folder. OS/2 Warp 3 (`HardDisks/os2-warp3.img` with `CD/os2-warp3-blue-8200-en.iso`)
installs multimedia support through Selective Install: `PcAtOs2SoundBlasterTests` (explicit, not
finished).

MINIX, SCO Xenix 386 and the QNX demo can also be fetched from inside RetroCore through the
online media list; ELKS and Slackware cannot, so make them by hand.

How the Slackware 3.3 floppies are made from the mirror:

 - Boot floppy: `bootdsks.144/bare.i`, padded with zero bytes to 1 474 560 bytes, saved as
   `slackware-3.3-boot-bare.img`.
 - Root floppy: `rootdsks/color.gz`, kept as it is (do not unpack it: the kernel unpacks it
   into a RAM disk), padded with zero bytes to 1 474 560 bytes, saved as
   `slackware-3.3-root-color.img`.
 - Package floppies A1 to A9 (needed only for the install onto the hard disk): the mirror
   holds them as folders, `slakware/a1/` to `slakware/a9/`, not as disk images. For each
   folder, make an empty DOS-formatted 1.44 MB floppy image and copy every file of the
   folder onto it, for example on Linux `mkfs.fat -F 12 -C slackware-3.3-a1.img 1440` then
   `mcopy -i slackware-3.3-a1.img a1/* ::`. Setup's "Install from floppy disks" asks for
   them in turn.
 - The Slackware tests give the machine 15 232 KB of extended memory, because the root
   floppy is unpacked into memory.

SCO Xenix 286 2.1.3 installs and logs in on the 286
(`PcAtScoXenix286InstallTests.ScoXenix286_InstallsFromFloppies_StartsFromTheHardDisk_AndLogsIn`).
Not working yet: IBM Xenix 2.00 reaches only its maintenance-mode `#` prompt; nothing has been
tried on `pcat486` beyond PC-DOS (its BIOS has no drive table, so disks over 62 MB are
refused). The open work is in `src/docs/pcat386-boot-plan.md`.

### Serial ports

The ports are the AT adapter's NS16450 UARTs. COM1 is at `0x3F8` (IRQ 4) and COM2 at `0x2F8` (IRQ 3).
A third and fourth port use the usual addresses: COM3 at `0x3E8` (IRQ 4) and COM4 at `0x2E8` (IRQ 3).
Each port is an ISA card in a slot: the card `serial` with one port, its jumper set to COM1, COM2,
COM3 or COM4 (IBM's adapter has only COM1 and COM2; see the BUGS row "PC/AT serial card COM3 and
COM4"), or the AST FourPort (`fourport`) with four. A card takes one slot whatever it carries. A new
machine has COM1 in slot 1 and COM2 in slot 7, and leaves slot 4 empty for a third port, a second
network card or anything else.
The machine settings name the first four **tty0** to **tty3**, so COM1 is tty0. Each fitted port gets a
terminal tab beside the screen, titled **COM1** to **COM4**. Typing in that tab sends keys down the
line, and what the guest sends shows there.

| Port | Setting | Tab | Xenix device |
|------|---------|-----|--------------|
| COM1 (`0x3F8`, IRQ 4) | `tty0` | COM1 | `/dev/tty1a` |
| COM2 (`0x2F8`, IRQ 3) | `tty1` | COM2 | `/dev/tty2a` |
| COM3 (`0x3E8`, IRQ 4) | `tty2` | COM3 | |
| COM4 (`0x2E8`, IRQ 3) | `tty3` | COM4 | |

In Xenix, `/dev/tty01` is a console screen on the machine's own display, not a serial port: output
sent there never reaches a COM tab.

Both ways run at the speed the guest set the port to: a byte takes one character time on the line,
and the chip's "transmitter empty" interrupt comes once per byte, as on the real adapter.

Which ports exist is the card list: the Cards tab of the machine settings window, or
`--isaN=serial,port=COM3` (`--isa4=fourport` for four more). What each port is connected to is the
`ttyN` setting, or `--isaN.portM=CONNECTION` in the card list. Each works as a `--machine-args` flag for
`retrocore-cli` (`--isa4=serial,port=COM3 --tty0=tcp-server:2323`) and is listed by `machine.info`.

Since 2026-11-18 the slots are the only place that says which cards are fitted. The older settings
`serial-ports`, `adlib`, `ne2000`, `ne2000-io` and `ne2000-irq` are no machine settings any more. An
old .ini line that still names them works: each becomes cards in the free slots of the card list
(`serial-ports=4` on the default cards puts COM3 in slot 4, and COM4, which finds no free slot, is left
out with a message naming it). Old saved settings are turned into the saved card list once, at the
next start, and never written again.

In the Configure dialog each serial port of the card list is a dropdown
(Terminal, Telnet server, Telnet client, Modem, Serial mouse, Nothing); picking Telnet server or Modem shows a
port number field (0 for a modem that takes no calls), and Telnet client a host name and a port number field, each checked as you type.
The dialog builds the text below from them, so the flag, the saved setting and the dialog always agree.

| Setting | Values | What it does |
|---------|--------|--------------|
| `tty0` … `tty3` | `terminal` (default) | A terminal on the line: the port's tab. DCD, DSR and CTS are on. |
| | `tcp-server:PORT` | A telnet server on TCP port PORT; whoever connects is on the line. |
| | `tcp-client:HOST:PORT` | The line is a telnet connection to HOST:PORT. |
| | `modem` or `modem:PORT` | A Hayes Smartmodem 2400, built from Hayes' own user's guide. The guest gives it AT commands; its phone line is TCP. `ATDT` with a host name or address (`ATDTbbs.example.org:23`) calls that host; `ATDT` with digits only (`ATDT2323`) calls that TCP port on this computer, so two emulated machines can call each other. A number listed in the modems' phone book (the `modem-phonebook` table on the Ports page, saved with the setup; in an .ini script `machine.start pcat386 --args "--modem-phonebook=5551234=127.0.0.1:2323"`) calls the host and port listed for it instead, so a guest that only dials telephone numbers reaches a network service. With `:PORT`, a TCP connection to PORT rings the modem (RING, and RI on the port) and `ATA` or S0 answers it. DCD, DSR and CTS follow the modem's `&C`, `&S` and `&R` settings, and DTR from the guest acts as `&D` says. A command the model does not do yet stops the machine with a "not modelled" error instead of a false OK. |
| | `isp` | The same Hayes modem, but its phone line reaches the emulated ISP inside RetroCore: any number connects (`ATDT5551234`), a text login takes any name and password, then the line carries SLIP to the internet through the built-in NAT. The guest's address is 10.0.2.15, the gateway 10.0.2.2, the name server 10.0.2.3, the largest packet 1006 bytes. In an .ini script: `machine.start pcat386 --args "--tty1=isp"`. |
| | `isp-slip` | As `isp`, with no text login: SLIP starts as soon as the call connects. |
| | `none` | Nothing connected: every modem input is off. |
| | `mouse` | A two-button Microsoft serial mouse, moved by the host mouse. It takes power from RTS: when the guest raises RTS it answers `M` 14 ms later, then sends a 3-byte packet for each move or button change. |

Serial terminals are tested on two systems (the tests are run by name; they boot the OS):

- SCO Xenix 386: `enable tty1a`, then root logs in on COM1 (tty0) and runs a command there
  (`PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_LogsInOnASerialTerminal`). The standard
  disk's `/usr/lib/uucp/Devices` says COM1 has a Hayes modem, so getty first sends the modem a
  hang-up (`+++ATQ0H`) and waits for its answer. On a terminal, press Return twice to get `login:`,
  or take the `ACU tty1A` line out of that file.
- SCO Xenix 386 over the modem: with `--tty0=modem:PORT`, `enable tty1a` makes Xenix's dialer set
  the modem up (`+++ATQ0H`, then auto-answer and hang up when DTR drops); a TCP connection to PORT
  is answered, root logs in over the call and runs a command, and `exit` hangs the call up
  (`PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_AnswersACallOnTheModem_AndLogsIn`).
- MINIX 2.0.4: a `tty00` line in `/etc/ttytab` gives `login:` on COM1 (tty0), and the name typed there is
  answered with `Password:` (`PcAtMinixBootTests.Minix_HardDisk_GetsALoginPromptOnASerialTerminal`,
  and through the window's own host and COM1 tab,
  `PcAtMinixTerminalTabLoginTests.Minix_LoginPromptOnTheTty0Tab_AnswersWhatIsTypedThere`).

### Hardware references

Clean-room behavioural references — cite before guessing hardware. RetroCore is MIT;
none of these are copied, only summarised by path / port / register.

- **MAME-derived spec (primary)**: `E:\Dev\Emulators\mame\PC_AT_286_386_MAME_SPEC.md`
  (AT-vs-XT deltas, memory/I/O maps, interrupt + DMA architecture, 14-phase bring-up,
  test matrix). Source tree: MAME 0.277 at `E:\Dev\Emulators\mame` —
  `src/mame/pc/at.cpp` (`at_state`), `src/devices/machine/at.{h,cpp}` (`at_mb_device`),
  the per-chip devices (`pic8259`, `pit8253`, `am9517a`, `mc146818`, `at_keybc`,
  `8042kbdc`, `upd765`, `idectrl`, `pc_vga`).
- **8042 keyboard controller** (behavioral, no MCU ROM): MAME `src/devices/machine/8042kbdc.cpp`.
- **DOSBox / DOSBox-X** BIOS-services-in-code reference:
  - DOSBox `src/ints/bios.cpp`: <https://sourceforge.net/p/dosbox/code-0/3626/tree/dosbox/trunk/src/ints/bios.cpp>
  - DOSBox-X CPU settings (286 LMSW PE-clear protected→real path): <https://dosbox-x.com/wiki/Guide:CPU-settings-in-DOSBox%E2%80%90X>

### Build & test

```
dotnet build src\RetroCore.Machines.PCAT.csproj
dotnet test  tests\RetroCore.Machines.PCAT.Tests.csproj
```

The Bochs-rombios boot tests (`Boot_486_...`) run the real LGPL firmware when it is present
in the ROMs folder and `Assert.Ignore` where no ROM is supplied. `PcAtDerailFinderTests`
holds the `[Explicit]` stall diagnostics (`Diag_386_where_rombios_stalls`,
`Diag_486_where_rombios_stalls`, `Sweep_386_real_bioses`) that write a ring trace of the
last instructions before a BIOS stops.

Note on `CpuClockHz`: the PC/AT run loop ticks the device scheduler once per retired
instruction, so the machine's clock figure is an instructions-per-second pace, not the
crystal. The 386 uses 4 M/s; at the 16 MHz crystal value the DTK 386 BIOS failed its
"8254 ERROR" timer test because too few PIT clocks passed between its write and its latch.

### Status

**The ISA cards are in their own package** since 2026-11-18: serial, AST FourPort, parallel
printer adapter, AdLib, game port, NE2000, NE1000 (the 8-bit Novell card, `--isa7=ne1000,io=320,irq=3` puts it in the 8-bit slot 7), the AT disk adapter, the second IDE channel and the
VGA card are in `RetroCore.Devices.Isa`, shared by every PC-family machine (the Sound Blaster is
in `RetroCore.Chips.Creative`). The card-list code of the board (slots, card list, serial lines
and consoles, printers, game port joysticks, NE2000 station addresses) is in the PC-family board
base `RetroCore.Machines.PcFamily` (`PcFamilyMachineBase`), which `PcAtMachineBase` derives from.
This package keeps the machines and their own data: the slot widths, the default card list
(`PcAtDefaultCards`), the disk adapter, second IDE channel and video card built around the AT's
own chips, how a slot reaches the two 8259s and two DMA controllers, and the older card settings
(`PcAtMachineBase.IsaCards.cs`). Card ids, saved card lists, .ini lines and help text did not
change.

**`pcat386` boots PC-DOS 3.30** from floppy with the real DTK 386sx BIOS 4.26. Beyond the CPU
fixes below it needed the instruction pace (see the note above) and the CMOS display-type
field: with a VGA option ROM installed, the equipment byte's video bits must read EGA/VGA and
not CGA, or the DTK BIOS stops at "Display card mismatch, run SETUP" waiting for a keypress.

**`pcat486` boots PC-DOS 3.30** from floppy with the LGPL Bochs rombios + VGABIOS. Three
CPU fixes landed for it (32-bit EIP fetch, the cached segment base surviving the PE clear on
386+, and IDT fault escalation #GP/#NP → #DF → shutdown → reset) plus the rombios boot-order
bytes in CMOS 0x3D/0x38. Both variants also boot PC-DOS from the IDE hard disk, which
needed four fixes in the shared ATA package: the software reset (BSY while SRST is held, plus
the post-reset signature), an absent device reading back zero instead of all-ones, the
IDENTIFY string field lengths (words, not characters, so the model number no longer overruns
the capability words), and IDENTIFY words 4 and 5.

**`pcat286` boots.** With the real **OpenAT** BIOS (a redistributable VARCem/Annabooks
dump) the 286 completes full POST — RAM / video / equipment / keyboard / memory-size /
timer / RTC / floppy / hard-disk checks, the protected-mode extended-memory test (returning
to real mode via the 286 shutdown→reset handoff), and the option-ROM scan — and reaches the
BIOS bootstrap monitor (`SysVue>`), rendered to the CGA text page.

**Other operating systems on the 386** (tests run by name, the media is not in the
repository): SCO Xenix 386 2.3.4 installs from its floppies, logs in and compiles C
(`PcAtScoXenix386InstallTests`). QNX 4.0's 1.44 MB demo floppy, with 15232 KB of extended
memory, runs its set-up screens and starts the Photon desktop at 640x480 in 16 colours with
the demo's web browser (`PcAtOtherOsBootTests.Qnx4Demo_On386_ShowsTheDemoBrowser`, which
saves this picture):

![QNX 4.0 demo floppy: Photon and the demo browser on pcat386](docs/images/qnx-4.0-demo/05-demo-browser.png)

Wired and working: dual cascaded 8259 PIC, 8254 PIT (with the port-0x61 refresh toggle),
dual 8237 DMA, the **8042 keyboard controller**, the **MC146818 RTC/CMOS**, the port-0x61/0x92
system-control latches, **IDE/ATA hard disks** (IDENTIFY + sector read/write verified through
the 0x1F0-0x1F7 ports), the uPD765 floppy, and the PC speaker.

To install DOS: create/mount a hard-disk image (`CreateHardDiskImage` / the `hdd` storage
slot), boot a DOS install floppy, then `FDISK` / `FORMAT` the IDE disk and install. See
`TODO.md` for the remaining work (file-persistent IDE images; the 486 IDE boot; a real
386 BIOS for `pcat386`).

### Licence

MIT. © 1985-2026 Ronny Hansen / RetroCore Labs. Bundled BIOS/VGA-BIOS images are
**not** part of this package and carry their own licences (LGPL for SeaBIOS / VGABIOS;
copyright for real ROM dumps you supply).

## Controller ports

Joysticks: with the game port card (`gameport`) or a Sound Blaster with its joystick jumper on (`sb20`, `joystick=on`, the default) fitted, the machine has controller ports `joystickA` and `joystickB`; without one, none. Both cards use the one PC game port of `RetroCore.Buses.Isa` (`PcGamePort`). See `src/docs/architecture/controller-input-design.md`.
