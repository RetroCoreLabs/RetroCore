# Mac IIci — Outstanding Work

```status
package: RetroCore.Machines.MacIIci
phase: ✅ BOOTS System 7 (floppy/SCSI) to the desktop + ✅ ASC startup chord & all sound WORKING (2026-06-15; see "## 🤝 SESSION HANDOVER 2026-06-15" below). ✅ LLE-ADB real-rate boot DONE (2026-06-18): the IIci boots to the Finder desktop with the ADB PIC firmware at its REAL 921.6 kHz rate (now the shipping default; over-tick band-aid removed) — InitADB drains at the real rate (2462 SCSI reads, non-gray, 0 F-Line). Fix = 3 stacked bugs: host→fw byte delivery (VIA Mac-shortcut never fired), GI wired-AND CB2 model (PIC trisMask=0x00 → use host VIA SR mode + live ExternalShiftOutBit pull), shift-out window timing (defer SR IFR to the firmware's 8th bit so the host waits for the slow firmware). See DOCS/ADB-REALRATE-HANDOFF.md §0. ✅ LIVE MOUSE works at the real rate too (RealRom_Boot_LiveMouse_RealRate_Works: Talk-R3 scan decodes, mouse@3 returns packets MouseTalks>0, responses clock back ResponseBits>0) — fix = ADB line-level decode calibration (low-edge bit decode + small Tsync since the firmware's sync high is only ~22 steps). Scriptable via the new mouse.* CLI commands. ✅ CURSOR TRACKS (2026-06-24): the System mouse globals RawMouse(0x082C)/Mouse(0x0830) now move with injected motion (RealRom_Boot_LiveMouse_MovesCursor_RealRate asserts RawMouse leaves its resting value; under steady positive deltas the cursor drifts to the screen corner and clamps). ROOT CAUSE (overturns the prior "host-side ADB Manager" theory — that was based on DbgHostBytesOut, the MODEM-side assembler, growing; the bytes the host CPU actually LATCHED were all 0xFF): the ADB stop-to-start delay (Tlt) in ADBBus was the ONE send timing never recalibrated to the firmware rate — it stayed at the 2 MHz-era 324/4=81, which lands just past the firmware's RA3 read window (function_065/067), so the firmware timed out and forwarded 0xFF (no-data) for every poll. FIX: made it a calibration knob (ADBBus.CalTltTicks, default 81 preserves all other callers) and set CalTltTicks=50 in MacIIciMachine.ApplyFirmwareRateAdbCalibration. Measured working window is wide/flat (20/50/70 all track; only 81 fails). Diagnostic: Diag_LiveMouse_ReplyByteFraming_RealRate (compares modem-side vs host-VIA-latched bytes). SIDE EFFECT: InitADB now does the REAL device enumeration (devices respond) instead of the old false-EMPTY fast-drain, so the ADB-init wait loop clears at ~319M steps (was <60M) — boot is still healthy (Diag_FullBoot: 2462 SCSI reads, non-gray, 0 F-Line); AdbPicFirmware_InPlaceSwap_ClearsAdbStall budget bumped 60M→450M. Possible follow-up: InitADB enumeration is slow in PIC-step time (many polls); functionally correct, not a deadlock. PRIOR HISTORY ↓ REACHES THE DISKLESS "INSERT DISK" LOOP — NO crash, NO Sad Mac (2026-06-12). With PMMU page-table + PLOAD-ATC (7578d9c3d) + 24-bit-window false-derail fix (9d86d4d75) + RBV live-VBL fix (696f74431) the boot reaches 68030 MMU-enable, the ~7.6M memory test, the Memory/Device Manager, the `.Sony` floppy-driver OPEN (24-bit ROM window: `jsr (A2,D1)` A2=0x0086C3E0 = ROM 0x6C3E0 = the .Sony DRVR at logical 0x00800000+offset; ASCII ".Sony" at ROM 0x6C3F2), and now ADVANCES into the boot-device-scan loop (133-PC routine cycling the .Sony driver 24-bit window 0x6D3xx-0x6D8xx + Device Manager/boot ROM 0x9Bxx/0xA2xx/0xA8xx/0xB0xx; final PC ~0x4080A8EC). With NO disk attached this is the diskless "blinking ?" wait. THE 0x56D6 PARK IS FIXED: it was a "wait for vertical blank" busy-poll (movea.l (0x0CEC).w,A0=RBV base; addq #2; move.b (A0),D0; btst #6,D0; beq) running with interrupts MASKED (IMask=7) and reading the LIVE VBL state in RBV reg+0x02 bit6 (inverted); our RBV LATCHED VBL (asserted each frame, cleared only by the Level-2 ISR) so with ints masked it never negated -> deadlock. MAME drives slot-IRQ 0x40 from screen_vblank() (rbv.cpp:59) = a live raster signal; RBV.Tick() now asserts VBL at frame start and AUTO-NEGATES after a ~10% vblank window (VblBlankDuration). NEXT to reach Happy Mac/desktop: attach a bootable Mac System floppy/SCSI image and verify .Sony / NCR5380 block I/O serves it. TOOLS: MC68KCpu.TryTranslateLogicalToPhysical (157fab12d) reads CPU-visible MMU-translated memory (low logical RAM is NOT identity-mapped here — physical reads show leftover memtest fill 0xAAAA/0x5555). The old "0x0B69A derail to garbage" was a FALSE ALARM (milestone test did not treat the 24-bit ROM window as legal PC space — fixed 9d86d4d75). SUPERSEDED PRIOR THEORY (kept only as history — the ADB-stall framing is DISPROVEN; see [[project_maciici_adb_not_the_blocker]]): ROOT = ADB init never runs (our HLE modem cannot complete the ROM handshake) -> VIA1 SR unconfigured -> T2 standalone interrupt derails through the transiently-clobbered vectors -> black screen (2026-06-11 PM6). The page table + PMMU + CPU interrupt gating are all VALIDATED correct (= MAME). KEY ADB ARCHITECTURE FINDING (critical diff vs references): MAME apple/adbmodem.cpp is LOW-LEVEL EMULATION -- it instantiates a real PIC1654S and runs the actual 342s0440-b.bin firmware ROM; the entire ADB handshake state machine lives in microcontroller code, NOT C++. Basilisk II adb.cpp is the ADBOp() ROM-trap (software) replacement and never models the VIA-SR hardware handshake -- so NEITHER reference gives a source-level state machine to copy. Our AppleADBModem is a hand-written HLE that INVENTS a 4-state newaction protocol (IDLE/CMD/EVEN/SYNC, attributed to macseadb88 which is not present locally) and has NEVER been validated against the firmware. The stall is a chicken-and-egg: the ROM ADB-init drives PB4/PB5 (newaction) and then polls PB3, waiting for the modem to acknowledge with a PB3/CB1 edge, BEFORE it configures the VIA SR at ROM+0xA67C (ACR=0x0C); our SetViaState only ever DEASSERTS PB3 on the early newaction transitions and only asserts PB3 as a TALK-response side effect, so the ROM never gets the handshake and never advances to configure the SR (ACR stays 0x00, 0 hits in [0xA600,0xA700)). SECONDARY ADB bugs found: (a) AppleADBModem.SetViaState early-returns when newaction is unchanged (no MAME analogue; strands a stale PB3 IRQ); (b) the modem->VIA1 CB1 clock path is UNWIRED (MacIIciMachine.cs ~401/509 TODO) so even with the right ACR our SR would not be externally clocked. RECOMMENDED ADB FIX: single-step the IIci ROM ADB-init loop in MAME (which runs the real firmware) and capture the PB3/CB1/CB2 waveform for the newaction sequence the ROM emits, then reproduce it in our HLE (and wire the CB1 path); OR disassemble 342s0440-b.bin (not present locally -- must be fetched). INTERRUPT-GATING AUDIT (user-requested): CPU side CORRECT (SetSR syncs InterruptMask, GetSR rebuilds it, ProcessInterrupt raises InterruptMask=level, ExecuteOne gates level>mask||level==7). FIX 1 APPLIED (854497ba7): MacIIci now subscribes _cpu.OnInterruptAcknowledged -> FieldInterrupts so level IRQs (VIA1/RBV/SCC are level signals) are re-presented after the CPU clears its pending level on accept (mirrors Sun3). FIX 2 (RBV AIV3 masking) REJECTED after verification: MAME set_is_aiv3() is only for the DuoDock pure pseudovia; apple/rbv.cpp never calls it for the IIci, so MAME masks the RBV with _ier exactly like our RecalcIRQs -- our RBV masking was already correct (the earlier AIV3 "gap" was a false alarm). The T2 crash is correctly-gated delivery of a genuinely-pending IRQ; gating is not the bug. CHIP REGRESSION TESTS (+127, commit b76c595e3): MOS6522VIA 68, ADB+RBV 250, NCR5380 137, Z8530 74 -- all green. The VIA T2-while-SR-uses-T2 "bug" was also disproven (MAME fires INT_T2 once per T2CH write regardless of SR mode; our code matches). NEXT: capture the ROM ADB-init newaction/PB3 handshake from MAME and reproduce it; wire the modem->VIA1 CB1 clock. Suite 40/40. Diagnostics: RealRom_Capture_Via1AcrWrites, RealRom_Capture_VblInterruptKillsBoot.
[SUPERSEDED as THE FIX — the page table is CORRECT, byte-identical to MAME; see phase. The following is kept only as accurate ROM page-table-builder REFERENCE, not a bug.] next-step: REGION-WALKER LOCATED (2026-06-11). The page-class selector is VmBuild_SelectPageClassForRegion (ROM+0x481E, renamed+commented in Ghidra), dispatched per region by VmBuild_EmitRegionFrameEntries (0x47EC) via the jump table @0x47F6 -> VmBuild_AppendFrameListEntry(level=D2), consumed by VmBuild_BuildLevelDescriptors (0x4A0C) which leaf-emits a PAGE descriptor when the entry LEVEL == the table level (VmBuild_WritePageDescriptorFromFrameList 0x4AD4). RealRom_Capture_FrameListAppends shows the main-RAM frame list (caller 0x47FE): FIRST entry frame=0x50000 LEVEL=2(B,1MB) size=1MB, then frame 0x150000.. LEVEL=3(C,32KB). So the system region maps logical 0->phys 0x50000 as ONE 1MB page; the 1MB-page mask folds frame 0x50000->phys 0 (RealRom_Capture_PageTableWalkDump). The framebuffer reserved phys 0..0x4FFFF (size 0x50000), so RAM starts at 0x50000 (only 64KB-aligned). The selector keys off LOGICAL alignment (logical 0 is 1MB-aligned) not the PHYSICAL frame alignment. FIX (undecided, needs a real-HW page-table reference since MAME skips the PMMU): (i) round the framebuffer reservation up to 1MB so RAM starts 1MB-aligned (frame 0x100000) and the 1MB page maps correctly with NO framebuffer collision (vectors land at phys 0x100000, framebuffer at phys 0); or (ii) force LEVEL C (32KB) when the chosen page size exceeds the phys-frame alignment. Ghidra fully annotated. Diagnostics: RealRom_Capture_FrameListAppends, _PageTableWalkDump, _BumpAllocCalls, _VectorTableWriter.
old-phase: Boot runs ~18M ROM instructions naturally (no boot patches). ROOT CAUSE CORRECTED 2026-06-06 (A2b trace): the stall is NOT a phantom NuBus slot. The ROM's 68030 MMU-init deliberately PAGE-MAPS the built-in-video slot-0xB framebuffer ("card RAM" frames 0,0x8000,0x10000... ~300KB = 640x480x8) and computes each frame at ROM+0x4914-0x4928 as `D0=(index<<pageshift)|status; add.l A0,D0` where A0 = framebuffer physical base. Our emulator yields A0=0 for the built-in-video VRAM base, so the frames map to physical 0; the subsequent video-RAM test writes physical 0x0-0x48000, overwriting the running ROM-copied code at physical ~0x4200 -> self-overwrite -> PC=0xAAAAAAAA. Fix point: where A0 (built-in-video VRAM base) originates. Converges with the graphics/ScrnBase track.
boots: PASSES CORE POST and reaches the ROM Test Manager serial diagnostic monitor (2026-06-07, after the banked-RAM fix). The boot now executes the full memory test, 68030 MMU/page-table setup, slot-manager built-in-video sExec, and the SCC loopback self-test (TX FE..00 on both channels completes) with NO crash, then enters the `*`-command serial monitor poll loop at ROM 0x40043DCE (reads SCC ch @0x50F04000 RR0 for RxReady; parses `*<cmd>` — confirmed it checks for '*'=0x2A and sets D7 bit19, the same protocol the MacTest project documents). With no serial peer it idles forever polling (D7 bit16 clear -> no prompt). Per MacTest Docs/SCC_DIAGNOSTIC_MONITOR.md this Test Manager monitor is the POST fault-recovery path (entered when POST_DispatchTests matches an 0xFDxx fault), so a LATER POST/chip-presence test is routing us in. Tests green: RealRom_Boot_SurvivesSlotBRamTest (no crash), RealRom_Boot_CompositeBootProgressLandmarks (14/35), the fast gate. DIAGNOSTIC-MODE GATE FOUND (Ghidra 0x40042930): the boot deterministically diverts to the Test Manager via `btst D2,D3 ; jmp 0x40843D94`, where D2=bit index=(videoSelector>>8)+3=8 (selector 5, D0=0x773F) and D3=ROM mask 0x3900 (bits 8,11,12,13=selectors 5,8,9,10). Selector 5 -> bit 8 SET -> diagnostic. Banner status all-zero (no Sad Mac) and PA0=1, so it's the forced selector path. The SCC monitor is fully DRIVABLE (channel A, `*A`=ASCII mode; IIci command set validated vs MacTest: S L B D C G 0 1 4 5 A H R M E I T supported, V/N/2/3/6/7/P/Z not; `*I`=Restart Test Manager not continue-boot; D6/D7 cleared on entry so `*R`=0). Added: Via1PortAStrap config + ForceDiagnostic()/SetVia1PortAStrap() + Sdl2CliDemo `--force-diagnostic`; DOCS/DIAGNOSTIC_MODE.md; test RealRom_Boot_MemoryProgressLandmarks (reads low-mem globals from BANK B 0x04000000 — MemTop/MemMgr/config/Ticks all up, ScrnBase=0 = screen never came up). NEXT: chase the single PRODUCER of video selector 5 (the descriptor walker 0x40002F18 only consumes it) to decide if selector 5 is itself the bug (a real IIci may yield a selector whose bit is CLEAR in 0x3900 -> normal boot). Serial protocol docs: $RETRO_REPOS\MacTest. HISTORICAL (superseded — the "needs D-cache / low-memory-loop" theory was wrong; the real cause was flat-vs-banked RAM): PAST THE 18.16M CRASH (I-cache fix), then NEW STALL needs the 68030 DATA CACHE. After the slot-0xB fill, at step ~18.70M the routine at 0x4100 returns/jumps to a corrupted value 0x55555555 (= NOT of the 0xAAAAAAAA fill pattern; SSP goes wild 0xFFFFFFCE) -> CPU runs the low-memory vector region 0x0..0x30 as code in an endless loop (RealRom_Boot_TransitionIntoLowMemoryLoop). Cause: the fill (logical 0xFBB0xxxx -> phys 0..0x4B000) overwrites the STACK/return-addresses/vectors (DATA) at the aliased physical; the I-cache protected the loop BODY but not data. MAME's CACR=0x3919 has ED=1 (data cache, write-allocate bit13=1) — its LOGICAL data cache preserves the stack (the fill writes logical-0xFBB cache entries, the stack's logical-low entries are untouched), so RTS reads the cached original return address. CONFIRMED via MAME Lua: MAME never runs low memory (wentLow=false, minPC=0x408008CC, all ROM). LIKELY FIX: the 68030 data cache (logical-tagged, write-through, write-allocate, ED-gated) — same logical-cache principle as the I-cache. CAVEAT (resolve before coding): the fill walks ~38KB (0xFBB08000..~0xFBB115FC) which would EVICT a 256-byte direct-mapped D-cache many times, so a naive D-cache would NOT simply preserve the stack — need to confirm the exact mechanism. Also the MAME wentLow=false is from per-frame Lua sampling and may miss brief RAM excursions (NOT proof MAME never runs RAM). REFINED 2026-06-07: dumped RAM at the stall — phys 0x4100 = "55 57 00 00 00..." and phys 0x4200 (the slot-0xB fill loop itself) = "55 55 ... 55 55 55 57 00 00" — both CORRUPTED/zeroed. So the fill overwrote system RAM CODE (0x4100, 0x4200; both < 0x4B000 fill region), and the boot later RE-EXECUTES that now-garbage RAM -> runs it as instructions -> jumps to 0x55555555 -> low-memory loop. The I-cache protected the loop WHILE running (the fix), but not the underlying RAM once re-fetched. So the real issue is "system RAM code is overwritten by the slot-0xB video-RAM test and reused afterwards." On real HW/MAME this must be handled by the RAM test RESTORING the original bytes (a proper non-destructive test), OR the reused code being relocated. Open question: is the stuck routine at 0x4100 the RAM-RESTORE loop (cached-before-fill via I-cache so it runs correctly and restores RAM), or does it read corrupted data? NEXT: use the MAME Lua oracle (instruction-level, not per-frame) to trace what MAME's equivalent of 0x4100 reads/does after the fill, and whether the I-cache (data writes don't evict it) already preserves the restore loop. Don't implement a second cache until the mechanism is pinned. Previously: NO — crashed at PC=0xAAAAAAAA (RAM walking-bit pattern) ~step 18,163,936. Added a flat-path bus-error policy (SystemBus.SetUnmappedAccessHandler + MacIIci NuBus 0x60000000-0xFEFFFFFF) — correct for genuine empty-slot probes but NOT this stall's cause: the framebuffer pages are MMU-translated to frame-0 RAM (a valid mapping) before reaching the bus. Root cause sits in the framebuffer-base value (A0=0) the ROM page-table builder receives for built-in video. GRAPHICS TRACK: B1 ScrnBase poller (RefreshFramebufferFromScrnBase, low-mem 0x0824 32-bit / 0x02F4 24-bit, last-good cache, VBL-driven) + B2 4 framebuffer regression tests landed; full non-Explicit suite 40/40 green.
tests: floppy gate RealRom_BootsFromFloppy_ToFinderDesktop green (System 6.0.7 from the 800K floppy through the untouched ROM and the SWIM1's IWM register set, fast 68K build, 2026-11-01). Installer gate RealRom_BootsFromFloppy_InstallDisk_ReachesTheInstallerWelcome green (System 7.0 Install disk to the Installer's welcome; the F-line bomb was a 68881 FMOVEM direction bug in CPU.MC68K, fixed 2026-11-02). fast gate RealRom_Boot_ReachesPhase1Through2_5_Landmarks green. 4 B2 framebuffer regression tests (ScrnBase 32/24-bit poll, zeroed-keeps-last-good, non-black render through BT478 palette). 11 [Explicit] NuBus/MMU diagnostics in MacIIciBootExplorationTests.cs (capture SlotManager call, trace forward from 0x40A4, disassemble RAM stall routine, trace writer of 0x424E, confirm NuBus probe, diagnose MMU translation, dump page-table walk, + A2b: page-table walk for slot 0xB, trace page-table build, capture framebuffer base, trace frame-list writer, trace video-config base writer [located the clr at ROM+0x45AC]). Musashi audit (MAME m68kmmu.h): our 68030 page-table walker is CORRECT (resolves the same descriptors to frame 0); the framebuffer base fed into the build is 0 upstream.
ghidra: 368CADFE - Mac IIci.ROM Phase 1-5 annotations unchanged. NEW: DiagTest8E_NuBus_Probe, NuBus_ProbeBusError_NoFaultHandler, NuBus_ProbeBusError_CountingHandler, InstallExceptionVector, Slot_FindAndExecSExecBlock, Slot_ValidateAndAdvanceSExecBlock. MMU_Init_68030_AddressTranslation @ 0x400042FE does ONLY pmove CRP + pmove TC (NO pmove TT0/TT1 — ROM relies entirely on page tables, TT regs legitimately 0).
blocker (immediate): PRODUCER LOCATED (A2b trace RealRom_TraceVideoConfigBaseWriter). The built-in-video framebuffer base lives in the A5 video-config block at (A5-0x64) [A5=0x3FFFF8 -> phys 0x3FFF94]. It is explicitly zeroed by `clr.l (A5-0x64)` at ROM+0x45AC, gated by `btst #13,D6 / beq 0x40004620`. D6 bit13 SET takes the clr-base-0 path (our case) and computes only size=0x50000 via helper 0x4000037e; D6 bit13 CLEAR takes the 0x40004620 path (bfffo(ramTop)->log2 RAM size -> video-mode-table lookup) which does NOT zero base. ramTop=(A5-0x60)=0x800000 (ROM+0x43CE), size=(A5-0x68)=0x50000 (ROM+0x45DC). D6 ORIGIN TRACED (RealRom_TraceVideoModeFlagsWriter): D6 = video-mode flags = (A5-0x18) [phys 0x3FFFE0], written 0x0000773F at ROM+0x4398 with dispatch selector (A5-0xd)=5; 0x773F bit13 IS set -> base-0 path is what THIS ROM deliberately selects for this video mode. MAME ALIGNMENT (maciici.cpp/rbv.cpp): MAME models the IIci built-in-video framebuffer at MAIN-RAM base (physical 0, m_ram_ptr+0), NO PMMU video remap, NO pseudo-slot/declaration ROM; monitor sense reg 0x10 returns montype<<3 = 0x30 for the default 13in RGB (same as ours). So base=0 is CONSISTENT with MAME — "supply a high base" is likely the WRONG fix. PIVOT: the bug is probably not the base value but that the built-in-video RAM test (writing physical 0..0x4B000) clobbers ROM-copied executing code / a live return address in low RAM on OUR machine, which a real IIci/MAME survives. SELECTOR ORIGIN TRACED (RealRom_TraceVideoModeSelectorOrigin): at MMU_Init entry (step 17,811,238) D2=0xDC000505 (selector low byte=5), D0=flags=0x773F. The selector/flags are produced during Phase-13 POST_InitSlotMgr (ROM+0xA70) by a config/descriptor parser around ROM+0x5240-0x5252 (selector byte cycles 0xEB,02,87,01,05 there), then survive in D0/D2 into MMU_Init. Dispatch table @0x40004558: selector 5 -> handler 0x45A6 (the base-0 clr). Ghidra annotated 0x4558/0x45A6/0x45AC/0x45DC/0x4620. LIMIT REACHED: Ghidra decompiler can't follow the A6-jump-table POST dispatch, and the parser disasm is data-misaligned, so we cannot tell from OUR side alone whether (a) the parser reads WRONG input (machine-dependent: built-in-video decl data / slot space returning 0xFF) -> base-0 is an input artifact, or (b) base-0 is deterministic for this ROM -> the real bug is RAM/overlay/code-placement (the test-routine sitting in the framebuffer's physical region). MAME GROUND-TRUTH — THEORY (b) CONFIRMED (2026-06-07): ran the IDENTICAL ROM in MAME 0.244 maciici (oracle staged at $MAME_0244; our 512KB image split into the 4 ROM_LOAD32_BYTE chips, MAME -verifyroms = GOOD) under -debug -debugscript. MAME HITS the selector-5 base-0 handler (bp 0x408045A6 fired) AND does NOT reach 0xAAAAAAAA (ran the full 24s, survived). So base=0 is deterministic + CORRECT; "supply a high base" and "selector 5 is wrong" are BOTH WRONG. The real bug is a DOWNSTREAM divergence in the slot-0xB built-in-video RAM test that our emulator gets wrong but MAME survives. ROOT NARROWED (2026-06-07, MAME oracle @8MB): MAME's built-in-video RAM test targets the SAME logical A0=0xFBB08000 we do (captured at ROM-copied routine 0x4240/0x4244) and walks up to 0xFBB115FC (=fb offset 0x95FC -> phys 0x95FC) — so MAME ALSO writes phys 0x4250, and SURVIVES. (Correction: the earlier "MAME never writes slot-0xB" was a watchpoint-on-PHYSICAL-address artifact; MAME wp matches post-MMU phys, and the fill lands at phys 0, not phys 0xFB000000.) RAM size ruled out (MAME survives at 2M and 8M). Boot patches ruled out (MacIIciBootPatches.Apply is commented out in MacIIciMachine.cs ~line 901 — disabled; natural-boot claim holds). THE DIVERGENCE: physical placement of the executing copied code. The fill routine runs at logical ~0x4250 on BOTH; on OURS logical 0x4250 maps to PHYSICAL 0x4250 (inside the framebuffer's phys-0 region) so the fill overwrites the running code -> PC=0xAAAAAAAA; on MAME the same logical code maps to a NON-OVERLAPPING physical address. COLLISION PROVEN (2026-06-07, RealRom_ComparePageTableWalk_CodeVsFramebuffer, via the real Mc68030Pmmu walker): our live 68030 table maps virtual 0x424E (the clobbered instruction) -> PHYS 0x424E (identity) AND virtual 0xFBB0C24E (framebuffer+0x424E, the fill target) -> PHYS 0x424E. Same physical cell -> the fill overwrites the running code. Framebuffer base virtual 0xFBB08000 -> phys 0; low virtual 0x0/0x4250 -> phys 0x0/0x4250 (identity, B[0] early-termination page). MAME confirmed (physical watchpoints): its framebuffer ALSO writes phys 0x4250 (so framebuffer at phys 0) yet it SURVIVES -> MAME maps the low-virtual system/code to HIGH physical (above the 0..0x4B000 framebuffer), NOT identity. SAME ROM, different table build. B[0] DESCRIPTOR PRODUCER FOUND (RealRom_TraceLowVirtualDescriptorWriter): our low-virtual descriptor B[0] (phys 0x007FFC80 = 0x7FFFFC19,0x00050000, dt=1) is written by the page-table builder at ROM+0x4AFA/0x4AFC — the SAME move.l-writer loop (ROM+0x4AF0) that builds the framebuffer descriptors. Its frame = 0x00050000 = EXACTLY the framebuffer size (A5-0x68) = the allocation pointer AFTER the framebuffer. So the ROM intends the system at phys 0x50000 (just above the framebuffer at 0..0x50000), but builds it as a 1MB EARLY-TERMINATION page (dt=1) whose frame (0x50000, sub-1MB) is masked to phys 0 by ExtractPageAddress (correct per Motorola: usedBits=12 -> mask 0xFFF00000) -> virtual 0-1MB -> phys 0 -> identity -> collides with the phys-0 framebuffer. (Walker is CORRECT; this is a table-BUILD result.) OPEN: why a 1MB early-term page for a non-1MB-aligned 0x50000 base? Either (i) the framebuffer size should round UP to a 1MB boundary so the system base is 1MB-aligned (then the 1MB page works), or (ii) B[0] should be dt=3 (continue to a 32KB page at C, preserving frame 0x50000 -> phys 0x50000). ALIASING PROVEN BOTH SIDES (2026-06-07, MAME oracle logical write test): wrote sentinel A to logical 0x4250 (code) and sentinel B to logical 0xFBB0C250 (framebuffer+0x4250), then read logical 0x4250 back. MAME: 0x4250 reads sentinel A (UNCHANGED) -> code and framebuffer do NOT alias. Ours (proven by the walker): both -> phys 0x4250 -> ALIAS -> the fill overwrites the code. Since base-0 (framebuffer -> phys 0) is identical in both, MAME maps the SYSTEM/code to HIGH physical while ours identity-maps it into the framebuffer at phys 0. So the bug is our system (virtual 0-1MB) page-table descriptor: frame 0x50000 in a 1MB page -> phys 0; MAME's maps high. (NOTE: MAME debugger d@ writes bypass CPU watchpoints, so the d@-based physical-watchpoint sentinel search is invalid; use the logical read/write aliasing test, OR a physical watchpoint armed AT THE FILL ROUTINE 0x4240 on the CPU fill's 0xAAAAAAAA writes.) CONFIRMED 2026-06-07: a physical watchpoint at phys 0x4250 (wpdata==0xAAAAAAAA) armed at 0x4240 FIRES in MAME -> MAME's framebuffer IS at phys 0 (same as ours), yet MAME survives -> the bug is DEFINITIVELY our system mapping (virtual 0-1MB -> phys 0 identity, should map high), NOT the framebuffer base. CROSS-EMULATOR DEVICE/MEMORY AUDIT (3 agents, 2026-06-07): the ROM DOES compute (A5-0x54)=0x7B0000 = ramTop-fbsize correctly (RealRom_CaptureSystemDescriptorBuild), so RAM-sizing works; the system descriptor frame still comes out 0x50000 (the low allocator pointer A4-0x54) in a 1MB early-term page -> masked to phys 0. Agent suspects investigated: (1) I/O alias mirror (MAME maps 0x50000000+mirror 0x00F00000; we map only 0x50F) — RULED OUT: RealRom_CountIoAliasReads shows the ROM makes 0 reads to 0x500-0x50E and 539,586 to 0x50F (matches our NetBSD comment); (2) RAM high-mirror — non-issue (MAME mirror=0 for 8MB, both flat); (3) SCSI decode mask 0x7 vs 0xF — non-bug (0x7 correct for the 8-reg NCR5380, same >>4 shift). FIXED (committed 1d61db52d, validated, no regression, does NOT fix the collision): RBV pseudo-VIA register reads aligned to MAME pseudovia.cpp (Port B 0x00 no longer forced 0x08; 0x01 no longer returns montype; 0x10 read = (reg&~0x38)|montype). FIXED (MAME-correctness alignment, validated boot unchanged at step 18,148,072, suite 40/40): SCSI/ASC IRQ now route through the RBV pseudo-VIA IFR (SetSCSIIRQ bit 0x08 / SetASCIRQ bit 0x10) with IER masking instead of OR-ing directly into _rbvInterrupt; floppy swapped IWMController -> SWIM1Controller (the real IIci + MAME use SWIM). Neither changed the collision (as predicted — both are off the RAM-layout path). The collision root is the ROM's frame-list page-granularity/base choice for the system region (1MB page at frame 0x50000 instead of either a 1MB-aligned high base or a finer page) — downstream of correct RAM-sizing, NOT in the audited device/memory map. (B) layout disambiguation BLOCKED: tried to read MAME's live page table to decide system-maps-high vs framebuffer-maps-high — MAME 0.244 does not expose tc/crp as debugger expressions and find/translate/printf output is not capturable headlessly; a full RAM dump is ambiguous (BOTH ours and MAME contain fb@phys0 AND fb@0x7B0000 descriptor patterns in their page tables, and the logical-vs-physical mismatch makes a byte-diff meaningless). Both candidate layouts (Case 1 framebuffer phys0/system high; Case 2 framebuffer top/system identity) remain consistent with every test. NEXT: needs either a deeper ROM-build trace of the system region's page-granularity decision, or a MAME build/method with capturable debugger output (e.g. newer MAME's -debugger gdbstub or lua console) to read its B[0] descriptor directly. DECISIVE NEXT: find the INPUT to the ROM page-table builder (ROM+0x4AF0 / the allocator at (A5-0x54)/(A5-0x58)) that makes our system region allocate at phys 0x50000 (low, masked to 0) vs high on MAME — same ROM, so it is a machine-state difference our chips feed wrong. Oracle: [[reference-mame-maciici-oracle]]. RESOLVED (separate, committed abd64b2ec): PMOVE TT0/TT1 5-bit class-decode bug in MMU.template.cs — MMU Register field is bits 14-10; TT0=0x0800, TT1=0x0C00 (was wrongly 0x5000/0x5400). Verified against the 68030 Assembly Language Reference p.611; full MC68K suite 1573 pass.
handoff: src\Machines\Apple\RetroCore.Machines.MacIIci\DOCS\HANDOFF.md
```

**Absolute pointer mode — ADDED 2026-09-08 (off by default).** `IAbsolutePointerMachine` lets a
host place the pointer at an absolute guest-screen pixel instead of feeding the machine's mouse
hardware, by writing the System's own low-memory cursor globals (MTemp $0828, RawMouse $082C, and
CrsrNew $08CE copied from CrsrCouple $08CF). That bypasses the guest acceleration curve and all
accumulated drift, so the guest pointer lands exactly under the host pointer — what a WINDOWED host
wants. Buttons still travel the real hardware path either way. Leave it OFF for a grabbed or
full-screen host and for programs that read the mouse hardware directly. Shared implementation is
`Machines.Base/Apple/MacLowMemoryPointer`; drive it from the CLI with `mouse.absolute on` and
`mouse.moveto x y`.

---

## 🎨 Colour proven, monitor is an option (2026-11-02)

`--monitor=13-inch-colour|12-inch-colour|15-inch-portrait-mono` is a machine option
(`MacIIciMonitorOptionTests`). The start-up depth is the Monitors control panel's choice in
PRAM (slot $B record at $56-$5D, mode id byte $58); gate
`RealRom_BootsFromFloppy_In256Colours_WhenTheParameterRamSaysSo` boots System 6.0.7 to the
Finder at 8 bits per pixel, screenshot `screenshots/maciici-stock-rom-floppy-finder-256-colours.png`.
Found on the way: a warm reset with the 68030 MMU still on fetched the reset vector through the
old page tables (bus error); `MC68KCpu.Reset` now clears TC's E bit as the manual says.
Open: no host-side way to pick the depth (the real machine has none either; it is the panel's job).

## 💽 SCSI boot is now a hard gate (2026-10-31)

`RealRom_BootsFromScsiHardDisk_ToFinderDesktop` (in `MacIIciBootToFinderDiagTests`) boots the
IIci from `hd1.img` alone with the default machine (PIC ADB firmware found next to the ROM) and
asserts two things: blocks were read from the SCSI disk, and a frame shows the Finder menu bar
over a non-uniform desktop. It reaches the desktop at about 110M instructions (about 50 s), then
runs 30M more so the saved `_maciici_scsi_boot.bmp` shows the finished desktop. The older
`Diag_FullBoot_*WithScsi*` and `Report_BootWithScsiDisk_*` tests stay as diagnostics; they
report but assert nothing.

## 💾 Floppy boot through the real chip, untouched ROM (2026-11-01)

Gate `RealRom_BootsFromFloppy_ToFinderDesktop`: System 6.0.7 "System Tools" (800K, Internet Archive
item `mac-system-software-6.0.7.7z`, copied into the Macintosh media Disks folder) boots to the Finder
with menu titles at about 220M instructions, 575,059 GCR bytes through the IWM data register. Screen:
`screenshots/maciici-stock-rom-floppy-finder.png`. Three things the IIci ROM needed that the Plus ROM
did not, all measured on the ROM (none is in Inside Macintosh, Parker or the SWIM reference):

- Drive sense register 1010 is "high-density drive": at 1 the ROM switches the SWIM to its ISM
  register set and reads the disk as MFM (mark table A1 A1 A1 FE); an 800K drive answers 0
  (`SWIM1Controller.IsHighDensityDrive`). 1011 is read next to it and made no difference.
- The head is latched from SEL (VIA1 PA5) whenever the phase lines address RDDATA (CA2 CA1 CA0 =
  100), not only when the processor samples SENSE at 1000/1001: the IIci ROM never samples those
  registers (`LatchHeadFromAddressLines`). The Plus and SE still boot under that rule.
- The ROM's read loop must take each byte within 16 us. With the 68030's own clocks
  (`MC68KCpu.CountsMc68030Clocks`) it does; at a fixed 8 clocks an instruction it lost every
  second byte of the address field and stepped the head to track 79.

Disks: a IIci needs System 6.0.4 or later. `SystemTools.img` (Finder 5.1) and `SystemToolsPlus.img`
(Finder 5.3) give Sad Mac 0000000F/00007FFF, the System refusing the machine. With no disk the ROM
shows the blinking "?" disk. `System 7.0 Install 1.img` loads System 7 and starts the Installer.
That Installer bombed with "bad F-Line instruction" (identical on the code before the rewrite): the
step trace of ROM $70ACC (SANE on the FPU) showed `F227 E001`, FMOVEM of one register to -(A7),
moving A7 by 4 instead of 12. The 68881 FMOVEM dispatcher in CPU.MC68K had the direction bit
backwards (types 6 and 7 swapped), and its register-list mask order and the -(An)/(An)+ steps for
12- and 8-byte operands were wrong as well; all fixed 2026-11-02 against the 68030/68881 reference
(pp. 489-490). Gate `RealRom_BootsFromFloppy_InstallDisk_ReachesTheInstallerWelcome`. Diagnostics
(all Explicit): `Diag_FloppyBoot_InstallDisk_FLineInstruction` (step log of the SANE routine),
`Diag_FloppyBoot_WhatTheRomAsksTheChip`, `Diag_Boot_WithFloppyOrNone_SavesTheScreen`.

## 💾 Floppy: two drives, eject and swap (2026-10-31)

- The SWIM1 now carries BOTH drives itself (Chips.Apple `SWIM1Controller`): drive 0 (internal) reads StorageManager unit 0 and drive 1 (external) unit 1, chosen by the IWM drive-select bit 5 while enable bit 4 is set (Inside Macintosh `intDrive`/`extDrive`, `mtrOn`/`mtrOff`). The machine binds the controller to storage ONCE (`WireFloppyController`); the old per-mount `DeviceUnit` rebinding — which made every drive serve whichever unit was mounted last and made unit 0 vanish when unit 1 was unmounted — is gone.
- A mount on an occupied unit swaps the disk; mount and unmount call `NotifyMediaChanged` so the drive drops the track it had encoded from the old disk and arms its disk-change latch. The drive's EJECT command ejects for real: CSTIN goes high and `DiskEjected` makes the machine release the image through the slot registry (UI follows). Tests: `Storage_*Floppy*` in `MacIIciMachineTests`.
- Still open: the ISM mode register's HDSEL bit (bit 5) is not routed to SEL — SEL still comes from VIA1 PA5 only — and the IWM/ISM write path is not modelled.

## 🤝 SESSION HANDOVER 2026-06-17 (ADB root-cause REFRAMED with hard data — read before the 2026-06-15 section, which is partly DISPROVEN)

**This session did NOT reach the desktop boot at the real PIC rate, but it landed one MAME-verified
correctness fix and decisively overturned three assumptions the 2026-06-15 handover was built on.
Treat the findings below as the current truth; the 2026-06-15 "the over-tick attention is real / the
handshake deadlocks at newaction=1" framing is wrong.**

### ✅ FIX LANDED — ADB line polarity (matches MAME), in `AppleADBModemPic.WritePort` (Chips.Apple)

The PIC's RA2 → ADB-line drive was **inverted** vs MAME. MAME `adbmodem.cpp porta_w` does
`write_linechange(BIT(data,2) ^ 1)` and `m_adb_in` treats `1 = high` (line floats to +5V), i.e.
RA2 latch bit2=0 → line **released HIGH (idle)**, bit2=1 → modem pulls **LOW**. Our code computed the
opposite (`_adbOut = (value&4)==0; LineChangeW(_adbOut?0:1)`), so the firmware's idle (latch 0xFB) was
driven LOW and its release (0xF7) HIGH. Now fixed to `adbLineLevel = (~(value>>2)) & 1; LineChangeW(adbLineLevel)`.
Regression-clean: Chips.Apple 335/335, MacIIci non-Explicit 56/56, over-tick boot still escapes InitADB
(spin=328 unchanged).

### 🔬 VERIFIED FINDINGS (data, not theory — diagnostics in `tests/MacIIciMouseBringupTests.cs`)

1. **`dtime` in `ADBBus.LineChangeW` is measured in PIC-instruction-steps** (the ADB bus timer and PIC
   core advance 1:1 in `AppleADBModemPic.Clock`). For a fixed firmware code path the line-pulse width in
   PIC-steps is therefore rate-INDEPENDENT.
2. **The over-tick "attention" is an ARTIFACT, not real ADB.** `RealRom_Boot_PicPcHistogram_WhileLineLow_Diagnostic`:
   while the line is held low, **99%+ of PIC instructions are in the main newaction-poll/idle loop
   (PC 0x00E–0x05B = function_002/005/007); ZERO in the ADB-send routines (function_057 @0x164,
   function_063 @0x1A0).** So the wide low pulse the HLE frames as "attention" is just the firmware idling
   with RA2 low while it waits for the host to advance newaction — its width = host-latency ÷ PIC-rate,
   which is why over-clocking inflates it past the 1200 threshold. The over-tick boot completes off this
   misdecoded pulse (lastCmd=0xFF garbage). `ResponseBits=0` at BOTH rates → no genuine device exchange
   ever happens, which is why mouse/keyboard never work even at over-tick.
3. **The real-rate hang is a GENUINE LOGIC DEADLOCK, not slowness.** `RealRom_Boot_LleAdbRealRate_BigBudget_SpeedVsDeadlock`:
   over **300M** steps, `maxROMoff` stays pinned at 0x6EAF6 and the CPU spends 135M steps (45%) parked at
   the InitADB wait (ROM+0xA8E6). It never advances. So "run the PIC cheaper/faster" is NOT the fix.
4. **newaction is NOT stuck at 1 — it CYCLES 0→1→2→1→… at both rates** (`RealRom_Boot_NewActionHandshakeTimeline_Diagnostic`).
   The host advance-rate scales ~100× with the PIC rate (roughly IRQ-gated, as expected). The ANOMALY:
   at the real rate the host holds **newaction=2 for ~39,000 CPU steps every cycle** (firmware caught at
   PC 0x195 = function_061, right after function_011 receives a host byte → then the function_063 real-ADB
   bus transaction). At over-tick that same na=2 phase is ~30 steps. This ~39k hold does NOT scale like the
   rest, so it is where the real divergence lives: the host's InitADB scan completes at over-tick but never
   clears the ADB-busy bit (low-mem 0x15D bit5) at the real rate.

### ⚠️ SR BYTE EXCHANGE RULED OUT (faithful bit-level SR landed but was a NO-OP on the deadlock)

Implemented the architecturally-correct CB1/CB2 fix: the VIA1 SR is now **truly externally clocked
bit-by-bit** by the firmware (new `MOS6522VIA.ExternalShiftInBit` + `ShiftRegister.ExternalShiftInBit`,
new `AppleADBModemPic.OnShiftBitToHost` event raised per CB1 rising edge, machine wires it for the PIC
modem instead of `OnDataToHost→QueueShiftInput`). Regression-clean: MOS6522 **304/304**, Chips.Apple
335/335, over-tick SCSI desktop boot still reaches Finder (**2462 reads, non-gray, 0 F-Line**). **BUT the
real-rate InitADB numbers were BYTE-IDENTICAL before and after (spin=5,805,245, fw→HOST=792, naChanges=
1041) → the SR byte exchange is NOT the divergence.** Kept the change (faithful, removes the overwrite
race, the eventual fix will rely on it) but it is explicitly NOT the fix. Lesson for next session: do not
re-chase the SR/byte path.

### 🧩 HOST-SIDE MAPPED IN GHIDRA (368CADFE, this session)

The wait loop and its release are now fully traced:
- **Wait** `ROM+0xA8E6`: `btst #5,(0x15D,A3) ; bne.b *-2` — spins while ADB-busy bit5 set (A3 = low-mem base).
- **Release** `ROM+0xA96E` (`bclr #5,(0x15D,A3)`) inside **`ADB_ServiceDeviceScan`** (entry ~`0xA906`). That
  routine builds a 16-bit pending-address mask at `(0x14C,A3)` from the addresses that RESPOND to the
  newaction poll primitive, copies it to `(0x14E,A3)`, seeds a retry counter `(0x162,A3)=0x33` (51), then
  services pending addresses via the primitives `func_0x4000AA22` / `func_0x4000AA28` +
  `ADB_FindHighest/NextPendingAddress`. Busy is cleared ONLY when the mask drains to 0 (`a966: move.w
  (0x14C),(0x14E)` → `a96c: bne` skips the bclr) — and the retry counter is re-seeded to 0x33 on each
  entry, so there is effectively **no escape if the poll primitive keeps reporting "device present."**
- **Mechanism of the deadlock:** the per-address newaction poll primitive (`func_0x4000AA22`, reads the
  VIA1 SR byte the firmware shifted in) returns the WRONG "response present" flag at the real rate, so the
  mask never drains correctly → busy never clears. This is the same na=2 / VIA-SR exchange divergence
  localized firmware-side. Disassemble/decompile `func_0x4000AA22` + `0x4000AA28` (Ghidra region is not yet
  carved — force-disassemble) to get the EXACT byte/flag the host expects, then make the CB1/CB2 SR bridge
  reproduce it rate-independently.

### 🔬 MAME CRITICAL COMPARE + CB2-line attempt (this session)

- **Scheduler rate CONFIRMED correct**: MAME `PIC1654S(...,3.6864_MHz_XTAL)` ÷4 = 921.6 kHz, 68030 = 25 MHz
  (27:1) — identical to our `_picInstrPerHostTick = 921600/25e6`. Rate is NOT the bug. (NOTE: the shipping
  machine still hard-codes the over-tick 4.0; real rate only runs in tests.)
- **MAME smoking-gun**: `adbmodem.cpp set_via_data()` has a documented fast-CPU race-fix whose symptom is
  EXACTLY ours — "on fast CPUs like the IIci ... ADB TALK mouse commands going to register 1 instead of 0 ...
  returned 00 00 instead of 80 80 ... mouse went nuts." Fix: latch the VIA CB2 data only when the PIC's last
  CB1 was 0. Also MAME wires modem CB1/CB2 straight to the VIA (`via_clock/data_callback → write_cb1/cb2`)
  AND the VIA's CB2 output back to the modem (`cb2_handler → set_via_data`) — the bidirectional CB2 LINE.
- **Contained CB2 fix IMPLEMENTED** (this session, committed): `AppleADBModemPic.SetVia1Cb2(level)` with the
  MAME phase-gate (`if (!_cb1Out)`), `_cb2In` corrected to idle HIGH (matches `Registers.CB2State` default),
  wired `_via1.OnCb2Output → SetVia1Cb2`. Regression-clean (Apple 335/335, MOS 304/304, over-tick SCSI boot
  still 2462 reads/non-gray/0 F-Line). **But it did NOT fix the real-rate hang** — `OnCb2Output` never fires
  during the handshake because our VIA SR is in shift-IN mode (CB2 is an input, the VIA drives no CB2
  output). So the faithful CB2 needs the **SR to drive CB2 bit-by-bit** (the "full VIA bit-level CB2" option),
  OR the cause is elsewhere.
- **CONTRADICTION RESOLVED — ordered PC trace at the real rate** (`RealRom_Boot_AdbScanFlow_OrderedTrace_Diagnostic`):
  the scan setup `0xA8F8` returns in ~70 steps (it kicks off the FIRST ADB transaction ASYNCHRONOUSLY, then
  returns), the CPU enters the wait `0xA8E6` (count 25.5M), and the transaction continues via interrupt — the
  poll primitive `0xA90A → func_0x4000AA22 (0xAA22)` is entered **EXACTLY ONCE** (step 28,346,162) and the
  instruction after it (`0xA912` probe-tst) is **NEVER reached**; `0xA96E`/`0xA97A`/`0xA988` never reached.
  So **the very FIRST ADB transaction never completes at the real rate** → the device probe never advances
  past address 0 → mask never builds/drains → busy never clears. At over-tick the first transaction
  completes fast (0xA912 runs 16×, once per address; busy clears once). **There is nothing wrong with the
  scan/service loop — it simply never gets its first transaction back.**
- **CORRECTED: `*(0x5F0)` does NOT hang — it is `ADB_EnqueueCommand` at ROM+0xA3DC (async).** Captured
  A1 at the jsr@0xAA48 = 0x4080A3DC; it RETURNS (2× measured). It's the classic Mac ADB Manager post-command:
  A3=*(0xCF8) ADB globals, enqueues the 13-byte command into the ring (tail 0x148 / head 0x144 / bounds
  0x13c-0x140,A3), sets (0x15D,A3) bit2 queue-lock, then `bsr 0xA42C` kicks the state machine
  (`jmp (0x130,A3)` = current state handler), returns 0/-1 immediately. The REAL transaction is
  **interrupt-driven** by the ADB Manager state machine; a completion fills the response + drains the queue
  + clears busy bit5. (Annotated at ROM+0xA3DC.)
- **FINAL LOCUS (refined): the interrupt-driven ADB Manager state machine at `*(0x130,A3)` never completes
  the queued transactions at the real PIC rate** → queue/busy never clears → ROM+0xA8E6 spins. At over-tick
  the firmware floods VIA-SR interrupts and the state machine races to completion; at the real rate it gets
  stuck waiting for an SR/newaction transition that never arrives (or arrives mistimed). **NEXT: capture
  `*(0x130,A3)` at runtime (the `jmp (A0)` is at ROM+0xA45C, A0=`(0x130,A3)`) to name the state handler,
  disassemble it + the VIA1 ADB ISR that advances it, and find which transition stalls at the real rate.**
  This is the genuinely hard core (firmware↔host interrupt timing); everything downstream is a consequence.
- **STATE HANDLER FOUND = ROM+0xA5AA** (`ADB_StateHandler_Initial`, annotated). Captured A0 at the
  `jmp (A0)`@0xA45C — it's the SINGLE handler `*(0x130,A3)=0x4080A5AA` (internal sub-state), invoked ~1176×
  at over-tick (completes→boots) vs ~1523× and counting at the real rate (never finishes). It is
  reentrancy-guarded (`bset #4,(0x15E,A3)`) and runs the transaction as multi-phase **synchronous bit-shift
  spin loops**: `do FUN_4000a68e() while ((0x163,A3)<8)` (shift 8 command bits) and
  `while ((0x163,A3)!=0) FUN_4000a6e6()` (drain), where `(0x163,A3)` is the bit counter and
  `FUN_4000a656/a5f6/a67c/a68e/a6e2/a6e6` are the low-level VIA-SR/newaction per-bit primitives talking to
  the PIC firmware. **The real-rate deadlock is one of these spin loops/phases not converging because the
  per-bit firmware↔host shift timing is wrong at the real PIC rate.** EXACT next step: instrument which
  loop (a68e vs a6e6) the real-rate run sits in and what `(0x163,A3)` value it's stuck at, then trace that
  sub-primitive's VIA-SR/CB1/CB2 expectation vs what the firmware delivers per bit.

### 🎯 EXACT DEADLOCK MECHANISM PINNED (Ghidra, this session — annotated at ROM+0xA984)

`ADB_ServiceDeviceScan` (ROM+0xA8F8) is called **exactly ONCE, synchronously**, right before the wait
(measured: scanEntry=1 both rates; busyClear@0xA96E = 1 over-tick, **0 real rate**). It does NOT get
re-entered from an ISR. Within that single call:
- It probes addresses 0..15 (`bsr func_0x4000AA22` poll @0xA90A; `tst (A0)+` @0xA912) and sets a bit in the
  pending mask `(0x14C,A3)` for each address that returns "data present".
- Then a retry loop (counter `(0x162,A3)=0x33`): each PASS services every pending address; **the retry
  counter decrements only when a pass finds NO pending address** (0xA98C `bmi 0xA97A`). Busy clears at
  0xA96E only when the mask drains or the 51 retries exhaust.
- **THE BUG (annotated @0xA984):** in the per-address service, if the poll returns DATA (`tst (A0)!=0`
  @0xA9A8) it branches 0xA9B4→0xA984 to continue the pass **without touching the retry counter**; only an
  EMPTY poll (0xA9B6 path) removes the address from the working mask `(0x14E,A3)`. At over-tick the polled
  devices eventually report EMPTY → mask drains → busy clears. **At the real PIC rate the firmware's
  device-poll response NEVER goes "empty", so the pass loops forever, 0x162 never decrements, 0xA96E is
  never reached → ROM+0xA8E6 spins forever.**

So the remaining root cause is now exact: **the byte the host reads back from a device poll
(`func_0x4000AA22` → `*(0x5F0)` → the firmware's response) never becomes "no data" at the real rate.**
NOTE: this is the firmware's RESPONSE CONTENT (driven by the newaction-handshake STATE/timing), NOT the SR
delivery mechanics (already made faithful + ruled out). Next: instrument the actual response byte at
`(0x163,A3)` over-tick vs real-rate during the service loop to see what value keeps it "data present", and/
or trace `func_0x4000AA22`/`*(0x5F0)` to see how it derives "data present vs empty" from the firmware bytes
— then fix the handshake timing model so the firmware reports poll-empty at the real rate.

### ⏭️ PRECISE NEXT STEP (the remaining bug)

Since the SR byte exchange is ruled out, the divergence is in the **ADB service ISR itself**. The real-rate
68030 PC histogram (`RealRom_Boot_Cpu68030PcHistogram_RealRate_Diagnostic`) over the stall window shows
(excluding the 98.4% at the 0xA8E0 wait): the hottest ISR code is **ROM+0xA690** (`lea (0x163,A3),A0;
moveq #1,D0; add.b (A0),D0; move.b D0,(A0)` — increments the command/retry counter at (0x163,A3)) plus
**ROM+0xA600–0xA730**, **ROM+0x9B60–0x9BD0**, **ROM+0xE140**, and a utility at **ROM+0x3C180** (a word-list
scan/compact). These regions are UNCARVED in the Ghidra DB — force-disassemble (`mcp__ghidra__disassemble`)
ROM+0xA600..0xA740 and trace what it does with the VIA/newaction + the (0x163,A3) counter differently at
the two rates. The boot blocker is now: **the ADB ISR/service at ROM+0xA6xx (driven from the interrupt path)
keeps the pending mask (0x14C,A3) from draining at the real rate.** Two concrete leads:
- **Trace the host 68030 ADB ISR** (VIA1 SR-interrupt + PB3 path) and find the write site that clears
  `0x15D` bit5; diff the byte sequence / state it consumes at over-tick vs real rate. The divergence is a
  timing-dependent DATA path in the CB1/CB2 VIA-shift-register exchange (host↔firmware), NOT the attention
  decode.
- **Architecturally-correct candidate fix:** wire the firmware's CB1 (RB2) to actually clock the VIA1 SR
  (the long-standing "CB1 → SetCb1 TODO, not wired" in `MacIIciMachine.cs` ~689). Today the bridge bypasses
  the VIA SR by assembling 8 bits in `AppleADBModemPic.WritePort` and injecting a whole byte via
  `OnDataToHost → QueueShiftInput → ReceiveSerialData` (which silently drops the byte unless ACR=0x0C and
  has no FIFO, so a second byte overwrites an un-acked one). Making the SR truly externally-clocked by the
  firmware would make the byte-exchange timing faithful and rate-independent.
- After the handshake completes at the real rate: recalibrate `ADBBus` thresholds (AdbShort=85/AdbLong=157/
  attention=1200/Tsync=90, all 2 MHz-derived) to the PIC-instruction timebase so genuine firmware ADB pulses
  decode and the idle-wait STOPS being mis-framed — then the live mouse/keyboard follow.

New [Explicit] diagnostics added this session (all green): `RealRom_Boot_PicPcHistogram_WhileLineLow_Diagnostic`,
`RealRom_Boot_NewActionHandshakeTimeline_Diagnostic`, `RealRom_Boot_LleAdbRealRate_BigBudget_SpeedVsDeadlock`.
Annotated firmware disassembly: `~\Downloads\adb\342s0440-b.s` (macseadb88).

---

## 🤝 SESSION HANDOVER 2026-06-15 (sound done; ONE ADB fix unblocks mouse + keyboard + perf)

**Read this first — it supersedes the older sections below for the ADB/sound/perf area.**

### ✅ DONE this session — Mac IIci sound (ASC startup chord + all audio) works

The boot chord plays correctly (pitch, duration, loudness, clean fade-out). Five
hardware-accuracy fixes, each verified against MAME `asc.cpp` / the real ROM / a real Mac II
recording (`StartupMacII.wav`):

1. **Wavetable pitch** (commit `9b2d90670`) — the 4 oscillators must advance at the chip's
   OUTPUT sample rate, not the FIFO native rate (was an octave low).
2. **Chord duration / VIA E-clock** (commit `2927c55c8`) — the ROM times the chord with a
   `tst.b (VIA)` / dbf delay loop (ROM+0x7116, `A5`=VIA1). Real 68k Macs stall the CPU ~32
   cycles per 6522 access (E-clock sync). `MOS6522VIA.AccessCount` + the Run-loop charge
   `Via1EclockAccessCycles` (≈32) per VIA access. **This is generic, kept.**
3. **Analog output stage** (commit `37e9d4a4f`) — the ASC digital stream is bit-exact to MAME
   (modest level); the real Mac amplifies it downstream. Added DC-block → fixed amp gain
   (`AnalogAmpGain=3.5`) → soft-knee limiter on the live push path (`Tick`); `Render` stays
   pure-digital so the unit tests are unaffected.
4. **End-click** (commit `d4c107ed1`) — freeze the held sample on mode-off so the DC-blocker
   doesn't differentiate the abrupt stop into a +1.0 spike; it now fades cleanly.
5. (Real-time perf — see the OPEN item below; the chord needs the machine at ≥ real-time to
   play live without gaps.)

Sound tests: see [`Tests.md`](Tests.md) → Sound/ASC. `RealRom_Boot_CaptureChordWav` writes
`Nuget/_maciici_chord.wav`; `Compare_OurChord_Vs_RealMacII_Recording` asserts pitch + reports
the spectral similarity + loudness gap.

### ✅ Boot restored after a self-inflicted regression

Mid-session I ran the ADB-PIC at its real 921.6 kHz rate (accumulator) — a perf/accuracy win —
and it **broke InitADB** (floppy/SCSI boot hung gray at ROM+0xA8E6). The milestone gate MISSED
it (it stops at MMU build @14.3M, BEFORE InitADB). **Reverted to the over-tick** (4 PIC instr
per 68030 cycle) in commit `bf2a5615f`; boot verified again (floppy GCR read, non-gray, System
loads). **Lesson: run `Diag_FullBoot_PicFirmware_WithFloppy` (gray vs non-gray, PC past 0xA8E6)
after ANY ADB-timing change — add it to the regression gates.**

### ⏳ THE ONE OPEN FIX — ADB newaction handshake at the real PIC rate (unblocks 3 things)

**Mouse, keyboard, AND real-time perf are all the same problem.** The over-tick (PIC ~27× too
fast) is a band-aid that makes the whole machine slow → live audio under-runs. Run the PIC at
its real rate and InitADB hangs. Root cause is now pinned exactly (commit `efb53830f`):

- The host commands the firmware via **NEWACTION (VIA1 PB4/PB5)**, NOT the byte channel
  (`DbgHostBytes=0` both rates; the CB1/CB2 byte channel is firmware→host only). It's a
  request-response handshake: host drives newaction → firmware acts + replies (fw→host byte +
  IRQ) → host advances newaction.
- **Over-tick (boots):** handshake walks `newaction → 3`, firmware emits a real ADB attention
  pulse (RA2 LOW reaches 3635 ≥ the 1200 threshold), the ADB device-scan drains the
  pending-address mask, the ADB-busy bit (low-mem 0x15D bit5) clears, InitADB done (328 spin
  steps).
- **Real rate (hangs):** handshake **deadlocks at newaction=1**, firmware idles in a uniform
  RA2 toggle (LOW=473 < 1200 → never frames an attention), scan never drains, hangs (5.8M spin).
- So our model of *when the firmware replies relative to the host sampling newaction* (and/or
  the VIA-SR CB1/CB2 shift timing) is wrong; on real silicon the slow PIC works.

**Next steps (in order):**
1. Use the new config knob `MacIIciMachineConfig.AdbPicInstrPerHostTick` (0 = over-tick 4.0) and
   `RealRom_Boot_LleAdbRealRate_InitAdbStall_Diagnostic` (runs over-tick vs real-rate side by
   side, dumps the bridge counters `DbgHostBytes/DbgHostBytesOut/DbgCb1Rising/DbgNewActionChanges`
   on `AppleADBModemPic` + the ADB funnel + RA2 edge widths). It already isolates the deadlock.
2. **Disassemble `342s0440-b.bin`** (the ADB-PIC firmware, in the Chips.Apple test harness +
   per memory `reference_adb_modem_firmware_lle`) to see exactly how the firmware polls newaction
   (RA0/RA1) and WHEN it drives its reply (fw→host byte + IRQ). The deadlock is a timing mismatch
   between that and the host's newaction sampling/advance.
3. Fix the host↔firmware timing model so the handshake advances `newaction 1→…→3` at the real
   rate (the firmware then reaches its ADB-poll code → emits real frames → scan drains).
4. Once real ADB frames appear, recalibrate the `ADBBus` `AdbShort/AdbLong/AdbSrq` + attention
   thresholds to the real-rate frame widths (the live mouse/keyboard then follow — the
   host→guest path `IPointerInputMachine.MovePointer`→`ADBBus.SetMouseDelta` is already wired).
5. Remove the over-tick (set the default to the real rate) → machine ~2-3× faster → live audio
   stops under-running. Add `Diag_FullBoot_PicFirmware_WithFloppy` to the CI gates.

Memory: `reference_mouse_interface_pattern` has the full bisect + counters. The mouse host→guest
plumbing is done; the blocker is purely this firmware↔host timing.

---

## ✅ Recent fix — deterministic boot (2026-06-08)

`MacRTC.UseHostClock` defaulted to **true**, so the RTC seconds counter the IIci
ROM bit-bangs over VIA1 PB0/1/2 during early init returned live
`DateTimeOffset.UtcNow` — a different value every run. That was the **only**
non-deterministic input in an otherwise deterministic boot, so the boot path
(and the open MMU-enable fault) was irreproducible run-to-run (sometimes the SCC
Test-Manager monitor, sometimes the `ROM+0x4C1E` PMMU divergence). Pinned the
IIci RTC to its deterministic internal counter (`MacIIciMachine.cs`,
`rtc.UseHostClock = false`). **Validated:** the boot now ends at a bit-identical
`14,434,727` instructions → Test-Manager monitor (ROM+0x42AA4),
`D7=0x01020104 D6=0x00007FA0` on every run. This unblocks the boot team's #2
("make the boot deterministic first"); the `ROM+0x4C1E` MMU-enable return fault
(#1) is now a stable, repeatable target. Re-enable host time once boot reaches
the desktop.

## ✅ Generic I/O mirror (2026-06-08)

MAME decodes every IIci I/O chip with `.mirror(0x00F00000)` (apple/maciici.cpp:411-419),
so `0x50000000` and `0x50F00000` (and all `0x5n0xxxxx`) are the **same** devices. We
mapped only the `0x50F` alias. Added a **generic** mirror to the shared SystemBus —
`MirrorDecoder` + `SystemBus.AttachMirroredMemoryDevice(device, mirrorMask)` (the
equivalent of MAME's `.mirror`), unit-tested — and wrapped the IIci's canonical I/O
devices (VIA1, VIA1-alt, SCC, ASC, SCSI, SCSI-DRQ×2, RBV, SWIM) with `0x00F00000`.
**Validated:** SystemBus 50/50, IIci construction 18/18, classifier still NORMAL
(class 2), checkpoint boot **byte-identical** (14,434,727 → Test-Manager monitor).
So the mirror is a correctness/completeness fix but **dormant for this boot** — the ROM
makes 0 reads to the 0x500-0x50E aliases (matches the prior RealRom_CountIoAliasReads).
It is **NOT** the monitor-stall fix.

## 🔎 Monitor-stall root, pinned (2026-06-08)

The deterministic boot diverts to the SCC Test-Manager monitor at the branch
`ROM+0x42E80 BEQ`, gated by `BTST #27` of **USP = 0x50000204** (bit 27 clear → monitor;
bit 27 set → `ROM+0x416C0` normal continuation `PostInterp_RomScanContinuation_UspBit27Set`).
Ghidra (annotated: `SerialDispatch_OnUspBit27`) proved **no ROM instruction writes USP**
(no `MOVE.L An,USP`, no `MOVEC`, `0x50000204` is not a literal) — USP is **inherited
state** the POST threaded-code interpreter expects to already be correct, and it arrives
as an I/O-region pointer with bit 27 clear. NEXT: live backward trace of where USP first
acquires `0x50000204` (DAP can't watch a register directly — trace via the interpreter
state it points through, or breakpoint the supervisor→user context that set it).

## 🚦 Next-session task list (2026-05-19 PM4)

**📖 Read first:** [`DOCS/HANDOFF.md`](DOCS/HANDOFF.md) — full session handoff
with the current stall analysis, verified-not-bugs list, hard rules, and a
step-by-step recipe to attack the next bug.

**📋 Hard rule reminder:** per `feedback_no_rom_bypass_hacks` (now GLOBAL):
no boot patches, no error-swallowing try/catch, no fake values, no retry
loops. Fix the producer, never the consumer's expectation.

### Critical-path tasks

- [ ] **T1** — Identify what the IIci built-in pseudo-slot 0 declaration ROM
      contains. Sources: MAME `maciici.cpp`, Basilisk `slot_rom.cpp`, NetBSD
      `mac68k/nubus/`, Inside Macintosh: Slot Manager.
- [ ] **T2** — Disassemble around `ROM+0x00186` (= `A6` saved return PC at
      the bad JSR) to find the loop that's iterating slots. Identify the
      caller pattern.
- [ ] **T3** — Empirical trace: write a tracer test that watches the first
      WRITE to address `0x000040A4`. If nothing ever writes there, that's
      the missing chip behaviour. If it IS written, the writer wrote zeros
      (or garbage) — fix the source.
- [ ] **T4** — Implement the IIci built-in slot 0 declaration ROM as a real
      memory-mapped region on the system bus, populated with the byte
      sequences MAME shows. Do NOT shortcut via a trap interceptor or boot
      patch.
- [ ] **T5** — Re-run `RealRom_Boot_FindFirstNonRomPc` and
      `RealRom_Boot_CompositeBootProgressLandmarks`. New failure point will
      surface (or boot may progress significantly further).
- [ ] **T6** — As new landmarks become reliable, add them to the composite
      test's `BootProgressLandmarks` array and bump the Assert minimums.

### Secondary tasks (lower priority)

- [ ] **T7** — Complete Phase 4 depth in `DOCS/BIOS_POST_Walkthrough.md`.
      The agent only documented Phase 4 high-level; per-chip granularity
      from `FUN_40044690` (chip-init dispatcher) onward is deferred. Some
      regions (e.g. `ROM+0x41200..0x412FE`) need forced disassembly first.
- [ ] **T8** — Audit whether boot now reaches the IIci's normal "?" floppy
      icon (System file not found) state. If so, that means POST + early
      Toolbox passes — the IIci has booted and is just looking for a disk.
      That would close out the port's first milestone.
- [ ] **T9** — Re-enable boot patches ONLY as a temporary debugging
      comparison tool when investigating a specific patch's effect. Never
      ship them re-enabled.
- [ ] **T10** — Verify `MemSysLock` (low-mem `0x0B22`) bit 0 status during
      the failing trap. If our boot has not yet entered 32-bit Memory
      Manager mode, the master pointer's 24-bit form is the BP2 scenario —
      different fix path.

### Verified-not-bugs (do NOT re-investigate)

- MC68K CPU `jmp (d16,PC)` and master-pointer dereference — validated.
- Bus mapping for ROM mirrors — verified correct.
- VIA1 PA strap — confirmed by ROM reaching Phase 4.
- SCC (Z8530) — complete port, all WR0/WR9 commands per datasheet.
- POST Phase 1/2/2.5/3 — boot reaches them with correct D2 values.

### How to verify your fix

The two regression tests are:

```pwsh
dotnet test src/Machines/Apple/RetroCore.Machines.MacIIci/tests/RetroCore.Machines.MacIIci.Tests.csproj `
    --filter "FullyQualifiedName~RealRom_Boot_FindFirstNonRomPc" `
    --configuration Release --nologo --logger "console;verbosity=detailed"

dotnet test src/Machines/Apple/RetroCore.Machines.MacIIci/tests/RetroCore.Machines.MacIIci.Tests.csproj `
    --filter "FullyQualifiedName~RealRom_Boot_CompositeBootProgressLandmarks" `
    --configuration Release --nologo --logger "console;verbosity=detailed"
```

Baseline (current): `RealRom_Boot_FindFirstNonRomPc` reports step 18,146,624.
A successful fix moves this number forward.

---

First-wave scaffolding for the Macintosh IIci NuGet port. The machine class
compiles, all chips are wired, the 9 boot patches BP0–BP8 are ported faithfully
from the legacy `MachineMacIIci.cs:258-407`, and smoke tests pass.

The remaining work is the rough edges around incomplete chip dependencies and
a real ROM-boot regression gate.

## Roadmap snapshot — 2026-05-18 PM

### 🩺 Adrian-Black-serial-diagnostic hypothesis (2026-05-18 PM7 — session summary)

**For the next LLM picking up this work. READ THIS FIRST.**

Per the user's recollection of Adrian's Digital Basement on YouTube:
real Macs in this era, when their POST detects a hardware fault that
prevents the normal boot path, **open a serial command interpreter
on SCC channel A and wait for a technician to connect a terminal**
to the printer or modem port. The technician types `*`-prefixed
diagnostic commands; the ROM responds. This is the same code path
our emulator gets stuck in (the `*` prefix check at ROM+0x429CA
confirms it).

This reframes everything we found earlier in the session:

- POST itself passes (D2=0 at POST_RouteResult).
- The stall is NOT in Phase-4 diagnostic routing.
- Boot proceeds into normal-boot path at 0x40041118.
- A LATER POST sub-test, run from the re-entered POST_DispatchTests
  at 0x02F18, detects a missing chip / wrong chip state and
  selects the **fault-diagnostic descriptor** whose handler is at
  ROM+0x429AC.
- That descriptor's handler is the SCC serial monitor we've fully
  mapped.

**The bug is upstream:** something in our emulator's chip graph
fails one of the Phase-2 / Phase-3 chip-presence or chip-state
tests, and the test result code drives the dispatcher to the
fault-diagnostic descriptor instead of the normal-boot-continuation
descriptor.

**Hypothesis ranking for the missing/wrong hardware:**

1. **SCSI HDD presence.** No drive mounted in our default IIci
   config. Real Macs without a HDD typically show a "?" floppy
   icon instead of entering serial diag mode — but maybe the IIci
   ROM treats "no SCSI bus at all" differently than "SCSI bus but
   no drive". Check what `NCR5380SCSI.dma_r` returns on an empty
   bus and whether the BIOS distinguishes.
2. **NuBus slot probe failure.** The IIci has three NuBus slots
   (c, d, e). BP6 fakes "empty slot" responses for all three —
   that might be too aggressive; some IIci-built-in pseudo-slots
   (slot 9 = built-in video) may need a different response.
3. **RBV ScrnBase low-memory polling.** Our RBV doesn't update
   the ScrnBase globals at 0x0824 / 0x02F4 — the BIOS may probe
   those during Phase 2 init and decide the framebuffer is broken.
4. **MacRTC PRAM checksum.** The PRAM checksum + signature dance
   we landed earlier in the session may not match what this
   particular ROM revision expects.
5. **VIA2 / pseudo-VIA expected wiring.** The pseudo-VIA inside
   RBV may need IRQ wiring we haven't fully connected.

**How to identify which test is failing — concrete recipe:**

1. Disassemble ROM+0x02F18 (POST_DispatchTests) and the descriptor
   table it walks. Each descriptor is a `(key, handler_offset)`
   pair. The dispatcher compares the running test's result code
   (D2.b after each test returns) against each descriptor's `key`.
2. Identify which `key` value picks the 0x429AC handler. That
   value is the **failed-test result code**.
3. Trace backwards from where that value gets WRITTEN to D2. The
   write site is the test that failed.
4. The test will read some chip register, compare against an
   expected value, and OR a failure code into D2 on mismatch.
   That chip read is the smoking gun — match the BIOS's
   expectation against what our chip returns.

Recommended starting point: `RealRom_PostRoute_To_Stall_DistinctPcPath`
test (already in the suite) records the PC trace from POST_RouteResult
through the dispatcher. Extend it to also dump D2 at each transition
into a new test handler. The D2 value at the last transition before
entering 0x429AC is the fault code.

**Cross-references for the next session:**

- Adrian's Digital Basement YouTube channel — videos on Mac diagnostic
  serial mode (search "Adrian Black Mac serial diagnostic"). The user
  recalls one where he attaches a terminal to the printer port of a
  faulty Mac and uses `*`-prefixed commands to query the ROM.
- MAME source: `E:\Dev\Emulators\mame\src\mame\apple\maciici.cpp`
  — what slot / hardware does MAME present that we don't?
- NetBSD mac68k: `E:\Dev\Emulators\os\netbsd\sys\arch\mac68k\`
  — cold-boot driver init sequence reveals which hardware the BIOS
  hands off to the OS.

**Important: do NOT "fix" by feeding fake SCC RX bytes** to make the
monitor exit. Per `feedback_no_rom_bypass_hacks`, find what hardware
the BIOS expected and return that. The serial monitor entry IS the
correct ROM response to a hardware fault; the fix is to remove the
fault, not to fool the monitor.

### 🗺️ Full SCC monitor call chain mapped (2026-05-18 PM6)

Two new diagnostic tests:
- `RealRom_TraceLastPcsBefore_SccMonitorEntry` — captures the 80
  distinct PCs immediately before entering the SCC monitor.
- `RealRom_TracePcsBefore_SccInitEntry_42E76` — captures the 60
  distinct PCs immediately before the first SCC-init call.

The full call chain into the SCC monitor is now known:

```
POST_NormalBootEntry (0x41118)
  └─> ... POST_DispatchTests (0x02F18) — descriptor walk
        └─> matches descriptor whose handler is at 0x429AC
              ├─> 0x429AC: JMP 0x42E48  SCC_LoadChipPointers_FromUSP
              │              (sets A3=SCC base, A2=VIA1 base, D3=ch
              │               offset from USP-rooted struct)
              ├─> 0x429B0: JMP 0x42E76  SCC_Init_FromRegisterPairTable
              │              (walks inline (point_to, value) table
              │               at ROM+0x42EBC, sets D7 bit 17)
              ├─> 0x429B8: JMP 0x42F6A  SCC_Poll_ChA_RR0_RxByte
              │              (returns D0=0x8000 if no byte)
              └─> 0x429C0: BMI 0x42AA0  -> SCC_SerialMonitor_StateMachine
                          (no byte -> infinite wait)
```

**Ghidra annotated (368CADFE):**
- `SCC_MonitorBlock_Entry` at 0x400429AC (new function + plate)
- `SCC_LoadChipPointers_FromUSP` at 0x40042E48 (renamed)
- `SCC_Init_FromRegisterPairTable` at 0x40042E76 (new function + plate)
- `SCC_Poll_ChA_RR0_RxByte` at 0x40042F6A (new function + plate)
- `VIA1_T2_DelayTickAndDecrement` at 0x40042F3E (new function + plate)
- `SCC_SerialMonitor_StateMachine` at 0x40042AA0 (renamed + plate)

**The remaining mystery — D7 bit 22:**

The monitor loop has a timeout escape path at 0x42AA8 (`BTST #22,D7;
BEQ.B 0x42ABE`) but D7 bit 22 stays CLEAR for our entire boot. When
bit 22 is set, the loop calls `VIA1_T2_DelayTickAndDecrement` and
eventually exits when the timeout counter wraps. Without bit 22 set,
the loop polls SCC RX forever.

**No upstream code in our trace sets D7 bit 22**. Either:
(a) Some upstream test that we're not running normally sets bit 22
    (e.g., the IIci ROM expects a SCSI HDD probe to set bit 22 before
    landing in this descriptor — and our missing HDD means that
    upstream init is skipped).
(b) The descriptor we're matching is the WRONG one — there's a
    different "boot from disk" descriptor that should match instead,
    and SCC monitor is a fallback handler we're incorrectly hitting.

Next iteration: disassemble POST_DispatchTests (0x02F18) descriptor
walk + the descriptor table itself. Find which D2.b value picked the
0x429AC handler and why. Compare against MAME's `apple/maciici.cpp`
or NetBSD mac68k's boot trace for what the right path should look
like in cold boot with no disk attached.

### 🔬 SCC state captured at stall (2026-05-18 PM5)

New diagnostic test: `RealRom_DumpSccState_AtStall_42AA4`. Captures at
PC=0x40842AA4 (the BIOS poll instruction `BTST #0,(2,A3)`):

| Register | Value | Status |
|---|---|---|
| A2 | `0x50F00000` | ✓ VIA1 base (as expected) |
| A3 | `0x50F04000` | ✓ SCC base (as expected) |
| D7 | `0x00020000` | bit 17 ("SCC initialized") only |
| Ch A ctrl (RR0) | `0x56` | RxReady=**0**, ZeroCnt=1, TxEmpty=1, SYNC/HUNT=1, TxUnder=1 |
| Ch B ctrl (RR0) | `0x57` | RxReady=**1**, ZeroCnt=1, TxEmpty=1, SYNC/HUNT=1, TxUnder=1 |
| Ch A/B data | `0x00` | |

**Two divergences from expected post-init Z8530 state:**

1. **Channel A vs B asymmetry**: with nothing externally connected
   both channels should have identical RR0 = `0x56` (or 0x46 — see #2).
   Channel B has bit 0 (RxReady) = 1 spuriously. Suggests either:
   - Our per-channel reset wiring is wrong, OR
   - Some state leaks between channels (shared field that should be
     per-channel), OR
   - An auto-loopback / TX→RX cross-feed is active on B but not A.

2. **Bit 1 (ZeroCount) = 1 on both channels**: per Z8530 datasheet
   "Zero Count" is set when the BRG counter reaches zero. With BRG
   disabled, the bit is "X" (don't care) and is typically 1 at reset.
   Confirmed = expected reset state.

3. **Bit 4 (SYNC/HUNT) = 1 on both**: in async mode this bit reflects
   "RxA1" (after-reset state). On real Z8530 this clears once the
   chip enters async receive mode. Persistent =1 here suggests the
   BIOS hasn't actually configured async receive — OR our SCC's WR
   handling for the mode-select register doesn't clear this bit.

**Next iteration:**

- Investigate Channel A vs B asymmetry first — that's a clear bug
  signal in our Z8530SCC. Compare the per-channel reset paths.
- If Channel B reporting RxReady=1 is the trigger for a different
  code path that DOES set D7 bit 16, then fixing channel A to match
  may break the wait loop. But if RxReady=1 is wrong, the right fix
  is to clear channel B's bit, not propagate the bug.
- Cross-reference NetBSD mac68k zs.c init sequence with the WR-write
  pattern from the chip-init-table at ROM+0x42E76 to see what mode
  the BIOS thinks the SCC is in.

### 🔍 Ghidra annotations + corrected analysis (2026-05-18 PM4)

**Annotated in the 368CADFE - Mac IIci.ROM Ghidra database** so future
sessions don't repeat the work:

| Symbol / address | Ghidra name | Notes |
|---|---|---|
| 0x40002E00 | `POST_Main` | Entry stub: SP, VBR, D2=0, JMP 0x40002F18 |
| 0x400008E0 | `POST_RouteResult` | Decides normal-vs-diag via DIAG_ROUTING_MASK |
| 0x40000908 | `DIAG_ROUTING_MASK` | = 0x00003900 |
| 0x40041118 | `POST_NormalBootEntry` | Where normal boot lands (D2=0 path) |
| 0x40042AA0 | (plate comment) | `SCC_SerialMonitor_StateMachine` — D7 bits documented |
| 0x4000008C | (plate comment) | Reset vector |

**Corrected root-cause:**

- POST passes (D2=0). Boot takes NORMAL path.
- Normal-boot entry at 0x40041118 calls chain of chip-init routines
  including the table-driven SCC init at 0x40042E76 (which sets D7
  bit 17 = "SCC initialized").
- Then drops into the state-machine at 0x40042AA0 — the **IIci's
  serial command monitor** (parses `*`-prefixed commands).
- The state-machine polls SCC RR0 bit 0 via (0x2, A3) where A3 = SCC
  base. The poll returns "no byte" every iteration. D7 bit 16
  (= "got byte to process") never sets → loop spins forever.
- This is NOT DiagMonitor. POST_BootFlags theory was wrong.

**User hypothesis (load-bearing for next session):**
> "POST checks if something is happening on the SCC and somehow we
> have failed to hook up this correct."

Probably the BIOS has a "wait briefly for MacsBug serial-debugger
attach" phase. On real hardware no debugger answers, the wait times
out, normal boot continues. In our emulator the SCC doesn't present
the right state for the timeout path so the wait never exits.

**Likely Z8530SCC divergences (to check next session):**

1. WR9 = 0xC0 (master reset) side-effects on RR0/RR1/RR3.
2. WR15 (external/status interrupt enable) interaction with the
   IUS / pending-IRQ chain.
3. BRG (baud-rate generator) not running so RR1/RR2 stay stale.
4. External SCC clock pacing (real IIci clocks SCC at 3.6864 MHz
   from the RBV — our `_cpu.ClockSpeed = 0` means SCC ticks per
   CPU instruction).

**Concrete next-iteration steps:**

- Add a diagnostic test that, after reaching PC=0x40842AA4, reads
  A3 directly (it should be a SCC base address like 0x50F04000) and
  dumps SCC RR0/RR1/RR3/WR1/WR9 via direct bus reads. Compare with
  NetBSD's expected state.
- Read NetBSD mac68k's z8530 driver to see what RR0 bit 0 polling
  looks like during the "wait for debugger" phase.

### 🔍 Diagnostic findings (2026-05-18 PM3 — root-cause analysis of ROM+0x42AA4 stall)

Three new diagnostic tests in `MacIIciBootExplorationTests.cs`:

1. **`RealRom_DisassembleHotLoop_AtRomOffset_42A00_to_42FA0`** — dumps the
   instruction stream of the stalled region.
2. **`RealRom_DisassembleSubroutines_CalledFromHotLoop`** — dumps the
   PC-relative JMP targets called by the loop body (0x42E40..0x43080).
3. **`RealRom_TraceHotLoop_42AA4_DumpVia1AndD7`** — runs boot to
   PC=0x40842AA4, dumps D7 + IPL + VIA1 register state, then
   single-steps 1000 instructions to confirm D7 doesn't change.

**Root cause: BIOS is in DiagMonitor SCC-RX poll loop.**

Evidence:

- D7 = 0x00020000 (bit 17 SET = "SCC initialized", bit 16 CLEAR = "no RX byte yet")
- IPL = 7 (interrupts masked — this is intentional, the poll routine runs in critical section)
- VIA1 IFR=0xE2 (T2 timer bit 5 set — T2 IS firing correctly as a delay tick)
- VIA1 IER=0xA3 (T2 IRQ + CA1 + CA2 enabled — but IPL=7 masks them)
- VIA1 ACR=0x00 (T2 in one-shot mode — correct)
- D7 unchanged in 1000 single-step instructions

The loop pattern:

```
0x42AA0: BTST #16,D7         ; bit 16 = "got SCC RX byte"
0x42AA4: BEQ.W 0x42B28       ; clear -> jump back
0x42B28: BRA.W 0x429B8       ; -> call SCC poll subroutine
0x429BC: JMP ($05AC,PC)      ; -> 0x42F6A
0x42F6E: BTST #17,D7         ; bit 17 = "SCC initialized" (set)
0x42F72: BEQ.B 0x42F98       ; clear -> early return
0x42F74: BTST #0,($0002,A3)  ; SCC RR0 bit 0 = Rx char available (clear)
0x42F7A: BEQ.B 0x42F98       ; clear -> early return  ← STUCK HERE
0x42F98: JMP (A6)            ; return; outer loop continues forever
```

`A3 + 2` is the SCC's RR0 (status register, channel A). The BIOS polls
RR0 bit 0 ("Rx character available") and only sets D7 bit 16 when a byte
arrives. With nothing feeding the SCC, the poll loop spins forever.

**This is consistent with the prior note:**
> "IIci is hardcoded to take the diagnostic path per
> DOCS/MacIIci_BIOS_POST_Analysis.md §Phase 4 — POST Route Result:
> POST_BootFlags = 0x3900 makes bit 8 (phase 5) → diagnostic."

The IIci ROM (368CADFE) routes to DiagMonitor by design when POST_BootFlags
has bit 8 set. Real Macs with proper boot config take the normal boot path
and never enter this loop. **Our boot path is stuck in diagnostic because
upstream POST is signalling diagnostic-required**.

**Next-iteration paths (one blocker per commit — pick ONE):**

- **(a) [Right fix]** Ghidra-disassemble Phase 4 POST Route Result at
  ROM+0x008E0. Figure out what makes the IIci ROM set
  `POST_BootFlags=0x3900` instead of `0x0000`. Likely a memory probe,
  RBV config-handler stub, NCR5380 SCSI presence check, or RTC PRAM
  signature value that doesn't match what the BIOS expects on cold
  boot. Once we fix that, the BIOS takes normal boot and exits
  DiagMonitor.
- **(b) [Wrong but useful diagnostic]** Inject a fake SCC RR0
  "Rx char available" + queue a 'g' (go) command byte to make
  DiagMonitor exit to normal boot. Per `feedback_no_rom_bypass_hacks`
  this is FORBIDDEN as a permanent fix — but as a short-lived
  diagnostic to see how far boot then gets, it could be valuable.
  Must be removed once (a) is fixed.

### ✅ Done in next iteration (2026-05-18 PM2 — AppleADBModem wiring)

- **AppleADBModem wired into MacIIciMachine.** `MacIIciMachine.cs` —
  replaced `ADBModem` (CUDA stub, used by IIsi/LC/Quadra) with
  `AppleADBModem` (PIC1654S 342S0440-B, the actual IIci ADB controller).
  Field type, property type, `BuildBundle` field+ctor, and the chip
  instantiation in `Build()` all updated. New event subscriptions:
  - `_via1.OnShiftOutput += b => _adbModem.OnByteFromHost(b)` — CB2 shift-out → modem
  - `_adbModem.OnDataToHost += b => _via1.QueueShiftInput(b)` — modem TALK response → SR
  - `_adbModem.OnIrqChanged += a => { _adbIrqAsserted = a; UpdateVia1PortBInput(); }` — PB3 active-LOW IRQ
- **New `UpdateVia1PortBInput()` helper.** Replaces the inline PB-input
  composition in the VIA1 OnPortBOutput handler so the modem's
  asynchronous IRQ assertion can re-push PB input between host writes.
  Composes PB0 (RTC DataOut) + PB3 (modem IRQ, active LOW).
- **Reset path.** `_adbIrqAsserted` cleared in `Reset()` alongside the
  VIA1/RBV/SCC interrupt latches.

### ✅ Done in this iteration (2026-05-18 PM)

- **MacRTC CE-polarity fix.** `MacIIciMachine.cs:348-355` — `SetEnable(true)`
  when PB2=0 (active-low CE). Before: RTC saw zero bytes despite 61,071 VIA1
  Port B writes. After: full bidirectional byte exchange.
- **MacRTC PRAM default-population.** `MacRTC.InitDefaultPram()` —
  pre-populates signature `0xA5 0x5A`, display mode, boot device, seconds,
  32-bit addressing flag, and big-endian 16-bit checksum at `0xFE-0xFF`.
  Cures the "dead battery" retry loop.
- **MacRTC host-clock pass-through option (default ON).** `MacRTC.UseHostClock`
  property; reads of the seconds register return live host wall-clock seconds
  converted to the Mac epoch (1904-01-01, offset `2_082_844_800`). 6 unit
  tests in `MacRTCTests.cs`.
- **AppleADBModem class built.** `Chips.Apple/src/ADB/AppleADBModem.cs` —
  HLE of Apple 342S0440-B (the actual IIci ADB Modem; the older `ADBModem`
  class in the same folder is CUDA = 343-0030-A used by IIsi/LC/Quadra).
  25 unit tests green. **Not yet wired into MacIIciMachine.**
- **MacIIci README.** `src/Machines/Apple/RetroCore.Machines.MacIIci/README.md`
  documents the RTC wiring (VIA1 PB0-2), host-clock default, and PRAM
  checksum semantics.
- **RTC trace harness.** `MacIIciBootExplorationTests.cs:RealRom_TraceRtc_5MInstr`
  uses `MacRTC.OnByteReceived` / `OnByteSent` to capture every transition
  during boot — used as the diagnostic loop that drove the fixes above.

### 🚧 Still left (ordered by likely-immediate impact)

| # | Task | Why it matters | Effort |
|---|------|----------------|--------|
| 1 | ~~Wire `AppleADBModem` into `MacIIciMachine`~~ — **DONE 2026-05-18 PM2.** Wiring landed cleanly; AppleADBModem 25/25 + MacIIci 39 still pass. Boot did not advance because the CPU is not yet reaching Phase 10; ADB is wired but inert until the new ROM+0x42xxx stall is resolved. | n/a — completed | n/a |
| 1a | **Ghidra disassembly of ROM+0x42xxx hot loop** — six PC buckets: 0x42F70 / 0x42AA0 / 0x429B0 / 0x42F60 / 0x42F90 / 0x42B20. Identify what device/register the BIOS is polling here. This is the new immediate blocker (replaces RTC bit-bang as the active stall). | Tells us which chip needs fixing to advance past current PC=0x40842AA4 | L — manual ROM reverse-engineering |
| 2 | Verify `RealRom_Boot_TracePcLandmarks` crosses new landmarks after 1a fix | Confirms the chip fix actually advances boot | S — re-run existing test |
| 3 | Ghidra decompile of RTC-shift CALLERS (`0xB238`, `0x44530`) | Identifies exact RTC commands the BIOS expects → may reveal further protocol gaps | L — manual ROM reverse-engineering |
| 4 | Cross-reference NetBSD `sys/arch/mac68k/dev/clock.c` PRAM sequence | Canonical reference for byte-level RTC protocol | M — cite-by-line in a new doc |
| 5 | Phase 7 SCC Init blocker investigation | After ADB completes, SCC is the next phase the BIOS calls | M — Z8530SCC chip already exists; check IIci-specific register-address decode |
| 6 | NCR5380 SCSI bus walk on cold boot | BIOS will scan SCSI IDs 0-6 once Phase 10 returns | M — chip wiring exists; needs SCSI target devices attached for `IIciSetup_DriveQuery` to succeed |
| 7 | RBV ScrnBase low-mem polling (`0x0824`, `0x02F4`) | Required for a window host to show the *live* framebuffer instead of stale RAM | M — port legacy `MacIIciMemory` poll logic into a runner-side display surface |
| 8 | Sdl2CliDemo `ConsoleAutoAttach.cs` build break | Unblocks interactive run of MacIIci via the SDL2 host | S — independent of boot work |
| 9 | First HappyMac sighting | End-to-end: ADB OK → SCC OK → SCSI scan OK → ROM hands off to FinderEnv → BootBeep + smiley face icon | XL — depends on #1-#7 all landing |

### 🎯 Realistic scope reset

Reaching the Happy Mac icon is **NOT a single-session task** from the
current state. It is a multi-iteration chain through ADB, SCC, SCSI, and
RBV, and several blockers will require manual Ghidra disassembly of the
1989 ROM (no public source). The "next session" goal should be limited
to landing **task #1 + task #2** (AppleADBModem wired, landmark test
shows Phase 10 reached). Each subsequent task is a separate iteration
that should ship with its own commit, its own test, and a status-fence
update here.



## Plan for the next session (read this FIRST) — 2026-05-18 update

The 2026-05-17 plan below is superseded by the more current analysis
in this section. The session of 2026-05-18 landed three boot-advancing
fixes (I/O rebase, ExecuteOneSafe, AppleADBModem class) and identified
the next blocker as the RTC bit-bang loop. Plan ordered tasks 1–7,
matching the in-tree task list created the same day.

### 🟢 What's WORKING (confirmed by tests)

| Layer | Evidence |
|---|---|
| ROM load (checksum `0x368CADFE`) | `RealRom_LoadsByChecksum` ✅ |
| Reset vector (PC=`0x4080002A`, SSP=`0x368CADFE`) | `RealRom_ResetVector_PointsIntoRomSpace` ✅ |
| Boot overlay disable on first ROM read | `BootOverlay_FirstRomRead_DisablesOverlay` ✅ |
| Phase 1 POST_Start, Phase 2 POST_Main, Phase 3 RunTestDispatch | reached |
| Phase 11 Config Store, 12 Config Tables, 13 VIA/RBV Init, 19 Exception Vectors | reached |
| VIA1 at NetBSD IOBase `0x50F00000` | `Verify_Via1_Ier_Mapped_At_HighMirror_50F01C00` ✅ |
| VIA1 IER returns `0x80` per Rockwell spec | verified |
| 68030 PMMU `PMOVE TC` enables MMU; subsequent translated writes succeed | `RealRom_SimulateWriteAt_4C0C` ✅ |
| Line-A Toolbox traps route via vector #10 | `ExecuteOneSafe` |
| 25 `AppleADBModem` unit tests | ✅ |
| 206 Chips.Apple + 25 MacIIci tests | all pass |

### 🔴 What's NOT WORKING

| Status |
|---|
| Phase 7 SCC Init (ROM+`0x44424`) — not reached |
| Phase 10 ADB Init (ROM+`0x444D2`) — not reached |
| DiagMonitor_Entry (ROM+`0x434E4`) — not reached |
| HappyMac / screen output — not reached |
| **Outer cycle through 2801 PCs after Phase 19** — spins forever |
| AppleADBModem actually wired in `MacIIciMachine` — not done |
| Sdl2CliDemo build (blocked by `ConsoleAutoAttach.cs` from another agent) — not done |

### ✅ What we KNOW (high confidence)

1. **Hot loops are RTC/PRAM bit-bang, NOT ADB.** PC frequency histogram
   (30 M instructions, single-stepped):
   - ROM+`0xB23A` area (~15.5K hits/PC) = shift-OUT 8 bits to `(A1)` with
     bit-1 clock — see Ghidra function `ADB_ShiftOut_8bits_Via1PortB`
     (misnamed by me earlier; it's actually RTC bit-bang on PB0-2)
   - ROM+`0x44538` area (~12K hits/PC) = shift-IN 8 bits from VIA1
     Port B, bit-1 clock, bit-0 data — `ADB_ShiftIn_8bits_Via1PortB`
   - ROM+`0x44556` area (~2K hits/PC) = shift-IN variant with DDRB
     direction toggle — `ADB_ShiftIn_8bits_Via1PortB_DDRB`
   - ROM+`0x44CB6` area (~2K hits/PC) = SRQ-style timing poll
     (256 iterations with NOP delays) — `ADB_DetectSRQ_PollDataLine`
2. **PB0-2 of VIA1 are the RTC/PRAM lines** per NetBSD `viareg.h`:
   - `DB1O_rTCData` = `0x01` (bit 0)
   - `DB1O_rTCCLK` = `0x02` (bit 1)
   - `DB1O_rTCEnb` = `0x04` (bit 2)
3. **Our wiring matches MAME** — `mame/apple/maciici.cpp:380-384` routes
   PB0-2 to a real RTC chip (MacRTC), PB4-5 to the ADB Modem.
4. **The BIOS is endlessly retrying RTC operations.** No progress past
   those 2801 PCs in 300 M instructions.

### ❓ What we DON'T KNOW

1. **What specific RTC commands the BIOS is sending** (we see bit-bang
   loops but not the assembled byte sequences).
2. **What the BIOS expects the RTC to return** vs what we return.
3. **Whether our PRAM checksum algorithm matches Apple's** (`ADBModem.Reset`
   computes one; `MacRTC` may compute differently or for a different range).
4. **Whether the clock edge polarity is correct** for the 343-0042-B
   (we shift on FALLING per `MacRTC.SetCLK:281`; ROM may sample on the
   opposite edge). *Answered 2026-12-28:* a bit to the chip is taken when the
   clock goes up, a bit from the chip is read after the clock went down
   (Inside Macintosh, volume III, page III-37); `MacRTC.SetCLK` now does this.
5. **Whether the CE signal direction matches** (we treat
   `true = enabled = CE low`; ROM may invert).
6. **Whether our seconds counter starts at the right epoch** (Mac epoch
   = Jan 1, 1904; Unix epoch = Jan 1, 1970; off-by-decades values look
   like "RTC dead" to the BIOS).
7. **Whether the BIOS is failing at PRAM checksum validation or at the
   seconds-counter read.**

### 🔧 How to FIND OUT — mapped to numbered tasks

**Task #1: RTC byte-sequence tracer.** Instrument `MacRTC` entry
points (`SetDataIn` / `SetClock` / `SetEnable` / `DataOut`), capture
every transition during 5 M boot instructions. Output to a text file
we can compare to NetBSD's RTC driver sequences. Will reveal exact
command bytes + responses.

**Task #2: Decompile the shift CALLERS in Ghidra.** The bit-bang
routines at `0xB238` / `0x44530` are leaves; their callers know the
command codes and assemble bytes from the high-level RTC protocol.
Once we see `JSR shift_out; D1=0x35` we know it sends `0x35` to the
RTC. Annotate in Ghidra with proper names + comments.

**Task #3: NetBSD's RTC driver.** `sys/arch/mac68k/dev/clock.c` (or
similar) reads PRAM at boot via the same chip. The command sequence
there is the canonical reference. Compare byte-for-byte. Cite line
numbers.

**Task #4: MacRTC vs spec audit.** Read every public method in our
`MacRTC.cs` against the Apple 343-0042-B datasheet + MAME's
`rtc3430042.cpp` implementation. Look for command-opcode mismatches,
edge polarity differences, CE polarity inversion, checksum algorithm
divergence, PRAM default values.

### 🎯 Root cause hypothesis (educated guess before tracing)

**Most likely:** PRAM checksum mismatch. The 1989 IIci ROM validates
PRAM checksum on cold boot; if the checksum is wrong it enters an RTC
re-read loop to confirm the read is stable, then would re-initialize
PRAM if reads are consistent. Our MacRTC may compute checksum
differently (different algorithm or different byte range).

**Second most likely:** Clock edge polarity. Our `MacRTC.SetCLK`
shifts on falling edge (line 281); the ROM may sample on falling edge
instead, making our timing off by one bit.

**Third:** PRAM defaults wrong — seconds counter starts at `0`
(= Mac epoch Jan 1, 1904) which is a sentinel value the BIOS treats as
"battery dead, reinitialize".

### 🛠️ Fix plan (numbered tasks, in execution order)

| # | Subject | Output |
|---|---|---|
| 1 | Trace exact RTC byte sequences in the boot loop | Captured command/response stream |
| 2 | Decompile the RTC-shift CALLERS in Ghidra | Annotated functions + command opcodes |
| 3 | Cross-reference NetBSD's PRAM read/write sequences | Canonical sequence + citations |
| 4 | Audit our MacRTC vs the 343-0042-B spec | List of spec divergences |
| 5 | Identify root cause + fix the RTC chip | Boot advances past Phase 19 |
| 6 | Wire AppleADBModem into MacIIciMachine | Boot reaches Phase 10 ADB Init → DiagMonitor → HappyMac (expected) |
| 7 | Investigate ConsoleAutoAttach.cs build break | Sdl2CliDemo builds again |

**Order matters:** Fix RTC first (it's the immediate blocker). ADB is
the next blocker after that. The Sdl2CliDemo break is independent and
can be fixed in parallel.

### 🕐 RTC enhancement — host-clock pass-through (queued for follow-up)

**Status:** Compile-time feature is IN (2026-05-18) — see
`MacRTC.UseHostClock` property (default false). When set to `true`,
register reads of the seconds counter return live wall-clock time
converted to Mac epoch (seconds since 1904-01-01) instead of the
internal advancing counter. Writes still target the internal counter
so the user-set-date flow keeps working. 6 unit tests cover the
property in `MacRTCTests.cs`.

**Remaining work to fully ship this option:**

- [ ] Expose the toggle on `MacIIciMachineConfig` (similar to existing
  `RamBytes`) so hosts can opt in without touching the chip directly.
- [ ] Wire a CLI flag (`--rtc-host-clock`) or a config field in the
  machine's INI so users can flip it without recompiling.
- [ ] Add a `chip.set rtc UseHostClock true` command surface (or
  generic chip-property setter) in the Cli BuiltInCommands so the
  feature is discoverable from the overlay.
- [ ] Document in `Chips.Apple/src/docs/README.md` under MacRTC.
- [ ] Cross-pollinate: same option may be useful for any RTC chip
  (MC146818, RTC72421, MK48T08, etc.) — consider a small
  `IHostClockable` interface in Abstractions if more chips need it.

### Honest snapshot 2026-05-17

- **Boots?** ❌ No. Real ROM (checksum `0x368CADFE`) loads, reset vector
  resolves (PC=`0x4080002A`, SSP=`0x368CADFE`), overlay disables on first
  ROM read, Phase 1 `POST_Start` is reached. After that the CPU **spins
  in a hot loop at ROM+0x2F00–0x3140 (Phase 3 `POST_RunTestDispatch`)**
  and never advances. 200 M instructions tried; no `NormalBoot_Entry`,
  `SCCPortDetect`, `VectorTableSetup`, or `DiagMonitor_Entry` landmark
  is crossed. No HappyMac, no boot beep, no visible screen.
- **Boot test gate?** ❌ Diagnostic only. Four tests in
  `tests/MacIIciBootExplorationTests.cs` (all auto-skip when the ROM at
  `$RETROCORE_HOME\Machines\Macintosh\Roms`
  is absent). None asserts a late-POST anchor — that anchor PC is unknown
  until ROM disassembly identifies it.
- **Visual renderer wired?** ❌ No. `grep MacIIci Nuget/Tools/` returns
  zero hits. `RBV.GetDisplayBuffer()` works, but `ScrnBase` low-memory
  polling (legacy `MacIIciMemory` reads `0x0824` / `0x02F4` every frame
  to retarget the RBV framebuffer offset to wherever Mac OS placed the
  live screen) is NOT ported. Without ScrnBase polling, a host window
  would show stale memory, not the live framebuffer.
- **Chip-graph fidelity:** ✅ all MAME audits complete — see "MAME
  cross-reference audit" section below.

### Step-by-step plan (in order)

> Each step lists the exact file(s) to touch and the success criterion.
> Stop at the first step that the user wants reprioritised.

**Step 1 — Phase 3 dispatcher dead end (NEW ANALYSIS 2026-05-17, BP9 landed but insufficient)**

Status update from the previous "needs Ghidra" framing: in-process
disassembly of ROM+0x2F50..0x3150 via `MC68KDisassembler` over the live
bus (see `tests/MacIIciBootExplorationTests.cs` →
`RealRom_DisassembleHotLoop_AtRomOffset_2F50_to_3150`) identified the
actual blocker without external Ghidra.

The infinite loop is the **descriptor-walk inner loop at
ROM+0x2F7C-0x2F88**:

```
2F7C: MOVE.L (A0)+,D0       ; load next descriptor offset
2F7E: BEQ.B $40802F52        ; if end of table (D0=0), restart
2F80: LEA (-$04,A0,D0.L),A1  ; compute descriptor address
2F84: CMP.B ($0013,A1),D2    ; compare descriptor key against D2.b
2F88: BNE.B $40802F7C        ; mismatch -> try next descriptor
```

The dispatcher walks the descriptor table looking for an entry matching
`D2.b`. One of the test handlers leaves `D2.b` at a value no descriptor
matches; the walk reaches end-of-table, jumps back to 0x2F52, walks
again, forever. POST never exits to reach `POST_RouteResult` at
ROM+0x008E0.

BP9 (force `D2 = 0` at `POST_RouteResult`) is implemented per
`DOCS/MacIIci_BIOS_POST_Analysis.md` Step 1, lands cleanly, and the
unit test `BP9_FiresOnce_ClearsD2_AtPostRouteResultEntry` passes. But
in the real boot run, the dispatcher never returns from
`POST_RunTestDispatch`, so BP9's trigger PC is never hit and it does
not unblock boot.

The previous boot-failure doc assumed dispatch returns to routing
(because their reference run reached `POST_RouteResult`); ours doesn't,
because we are missing different hardware behaviour than they had.

Next concrete steps (pick one — listed easiest-first):

- **(a) Add a D2-trace BP at the dispatcher.** Watch ROM+0x305A area
  (where `D2.b` is updated by test handlers per the JMP chain) and log
  every distinct `D2` value seen and the PC that produced it. Run the
  boot test once. The first `D2.b` value that the descriptor walk
  cannot match is the hardware test our chip graph fails. Identify the
  chip, fix or stub it correctly, re-run.
- **(b) Force-exit POST.** Add `BP10` at ROM+0x2F7E that fires when
  `D0 == 0` (end-of-descriptor-walk), clearing `D7` bit 27 and forcing
  `JMP (A6)` to bail POST entirely. This bypasses POST validation; boot
  jumps into `POST_RouteResult` (0x008E0) with whatever `D2` we leave,
  where BP9 then forces `D2 = 0` → normal boot. CAVEAT: bypassing POST
  means skipped hardware tests may have left invalid state; the normal
  boot path may then crash deeper.
- **(c) Ghidra full disassembly.** Load the IIci ROM into Ghidra,
  disassemble all descriptor handlers (the JMP-chain we partially see
  at ROM+0x3040-0x30FE), map each `D2` result code to the test it
  comes from, fix or stub the failing test's hardware. Highest cost
  but produces the most durable answer.

Success criterion (any path): `RealRom_Boot_TracePcLandmarks` reports at
least one landmark past ROM+0x3140 (any of `Phase 4 Dispatcher` /
`Phase 5 Early HW Init` / `Phase 7 SCC Init` / `DiagMonitor_Entry`).

**Step 2 — Add a real-ROM regression gate**

Once Step 1 yields a landmark the boot actually reaches, model a new test
on `src/Machines/Sun/RetroCore.Machines.Sun3/tests/Sun3_60BootTests.cs`
(method `Sun3_60_Boot_ReachesPostBannerEntry`). Add to
`tests/MacIIciBootExplorationTests.cs`:

```csharp
[Test]
public void RealRom_Boot_ReachesPhaseXAnchor()  // X = whatever Step 1 found
{
    if (!RomAvailable()) Assert.Ignore(...);
    // run within a sane budget; assert PC reaches the anchor.
}
```

Per `feedback_never_change_unit_tests`: once this test exists, it stays —
don't loosen it.

**Step 3 — Port the ScrnBase poll + wire a window**

Two parts, order matters:

- **3a — ScrnBase polling.** Port `MachineMacIIci.GetDisplayBuffer`
  from `Emulated.Machines/Apple/MacII/MachineMacIIci.cs` into
  `MacIIciMachine.cs`. It reads `0x0824` (32-bit ScrnBase) and `0x02F4`
  (24-bit ScrnBase) every call, picks the first valid one, computes
  `framebufferOffset = ScrnBase - RamStart`, and pushes it to
  `_rbv.FramebufferOffset`. Then override
  `MachineBase.GetDisplayBuffer()` to call `_rbv.GetDisplayBuffer()`
  with the freshly-set offset. NO new test needed (covered indirectly
  by step 3b).
- **3b — Wire a host window.** Add a `--dll` discovery entry for
  `MacIIciMachine` in `GraphicsMachineRunner` (the same Tools host that
  picks up Dragon 32/64 and Sun-3). Run it against the real ROM; expect
  an empty / striped screen at first (because boot still doesn't reach
  the screen-clear), then HappyMac once Step 1 unblocks Phase 3.

Success criterion: launching the GraphicsMachineRunner with
`--dll Machines.MacIIci.dll --rom <path>` shows a 640×480 black-and-white
or RGB framebuffer (content depends on how far boot gets).

**Step 4 — Perf gate baseline**

After Step 1 unblocks meaningful execution, add a 100 K-instruction
tight-loop benchmark to `tests/`, modelled on the Sun-3 / 8080 perf
tests. Records to `perf/perf-history.jsonl` per
`feedback_perf_gate_machine_adaptive`. Hard floor `>1M instr/sec`;
report-only on machine-local median.

**Step 5 — Briefing doc + CHANGELOG**

Write `src/docs/architecture/maciici-machine-port-briefing.md` (covers chip
graph, boot-overlay design, BP0–BP9, ScrnBase plumbing, MAME-divergence
notes). Add `CHANGELOG.md` to the package. Only after boot reaches a
stable late-POST or boot-to-HappyMac state.

### Things NOT to do (avoid wasted effort)

- ❌ Don't bump the instruction budget past 200 M and call it a day —
  the boot is genuinely stuck, not slow. More instructions in the same
  hot loop adds zero signal.
- ❌ Don't write speculative boot patches without a Ghidra disassembly
  of the waited-on CSR. BP0–BP8 were derived from documented analysis;
  BP9+ must follow the same evidence trail.
- ❌ Don't refactor the chip-graph wiring "just to clean it up" — the
  MAME audits are complete and the layout is faithful (see audit
  section). Cleanup churn invalidates the audit.
- ❌ Don't try to make the boot exploration tests pass-instead-of-skip
  by lowering their assertions. They're diagnostic by design.
- ❌ Don't change `RBV.cs` pseudo-VIA offset `0x01` handling without
  Ghidra evidence from the real ROM. The current behaviour (returns
  `_monitorType`) matches the unit test; MAME suggests it should be 0
  (config_handler unbound), but no public source confirms which is
  correct on real hardware. See Chips.Apple README §"RBV — Port-Fidelity
  Notes / Where to find the truth" for the full audit + Ghidra recipe.
- ❌ Don't add `applepic` / `egret` / `cuda` chip wiring — confirmed
  not-used-by-IIci in the MAME audit. Only ADBModem is the right
  handler for VIA1 Port B bits 0-2 on this machine.

### Cheat sheet — file map

| Concern | File |
|---|---|
| Machine class + chip wiring | `src/MacIIciMachine.cs` |
| Address constants (VIA1, RBV, SCSI, IWM, etc.) | `src/MacIIciMachine.cs` (top of class) |
| Boot patches BP0–BP8 | `src/BootPatches/MacIIciBootPatches.cs` |
| Boot overlay disable trigger | `src/RomBootOverlayTrigger.cs` |
| SCSI DRQ pseudo-DMA window | `src/ScsiDrqWindow.cs` |
| Stride-decoded VIA1 wrapper | `src/GappedAddressDecoder.cs` |
| Boot exploration tests | `tests/MacIIciBootExplorationTests.cs` |
| Per-BP unit tests | `tests/MacIIciBootPatchTests.cs` |
| Machine sanity tests | `tests/MacIIciMachineTests.cs` |
| RBV chip (PseudoVIA + BT478) | `src/Chips/RetroCore.Chips.Apple/src/Video/RBV.cs` |
| Ghidra recipe for ROM analysis | `src/Chips/RetroCore.Chips.Apple/src/docs/README.md` §"RBV — Port-Fidelity Notes" |
| Legacy reference machine | `Emulated.Machines/Apple/MacII/MachineMacIIci.cs` |
| Legacy reference memory | `Emulated.Machines/Apple/MacII/MacIIciMemory.cs` |
| MAME reference machine | `E:\Dev\Emulators\mame\src\mame\apple\maciici.cpp` |
| MAME reference RBV | `E:\Dev\Emulators\mame\src\mame\apple\rbv.cpp` |
| MAME reference PseudoVIA | `E:\Dev\Emulators\mame\src\devices\machine\pseudovia.cpp` |
| User's IIci ROM (auto-loaded by tests) | `$RETROCORE_HOME\Machines\Macintosh\Roms\` |

## Boot-to-monitor (the headline blocker)

- [x] **Real ROM boot fixture.** `MacIIciBootExplorationTests.cs` loads
  the user's IIci ROM (checksum 0x368CADFE) from
  `$RETROCORE_HOME\Machines\Macintosh\Roms`.
  Tests auto-skip when the ROM isn't present (so CI stays green).
  Three exploratory tests pass:
  1. `RealRom_LoadsByChecksum` — loader picks up the file via the
     standardised `TryLoadFirmwareByChecksum<MacIIciMachine>` helper.
  2. `RealRom_ResetVector_PointsIntoRomSpace` — confirms the MC68030
     reset vector reads through the boot overlay correctly: SSP=
     `0x368CADFE`, PC=`0x4080002A` (the ROM is mirrored across the
     full 16 MB region 0x40000000-0x4FFFFFFF; Apple puts the reset
     PC in the upper mirror).
  3. `RealRom_Boot_TracePcLandmarks` — runs 50 M instructions, tracks
     a per-PC histogram, reports which documented landmarks were
     reached + the top 10 hottest PC buckets (helps identify where
     boot lingers).
- [ ] **Lift Mac IIci monitor-loop PC range.** After 50 M instructions
  the boot is in a RAM-scan / refresh-test loop at ROM+0x2F00-0x3140
  (boot's making progress but slow). None of the documented
  `NormalBoot_Entry` / `SetupHWConfig` / `SCCPortDetect` /
  `VectorTableSetup` landmarks reached yet. Either (a) bump the
  instruction budget, (b) inspect what hardware the loops at 0x2F00
  and 0x3000 wait on and skip via additional boot patches, or
  (c) read `DOCS/MacIIci_BIOS_POST_Analysis.md` for the expected
  POST phase sequence.

## Stubbed chips / missing wiring

- [x] **IWM floppy controller** (NOT SWIM1 — see below). Wired at
  `0x50016000-0x50017FFF`. MAME audit (`mame/apple/maciici.cpp:417`)
  confirms the IIci uses IWM, not SWIM1. SWIM1 appeared on the IIfx/LC
  family which came later. The earlier port wrote `SWIM1Controller` here
  — fixed in commit (see git log). The IWM `Tick()` is in the per-
  instruction loop. Note: `IWMController` ctor takes only a name; the
  address window is set via `SetAddressRange(IwmStart, IwmEnd)` rather
  than ctor args like SWIM1 used to do.

- [ ] ~~**MacRTC.**~~ **NOT NEEDED on IIci.** Confirmed via legacy
  `MacIIciMemory.cs:118-119,517-541`: on the Mac IIci, MacRTC is replaced by
  the CUDA chip's built-in PRAM + RTC. The legacy creates a `MacRTC(true)` but
  never wires it to VIA1 Port B — Port B bits 0-2 go directly to the ADBModem
  (CUDA) which provides PRAM-like storage through its own register file. The
  NuGet port already wires ADBModem correctly via VIA1 OnPortBOutput. No
  separate MacRTC instance needed.

- [x] **MacSCSI (vs raw NCR5380).** Swapped from the modern `NCR5380`
  (INcr5380Target plug-in stub) to the faithful `NCR5380SCSI` (SCSIBus-driven,
  the same variant `Sun3SIBoard` uses). Constructs a shared `SCSIBus` in the
  ctor, initiator ID 7, keeps the `GappedAddressDecoder(shift:4, mask:7)` for
  the IIci stride-0x10 register decode. Storage slot `"scsi"` registered via
  `MachineBase.Storage.RegisterSlot` exposing 7 mountable HDD units (IDs 0-6).
  `MountFile` / `Mount` delegates create a `SCSIFullDevice` per mount via
  `SCSIDeviceFactory.HardDiskFactory` (must be wired by the host before first
  mount — same convention as Sun-3). `_scsi.OnInterrupt` aggregated into the
  RBV/VIA2 IPL 2 slot per legacy. Two tests cover slot registration + bus
  wiring (`Storage_RegistersScsiSlot_With_7_Units`,
  `Storage_NCR5380SCSI_IsInitiatorOnSharedBus`).

- [ ] **SCSI DRQ at 0x50006000 + 0x50012000.** MAME `maciici.cpp:413,415`
  installs the SCSI DRQ register at TWO separate addresses (legacy port
  only mentioned 0x50006000):
  - `0x50006000-0x50007FFF` → scsi_drq_r / scsi_drq_w
  - `0x50012000-0x50013FFF` → scsi_drq_r / scsi_drq_w
  Our current ScsiStart=0x50010000, ScsiEnd=0x5001FFFF covers the second
  DRQ range as part of regular SCSI regs — wrong. Should split: SCSI regs
  at 0x50010000-0x50011FFF, DRQ at 0x50012000-0x50013FFF + 0x50006000.

- [ ] **VIA1 alt mirror at 0x50040000.** MAME `maciici.cpp:419` confirms
  this is a real second mapping of VIA1 (same registers, second address
  window). Legacy didn't model it; we don't either. ROM may probe it
  during machine-ID detection.

## MAME cross-reference audit (2026-05-17)

Started a systematic comparison against MAME source per
`reference_mame_location.md`. So far audited
`mame/apple/maciici.cpp` (696 LOC):
- **Address map** (lines 407-420): cross-referenced; found IWM-vs-SWIM1
  bug (fixed above), SCSI DRQ split missing, VIA1 alt mirror missing.
  Other addresses match (RBV, ASC, VIA1 main, SCC, SCSI regs base).
- **Interrupt routing** (lines 238-284): cross-referenced; our
  IplScc=4 > IplRbv=2 > IplVia1=1 matches MAME's
  field_interrupts() exactly.
- **I/O mirror `.mirror(0x00f00000)`**: MAME mirrors every I/O register
  across the 16 MB I/O space (0x50000000-0x50FFFFFF). We don't mirror
  any of them. The ROM may probe at non-canonical addresses during
  init. Cheap to add via GappedAddressDecoder or address-mask wrapper.

Remaining MAME audits performed:
- [x] `mame/apple/rbv.cpp` (287 LOC) — RBV is a COMPOSITE device:
  BT478 RAMDAC at offset 0x00-0x0F + PseudoVIA at offset 0x2000-0x3FFF.
  Our RBV correctly decodes both. Monitor type at PseudoVIA offset 0x10
  returns m_monitorType correctly (we already shift << 3 in ctor).
  Two semantic differences found:
    - At PseudoVIA offset 0x01: MAME wires `m_in_config_handler` which
      RBV leaves unbound → returns 0. We return `_monitorType` here.
      Probably wrong for Mac IIci context — fix candidate.
    - At PseudoVIA offset 0x10: MAME masks data &= ~0x38 then ORs in
      m_in_video_handler() (which returns m_montype). We just return
      m_montype directly, ignoring other register bits at 0x10. Loses
      "video disabled" bit 6 etc.
  Neither is a confirmed Phase 3 blocker but documented for future.
- [x] `mame/apple/cuda.cpp` / `applepic.cpp` — both exist but are NOT
  wired into IIci. MAME maciici.cpp:62,71 declares `m_adbmodem` and
  `m_egret`; the `via_out_b` path uses ADBModem only (egret is for the
  IIsi via_out_b_iisi variant, not IIci). Our ADBModem matches IIci
  wiring (no Egret needed for this machine).
- [ ] `mame/devices/machine/applepic.cpp` — deferred; not used by IIci.
- [ ] `mame/devices/sound/asc.cpp` — deferred; low priority.

## VIA1 CA1 wiring (60.15 Hz tick)

- [x] **Plumb RBV 60 Hz tick into VIA1 CA1.** `MOS6522VIA.SetCa1(bool)` exists
  in the NuGet port — wired `_rbv.On60HzTick` to `_via1.SetCa1(true);
  _via1.SetCa1(false);` for a falling edge. Matches the legacy
  `_via1.Signal(SIG_CA1, true/false)` pattern.

## SCC auto-loopback

- [x] **`EnableAutoLoopback`.** Property exists in NuGet `Z8530SCC` (line 176).
  Set to `true` in the MacIIci `Build()` per legacy `MacIIciMemory.cs:95`.

## Overlay-off semantics

- [x] **Trigger overlay disable on first 0x40000000+ READ, not on PC.**
  Implemented via `RomBootOverlayTrigger : IMemoryDevice` (in
  `src/RomBootOverlayTrigger.cs`). The ROM is installed as this device
  instead of a plain `InstallOverlay`, so every read through it can fire
  `OnFirstRead`. The machine subscribes via `DisableBootOverlay()` which
  drops the `ROM-Overlay`. Catches the MC68030 exception-vector-via-VBR
  case the PC-only check missed. Verified by
  `BootOverlay_FirstRomRead_DisablesOverlay_WithoutPcReachingRom` test.

## Firmware loading (standardised pattern)

- [x] **`TryLoadRomFromDirectory(romsRoot)` helper.** Adopts the
  `MachineBase.TryLoadFirmwareByChecksum<MacIIciMachine>` helper landed in
  commit `5d1e4c89d`. `MacIIciRomChecksum = 0x368CADFE` (lifted from legacy
  `MacRomLoader.CHECKSUM_MAC_IIci`). Added
  `[MediaDirectory(MachineMediaType.Firmware, "Roms")]` to the machine so
  the loader walks `<romsRoot>/Roms/` for any file whose first 4 bytes match
  the checksum. Two tests cover it:
  `TryLoadRomFromDirectory_NonExistentRoot_ReturnsFalse` and
  `TryLoadRomFromDirectory_LoadsByChecksum_FromRomsSubfolder`.

## Boot patches — verification gaps

- [ ] **BP test fidelity.** The current `MacIIciBootPatchTests.cs` exercises
  each BP in isolation against the documented trigger offset. They do NOT yet
  verify the patches fire correctly during a real ROM boot — that requires a
  ROM fixture (above). Add a `BootPatches_FireInExpectedOrder_OnRealRom` test
  once a ROM is available.

## Display / framebuffer

- [ ] **ScrnBase low-memory polling.** Legacy `MachineMacIIci.GetDisplayBuffer`
  reads `0x0824` (32-bit) and `0x02F4` (24-bit) ScrnBase globals every frame to
  keep the RBV framebuffer offset pointed at the live screen. Not yet ported —
  the NuGet machine has no `GetDisplayBuffer` override. The RBV chip exposes
  `GetDisplayBuffer()` directly; hosts can poll `_lastValidScrnBase` themselves
  for now.

## Tests + perf

- [ ] **Perf gate baseline.** No `perf-baseline.jsonl` exists. Add a 100K-
  instruction tight-loop benchmark once ROM boots far enough to reach a steady
  state.

## Documentation

- [ ] **Briefing doc.** No briefing exists for the IIci port (this is itself
  a TODO from the task brief). Once the boot-to-monitor works, write
  `src/docs/architecture/maciici-machine-port-briefing.md`.
- [ ] **CHANGELOG.md** for `Machines.MacIIci` once stable.

## Out of scope (do not pursue)

- 68030 PMMU translation — IIci's 32-bit mode is handled by ROM init code via
  TC/TT0/TT1 registers; the NuGet MC68KCpu has the MMU register surface but no
  active translation. The boot patches BP1+BP2 force 32-bit MemSysLock and
  bypass the 24-bit handle masker, so PMMU emulation is unnecessary for boot.
- NuBus expansion slots (display cards, accelerators). BP6 fakes "empty slot"
  for all three.
- CUDA real-time clock IRQ — CUDA modem is HLE, IRQ never fires.
- Mac IIci 32-bit dirty/clean ROM patching (Mode32 INIT).

---

**Cross-references:**
- Legacy machine: [`Emulated.Machines/Apple/MacII/MachineMacIIci.cs`](../../Emulated.Machines/Apple/MacII/MachineMacIIci.cs)
- Legacy memory: [`Emulated.Machines/Apple/MacII/MacIIciMemory.cs`](../../Emulated.Machines/Apple/MacII/MacIIciMemory.cs)
- Boot-failure analyses:
  - [`DOCS/MacIIci_BIOS_POST_Analysis.md`](../../DOCS/MacIIci_BIOS_POST_Analysis.md)
  - [`DOCS/MacIIci_Boot_Failure_Analysis.md`](../../DOCS/MacIIci_Boot_Failure_Analysis.md)
  - [`DOCS/MacIIci_Boot_Status_And_NextSteps.md`](../../DOCS/MacIIci_Boot_Status_And_NextSteps.md)
  - [`DOCS/MacIIci_NormalBoot_Flow.md`](../../DOCS/MacIIci_NormalBoot_Flow.md)
  - [`DOCS/MacIIci_POST_Sequence.md`](../../DOCS/MacIIci_POST_Sequence.md)
  - [`DOCS/MacIIci_DiagPOST_Analysis.md`](../../DOCS/MacIIci_DiagPOST_Analysis.md)
- Port-fidelity audit: [`DOCS/Audit_PortFidelity_2026-05-16.md`](../../DOCS/Audit_PortFidelity_2026-05-16.md)
- Sister machine: [`src/Machines/Apple/RetroCore.Machines.MacClassic/`](../RetroCore.Machines.MacClassic/)
