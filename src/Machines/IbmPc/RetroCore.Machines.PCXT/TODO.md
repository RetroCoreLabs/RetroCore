# TODO — RetroCore.Machines.PCXT

```status
package: RetroCore.Machines.PCXT
phase: BOOTS — BIOS choice (2026-11-20): IBM 05/09/86 (default), IBM 01/10/86 and IBM 11/08/82 start to cassette BASIC, GLaBIOS and the Turbo XT BIOS to their banners (XtBiosChoiceTests, Explicit); CGA card by default (MDA card the other choice), parallel printer card in slot 5, NE1000 in slot 6
boots: yes from FLOPPY - CP/M-86 1.10 boots from its 320 KB (PC/XT build) and 160 KB (PC build) disks to A>, DIR, STAT, PIP to B: (2026-11-21, XtCpm86Tests, Explicit; docs/cpm-86.md); QNX 2.15C boots, logs in and runs date and files (2026-11-20, XtQnx2Tests, Explicit, passed; docs page in the PC/AT package, docs/qnx-2.md); PC-DOS (2026-09-06 measured: GLaBIOS POST completes - banner, "640 KB OK", FDD[2], HDD[1] - then PC-DOS loads from the mounted floppy and reaches the command prompt; anchors Boot_runs_bios_and_records_post_progress, Boot_from_pcdos_floppy_loads_dos, Keyboard_input_drives_dos_to_command_prompt, Dos_dir_command_lists_disk_contents). NOT from the HARD DISK: with hd10.img on the XT-IDE channel and no floppy, POST finishes and reports HDD[1] - so the disk IS detected - but the machine never reaches a DOS sign-on in 400 M instructions (diagnostic Diag_boot_from_xtide_harddisk, Explicit, fails on purpose to document the gap). A stock PC/XT could not boot from a hard disk at all - the system BIOS had no fixed-disk support and the Fixed Disk Adapter carried its own option ROM - so the ROM path is the faithful one: with the real XTIDE option ROM (86Box ide_xt.bin, now staged) and --hdd-bios=rom, GLaBIOS scans it (ROM[D000] Size[8 KB]) and OFFERS the disk on its boot menu as "C.HDD [C]", which proves the ROM installs and registers a fixed disk - but the boot does not proceed, and neither a C keystroke nor the text-input path changes the screen, so the stall is after the menu (diagnostic Diag_boot_from_xtide_harddisk_with_option_rom). The PC/AT variants all boot from their IDE disk, so the XT gap is in the XT-IDE / INT 13h fixed-disk path here, not in the shared ATA code.
tests: 53 / 53 green (2026-11-21, with XtFloppyBootSignatureTests; the CP/M-86 tests XtCpm86Tests are Explicit and pass); earlier 51 / 51 (2026-11-20; the five BIOS start-up tests are Explicit and pass); earlier 45 / 45 (2026-11-19, with the ISA slot tests XtNe1000Tests; the NE1000 DOS ping is Explicit and passes) (construct + reset-vector + storage-slot + smoke + BIOS boot-to-banner + floppy DOS load + keyboard/DOS command coverage + CGA banner). One Explicit diagnostic (Diag_boot_from_xtide_harddisk) documents the hard-disk gap and fails when run.
blocker: none for floppy boot. NEXT: boot from the XT-IDE hard disk - POST detects it (HDD[1]) but no DOS sign-on follows; trace the fixed-disk INT 13h path (the hdd-bios option picks host high-level emulation by default, or the real XT-IDE option ROM) the same register-by-register way the PC/AT ATA probe was traced. Then register in the retrocore-cli runner; tune video retrace timing if needed.
```

**Status:** **Briefed** (2026-05-17, 868 lines) — **STILL BLOCKED on CPU.Intelx86 landing first**
**Wave:** 2 (after CPU.Intelx86 lands)
**Briefing:** [`src/docs/architecture/pcxt-machine-port-briefing.md`](src/docs/architecture/pcxt-machine-port-briefing.md)
**Key briefing decisions:** IBM-PC/XT-class single `[Machine]` class (no variants). Wires Cpu8086 + 8259 PIC + 8253 PIT + 8255 PPI + 8237A DMA + MC6845 CRTC + uPD765 FDC + glaBIOS ROM + machine-local keyboard/POST/speaker. Regression gate: glaBIOS POST completes (Minix/DOS prompt = stretch goal).
**Briefing-agent honest unknowns (MANY):** glaBIOS GPLv3 vs MIT license conflict (**BLOCKING** — license decision needed); legacy boot milestone needs verification; **ALL major chip prereqs missing from `Chips.Intel` on master** (only Intel82586 present — 8259/8253/8255/8237 still legacy-only); MC6845 missing from `Chips.Motorola/Video` (only MC6847 present); uPD765 needs new `Chips.Nec` package decision; MDA/CGA framebuffer renderers don't exist as RetroCore chips; port 0x80 collision with DMA page registers; MC6845 CGA port range not wired in legacy
**CPU dependency:** `RetroCore.CPU.Intelx86` ❌ not yet ported
**Chip dependencies (survey first):** Intel 8259 PIC ✅ likely in `Chips.Intel`, Intel 8253 PIT, Intel 8255 PPI ✅ likely, optional 8237 DMA, MC6845 CRTC (text mode) ✅ likely in `Chips.Motorola`, MDA/CGA framebuffer chips
**Owner:** unassigned
**Last update:** 2026-05-17

## Scope

Port the PC/XT (IBM-PC-XT-style reference machine) from `Emulated.Machines/Intel/Generic8086/`. Boots Minix and similar via a small BIOS, runs CGA/MDA text or simple graphics.

## Blockers

1. CPU.Intelx86 not ported (this machine needs the CPU first).
2. Briefing pending.
3. Chip availability survey: 8259/8253/8255 confirmed in `Chips.Intel`, but verify. Framebuffer chip (MDA/CGA) status unknown.

## Quick start for the porting agent

1. Wait for `CPU.Intelx86` to be on master.
2. Read briefing + `src/PORT-STATUS.md` + skills.
3. Survey `Chips.Intel` and `Chips.Motorola` for prerequisites; port missing ones.
4. Follow briefing commit cadence.
5. Boot regression gate: Minix or another small PC-XT-ish OS reaches its prompt.
