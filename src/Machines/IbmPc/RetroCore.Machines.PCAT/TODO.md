# TODO — RetroCore.Machines.PCAT

```status
package: RetroCore.Machines.PCAT
phase: BOOTS — four boards (pcat286, pcat386, pcat486, pcat486-cs4031) with real or LGPL BIOSes, ISA slots filled from a card list; which operating system runs on which board is in docs/README.md
boots: YES — 286 (Award 286 BIOS): PC-DOS 3.30, MINIX 2.0.4, ELKS 0.9.2, QNX 2.15C and 2.21 (floppy), SCO Xenix 286. 386 (DTK 386sx BIOS): PC-DOS 3.30, MINIX 2.0.4, Slackware 3.3, QNX 2.15C and 2.21 (floppy; 2.21 also installed on the IDE disk, starts in protected mode), QNX 4.0 demo, SCO Xenix 386. 486 CS4031 (its AMI BIOS): PC-DOS, Windows 3.11, Windows 95, OS/2 Warp 3, MINIX, ELKS, Slackware, QNX, SCO Xenix 386, and the MS-DOS 6.22 and FreeDOS 1.3 installers. Plain 486 (Bochs BIOS): NO since 2026-11-10 — the early i486 SX has no CPUID and the Bochs BIOS restarts for ever (Nuget/BUGS.md, "PC/AT 486 with the Bochs BIOS does not boot")
tests: the OS boot tests are [Explicit] and run by name; each board's tests and their last result are listed in docs/README.md
storage: BOTH the floppy (uPD765, now IStorageCallbackReceiver) and the IDE hard disks (AtaHardDisk) flow through MachineBase's block-device manager (StorageManager) via AddController. uPD765 keeps its legacy LoadDiskImage path for PC/XT. Hard-disk images are never grown (2026-11-03): the drive gets the geometry of the BIOS drive type that holds the image, the sectors the file does not hold read as zeros and refuse writes as a disk error (IDNF), and a fixed VHD is read as its disk bytes. A new disk is made at exactly one drive type of the loaded BIOS with machine.newdisk or the Storage window's "New disk..." button. A file in Media/Disks is never mounted as a hard disk, nor a file in Media/HardDisks as a floppy.
blocker: none on the 286, 386 and CS4031 boards; the plain 486 needs a 486 type with CPUID
```

**Status:** **Phase 1-2 landed** (2026-06-24) — spec-aligned memory map + dual DMA + page registers + A20 board latch. Scaffold (Phase 0) before it.
**Variants:** `pcat286` (Intel 80286), `pcat386` (Intel 80386) and `pcat486` (Intel 80486, added 2026-09-06 because the Bochs rombios needs CPUID), via the unsealed-base + thin-subclass pattern (`PcAtMachineBase` + `PcAt286Machine` + `PcAt386Machine` + `PcAt486Machine`).

## Next work (added 2026-11-04, from Ronny)

### 1. Every OS that works on the 286 and 386 must also be tested on the 486

Once an OS boots on `pcat286` and `pcat386`, run the same boot on `pcat486` and add the
same kind of test (Explicit, reaches the login or shell). The OS list today:
 - MINIX 2.0.4: login on the 286 and 386 from floppy and hard disk. 486 not tried.
 - IBM Xenix 2.00: `#` prompt on the 286. 386 and 486 not tried.
 - SCO Xenix 286 2.1.3: stops at "Hard Disk Initialization" (open).
 - SCO Xenix 386 2.3.4: stops during start-up (open, Nuget/BUGS.md).
 - QNX 4: stops on a kernel protection fault (open, Nuget/BUGS.md).
Known 486 limit to check first: the 486 runs the Bochs BIOS, which keeps no fixed-disk
type table, so hard disks over 62 MB are refused there today (Nuget/BUGS.md, "PC/AT, hard
disk bigger than every drive type"). The 64 MB MINIX disk cannot be mounted on the 486
until that is solved.

### 2. Real serial ports, shown in the RetroCore UI as tty0 to ttyN

(2026-11-15: the ports are now ISA serial cards, `PcSerialCard`, see "Other gaps" below; the
`InstallUart` placeholders this item describes are gone.)
Today COM1 (0x3F8) and COM2 (0x2F8) are placeholders in `PcAtMachineBase.InstallUart`: they
report the transmitter always ready, throw away every byte written, never receive and never
raise an interrupt. Multi-terminal OSes (Xenix, QNX, MINIX) need real ones.
 - Use the real UART chip (`Chips.NationalSemi` `Ns16550`, or an 8250/16450 model of it)
   instead of the placeholder, with its interrupt on IRQ4 (COM1, COM3) / IRQ3 (COM2, COM4).
 - Up to four ports, COM1-COM4 at 0x3F8, 0x2F8, 0x3E8, 0x2E8. How many is a machine setting
   (command line, saved setting and help line, the runtime option rule).
 - The machine implements `IConsoleHost` so each port shows in the Avalonia UI as a terminal
   named tty0 to ttyN, N being the number of ports minus one. Follow the Sun-3 pattern
   (`Sun3Machine`, `ttya` / `ttyb` consoles).
 - Open first: the `Ns16550` row in Nuget/BUGS.md (it sends a byte the moment THR is written,
   whatever the baud rate).

### 3. Graphics for Windows 3.11

The VGA card (`Chips.Ibm` `IbmVgaCard`) already draws text, mode 13h (320x200, 256 colours)
and modes 10h/12h (16-colour planar, 640x480 in 12h, the mode the standard Windows VGA
driver uses). So the first step is to try Windows 3.11 on the VGA that exists and find what
stops it, not to add a new card.
 - Windows needs a mouse. The AT has no mouse port (the 8042 ignores the PS/2 mouse
   commands, as the real AT controller does), so that means a serial mouse on COM1, which
   needs item 2 first.
 - 386 enhanced mode uses virtual-8086 mode and paging heavily; standard mode uses 286
   protected mode. Try both.
 - A card beyond VGA (SVGA, more colours and higher resolutions) only when plain VGA works.

### 4. A full install test for every OS (phase 3 of the OS pages, added 2026-11-18)

The OS pages in `docs/` (index `docs/README.md`) say for each OS how its hard disk was built.
Three OSes have a test that builds the disk from the install media: Slackware 3.3, SCO Xenix
286 2.1.3 and SCO Xenix 386 2.3.4. For each of the others, write one Explicit test that installs
from the OS's own floppies or CD onto a blank disk, restarts from the hard disk and proves the
OS answers (a prompt read off the screen), with picture points for its page. One OS per track,
shortest first:
 1. PC-DOS 3.30: FDISK, FORMAT C: /S onto a blank disk, start from it (replaces the hand-made
    `hd10.img`).
 2. MINIX 2.0.4: install from the floppy onto a blank disk (today the ready-made 64 MB disk of
    the release is used).
 3. ELKS 0.9.2: install onto the hard disk (today it runs from the floppy only).
 4. FreeDOS 1.3: go on from the Legacy CD installer's first screen to an installed disk.
 5. MS-DOS 6.22: Disks 1 to 3 to an installed disk (today the test stops at Setup's restart;
    the rest was done by hand).
 6. Windows 3.11: Disks 1 to 6 on top of the MS-DOS 6.22 disk (done by hand today).
 7. Windows 95: from the CD with the boot floppy, to the desktop (done by hand today).
 8. OS/2 Warp 3: from the CD with the two boot floppies, to the desktop (done by hand today).
 9. IBM Xenix 2.00: first get past the maintenance-mode `#` prompt (`docs/ibm-xenix-2.00.md`).
The QNX 4.0 demo floppy does not install, so it gets no install test.

## After QNX and SCO Xenix are verified (added 2026-11-04, from Ronny)

Start these once QNX 4, SCO Xenix 386 and SCO Xenix 286 each reach a login or a shell and
those fixes are committed.

### A. More operating systems on the 386 and 486
 - Linux (an early kernel that fits a 386/486 with a few MB of memory: floppy boot first,
   then installed on the IDE disk).
 - BSD (386BSD, an early NetBSD/FreeBSD for i386).
 - Coherent (Mark Williams Coherent for the 386).
 - MINIX 3 (needs a 386 or later; MINIX 2.0.4 already reaches login on all variants).
 Each one: a boot test that proves visible output (the login or shell prompt read off the
 screen), BUGS.md rows for every place it stops, root-cause fixes with fails-old tests.

### B. Their install media in the online media list
 - Add the archive items for every one of these OS versions to the shipped media list
   (`Media.Catalogue/src/Sources/online-sources.json`, the IBM PC/AT group, which covers
   pcat286, pcat386 and pcat486), measured item by item: image kind, floppy size, whether the
   catalogue can open it (raw images, zip and 7z yes; rar and tar.xz no - leave those out and
   say so).
 - Update `PCATOnlineMediaSourceTests` and the pinned pair count in
   `OnlineSourcesFileTests`. How the file is built and how to add, remove or test an entry is
   in the `retrocore-media-catalogue` skill.

## What the scaffold wires today (chips that already exist)

- Intel **80286 / 80386** CPU — `Cpu8086(bus, CpuLevel.Intel80286 / Intel80386)`. The CPU package already carries protected-mode segmenter, descriptor reader, task switch, call gates, X386/X486 instruction tables.
- **Dual cascaded 8259 PIC** — master `0x20-0x21`, slave `0xA0-0xA1`, slave INT on master IRQ2 (the AT topology), via `I8259.SetSlave`.
- **8254 PIT** (`I8253`, compatible) — `0x40-0x43`, counter 0 → IRQ0, counter 2 → speaker.
- **CGA video** (`IbmPcVideoCard`) — `0x3D0-0x3DF`, VRAM `0xB8000`.
- **uPD765 FDC** — `0x3F0-0x3F7`, IRQ6, **DMA1 channel 2**.
- **Dual 8237A DMA** — DMA1 (8-bit, ch0-3) `0x00-0x1F`, DMA2 (16-bit, ch5-7) `0xC0-0xDF`; **page registers** `0x81-0x8F` with the AT scrambled channel→port mapping; physical-address math for both 8-bit and 16-bit transfers.
- **PC speaker** + sound mixer, gated by the **port-0x61** system-control latch (`LambdaIOHandler`).
- **POST** diagnostic port `0x80` + **BIOS debug-log capture** (ports `0x402`/`0x403`/`0xE9`, the Bochs rombios POST log — exposed as `BiosDebugLog`, the AT boot-progress anchor analogous to PC/XT's POST codes).
- **8042 keyboard controller** (`0x60`/`0x64`) — NEW chip `Chips.Intel/Keyboard/I8042/I8042Controller.cs` (behavioral, MAME `8042kbdc.cpp` style). Self-test 0xAA→0x55, status OBF/IBF/SYS/A2, command byte, output port → A20 + CPU reset (cmd 0xFE), keyboard scan-code FIFO → IRQ1. Decorated + 6 tests. Host keyboard now routes through it.
- **MC146818 RTC / CMOS** (`0x70`/`0x71`, IRQ8) — NEW chip `Chips.Motorola/RTC/MC146818/`. UIP reads 0, VRT reads 1, reg C read-clears-flags (+ PeekByte), 128-byte CMOS. Machine seeds base/ext memory size + floppy + checksum (`SetupCmos`). **Now CLOCKED (2026-06-25)**: `Clock(in SchedulerTick)` drives the chip off emulated nanoseconds (registered at 16384 Hz) — periodic interrupt (Reg-A rate 2 Hz–8192 Hz), once-per-second clock advance (BCD/binary + 12/24-hour carry through to year), update-ended + alarm interrupts, and **Register-C IRQF synthesis** (IRQF = OR of each flag AND its Reg-B enable) driving IRQ8 on level change. 11 tests (6 + 5 new clocking/IRQ tests).
- **Memory map (spec §6)** — 640 KB conventional + video hole + system BIOS ending at `0xFFFFF` (F-segment) + reset-vector alias at the variant's address-space top + **extended RAM at `0x100000`** (286 = 1024 KB, 386 = 4096 KB).
- **Board A20 latch** — port `0x92` fast-A20 + fast-reset; 8042 output-port A20 gate; `A20Enabled` = board OR (see CPU limitation below).
- Floppy storage slot (4 drives, `.img/.ima/.dsk`); external BIOS via `RomManager` (no embedded BIOS).

## CPU limitations (documented; NOT patched here — would affect the PC/XT)

- **No high CS base at reset.** `Cpu8086.Reset()` loads CS base = `selector<<4` = `0xFFFF0` (the 8086 vector), not the 286 hidden CS base `0xFF0000` → phys `0xFFFFF0`. Boot still works because the F-segment BIOS alias carries the same reset-vector byte the 16 MB-top alias would.
- **No A20-mask input.** The CPU does not expose `INPUT_LINE_A20`/`m_amask`, so the board A20 latch records state but does not yet mask address bit 20. Full A20 gating (HMA wrap, HIMEM) needs a CPU change.

## Other gaps (lower priority)

- **LATER, parked by Ronny 2026-11-02 — DOS programs that come as a zip of loose files.** The
  Internet Archive's MS-DOS library (`collection:softwarelibrary_msdos`, a shipped PC/AT source in
  the media catalogue's `Sources/online-sources.json`) holds DOSBox zips: a folder of program files,
  not a disk image (checked 2026-11-02: `Pac-Man_1983.zip` = `PacMan/PACMAN.COM`,
  `Prince_of_Persia_1990.zip` = 31 loose files in `Ppersia/`). The PC/AT can only mount
  floppy (`.img/.ima/.dsk`) and hard-disk (`.img/.hdd/.vhd`) images, so these give nothing to
  mount. Two ways, not decided:
  1. Build a FAT disk from the zip on mount: unpack it, write the files into a fresh FAT floppy or
     hard-disk image, mount that as a second drive beside a DOS boot disk. The RetroIO library
     (sibling repository, `RetroIO.Storage.Local`) already has FAT12/16/32 file systems with
     read/write tests and `PcImageFactory` for blank floppies and hard disks.
  2. Map a host folder straight in as a drive. Open question: a real PC reads sectors, so this
     needs a disk that builds its FAT and directory sectors from the folder as they are read (and
     takes writes back), not a DOS-level shortcut.
  Until then these zips are listed for PC/AT but cannot be used; the floppy-image sources (TGOD,
  IRATA, VTDA) can.
- **Serial ports are ISA cards (2026-11-15, ISA phase 1a).** `InstallUart` is gone. Each port is
  a `PcSerialCard` (one NS16450, jumper COM1-COM4) in a slot of the machine's `IsaBus`
  (package `RetroCore.Buses.Isa`); the card list fits them. Open:
  - **Slot layout is an assumption.** The AT has eight slots, six 16-bit and two 8-bit (IBM
    announcement letter 184-097). That slots 1 and 7 are the 8-bit ones, and that the 386 and
    486 boards have the same eight slots, is not verified; `AtSlotWidths` in
    `PcAtMachineBase.cs` says so. Needs the AT Technical Reference system-board figure.
  - **The BIOS only finds COM1 and COM2.** Measured: neither the Award 286 nor the DTK 386 BIOS
    touches 3E8h-3EFh or 2E8h-2EFh during POST, so 40:04-40:07 stay 0 and DOS sees two ports
    even with four cards (test `Bios_FindsCom1AndCom2_AndCom3AndCom4AnswerOnTheBus`). The COM3
    and COM4 cards do answer on the bus, so a program that probes them itself reaches them;
    which operating systems' drivers do that has not been checked.
  - **The NE2000 boot ROM socket is not built.** Card ROM lookup, the missing-ROM message per
    card and option-ROM mapping (`IIsaSlot.MapOptionRom`) are built.
  - Bus tracing of card I/O was ISA phase 1b.
- **Card list (2026-11-15, ISA phase 2).** The machine's cards are a list of which card is in
  which slot (`IIsaCardMachine`, since 2026-11-18 in `PcFamilyMachineBase.IsaCards.cs` of
  `RetroCore.Machines.PcFamily`), set with
  `--isaN=CARD[,JUMPER=VALUE...]`, `--isaN=empty` and `--isaN.portM=CONNECTION`, which are also
  the text of an .ini line (`machine.start pcat386 --args "--isa3=ne2000,io=320"`). The
  configuration window shows a dropdown per slot, the jumpers as dropdowns, warnings under each
  slot and one Serial ports list; the commands `isa.slots` and `isa.cards` print the same. Any
  card may go in any slot; a 16-bit card in an 8-bit slot is left out with a plain-words problem,
  never refused. Up to eight serial cards (tty0-tty7, two per COM setting). The default card
  set (Ronny, 2026-11-16) is COM1 in slot 1, an NE2000 in slot 2 on IRQ 2 (IRQ 9 on the AT), the
  parallel printer card in slot 3 (378h, IRQ 7) and COM2 in slot 7, in `PcAtDefaultCards.Lines`. A card's jumper defaults are its factory settings
  (the NE2000: 300h, IRQ 3); the window marks "Factory setting." and "This machine's default."
  separately and `isa.slots` writes `irq=2 (factory 3, machine default 2)`. Open:
  - With a custom `ne2000-mac`, an extra NE2000 (a second card) gets that address with its
    number added to the last byte. That rule is ours, not a real card's. With the default
    address each card has random bytes of its own.
  - A card list saved before 2026-11-16 with an NE2000 on IRQ 2 did not write the IRQ (2 was
    the card's default then), so it now comes back on IRQ 3, the factory setting.
- **NE2000 network card (2026-11-15, ISA design section 5b).** `Ne2000Card` with its
  `Ne2000CardPorts`, on the DP8390 of `RetroCore.Chips.NationalSemi`; it is card `ne2000` in the
  card list (slot 2 of the default card set), its jumpers set there, `ne2000-mac` sets its station
  address, and `net` / `net-device` choose the host
  network (with `net` at none the card is simply not connected). The default station address
  is Novell's 00:00:1B and three random bytes, made once per machine (`Ne2000StationAddresses`):
  in the desktop app it is kept with the setup (`Setups/<board>/.in-use/Nvram/` for the running machine, `Setups/<board>/<setup name>/Nvram/` for a saved setup); retrocore-cli keeps it in `Nvram/ne2000-mac-ID.bin` in the machine's home folder; the window
  and `isa.slots` show it. Slackware 3.3, ELKS 0.9.2 (commit 8141f72fe) and Windows 95 (commit
  3f80b68d0) ping the test gateway through it (`PcAtNe2000OsTests`). Open:
  - The readings AN-887 leaves open (PROM bytes 6-13, the reset port's read value, RESET DRV
    reaching the chip, the 16-bit data port split by the I/O bus) are in Nuget/BUGS.md.
- **AST FourPort, the Async Cluster Adapter (2026-11-16).** `AstFourPortCard` with its
  `AstFourPortPorts`: four NS16450s, card id `fourport` in the card list (`--isa3=fourport,...`),
  not in the default card set. Built from AST's manual (000344-001A, June 1986, on bitsavers);
  every source is cited in the class. Its four ports are serial lines 8 + 4k to 11 + 4k for
  FourPort k, with consoles of those numbers, and take `--isaN.port1` to `port4`. Open:
  - No operating system has driven the card yet: a Linux or NetBSD boot with its driver, or
    AST's own FourPort/DOS utilities, is the next proof.
  - Interrupt sharing between two boards and the cases no source describes fail with "not
    modeled yet"; they are in Nuget/BUGS.md ("AST FourPort").
- **A20 address masking** — needs a CPU A20-mask input (see CPU limitations). Board latch +
  port 0x92 + 8042 gate are wired; the CPU just doesn't mask bit 20 yet (effectively A20-on).
- **DMA2 cascade (ch4)** — auto-granted, not a faithful HRQ/HLDA chain (no 16-bit ISA device).
- **FLOPPY BOOT TRUNCATION (separate FDC/DMA bug, NOT video).** Investigated via the
  `[Explicit]` `PcAtVgaDiagnosticTests.Diag_286_boot_attempt`. With SysVue the 286 POSTs,
  hits the FDC (398 accesses), and DOES load the boot sector to 0x7C00 (the PC-DOS 3.30 BPB
  `EB 34 90 "IBM  3.3"` is present), but the sector is **delivered truncated to 128 bytes**:
  it matches the image for bytes 0-127 then diverges (firstMismatch=128, 379/512 differ); the
  image has `55 AA` at 0x1FE but memory at 0x7DFE reads 0x0573 — the boot signature never
  arrives, so SysVue rejects the disk and stays in its monitor. The floppy DMA channel-2 byte
  count for the boot read was programmed correctly (0x01FF = 512), so the truncation is on the
  FDC side (the read stops after one 128-byte unit). (Boot DMA targets 0x7C00 conventional RAM,
  which the VGA never touches, so it is not a VGA regression.)
  - **ROOT CAUSE (DEFINITIVE, 2026-06-27).** Captured the exact bytes SysVue writes to the FDC
    data port (0x3F5) and the command FIFO the FDC parses. SysVue issues the boot-sector read
    (C=0,H=0,R=1) as `E6 00 00 00 01 00 00 00 00` — READ DATA with **N=0, EOT=0, GPL=0, DTL=0**.
    That is NOT a valid 512-byte-sector read: with N=0 a real uPD765 transfers DTL bytes (DTL=0
    => ~no data), and EOT=0 < R=1 ends the cylinder after one unit. Our FDC is merely more
    permissive (delivers 128 = 128<<N, ignoring DTL), but either way the 0xAA55 signature never
    loads, so SysVue rejects the disk. SysVue's well-formed N=2/EOT=9 reads only touch cylinder 1
    (a seek/verify). CONCLUSION: **SysVue (FOSCO 1988) is a diagnostic/monitor BIOS that does not
    perform a proper INT 19h boot-sector read — it is not a booting BIOS.** This is NOT an FDC
    bug. The PC/XT boots because PC/XT uses a real booting BIOS (different ROM), not SysVue.
    To boot the AT needs a real booting AT BIOS (Award/AMI/IBM5170) — those fully POST only after
    the 286 protected-mode CPU work lands (they currently derail at protected-mode entry). So
    286 DOS boot is blocked on the CPU, not video and not the FDC.
  - DEEPER TRACE (2026-06-27, `Diag_286_boot_read_identify`): SysVue's boot IS reached and IS a
    real read of the C=0 boot sector, but the read command is malformed (N=0/EOT=0/GPL=0/DTL=0).
    All FDC reads go through ONE send routine at F000:F70D; the WELL-FORMED reads (N=2/EOT=9/DTL=FF,
    cylinder 1 seek/verify) build their 9-byte command in one buffer, while the BOOT reads build
    theirs at the TOP of the SysVue data segment (~9F00:FFF7, just below 0xA0000) with only the
    cmd/CHS bytes written and the format fields (N/EOT/GPL/DTL) left as the zeros from the prior
    memory test. The INT 1Eh diskette param table IS correct (N=2/EOT=9/DTL=FF) — the boot read
    does NOT use it. EVIDENCE IT IS SYSVUE-SPECIFIC, not ours: (a) the same uPD765 boots the
    PC/XT; (b) the command buffer is in conventional RAM (<0xA0000), untouched by the VGA; (c) our
    FDC delivers `128<<N`, matching MAME (`upd765.cpp:1822`) and dosbox-x (`floppy.cpp:839`) which
    BOTH ignore DTL. So SysVue (atbios.rom / FOSCO) builds an incomplete boot-read command. The
    exact code reason needs disassembly of atbios.rom at the F000:74xx-75xx command builder + the
    F000:F70D sender — a focused BIOS-RE task, not an emulator bug.
  - Note: our FDC N=0 = `128<<N` matches MAME + dosbox-x (both ignore DTL); NOT a bug. (Earlier
    "minor gap" note withdrawn after checking the reference.) HYPOTHESIS (not yet proven — the
  byte-stream command framer is ambiguous): the boot-sector READ uses sector-size N=0 (128) and
  the uPD765 hits end-of-track after one unit. NEXT: trace the boot READ command's N/EOT from
  inside `UPD765FDC` (not the bus byte stream) and fix the N=0 / end-of-track / DTL handling so
  a 512-byte boot sector is fully transferred. PRE-EXISTING — unrelated to the VGA work.
  - **286 VGA DETECTION — not achievable today (VERIFIED 2026-06-27).** Tried declaring a
    `vgabios` slot on the 286 + installing the LGPL VGA option ROM at 0xC0000. Result
    (`Diag_286_vgabios_init`): the 0x55AA ROM's presence BREAKS the SysVue POST — SysVue spins
    in F000 reading the C0000 signature ~11.8M times, POST never completes (blank screen). The
    VGABIOS init at C000:0003 is never far-called (CS stays F000), so it is NOT a VGABIOS/CPU
    fault — the 1988 FOSCO SysVue diagnostic BIOS does not do the standard C0000 video-BIOS
    handoff. The 286 BIOSes that WOULD (Award/AMI/IBM5170) derail at protected-mode entry
    (pre-existing CPU). So the 286 stays on the CGA-compatible VGA (SysVue detects it as CGA);
    true VGA detection needs the 286 protected-mode CPU work + a real AT BIOS. Slot reverted.
  - **Phase 2 (later):** HLE VESA VBE 1.2 INT 10h (4F00-4F05) banked SVGA — 640×480×256,
    800×600×256, 1024×768×256 for Windows 3.11.
- **AT BIOS boot regression gate** — once POST completes, lock a debug-log anchor
  ("Booting from…" / OS prompt) with a regression test. Do NOT mark "Done" before that.
  **Device-side anchor landed (2026-06-25):** `Award286_passes_device_POST_through_protected_mode`
  asserts Award clears every device-dependent POST line (PIC, CMOS, 1664K memory-in-protected-mode)
  and reaches the CPU processor-exception test. When the CPU's IOPL/NT + protected-mode-validation
  fixes land (see `CPU.Intelx86/DOCS/80286-80386-mode-fix-prompt.md`) and the exception test passes,
  UPDATE this anchor to assert the DOS boot prompt.

## Bring-up order (per spec §19/§21)

floppy boot (wired) → IDE boot → serial mouse → NE2000 → extended-memory/HIMEM → 386
paging/V86. After every change run `pwsh src\eng\scripts\sync-port-status.ps1`.
