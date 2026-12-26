# TODO — RetroCore.Machines.AtariST

```status
package: RetroCore.Machines.AtariST
phase: 5 / 7 — BOOTS TO THE GEM DESKTOP (monochrome): the DEFAULT EmuTOS now boots diskless straight to the EmuDesk desktop (Desk/File/View/Options menu bar + Trash/Printer icons + dithered work area in 640x400 mono, docs/screenshots/emutos-mono-welcome.png); original TOS 2.06 (--rom=tos) reaches the GEM desktop from a mounted .st floppy (docs/boot-mono-desktop.png). Both verified by host.screenshot.
boots: YES (to the GEM desktop in MONO) — TOS 2.06 runs through the full IAddressTranslator path, sizes RAM to 1024 KB, paints the boot screen, mounts the .st floppy through the shared storage registry, and reaches the GEM desktop in 640x400 mono. Default monitor = Monochrome. COLOUR (--monitor=color) boots to a usable 320x200x16 GEM desktop (verified live 2026-06-14). MOUSE works in both mono and colour (IKBD relative-mouse packets; the runaway was an MC6850 ACIA RDRF-on-burst bug, fixed — see NEXT item 1). FLOPPY DRIVE A: is detected on the desktop (FDC /INTRQ wired to MFP GPIP5 + YM2149 port-A drive-select so only the present drive responds; no phantom B:). JOYSTICK works through the IKBD (auto-report + interrogate; host game pads and the keyboard joystick through the shared controller code). SOUND works: the YM2149 PSG now synthesises 3 tone channels + noise + the hardware envelope (ISoundChip), AtariSTMachine implements IAudioMachine, and the SDL2 host audio callback pulls the mixer. The `--monitor=` / `--rom=` switches are forwarded to the machine by the Sdl2 host before boot; `start-atarist.bat --monitor=color` selects colour. Session arc: cleared $E013EC (DE→Timer-B), $E000FA (DRAM floats per reference, RAM sizes to 1 MB), $E01EE2 (vectored MFP IACK + GLUE interrupt priority encoder); added WD1772 .st raw-sector geometry (boot-BPB + file-size fallback) through MachineBase.AddController + Storage.RegisterSlot (shared with CPM / Dragon DragonDOS); added IConfigurableMachine with a single `--monitor=<type>` switch (enum-name parsed, forward-extensible to TT/Falcon VGA/TV). ROM SELECTION: EmuTOS (free GPL, bundlable) is now the DEFAULT OS ROM — `machine.start atarist` resolves emutos.img/etos256*.img first and boots it out of the box; `--rom=tos` switches to an original Atari TOS image (strict resolve, no silent fallback) via AtariSTMachine.SelectRom, which hot-swaps the ROM through the new SystemBus.RemoveSpaceFastMemory (fixes the fast-range shadow bug where a re-installed ROM was ignored). Two boot-progress fixtures: AtariSTBootProgressTests (TOS 2.06, explicit --rom=tos) + AtariSTEmuTosBootProgressTests (default EmuTOS), each Ignoring when its image is absent. IKBD-ACIA DECODE FIX: the keyboard/MIDI MC6850 ACIAs were mapped at consecutive bytes (data at base+1) but the ST hangs them off the UPPER data byte and wires RS to A1, so the data register is at base+2 ($FFFC02 kbd / $FFFC06 MIDI); the old map left the data read in an unmapped gap so RDRF never cleared and EmuTOS's ikbd_reset() "drain pending bytes" loop (while(ikbd_readb(5))) hung forever at the version line. Fix lives in a NEW AtariSTAciaDecoder (ST board glue installed on the bus over $FFFC00-$FFFC07) that translates the RS=A1 / A2-chip-select spacing onto the two PURE MC6850 chips (status base+0, data base+1) — the Chips.Motorola silicon model stays pure, NO stride knob baked into the chip. EmuTOS now boots PAST kbd_init AND all the way to the GEM DESKTOP (diskless): full Desk/File/View/Options menu bar + Trash/Printer icons + dithered work area in 640x400 mono (docs/screenshots/emutos-mono-welcome.png), confirmed live in retrocore-cli. SECOND FIX (MonSTer false-detection): EmuTOS's expansion-card probe reads the MonSTer RAM-expansion register at $FFFFFE00 (detect_monster → check_read_byte) expecting a BUS ERROR on a plain ST; our address decoder wrongly TOLERATED the whole upper-I/O void [$FFFC40,$FFFFFF] (read $FF, no bus error), so EmuTOS believed a MonSTer was present and called xmaddalt($400000, 8 MB) → wrote a phantom memory descriptor at $400000 → Bus Error (addr=$400008 pc=$E139EE). FIX: the MonSTer register window [$FFFE00,$FFFEFF] is no longer tolerated (bus-errors, as on real HW); [$FFFC40,$FFFDFF] + [$FFFF00,$FFFFFF] stay tolerated (TOS 2.06 reads there). (A DRAM-aliasing experiment that corrected $FF8001 to 0x05 was REVERTED — it was a red herring that did NOT fix the bus error and broke TOS 2.06's write-readback RAM sizing into a phantom 4 MB; the float DRAM model is the correct shared behaviour, $FF8001=0x08 is benign since phystop is sanity-corrected.) TOS 2.06 unaffected (still boots to the memory-test screen, sizes 1024 KB). HARD-DISK (ACSI) SUPPORT LANDED + WORKING: EmuTOS detects the ACSI hard disk and mounts its partition as GEMDOS drive C: (a C: drive icon appears on the desktop — docs/screenshots/emutos-mono-acsi.png; _drvbits $4C2 bit 2 set; 10 ACSI commands executed). New AtariSTAcsiController (Chips.Atari, IStorageCallbackReceiver) implements the SCSI boot command set (TEST UNIT READY / REQUEST SENSE / READ(6) / WRITE(6) / INQUIRY / READ CAPACITY incl. the ICD 0x1f prefix); the AtariSTDMA routes to it on the ACSI gate (DMA_CS_ACSI=0x08), shifts the CDB in per-byte, runs the data-phase RAM transfer, and asserts the ACSI _IRQ on MFP GPIP5 (active low) per byte so EmuTOS's timeout_gpip handshake works (absent targets get no IRQ → host times out = the bus-scan mechanism). DMA mode-bit decode corrected to the EmuTOS/hardware map (sector count = DMA_SCREG 0x10, was wrongly 0x08). acsi0 storage slot wired via AddController + the HardDisks MediaDirectory. Mounts the EmuTOS bootloader sdcard-acsi.img. SUCCESSOR FAMILY — PHASE 1 (Mega ST + BLiTTER) LANDED + BOOT-VERIFIED: a new AtariBlitter chip (Chips.Atari, $FF8A00-$FF8A3D) implements the full block-transfer algorithm ported from Hatari blitter.c (HOP/LOP-16 tables with need_src/need_dst flags, the 32-bit skew shift buffer, FXSR/NFSR line-edge handling, endmask read-modify-write, halftone-line rotation, run-to-completion "instant" timing) and drives MFP GPIP3 (GPU_DONE) on completion. A thin AtariMegaSTMachine subclass (Id=megast, 2 MB default) flips a new HasBlitter virtual so the base AtariSTMachine constructs/installs/decodes/IRQ-wires the blitter; AtariSTAddressTranslator.SetBlitterPresent(true) acknowledges the $FF8A00 window on the Mega ST while a plain ST still bus-errors it (so TOS records "no blitter"). EmuTOS detects the blitter and routes GEM/VDI blits through it; the Mega ST boots EmuTOS to the GEM desktop with the blitter rendering (regression-locked by AtariMegaSTBlitterBootTests — counts blits + asserts no all-black flood / no CPU derail). TWO blitter bugs found via that real boot + fixed: (1) y/x-count 0=65536 must convert at REGISTER-WRITE time (Hatari REG_X/Y_COUNT), NOT at blit start — a leftover counted-down 0 must stay 0 so the do-while loop exits, else EmuTOS's degenerate y=0 blits flooded 65536 lines and corrupted RAM (black desktop + an Address Error from a 0xFFFFFFFF pointer on menu select); (2) the NFSR "No Final Source Read" weird case must reuse the last BUS word (Hatari bus_word, set by every read AND write) and is gated on the NFSR register bit, not the runtime state — the earlier buffer-low-half approximation corrupted cursor/menu save-restore. RTC (RP5C15) DONE: new AtariMegaStRtc chip (Chips.Atari\src\Rtc\, $FFFC21-$FFFC3F odd bytes, 4-bit BCD) ported from Hatari rtc.c — host-clock-backed read-only date/time, GEMDOS-epoch year, BANK=0 + BANK=1 fake-AM/AMZ latches, mode-register bank bit; the window is already translator-tolerated so the Mega ST just installs the chip (gated by a HasRtc virtual like HasBlitter). BOOT-VERIFIED: MegaST_EmuTos_ReadsTheRtc_DuringBoot proves EmuTOS reads the RP5C15 registers during boot to seed the GEMDOS clock. **PHASE 1 (Mega ST) COMPLETE — BLiTTER + RTC both landed + boot-verified.** Next: Phase 2 STE (4096 palette + hardware scroll via Shifter extension + DMA stereo sound). See src/docs/architecture/atari-successor-machines-plan.md. **SESSION 2026-06-18 — drives, games + reference audit:** Floppy DRIVES A: + B: now ALWAYS present (two-drive media via a 2nd WD1772 multiplexed on the PSG drive-select; empty drives detectable so you can insert a disk without rebooting — FloppyDriver.AllowEmptyDrivePresent) and hard drive C: auto-mounts the default ACSI image, so all three desktop icons appear out of the box. GAME-LAUNCH PANIC FIXED: the YM2149 PSG decodes A1 only, so $FF8800-$FF88FF mirror — games poking $FF8804 (Monkey Island sound) used to bus-error→panic; PSG widened + translator tolerated range widened. .STX (PASTI) SUPPORT LANDED: clean-room parser (StxDiskImage/StxTrack/StxSector, weak/fuzzy + track-image + timing-table parse) + StxFloppyController OVERLAY (Chips.Atari, IIODevice; WD core UNTOUCHED) with weak-bit reads, Read Address (recorded IDs+CRC), Read Track (recorded track image), ID_Track-gated Read Sector; machine routes .st→WD vs .stx→overlay at mount via AtariSTDMA.SetActiveFdc(IIODevice). REFERENCE AUDIT (agents vs Hatari/MAME/EmuTOS) → FIXED: WD-core Type-I INDEX pulse (was always 0; rotation phase + status-read fallback so protection index-polls terminate), real Read Address + Read Track w/ CRC-16 (were stubs), STX fuzzy-bit polarity (was inverted), ST-DMA write-direction bit (6→8), IKBD reset 0xF1, ACIA MasterReset re-evals IRQ, MFP GPIP4 wire-AND. AUTO-BOOT PROVEN WORKING (single-step trace: bootcheck cksum=0x1234 → regsafe_call → boot sector executes at $1004); the .st/.stx GAMES still reach the desktop because their LOADERS bail for a game-specific reason (needs loader disasm at $1004 — NOT a hardware/.stx gap). Pexec launcher exposed as AtariSTMachine.LaunchGuestProgram(). Handoff: docs/atarist-session-2026-06-18-handoff.md. DEFERRED: STX timing-DRIVEN read (parse done, scheduler-paced DRQ deferred); FDC S7/S5 MOTOR_ON/SPIN_UP (chip-specific, risky); DMA error-status (redundant)..
tests: 101 machine (TOS-2.06 boot-progress fixture via explicit --rom=tos + a NEW EmuTOS-default boot-progress fixture, both Ignoring when their image is absent; corrected §8 matrix, disassembler-through-translator; NEW AtariSTAciaDecoder RS=A1/A2-chip-select board-decode tests locking the IKBD-ACIA fix; bus-error matrix extended with the MonSTer-window [$FFFE00,$FFFEFF] bus-error cases; NEW AtariMegaSTMachine integration tests — blitter present/decoded, plain-ST window bus-errors, machine-level RAM blit through the bus; NEW AtariMegaSTBlitterBootTests — real EmuTOS Mega ST desktop boot exercises the blitter without flood/derail + the RTC is read during boot; NEW Mega ST RTC present/absent + bus-readable integration tests) + 113 Atari-chip (incl. 23 AtariBlitter HOP/LOP/skew/FXSR/NFSR/endmask/halftone/multi-line tests + 11 NEW AtariMegaStRtc BCD/bank/open-bus tests + 8 AtariSTAcsiController SCSI command-decode + block-read tests) + 78 Motorola-chip (MC6850 stays pure; incl. MFP PeekInterruptVector) + 4 SystemBus fast-memory hot-swap tests (RemoveSpaceFastMemory shadow-elimination) passing. MC68K suite 1580 pass / 0 fail.
blocker: (EmuTOS mono boot - RESOLVED 2026-06-13) EmuTOS now boots to the GEM desktop in mono. The boot was blocked by a MonSTer expansion-card false-detection: our address decoder tolerated the upper-I/O void [$FFFC40,$FFFFFF] (read $FF, no bus error), so EmuTOS detect_monster probe at $FFFFFE00 thought a MonSTer was present and added phantom 8 MB alt-RAM at $400000 via xmaddalt -> wrote a memory descriptor at $400000 -> Bus Error (addr=$400008 pc=$E139EE). FIX: the MonSTer register window [$FFFE00,$FFFEFF] is no longer tolerated (bus-errors as on real HW); [$FFFC40,$FFFDFF] + [$FFFF00,$FFFFFF] stay tolerated (TOS 2.06 reads there). A DRAM-aliasing experiment that corrected $FF8001 to 0x05 was REVERTED - it did NOT fix the bus error and broke TOS 2.06 write-readback RAM sizing into a phantom 4 MB; the float DRAM model is the correct shared behaviour. TOS 2.06 unaffected (boots to the memory-test screen, sizes 1024 KB). Diagnostics (all [Explicit]) in AtariSTEmuTosBootDiagnostic: DumpEmuTosPark, EmuTos_Mono_IkbdByteStream, EmuTos_RamSizingProbe, DisasmEmuTosFaultRegion, TraceEmuTosBusError, TraceEmuTosMagnumProbe, TraceTosDerail + AtariSTScreenshotDiagnostic.EmuTos_*_NoFloppy (diskless desktop capture). (COLOUR desktop — RESOLVED 2026-06-13: once EmuTOS boots fully to the desktop the colour work area fills GREEN — 47.3% non-index-0 bitplane pixels, palette[2]=ST $070=green, docs/screenshots/emutos-color-welcome.png. The earlier all-black/white + A5=0 measurements were taken on the BUS-ERRORING boot that never finished drawing the desktop, NOT a VDI/Shifter defect. Historical investigation notes retained below for reference.) COLOUR GEM desktop renders ENTIRELY BLACK & WHITE because the VDI WORK-AREA FILL COLOUR is 0 (WHITE) instead of 2 (GREEN). PINPOINTED by capturing the fill registers (AtariSTColorDesktopDiagnostic.ProbeWorkAreaWrites, sampling only the desktop-fill PC range 0xE0E5C0..0xE0E660): at the fill RMW (PC 0xE0E64E AND.L D4,(A2) / OR.L D0,(A2)+) A5=0x00000000 (the VDI fill colour, reloaded into D6 each plane via MOVE.W A5,D6), so D6=0 → the LSR/SUBX bit-smear yields D0=D1=D2=0 → no plane bits are OR'd in → the halftone pattern is written IDENTICALLY to all 4 planes → black/white instead of green. The fill machinery is CORRECT for A5=0; the wrong INPUT is A5=0. Resolution is correct (_sshiftmod $44C = 0 = 4-plane low-res), the 4-plane fill variant runs (dispatch variants at 0xE0E5C0=1-plane / 0xE0E5D6=2-plane / 0xE0E5F2&0xE0E628=4-plane), and the smear/blit instructions pass single-step. NEXT: trace how the VDI fill colour (A5) is set before the desktop background fill — the AES vsf_color / the desktop object ob_spec colour field (EmuTOS INF_Q5=(IP_4PATT<<4)|GREEN) — and why it resolves to 0. CONFIRMED our bug via EmuTOS (ProbeEmuTosFillColour): EmuTOS — which definitively fills the colour desktop GREEN — makes 6976 work-area writes ALL value 0 on our emulator (writes the work area entirely white, no green). Two independent ROMs both lose the colour (TOS 2.06 writes a monochrome pattern with A5=0; EmuTOS writes all-zeros) → the green is lost in OUR execution of the VDI colour path, upstream of the fill, manifesting differently per ROM. Earlier mis-framing CORRECTED: the "under-fill vs mono" magnitude was a mono palette-inversion artifact (fair raw-byte content colour 12.6% vs mono 6.1%); the real defect is mis-COLOUR (monochrome), not under-fill. Diagnostics built: raw-RAM read, write-capture-with-PC-and-registers, in-process disasm, per-plane distribution (all [Explicit]). DECISIVE evidence: AtariSTColorDesktopDiagnostic.ProbeWorkAreaPlaneDistribution reads work-area screen RAM per bitplane and finds all 4 planes hold IDENTICAL data (943 non-zero bytes each) → every pixel is index 0 (white) or index 15 (black) only → the 2-distinct-colour render. The VDI fill (disassembled in-process at 0xE0E628: LSR.W #1,D6 / SUBX.L D0,D0 colour-bit smear → 0xE0E64E: AND.L D4,(A2)/OR.L D0,(A2)+ interleaved RMW blit) writes the SAME pattern to all planes. The smear+blit INSTRUCTIONS are verified correct in isolation (SUBX/LSR/AND/OR single-step all pass). So the defect is UPSTREAM of the blit: the colour value / plane-count the VDI feeds the smear is monochrome — EmuTOS desk/deskapp.c picks INF_Q1=BLACK for 1 plane vs INF_Q5=GREEN for >2 planes BY PLANE COUNT, so a wrong VDI plane-count (Line-A v_planes / screen-init read) would draw everything monochrome. NEXT: trace how the VDI/desktop derives its plane count + fill colour (Line-A init from the resolution) and why it reads as 1-plane while the Shifter is in 4-plane low-res. Earlier mis-framing CORRECTED: the "colour under-fills vs mono" magnitude was inflated by mono's palette inversion in the render metric (bit0=white renders as non-black); fair raw-byte content is colour 12.6% vs mono 6.1%. Diagnostics built: raw-RAM read, write-capture-with-PC, in-process disasm, per-plane distribution (all [Explicit]). Evidence chain: (1) EmuTOS 1.4 (GPL) reproduces it identically (colour ~0.5% / mono 99.8% fill) → the bug is in OUR hardware emulation, not the ROM (TOS-quirk hypothesis eliminated). (2) Raw-RAM-vs-render probe (AtariSTColorDesktopDiagnostic.ProbeRawScreenRamVsRender, reading screen RAM via the now-translator-aware Cpu68000.ReadByteForDebugger): colour RAW screen RAM = 12.6% non-zero bytes vs render 8.4% non-index0 — they AGREE, so the render is FAITHFUL (NOT a RenderLowRes interleave bug) and the green fill is genuinely largely absent from screen RAM. Mono RAW = 6.1% non-zero (renders 95% white because mono inverts: bit0=white). (3) EmuTOS source ground truth (desk/deskapp.c:118-123): colour (>2 planes) desktop work area = INF_Q5_DEFAULT = (IP_4PATT<<4)|GREEN → grey halftone (pattern 4) over GREEN (palette index 2) via gr_rect→bb_fill(FIS_PATTERN)→vr_recfl→vdi/vdi_fill.c draw_rect (interleaved-plane software blitter). GREEN=index2=bitplane1 set → work area SHOULD be ~25%+ non-zero; ours is 12.6% → the multi-plane green fill isn't landing while the 1-plane mono fill does. NEXT: trace the draw_rect / vr_recfl execution in colour to find the diverging CPU instruction or memory-access in the interleaved 4-plane write loop. Ruled OUT: palette, video base, raster timing, render path, ROM. EmuTOS placed at ROMs/emutos.img (GPL, bootable) as a redistributable test ROM + source oracle (docs/emutos-1.4-evaluation.md). MC68901 forward-compat hook LANDED; STE/TT/Falcon variants remain. Debugger mem/disasm reads now translator-aware (request implemented, verified live: mem.dump returns real ROM/RAM).
```

**Status:** In progress — Phase 0 of the Atari ST family port.
**Wave:** In flight
**Briefing:** `src/docs/architecture/atarist-machine-port-briefing.md`
**Owner:** —
**Last update:** 2026-06-12

Atari ST machine port (MC68000 + TOS + Shifter + MFP + WD1772 floppy).

## Why the previous `done / yes` fence was false (audited 2026-06-12)

The earlier fence claimed `phase: done / boots: yes`. That was never backed by
a boot test: the package's own test header states the wiring tests "run without"
a TOS ROM, and there is no boot regression test at all. The authoritative
audit lives in the briefing (§1.4). Headline gaps:

1. Black screen — the Shifter never latched a new-frame flag, never fired VSync,
   and was never scheduler-registered, so the host never blitted (fixed in
   Phase 0).
2. No TOS ROM auto-load on the catalogue (parameterless) ctor, so
   `machine.start atarist` parked the CPU at RAM-top executing open-bus `0xFF`
   (fixed in Phase 0).
3. `MachineBuilder` bypassed for chips (`AttachMemoryDevice` after `Build()`);
   chips hand-ticked in `Run()` instead of scheduler-driven (Phase 1).
4. No bus errors, no `$FF8001` memory-config MMU, no cartridge window (Phase 2).
5. MFP wired as a plain auto-vector level 6 instead of supplying its VR-based
   vector during IACK (Phase 3).

The full phase plan and exit gates are in the briefing.

## Follow-up work (deferred past the boot deliverable)

- **Hard-disk (ACSI) support — DONE (2026-06-13), boots/mounts drive C:.**
  EmuTOS detects the ACSI hard disk and mounts its partition as GEMDOS drive
  C: (desktop C: icon, `docs/screenshots/emutos-mono-acsi.png`). Implemented:
  `AtariSTAcsiController` (Chips.Atari) — SCSI command executor + block storage;
  `AtariSTDMA` ACSI routing (CDB shift-in on the DMA_CS_ACSI gate, data-phase
  RAM transfer, GPIP5 IRQ-per-byte handshake); `acsi0` storage slot via
  `AddController` + the `HardDisks` MediaDirectory; 8 controller unit tests +
  the `EmuTos_AcsiHardDiskBoot` / `EmuTos_Mono_Acsi` diagnostics. Remaining
  polish (deferred): WRITE-path verification with a scratch image, multi-target
  (>1 drive) support, the `sdcard-ide.img` IDE port, and reconciling any TOS
  2.06 AHDI/HDDRIVER expectations (TOS needs a driver in the image; EmuTOS does
  not). The notes below are the original implementation spec, retained for
  reference.

  ORIGINAL PLAN (implemented above): Give the ST a bootable hard disk so
  EmuTOS (which has built-in ACSI/IDE hard-disk support, unlike original
  Atari TOS which needs AHDI/HDDRIVER) can boot to the GEM desktop straight
  from a disk image instead of a floppy.

  **Why ACSI:** the ST's hard-disk port is ACSI (Atari's simplified,
  SCSI-derived 8-bit interface). It shares the SAME custom DMA chip as the
  floppy — `AtariSTDMA` at `$FF8604-$FF860D` — gated by the DMA mode register
  (`$FF8606`). When the ACSI gate is selected the DMA must route the data port
  to an ACSI command/response handler instead of the `WD17XXFDC`.

  **EXACT PROTOCOL SPEC (extracted from EmuTOS `bios/acsi.c` + `bios/dma.h` —
  the driver our default ROM actually runs, so the handler must match it
  bit-for-bit).** DMA mode-register (`$FF8606`) bits per EmuTOS `dma.h`:
   - `DMA_A0   = 0x0002` / `DMA_A1 = 0x0004` — floppy FDC register select.
   - `DMA_NOT_NEWCDB = 0x0002` — ACSI: this byte is NOT the first CDB byte.
   - `DMA_CS_ACSI = 0x0008` — **gates _CS: 1 ⇒ ACSI target, 0 ⇒ floppy.** THIS
     is the ACSI-select bit, NOT 0x10.
   - `DMA_SCREG  = 0x0010` — access the sector-count register.
   - `DMA_DRQ_FLOPPY = 0x0080` — gates _DRQ: 1 ⇒ floppy, 0 ⇒ ACSI.
   - `DMA_WRBIT = 0x0100` — 1 ⇒ write (RAM→device) via the data port.
   ⚠️ **DMA-bit discrepancy to reconcile:** our current `AtariSTDMA` decodes
   `(_modeRegister & 0x08)` as "sector-count access", but EmuTOS uses `0x08`
   for ACSI-select and `0x10` (`DMA_SCREG`) for sector count. Verify/realign the
   floppy path against EmuTOS `flop.c` when adding ACSI so both gates are
   correct (the floppy currently boots, so confirm what value it actually sets).

  **`send_command()` sequence** (EmuTOS `acsi.c:448`): `set_dma_addr(buf)`;
  `control = DMA_DRQ_FLOPPY` (read) or `DMA_WRBIT|DMA_DRQ_FLOPPY` (write);
  `hdc_start_dma(control)` toggles `DMA_WRBIT` with `DMA_SCREG` set to clear the
  DMA FIFO; write `cnt` (sector count) to `$FF8604`; `control |= DMA_CS_ACSI`;
  write `control` to `$FF8606` to assert the command/select strobe; then send
  the 6/10-byte CDB one byte at a time via a **LONG write to `$FF8604`** that
  packs `(data<<16)|control` in one access (`ACSIDMA->datacontrol`,
  `dma_send_byte`), `control |= DMA_NOT_NEWCDB` after the first byte; the LAST
  byte is sent with the low control byte cleared (`control & 0xff00`); after
  each byte the driver waits on a **GPIP IRQ (MFP GPIP5, _IRQ from the ACSI
  bus)** via `timeout_gpip()`; the data phase then DMAs `cnt`×512 bytes to/from
  the DMA address; finally the status byte is read back from `$FF8604` with
  `control & ~DMA_WRBIT`. CDB[0] top 3 bits = target device number
  (`cdb[0] |= dev<<5`); opcodes >0x1e use the ICD `0x1f` extended prefix.
  `SECTOR_SIZE = 512`. So the handler is a per-byte command state machine
  (collect CDB until full → execute SCSI op → assert GPIP5 IRQ per byte → run
  the DMA data phase → present status), backed by `BlockReadDelegate`/
  `BlockWriteDelegate` for sectors. Minimum opcodes to boot: `TEST UNIT READY
  (0x00)`, `REQUEST SENSE (0x03)`, `READ(6) (0x08)`, `INQUIRY (0x12)`,
  `READ CAPACITY (0x25)`.

  **Test images already on disk** (extracted from the official EmuTOS
  bootloader, https://github.com/czietz/emutos-bootloader, MIT-licensed
  loader + GPL EmuTOS — both redistributable), placed in
  `%MyDocuments%\RetroCore\Machines\AtariST\HardDisks\`:
   - `sdcard-acsi.img` — ACSI / SCSI / IDE-with-Smartswap target. **Use this
     one** (attach as ACSI device 0).
   - `sdcard-ide.img` — IDE-without-Smartswap target (for a future IDE port).
   - `emutos-bootloader-readme.txt` + `LICENSE-emutos-bootloader.txt` — the
     project's notes + licence.
   Each image is an Atari hard-disk layout: root sector + partition table +
   boot code + a TOS/PC-compatible FAT16 partition holding a US-English EmuTOS.
   (The `.img` files are ~948 KB here; the project's "min 256 MB" refers to
   the physical media you'd flash, not the image file.)

  **Work needed:**
  1. **ACSI/HDC handler chip** (new, in `Chips.Atari`) that the `AtariSTDMA`
     routes to when mode bit 4 (HDC) is set. It implements the ACSI bus
     protocol: the host strobes a 6-byte command (target-ID byte in the top
     3 bits + a SCSI-style CDB) one byte at a time through the DMA data port
     with the A1 line distinguishing command vs. data phase, then the device
     returns a status byte; DMA data phases transfer 512-byte sectors to/from
     RAM via the DMA base address. Implement the minimum SCSI command set
     EmuTOS issues: `TEST UNIT READY (0x00)`, `REQUEST SENSE (0x03)`,
     `READ(6) (0x08)`, `WRITE(6) (0x0A)`, `INQUIRY (0x12)`, and
     `READ CAPACITY` if probed.
  2. **Block-device backing** — register a new `acsi0` controller via
     `MachineBase.AddController` + a `Storage.RegisterSlot` for
     `MachineMediaType.HardDisks` (mirror the existing `floppy0` slot at
     `AtariSTMachine.cs:839`), so `StorageManager.MountFromData` /
     `ReadBlock` / `WriteBlock` back the ACSI target 0 from the mounted
     `.img`. The `[MediaDirectory(MachineMediaType.HardDisks, "HardDisks", ...)]`
     attribute is already declared on the machine.
  3. **DMA routing** — in `AtariSTDMA`, when mode bit 4 = HDC, forward data-port
     reads/writes + the sector-count/DMA-address machinery to the new ACSI
     handler instead of `_fdc`. Keep the floppy path untouched when bit 4 = 0.
  4. **Boot path** — EmuTOS's ACSI driver reads the boot sector from ACSI
     target 0, validates it, and chains its boot code; no machine-side boot
     hack. (Original Atari TOS would additionally need AHDI/HDDRIVER installed
     in the image — out of scope; EmuTOS is the supported HD-boot ROM.)
  5. **Testing** — add an `[Explicit]` boot diagnostic that mounts
     `sdcard-acsi.img` on `acsi0`, boots EmuTOS, and asserts it reaches the GEM
     desktop (or at least the EmuDesk menu bar) rendered from the hard disk —
     the host-screenshot proof, same pattern as the floppy boot screenshots.

  **Reference for the ACSI/DMA block protocol:** the existing storage-callback
  pattern (`BlockReadCallback`/`BlockWriteCallback` via `AddController`) and the
  Sun/Mac SCSI controllers in the repo (NCR5380 family) for the SCSI command
  decode; ACSI is essentially SCSI CDBs over an 8-bit handshaked bus with the
  DMA doing the sector moves. Note the current EmuTOS boot still bus-errors in
  BIOS init (the `0x00400000` alt-RAM memory-descriptor write — see the
  `blocker:` fence above) BEFORE the hard-disk boot phase, so that must be
  fixed first for an end-to-end HD boot to succeed.

### Open issues found in live Sdl2 testing (2026-06-13) — prioritised

ALIGN EVERY FIX WITH REFERENCE CODE (never guess): EmuTOS source is the ROM
spec, Hatari is the hardware spec. Locations + key files are in the memory
`reference_atarist_code` (EmuTOS temp source, Hatari `E:\Dev\Emulators\68k\hatari`,
MAME `atarist.cpp`). Mouse-wiring pattern is in memory `reference_mouse_interface_pattern`.

1. **Mouse — WORKING (RESOLVED 2026-06-14, verified live in mono + colour).**
   `AtariSTMachine` implements `IPointerInputMachine`; `MovePointer` ACCUMULATES
   host motion into the IKBD (ADB-style coalesce, `AccumulateMouse`), which emits
   one relative-position packet per scan (header `$F8|left($02)|right($01)`, dx,
   dy — verified against EmuTOS `bios/ikbd.c`). The IKBD command parser was made
   table-driven with the authoritative Hatari `KeyboardCommands[]` parameter
   counts (it previously mis-parsed multi-byte command params as commands), and
   the Y-axis-origin commands (0x0F/0x10) are honoured.
   ROOT-CAUSE BUG (the "cursor runs to a corner, never comes back" runaway) was
   NOT in the mouse code — it was the **MC6850 ACIA** clearing RDRF on a data
   read even with more bytes buffered. The IKBD's 3-byte packet lands in the
   ACIA FIFO faster than the CPU services one IRQ; EmuTOS's `_int_acia`
   (`bios/aciavecs.S`) drains in a loop polling MFP GPIP4 level, so when the IRQ
   released after byte 1, dx/dy were stranded and the next packet desynced. Fix:
   RDRF now reflects FIFO-non-empty after a read so the IRQ stays asserted until
   the burst drains (commit 4b8d3f96c; memory `project_mc6850_rdrf_fifo_burst`).
   Host also scales SDL window-pixel motion to guest pixels
   (`Sdl2FramebufferBlitter.MapHostDeltaToGuest`, mirrors Hatari
   `sdl/gui_event.c`). Reference example: `MacIIciMachine.cs`.

2. **Drive A: floppy detection — RESOLVED (2026-06-14).** EmuTOS now shows
   drive A: on the desktop (`_drvbits` $4C2 bit 0; regression test
   `EmuTos_FloppyDriveADetected` asserts 0x01 — A: present, B: absent). BOTH
   candidate gaps were real: (a) the WD1772 `/INTRQ` reached only the DMA
   chip's `HandleINTRQ` and never MFP GPIP5, so `flopcmd()`'s `timeout_gpip()`
   ((gpip & 0x20)==0) always timed out before reading TRACK0 — now the FDC
   `/INTRQ` and the ACSI/HDC IRQ are wire-OR'd onto GPIP5 (`UpdateDiskInterrupt`);
   (b) the PSG port-A drive-select was unwired, so the single-unit FDC answered
   drive 1's RESTORE with drive 0's media → phantom drive B:. The FDC gained a
   default-true `DrivePresent` gate (Dragon/single-drive boards unaffected),
   driven from the decoded YM2149 port-A line (bit1 = drive0 sel active low),
   so RESTORE on the absent drive 1 returns SEEK_ERROR (no TRACK0). Commit
   810240bfc. `flop_detect_drive` / `convert_drive_and_side` (EmuTOS
   `bios/floppy.c`) + `timeout_gpip` (`bios/mfp.c`) were the spec.

3. **EmuTOS welcome/boot-info screen ~50%-right shift — RESOLVED (2026-06-14).**
   This was a symptom of the live host display-scaling bug (item 4b): the
   welcome/info block was being drawn into a mis-scaled framebuffer. Once the
   dynamic `DisplayCapabilities.XFactor/YFactor` resolution scaling landed, the
   welcome screen is positioned correctly (confirmed live). Not a Line-A
   `v_cel_mx` defect after all.

4b. **Live host display-scaling — FIXED (2026-06-13).** The live SDL2 host
   rendered the mono (640x400 high-res) desktop with HORIZONTAL DOUBLING —
   vertical stripes + 2x-wide menu text ("shitty black-and-white graphics") —
   even though the Shifter's `GetDisplayBuffer` and the batched `RenderFrame`
   both produced a correct 640x400 image (proven by `EmuTos_LiveHostPath` →
   `docs/screenshots/emutos-livehost.png`, which is clean). Root cause: the Sdl2
   runner scaled the framebuffer by the STATIC `[Machine] XFactor/YFactor`
   (320x200, 2x2 = the LOW-res values) for every mode, so high-res 640-wide
   content was doubled. Fix: display chips that change resolution at runtime now
   publish DYNAMIC `DisplayCapabilities.XFactor/YFactor` (Shifter: low 2x2, med
   1x2, high 1x1 → Width*XFactor=640, Height*YFactor=400 always); the host
   prefers them, falling back to the static attribute for fixed-res machines
   (Tiki/Mac/Sun3/Dragon unchanged). THIS is why "colour not fixed" was reported
   live — the user was in MONO (the bat default) seeing the doubled high-res
   desktop. The colour-FILL (green low-res, see blocker fence) is a separate item
   and was always rendered correctly by the Shifter. NEXT: re-verify live in both
   mono (should be clean now) and colour (`--monitor=color`).

4. **Display resolutions — VERIFIED + REGRESSION-TESTED (2026-06-14).** All THREE
   modes via `$FF8260 & 3` work: 0 = Low 320×200×16 (4 planes), 1 = Medium
   640×200×4 (2 planes), 2 = High 640×400 mono (1 plane); value 3 (invalid) falls
   back to low res (no crash/stale UI). (a) MEDIUM res renders correctly — the
   2-plane interleave (plane0/plane1 per 16-px group, 4 bytes/group, big-endian,
   index = p0 | p1<<1) is locked by `MedRes_Render_*` tests; (b) `$FF8260` IS
   switchable at runtime (Shifter `WriteByte` updates `_resolution` live; GetDisplayBuffer
   re-renders + republishes per-mode caps: Low 320×200×16 scale 2×2, Med 640×200×4
   scale 1×2, High 640×400×mono scale 1×1, all → 640×400 logical); (c) decode +
   invalid-3 + per-mode plane-count/colour-depth cross-checked vs Hatari `src/video.c`.
   Comprehensive Shifter render-content + runtime-switch regression tests added
   (commit 4e4f506bc): plane interleave per mode, per-group RAM stride, MSB-first
   pixel order, palette mapping, invalid-mode fallback, low↔med live switch, and an
   end-to-end `$FF8260` → GetDisplayBuffer → RenderMedRes → palette → caps path.

- **Joystick wiring through the IKBD — DONE (2026-06-14).** `IKBDController`
  tracks two digital joystick ports + their report mode (commit a15cae92d):
  redone 2026-11-18 from the ikbd protocol document: port 0 is the mouse
  after a reset and a joystick after a joystick command, the fire buttons are
  the mouse button wires, and event reporting, interrogation, monitoring,
  fire button monitoring, keycode mode, disable and the status inquiries are
  all built. Direction bits UP=0x01/DOWN=0x02/LEFT=0x04/RIGHT=0x08/FIRE=0x80
  (no Atari document names them: Nuget/BUGS.md row). The machine declares
  two controller ports in hardware order: `joystick0` (the mouse socket, pad
  2) and `joystick1` (pad 1). Tests `IKBDJoystickModeTests`,
  `AtariSTJoystickPortTests`.

- **Sound — YM2149 PSG audio DONE (2026-06-14).** The YM2149 was a register
  stub; it now implements `ISoundChip` with full synthesis (commit 7ed9e0478,
  `YM2149.Sound.cs`): 3 square tone channels (f=clock/(16·TP)), noise (17-bit
  LFSR, clock/(16·NP)), the 32-level hardware envelope (all 10 shapes), the R7
  mixer gate and the fixed/envelope volume through a ~1.5 dB/step log DAC.
  `Render` is pull-driven at the host audio rate (clock/8 internal step,
  box-averaged). `AtariSTMachine` implements `IAudioMachine` (SoundMixer + PSG);
  the SDL2 host audio callback pulls `Mixer.Render` automatically. 9 sound
  tests (tone frequency, silence, envelope, pan/mute). `PsgClockHz` is settable
  for future AY machines (CPC/Spectrum). Verify live: GEM key-click / a game's
  music in `start-atarist.bat`.
