# Sun-4m machine port — TODO

**Next:** Phase 2: the SS4. The SS5 reaches ok (2026-11-04, `SunProm_ReachesOkPrompt_OnTheSs5Board("ss5")`: the network boot, Stop-A, ok on ttya after 704 M instructions; on 2026-12-28 also on the screen of a TurboGX+ card, `Sun4mSs5CardTests`). `ss4.bin` reaches ok after 223.8 M instructions through "Level 15 Interrupt" (2026-12-27): its write to the TCX card, which is not built, times out (BUGS.md, SS5 machine row). The full start needs the TCX card (phase 2 item 3). Then the Classic (no PROM on disk).

## Plan: phases and open items (order decided 2026-10-31; one machine at a time; shared parts: ask the owning session first)

Open items only; a finished item is deleted, its result goes to the notes below or to git history.

### Phase 1: SPARCstation LX, what is left after the SunOS login (active)

SunOS 4.1.4 boots from the configured disk to `lxsun login:` and a root shell, with the microSPARC instruction timing, the memory read time and the ESP at its 40 MHz (measured 2026-11-04, `LxSunOs_BootsToLoginAndRootShell`, explicit, 2 min 56 s in Release; login 2,536,767,488 instructions after `boot`, the fsck reboot included; the disk `media/HardDisks/LX_SunOS-4-1-4_configured.img` is local only). The test sets `boot-device disk` and `diag-switch? false` first, as an owner would.

1. [ ] **IOPTEs in the TLB** (item B below): the context question is answered by revision 01 of the guide; the separation of CPU and IO lookups is not documented (item B). Decided by Ronny 2026-11-04: left open, no guess built; the IOMMU keeps walking its table on every DMA until a document answers it. A reference emulator checked the same day models no shared TLB either (its IOMMU walks on every DMA, its TLB diagnostic ASIs read nothing), so it does not answer it. On the SS5 (microSPARC-II, which does keep IOPTEs in its TLB) Ronny decided the same day that a CPU lookup passes over IO entries and a DVMA lookup passes over CPU entries, read from the microSPARC-II manual pages 67, 75, 76, 94 and Figure 5.8 (BUGS.md, SS5 MMU row, assumption 4); the LX question above stays open.
2. Known, not blocking (BUGS.md rows): `fdintr: nobody sleeping` at boot (whether a real LX prints it is not known); SBus wait time of every device other than the boot PROM and the counter/timer; the DBRI command queue; the "Not modelled on the LX" list below.

### Speed, every SPARC machine (LX, SS5, SS4, the older Sun4mMachine variants, Sun-4c)

The machines must run as fast as the host allows (Ronny, 2026-11-03). Profile of the SS5 PROM after the LANCE lock fix: the scheduler loop over the chips 54-60 %, the Z8530s 18 %, the ESP 10-15 %, the 82077 4 %, the CPU about 10 %.

1. [ ] **Every chip ticks at its own clock**, the normal RetroCore path, not at the CPU clock: the clock its `[Chip]` attribute declares, or for a chip built with a board clock (the ESP) the clock it was built with. Done 2026-11-03 on the LX, SS5/SS4 and the older `Sun4mMachine` (SCC, ESP, LANCE, 82077 at 24 MHz from the 89C105 fpy_clk24 pin, counter/timers at `SlavioTimer.CountRateHz`), and on the Sun-4c for the LANCE and ESP. Left on the Sun-4c (SPARC1 session's machine): the 82072 has no clock in a document on disk; the counter/timer's tick also ends a word read that reaches it as four byte reads, so it cannot leave the CPU clock until the word access reaches the chip as one access.
2. [ ] **The Dragon design for memory, chips and scheduling** (Ronny, 2026-11-03): every board part installs itself on the bus and schedules its own chips, as the Dragon's cartridges do, so the machines share one set of parts. Built: `Sun4mSlavio` (the 89C105), `Sun4mDma2` (the 89C100, with the SCSI disk slot), `Sun4mBootProm`, and `Sun4mSbus` with its slots and wired-OR levels 1 to 7, where an `ISbusCard` installs itself in its slot's window (the LX's `Sun4mGxCard` in slot 3, `Sun4mDbriCard` with the CS4215 in slot 2). Left: the SS5's TCX as a card, once the TCX chip is built (phase 2 item 3); the Sun-4c's own copy of the Type-4 keyboard code, which `SunType4Keyboard` (Chips.Sun) replaces, for its owner to wire.
3. [ ] **The cost is the number of calls, not the chips** (profile of the LX PROM to `ok` in Release, 2026-11-03: the scheduler loop about 27 %, the byte-at-a-time device path about 26 %, the idle chip bodies about 4 %). Ronny chose both fixes on 2026-11-03. Done: a chip says how many of its clocks pass before one has work and sleeps through them (`IWakeableDevice`): the 82072/82077, the ESP board, the LANCE, the Z8530s and the SLAVIO counter/timers. Also done: 2- and 4-byte reads on the device path, with byte-by-byte kept for devices that cannot answer a wide read, and the uncached 8-byte DRAM read in one step. Measured again 2026-11-03: the LX PROM reaches `ok` in about 51 s (Release, 710,934,528 instructions, with the memory read time). Left: the profile now puts about 66 % inside `Sun4mLxMachine.Run`, which has the SPARC interpreter folded into it, so the profile cannot say which part; the scheduler is about 5 % and the memory port about 8 %. The next step is inside the CPU (the planned SPARC JIT), not the chips.

### Phase 2: SS5, SS4, Classic: the real PROM must start

1. [ ] **microSPARC-II MMU** - `Chips.Sun` `MicroSparc2Mmu` exists (2026-11-02, from the microSPARC-II User's Manual, Sun, Rev 1.1 July 1994, archive.org item "SPARCDocs"; 18 tests in `MicroSparc2MmuSpecTests`, among them the exact TLB entry `ss5.bin` writes). Wired into `Sun4mSs5Machine` (item 3). Why `ss5.bin` halts after 92 instructions on `Sun4mMachine` (measured with `SunProm_DumpFirstSteps`): it loads TLB entries by hand through ASI 6 (Table 41, page 120), each mapping the PROM page it runs in by its PROM offset (virtual 0xC000 to physical 0x7000C000), then clears BM and sets EN in one store; that needs a chip that resets at PC 0 in boot mode (Table 40, page 116), and `Sun4mMachine` starts at 0xFFD00000 with a plain SRMMU for OpenBIOS. The rules the manual leaves open throw (BUGS.md row "microSPARC-II MMU").
2. [ ] **microSPARC-II caches and memory controller** (16 KB instruction, 8 KB data; the LX's `MicroSparcCacheArrays` / `MicroSparcMemorySystem` are the microSPARC-I's 4 KB / 2 KB). Built 2026-11-02: `MicroSparc2Caches` (the tag and data arrays, ASIs 0x0C to 0x0F, the line flushes of ASIs 0x10 to 0x14 by Table 55) and `MicroSparc2DramBank` (8 banks of 32 MB, section 8.2; a partly filled bank repeats, an empty bank returns what the data lines last carried, and a word store drives both words of the 64-bit bus, Figure 8.1 and page 128). The reserved tag bits read back as written (Ronny, 2026-11-02). The lookup is built (`MicroSparc2CachePath`, 2026-11-02: chapters 6 and 7, write-through, a store miss fills only for a user store with SA set (Table 22), the fill orders of Tables 44 and 45, the non-cached cases of 6.11 and page 138, FLUSH). Left: whether the context takes part in a hit (it throws), ASI 0x39, parity.
3. [ ] **SS5 machine** on the real PROM (ss5.bin reaches ok on 2026-11-04 after the network boot and Stop-A; ss4.bin reaches ok early, see Next): `Sun4mSs5Machine` (2026-11-02) has the CPU (PSR IMPL 0 / VER 4, page 48; 8 windows), `MicroSparc2Mmu`, `MicroSparc2ControlSpace` (Table 30, built from section 5.7; the fault registers, a non-zero trigger and the VA mask read throw), the 8 DRAM banks, the boot PROM and the 89C105 registers at the LX offsets (the PROM's fourth instruction reads 0x71F00000), the SBus timeout and the 89C105 error acknowledge on CPU reads (`Ncr89C105AddressMap`). It stops with the address on anything not built yet. The PROM passes its 2 to 3 second keyboard wait (about 181.8 million instructions at one clock each), the MID write, the cache tag clear, the memory sizing, the TLB register test, the I/O TLB flush-all and address-flush tests, and its SBus timeout (0x7CC00000) and error acknowledge (0x71400300) tests. Its own file, because another session is changing `Sun4mLxMachine` (SCSI drive models); the 89C105 wiring it repeats from the LX moves into one shared place once that work lands. Built since: the microSPARC-II FPU (`SparcFpuModel.MicroSparc2`), the SBus time of counter/timer reads and of PROM byte cycles, the 82077, the ESP and DMA2 registers, the AFX present register. Left: the AFAR with no fault held, DMA through the IOMMU, LANCE, the TCX, the keyboard replies, memory parity and Table 5 instruction timing (BUGS.md row "Sun-4m SS5 machine"). Then `SunProm_ReachesOkPrompt` (ss4) on `ss4.bin` - the config still names `ss5.bin` for the SS4 - and `SS5_SunPromToOk_NeverSetsNoFault`.
4. [ ] Classic: on the LX's board since 2026-12-27 (`Sun4mClassicMachine`). Left: find a dump of its boot PROM (`classic.bin`), then its CG3 in slot 3 and its Am79C30A audio (BUGS.md row).
5. [ ] Check the SS5 ESP device ID (S4-DMA) against an SS5 document.
6. [ ] Check the SS4 and Classic IDPROM machine types (BUGS.md row; the SS10 and SS20 are checked, both 0x72).
7. [ ] SunOS from disk to a login on the SS5.

### Phase 3: SPARCstation 20 (SuperSPARC)

1. [ ] Find the MXCC (TMS390Z55) and SPARCstation 10/20 board documents (the Viking TMS390Z50 manual, Sun 800-4510-02, is on disk; no MXCC or MBus-to-SBus bridge document was found on disk, on bitsavers or on the web, 2026-11-17).
2. [ ] **Where both PROMs stop now** (BUGS.md rows "Sun-4m SS10 / SS20 on the real Sun PROM"): the SS10 reads the empty SBus slot 0 during its probe (the SBus timeout: the bridge's error acknowledge, AFSR, and the SuperSPARC data access error with its fault status registers, none of it built and no Sun document on disk); the SS20 stores 0xFFFFFFFF to the DBRI's REG0 (what the chip does with reserved bits is not in the data sheet); with a valid NVRAM configuration area both store to the processor counter of CPU 1 (obio 0x301000), and only CPU 0's counter is built.
3. [ ] Then, as the PROM reaches them: stores entering the store buffer when MCNTL.SB = 1 (4.12), DVMA to cached lines (Table 4-8; throws today), the rest of SUNW,sx (SS20; only its soft reset is built), the DMA2 and SLAVIO interrupts to the CPU on the SS20 interrupt levels, the memory controller fault address and diagnostic registers, 16 MB and 32 MB SIMMs, a VSIMM.
4. [ ] PROM to `ok`, then SunOS to a login.
5. [ ] SS10 / SS20 second CPU, last.

### Phase 4: Sun-4c (SS1, SS1+, SS2, IPX)

1. [ ] Start from the Sun-4c package's `docs/HANDOFF-CACHE-2026-10-30.md` and its `TODO.md` (its owner is the SPARC1 session; the shared-package changes are noted there).
2. [ ] SS2 cache data compare, MER bit 1, IPX context count, cgthree layout.
3. [ ] SunOS from the existing Sun-4c disk to a login.

## Notes from the bring-up (results and measurements; not a work list)

- **SunOS 4.1.4 installs on the LX from the Solaris 1.1.2 CD alone and boots to a login** (measured 2026-11-01/02 with `LxProm_BootDisk_PrintsTtya` and its run settings; the disks are local only). Recipe, each stage a run of that test with `diskWritable=1` and the `dialogue` setting (prompt=answer, "|" between entries, an answer ending in "~" is typed without Return):
  1. Blank 2128486400-byte disk on target 3, the CD on target 6, `bootCommand=boot cdrom`, budget 4000000000: `Enter a 1 or 2:=1|Enter a 1, 2, or 3:=1|format> =type|(enter its number):=13|format> =label|continue?=y|format> =quit|Enter a 1 or 2:=1` - the miniroot menu, then `format` labels the disk as SUN2.1G (entry 13; entry 0 is an 80 MB Quantum, there is no auto-configure entry), the miniroot is copied, and the machine reboots from `sd@3,0:b -sw` (about 40 minutes).
  2. That disk with the CD, `bootCommand=boot disk:b -sw`, budget 10000000000: `# =suninstall|>> =1|Selection => =1|[Y/N] : =n|Mini_install  Installs smallest=   x~|Start the installation? [Y/N] : =y|Reboot now? [Y/N] : =n` - Quick installation of Mini_install: newfs, root, usr, Kvm, Install and Networking, boot block, "System installation completed" after 7.1 G instructions (1.6 hours; the 4 G budget runs out in usr).
  3. That disk, `bootCommand=boot disk`, budget 4000000000: `and press the RETURN key.=2|Press RETURN to begin the manual setup=|[20;21H=lxsun~|lxsun=|Greenwich Mean Time=       x~|1 hours east of GMT=x~|[20;25H=1~|1=|[21;23H=2~|2=|[19;47H=y~|y=|[22;18H=|[22;47H=n~|n=|login: =root` - the first-boot configuration screens (host name lxsun, time zone GMT, accept the clock, no network, confirm, no root password, no user account), "Configuration successfully completed", the daemons, `lxsun login:` and `lxsun#` (about 25 minutes). The confirmation `y` needs its own Return; without it the screen waits.

- **The LX extended self-test after a Reset passes to the end** (measured 2026-11-01, `LxProm_ResetInDiagMode_SelfTestPasses`, explicit, about 16 minutes): every test from "MMU Context Table Reg Test" to "TOD Registers Test" with no ERROR, then "ttya initialized" and the SBus probe. What it needed: the DMA2 registers take word accesses only and set their SLAVE_ERR bit otherwise (NCR89C100 page 3-11, through the shared register access-width rules); a refused or unanswered CPU write is recorded in the AFSR and AFAR with a level 15 module error (microSPARC Table 10.1); a word store reaches a DMA2 register as one write; and the DMA2 SCSI next address registers (pages 3-28 to 3-31).
- **The long LX runs pass with these changes** (measured 2026-11-01): `boot cdrom` reaches the miniroot menu and its single-user shell (about 1 hour), and `LxSunOs_HaltsCleanly_AndTheSavedDiskBootsWithoutRepair` passes (1.3 hours).

- **SPARCstation 10 / 20 on the SuperSPARC (2026-11-17)**: `Sun4mMachine` builds the SS10 and SS20 on their own map: Viking reset (PC 0, boot mode, Table 4-1 page 53), the PROM at PA 0xF_F0000000 (page 54), the bypass ASIs 0x20 to 0x2F as PA[35:32] (page 94, so the old ASSUMPTION is now cited), `SuperSparcMmu` (MCNTL with MB = 1, the ASI 0x38 breakpoint registers), the SCCs, NVRAM, AUX1 and system control in space 0xF, and `MbusSbusBridge` at PA 0xF_E0000000 (from NetBSD headers and a real SS20 boot log; no Sun document). Any address nothing is built at throws, in every space. The old stop in the serial print routine was a string printer that never found a NUL because every ASI 0x2F read answered 0xFF. Since the second step the same day: the SLAVIO part (`Sun4mSlavio`) and the DMA2 part (`Sun4mDma2`) take their addresses as a setting (`Sun4mSlavioAddresses`, `Sun4mDma2Addresses`; the SS10/SS20 values from the real machines' prtconfs, kernel.org davem/prtconfs.git), the bridge translates DVMA through its IOMMU table, the SS10 IOMMU reads IMPL 0 / VER 3 and the SS20 IMPL 1 / VER 1 (both prtconfs and real boot logs), the IDPROM type is 0x72 on both, the software reset works, and the ASI 3 demap and ASI 0x36 / 0x37 flash clears are built. Since the third step the same day: the SuperSPARC cache tag and data arrays (ASIs 0x0C to 0x0F), the real flash clears, the store buffer (ASIs 0x30 to 0x32) and the ACTION register (ASI 0x4C), from Viking manual 4.7.6, 4.8.6, 4.12.7-4.12.9 and 4.14.4.5; both PROMs get through their cache clear routine (PROM offset 0x3D27C). Where each PROM stops now: BUGS.md rows. The OpenBIOS fallback cannot run on `ss10` / `ss20` any more: it was built for the SS5 map (PROM at 0xFFD00000, fw_cfg), which these boards no longer have (read from the code, not measured; no test runs OpenBIOS on them). `Sun4mSs20PromDiagnosticTests` (explicit) disassembles PROM ranges and logs every alternate space access of a run.
- **SPARCstation 10 / 20, fourth step (2026-11-17)**: the memory controller (`SunEccMemoryController`), the empty SIMM slots and slot second windows (`SunEccMemoryEmptySlots`), the bridge AFSR / AFAR and TLB flush registers, the power register (AUX2) at obio 0xA01000, the SS20 SX soft reset (`SunSx`), and a CPU fix (level 15 is taken with PIL 15). Both PROMs get through the SIMM probe, the memory and bridge error clearing, the NVRAM check and print their first text on ttya, then stop where the caches are turned on. Sources and the values not confirmed by a Sun document: BUGS.md rows "Sun-4m SS10 / SS20 on the real Sun PROM". `Sun4mSs20PromDiagnosticTests` (explicit) also has `Prom_PcHistogram`, which counts where a run spends its time.
- **SPARCstation 10 / 20, fifth step (2026-11-17)**: the SuperSPARC cached load, store and fetch path (`SuperSparcCachePath`, Chips.Sun) on the existing tag and data arrays, from Viking manual 4.7, 4.8, Tables 4-6 / 4-7 and chapter 8 (the walker reports the PTE C bit, `Srmmu.TranslateCacheable`); measured with an old/new A-B run that it does not slow the SS5 (OpenBIOS boot, 26.0 / 29.3 / 28.6 M instructions a second before, 31.3 / 28.1 / 29.8 / 27.1 after) or the Sun-4c (which runs none of the changed code; 14.5 to 18.6 M a second in both builds). The NVRAM message "Incorrect configuration checksum" is the PROM's answer to an empty configuration area; a second boot on what it wrote passes, so the SS10 / SS20 MK48T08 now keeps its contents between runs (`IBatteryBackedMemory`, `ss10-mk48t08.bin` / `ss20-mk48t08.bin` in the Sun4m Nvram folder). The SBus of these boards in space 0xE (`Sun4mSbusLayout`) and the on-board DBRI (slot 14 on the SS20, slot 15 at 0x08000000 on the SS10). Both PROMs probe their SBus now; where they stop: BUGS.md.
- **SunOS 4.1.4 `boot cdrom` on the LX reaches the miniroot menu and a single-user shell** (measured 2026-10-30, `LxProm_BootDisk_PrintsTtya(1500000000L)` with the run settings `bootCommand=boot cdrom` and `menuAnswer=2`). The kernel prints its banner and device probe, mounts the preloaded miniroot (`root on rd0a fstype 4.2`), prints "What would you like to do? 1 - install SunOS mini-root, 2 - exit to single user shell", and answering 2 gives the `# ` prompt on ttya. It takes about 650 M instructions to reach the menu: the kernel waits out long DELAY loops in the floppy driver (about 0.65 s each, 24 loop counts per microsecond). Two defects found and fixed on the way: the parallel port reset values (assumed, see BUGS.md) and the microSPARC MMU ignoring the NF bit (now honoured; what a suppressed load returns is assumed, see BUGS.md). Then answering 1 installed the miniroot onto a blank 2 GB disk (format, label, copy of the CD's miniroot; measured 2026-10-30, about 700 M instructions) and rebooting from that disk (`sd@3,0:b -sw`) gives the miniroot kernel and a `# ` shell on ttya from the installed disk. Defects found and fixed on the way: the NCR53C90 did not re-raise its DMA request after the FIFO gave up a byte (a memory-to-device data phase stopped after 16 bytes), and the CD-ROM's READ CAPACITY reported a one-block disc. Next: run `suninstall` from the miniroot to load the full system from the CD, then boot it to a login.
- **SunOS on the LX needs a Sun-4m disk** (measured 2026-10-29). `media/Disks/HD0_SunOS-4-1-4.img` is a Sun-4c install: its boot block (sector 1) carries `fiximp.c`, `mmu-npmg`, `npmgrps`, `vac-size` (Sun-4c PMEG MMU and cache), its kernels name the `TI TMS390C602A` FPU and Sun-4c, and the only Sun-4m files on it are `/usr/include/sun4m` headers. On the LX that boot block runs `lduba [FFFFA000] ASI 3` (segment map on a Sun-4c, MMU probe space on a Sun-4m) and the PROM prints "Data Access Exception"; a real LX would fail the same way. The install CD is `media/Disks/Solaris1_1_2.iso` (Solaris 1.1.2 = SunOS 4.1.4, sun4, sun4c and sun4m, from WinWorld, SHA-512 2d6123ef...); the scsi0 slot mounts an .iso as a CD-ROM on target 6 (the PROM's cdrom alias). `boot cdrom` now loads the kernel (item above); after that, install onto a blank disk.
- The OpenBIOS board (`Sun4mMachine`) still builds its ESP board with the S4-DMA device ID (8). The SS5 also has an NCR89C100, but that has not been checked against an SS5 document, so it was not changed.
- A. Memory speed on the LX: with every DRAM access going through `MicroSparcMemoryPort` (four slow-path byte calls per word), `LxProm_DumpSteps(20000000)` runs about 2.2 times slower than before the cache model (about 2.8 to 1.25 million steps a second, measured 2026-10-29). A word-wide device path in `MemorySpace` would remove most of it; that is the shared SystemBus package.
- The LX display is the onboard GX, a cgsix in SBus slot 3 at PA 0x60000000 (`SunCgSix`, TurboGX+ layout; the LX is an `IGraphicsMachine`). With a fresh NVRAM the PROM draws its banner and ok there (`LxProm_ReachesOkPrompt`, screenshots/lx-power-on.png). lx.bin's driver (`obduplo.fth`, SUNW,501-1672) probes slot 3 + 0x900000, the VSIMM: the LX GX has 1 MB of VRAM and 2 MB with the VSIMM. The VSIMM is fitted in the working tree and waits for the Sun-4c session to commit `SunCgSix`'s `vramBytes` parameter; without it the committed LX has 1 MB.
- B. The TLB is shared with the IOMMU (4.0.6, 4.0.9): IOPTEs live in the same 32 entries. `Sun4mIommu` walks without a TLB today. The guide documents the IO tag bit (Figure 4.28), the IOPTE in the TLB (Figure 4.8: W bit 2, Level 7, S 0), the full flush at 0x10000014 (all entries, CPU ones too) and the page flush at 0x10000018 (4.0.6.4). It does not say what context an IOPTE tag holds or whether an IO lookup compares it; that decides hits, duplicates and what an ASI 6 tag read shows. The microSPARC-IIep manual (Sun 802-7100) does not help: its TLB holds no IOPTEs. Found 2026-11-02: revision 01 of the guide (TMS390S10 "microSPARC User's Guide", Revision 01 of 25 November 1992, section 4.0.2.2; the archive.org item "SPARCDocs") says of the TLB context tag "This field is not used when referencing IOPTEs", and that IOPTEs and PTPs have the Level field set to use Index 1, 2 and 3; the microSPARC-II User's Manual (Sun, Rev 1.1 July 1994, same item) says the same and adds an optional TRCR mode that keeps IOPTEs in entries 48 to 63 of its 64-entry TLB. Our copy is revision 02 and lacks that sentence. Also read 2026-11-04: the TMS390S10 data sheet (Texas Instruments, Product Preview, version 8/21/92), bound into the SPARCclassic Engine OEM Technical Manual Part Two (Sun 801-3137-10, April 1993) after a copy of revision 02 of the guide. It says the context tag "is not used when referencing I/OPTEs" and that context matching is required "of a PTE", and describes the tag's I/O bit as "if set to zero, indicates that an I/OPTE resides in this entry", the opposite of the guide's wording; Part Three (the I/O chip set) has no TLB text. Still in no document: whether a CPU lookup skips entries with the IO bit set and an IO lookup skips entries without it (an IOPTE has S = 0 and an unused context, so the tag rules alone do not keep a CPU lookup of the same virtual page off it).
- Not modelled on the LX: the data cache internal registers (ASI 0x39 throws), DMA and table walk writes to a line a cache holds (they throw: the guide does not say what happens to the line), SBus write timeouts (AFSR + level 15, they throw), parity errors in the MFSR/MFAR (the registers describe the last memory request, and throw where the guide does not settle which request that is: `Sun4mLxMachine.LastMemoryRequest`), the order of a table walk against the requests near it (the TLB replacement counter does not advance during a walk), the SBus slot bypass bit, a floppy drive (the controller is there; no drive, no data commands), the SLAVIO auxiliary I register keeps only TC on a write and reads it back (the 89C105 manual page 6-47 says LED, E and M are kept, T always reads 0 and a 1 sends a TC pulse to the 82077; `SlavioMiscTests.WriteAux1_MasksToTcBit` pins the current behaviour and the SS5 uses the same class), parallel port DMA to memory, its P-FIFO prefetch and the memory clear (DMA to the printer is built, `Dma2ParallelPort`), the GX interrupt, the DBRI command queue (BUGS.md), a parity error latched into the MFSR (an access that would check bad parity throws instead).

The NF part of item 1, measured 2026-12-27 on `Sun4mSs5Machine` (`SS5_SunPromToOk_NeverSetsNoFault`): `ss5.bin` runs to ok in about 704 M instructions and never sets NF.

## Goal: SunOS 4.1.4 to a login prompt (set 2026-10-28)

Measured 2026-10-28:

- All 82 tests pass (also after the precise memory-fault trap change in `CPU.SPARC`). OpenBIOS reaches `Welcome to OpenBIOS v1.1 ... 0 >` on ttya at 2B instructions.
- Boot speed: 4.05 M instructions/s (`SS5_BootThroughput_FullStack_RecordsHistory`), not 21 MHz as the investigation section below says.
- **OpenBIOS cannot boot SunOS 4.1.4.** Booting the SS-5 with its own `openbios-sparc32` on `media/Disks/HD0_SunOS-4-1-4.img` loads the boot block (`Loaded 7680 bytes`, entry `0x4000`) and then stops: `Unhandled Exception 0x00000002`, PC `0x00340888`. A SunOS login needs Sun's own OpenBoot PROM.
- Real Sun PROMs come from two public GitHub repos: `itomato/NeXTSPARC` (`ROMs/SPARC/`) and `andarazoroflove/sparc`; their shared files have identical bytes. The SS5 one is `ss5.bin` (256 KB, OBP rev 2.15). It probes the SBus, the ESP, `sd`, `le` and TCX, then stops at `ok`. Its `disk` alias is SCSI target 3, so a disk on target 0 boots with `boot disk0`. Not yet seen to load SunOS: the run ended with no output after `boot disk0`.
- OpenBIOS has an entry of its own ("Sun-4m with OpenBIOS", id `sun4m`) since 2026-12-27; the SPARCstation 5 is `Sun4mSs5Machine` only. It cannot move to that board: its fifth instruction stores to a fw_cfg device through ASI 0x2D, which no Sun has.

Work, in order. Every item is checked against the reference documents before it is built.

1. **SRMMU, what is left.** Access checks, the fault status register and the ASI 0x03 probe now follow SPARC V8 Appendix H (`Chips.Sun` `SrmmuSpecTests`). Still wrong:
   - **NF = 1 still traps.** The spec says a fault on any ASI but 9 only updates FSR/FAR. `IAddressTranslator` has no "fault, but no trap" result, and the CPU side (`CPU.SPARC`) belongs to the Sun-4c session right now.
   - **LDA / STA with ASI 8 to 0xB are not translated.** The default branch of the `Sun4mMachine` AsiRead / AsiWrite dispatcher sends the VA to the bus as a PA. Sun-4c translates these itself in its own dispatcher. The trap half is shared: `SPARCCpu.SignalAccessError` picked the instruction trap for an LDA/STA with ASI 8 or 9, and the Sun-4c session is fixing that in CPU.SPARC (a `Fetching` flag). After that lands, translate ASI 8 to 0xB in the Sun-4m dispatcher.
   - Not modelled: a bus error while walking the tables (FT 4 with EBE), IMPL / VER being read-only, and reset clearing only E and PSO.
   - A segment or region flush (ASI 0x03 write, type 1 or 2) clears only the one TLB slot of its first page.
2. **LANCE DMA and the DMA2 Ethernet channel.** The IOMMU and the ESP DMA error now follow the TI TMS390S10 microSPARC Reference Guide (IOPTE, IOCR, IBAR, Table 4.19, the RANGE check; `Chips.Sun` `Sun4mIommuSpecTests`) and the NCR89C100 DMA2 "Memory Errors" text: a failed translation is an SBus error to the DMA master, which sets D_ERR_PEND, interrupts and stops (`SunESPBoardDmaErrorTests`). Still missing:
   - LANCE `DmaIn` / `DmaOut` are never wired on Sun-4m, and the DMA2 Ethernet channel (E_CSR) is not modelled, so LANCE DMA does not go through the IOMMU.
   - The SS5 has a microSPARC-II. Only the microSPARC-I reference guide was found (the microSPARC-II one is a 6-page data sheet), so the IOMMU is built from microSPARC-I and its match to the SS5 is not verified.
   - The SBus slot configuration registers (0x1010-0x101C) are kept as plain storage; their bypass bit is not modelled. The arbiter enable at 0x1008 is not in Table 4.18.
3. **Disk boot.** No test mounts a disk and runs `boot disk0`. `Chips.Ncr` S1 says the target side is missing, but `Devices.SCSI` already answers INQUIRY / READ CAPACITY / READ(10) and boots SunOS on the Sun-3, so S1 may be out of date. A test will tell.
4. **Power-on start: the real Sun PROMs halt after 76-92 instructions** (measured 2026-10-29, `Sun4mNoFaultBitUseTests.SunProm_DumpFirstSteps`). `ss5.bin` and `lx.bin` both load TLB entries with `sta ... ASI 6`, clear bit 14 (BM) and set EN in one store, and the next instruction fetch faults (FSR `0x66`, FT 1) with traps still off. What the TI TMS390S10 microSPARC Reference Guide says the hardware does instead:
   - Reset sets BM (control register bit 14, 4.0.5.1). Table 4.22: with BM set and the MMU off, an instruction fetch (ASI 8/9) goes to PA[30:28] = 7, PA[27:00] = VA[27:00]; data passes through, PA = VA. So the PROM runs from VA 0. `Reset()` jumps straight to `0xFFD00000` instead (the code calls it a "pragmatic shortcut"), and BM is not modelled.
   - The PROM's ASI 6 stores fill TLB entries that map its own low VA (`VA AND 0x7F000`, for example 0x0000B000) to the PROM (PA 0x7000B000), so it keeps running once the MMU is on. ASI 6 is the TLB diagnostic space: 32 entries, PTE at 8n, tag at 8n + 4 (Table 4.23); tag layout Figure 4.28, match rule Table 4.1 (V + Level = bits 5:3, 111 = match VA[31:12]). `Srmmu` has a 256-slot software cache instead of the 32-entry fully associative TLB, so ASI 6 has nothing to write into.
   - `lx.bin` (microSPARC-I) fits Table 4.23 exactly. `ss5.bin` (microSPARC-II, 64-entry TLB) writes ASI 6 at 0x100-0x108 and 0x300-0x308 too, which microSPARC-I reserves, and a PTE-shaped value at 0x4, where microSPARC-I keeps a tag: its layout is different and no document for it has been found.
   - This is about the general `Sun4mMachine`. The NF measurement for item 1 runs on `Sun4mSs5Machine`, where the PROM reaches ok.
5. **NVRAM.** CHRP checksum (`Chips.Sun` S2) and a default `boot-device` (S3). The real OBP keeps its own NVRAM layout, which differs from the OpenBIOS one; check what `Sun4mNvramLayout` writes when the real PROM boots.
6. **Speed.** Four chips are ticked on every instruction (the SLAVIO timer is not one of them: it runs at 2 MHz and counts emulated nanoseconds). A SunOS boot at 4 M instr/s can take hours.
7. **Framebuffer interrupt.** The cgthree raises no interrupt event, so its SBus level never reaches `SlavioIntCtl`. Find its SBus level and what raises it before adding one.
8. **MMIO register writes read first.** `MmioRegisterAdapter.WriteByte` calls `ReadRegister` to fill the bytes a write keeps, so a write to a register with a read side effect fires that side effect. A write to the SLAVIO timer LIMIT register through the bus therefore also clears L and drops the timer line, which the data sheet does not say a write does.

### Shared chips (agreed with the Sun-4c session, 2026-10-29)

Who uses what, from `new X(` in every `Machines.*/src`. A change to a shared part runs the tests of every machine that uses it, and the other SPARC session is told before the build.

- CPU.SPARC: Sun-4c, Sun-4m.
- Z8530SCC: Sun-2, Sun-3, Sun-4c, Sun-4m, Mac Classic, Mac IIci.
- SunESPBoard, SunCgThree: Sun-4c, Sun-4m.
- SunLance, SunKeyboardKeys: Sun-2, Sun-3, Sun-4m (Sun-4c later; it asks before changing them).
- SunBwTwo: Sun-2, Sun-3, Sun-4c. SunCgSix: Sun-3, Sun-4c. SunCgFour: Sun-3. SunSerialMouse: Sun-3. SunIdpromBlob: Sun-4c.
- Floppy: `Chips.Intel` `FloppyControllerCore` holds the shared 8272A-style command core; Sun-4c builds `Intel82072` on it, the Sun-4m LX builds `Intel82077AA` (agreed with the Sun-4c session, 2026-10-29).
- **Sun-4m only:** Srmmu, Sun4mIommu, Slavio* and their bus adapters, Dma2EthernetChannel, Mostek48T08 wiring, fw_cfg, Sun4mNvramLayout, the Z8530ChannelConsole wiring, Sun4mBootBundle.
- **Sun-4c only:** Sun4cMMU, Sun4cInterruptRegister, Sun4cCounterTimer, Sun4cAuxIO, Sun4cSystemEnable, Sun4cParityRegister, Sun4cBusErrorRegisters.
- BUGS.md: each session writes its own rows; a defect in a shared chip names every machine it affects.

**SS10 / SS20** use their own 36-bit physical map since 2026-11-17 (see Phase 3); the OpenBIOS board keeps the SS5 map.

## Before you start (handoff checklist)

A fresh agent (human or LLM) picking this up should read, in order:

1. `E:\Dev\Repos\Ronny\RetroCore\src\PORT-STATUS.md` — master index.
2. `E:\Dev\Repos\Ronny\RetroCore\CLAUDE.md` + `E:\Dev\Repos\Ronny\RetroCore\Nuget\CLAUDE.md`
   if present — project-wide coding rules (no LINQ, no foreach, no
   Claude attribution in commits, etc.).
3. `E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\sun4c-machine-port-briefing.md`
   — covers the whole Sun-4 family; sun4m sections at the bottom.
4. This file (`TODO.md`) and the sibling `CHANGELOG.md`.
5. The shared chip TODOs that own dependency items:
   - `..\RetroCore.Chips.Ncr\TODO.md` (S1)
   - `..\RetroCore.Chips.Sun\TODO.md` (S2–S4)

Running the boot tracer for this package:

```powershell
cd E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun4m
dotnet test tests --filter Sun4mBootTracerTests
```

The tracer writes a head + tail + register-dump artifact under
`tests/bin/Debug/net9.0/` named `sun4m-*-boot-trace.txt`.

---


> **STATUS (2026-05-18): OpenBIOS boots — banner + SBus probe captured.** Reaches `do_command.isra.0` ESP-SCSI poll spin at 2B instructions, 426 bytes of real ttya output. Next: ESP target completion so disk probe moves past the spin, then OBP `ok` prompt is within reach.

This file lists everything that still needs to be done before
`RetroCore.Machines.Sun4m` can run the OpenBIOS / OBP
banner and then SunOS. The references are the SunOS `sys/sun4m`
headers and the chip data sheets named in each section.

Full path of this file:
`E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun4m\TODO.md`

Pinned status block — also surfaced via `Nuget/MACHINES-STATUS.md`:

```status
package: RetroCore.Machines.Sun4m
phase: 8 / 8  (OBP prompt — serial AND graphics path both verified)
boots: ttya reaches 'Welcome to OpenBIOS v1.1 ... 0 >' prompt at 2B instr. Graphics path: cgthree FCode probe succeeds, banner emits to framebuffer instead of ttya, 100+ non-zero VRAM bytes painted.
tests: 64 in Machines.Sun4m (incl. SS5_OpenBIOSBootsToGraphics) + 34 in Chips.Sun + 4 MK48T08 in Chips.Mostek + 5 ElfReader in Common.
blocker: none for OpenBIOS. SPARCstation LX on the real Sun PROM (Sun4mLxMachine, catalogue id sun4m-lx, Sun keyboard and mouse): banner and ok on the on-board GX, ok on ttya after setenv; boot cdrom runs the SunOS 4.1.4 kernel to the miniroot menu and a single-user shell on ttya (about 650 M instructions). The miniroot installs onto a blank disk and boots from it to a single-user shell. SunOS 4.1.4 installed from the CD boots from disk to a login and a root shell on ttya (LxSunOs_BootsToLoginAndRootShell, explicit); its audio probe finds the on-board codec (MMCODEC: manufacturer id 0, rev 2) through the DBRI concentration highway and the CS4215 model. A cleanly halted copy of the disk is LX_SunOS-4-1-4_clean.img in the data folder, Machines/Sun4m/Media/HardDisks (LxSunOs_HaltsCleanly_AndTheSavedDiskBootsWithoutRepair, explicit; fsck finds it stable). Next: the extended self-test after a Reset stops at the PROC0 User Timer Test.
```

---

## BOOT PUNCH LIST — what's left to load SunOS

Stops at "SunOS kernel banner over ttya"; X11 / network / multiuser
is out of scope here.

Items live in two groups: **machine-specific** (this package only)
and **shared chip work** (lives in `Chips.*` / `Buses.SCSI`, useful
to Sun4c too). The shared section is duplicated verbatim in
`Machines.Sun4c/TODO.md` so either file gives the full picture.

### Sun4m-specific

#### M1. ESP DMA → IOMMU translation
ESP DMA today writes to the flat bus. SunOS enables the IOMMU early;
once enabled, DVMA addresses MUST go through `Sun4mIommu.Translate`
before reaching memory.
- [ ] Route `_espBoard.DmaWrite` / `DmaRead` callbacks through
      `_iommu.Translate(pa, kind)` when enabled.
- [ ] LANCE DMA same hook (won't fire until network boot, but wire
      now to avoid asymmetry).
- [ ] NUnit test: configure IOMMU with a known IOPTE, DMA-read from
      translated VA, assert backing store byte matches.

#### M2. IOMMU register window bus-install
The IOMMU's own register window at `0x10000000` isn't bus-installed
— PROM can only reach IOMMU via the wired ESP/LANCE DMA hook. SunOS
needs supervisor-data access to the IOMMU control register to enable
translation.
- [ ] `IIODevice` wrapper for `Sun4mIommu.ReadRegister` /
      `WriteRegister`, install at canonical OBIO address.
- [ ] NUnit test: `bus.ReadMemory32(IOMMU_BASE+0)` returns the
      control register value.

#### M3. SS5 boot-to-kernel-banner regression test
Stretch goal. Once Shared S1-S3 + M1-M2 land, this test pins the
milestone.
- [ ] `Sun4mSS5KernelBootTests.SS5_BootsSunOS4_1_4_KernelBanner` —
      mount the 2GB image, run 5B-10B instructions, assert ttya
      buffer contains the substring `SunOS Release 4.1.4`.
- [ ] PORT-STATUS.md status block bumped to "boots: SunOS kernel
      banner".

### Shared chip work — dependencies (owned by chip packages)

Shared work lives in the owner chip's TODO.md so there's exactly one
home per item. Sun4m's SunOS boot blocks on these:

- **S1** (ESP target completion) — owner
  [`Chips.Ncr/TODO.md`](../RetroCore.Chips.Ncr/TODO.md).
  Blocks Sun4m NOW (OBP `load` returns no data).
- **S2** (NVRAM CHRP partition checksum) — owner
  [`Chips.Sun/TODO.md`](../RetroCore.Chips.Sun/TODO.md).
  Blocks SunOS reading our seeded boot vars; OBP `zapping pram` is
  cosmetic.
- **S3** (NVRAM default `boot-device` entry) — owner
  [`Chips.Sun/TODO.md`](../RetroCore.Chips.Sun/TODO.md).
  Without it OBP picks its own boot target.
- **S4** (Bt458 CMAP fast-path cache) — owner
  [`Chips.Sun/TODO.md`](../RetroCore.Chips.Sun/TODO.md).
  Not boot-blocking; addresses the 2 fps interactive observation.

### Out of scope for "SunOS boots"
- TCX framebuffer (cgthree is enough for the console).
- SS10 / SS20 second CPU.
- CS4231 audio.
- i82077 floppy.
- 1152×900 reachability (see open-investigation section below).
- 2 fps interactive perf (see open-investigation section below).

## Chip-decoration audit (per `retrocore-chip-cli-decoration` skill)

Decorated with `[Chip]` so `chip.list` / `chip.info` light up:

- `Sun4mFwCfgBusAdapter` — fw_cfg
- `SlavioIntCtlCpuBusAdapter` + `SlavioIntCtlMasterBusAdapter` — SLAVIO IntCtl (per-CPU + master)
- `SlavioTimerBusAdapter` — SLAVIO Timer
- `SlavioMiscSysCtrlBusAdapter` — SLAVIO SysCtrl
- `Sun4mIommuBusAdapter` — Sun-4m IOMMU

`SunCgThree` enhanced per the display-chip section: `SupportedVideoModes`,
`CrystalHz`, composed `FrameRateTracker` for live FPS measurement.

Still un-decorated (followup):

- `SlavioMiscBusAdapter` — single class covers 7 sub-windows (APC,
  AUX1, AUX2, CFG, DIAG, MDM, LED) via ctor-injected accessors.
  `[Chip]` is class-level so all 7 instances would share one Name;
  needs split into per-sub-window classes before decoration is
  meaningful.
- `[ChipRegisterMap]` + register / bit-decode enums on all of the
  above — Sun-4m chips reach their registers through
  `MmioRegisterAdapter`'s 32-bit register surface; adding register-
  name access to `chip.read` needs design thought about offset
  semantics.

Related docs:
- `Nuget/MACHINES-STATUS.md` — root index for every machine package.
- `src/Machines/Sun/RetroCore.Machines.Sun4c/TODO.md` — sibling sun4c plan.
- `src/docs/architecture/sun4c-machine-port-briefing.md` — the original
  Sun-4 briefing (declared sun4m out of scope; this package reverses
  that decision and uses the briefing's chip-port style anyway).

---

## Open investigation — interactive FPS (~2 fps after OBP banner)

Observed 2026-05-18: after boot reaches the `0 >` prompt, the SDL2
demo runs at roughly 2 fps. The perf test reports 21 MHz emulated
throughput, so the cap isn't pure CPU emulation. Suspects:

1. **Per-frame `mb.Run(N)` blocks the render thread.** At Sun-4m's
   85 MHz nominal, the demo's per-frame budget is N = 85M/60 ≈ 1.4 M
   instructions, capped at 2 M. With 21 MHz throughput that's ~67 ms
   per frame ⇒ ~15 fps best case. The user observes 2, so something
   else is adding ~430 ms per frame.

2. **`GetDisplayBuffer` does a full per-pixel CMAP-lookup every
   frame** (1024×768 = 786 K iterations of byte-read + 3 array
   lookups + bitwise compose). On a modern CPU ~20-50 ns each =
   ~20-40 ms per frame. Not the dominant factor but real.

3. **Scheduler ticks 4+ chips per CPU instruction** (SCC, SCC,
   ESP, LANCE all at `cpuHz`). At 21 MHz emulated, scheduler is
   doing 21 M × 4 = 84 M chip Tick() calls/sec. SCC's `Tick`
   reads `CurrentIRQStatus`, branches, sometimes touches the FIFO
   — ~30 ns per call. So ~30 ms/sec just for SCC overhead per
   chip, × 4 chips = 120 ms/sec of pure tick-overhead. Subtract
   from per-frame budget and the math closes.

To fix when picking this up:
- Lower per-chip tick rate to each chip's nominal silicon clock
  (SCC ≈ 5 MHz internal divider, ESP ≈ 10 MHz, LANCE ≈ 10 MHz)
  — saves ~17× per-tick chip calls vs ticking at 85 MHz CPU clock.
  Earlier attempt broke boot at the FW_CFG resolution misconfig;
  retry now that we boot cleanly.
- Move CPU loop to a worker thread so render thread stays at 60 fps
  even when CPU is busy. Big change, requires careful state-sharing.
- Cache RGB CMAP lookup in `GetDisplayBuffer` — precompute a `uint
  argbCmap[256]` on CMAP write, use plain indexed lookup in render.
  Cuts ~3 array reads + compose per pixel down to 1 lookup.

Diagnostic: `display.status` shows `Display.FrameCount` — divide by
elapsed time to get real chip FPS rather than perception.

## Open investigation — cgthree 1152x900 reachability

Real Sun cgthree silicon is **1152×900 @ 66 Hz 8-bit indexed**. The
cgthree FCode accepts both `1024×768` AND `1152×900`, so the native
resolution IS reachable, we just haven't traced the path. Today we
force `fw_cfg = 1024×768` because feeding 1152×900 makes OpenBIOS's
`video_fill_rect` walk past the cgthree FCode's mapped VRAM window
(0xC0000) into unmapped VAs → data-access exception → halt at PC
`0xFFD0C5B8` / FAV `0xFFEC4000`. Sub-agent traced
`openbios/drivers/cgthree.fs:82` showing `/cg3-off-fb` hard-codes
`0xC0000`; some dynamic-extension path hasn't been
found yet (cgthree FCode dynamic claim? a separate `map-in-sbus`
call after FCode finishes?).

What to investigate when picking this up:

1. **Diff our cgthree FCode ROM against the upstream openbios build for sun4m.** Maybe the
   version we copied is older than current; newer FCode may have the
   dynamic extension.
2. **Trace what the stock openbios-sparc32 binary does at 1152×900** —
   run it with a 1152x900x8 framebuffer, attach a serial log,
   compare the printk sequence around `setup_video` to ours.
3. **Look for `dynamic-claim` / `realloc` / `extend-mapping` in
   cgthree.fs / sbus.fs / iommu.c** — maybe the 0xC0000 constant is
   a STARTING window the OS grows when `setup_video` overrides dims.
4. **Check whether OpenBIOS reads `openbios-video-pixfreq` or another
   property** that gets a different VRAM-size hint.

When this lands, bump `Sun4mFwCfg.GraphicWidth/Height` and
`[Machine].ScreenWidth/Height` and `SunCgThree.SCREEN_W/H` together.
Diagnostic test `Sun4mDisplayDiagnosticTests` will catch a regression
because it asserts `fwW * fwH * (fwD/8) <= 0xC0000` (relax that bound
when the higher dim works).

## Phase 1 — Scaffold (DONE)

What landed:

- `Sun4mMachine` single `[Machine]` class covering SS5 / SS4 / SS10 / SS20 / LX / Classic via constructor configId.
- `Sun4mMachineConfig` table with CPU clock, RAM size, IDPROM byte, default framebuffer, max CPU count per variant.
- Bus composed via canonical `MachineBuilder` — RAM at 0x00000000, PROM placeholder (0xFF fill) at 0xFFD00000, Z8530 SCCs at 0x71000000 / 0x71100000, NCR 53C90 ESP at 0x78800000 (DMA at 0x78400000), AMD Am7990 LANCE at 0x78C00000, cgthree at 0x50000000 as TCX placeholder.
- IOMMU / SLAVIO regions stubbed as flat-RAM regions so the address map is reserved.
- IDPROM seeded from `SunIdpromBlob.Format(IdpromMachineType)` into the first 32 bytes of the Mostek48T02 placeholder NVRAM.
- 33 tests cover variant config round-trip, Sun-4c rejection, IDPROM uniqueness, multi-CPU flag, six-variant construction smoke.

---

## Phase 2 — SRMMU (SPARC Reference MMU v8) (DONE — chip ported + wired into Sun4mMachine)

Status:
- `Srmmu` chip in `Chips.Sun/src/Srmmu.cs` — 3-level walk, accessed/modified bit updates, mmuregs[0..4] surface. 6 unit tests.
- Wired into `Sun4mMachine` (commit pending after this section): `_srmmu` field, callbacks to bus's `ReadMemory32` / `WriteMemory32`, `cpu.State.Translator = _srmmu`, `cpu.State.PhysicalBus = bus`, and the SPARC ASI dispatcher `cpu.State.AsiRead / AsiWrite` routes ASI 0x04 to `_srmmu.ReadControlRegister / WriteControlRegister`, ASI 0x03 to the flat bus, ASI 0x0C..0x0F to `_srmmu.Flush`. 5 wiring tests confirm the dispatcher round-trips an ASI 0x04 write into `ControlRegister`, the per-offset register selection works, reads surface the current value, and `Reset()` clears the control registers.

Open Phase-2 polish (low priority, can land later):
- Full SRMMU access-permission table check (Reference MMU specification, access permissions table). Currently every walk grants access; the OS will see translation but no protection faults.
- Software TLB. Every translation walks the in-memory table; a 256-entry direct-mapped TLB gives 10×+ speedup once a real PROM benchmark exists.



3-level page-table walk for SPARC v8. Without this, PROM execution stops the moment it tries to enable address translation.

**Reference:** the SPARC Reference MMU specification (the three-level table walk and the MMU state registers).

**Implementation steps:**

1. Add `Srmmu` class to `Chips.Sun` (new file, sibling to `Sun4cMMU.cs`). Implements `IAddressTranslator` like `Sun4cMMU` does.
2. State: context table base register, current context number, TLB (256-entry direct-mapped struct of arrays, `Unsafe.Add` indexing).
3. Walk: context table → L1 page table → L2 page table → L3 PTE. PTE-pointer entries traversed up to 3 levels; PTE leaves can appear at any level (region / segment / page).
4. ASI 0x04 reads / writes go to the MMU control registers (control reg, context table reg, context number reg, sync fault status, sync fault address, async fault status, async fault address).
5. ASI 0x03 reads bypass translation (used by PROM for boot-mode physical access — same role as sun4c's flush ASIs but inverted).
6. Mirror the sun4c plug-in pattern: `cpu.State.Translator` toggled on / off, `PhysicalBus` set always.
7. Tests: golden vectors from the Reference MMU specification walks; per-level PTE / pointer fault matrix.

Acceptance: SS5 PROM passes its MMU enable point without bus errors.

## Phase 3 — Sun4mIommu (DONE — chip + ESP DMA rewire)

Status:
- `Sun4mIommu` in `Chips.Sun/src/Sun4mIommu.cs`. Single-level IOPTE walk, ESP / LANCE DMA path. 7 unit tests covering enabled / disabled, valid / invalid / read-only IOPTEs, RNGE field, register read-back, base register mask.
- Wired into `Sun4mMachine`: `_iommu` field allocated, `PhysicalReadUInt32` callback to bus, ESP DMA callbacks (`DmaRead` / `DmaWrite`) now consult `_iommu.Translate` first. Reset clears the IOMMU registers along with the SRMMU.
- IOMMU starts disabled by default → DVMA addresses pass through to the flat bus unchanged. OS enables it later by writing the CTRL register's bit 0.

Open Phase-3 polish:
- Bus-mapped IOMMU register window at `0x10000000`. Today PROM can't reach the IOMMU via a normal supervisor-data load (only the wired ESP DMA path uses it). Add an `IIODevice` wrapper that forwards reads/writes to `_iommu.ReadRegister` / `WriteRegister` and install it at the canonical address.
- LANCE Ethernet DMA — once `SunLance` exposes DMA callbacks similar to `SunESPBoard`, route them through the IOMMU the same way.
- A bad DVMA address does not touch the IOMMU AFSR: the microSPARC reference guide says the AFSR is "used only for PIO operations". The error goes back to the DMA master as an SBus error acknowledge (ESP: D_ERR_PEND, see item 2 at the top). A PIO fault setting the AFSR is not modelled.

## Phase 4 — SLAVIO chipset

Three chips behind a single LSI L64804 package: interrupt controller, timer block, misc / aux register block. Without these, no interrupts reach the CPU and the PROM cannot complete POST.

**References:**
- NCR89C105 SLAVIO manual, interrupt controller chapter — 32 IRQ sources, master register + per-CPU mask
- NCR89C105 SLAVIO manual, timer chapter — 1 system counter + N per-CPU counters
- NCR89C105 SLAVIO manual, misc chapter — front-panel LED, sysctrl, modem control, reset

**Implementation steps (per chip):**

1. **`SlavioIntCtl`** (DONE — chip + wiring):
   - `Chips.Sun/src/SlavioIntCtl.cs` with master pending register + master disabled register + target-CPU register + per-CPU intreg cache
   - 32-entry interrupt-bit to IPL table
   - `SetIrq(int irq, bool asserted)` and `SetTimerIrq(bool asserted)` source-side APIs
   - `OnIplChanged` event subscribed by `Sun4mMachine` to drive `SPARCCpu.RaiseInterrupt` / `ClearInterrupt`
   - Master register / per-CPU register reads + writes through `ReadMasterRegister` / `WriteMasterRegister` / `ReadCpuRegister` / `WriteCpuRegister` (machine-level dispatcher will eventually install them at 0x71E00000 / 0x71E10000)
   - 8 chip-level + 4 wiring tests
   - Bug fixed during wiring: Reset now fires `OnIplChanged(0)` on the prior-IRQ → idle edge so the SPARC CPU's pending IPL drops with the machine.
2. **`SlavioTimer`** (DONE — chip + wiring):
   - `Chips.Sun/src/SlavioTimer.cs`, simplified to 2 channels (system counter + CPU0 counter) — multi-CPU expansion is a clean extension when SS10/SS20 multi-CPU lands.
   - 500 ns period; `Tick(int nanoseconds)` driven from the host scheduler.
   - LIMIT / COUNTER / COUNTER_NORST / STATUS register layout, with the "LIMIT read lowers IRQ" semantics.
   - CPU0 channel's `OnCpuTimerIrq` wired in `Sun4mMachine` to `_intCtl.SetTimerIrq` (per-CPU intreg bit 14, IPL 14).
   - 6 chip tests + 3 wiring tests covering reset, free-run, limit-reached fires IRQ, LIMIT-read clears IRQ, full machine chain Timer→IntCtl→SPARCCpu.
3. **`SlavioMisc`** (DONE — chip + wiring):
   - `Chips.Sun/src/SlavioMisc.cs` covering all eight register windows (APC, AUX1, AUX2, CFG, DIAG, MDM, LED, SYSCTRL) as plain register state.
   - Power-fail IRQ gated by CFG.PWRINTEN, ack via AUX2.PWRINTCLR — wired to `_intCtl.SetIrq(30, ...)` → IPL 15 NMI.
   - SYSCTRL.RESETSTAT clear-on-read semantics.
   - 7 chip tests + 3 wiring tests.

Acceptance: a counter IRQ wakes PROM from its idle loop; PROM reaches its self-test ack point. (Cannot validate until Phase 6 PROM bring-up.)

**~~Next blocker out of Phase 4:~~ DONE** — every SLAVIO + IOMMU register window is bus-installed at its canonical OBIO address through the `Chips.Sun.Sun4mBus.*` adapter family. PROM-style `bus.ReadMemory32(0x71E10008)` etc. land on the chip's register accessors via the buffered `MmioRegisterAdapter` (which fires clear-on-read side-effects exactly once per 32-bit access). 6 bus-install tests in `Sun4mBusInstallTests.cs` pin the full chain end-to-end: bus → adapter → chip → IRQ → SPARC PendingIPL.

## Phase 5 — MK48T08 NVRAM (DONE), SunTcx framebuffer (DEFERRED)

### Phase 5a — MK48T08 (DONE)

`Chips.Mostek/src/Mostek48T08.cs` — thin subclass of `Mostek48T02` with `nvramSize=8192`. Clock window at the very top (0x1FF8..0x1FFF). Sun-4m machine swapped from the `Mostek48T02(2048)` placeholder to `Mostek48T08(0x71200000)`. 4 chip tests pin the size, name, and extended-region NVRAM round-trip; existing 51 Sun-4m + IDPROM-seeding tests all stay green.

### Phase 5b — SunTcx framebuffer (DEFERRED)

**Why deferred:** the existing `SunCgThree` placeholder install at 0x50000000 already satisfies the boot-critical path — PROM probes for *some* framebuffer at the SBus slot 1 base; cgthree's S4-register IDs (`0x01` at offset 0) are enough for PROM's "is a display present" check. Full TCX is a ~600-line port (`hw/display/tcx.c`) covering 8/24-bit color planes, Bt458 RAMDAC, hardware cursor, and blit acceleration — none of which is exercised until we have a host renderer reading TCX's specific planes.

**When to do it:** wire up after Phase 6 boots a real PROM and we add the host-side display backend (SDL / Avalonia). At that point TCX vs cgthree is a visible quality difference; today it's invisible.

**Implementation steps when picked up:**

1. New `SunTcx` class in `Chips.Sun`. 8-bit color (1024×768 default) plus optional 24-bit mode + accelerated blit (8+24).
2. Register window at 0x50000000, VRAM at 0x50800000, separate control banks (THC/DHC/TEC/DAC).
3. Bt458-style RAMDAC (CLUT — could share code with `SunCgFour` / `SunCgSix` if a common helper is worthwhile).
4. Replace the cgthree placeholder install in `Sun4mMachine.BuildBundle`.
5. Reference: the TCX register description (the boot-critical surface is small — register window + DAC + 8-bit VRAM).

Acceptance: PROM reaches its OpenBoot banner on the actual TCX framebuffer, OS shows a console.

## Phase 6 — Boot bring-up (LOADER DONE, BOOT TESTS PENDING)

PROM + OS bring-up. No new chips, just wiring + debugging.

1. **Real PROM image loader. DONE.** `Sun4mMachine.FromRomDirectory(configId, romsRoot, out loadedPath)` factory mirrors the Sun-4c shape, delegates to `MachineBase.TryLoadFirmwareByFilename(typeof(Sun4mMachine), ...)`. Per-variant `PromFileNames` chain populated (`ss5.bin` / `ss10.bin` / `ss20.bin` / `lx.bin` / `classic.bin`, with `openbios-sparc32` as the fallback of the SS5). Byte ctor overload accepts a pre-loaded image. 5 loader tests cover the byte ctor lands PROM at `0xFFD00000`, short images leave the tail at `0xFF`, missing dirs return false, the no-files-present path constructs with the placeholder, and a bundled image in `ROMs/ss5.bin` round-trips through to the bus.
2. **Boot-progress tests** modelled on `Sun4cSS1PlusBootTests.cs`: first instruction → POST string via SCC → OpenBIOS banner per variant. **PARTIAL** — `Sun4mBootTracerTests.cs` lives, picks up the real `openbios-sparc32` from `%MyDocuments%/RetroCore/Machines/Sun4m/ROMs/`, runs the CPU for 1 M instructions. Currently retires only 4 instructions before halting because **OpenBIOS is an ELF binary** and we load it as raw bytes — the CPU executes the ELF header (`7F 45 4C 46 ...`) as SPARC opcodes, hits garbage, halts. Next step: **ELF loader** (Phase 6 follow-up below).

3. **ELF loader for PROM images. DONE.** `RetroCore.Common.Format.ElfReader` handles the ELF subset we need: ELFCLASS32 only, LE+BE both decoded, `PT_LOAD` segments returned as `(paddr, vaddr, bytes, memsz)` tuples. Sun-4m `BuildBundle` auto-detects ELF magic via `ElfReader.IsElf` and walks segments into `_promData` at their `paddr - 0xFFD00000` offsets; non-ELF bytes still take the raw-copy path. 5 tests cover synthetic ELF, magic detection, format errors, ELF64 rejection.

**Net effect on OpenBIOS:** SS5 boot tracer now retires 1,000,000 instructions (was 4), PC advances `0xFFD00000 → 0xFFD06540` (~26 KB into PROM real code), halted=False. PROM hasn't tripped on a missing chip or unmapped access yet within the 1M-instruction window.
3. **DocFX + perf gates** following the cross-package pattern.
4. **Multi-CPU (SS10 / SS20).** Initial bring-up uses `MaxCpus = 1` — the second CPU stays parked. Promote later; not required for OBP banner.

Acceptance for the package as a whole: every variant reaches its OpenBIOS / OBP banner over the SCC console. SunOS kernel banner is a stretch goal.

## Phase 7 — DocFX, perf gates, retirement

Same template as the sun4c package. Add when boot-progress tests are stable.

---

## Notes

- **Why sun4m before sun4c finishes?** Because the sun4m chips are documented and the chip-port work is mostly transcription. Sun-4c keeps fighting because its MMU has subtle quirks (segmap PMEG ↔ pagemap PTE indirection). If sun4c stalls, sun4m can keep moving.
- **Multi-CPU.** SS10 / SS20 list `MaxCpus = 4` in the config but the scaffold runs 1 CPU. Adding the second CPU is mostly `SPARCCpu` instances + per-CPU SlavioIntCtl masks; deferred until Phase 7.
- **Audio.** `CS4231` codec is sun4m's audio chip. Skipped until the OS is multiuser.
- **Floppy.** `i82077` controller. Skipped unless OpenBIOS refuses to proceed past device probe without it.
