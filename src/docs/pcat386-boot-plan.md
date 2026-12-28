# PC/AT plan — operating systems on the 286, 386 and 486

**Next:** the 486 CPU fully right first (Ronny 2026-11-10: "i would priopritize gettint the 486 cpu 100% working first"): the wider CPU tests (item 5c). Windows 95 and OS/2 Warp 3 are installed on the 486 board and their desktops pinned by tests (2026-11-11). Then the ISA plug-in cards (Ronny 2026-11-12: after the 486 CPU, before speed; design in `architecture/isa-plugin-cards-design.md`, serial ports first), then speed (item 5d, done 2026-11-20), then a sound card (item 10, built as an ISA card), then the Cirrus Logic 5428 graphics card (item 11). Exact cycle counts stay low priority (item 9). QNX 4 install media waits on Ronny (item 1).

Open work only. Finished work is in git history (this file's earlier versions held the DOS
boot record of 2026-09-06) and in each commit message. Known defects are rows in
`Nuget/BUGS.md`; this plan says what to do about them and in what order.

## Where each OS stands (2026-11-09; the 486 column is the CS4031 board with its AMI BIOS)

| OS | 286 | 386 | 486 |
|---|---|---|---|
| PC-DOS 3.30 | boots, floppy and hard disk | boots, floppy and hard disk | boots from the 360 KB floppy (test) |
| MINIX 2.0.4 | `login:`, floppy and hard disk | `login:`, floppy and hard disk | `login:`, floppy and hard disk (tests) |
| IBM Xenix 2.00 | `#` prompt (maintenance mode) | being tried (item 5) | no banner: the kernel walks a list whose link is 0 (item 5) |
| SCO Xenix 286 2.1.3 | installed from floppies, root logs in; pinned by a test | stops after its boot line (BUGS.md) | — |
| SCO Xenix 386 2.3.4 | — | installed, root logs in, C compiles; pinned by tests (87608eb6f) | the installed disk starts and root logs in (test); the N1 floppy reaches the disk set-up menu |
| QNX 4.0 demo | — | Photon desktop and browser, right colours, serial mouse moves and clicks; no shell found yet | Photon desktop and browser (test) |
| Linux | ELKS 0.9.2: root logs in, shell answers (test) | Slackware 3.3: root shell from floppy, and installed on the IDE disk booting to a root shell (tests, 105971b81) | ELKS and Slackware 3.3 from floppy: root shell (tests) |
| MS-DOS 6.22 | — | — | installed from its floppies onto the IDE disk and boots from it (test `Diagnose_MsDos622_SetupRestart_OnAmi486Board`); disk kept as msdos-6.22-ami486.img |
| Windows 95 | — | not tried | installed from its CD; the disk boots to the desktop (test, 2026-11-11) |
| OS/2 Warp 3 | — | not tried | installed from its CD; the disk boots to the Workplace Shell desktop (test, 2026-11-11) |
| NE2000 network (2026-11-16) | ELKS 0.9.2 finds the card at boot (`eth: ne0 at 300`) and reaches a root shell; no ELKS network test yet | PC-DOS 3.30, Crynwr packet driver: mTCP ping gets every reply from a test gateway; MINIX 2.0.4 from the hard disk: `ping` prints "10.0.2.2 is alive" (tests `PcAtNe2000OsTests`; MINIX green since the DP8390 command register decision of 2026-11-16). Slackware 3.3 (`net.i`, since the DP8390 0Bh decision of 2026-11-16): finds the card (`eth0: NE2000 found at 0x300, using IRQ 9.`), `ifconfig` and `route` work, but the root floppy has no `ping` (BUGS.md; test red) | ELKS on the AMI board: finds the card and reaches a root shell (test); on the plain 486 model ELKS does not start for the BIOS reason in BUGS.md, not the card |
| Windows 3.11 | not tried | past the standard-mode fault (LAR fix) | installed on msdos-6.22-windows-3.11-ami486.img; `win /s` and `win` (386 enhanced mode) reach Program Manager; enhanced mode pinned by a test (2026-11-11) |

Done means: the OS reaches a login or a shell, and an Explicit test pins it.

## Method for every item

For each stop: find the root cause by decoding the trace in order, name the instruction or
device access where the emulator differs from the hardware, and cite the manual or
datasheet. Then the challenge, the solution, the change, and the proof: a unit test that
fails on the old code, the CPU and PC/AT suites read, the MINIX logins still green, and how
far the OS now gets. Commit and push each fix as it lands.

## Work, in order

### 1. QNX 4: a shell, and the mouse

 - Reaches the Photon desktop and the demo's browser, with the right colours since commit
   780f2bd4a (XLAT uses EBX with 32-bit addresses; 80386 manual, XLAT page). Serial ports
   real since bc5099867. Shutdown restarting the machine is correct (QNX 4.25 manual).
 - Checked 2026-11-07 (`Diagnose_Qnx4Demo_SavesItsMemoryAtTheBrowser`, which saves RAM at the
   browser): the floppy's files are compressed ("Demodisk Loader v1.5"), so they were read
   unpacked in memory. The one run-in-place program directory holds 13 programs (Pg.vga4flat,
   cool, destaller, dialer, fbrowse, installer, note, phfontphf, phgrafx, pppd, pwm, voyager,
   voyager.server); the RAM disk holds settings, help pages, fonts and three scripts; the boot
   image holds Proc32, Slib32 and ramdisk.demo. No shell and no terminal (pterm) in any of
   them, and the demo's own help pages list none. Not complete proof: the table of the /bin
   directory (Photon, Dev, Sock, ...) was not found in memory.
 - Open: a QNX 4 shell needs a full QNX 4 installation, not this demo. Searched again
   2026-11-08 (Ronny's decision: search harder): QNX's free licence covers QNX 8.0 only; the
   QNX 4.25 sets on WinWorld are abandonware with no licence statement, and their installer
   asks for a licence number. No copy found that is plainly legal to use. Whether to use one
   of those is a question for Ronny.
 - Serial mouse on COM1 works: QNX finds it, the pointer moves and a click follows a link
   (pictures 08-mouse-on-a-link.png and 09-mouse-after-the-click.png in Machines.PCAT/docs/images/qnx-4.0-demo).

### 2. SCO Xenix 386: two loose ends

 - Done 2026-11-04 (commit 87608eb6f): the full install test (59 minutes) and a start from the
   kept standard disk with a root login (37 seconds) both pass.
 - Open in BUGS.md row 90: keys typed at the very moment the first `login:` appears after the
   install are lost (not known whether a real Xenix drops them too); the test waits for the
   screen to settle, which does not explain the loss. (The lone `Z` at start-up is real Xenix
   output, 2026-11-07.)
 - The stack checks before a switch to a more privileged stack are done (2026-11-07). Still open
   in BUGS.md: which SS:ESP a page fault during the pushes reports, and an interrupt in
   virtual-8086 mode with no TSS is dropped.

### 3. SCO Xenix 286: what is left

 - Done 2026-11-08 on the 286: installed from the floppies onto a blank hard disk, started from it,
   root logs in and the shell answers (`PcAtScoXenix286InstallTests`, Explicit, about 8 minutes).
 - Open: Xenix says "Current System Time is Thu Jan  1 00:04:00 EST 1970" at start-up. Not checked
   whether it reads the clock chip at all, or whether 1970 is what a 1987 Xenix makes of a 2026 date.
 - Open: on the 386 (DTK BIOS) Xenix 286 stops after its boot line (BUGS.md).

### 3a. Linux: what is left

 - Done: ELKS 0.9.2 on the 286 (root shell) and Slackware 3.3 on the 386 (floppy root
   shell; full install onto the IDE disk and a boot from it, 33-minute test), commits
   ec224b8ea and 105971b81.
 - Then BSD, Coherent and MINIX 3, the same way (PC/AT TODO, item A).

### 4. Serial ports: the mouse and the modem

 - Done (a34a43ee4, fbe4d3b2b): COM1-COM4 as the NS16450 at line speed, the port count and
   each port's connection (terminal, telnet server, telnet client, modem, nothing) as flag,
   saved setting and help line; one RetroCore terminal tab per port, tty0..ttyN (UI test);
   Xenix 386 and MINIX log in on tty0.
 - Note: the standard Xenix 386 disk lists a Hayes modem on COM1, so getty sends it
   `+++ATQ0H` before `login:`; press Return twice on a plain terminal (README).
 - Done 2026-11-06: the tabs are titled COM1..COM4 (settings stay tty0..tty3); each ttyN is a
   dropdown with a port number field (and host name for a telnet client) in the Configure
   window; a Microsoft serial mouse on a port (`mouse`), which QNX finds and Photon's pointer
   follows.
 - Done 2026-11-07: a Hayes Smartmodem 2400 on a port (`modem`, or `modem:PORT` to take
   calls on a TCP port), from the Hayes V-series Smartmodem 2400 User's Guide (1987). It runs
   on the machine thread in line time, drives DCD, DSR, CTS and RI, reads DTR and RTS, dials
   out over TCP and rings on an incoming connection. Two emulated PCs call each other in
   `PcAtModemTests`. What it does not model is in BUGS.md (row "PC/AT modem"); the old
   console modem's host-clock escape is its own BUGS.md row.
 - Done 2026-11-07: Xenix 386 sets the modem up itself and answers a call; root logs in over
   it and `exit` hangs up (`ScoXenix386_StandardDisk_AnswersACallOnTheModem_AndLogsIn`).

### 5. The 486 (the focus, Ronny 2026-11-09)

Decided 2026-11-09: the PC/AT is timed like MAME. Every instruction costs its real cycle count
for the CPU in the machine, and the chips move by elapsed time (those cycles at the CPU clock).
The counts are labels next to each instruction's code, read once when the CPU is created into a
flat list. Order decided 2026-11-09 (Ronny, "chips by cycles first"): chips by cycles, the AMI BIOS, then the
manual counts. The 386 and 486 counts from Intel's manuals are in (2026-11-09). Steps:

 The labels and their builder are in (`CycleTiming/CyclesAttribute.cs`, `CycleLabels.cs`;
 BUGS.md rows "Intel x86, instructions without a cycle label of their own" and "... the run-time
 parts of a cycle count are not charged"). Numbers to compare each step against, measured
 2026-11-09: CPU benchmark (Release, best of 8) 38.5 million instructions a second mixed, 68.8
 tight NOP; SingleStepTests 286 report (Explicit, 14 minutes) 19.0% of 1 478 000 cases exact,
 45.0% within one cycle, worst REP strings and ENTER; SingleStepTests 386 report (22 minutes)
 2.25% of 1 758 700 cases exact, 6.8% within one cycle, mean miss 14.7 cycles.

 1. The AMI BIOS on the CS4031 board, every operating system (first, Ronny 2026-11-09: "the
    higher prio is to test the 486 boot for all the os variants - but preferable for the 486
    cpu"). Since the chips move by CPU cycles (2026-11-09; the
    timer, speaker and DMA on their own clocks, the scheduler on the CPU clock) it passes its
    speed check, counts the memory, stops at "CMOS checksum failure ... Press <F1> to RESUME"
    as a board with a blank CMOS does, and F1 opens its setup program. Setting drive A to
    360 KB there and saving, it restarts and boots PC DOS 3.30 from the floppy
    (`PcAtCs4031BoardTests.AmiBios_SetupWritesTheCmos_AndBootsDosFromTheFloppy`, Explicit; it
    needed the 486 reset value of CR0, before which the BIOS named the CPU "80386DX"). It
    reports "80486SX" with no numeric processor: the CPU has no x87 unit (BUGS.md "x86 CPU,
    486 model"). The OS tests on this board (`_OnAmi486Board`, Explicit) go through the BIOS
    setup first, as a person does with a new board (`tests/AmiCs4031Setup.cs`: drive A's
    type, and Hard Disk C:'s type for a disk boot); the CMOS keeps it over the reset that
    follows. Passing 2026-11-09: ELKS, Slackware 3.3, MINIX from the hard disk, the standard
    SCO Xenix 386 disk, the QNX 4 demo. The QNX demo needed the SIMM fix of 2026-11-09: the
    BIOS sizes only banks 0 and 1, so 16 MB is one bank of 4M chips, not four of 1M chips
    (`Cs4031Chipset.BanksForMegabytes`). Open:
     - IBM Xenix 2.00: after "Loaded, press Enter to start" the kernel walks the list whose
       head is at DS:2938h (code 0028:BCC9-BCFE) and its link at DS:293Eh is 0, so the walk
       never ends; no banner is shown (the 286 shows it). Next: the same disk on the 386
       (`Diagnose_IbmXenix200_Install_On386`), then find what should have set the link.

Meanwhile (Ronny 2026-11-09, "run them all"): every operating system on the 486 with the Bochs
BIOS, and fix what breaks in the 486 CPU. The `_On486` tests are written (MINIX floppy and hard
disk, ELKS, Slackware, QNX, IBM Xenix, SCO Xenix 386 N1 and standard disk). Measured 2026-11-08 and again
2026-11-09: only 360 KB floppies boot and the 64 MB MINIX disk is refused; the cause is the Bochs BIOS, not
the CPU (BUGS.md rows "PC/AT 486, the Bochs BIOS never sets the floppy data rate", "... a hard
disk the Bochs BIOS could use is refused", "... SCO Xenix 386 from the hard disk stops after its
boot prompt"). The CS4031 board model is written (`Cs4031Chipset`, `pcat486-cs4031`) and its AMI
BIOS reaches its setup program (step 3).

### 5c. Wider 486 CPU tests (Ronny, 2026-11-10)

Ronny passed on a list of x86 test suites (from ChatGPT) and asked for it to be weighed and
planned. Each claim was checked 2026-11-10 against the project's own page and against this
repository. Today the CPU is tested by its unit tests, the SingleStepTests 8088/286/386 suites
and the operating systems themselves. No suite found tests the 486's own additions.

What each suite is, checked:
 - test386.asm (github.com/barotto/test386.asm, GPL-3). A ROM image that tests an "80386 or
   later" CPU, but "limited to the functionality of the Intel 80386 processor family": real
   and protected mode, paging, faults, privilege changes, virtual-8086 mode; TSS task
   switching (test 0x22) only in the 128 KB build (ROM128 = 1). Build with NASM after setting
   the POST port and output ports in src/configuration.asm (the page gives no defaults). 64 KB
   build at 0xF0000 aliased at 0xFFFF0000; 128 KB build at 0xE0000 aliased at 0xFFFE0000.
   POST code 0xFF is the end; test 0xEE prints results to compare, with diff, against
   test386-EE-reference.txt. Its README says it "was never tested on real hardware", so a
   failure only says where to look: every fix must stand on Intel's manuals. This is the most
   useful one: it covers the protected-mode, paging, virtual-8086 and task-switch paths where
   the Windows and OS/2 bugs have been found one at a time.
 - SingleStepTests/80386 (github.com/SingleStepTests/80386). Recorded on a real 80386EX:
   real mode only; protected, unreal and virtual-8086 mode are announced with no date. No x87
   opcodes, 16-bit bus, 24 address lines, no prefetch queue, interrupt and trap flags not
   tested, wrong precomputed addresses for invalid SIB bytes. Already in use here (the MOO
   harness and the 386 report, item 9), so nothing new to add until the protected-mode set
   appears.
 - v86 tests (github.com/copy/v86/tree/master/tests). nasm: small assembly tests run under
   gdb on the host. qemu: a Linux program whose results are compared with QEMU's.
   kvm-unit-tests: needs a guest environment. full: boots operating systems. Comparing
   with QEMU only shows two emulators agree, which is not a check against the hardware, so
   at most single tests are worth taking, rewritten as unit tests against the i486 manual.
   Low value for the work.
 - Berkeley TestFloat (jhauser.us). Already used for the shared SoftFloat package
   (Common.SoftFloat, TestFloatVectorTests), but not for the 80-bit extended format, which that
   package does not have yet. Needed only for the 486DX phase, when the x87 unit is built:
   generate extended-precision vectors and check the unit's arithmetic, rounding and special
   values with them. It does not test x87 instructions, registers or the stack.
 - ao486 (github.com/alfikpl/ao486). A 486 SX in hardware description language, "modeled and
   tested based on the Bochs software x86 implementation"; the page describes no test suite to
   run. Matching it would only compare us with Bochs. Not used.

Steps:
 1. test386.asm: the ROMs are built by
    `RetroCore.CPU.Intelx86/tests/Test386/build-test386.ps1` (NASM in WSL,
    output in %LOCALAPPDATA%\RetroCore\test386) and run by `Test386RomTests`. The 64 KB ROM
    passes every test to POST FF, and test EE matches the reference. The 128 KB ROM passes
    every test to POST FF too, task switching included (2026-11-10). One value it checks is
    not measured on a real CPU: what a switch to a 16-bit (80286) task leaves in the upper
    register halves and FS/GS (BUGS.md).
 2. The 486's own additions, which no suite above tests: BSWAP, CMPXCHG, XADD, INVD, WBINVD,
    INVLPG, the CR0 bits WP, AM, NE, CD and NW, the AC flag and alignment check, and the 486
    page-table and cache-related flags. Checked against the i486 PRM 2026-11-10: BSWAP,
    XADD, CMPXCHG, INVD, WBINVD, INVLPG, the CR0 reset value and ET, alignment checking
    (with SGDT/SIDT, fixed). Open: CR0.WP on read-only supervisor pages (two Intel documents
    differ, BUGS.md). Left: the CD/NW and PCD/PWT bits (CD and NW work on the 486 since 2026-12-28, PCD does not; BUGS.md) and
    NE (needs the x87 unit, 486DX phase).
 3. For the 486DX phase (x87): extended-precision TestFloat vectors for the x87 arithmetic.

### 5d. Speed (Ronny, 2026-11-10: after the CPU is right) - DONE 2026-11-20

Closed 2026-11-20 with this measurement (Release build, the board at 25 MHz;
effective clock = CPU TotalCycles gained / wall seconds, the formula of
`EmulationEngine.SampleEffectiveClock`):
 - Windows 3.11 to Program Manager: 30.3 MHz (two runs: 28.6 and 31.9).
 - MS-DOS 6.22 to C:\>: 67.2 MHz (65.3 and 69.1).
 - OS/2 Warp 3 desktop boot: 35.2 MHz, Windows 95 desktop boot: 33.2 MHz (one Release run
   each, nothing else running), printed by `PcAtInstalledDesktopBootTests` (its Boot helper
   prints the cycles, wall time and MHz of each boot). These two were taken after the REP
   interrupt fix of the same day (a REP string instruction now does one repetition per CPU
   call); the Windows 3.11 and DOS figures were taken before that fix.

Windows 95 Setup and the OS/2 Warp 3 install both copy their files slowly in the visible
window. The app showed 7.4 MHz of the board's 25 MHz with the speed setting at full (not
throttled), so the host is the limit.

Measured 2026-11-10: 20 seconds of dotnet-trace thread time on the RetroCore app while OS/2
Warp 3 copied files. The emulation thread was busy all 20 seconds:
 - 36% in the page-table walk (ProtectedModeSegmenter.WalkPageTables), and most of the 17% in
   SystemBus.ReadMemory came from it: the CPU kept one translated page. Done 2026-11-11: the
   486 has its real 32-entry TLB (i486 PRM 10.6.1, data sheet 5.5 and 5.8; `Tlb486Tests`).
   The installed-disk boot tests then ran 20 % (OS/2), 9 % (Windows 95) and 6 % (Windows 3.11)
   faster, single Debug runs.
 - 11% in DeviceScheduler.FireDueDevices.
 - The rest is instruction work spread thin (ExecuteOne 9% self).

Measured 2026-11-11, after the TLB: 30 seconds of the OS/2 desktop boot test, Release build.
The scheduler's own loop was the largest single item (19.6% self), ahead of ExecuteOne
(18.4%), SystemBus.ReadMemory (12.2%) and WalkPageTables (12.0%, the TLB lookup included).
At 25 MHz the two DMA chips are due every 5 CPU clocks and the VGA every 8, so the scheduler
scanned all fourteen devices about once per instruction, mostly to call chips with nothing to
do. Done 2026-11-11: the 8237 DMA sleeps while no unmasked channel requests (a rising request
or a cleared mask wakes it), and the VGA card sleeps between the points where its status bits
change (any port read wakes it); tests in `I8237ATests` and `IbmVgaCardTests`. The OS/2
desktop test in Release went from 1 m 31 s to 1 m 6 s, same pixels.

Measured 2026-11-11, after that: ExecuteOne 17.8% self, SystemBus.ReadMemory 16.0%,
WalkPageTables 14.2%, the scheduler 5.2%. Every instruction byte and every operand byte is
translated and read through the bus on its own. Two things tried and timed (Release, OS/2
desktop test, two runs each):
 - The TLB lookup packed into one record per entry: no change (1 m 6 s / 1 m 8 s). Undone;
   the self time the profile gives the lookup is not time a cheaper lookup saves.
 - Done 2026-11-11: the instruction-start address that every instruction translated only to
   label a trace event is now translated only while tracing (a TLB lookup the processor never
   makes). 1 m 6 s to 1 m 0 s / 1 m 3 s.
 - Done 2026-11-11: the timer chip (8254, 1.19 MHz) sleeps over the pulses that only count
   and catches up in one step; it is clocked again on the pulse where a counter changes OUT,
   so the timer interrupt and the speaker tone land on the same pulse as before (test
   `Sleeping_timer_gives_the_out_changes_and_counts_of_a_timer_clocked_every_pulse`).
   1 m 0 s / 1 m 3 s to 55 s / 56 s.
 - Done 2026-11-12: a word or dword operand that is inside its segment limit and on one page
   is translated once instead of once per byte (the processor looks a page up once per
   access); anything else (a page crossing, a byte past the limit, a fault) still goes byte by
   byte, so faults come out as before (tests in `OperandPageLookupTests`). 55 s / 56 s to
   51 s / 52 s.
 - Done 2026-11-12: the 486 fetches code in aligned 16-byte blocks. The block's address is
   translated once; the next bytes of the block are read from it until the block ends, the
   code segment limit is reached, or EIP is loaded with anything but the next byte (every
   jump, call, return, interrupt, exception and task switch drops the block, a jump to the
   very next byte included; i486 PRM section 2.3, i486 Hardware Reference Manual section
   2.4). The 8086 to 80386 keep the lookup per byte. Tests in `CodeBlockFetchTests`.
   51 s / 52 s to 46 s / 47 s.

Measured 2026-11-16: 25 seconds of thread time on the OS/2 desktop boot test, Release, before
the two changes below. On the emulation thread, self time: ExecuteOne 23.8%,
SystemBus.ReadMemory 11.7%, the scheduler's loop 11.7%, PcAtMachineBase.Run 7.6%,
WalkPageTables 4.0% (the real TLB lookup on every access), MemoryMapper.TryRead 3.7%,
Monitor.Enter_Slowpath 2.0% (the drive-light lock taken on every disk block), and below that
single instructions at 2% and less. After the floppy change the scheduler's loop was 8.6%.
No exception-handling frame shows in either profile, although guest page and protection
faults are thrown as .NET exceptions.
 - Done 2026-11-16: the floppy chip (uPD765, 1 MHz) sleeps over the microseconds that only count
   time, up to the end of a seek, a timed step or the head unload, and any port access, DMA
   call or reset wakes it (tests in `UPD765FDCTests`, the same lines, status and results as a
   controller clocked every microsecond, on three disk sizes). 46 s / 45 s to 41 s / 41 s.
 - Done 2026-11-16: the speaker sleeps between audio samples and is woken by any change of the
   cone level. This was tried on 2026-11-12 and undone because the timer's wake counted the
   speaker's clock of that moment as passed, so every tone edge came one clock late. The
   scheduler now leaves that clock to the pass when the wake comes from a device earlier in the
   same pass (test `Wake_FromADeviceEarlierInThePass_LeavesThisTicksClockToThePass`), and
   `PCSpeakerSleepTests` compares every sample bit for bit with a speaker clocked every clock.
   41 s / 41 s to 38 s / 39 s. All eight frames of the test identical before and after both.

Measured 2026-11-18: 25 seconds of thread time on the OS/2 desktop boot test, Release. Self
time on the emulation thread: ExecuteOne 23.2%, SystemBus.ReadMemory 13.2%, PcAtMachineBase.Run
6.8%, WalkPageTables 5.6%, the scheduler 4.1%, MemoryMapper.TryRead 3.7%, Monitor.Enter_Slowpath
1.9%, MemoryMapper.TryWrite 1.6%, SystemBus.WriteMemory 1.0%. The test ran 40 s / 40 s.
 - Tried first, to see what the memory path could give at most: the CPU reading the chipset's
   page arrays straight through static fields, with none of the bus's checks. 36 s / 36 s.
   Thrown away (it skipped every check that keeps the bus's behaviour), but it showed the
   path was worth doing properly.
 - Done 2026-11-18 (commit ffbbbc6ae): the CPU reads and writes plain DRAM through the CS4031's
   own page tables. The chipset hands its read and write tables to the bus
   (`IPagedMemoryDevice`), and the bus gives the CPU a `PagedMemoryWindow` on them. A page is
   used straight only where the chipset's decode ends in plain DRAM, and only while the bus is
   open: no intercept, no streamer, no MemoryAccessed subscriber, no mapper logging, no
   overlay or fast range over the table, and the chipset first in the mapper. A register, the
   ISA bus, a page two banks drive and every watched access still go through the bus, so faults
   and debugger events are as before. This is not the bus page table of the memory note that
   did not win (one table for the whole bus): it is the board's own decode, and it was measured
   before it was kept. Tests: `PagedMemoryWindowTests` (6) and
   `Cs4031ChipsetTests.DirectPageTables_GiveWhatReadByteAndWriteByteGive` (3 boards).
   40 s / 40 s to 38 s / 36 s. ReadMemory, TryRead, WriteMemory and TryWrite are gone from
   the profile.
 - Done 2026-11-18 (commit 5dd8c1dca): the drive-light lock. Every disk block built two lamp
   ids, looked them up and took the activity hub's lock twice. The hub now hands out a
   lock-free pulse input per lamp, taken as full level at its next decay or snapshot (so the
   lamps show the same levels), and the machine keeps the lamps of the last drive. 38 s / 36 s
   before, 37 s / 38 s after: inside the noise, as expected for 2%. The lock is gone from the
   profile; the whole disk-block path is now about 0.3%.
 - Tried 2026-11-18 and undone: real-mode word reads and writes (they still go through
   SystemBus.ReadMemory16 / WriteMemory16, the one path the window does not cover; 7.6% of the
   emulation thread while the BIOS runs with no disk) through the window too. Timed on the
   Windows 3.11 test, which boots DOS first: 41 s / 37 s with the change, 37 s / 39 s without,
   same three frames. No gain, so it was taken out again.
 - Done 2026-11-18 (commit 21ba69071): the bus-activity feed. The memory feed runs only while
   the Bus Activity window is open (it attaches when the window opens and detaches when it
   closes; nothing else opens it), so the 5.7 s of the 2026-11-10 profile was with that window
   open. In that state it did far too much: when more accesses came between two 100 ms ticks
   than its 65,536-slot ring holds (at 25 MHz many times more do), the drain walked the whole
   distance and handed every slot over several times, so the window also counted every event
   several times. The drain now skips the events that were written over (they were already
   counted as dropped) and hands over the newest ring-full once (test
   `MemoryStreamerTests.Overrun_DeliversOnlyTheNewestRingFull_EachOnce`). Not timed in the app:
   opening the window needs a click on Ronny's desktop.
 - Checked 2026-11-18: the audio thread is not busy. The RetroCore app (Release, the CS4031
   board at full speed, started by command line on a scratch media folder) was profiled for 20
   seconds. The trace charged the PortAudio thread 19.6 s "CPU" (SoundMixer.Render 12.2 s, the
   GC poll 6.0 s, the callback 1.4 s), but Windows' own count for that thread over 10 seconds
   was 266 ms, under 3% of one core. The sampler charges the time the thread waits inside
   PortAudio between callbacks to the last managed frames it ran, so the 18 s of 2026-11-10 is
   that wait, not work. Nothing to fix. In the same run the UI thread used 0.46 s of CPU in
   20 s (the Bus Activity window closed) and the emulation thread was busy all the time.

 - Done 2026-11-18: four fixed speed workloads that also prove a speed change leaves the run
   the same (commits f44627750, 7476ea025): `PcAtCpuSpeedTests` ([Explicit]) boots DOS 6.22
   to C:\>, MINIX 2.0.4 to login:, Windows 3.11 to Program Manager, and installs and starts
   Quake to its start screen, all on the 486 CS4031 board. Each prints instructions per second
   (by the wall clock and by the test thread's own processor time, the steadier one on a busy
   computer) and compares the instruction count, CPU cycle count, registers and a hash of the
   screen at the end with the values taken before the CPU speed work. Run each side at least
   twice: two runs of the same code differ by a few per cent even by processor time.
 - Done 2026-11-18 (commit 662444fda): a 2- or 4-byte immediate or displacement inside the 486
   code block is fetched in one step instead of byte by byte (same bytes, same addresses,
   same order). Processor-time speed, two runs each, before -> after: DOS 9.45 -> 9.46 M
   instructions per second, MINIX 28.1 -> 27.8 M (noise), Quake 16.7 -> 16.8 M, Windows 3.11
   7.35 -> 7.74 M (+5%). All four fingerprints unchanged.
 - Tried 2026-11-18 and undone: the opcode dispatch through function pointers
   (`delegate*`) instead of the delegate array. 2-10% slower in the one quiet pair of runs
   (Windows 3.11 7.14 -> 6.47 M), so it was not kept.
 - Tried 2026-11-18 and undone: a 2- or 4-byte operand read or written in one step through
   the board's paged memory window (`PagedMemoryWindow.TryReadSpan` / `TryWriteSpan`) instead
   of byte by byte. MINIX 27.1 -> 29.0 M, but DOS, Quake and Windows 3.11 1-2% slower; no
   clear gain, so it was not kept.

### 6. CPU and board gaps still open in BUGS.md

 - LLDT in real mode should raise #UD (needs a decision: two old tests expect otherwise).

### 7. Windows 3.11, then Windows 95

 - Windows 3.11 is installed and reaches Program Manager in both modes on the CS4031 board.
   Program Manager in 386 enhanced mode is pinned by
   `PcAtInstalledDesktopBootTests.Windows311_InstalledDisk_OnAmi486Board_EnhancedModeReachesProgramManager`.
   Still to do: try the serial mouse in a live session.
 - Then Windows 95, tested in the RetroCore emulator (Ronny, 2026-11-10). Requirements as
   Ronny gave them (not yet checked against Microsoft's own documents): an Intel 386DX or
   compatible at least, a 486 recommended; 4 MB RAM, 8 MB recommended; about 50-55 MB of
   disk; VGA or better. No math unit, MMX or Pentium needed, so the early 486 SX qualifies.
   A 486DX2/66 with 8-16 MB is the comfortable set-up.
   Steps:
    - install it on the AMI CS4031 486 board with 8-16 MB of memory above 1 MB and a hard
      disk image of at least 100 MB, in a visible RetroCore window, from its own media;
    - keep the installed disk as an image, as was done for Windows 3.11;
    - pin the boot to the desktop with a test that saves the screen and checks it;
    - then also try it on the 386 board, which the requirements allow.
   Media, checked 2026-11-10: nothing on disk yet. Two ways in:
    - the CD-ROM (Ronny's suggestion). The IDE CD-ROM drive exists since 2026-11-10: the
      cdrom setting puts it on the second IDE channel (0x170, IRQ 15) and an .iso goes in
      through the cdrom drive slot. Shown working 2026-11-10: on the 486 board the FreeDOS
      1.3 Legacy CD boot floppy's free ATAPI driver (UDVD2) finds it as drive D: and the
      installer starts from the CD (FreeDos13_LegacyCd_OnAmi486Board_FindsTheCdAndStartsTheInstaller;
      media in the PC/AT media folder, Media/Disks/freedos-1.3-legacy-cd-boot.img and
      Media/CD/freedos-1.3-legacy-cd.iso). Next: find Windows 95 CD media. The Windows 95 CD
      is not bootable; it needs a Windows 95 boot floppy with a DOS CD-ROM driver.
    - the floppy set: archive.org item microsoft-windows-95_202404 has a 1.44 MB boot disk
      and Disks 1-13, 2-13 in Microsoft's 1.68 MB DMF format (21 sectors a track). The
      floppy controller knows the 360 KB, 720 KB, 1.2 MB and 1.44 MB sizes today, so DMF
      needs adding and checking against the controller's data sheet first.
   Plan: the CD-ROM route, as the drive is needed again for OS/2.
   Done 2026-11-10: the CD route works. Media in the PC/AT media folder:
   Media/CD/windows-95-oem-a-000-27722.iso (archive.org win95-27722) and
   Media/Disks/windows-95-oem-boot-cdrom.img (the OEM boot floppy with UDVD2.SYS and SHSUCDX
   added). Setup runs from the CD into its graphical part. It stopped there with a General
   Protection Fault in SETUPX.DLL at 0002:2126 until far RET and IRET checked their return
   selectors in the manual's order (commit 390ce3a9b); now the Setup Wizard runs to the
   Product ID page, which needs a key from a Certificate of Authenticity.
   Product ID for this OEM CD (Ronny, 2026-11-10): 12396-OEM-0023405-45678 is accepted.
   Setup checks the digits, not only the layout: 111-1111111 (the 10-digit retail form) and
   12345-OEM-0011111-12345 were both refused as "Invalid Product Identification Number".
   Done 2026-11-10: Setup copied its files, restarted from the hard disk, ran "Setting up
   Hardware", and Windows 95 reached its desktop with the Welcome window
   (docs/images/windows-95/01-desktop-ami486.png in Machines.PCAT). It shut down cleanly from the
   Start menu. The installed disk is kept as a read-only backup in the PC/AT media folder
   (Backups/windows-95-ami486-desktop-2026-11-10.img, described in the README there).
   Its boot to the desktop is pinned by
   `PcAtInstalledDesktopBootTests.Windows95_InstalledDisk_OnAmi486Board_BootsToTheDesktop`
   (HardDisks/windows-95-ami486.img). Left: try it on the 386 board.
 - A card beyond VGA: the Cirrus Logic 5428, item 11.

### 7b. OS/2, tested in the RetroCore emulator (Ronny, 2026-11-10)

 - Install OS/2 from its own media in a visible RetroCore window, keep the installed disk as
   an image, and pin the boot to the desktop (or the command prompt for the 1.x versions)
   with a test that saves the screen and checks it.
 - Which versions and on which board: find each version's real requirements from IBM's own
   documents before choosing (not checked yet). OS/2 1.x is 286 protected mode; OS/2 2.x and
   Warp are 386 protected mode with paging, like Windows 95.
 - Media, 2026-11-10: OS/2 Warp 3 Blue Spine 8.200 English, CD edition, from archive.org
   item IBMOS2Warp3Collection: Media/CD/os2-warp3-blue-8200-en.iso and the two CD boot
   floppies Media/Disks/os2-warp3-cd-boot-disk0.img and os2-warp3-cd-boot-disk1.img (plain
   1.44 MB images). Warp 3 needs no product key. The floppy edition of the same release was
   not used: its Disks 2-15 are 1.84 MB XDF disks, a format the floppy model cannot present.
 - Where it stands (2026-11-10, 486 board, 16 MB, CD-ROM on): both boot floppies load and the
   installation program starts. It then stops with "SYS0318: Message file OSO001.MSG cannot
   be found for message 3175". 3175 is SYS3175, a program stopped by an access violation.
   OSO001.MSG is not a plain file on either floppy or on the CD (checked by walking the
   CD's whole directory, 1179 files, and the floppies' directory entries), and Disk 1's
   CONFIG.SYS points DPATH at the boot floppy only, so OS/2 cannot print the message text.
   The real fault is the access violation. The keys reach OS/2 (the keyboard answered an
   Echo and OS/2 read the key codes), but that error screen does not react to them: Down
   then Enter on "Display register information" changes nothing (measured 2026-11-10).
 - The CD drivers work: the headless test Os2Warp3_Cd_OnAmi486Board_TheCdDriversTalkToTheDrive
   (PcAtOtherOsBootTests.cs) records the drive getting IDENTIFY, IDENTIFY PACKET, then TEST
   UNIT READY, REQUEST SENSE, INQUIRY, MODE SENSE, MODE SELECT, READ CAPACITY and many READ(10)
   packets.
 - SYS3175 FIXED 2026-11-10: a watcher in that test (tests/UserFaultWatcher.cs) caught the
   one level-3 fault, a far CALL through a call gate to a level-2 code segment whose present
   bit was clear. OS/2 loads such segments in its segment-not-present handler; the CPU raised
   general protection instead (CallGate.cs; i486 PRM section 9.9.11). Now the installer runs
   on to "The existing partition table on your hard disk was created by an earlier version of
   the operating system ... Insert the Installation Diskette in drive A. Press the Enter key."
 - Keys FIXED 2026-11-10: the install screens ignored every key. OS/2's keyboard driver sends
   AD (keyboard off) before each keyboard command; the 8042 model left the keyboard off, so the
   answer came only after a time-out and the driver lost step. The IBM AT 8042 ROM clears
   that bit on a byte for the keyboard (ROM 0204-0209). Fixed in I8042Controller.cs.
 - Installed 2026-11-11 in the visible window; the disk is kept as HardDisks/os2-warp3.img in
   the PC/AT media folder and boots to the Workplace Shell desktop with IBM's VGA BIOS.
   Ctrl+Alt+Del restarts it (`Os2Warp3_Desktop_CtrlAltDelRestartsTheMachine`). The install's
   own shutdown program completes the shutdown on that disk, with and without the Workplace
   Shell (`PcAtOs2ShutdownDiagnosticTests`); the one beep on OK at the end of the install is a
   BUGS.md row, not reproduced.
 - Its boot to the desktop is pinned by
   `PcAtInstalledDesktopBootTests.Os2Warp3_InstalledDisk_OnAmi486Board_BootsToTheDesktop`.
   Left: the install beep (BUGS.md), and which other OS/2 versions to try (their requirements
   from IBM's documents first).
 - A breakpoint on OS/2's general-protection handler is no use for finding the fault: the
   kernel takes such faults on purpose (it pops stale selectors, e.g. a pop fs of an empty
   GDT slot, and repairs them in the handler).

### 8. The 8086 XT

 - MINIX's 1.44 MB floppy cannot run there (its RAM disk needs 1440 KB; the XT has 640 KB).
 - Hard-disk boot does not complete even for DOS (PC/XT TODO.md). Needed before any OS
   can boot from a hard disk there.

### 9. Exact cycle counts (low priority, Ronny 2026-11-09)

"Dont go crazy getting all instructions cycle exact, that is a low pri job we can continue
forever." Done so far: the 386 and 486 counts from Intel's manuals, the taken-branch counts
and the REP counts (start plus each repetition) on the 286, 386 and 486. Left:

 - The run-time parts of a count are charged: per bit, protected mode, and the taken and REP
    counts of the 8086 and 80186 (BUGS.md "Intel x86, the run-time parts of a cycle count are not charged").
    Then the SingleStepTests 286 and 386 reports again, per instruction: how to sort exact,
    close and far is Ronny's to decide once the numbers are there (his question of 2026-11-09).
 - A REP string instruction cannot be interrupted between repetitions (BUGS.md row). Ronny
   chose one repetition per step (2026-11-09) and the design is settled: the handler does one
   repetition and puts the instruction pointer back on the first prefix byte while more remain
   (a RepeatPending flag in CpuState8086), an interrupt between repetitions clears the flag so
   the instruction restarts after IRET, the first step pays the start cost and each later step
   one repetition, the breakpoint check is skipped on later repetitions, the PC/AT and
   PC/XT run loops count an instruction only when its last repetition is done (so a
   debugger step runs the whole REP), and the SingleStepTests harnesses and cycle reports step
   until the REP case ends (the recorded final state is after the whole instruction: 386 A4
   case 3 goes from ECX 1E to 0). MAME does the same at its time-slice ends (i86.cpp
   m_prev_ip, i386ops.hxx m_prev_eip). Check before and after: the 286 and 386 reference-data
   pass rates, the cycle reports, the CPU benchmark and the OS boots.

### 10. A sound card (Ronny, 2026-11-10: after the CPU, before the graphics card)

Researched 2026-11-10 (driver lists read from the install media on disk). There is no PC sound
chip yet; the shared mixer (`ISoundChip`, `SoundMixer`, `AudioPump`) carries sound to the host and
is reused. Steps, in Ronny's order:
 1. The AdLib card: the Yamaha YM3812 (OPL2) FM music chip at ports 388h/389h, from the YM3812
    Application Manual (catalog LSI-2438124, June 1994, on the Internet Archive as
    "YamahaYM3812ApplicationManual"). The chip lives in the new package `RetroCore.Chips.Yamaha`.
    Done 2026-11-12: the registers, the two timers, the status byte and the IRQ pin (tests
    `YM3812TimerTests`), and the melody sound: phase generator, the two ROMs, envelope
    generator, the four waves, key scale level, feedback, FM and parallel connection, vibrato,
    tremolo, the output format of p.22 and the push to the mixer (tests `YM3812SoundTests`; the
    envelope is held to the manual's Table 3-6 times on 19 rows), rhythm mode and composite
    sine speech mode (tests `YM3812RhythmTests`), and the card on the PC/AT boards: since 2026-11-16 the ISA card `adlib`
    (`AdLibCard`, in `RetroCore.Devices.Isa`; fitted with `--isaN=adlib` or the Cards tab) at ports 388h/389h
    with no jumpers and no interrupt, the chip clocked at
    3.579545 MHz / 72 (tests `PcAtAdLibCardTests`, which run the AdLib programming guide's
    detection sequence through the machine's ports; open points in the BUGS row "AdLib card on
    the PC/AT boards"). The chip is clocked every sample period and does not sleep (Ronny decided 2026-11-17: no sleep, exact every sample). Left: hearing it under Windows 3.11 with the "Ad Lib" driver. The two ROMs come from photographs of the chip's die (Olli Niemitalo and Matthew
    Gambrell, "OPLx decapsulated"); what the manual leaves open is in the BUGS row "Yamaha
    YM3812, what the Application Manual leaves open". Windows 3.11 ("Ad Lib") and Windows 95
    ("Ad Lib Compatible (OPL2)") have drivers in the box; OS/2 Warp 3 does not.
 2. The Sound Blaster 2.0 on top, running Creative's own DSP program (Ronny, 2026-11-12: run
    the real firmware, not a model of it). The DSP is an 8051 microcontroller (12 MHz) with
    Creative's program in a 4 KB mask ROM. Sources:
     - The program: DSP 2.02, as an 8051 assembly listing by Eric Schlaepfer (TubeTime), read
       from a real chip; it assembles with as31 to the original bytes (github.com/schlae/
       sb-firmware, sbv202.asm). Assembled here 2026-11-12: 4096 bytes, CRC32 001AD348,
       SHA-1 b3a03c38395af16a1885e30c272bf8ac8c44f7b8; reset jumps to 03CBh, command E1h
       answers 2, 2, and "COPYRIGHT(C) CREATIVE TECHNOLOGY PTE. LTD. (1991)" is at AA4h. It is
       Creative's code, so it is not in the repository: the machine takes it through a ROM
       slot, like the BIOS.
     - The board around the 8051: the DSP pin table and the firmware description in
       github.com/schlae/snark-barker (Sb202Spec.md, and SnarkBarker.pdf, the schematic of an
       SB 1.0 copy; CC BY-SA 4.0): P1 drives the 8-bit DAC; P3.2 IREQUEST#, P3.3 DSP_BUSY,
       P3.4 DMA_EN#, P3.5 DREQUEST; P2.0 mute, P2.5 the microphone comparator, P2.6 DAV_PC and
       P2.7 DAV_DSP; MOVX reads and writes the two one-byte mailboxes; the sample clock is
       timer 0 in mode 2 at 1 MHz.
     - The 8051: Intel's MCS-51 Microcontroller Family User's Manual (272383-002, February
       1994). No SingleStepTests set exists for it.
     - The PC side (ports 2x6h reset, 2xAh read data, 2xCh command and busy, 2xEh data waiting
       and interrupt acknowledge, IRQ, DMA channel 1): Creative's "Sound Blaster Series
       Hardware Programming Guide" (1993-1996), chapter 2 and appendix A.
    Steps:
     a. A new CPU package, RetroCore.CPU.MCS51: the full instruction set, the special function
        registers, timers 0 and 1, the interrupt system, the serial port (the MIDI port), the
        four ports as pins, MOVX to external data through the machine, 12 clocks a machine
        cycle. Tests from the manual's instruction pages.
     b. The card in a new package, RetroCore.Chips.Creative: the 8051 plus the board logic,
        the ROM slot `sbdsp`, the DAC to the mixer, IRQ and DMA through the PC/AT
        (`IDmaPeripheral`, any 8-bit channel: tests `PcAtDmaPeripheralTests`). Tests: the
        guide's reset (AAh), version (2.02) and a DMA block played into the mixer, run by the
        real program.
     c. The machine option on the PC/AT boards (220h or 240h, IRQ 7 (the factory setting, Creative/Tandy faxback 03162; 2, 3 and 5 by jumper), DMA 1, the YM3812 at
        2x8h and 388h), then Windows 3.11 ("Sound Blaster 1.5"), Windows 95 and OS/2
        (SBD2.SYS) drivers.
    Done 2026-11-16 (steps b and c up to the drivers): the card is `SoundBlaster20` in
    RetroCore.Chips.Creative, ISA card `sb20` in the PC/AT card list (`--isaN=sb20`); its ROM
    slot is `sb20.dsp`, file `sbv202.bin`, found in the shared card ROM folder
    (machines folder, IsaCards/ROMs, and folders under it) or the machine's ROMs folder, and
    built by `src/eng/scripts/build-sb-dsp-rom.ps1`. The board wiring is read from the Snark
    Barker board file. The real program answers reset (AAh), version (2, 2), identification
    and forced interrupt, and plays a DMA block through the PC/AT's 8237 onto the DAC with
    IRQ 7 at the end (explicit tests `SoundBlaster20DspProgramTests`,
    `PcAtSoundBlasterDspProgramTests`; wiring tests `SoundBlaster20BoardTests`). Timer 2 was not
    needed. The card is not in the default card list, and it cannot be fitted together with the
    AdLib card (both answer at 388h; the one in the higher slot is left out).
    Done 2026-11-18: Windows 3.11 plays through the card with its own "Creative Labs Sound
    Blaster 1.5" driver (SNDBLST2.DRV and VSBD.386 from disks 4 and 5, 220h, IRQ 7): the start
    sound CHIMES.WAV comes out of the DAC at the driver's time constant D3h (22 222 Hz) for the
    file's length (explicit test `PcAtWin311SoundBlasterTests`; the recording is saved as
    Recordings/win311-sb20-chimes.wav in the PC/AT machine folder). The driver's setup dialog
    marks no port or interrupt until SYSTEM.INI names them and its buttons are not on the Tab
    path, so the test clicks them with the serial mouse. Also done: the microphone comparator
    (recording, command 20h tested with the real program), the MIDI port (commands 30h and 38h
    tested), the empty C/MS sockets, and the factory IRQ 7 read from the 1.5 manual.
    2026-11-18, Windows 95 and OS/2 Warp 3 (explicit tests `PcAtWin95SoundBlasterTests` and
    `PcAtOs2SoundBlasterTests`): Windows 95's Add New Hardware finds the card and copies its
    driver (MSSBLST.DRV / MSSBLST.VXD) from the CD; its DSP reset works since the CS4031 board
    times ISA I/O cycles (2026-11-18), and since 2026-11-19 the test restarts Windows from the
    Start menu (the wizard does not ask) and hears the start sound at 22 222 Hz for about 5.5
    seconds, saved as Recordings/win95-sb20-start.wav: the Windows 95 test passes. OS/2's
    Selective Install puts in multimedia support from the CD (with IBMIDECD.FLT added to
    CONFIG.SYS so OS/2 sees the CD drive), and after the restart its Sound Blaster driver plays
    a sound through the card: the OS/2 test passes since 2026-11-18 and saves the sound as
    Recordings/os2-sb20-start.wav in the PC/AT machine folder.
    Left: which sound OS/2 plays and at what rate (exact steps in TODO
    item 4), and the open BUGS rows "Sound Blaster 2.0 ...".
 3. Grow it into a Sound Blaster 16: YMF262 (OPL3), the CT1745 mixer, the MPU-401 MIDI port at
    330h, and 16-bit DMA on channel 5. The 8237 has no 16-bit data path yet (one byte a transfer
    on channels 5-7), so that comes first.
Stereo needs the mixer to take a stereo push, or one source per side.

### 11. Cirrus Logic CL-GD5428 graphics card (Ronny, 2026-11-10: wanted, after sound)

Today's IBM VGA stops at 640x480 in 16 colours. The CL-GD5428 (ISA or VESA local bus, 1-2 MB)
gives 1024x768 in 256 colours and 800x600 in 65 536 colours with 1 MB, 1280x1024 in 256 colours
with 2 MB, and has drivers in the box of Windows 3.11, Windows 95 and OS/2 Warp 3. Built from the
CL-GD542X Technical Reference Manual (bitsavers), with its real video BIOS ROM. Work: the extended
sequencer and graphics registers, memory banking, the 64x64 hardware pointer, the linear frame
buffer, and the drawing engine (blitter). Not the VESA BIOS calls answered in C#: the "Phase 2"
in architecture/vga-port.md and Machines.PCAT TODO.md proposes that, which would replace the BIOS
with host code; a real card's ROM is run instead.

### 12. A printer port (LPT1) on every PC/XT and PC/AT board, and printers behind it (Ronny, 2026-11-11)

No PC board has a parallel port today (no device at 378h/3BCh/278h in `Machines.PCAT`), so no OS
can print. Wanted: LPT1 on every XT and AT board, and a choice of what is plugged into it.

 1. The port itself: the IBM Parallel Printer Adapter, built from the IBM PC AT Technical Reference
    (section "Parallel Printer Adapter"): the data, status and control registers, the strobe and
    acknowledge handshake, busy, paper-out and select, and the interrupt on IRQ 7. Base 378h on the
    AT boards (3BCh on the XT's monochrome card) so the BIOS finds it at power-on, puts it in its
    table at 40:08 and DOS calls it LPT1. A machine setting picks the base, as a dropdown.
 2. What is plugged in, a machine setting with one field per choice (dropdown, CLI flag, ini key
    and help line, per the runtime-option rule):
     - nothing: the status reads "not selected", the way a port with no printer reads;
     - a file: every byte the guest sends, unchanged, appended to a file chosen in the setting;
     - a network printer: the bytes go to a host and port over TCP (port 9100 is what HP network
       printers take raw jobs on), so a real printer prints;
     - an HP LaserJet II: an emulated printer that reads the PCL 4 printer language the guest's
       LaserJet II driver sends and turns each page into a PDF page. This is the main one: a
       LaserJet II driver is believed to be in the box of DOS programs, Windows 3.11, Windows 95
       and OS/2 Warp 3 (NOT CHECKED YET: read the driver lists on the install media first, the
       way item 10 did for sound).
 3. The LaserJet II itself, from HP's LaserJet II / PCL 4 technical reference (search bitsavers
    and HP's archive): the page at 300 dots per inch, the cursor moves, the built-in fonts
    (Courier, Line Printer) and their character sets, soft fonts the driver downloads, and raster
    graphics. Each page is drawn as the printer would (a 300 dpi page), then written into the
    PDF. Its output also shows in the app's printer window.
 4. Reuse what exists: `IPrinterMachine` / `IPrinterDevice` and `PrinterPdf` in
    `Emulation.Abstractions/src/Printing`, and the app's `PrinterWindow`, which the C64 and the
    Commodore LCD already use. The port and the printers go in a shared package, not in the PC/AT
    machine, so any machine with a Centronics port can use them.
 5. Tests: a byte-exact capture of DOS `COPY file LPT1` to a file; the BIOS printer call (INT 17h)
    status bits for each choice; PCL test files rendered to PDF pages compared against expected
    page images; and a visible run where Windows 3.11 prints a page to the LaserJet II.

## Where things are

 - Boot tests: `src/Machines/IbmPc/RetroCore.Machines.PCAT/tests/PcAtMinixBootTests.cs`,
   `PcAtOtherOsBootTests.cs`, `PcAtXenixDiagnosticTests.cs` (all Explicit).
 - Disk images: the PC/AT media folders under the RetroCore machine media root
   (`Machines/PCAT/Media/Disks` and `HardDisks`), not in the repository.
 - Machine TODO: `src/Machines/IbmPc/RetroCore.Machines.PCAT/TODO.md`, section "Next work".
