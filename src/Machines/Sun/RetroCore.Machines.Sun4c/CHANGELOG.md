# Changelog

All notable changes to `RetroCore.Machines.Sun4c`.

## [Unreleased]

### Added
- The chip tools show every register of the board's chips with its name, its whole width and its bits.

### Changed
- A screen card in every free SBus slot: the settings `slot1`, `slot2` and `slot3` take `empty`, `cgthree` or
  `turbogx+`. Every card is a screen of its own with its own tab. The option `display` is gone; a saved setup that has
  it starts with the standard card, and the log says that the line is left out.

### Fixed
- SPARCstation 2 and IPX: a debugger write to a word whose parity follows 33-bit SIMM mode gave an exception. It now
  stores the byte and leaves the parity alone.
- A data breakpoint on a physical address (`phys:`) also stops at a load or store the cache answers.
- A debugger write reaches the line the cache holds. Before, the program went on with the old data or instruction
  until the line left the cache.

### Added
- The machine's own help: first start, disks, installation of SunOS, network and problems (`machine.help`, or ? in the window).
- Configure, Ports, `net`: a TAP card with its name (`tap`) and a TCP link with its computer and port (`tcp`). A card
  that does not exist is said in a red line, with the commands that make it; the machine starts without a network.
- The GX of the IPX draws lines, triangles and quadrilaterals, has its cursor and its vertical blanking interrupt
  (level 7). SunView on it: not tried.
- The middle mouse button arrives, and the machine sees at what speed the mouse sends.
- A new empty disk made in the program: "New disk..." in the Disks window, or `machine.newdisk scsi0`, on targets
  0 to 5. It is a SUN2.1G, a drive the `format` of SunOS 4.1.4 knows by that name.
- `INSTALL-SUNOS.md`, one folder up: from the ROM files to the first login, for the Sun-4c and the Sun-4m.
- A CD-ROM on the SCSI bus: mount an `.iso` on target 6, where the PROM's `boot cdrom` looks for it. The
  drive reads 512-byte blocks, as the drives Sun sold did.
- The IPC has its network chip, the LANCE at slot 0 + 0xC00000 on level 5. Before, its PROM stopped
  with "Level 15 Interrupt" when it started from the network; now it asks for its address until L1-A.
- The SS1, SS1+ and SS2 draw their banner on their own cgthree card, with its PROM
  `sunw,501-1415.bin` in the ROMs folder. The card is built from Sun's data sheet.
- The IPC has the bwtwo of its board, at SBus slot 3, and draws its banner on it. Before, its PROM
  stopped with "Data Access Exception" as nothing answered there. Slot 1 now starts empty.
- `mmu.status`, `mmu.map`, `mmu.translate` and the debugger's "MMU" group show the context, the error
  registers and the pages the current context maps, on every model. Looking changes nothing.

### Fixed
- `reset` at the ok prompt starts the machine again, and so does a trap while traps are off (the watchdog
  reset). Before, the machine stood still.
- SunOS finds its disks: the SCSI DMA uses its byte counter only when told to. SunOS never tells it to, and
  the DMA stopped.
- The SPARCstation 2 and the IPX have their sound chip, which their PROMs name. Before, the full SunOS
  kernel stopped with "Asynchronous memory error" when it looked for it.
- SunOS finds the floppy controller: it answers over its whole page, not on two addresses only.
- A store that the MMU refuses, and a disk or network transfer into memory that the cache also holds, no
  longer stop the machine. The cache does not see such a transfer; SunOS clears it by itself.
- Every model remembers its settings: the NVRAM is kept in a file for each model, so `setenv` lasts over a
  power off, as on a real machine. The file is written about a second after a change, while
  the machine runs, so a crash of the program does not lose it.
- **The IPC passes the self-tests of its PROM.** It said "The SCSI bus is hung": its reads of the boot PROM
  cost no time, so the PROM stopped waiting for a missing disk before the SCSI chip had reported it. The
  bus clock, 25 MHz, is in the device tree of that PROM. The sound chip is fitted at 0xF7201000, where the
  same tree has it.
- The IPC and the SLC run at the clocks per instruction of the L64801, like the SS1, not at one clock for
  every instruction. Which integer unit Sun fitted is not documented; the two candidates have the same
  table.
- The vertical sync bit of the cgsix comes and goes with the machine's time, on the IPX and on a card in
  slot 1. Before, the bit read back as it was
  written, so a program that waited for the sync waited for ever.
- **`CpuClockHz` is the clock of the model that was built** (2026-12-27). `new Sun4cMachine("ss1")` said
  40 MHz, the clock of the SS2.
- **Keys typed faster than the machine reads them are no longer lost** (2026-12-27). The keyboard waits
  for room in the serial chip and sends its bytes in order. Before, the bytes after the first 17 were
  lost: "banner" and Return typed in one go lost the Return.
- **The SS2 and IPX pass the cache tests of their PROM.** Their cache chip is not the one of the SS1:
  a store double can hit, a store to a page that is not cacheable leaves the line alone, and ASI 5, 6,
  7 and 0xF flush 4 KB of lines at once. A tag can be read after its line was dropped.
- **The SS2 and IPX pass the floating-point tests of their PROM**, and with them all its power-on tests.
  Their FPU is the Cypress CY7C602 with its exceptions; before, exceptions were not modelled.
- **The SS2 and IPX have their network chip.** Their PROMs start from it, and stopped with "Level 15
  Interrupt" because nothing answered at its address.
- **The IPX has 8 memory contexts**, as its PROM declares and tests, not 16.
- **The machine ran far too much in one host frame, and too slowly.** Two causes:
  - The clocks the CPU waits on the EPROM went to the scheduler but not into the CPU's cycle count.
    An SS2 instruction from the EPROM with the cache off takes 57 clocks and was counted as 1. A
    host sizes a frame by that count, so one frame held 57 times too much work, about 5 seconds
    of real time in a debug build on a busy computer. Nothing could reach the machine meanwhile.
  - The counter/timers were called on every CPU clock, about 57 times for such an instruction, to
    count microseconds. They now sleep until a counter reaches its limit or its top. The PROM's
    start-up runs about 10 times faster in a debug build.
  - Later: the EPROM is the first device the bus asks in OBIO space. Behind six others it cost about 50
    questions for each instruction fetched from it.
- `EverySun4cModel_StartsThroughTheHost_WithItsProm_AndRuns` (desktop tests) was red because of the
  first ("sun4c ran no instructions": the test could not look at the count between two frames).

### Changed
- **Hard-disk images live in `Media/HardDisks`** (2026-11-03), no longer in `Media/Disks`: every machine
  keeps hard disks and floppies in folders of their own, and a mount from the wrong one is refused.

### Added
- **SCSI drive models** — the ESP storage slot is now the shared `Devices.SCSI.ScsiStorageSlot`:
  each target is a hard disk of a chosen preset, Sun3Disk by default (its capacity follows the
  image, as before).

- Initial Sun-4c machine package.
- `Sun4cMachine` — single sealed `[Machine]`-decorated class covering all
  seven sun4c silicon variants (SS1, SS1+, SS2, IPC, IPX, ELC, SLC) via
  constructor `configId`. Default = SS2.
- `Sun4cMachineConfig` + `Sun4cMachineVariant` — variant table lifted from
  `Emulated.Machines/Sun/Sun4/Sun4MachineConfig.cs`, scoped down to
  sun4c only and extended with the `PmegCount` /
  `ContextCount` / `IsSparcV8` / `HasScsi` / `PromSize` fields. Sun-4m
  configIds (`ss5`, `ss4`, `ss10`, `ss20`, `lx`, `4/30`, `classic`,
  `scls`) explicitly rejected at parse time.
- `Sun4cMachinePerfTests` — 1 M-instruction tight NOP-loop perf gate.
  First measurement on this developer host: **91.7 M instr/sec**
  (10.9 ns/instr). Hard floor: `> 1,000,000 instr/sec`.

### The cache works (2026-10-30)

- `Sun4cCacheArrays` (Chips.Sun) is now the cache, not just its RAMs: hits by the S4-Cache
  rules (tag id = VA29:16, VA31:29 equal, S bit or context match, W for a write, never a store
  double), line fills of 16 or 32 bytes with the tag taking CID, W and S, write-through updates,
  and a write miss invalidating the line (Programmer's Model 7.3 and 7.4, S4-Cache). Byte and
  halfword control-space data access goes through the byte write enables. Lines and bytes never
  written since reset are unknown and throw when used.
- `Sun4cMachine` is the CPU's memory path (new `ISparcMemoryPath` in CPU.SPARC): with EN_CACHE
  set a read looks up the cache before the MMU, a miss on a cacheable page fills the line, and a
  parity error during a fill traps with SEVAR the CPU's address while the line still loads. A
  boot-state EPROM fetch is a control-space cycle (S4-MMU CTL code 7) and leaves the cache alone.
- `Sun4cMachineConfig.CacheLineBytes`: 32 on the SS2 and IPX (their PROMs' vac-linesize), 16 on
  the SS1, SS1+ and IPC, unknown (throws) on the ELC and SLC. `Sun4cMMU.LastPte` gives the fill
  the page's W, S and NC bits.
- EPROM byte cycles are counted with the cache on too.
- The SS2 POST passes its cache tag, fill and parity-fill tests and now fails at "Incorrect
  Cache Data Compare".
- Tests changed in `Sun4cCacheArraysTests`: three tests for the old "reads throw while the cache
  is on" rule now assert that the arrays keep their contents (`Read_WhileTheCacheIsOn_ReturnsWhatWasStored`,
  `SwitchingTheCacheOnAndOff_KeepsTheArrays`, `StoreWhileOn_IsReadBackAfterSwitchingOff`);
  `SubWordAccess_Throws` became `SubWordTagAccess_Throws`, since byte data stores are now
  modelled. 19 new tests for fills, hits, writes, byte lanes and `MayHold`.

### SS2 instruction timing from the CY7C601 sheet (2026-10-30)

- The SS2 now runs `SparcTimingModel.CY7C601` (CPU.SPARC, from the Cypress SPARC RISC User's
  Guide, Table 2-17 and chapter 3) instead of one cycle per instruction. Unlike the L64801 an
  untaken branch costs 1 and an FPop 1 to launch. Which register of a load double interlocks is
  not in the guide; rd + 1 is charged, as on the L64801.

### SS1+ boot gate runs (2026-10-29)

- `SS1Plus_Boot_ReachesPostMainInit` is no longer `[Ignore]`d. The address is `0xFFE819A8`, file
  offset `0x019A8` of the SS1+ PROM, decoded from the file: the cold path calls it once, at
  `0xFFE90AC4`, before any MMU write. The test also passed the wrong folder to
  `FromRomDirectory`, so the PROM never loaded; it now passes the folder above `ROMChips`. Proved
  it can fail: aimed at `0xFFE819A4`, an address that is never run, it goes red.

### SS2 and IPX POST: error, parity, cache tag and TOD fixes (2026-10-29)

Each fix was found by decoding the next SS2 OpenBoot 2.9 POST failure in the PROM.

- Async Data #1 and #2 (control space 0x60000010 and 0x60000014) on the SS2 and IPX
  (`Sun4cMachineConfig.HasAsyncErrorDataRegisters`; SunOS 4.1.4 sun4c buserr.h): a buffered store
  that times out records its data there, and ASER records the access size in ASE_SIZ (bits 9:8,
  Cypress CY7C601 Table 5-2). Fixes "FAILURE: AEDReg1 (60000010) Bit Failure" and the async
  timeout test's ASER 0x120.
- SER no longer records an asynchronous timeout on the SS2 and IPX. The SS1 Programmer's Model
  errata lists it as an SS1 cache chip bug ("won't be fixed"); the SS2 PROM wants SER 0.
- Cache tags hold CID3 with 16 contexts (`Sun4cCacheArrays(contexts)`): "only CID2:0 are
  present" is the 8-context case; the SS2 tag test wants 0x03F8FFFC back.
- MER, the second fullword at 0xF4000004, on the SS2 and IPX
  (`Sun4cMachineConfig.HasMemoryErrorRegister`): bits 1:0, read/write, from the PROM's
  "Parity/Memory Control Registers Bit Test". It was a bus timeout.
- Main RAM parity (`Sun4cParityMemory`): a store with T set writes inverse parity, a read with N
  set traps (data or instruction access exception) with SER MEMERR, SEVAR the VA, and E, M and
  the lane in PAR; MER bit 0 gives one parity bit per word (lanes 0x0F). Main RAM goes through
  this path only while it is needed, so normal running is not slowed. The lane order (bit 0 =
  byte 0) is measured from the PROM and matches SunOS sun4c memerr.h. Cases no source covers
  throw. New tests `Sun4cParityTests`, each proved red with the path disabled.
- MK48T02: READ or WRITE halts the time register updates, and the registers take the current
  time when a halt starts (ST M48T02 datasheet). Fixes "TOD Oscillator NOT Running" and
  "TOD (f20007f9) Bit Failure".
- POST now stops at the cache test (PROM 0xFFE8B8F8), which needs cache line fills; not
  modelled, it throws, and `OpenBoot29_Ss2_PassesTheLevel14InterruptTest` is red. That test now prints its log and the console when the machine throws.

### EPROM byte cycles cost bus time (2026-10-29)

- `Sun4cEprom` replaces the read-only memory region at 0xF6000000. It counts every byte the CPU
  reads from it: the EPROM is an 8-bit port on the I/O data bus, and the S4 chip set packs a
  word read into four BYTE cycles (S4 Chip Set, S4-Buffer "Byte Packing"; SS2 Field Service
  Manual 800-5166-10, "Eight Bit Devices").
- With the cache off ("all IU reads will miss"), each byte cycle holds the CPU for seven bus
  clocks (S4-MMU EPROM read diagram, PDF page 240), turned into CPU clocks by the new
  `Sun4cMachineConfig.SbusClockHz`: 20 MHz SS1, 25 MHz SS1+ (inferred), 20 MHz SS2 and IPX
  (Microprocessor Report 7(9) Figure 1). IPC, ELC and SLC have no documented bus clock and add
  nothing. With the cache on nothing is added (cache not modelled).
- This fixed the SS2 POST "FAILURE: INTR (f3000000) Interrupt Level 14 Failure". The test runs
  its wait loop from the EPROM with the cache off and needs it to last 262 ms; at one clock per
  instruction it lasted 9.8 ms. New test `OpenBoot29_Ss2_PassesTheLevel14InterruptTest`
  (`[Explicit]`): red before, green after (interrupt after 30,661 of 65,536 loops).

### SPARC core: interrupts are levels, and a trap on an annulled slot (2026-10-29)

Two fixes in the shared `CPU.SPARC` core, found by booting the SS2 and IPX:

- An interrupt request is a level. `SPARCCpu` used to forget the request when it took the trap,
  so a level the interrupt register still drove was lost whenever its computed level did not
  change afterwards (S4 Chip Set CS p235: Sun-4c interrupts are level sensitive). Measured on the
  IPX: interrupt register IPL 14 with the counter line high, the CPU's pending level 0, no trap in
  20 million instructions, and the OpenBoot 2.9 console waiting for a timer tick for ever.
- A trap taken on an annulled delay slot now saves %l1 = nPC and %l2 = nPC + 4 (SPARC V8 manual,
  Appendix C.8, `execute_trap`); it saved PC and nPC, so the handler's RETT ran the annulled
  instruction. The SS2 and IPX memory test ("Memory mats test fail at longword 1000000", IPX
  0x1400000) failed on it: the PROM's mats routine keeps its pass number in %l6, and a level 14
  tick between an untaken `bcc,a` and its annulled `inc %l6` stepped the pass mid-pass.
- New tests: `Trap32_InterruptRequest_IsALevel_StillPendingAfterTheTrap_UntilCleared` and
  `Trap32_InterruptOnAnAnnulledDelaySlot_ReturnsPastIt` (CPU.SPARC, each proved red without its
  fix); `MappedLoad_ReadsMainRam_Above16MB` (RAM above 16 MB through the MMU);
  `OpenBoot29_Ss2With32MB_PassesTheMemoryTest` (run by name: all 32 one-megabyte calls of the
  PROM's mats routine must return 0; with the annul fix taken out the first call returns 1).
- The OpenBoot 2.9 boot tests now run by RAM size: 300 million instructions for 16 MB, 1.5
  billion for 32 MB, since a 32 MB memory test alone is about 650 million.

### Boot screens and the IPX GX (2026-10-29)

- The IPX's GX is on the board at SBus slot 3 (`Sun4cMachineConfig.DisplayOnBoard`), with no card
  PROM: the IPX boot PROM carries the GX driver (`@(#)cg6.fth 3.4 91/01/08`), probes slot 3 as
  "cgsix" without reading it and drives the THC at 0xFE301000. Before this the IPX had its cgsix in
  slot 1, the PROM's THC write at slot 3 timed out, and it stopped at "Level 15 Interrupt". Slot 1
  now starts empty on the IPX; the `display` option fits a card there and the GX stays.
- `SunCgSix` (Chips.Sun) starts with FBC MISC buffer 0 writes enabled after reset, so the
  OpenBoot 2.9 PROMs draw on the cgsix (the reasons are in `SunCgSix.ResetFbc`).
- `Sun4cDisplayCardTests` boot tests (run by name) save the frame the host shows as a PNG, fail
  a black, blank or one-colour screen (`FrameProof`, the same check as the Sun-4m), and replace
  `screenshots/*.png`, which the README shows. The IPX test also types `banner` at the console
  and measures that the PROM drew it.
- Tests changed: three card PROM tests used the IPX as "a model whose own card is the cgsix in
  slot 1", which the IPX PROM shows is wrong; they now use the SS1+ with `--display=cgsix`.

### Memory error (parity) register

- `Sun4cParityRegister` (Chips.Sun) at OBIO 0xF4000000, from the Programmer's Model 4.2.1.5
  (S4 Chip Set PDF p20): E, M and A-D clear on read, a debugger peek clears nothing, reset clears
  all. RAM keeps no parity bits, so setting T (inverse parity test) throws. With it in place the
  SS1+ PROM from reset gets past memory sizing and stops on the missing 82072 floppy controller.
- The step-3 timeout tests now use the empty SBus slot 2 (0xFC000000) as their empty address;
  they had used 0xF4000000, which is the parity register.

### Floppy controller, AUXIO and the device scheduler

- `Intel82072` (Chips.Intel, `Floppy/`) at OBIO 0xF7200000: MSR / DSR at +0, FIFO at +1. Built
  from the 82077AA data sheet (Intel 290166), since the 82072 sheet
  is not online; each place where the two parts may differ is marked in the source. SPECIFY,
  SENSE DRIVE STATUS, RECALIBRATE, SEEK, SENSE INTERRUPT STATUS, CONFIGURE and DUMPREG run; the
  polling interrupt after reset and the step pulses run on emulated time. Data commands, power
  down and the commands not known on the 82072 throw.
- `Sun4cInterruptRegister.SetFloppyPending`: the 82072's INT on level 11 (CS p27).
- The machine enables the device scheduler; `Run()` and the new `Step()` tick it once per
  instruction. Only the 82072 is registered so far.
- `Sun4cAuxIO` rewritten to the Programmer's Model 4.2.1.10 (CS p22-23): layout `1 1 D C S T E L`,
  every bit set to 1 on reset, and C (disk change) reads only when written as 1. The old layout
  (LED in bit 3, a "DC-OK" bit, reset value 0xF0) came from an unnamed header and was wrong.
- No floppy drive is modelled: every drive line reads inactive.
- Result, watched 2026-10-28: the SS1+ PROM from reset gets past the floppy, finishes POST and
  prints its banner on ttya, then the missing audio chip (0xF7201000) raises level 15 and it drops
  to its `>` prompt. Suites: Sun4c 164 passed / 1 skipped, Chips.Sun 615, Chips.Intel 109 / 1
  skipped, CPU.SPARC 969.
- The tests that pinned the old MMU numbers and the old flat bus are rewritten to the spec; all pass.

### Counter/timer and IDPROM

- `Sun4cCounterTimer` (Chips.Sun) rewritten to the S4 Chip Set S4-MMU pages 10-11 (PDF p236-237)
  and the Programmer's Model 4.2.1.4. The chip has an 8-bit interface, so byte and halfword access
  are normal. Counters start at 1 µs on reset and limits at 0. When the counter equals the limit,
  the next increment sets it back to 1, sets L and raises the interrupt. L and the interrupt clear
  only on a whole-word limit read. A limit write sets the counter to 1. Counters are writable, and
  a free-running counter (limit 0) wraps to 0 and interrupts. The old model threw on the SS1+
  PROM's halfword limit write.
- The counter/timer is on the device scheduler, and its two lines drive levels 10 and 14 in the
  interrupt register.
- The IDPROM is seeded at NVRAM 0x7D8-0x7F7 (CS p19-20) instead of bytes 0-31. The SS1+ PROM now
  prints the real serial number and Ethernet address.
- Result, watched 2026-10-28: Sun4c 165 passed / 1 skipped, Chips.Sun 611. The PROM still prints
  "The counter-timer is not working." (TODO step 5).
- Both Z8530 SCCs are on the device scheduler at 4.9152 MHz (S4 Chip Set, S4-Clock page 8). The
  SS1+ boot text is unchanged by it.
- The cause of the counter-timer complaint is found: the PROM wants more
  than 10 µs to pass in 217 instructions, and emulated time moves one CPU clock per instruction.
  New red test `SS1Plus_FromReset_CounterTimerTestPasses`. `Sun4cSS1PlusResetBootTests` now also
  dumps every counter-timer page access, the timer and interrupt register changes, and a Forth
  token trace of the PROM's timer test.
- Result, watched 2026-10-28: Sun4c 165 passed / 1 failed (that test) / 1 skipped.

### Instruction timing

- The SS1 and SS1+ advance emulated time by the LSI L64801's cycle costs
  (`Sun4cMachineConfig.CpuTiming`, `SparcTimingModel.L64801` in CPU.SPARC), from the L64801 data
  sheet's Table 2.2, which the SPARCstation 1 Programmer's Model also binds in. `Run()` and
  `Step()` pass each instruction's cycles to `DeviceScheduler.ProcessTicks`.
- The SS1+ PROM no longer prints "The counter-timer is not working."; its 10 µs test now sees the
  L bit. `SS1Plus_FromReset_CounterTimerTestPasses` is green.
- Not yet counted: memory wait states. Other variants still run one cycle per
  instruction.
- Result, watched 2026-10-29: Sun4c 166 passed / 1 skipped, CPU.SPARC 994.

### Access traps and DVMA errors

- A bus error on a load or store alternate with ASI 0x08 or 0x09 now enters data_access_exception
  (tt 0x09), not instruction_access_exception. CPU.SPARC picks the trap type from whether the CPU
  is fetching, not from the ASI (SPARC V8 Appendix B.1 and B.4). Three new CPU tests.
- The ESP DMA callbacks now say whether the access worked. A DVMA translation failure or a DVMA
  time-out (nobody answered the physical address) returns false, so the DMA chip sets ERR_PEND
  and stops (S4-DMA spec 5.3). The ASE_DVMAERR / ASE_TIMEOUT latching is unchanged.
  Three new tests in `Sun4cBusLayoutTests`.
- Result, watched 2026-10-29: Sun4c 169 passed / 1 skipped, CPU.SPARC 997, Sun4m 88.
- A coprocessor instruction (the Sun-4c has no coprocessor) traps cp_disabled, tt 0x24, not
  illegal_instruction (SPARC V8 section 2.1 and Appendix C; L64801 data sheet Table 2.2).
  STDCQ checks privilege first.
- RDASR / WRASR on any ASR other than Y throws "not modelled" on v7 and v8. The L64801 sheet
  lists only RDY and WRY, and V8 B.28 / B.29 leaves the rest to the implementation. It used to
  read 0 or drop the write.
- Result, watched 2026-10-29: CPU.SPARC 1017, Sun4c 169 passed / 1 skipped.

### Audio chip and the synchronous error register

- New `Am79C30A` (Chips.Amd), from the AMD ISDN Data Book 1989, Am79C30A data sheet. It models
  the eight direct registers (page 1-13), the CR / DR indirect access with every command code and
  byte count on page 1-18, INIT with its reset value 0 (page 1-9), and IR with clear-on-read
  (pages 1-10 and 1-11). Everything else fails loudly: the other direct registers, the status
  registers, IR in active mode, and a read of a register that was never written since reset.
  34 new tests in `Am79C30ATests`.
- The machine puts it at OBIO 0xF7201000 on the SS1 and SS1+ only (`HasAudio`; Programmer's
  Model 4.2.1.9). Its INT is interrupt level 13: new `Sun4cInterruptRegister.SetAudioPending`,
  with two new tests.
- With it in place the SS1+ PROM's "Testing audio chip; listen for a beep" passes, and the next
  test, "Synchronous Error Reg Test", printed "bad serr reg" for every value 0x00 to 0xFF.
- Decoded from the PROM's Forth: the test is `v ser! v 8000 or ser@ <> if ... bad serr reg`.
  A word write to SER now keeps bits 7..0 and sets SE_WRITE; the other bits read 0 (S4-Cache
  page 25). The PROM wants bit 2 to hold, which that page lists as zero; the PROM is taken as the
  answer. Why the write sets SE_WRITE is not documented and is an inference. A byte or halfword
  write to SER now throws. Seven new tests in `Sun4cBusLayoutTests`.
- The reset boot dump now lists the error register accesses from the SER test title on, and the
  Forth steps of the test's first value.
- The PROM's memory test then printed "0 bad 4 bad". Decoded, that is its cache test: control space
  0x8 (tags) and 0x9 (data) read 0 and dropped stores. New `Sun4cCacheArrays` (Chips.Sun) holds
  the 4K tags and 64 KB of data as storage (Programmer's Model 7.3; a tag keeps 0x01F8FFFC), with
  the three flush match rules of S4-Cache page 19 on ASIs 0x0C to 0x0E. The cache does not take
  part in memory accesses, so switching it on makes every entry unknown and a read while it is on
  throws; so does a read of an entry not written since, and a byte or halfword access.
- Control space slots the Programmer's Model lists as reserved (0x1, 0x2, 0x5, 0xA to 0xE) now
  throw instead of reading 0 and dropping stores.
- The IDPROM checksum was in byte 14. Decoded from the SS1+ PROM's own check
  (`0 idprom@ 1 = 1 idprom@ 53 = and`, then the XOR of bytes 0..14 compared with byte 15), it
  belongs in byte 15, with the 3-byte serial in bytes 12..14, as in the Sun idprom header.
  `SunIdpromBlob` and its tests now follow that layout.
- IDPROM machine types: the SS1+ is 0x53 (its PROM) and the IPC 0x52 (its PROM's check). The old
  table gave the SS1+ 0x57, the SS2 0x53 and the SLC 0x52. The SS2 0x55, IPX 0x57, ELC 0x56 and
  SLC 0x54 are not verified against a PROM yet and are marked so in the config.
- With these in place the SS1+ PROM from reset (800 million instructions, 2026-10-29) passes its
  memory, cache tag and cache data tests and the IDPROM check, and goes on to
  "Booting from: le(0,0,0)vmunix". The write to the missing LANCE then raises level 15.

### LANCE

- The SS1 and SS1+ now have the on-board Am7990 LANCE (`HasLance`, `Lance`): `SunLance` at
  PA 0xF8C00000 (Programmer's Model 4.2.2.1.3), INTR on level 5 (new
  `Sun4cInterruptRegister.SetEthernetPending`, CS p27), DVMA through the MMU in context 0 with
  the top 8 VA bits all ones (spec §10). A failed LANCE DVMA cycle latches ASER and raises level
  15, then throws: what the LANCE does after an SBus error is not documented. Seven new tests in
  `Sun4cBusLayoutTests`, two in `Sun4cInterruptRegisterTests`.
- The PROM's `le` boot then ran its internal loopback test and printed "Wrong packet length;
  expected 36, observed 28". Decoded from its FCode (literal 0x24, then `<>`) and from a record of
  every LANCE DVMA cycle: it sends 32 bytes with the FCS appended and requires MCNT == 36; the
  Am7990 model wrote 0x28, adding 4 for the FCS a second time. Fixed in `Am7990Lance`: a host
  frame gets its FCS appended when it is queued, and MCNT is the bytes received. Two new tests in
  `Am7990LanceTests`.
- The reset boot dump now lists every LANCE DVMA halfword.

### Framebuffer card choice and the TurboGX+ card PROM

- `display` option (`--display=cgthree|cgsix|bwtwo`, empty keeps the model's card): swaps the card
  in SBus slot 1 after construction, takes the old card, its video memory and card PROM off the
  bus, and resets. The scheduler ticks a forwarder, so the swapped-in card gets its 66 Hz tick.
- The cgsix sits where the TurboGX+ FCode maps it: RAMDAC at card offset 0x200000, FHC/THC at
  0x300000, FBC/TEC at 0x700000, frame buffer at 0x800000. It had its RAMDAC at offset 0 and its
  frame buffer at 0x400000. Its FHC now reports a SPARC host; it reported an MC68020.
- The card's FCode PROM (`sunw,501-2253.bin`, 32 KB, from the media folder) is on the bus at card
  offset 0. A file of another size is refused. docs/PROM-IMAGES.md lists where every SBus card
  PROM can be found, with checksums.
- Measured with the real PROMs: the OpenBoot 2.9 PROMs (SS1, SS2, IPX) find the card ("Probing
  /sbus@1,f8000000 at 1,0 cgsix") and stop at the first FBC rectangle, because the FCode never
  sets MISC buffer 0 write enable and its reset value is not documented. The SS1+
  PROM (ROM Rev. 1.3) has no FCode token 0xCA, which this card PROM uses.
- Tests: `Sun4cDisplayCardTests` (6, plus 4 boots with the real PROMs, run by name).

### RetroCore app: select, configure, boot, mouse

- One machine-list entry per model: `sun4c` (SPARCstation 2, the base class), `sun4c-ss1`,
  `sun4c-ss1p`, `sun4c-ipc`, `sun4c-ipx` (`Sun4cVariants.cs`, thin sealed subclasses, the
  BBC / Mac Classic pattern). Each has its own `[Machine]` and `[MachineRom]` naming its PROM file
  in `Machines\Sun4c\Roms`. The ELC and SLC have no entry: no PROM image for either is known.
- The PROM is loaded after construction (`IDeferredRomMachine.TryLoadRomFromDirectory`,
  `IsRomLoaded`), so the app's parameterless construction boots the real PROM.
- Each model's PROM list holds only its own PROM. The SS1 and SS2 fell back to the SS1+ PROM,
  which refuses any IDPROM machine type but 0x53.
- Console: `IConsoleHost` with ttya and ttyb (SCC1 channels A and B, `Z8530ChannelConsole`).
- Keyboard: `IInputMachine` on SCC0 channel A (`SunKeyboardKeys`, `SunKeyboardMapper`), with the
  commands of the SPARC Keyboard Specification Version 1, 3.2.2: reset (0xFF 0x04 0x7F), layout
  0x0F (0xFE 0x00, UNITED STATES), the LED command with its status byte, bell and click; any other
  command throws. The SS1+ PROM no longer prints "Can't find keyboard table for keyboard type ff".
- Mouse: `IPointerInputMachine` on SCC0 channel B (`SunSerialMouse`),
  `[Machine] Mouse = SunMouseSystems`, and the `host-cursor` option (`IHostCursorMachine`).
- Disks: the ESP is the "scsi0" storage slot (targets 0-6), so the app's media menu and
  `--mount=scsi0:N=file` put a disk on a target; `IConfigurableMachine` takes the storage
  arguments and `host-cursor`.
- The framebuffer is on the device scheduler at 66 Hz. Without it the app showed no frame at all
  while the machine ran. Frames now arrive; they are black because the PROM does not recognise
  the card ("Unknown device in Sbus slot#1": no card FCode PROM).
- The ESP is on the device scheduler at the CPU clock, and `SunESPBoard` takes its chip clock as a
  constructor value (the Sun-4c passes the CPU clock). Neither figure is from a document yet.
- `SunESPBoard` (Chips.Sun) showed INT_PEND only while INT_EN was set; the Programmer's Model
  (v8.4 p16-17) and the S4-DMA chapter say INT_EN gates only the interrupt to the IU. The SS1+
  PROM polls INT_PEND with INT_EN clear after selecting a target, so it reported "The SCSI bus is
  hung". `SunESPBoardTests.EspIrq_NotPropagated_WhenIntEnableNotSet` now asserts that INT_PEND is
  set while no interrupt goes out.
- The reset boot dump lists every ESP and ESP DMA register access and the ESP setup the PROM
  wrote (clock conversion factor 5, select timeout 0x93).
- Tests: `Sun4cHostInputTests` (19) and, in the app's test project, `Sun4cMachinesInTheHostTests`
  (4: the machine list, every model starting with its PROM, the SS1+ banner on the host console,
  the host mouse reaching the Sun mouse).

### PROM-loader + SS1+ boot harness

- **`Sun4cMachine(string configId, byte[] promImage)` ctor** — copies a
  caller-supplied PROM byte array into the placeholder region. Length-
  clipped so a short PROM (e.g. SS1+ 128 KB on an SS2 256 KB region)
  leaves the tail at `0xFF`, matching how real silicon's address
  mirroring presents short PROMs.
- **`Sun4cMachine.FromRomDirectory(configId, romDir, out string)`
  factory** — walks the variant's `PromFileNames` fallback chain
  against `romDir`, loads the first file that exists, returns the
  constructed machine plus the resolved path. Falls back to the
  placeholder ctor when nothing matches so callers always get a
  constructed machine (and a way to detect "no PROM loaded" via the
  empty out-string).
- **`Sun4cMachine.TryLoadPromImage(...)`** — standalone helper for
  hosts that want to surface a "PROM not found" UI before deciding to
  construct.
- **`Sun4cMachineConfig.PromFileNames`** — per-variant fallback chain
  matching the legacy emulator. SS1 / SS1+ / SS2 populated; other
  variants empty until their PROMs are tracked down.

### SS1+ as the primary boot regression gate

The boot target is the SPARCstation 1+, not the SS2 —
see `docs/PROM-IMAGES.md`. We have the genuine SS1+ PROM
(`525-1108-05_1.3_ver_4.bin`, the OBP 1.3 image MAME ships in its
`sun4_65` set) sitting at
`Emulated.Machines/Sun/Sun4/ROMChips/`. The legacy was running SS2
hardware with that same SS1+ PROM as a fallback because
`ss2-29.rom` was never in the tree either.

- `Sun4cSS2BootTests` renamed to `Sun4cSS1PlusBootTests`.
- New `PromImage_LoadsFromLegacyRomDirectory` test confirms the PROM
  byte array reaches the bus at `0xF6000000` (first byte is no longer
  the `0xFF` placeholder).
- `SS1Plus_Boot_ReachesPostMainInit` test still `[Ignore]`'d with an
  explicit unblocker: Ghidra-discover the `post_main_init` entry VA in
  the OBP 1.3 PROM and update `PostMainInitTodo`.

### Console + keyboard SCC wiring

- **Two Z8530 SCCs** wired into `Sun4cMachine` at the canonical OBIO
  addresses — keyboard / mouse SCC at `0xF0000000`, serial console SCC
  at `0xF1000000`. Both installed on the flat-bus surface for boot-mode
  PROM POST access.
- **Decode pins** match the Sun-4c silicon convention: `channelPin = 2`,
  `dataCommandPin = 1` (`A2` selects channel A vs B, `A1` selects data
  vs control register).
- **Interrupt aggregation**: both SCCs share the single IPL 12 "SCC
  pending" slot on the sun4c interrupt register. The machine latches
  each chip's `OnInterruptChanged` state locally and re-derives the OR
  on every transition, so a pending IRQ on either channel surfaces as
  IPL 12 to the SPARC CPU.
- Host code attaches a terminal to `m.SccConsole` (channel A = `ttya`,
  channel B = `ttyb`) and a Sun-Type-4 keyboard + mouse to
  `m.SccKeyboard`. Convenience helpers for keyboard / mouse routing
  land in a follow-up — for now the chip is exposed and reachable.
- 11 new `Sun4cDeviceWiringTests` cover: both SCCs present on every
  variant (including diskless SLC / ELC, which still ship serial
  console + keyboard), correct address windows, distinct chip
  instances, Reset semantics, bus install verification.

### SBus device wiring

- **NCR 53C90 ESP SCSI board** wired into `Sun4cMachine` at the canonical
  Sun-4c addresses — ESP register window at `0x08800000`, LSI L64854 DMA
  gate array at `0x08400000`. Only installed when `config.HasScsi` is
  true (SLC and ELC stay diskless). The board's `OnInterrupt` pin is
  subscribed to `Sun4cInterruptRegister.SetScsiPending`, so a SCSI IRQ
  surfaces as IPL 3 once the interrupt aggregator's master enable is
  set. DMA read / write callbacks are wired to the flat-bus path so byte
  transfers see the same RAM the CPU sees in boot mode (the legacy code
  routed DMA through the MMU when `ENA_SDVMA` was set — that refinement
  lands when the MMU's SBus page routing is in place).
- **Display framebuffer** wired into SBus slot 1: register window at
  `0x0A000000`, VRAM at `0x0A400000`. Variant-aware: `SunBwTwo`
  (SBus variant) for SLC, `SunCgSix` for IPX, `SunCgThree` for every
  other variant. The Path-C compose pattern installs the chip's
  register surface and its sub-`Vram` surface as two `IMemoryDevice`s.
- New `Sun4cDeviceWiringTests` fixture: 14 tests covering ESP presence
  per variant, register / DMA window addresses, IRQ → IPL 3 routing,
  DMA read / write round-trip through flat-bus RAM, display chip type
  per variant, framebuffer register + VRAM bases, Reset semantics.

### Wired

- **MMU plug-in fully active**. `Sun4cMachine` now sets
  `cpu.State.PhysicalBus` to the bus at construction and subscribes to
  `Sun4cSystemEnable.OnNotBootChanged` so `cpu.State.Translator`
  toggles between `null` (boot mode → flat-bus PROM fetch) and
  `_mmu` (normal mode → MMU-mediated through `PhysicalBus.ReadPhysical*`)
  at the exact instant PROM POST flips the `NOTBOOT` bit.
- **Memory-space-aware bus**. `BuildBundle()` declares RAM and PROM in
  BOTH the flat-bus surface (boot mode) and the OBMEM / OBIO
  memory-space buckets (normal mode), sharing one byte[] backing
  store per region so the two surfaces stay in lock-step.
- **CPU.Bus = Machine.Bus**. Earlier scaffolding had a static
  `BuildBus + BuildCpu` pair that each created its own bus instance —
  meaning CPU fetches hit a different memory than `machine.Bus.*`
  writes. Replaced with a single `BuildBundle()` that constructs the
  bus once and hands it to both. Regression-guarded by
  `Construction_CpuBusEqualsMachineBus`.

### Not built in this version

- PROM byte loading — placeholder `0xFF` until the host-side path
  resolver is wired and SS2 PROM images are bundled. SS2 boot-to-POST
  test (`Sun4cSS2BootTests.SS2_Boot_ReachesPostMainInit`) is in place
  with `[Ignore]` until the PROM bytes arrive.
- `SunCgThree` / `SunCgSix` framebuffers — not yet ported to
  `Chips.Sun`. `SunBwTwo` works for the SLC variant.
- NCR 53C90 + `StorageSlotRegistry` hookup — `SunESPBoard` exists on
  master in `Chips.Sun` but the storage-slot wiring lands in its own
  commit.

### Notes

- Adds `CpuArchitecture.SPARC` to `RetroCore.SystemBus`
  so `MachineBuilder.WithCpuType` honours SPARC's memory-mapped I/O
  convention.
