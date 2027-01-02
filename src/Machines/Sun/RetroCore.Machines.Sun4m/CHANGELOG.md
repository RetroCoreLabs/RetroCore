# Changelog — RetroCore.Machines.Sun4m

## Unreleased

### Added: free ROMs for the OpenBIOS machine

- `sun4m` names OpenBIOS and the ROM of its graphics card as free files that can be fetched. The card's ROM is a ROM slot
  of its own now (`cgthree`), so the ROM window and `machine.rom` show whether it is there.

### Added: registers in the chip tools

- The chip tools show every register of the board's chips with its name, its whole width and its bits.

### Changed: the generated code is an option of the CPU

- The option `jit` sets `CpuOptions.Jit` of the CPU. Where the CPU cannot run generated code although it is asked for,
  `RunsAs.Why` has one line that says so, and the host shows it.

### Changed: the SPARCstation LX and Classic do every memory access over the bus

- Fetches, loads, stores, the table walks of the MMU and the IOMMU and the DMA of the SBus devices call the bus, watched
  or not. Table walks and DMA have a bus space of their own.
- The caches, the memory and the MMU behind the bus take less host work. What the bus tells, the clocks and the results
  are the same.

### Fixed: writing to memory from outside the program

- SPARCstation 4 and 5: a write that came over the bus from outside the machine, such as a host that loads a file into
  memory, stopped with an exception unless the instruction that ran last was a store. It now stores its bytes and
  nothing else, as a write of the debugger does.
- On all models a debugger write to an address where no chip answers, or where the chip refuses a byte, is lost. The
  SPARCstation 10 and 20 gave an exception; the others put it into the fault status register, as if the program had
  made a failed store.

### Fixed: a data breakpoint on a physical address (`phys:`) stops the CPU

- It was taken and never hit. The bus did not tell of the accesses to its memory spaces, and the machines took main
  memory straight while only a breakpoint watched.
- It also stops at a load or store the data cache answers. The bus does not tell of that one, so a trace of the bus
  still shows only what passed over it.
- SPARCstation 4 and 5: when the debugger looks up an address, its reads of the page tables no longer show on the bus.

### Added: the SPARCstation 10 and 20 run generated code

- On x86-64 Linux the CPU turns the SPARC instructions it runs often into x86-64 code. The machine runs exactly as
  before, clock for clock. The option `jit` (`--jit=false`) switches it off.
- On x86-64 Windows it is off until it has been tried there; `--jit=true` switches it on. On other computers the option
  changes nothing.

### Added: sound on the LX, SPARCstation 10 and 20

- The DBRI plays and records from memory, and the CS4215 codec turns it into sound in every rate and format it has.
  The codec's microphone and line input take the host's sound inputs.
- The codec's setting for its data output was read the wrong way round, so it never answered SunOS: the first
  `cat > /dev/audio` said "Unable to communicate with speakerbox".
- The second one stopped the emulated machine: the long pipes were not built.

### Fixed: the SPARCstation 10 and 20 have a mouse

- The mouse was not connected, so SunView had no pointer. It is on channel B of the keyboard serial chip, as on the
  LX and the SPARCstation 5. Click in the screen to give it to the machine.

### Added: the SPARCstation 10 and 20 have a screen

- A new machine has a TurboGX+ card (Sun 501-2253, ROM `sunw,501-2253.bin`) in SBus slot 0, and its boot PROM
  draws on it. The real machines have a cgfourteen, which is not built; the card is the standard until it is.
- `slot0=empty` takes the card out, and the text comes on Terminal 1 (ttya) as before.

### Added: a screen card in every free SBus slot

- The settings `slot0` to `slot3` put a TurboGX+ or a cgthree in a slot or leave it empty. Every card is a screen of
  its own with its own tab, beside the screen on the board of the LX and the SPARCstation 4.
- The option `display` of the SPARCstation 10 and 20 is gone. A saved setup that has it starts with the standard card,
  and the log says that the line is left out; the disks and the network stay.

### Added: help for every SPARCstation

- First start, disks, installation of SunOS, network and problems (`machine.help`, or ? in the window). The LX had it
  before without the network.

### Fixed: the debugger writes memory on the SPARCstation 4 and 5

- A write by the debugger stopped with an exception unless the last instruction was a store. It now changes the one
  byte, and leaves the memory's parity and data lines alone.
- All models: a debugger write reaches the lines the caches hold. Before, the program went on with the old data or
  instruction until the line left the cache.
- SPARCstation 10 and 20: the debugger's memory view and disassembly show what the program stored while it is still
  in the data cache only. Before, they showed the old bytes from memory.

### Added: a TAP card and a TCP link in the network setting, and a word when the network is not there

- Configure, Ports, `net`: "Network card made on Linux (tap)" with the name of the card, and "Connect to another
  emulator (tcp)" with the computer and the port. `listen`, `hub` and `udp` have fields for their port and group too.
- The window shows the network given on the command line with `--net`.
- When the card does not exist, the machine starts without a network and a red line says so, with the commands that
  make the card. Before, the options after `net` were skipped and the message was gone at once.

### Added: windows and the network in SunOS 4.1.4 on the LX

- SunView and OpenWindows run on the GX: lines, triangles and quadrilaterals, the transformation part of the TEC,
  the vertical blanking interrupt and the hardware cursor are built, and copies reach the memory below the picture.
- The mouse: the machine sees at what speed the mouse sends, and the middle button arrives.
- telnet, ftp and finger both ways: the LANCE sees a descriptor filled just before a transmit, gives the host a frame
  without its check bytes, takes frames at the speed of the cable, and is looked at every millisecond.
- A table walk of the MMU writes the memory and leaves a line in the cache as it was.

### Added: a new empty disk made in the program, and a guide to install SunOS

- The Disks window has "New disk..." on targets 0 to 5: SUN2.1G, a drive the `format` of SunOS 4.1.4 knows by that
  name. `machine.newdisk scsi0 --unit=3 --size SUN2.1G <name>` does the same.
- `INSTALL-SUNOS.md`, one folder up: from the ROM files to the first login, for the Sun-4c and the Sun-4m.

### Fixed: the LX, SS5 and SS4 write their settings to the file while they run

- About a second after a change, as the SS10 and SS20 already did. Before, only an orderly stop wrote them, so a
  crash of the program lost a `setenv`.

### Added: the SPARCstation 10 and 20 start SunOS 4.1.4 from their disk

- The disk SunOS was installed on with the LX starts on both to a login, and again after `halt` without a
  repair (`Sun4mSunOsFromDiskTests`, on request only). They have no screen yet: the text is on Terminal 1
  (ttya), the keyboard is the Sun keyboard.
- With the MMU's no-fault bit set, a fault stops an instruction only where the SuperSPARC manual says so.
  SunOS sets the bit to save register windows, and stopped there before.

### Added: the SPARCstation 4 has its screen and starts SunOS 4.1.4 from its disk

- The TCX on the SS4's board (`SunTcx`): 1152x900 in 256 colours, with its drawing spaces, colour chip and clock
  chip. The self test in the machine's own ROM passes, and SunOS finds it as `tcx0`.
- The disk SunOS was installed on with the LX starts on the SS4 to a login, and again after `halt` without a
  repair (`Sun4mSunOsFromDiskTests`, on request only).

### Added: the SPARCstation 5 starts SunOS 4.1.4 from its disk

- The disk SunOS was installed on with the LX starts on the SS5 too, to a login on the TurboGX+ screen, and
  again after `halt` without a repair (`Sun4mSunOsFromDiskTests`, on request only). A new machine tries the
  network first, as its ROM does: Stop-A and `setenv diag-switch? false`, once.
- The SBus runs at 21.25 MHz on the SS5 and 22 MHz on the SS4, from the jumpers of the real boards. Before, the
  ROM warned about the system clock and SunOS did not find the printer port.
- About three times as fast in SunOS: a call no longer reads memory for the debugger.

### Added: the SS5 has the registers of its sound chip

- The CS4231 codec and its DMA controller answer at SBus slot 4, 0xC000000 (`SunApcAudio`, `Cs4231Codec`), so
  SunOS can look for them. No sound yet: a program that switches playback on gets a line in the log.

### Fixed: the LX, SS5 and SS4 remember their settings, and the LX screen scrolls

- What `setenv` changes is still there at the next start, as on a real machine: the NVRAM is kept in a file for
  each model. After `setenv diag-switch? false` the LX starts SunOS from its disk by itself.
- The GX copies rectangles (its BLIT command). The PROM needs it to scroll; before, the machine stopped with a
  message at the bottom of the screen.
- SS10 and SS20: a device that reads or writes memory the processor has in its caches no longer stops the
  emulator; both see the same data.

### Fixed: SS10 and SS20: a device that reads or writes an address where nothing is no longer stops the emulator

- The device gets an SBus error, as a real one does: the SCSI and the Ethernet set the error bit of their DMA,
  the LANCE sets MERR and switches its receiver and transmitter off, the DBRI sets MRR and stops until the
  system starts it again. The log says once what happened. This also holds for the LX, SS4 and SS5 Ethernet.
- A store through the SuperSPARC's store buffer that fails takes the data store error, trap 0x2B, and the buffer
  keeps the store for the system to look at.
- The SuperSPARC's second addresses of its fault registers and its self test space are there.

### Added: the SS10 and SS20 pass the whole power-on self test of their boot PROM

- The self test runs on every start with `diag-switch?` true. The first start sets it, because the NVRAM is
  empty; a real machine with an empty clock battery prints the same three lines. The run used to stop at the
  first test of the TLB. Now every test it runs passes, and the machine comes to `ok`.
- Built for it: the SuperSPARC's TLB with its test space, probe and demap; its floating-point unit; the check
  bits, error and fault registers of the memory; the bridge's IOMMU TLB registers and its record of failed
  stores; the interrupt registers of processors 1 to 3; the DMA2's ID register.
- An access the SuperSPARC does not allow in an alternate space takes the trap of the real chip. One the manual
  does not describe goes on and leaves a line in the log. Neither ends the run any more.
- A load or a store by the processor where nothing is built gets the time-out or bus error the PROM's tests
  expect, in place of a stop. DVMA to such a place still stops the run.

### Fixed: the SS10 and SS20 wait for their boot PROM and their counters

- An instruction from the boot PROM takes four byte cycles on the SBus and a counter read 19 SBus clocks, as on
  the LX and SS5. The SBus of the SS10 runs at 20 MHz, that of the SS20 at 25 MHz (the real machines' device
  trees); both had 25 MHz.

### Added: the SS10 and SS20 come to their `ok` prompt

- L1-A stops the PROM's network start. With the console on ttya (`ttya io`) a BREAK does too: the serial
  chip now has a break on its receive line (`Z8530SCC.SetReceiveBreak`).
- The counters of processors 1 to 3 are there, as in the device trees of the real machines. A second start
  with the saved settings and `diag-switch?` false comes to `ok`. With `diag-switch?` true, which the first
  start sets, the power-on self test still stops at the SuperSPARC's TLB diagnostic space, which is not built.

### Fixed: the SS10 and SS20 find their empty SBus slots and print their banner

- A load from an empty card slot ends as an SBus time-out: the SuperSPARC takes a data access exception with
  the TO bit in its fault status register. Before, the run stopped there. Both PROMs now print "Nothing there"
  for slots 0 to 3, their banner on ttya, and test memory; then they wait for the network.
- SS20: the PROM resets the DBRI by writing FFFFFFFF to its register 0. That is a soft reset, whatever the
  reserved bits; before, the run stopped there.

### Changed: the SS5 and SS4 count the microSPARC-II's own clocks

- Every instruction cost one clock. Now the clocks come from Table 5 of the User's Manual, with folded
  branches while the BF bit of the processor control register is on, the interlocks, and the waits on
  the floating-point queue. Floating-point operations take the typical count of Table 7, an assumption.

### Changed: the cgthree of the OpenBIOS board has Sun's registers

- The board still draws 1024x768, the size the card driver of OpenBIOS maps, and starts with the
  picture on, as that driver does not turn it on.

### Fixed: the chips and the program count the same time

- LX, Classic, SS4 and SS5: the clocks the processor waits for the boot PROM and the counter/timers are
  now in its own count. The program sizes a frame by that count, so while a machine ran from its PROM
  the program ran it many times too far: on the LX the clock chip moved 33 seconds in 2.5.
- SS10 and SS20: the run loop gives the chips the clocks the processor says an instruction took, not one
  tick per instruction. Today both are the same number, because the SuperSPARC has no clock table yet.
- `CpuClockHz` is the clock of the model that was built. `new Sun4mMachine("ss10")` said 85 MHz.

### Fixed: keys typed faster than the machine reads them are no longer lost

- The keyboard now waits for room in the serial chip and sends its bytes in order. Before, the
  bytes after the first 17 were lost: "banner" and Return typed in one go lost the Return.

### One SPARCstation 5

- `Sun4mSs5Machine` (`sun4m-ss5`) is the only SPARCstation 5. The entry `sun4m` is now "Sun-4m with
  OpenBIOS": it takes `openbios-sparc32` and says so when that file is missing. Before, it took
  `ss5.bin` first, which halts on that board after 92 instructions.
- `new Sun4mMachine(configId)` takes `openbios`, `ss10` and `ss20`. For `ss5`, `ss4`, `lx` and `classic` it
  throws and names the class to use.

### The SPARCclassic runs on the board it has

- `Sun4mClassicMachine` is built on the LX's board, `Sun4mMicroSparcMachine`, without the LX's GX
  and DBRI. Before, it was the general `Sun4mMachine` and ran the SPARCstation 5's PROM, which halted
  after 92 instructions.
- It needs its own PROM, `classic.bin`, and takes no other in its place. No dump has been found.
- It has no screen until the CG3 is built; the console is ttya.
- The LX, Classic, SS4 and SS5 report a missing PROM, so the program shows which file is missing.
  Before, the screen stayed black without a word.

### The SPARCstation 4 PROM reaches ok, and the SPARC machines can be debugged

- `ss4.bin` reaches ok after 223.8 M instructions, through "Level 15 Interrupt": its write to the
  TCX card, which is not built, times out. Before, it never left its level 15 handler, because the
  89C105 kept level 15 up after a write of the IC bit; and it stopped at a read of the MFAR that is
  now settled (the fetch's own table walk comes before the fetch).
- A breakpoint stops the LX, SS4, SS5, SS10, SS20 and Classic, and their chips stand still with the
  CPU. Step over and step out work on SPARC code.
- SS4 and SS5: `mmu.status`, `mmu.map`, `mmu.translate` and the debugger's "MMU" group show the
  TLB, the fault registers and the last requests to memory, and change none of them.
- The LX, SS10, SS20 and Classic have the same: the LX shows its TLB, the others the pages that the
  tables of the current context map.
- LX: reading memory in the debugger changed how long the next instruction took, because the
  debugger's table walk counted as the last request to memory. It no longer does.
- Step out of a trap handler stops where the handler returns to.
- The text for the SS10 and SS20 said their picture comes from a TCX. Their PROMs name the cgfourteen,
  which is not built.

### Tests: the No Fault measurement runs on the SS5 board model

- `SS5_SunPromToOk_NeverSetsNoFault` built the general `Sun4mMachine`, on which `ss5.bin` halts
  after 92 instructions, so it never measured anything. It now builds `Sun4mSs5Machine`, and
  `MicroSparc2Mmu` counts what it reads (`NoFaultWrites`, `FaultsWhileNoFault`). Measured: ok after
  about 704 M instructions, NF never set.
- The run to ok (Stop-A when the network boot retries) is in one place, `Sun4mSs5PromRun`.

### Fixed: the PROMs are found on Linux

- The Sun-4m machines looked for their PROMs in `Machines/Sun4m/Roms`. Every other machine, and
  the folder the programs make, has `ROMs`. Windows takes the two names as one folder; Linux does
  not, so no PROM was ever found there. The machines now name `ROMs`.

### Changed — the SS5 PROM reaches ok

- `SunProm_ReachesOkPrompt_OnTheSs5Board` now does what an owner does once the network boot
  retries with no network attached ("Timeout waiting for ARP/RARP packet"): it presses Stop-A
  (L1-A) on the Sun keyboard. `ss5.bin` is then at ok on ttya, 704 M instructions from power-on,
  about 1 minute. The ss4 case is red: `ss4.bin` stops reading the memory
  fault address register, where the order of two requests is not given by the manual.
- The SS5 diagnostic takes SS5_MODEL=ss4, and its stop dump shows l0 to l3.

### Changed — the SS5 boots to the network boot: CPU and DMA lookups keep to their own TLB entries

- On the SS5 the microSPARC-II MMU (Chips.Sun `MicroSparc2Mmu`) keeps CPU page table entries and
  IOMMU entries in one 64-entry TLB. A CPU lookup now passes over an entry with the IO bit, and a
  DVMA lookup passes over one without it. An ASSUMPTION: the manual has no single sentence for it; it is read from pages 67, 75, 76, 94 and
  Figure 5.8. Before, both cases stopped the run; the SS5 PROM stopped at 368 M instructions on
  VA 0xFFED9052, which its CPU page table and its IOPTE both map to physical page 0x01FAC000.
- Measured: banner, the 32 MB memory test, "Initializing 32 megs", then the network boot
  ("Timeout waiting for ARP/RARP packet", no network attached) within 3 G instructions.
- Tests: `CpuAndDvmaLookups_PassOverTheOtherKindOfEntry_ForTheSameAddress`, and
  `ADvmaLookupMeetingACpuPteForItsAddress_WalksTheIoTable` in place of the test that pinned the
  stop; both fail on the old code. The SS5 diagnostic gains SS5_STOP_DUMP (the last
  instructions, every TLB entry, and the CPU table walk for SS5_WALK_VA).

### Fixed — the TLB Replacement Counter counts every CPU clock

- The MMU's TLB Replacement Counter, whose value is the entry a miss replaces, counts CPU
  clocks (TMS390S10 guide 4.0.2.1 and 4.0.5.6; microSPARC-II manual pages 65 and 89). On the
  LX and the SS5 it counted only the CPU's own instruction cycles and left out the clocks the
  CPU waits: boot PROM byte cycles, counter/timer reads and, on the LX, memory reads. It now
  reads the scheduler's count, which takes them in.
- Test: `TlbReplacementCounter_CountsTheClocksTheCpuWaits`, a loop run from the boot PROM
  (89,089 clocks pass in 1,001 instructions); it fails with the old count.

### Fixed — the LX's ESP counts at the 40 MHz its PROM gives

- The LX built its ESP at the board's old default of 10 MHz. Its own PROM gives the esp node
  a clock-frequency of 40 MHz (0x02625A00, read with `.attributes`), and the SunOS 4.1.4
  driver sets the selection timeout from it: CCF 0 and STIMREG 153 for 250 ms. Counting at
  10 MHz, every selection of an empty SCSI ID took about one second, four times too long, and
  the kernel's probe of the empty IDs took 638 M instructions of every boot. It now takes
  160 M, and the configured disk reaches `lxsun login:` 2,536,767,488 instructions after
  `boot`, its fsck reboot included, instead of 3,519,873,024 (measured 2026-11-04).
- `Sun4mDma2` takes the ESP clock as a constructor value. The SS5 and SS4 still pass 10 MHz:
  their PROM does not reach ok, so their attribute is not read.
- Test: `EspSelectionTimeout_TakesTheTimeTheDriverAskedFor_AtThePromsClock`, the driver's
  register values and the interrupt timed in scheduler clocks; it fails at 10 MHz.

### Added — memory read time on the LX

- A main memory read the caches do not answer, a line fill or an uncached 8-byte read, now
  holds the CPU for 4 clocks in DRAM page mode and 9 otherwise (TMS390S10 guide, "Memory
  Access Latencies"; page mode when PA bits 26:12 match the last request, 4.0.13). Stores
  cost nothing, as the guide says for write misses. Before, such reads took no time.
- Fixed by it: after a typed `reset` the PROM timed 5000 passes of a loop, run from RAM
  without the instruction cache, against the MK48T08 seconds. They took 0.22 emulated
  seconds, the PROM saw no tick, printed "Starting real time clock..." and set the date back
  to 01-01-00. One pass now takes 14,869 clocks instead of 2,175, the seconds tick inside the
  check, and `LxProm_ReachesOkPrompt` checks the message is gone.
- Fixed by it too: SunOS 4.1.4 on the configured disk reboots once after fsck, and since the
  clock counts emulated seconds that second boot stopped after fsck, with "Starting real time
  clock" and "TOD clock not initialized". It now reaches `lxsun login:` again, 3,519,873,024
  instructions after `boot` (measured 2026-11-04); the ESP clock fix above brings that to
  2,536,767,488, inside what `LxSunOs_BootsToLoginAndRootShell` allows.
- The PROM reaches `ok` after 710,934,528 instructions instead of 1,204,813,824, because its
  waits are in emulated time. The SS5 and SS4 are not changed: their microSPARC-II is not the
  part the guide describes. The memory read time of the LX is still not counted.

### Fixed — the time-of-day clock counts emulated time

- The MK48T08 (and the MK48T02 of the Sun-4c) read the host clock on every read of a clock
  byte, so the guest's seconds ran at host speed whatever the CPU did, and two runs of the same
  boot took different paths (the LX PROM to `ok` took 728 M instructions once and 1.69 G another
  time). The chip now keeps its own counter chain, set from the host clock at power-on as a
  battery-kept clock would be, and counts the seconds the scheduler gives it at 1 Hz; READ,
  WRITE, STOP, the halt-start load and the WRITE transfer follow the ST M48T02 datasheet. The
  KS (kick start) bit, the MSB of the hours byte, stays out of the hour count (1987 Thomson
  Memory Data Book, MK48T02). The LX boot is the same every run: 1,204,813,824 instructions.
- Known: after a typed `reset` the LX PROM now prints "Starting real time clock..." and sets
  the date to 01-01-00: the PROM's clock check runs from its copy in RAM, fetched without the
  instruction cache, and the model charges those fetches no memory time.

### Changed — 2- and 4-byte device reads

- A halfword or word access that falls in one device goes to it in one call, where it went
  byte by byte before; a device without its own wide methods still gets the bytes, in address
  order. On the microSPARC an uncached halfword or word read of main memory is one 8-byte read
  of the doubleword (TMS390S10 Table 7.1, d.rd.8b) for the whole access, not one per byte.
- That 8-byte read now takes the doubleword from the DRAM bank in one step and drives all
  eight lanes of the memory data bus at once, where it made eight byte reads, each one
  checking for an empty bank and a bad word on its own. The bytes read and the lanes driven
  are the same. While any word could fail a parity check, every byte still goes through the
  byte path and its check. The real LX PROM reaches `ok` after the same 1,204,813,824
  instructions as before; Release time went from 68 and 69 s to 59, 60 and 67 s on a
  shared machine. Profile: that path went from 24 % to 7 % of the run.

### Fixed — emulated time on the 70, 85 and 110 MHz SPARCstation 5

- The scheduler counted emulated time as the tick count times a whole number of nanoseconds,
  so at 85 MHz (11.76 ns a tick, counted as 11) time ran 6.5 % slow against the CPU, at 70 MHz
  2 % and at 110 MHz 1 %; the SLAVIO counter/timers and the floppy timers ran slow with it.
  Time is now the tick count divided by the clock, exactly, and a clock-speed change no longer
  moves it. The SS5 boot-PROM wait for a byte cycle asks the scheduler for the time at a tick
  ahead instead of multiplying by the rounded tick length.

### Changed — chips sleep between the clocks that do work

- The device scheduler no longer calls every chip on every one of its clocks. A chip that
  implements `IWakeableDevice` (Abstractions) says after each call how many of its clocks
  pass before one does work; the scheduler skips them and hands them over in the next call,
  and a register access wakes the chip first. Each chip does exactly what it did clock by
  clock, proved by tests that run the same script both ways.
- Sleeping now: the 82072/82077 floppy controllers (between their polling and seek steps),
  the ESP SCSI board with its bus and targets (between their timer steps), the LANCE (while
  stopped, or between transmit polls while only the transmitter is on) and the Z8530 SCCs
  (between baud-rate generator zero counts and receive checks with something to look at).
- The SLAVIO counter/timers count any number of 500 ns steps in one call, worked out in one
  step instead of one loop turn per step, and sleep until the call that sees the next limit
  match; a register access wakes them first, so a read sees the count at the time of the read.
- With only the floppy controller sleeping, the LX PROM test `LxProm_ReachesOkPrompt` took
  4 min 30 s instead of 7 min 48 s for the same 724,566,016 instructions.

### Changed — the SBus and its cards

- `Sun4mSbus` holds the five SBus slots (PA[30:28] = 011 is slot 0, 111 is the board's own
  slot 4) and the seven interrupt levels. A level is a wired-OR line: it stays up while any
  slot pulls it, where before each source set or cleared the 89C105 bit on its own.
- An `ISbusCard` installs itself in its slot's window, drives its level and DVMA through the
  slot, and schedules itself, as a Dragon cartridge does. The LX's GX is `Sun4mGxCard` in
  slot 3, its DBRI with the CS4215 codec `Sun4mDbriCard` in slot 2. The 89C100 parallel port
  pulls level 2 through the SBus on the LX, SS5 and SS4.
### Fixed — the ESP SCSI timing (Sun-4c, Sun-4m) and the LANCE transmit poll (also the Sun-3)

- The ESP board clocked its NCR53C90 twice per input clock: once itself and once through the
  SCSI bus it sits on. Every ESP delay ran at double speed. The board now clocks the bus once,
  which clocks the ESP and each target once.
- The NCR53C90 shortened the selection timeout to one CCF unit, a shortcut kept from the legacy
  port. It now waits the data sheet's 8192 x STIMREG x CCF input clocks, so a probe of an empty
  SCSI ID takes the time it takes on the machine (Chips.Sun
  `SunESPBoardSelectionTimeoutTests`).
- The Am7990 sent a waiting transmit descriptor only on a TDMD demand. It now also polls the
  transmit ring every 1.6 ms while the transmitter is on (16000 ticks of its 10 MHz clock), as
  the Am7990 Technical Manual describes: "TDMD need not be set to transmit a packet".
### Changed — one 89C100 part for the LX and the SPARCstation 4 and 5

- `Sun4mDma2` holds the NCR89C100 and what is behind it: the ESP SCSI controller with its DMA2
  port, the LANCE with its DMA2 Ethernet channel (E-cache holds, interrupt and e_reset), and the
  parallel port, with their addresses, interrupt wiring, scheduling, reset and the SCSI disk
  slot. Each machine hands it its own DVMA path (the LX's SBus IOMMU, the microSPARC-II's IOMMU
  on the SS5). The LX and the SS5/SS4 build it instead of each carrying its own copy.
- The SS5 and SS4 gain the SCSI disk and CD-ROM slot (target 0 to 6) the LX had.
### Changed — one 89C105 part for the LX and the SPARCstation 4 and 5

- `Sun4mSlavio` holds the NCR89C105 and what is on it: both Z8530s, the NVRAM with the IDPROM,
  the 82077, the interrupt controller, the counter/timers, the SLAVIO registers, their interrupt
  wiring, the ttya/ttyb consoles, the Type-4 keyboard (`SunType4Keyboard`, Chips.Sun) and the
  serial mouse, and their scheduling. The LX and the SS5/SS4 build it instead of each carrying
  its own copy.
- The SS5 and SS4 gain the keyboard and mouse on SCC0 (they had none; the PROM's keyboard reset
  went unanswered).
- LX fix: interrupt bit 30 (ME) is the OR of the module error and the 89C105's power-fail
  output (NCR89C105 Figure 6-11). The LX let each set the bit on its own, so one going away
  cleared the other's request.

### Changed — every chip ticks at its own clock (all SPARC machines)

- The LX, SS5, SS4, the older `Sun4mMachine` variants and the Sun-4c LANCE and ESP no longer
  tick their chips at the CPU clock. Each chip is scheduled at the clock its `[Chip]` attribute
  declares: the Z8530s at 4.9152 MHz, the Am7990 at 10 MHz, the 82077 at 24 MHz (the 89C105's
  fpy_clk24 pin, "24 MHz clock for floppy"), the SLAVIO counter/timers at
  `SlavioTimer.CountRateHz` (one step every 500 ns). The ESP board is scheduled at the input
  clock it was built with (`SunESPBoard.ClockHz`).
- The SPARC CPU puts the cycles its timing model gives each instruction, interrupt trap entry,
  annulled slot and fetch fault on the shared `CpuBase` counters, as the other CPUs do. The
  counter took 1 per instruction, so a host that sizes its frames from it ran the LX for
  seconds of emulated time per frame and called it not responding.
- The Am7990 LANCE no longer takes a lock on every tick when no frame is queued (99 % of its
  tick time in the SS5 profile).
- The Z8530 raises its receive interrupt the moment a queued byte is in the FIFO for
  `QueueReceiveData` too, not only for `TryQueueReceiveData`; it used to wait for the FIFO
  poll, which runs once every thousand chip ticks.

### Added — the microSPARC-II IOMMU

- DVMA translation in `MicroSparc2Mmu.TranslateIo` (Chips.Sun), through the control space's
  IOCR and IBAR (`MicroSparc2ControlSpace.TranslateDvma`): the range check, the one-level IO
  walk at the IBAR (page 115, Table 31), IOPTEs loaded into the shared TLB with the IO bit, and
  an SBus error acknowledge for an invalid IOPTE, a write to a page with W clear or an address
  out of range (page 198).
- The SS5's ESP and DMA2 Ethernet DMA go through it to main memory. The SS5 PROM now runs past
  the banner and the memory test to a network boot ("Timeout waiting for ARP/RARP packet").
- ASSUMPTION: a DVMA write leaves the CPU's caches as they are (no snooping is described).

### Added — the SS5 PROM to its banner and memory test

- The SS5 PROM prints its banner ("SPARCstation 5, No Keyboard, ROM Rev. 2.15, 32 MB memory
  installed"), tests and initialises its memory and runs OpenBoot until the Ethernet
  driver's first DMA, which needs the IOMMU (not built).
- A read of the AFSR that holds a fault returns it and empties it, and drops the level-15
  request. ASSUMPTION: page 94 says only "Reading this
  register unlocks it"; the microSPARC-I guide says a read clears it. A write while an
  unread fault is held throws.
- Memory parity in `MicroSparc2DramBank` (Chips.Sun): one bit per word, generated by PC on
  every write and checked while PE is set, also in the read half of a byte or halfword
  store (8.4, pages 146 to 148). A parity error and a checked read of a word never written
  throw: the error report and the power-on parity are not built or not given.
- The DMA2 parallel port at 0x7C800000 on the SS5 (NCR89C100 Table 2-7, as on the LX),
  SBus interrupt level 2 (ASSUMPTION, as on the SPARCclassic board). Its DMA throws.

### Added — the SS5 PROM: the AFAR, the Ethernet DMA and SBus write faults

- The AFAR reads its last value: zero from reset, or the PA of the last write fault
  recorded. ASSUMPTION: page 95 says it is only held while
  an error is in the AFSR and does not say what it reads otherwise.
- An SBus error acknowledge or time-out on a CPU write is recorded, as the page 198 error
  table gives it: ERR, BE or TO, SIZE (byte 001, half-word 010, word 000), S, FAV and RD = 0
  in the AFSR, the PA in the AFAR, and the level-15 request on system interrupt bit 30 (ME,
  NCR89C105 Figure 6-11), which the SS5 shares with the power-fail output. The first read of
  the AFSR returns the fault and unlocks it (page 94). Not given, so they throw: a second
  read after that, a write of the AFSR while a fault is held (does it clear it, and when does
  the request drop), and a second fault while one is held.
- The Ethernet DMA2 channel at 0x78400010 and the LANCE at 0x78C00000, interrupt source 16.
  A DMA transfer throws: it goes through the microSPARC-II's own IOMMU, which is not built.

### Added — the SS5 PROM through its power-on self-test

- The write buffer empties before a read that is not cached and before a table walk read, as
  6.4 says it does before a miss fill. ASSUMPTION, chosen 2026-11-02: the manual names only
  the miss fill. An instruction fill or a walk's PTE write after a store still throws.
- A table walk access in the MFSR: S is the CPU's mode (page 97), C is 0 ("Address of error
  was mapped cacheable", and walk accesses are never cached, page 131; DERIVED).
- A write of the MFSR or MFAR is accepted (Table 30: RW); a read throws until the next
  request to memory loads them again (pages 96 and 98), because what a written value does is
  not given.
- The AFSR reads 0x00800000 while no fault is recorded: bits 23:20 are hard-wired to binary
  1000 and everything else resets to zero (page 94, 10.2). A write that is zero outside bits
  23:20 is accepted: while no fault is held it leaves the register the same whatever a write
  does (the PROM's trap handler writes 0 after an SBus timeout). Any other write, and the
  AFAR, throw.
- `cpu-mask` machine option on `Sun4mSs5Machine` (1.0, 1.1, 2.0, 2.4, 3.0; default 2.4, a
  choice): the mask ID the VA mask register reads in bits 31:24 (Table 38, page 111).
- TRCR VP, virtually tagged level-2 PTPs (pages 65, 89, 114): with VP set a walk first looks
  for a level-2 PTP tagged with the context and VA[31:18] and on a hit reads the level 3
  entry at once. The tag's bit layout is not given: an ASI 6 read of such an entry's upper tag
  throws, and so does an ASI 6 write that would leave one, or a walk that meets level-2 PTPs
  of both kinds (page 89 says to flush the TLB after changing VP).
- The 82077 floppy controller at 0x71400000 (NCR89C105 Table 6-15), interrupt source 22, as on
  the LX. No drive is attached.
- The ESP SCSI controller at 0x78800000 and its DMA2 port at 0x78400000 (espdma@5,8400000 and
  esp@5,8800000 in a real SS5's device tree), interrupt source 18. A DMA transfer throws: it
  goes through the microSPARC-II's own IOMMU, which is not built. No SCSI target yet.
- The AFX card present register at 0x6E000000. The PROM defines afx-slot-empty? as
  `afx_present-pa obmem spacec@ 1 and 0=`; no S24 is fitted, so bit 0 reads 0. ASSUMPTION:
  bits 7:1 read 0 (the PROM masks them; nothing found says what they hold). A write throws.
- The SS5 uses the microSPARC-II's own FPU: new `SparcFpuModel.MicroSparc2` (CPU.SPARC). Its
  NaN results, trap states and FSR version (4) are the microSPARC's (User's Manual Figures
  4.8 and 4.9, section 4.4, Table 6, read from the page images); FsMULd, which it runs in
  hardware but may leave unfinished for operands the manual does not name, throws. With the
  host-float FPU the PROM's self-test printed "No trap taken, expected 00000008" and
  "Suspect Swift Module" (+infinity plus -infinity with every FP trap enabled).
- SS5 counter/timer reads take SBus time: 19 SBus clocks each (NCR89C105 Figure 6-37,
  ASSUMPTION: drawn to scale), in CPU clocks by the TRCR SBSP divisor (User's Manual Table
  29; new `MicroSparc2Mmu.SbusClockDivisor`). With no wait the PROM printed "Processor User
  Timer Not Incrementing".
- A counter/timer read takes its sample at the 32-bit acknowledge, 17 SBus clocks after the
  strobe (ASSUMPTION, Figure 6-37), not at the start of the instruction: new
  `SlavioTimer.ReadSampleTime` (Chips.Sun) steps the counters up to that moment first, and the
  scheduler's next call does not count that time again. Sampled at the start, the PROM's
  limit-bit test printed "exp= 80000000, obs= 7fffffff". The LX does not set it yet.
- SS5 boot PROM reads go through `BytewideEprom`, as on the LX: each byte cycle on the 8-bit
  EBus costs 11 SBus clocks (Figure 6-27, ASSUMPTION: drawn to scale), so a fetch from the
  PROM is four of them. The PROM's processor counter interrupt test waits about 2.1 s in a loop
  it runs from the PROM; with free fetches it printed "No interrupt received, expected
  0000001e".

### Fixed

- A TLB entry that had held a virtually tagged level-2 PTP kept that mark when a PTE or a
  physically tagged PTP replaced it, so the next VP walk took the PTE's data word for a
  level-2 PTP and read the wrong level 3 table. That stopped the SS5 PROM in error mode with
  its trap table unreadable.
- `MmioRegisterAdapter` (Chips.Sun): a register that refused a word by throwing left the four
  bytes in the write buffer, so the next write to that word went out on its first byte, mixed
  with them. The buffer is now emptied before the register sees the word.

### Added — the 89C105 address decoder on the LX and the SS5

- `Ncr89C105Decoder` (Chips.Sun) sits in front of the SLAVIO devices as the memory space's
  admission check: a reserved address, or a size its range does not take, gets the SBus error
  acknowledge before any device sees it (NCR89C105 chip-level address map, Table 6-9). A
  doubleword load or store is decided as one two-word burst, which only the User Timer Count
  Register takes, and only in user timer mode (the SBus interface text). The SCC, NVRAM, timer
  and interrupt controller classes are unchanged.
- The LX now answers a reserved SLAVIO address with an error acknowledge, not a timeout.

### Added — the microSPARC-II memory fault registers

- A read that is not cached and a table walk read are RD64, and a walk's PTE write is WR32:
  Table 46 (page 143) lists every memory operation, and the only read that fills no cache line
  is d.rd.8b. The MFAR of such a read throws when the address is not doubleword aligned.
- `Sun4mSs5Machine`: a JMPL or RETT after the MFSR read ends the fetch path at its delay slot
  (target computed in E, page 35; data reference first, Table 39, page 116).
- `MicroSparc2MemoryRequests` (Chips.Sun): the recent requests to main memory (line fills,
  stores sized from the instruction, reads that are not cached, table walk accesses), and the
  last one for an MFSR or MFAR read (5.7.8, 5.7.9, Figure 5.22, Tables 32 and 33). The write
  buffer empties before a data miss fill (6.4); every order the manual does not settle throws.
- `MicroSparc2ControlSpace` reads the MFSR and MFAR from the machine's last request.
- `Sun4mSs5Machine` answers it for an ASI 0x20 load, after checking that the fetches the
  instruction queue can make before the read stay off memory. Load and store alternate in ASIs
  0x08 to 0x0B now go through the caches.
- `MicroSparc2Mmu`: `TranslatesWithoutWalk`, `StoreAllocate`, and a notice for each table entry
  a live walk reads.

### Fixed — store misses

- A store miss filled the data cache line every time. It fills only for a user store with PCR SA
  set (Table 22, page 81); supervisor store misses never fill.

### Added — the microSPARC-II cache lookup

- `MicroSparc2CachePath` (Chips.Sun): the instruction and data caches in front of the MMU, looked
  up by virtual address (chapters 6 and 7). Write-through with write allocate, the fill orders of
  Tables 44 and 45, the non-cached cases of 6.11 and page 138, and FLUSH. The cases the manual
  does not settle throw. `Sun4mSs5Machine` sends every fetch, load and store through it.
- `MicroSparc2Mmu`: `TranslateWithPte`, and the TLB replacement counter runs from 0 to WP
  (ASSUMPTION derived from page 89; it threw for any WP below 63).
- `ss5.bin` now runs 187.8 million instructions, with the MMU and both caches on; it stops reading
  the MFSR.

### Added — SS5 memory banks, cache memories, SBus faults and the I/O TLB address flush

- `MicroSparc2DramBank` (Chips.Sun): the eight 32 MB banks of section 8.2. A partly filled bank
  repeats through its window; an empty bank returns what the data lines last carried, and a word
  store puts the word on both halves of the 64-bit bus (Figure 8.1, page 128). The SS5 PROM sizes
  memory this way. `Sun4mSs5Machine` uses it in place of one block of RAM.
- `MicroSparc2Caches` (Chips.Sun): the 8 KB data and 16 KB instruction cache arrays behind ASIs
  0x0C to 0x0F, and the line flushes of ASIs 0x10 to 0x14 by Table 55.
- `Ncr89C105AddressMap` (Chips.Sun): the 89C105's sizes per range and its reserved ranges. An SS5
  CPU read the 89C105 refuses gets an SBus error acknowledge (SFSR BE); a read in an empty SBus slot
  times out (SFSR TO). Both take the data access error trap, as the PROM's own tests expect.
- `MicroSparc2Mmu.FlushIoEntry`: the I/O TLB address flush at 0x10000018 (section 5.7.4).
- `ss5.bin` now runs 187.4 million instructions: through its cache tag tests (the reserved tag
  bits read back as written), into RAM, and prints its first ttya lines; it stops
  turning the caches on.

### Added — SPARCstation 5 machine on the real PROM, and the microSPARC-II control space

- `Sun4mSs5Machine`: the microSPARC-II CPU (PSR IMPL 0, VER 4; 8 register windows), starting at PC 0
  in boot mode with `MicroSparc2Mmu`, main memory, the boot PROM and the 89C105 SLAVIO registers.
  `ss5.bin` now runs 181.8 million instructions, through its keyboard wait, to the data cache
  tag clear (the caches are next). An access to anything not built yet stops it with the address.
- `MicroSparc2ControlSpace` (Chips.Sun): Table 30 of the microSPARC-II manual at 0x10000000. It
  differs from the microSPARC-I control space in the IOCR identity, the memory fault register
  addresses (0x1050 / 0x1054; 0x1020 is the fifth slot register), the slot register bits, the
  six-bit MID arbitration field, and the new trigger, counter and local graphics registers.
  `MicroSparc2Mmu.FlushIoEntries` is the I/O TLB flush at 0x10000014.

### Added — microSPARC-II MMU for the SS5 and SS4 (Chips.Sun)

- `MicroSparc2Mmu`, written from the microSPARC-II User's Manual (Sun, Rev 1.1 July 1994): the
  PCR, CTPR, CXR, SFSR, SFAR and TRCR layouts of that chip, the 64-entry TLB with its upper and
  lower tags and the ASI 6 map of Table 41, boot mode for every instruction fetch whatever EN
  says (Table 40), the table walk, and flush type 0 to 4 (Table 17). The real `ss5.bin` loads TLB
  entries through ASI 6 before it turns the MMU on, which the plain SRMMU of `Sun4mMachine` cannot
  hold; that is why it stopped after 92 instructions. Not wired into a machine yet. The rules the
  manual does not give throw.

### Added — LX asynchronous SBus faults

- A CPU write nothing answers (timeout) or a device refuses for its width (error acknowledge)
  is recorded in the AFSR and AFAR and raises the level 15 module error, as microSPARC guide
  Table 10.1 says; it used to throw. A refused read takes the data access error trap. The DMA2
  Ethernet registers take word accesses only and set E_SLAVE_ERR otherwise, which the LX PROM's
  "DMA2 E_CSR Register Test" checks.

### Added — SCSI drive models

- The SCSI slots of both Sun-4m machine classes (the LX and the others) use the shared
  `Devices.SCSI.ScsiStorageSlot`: each target is a disk (and on the LX also a CD-ROM) of a
  chosen preset, Sun3Disk and GenericCDROM by default. The LX keeps its per-machine change
  (capacity from the image, 512-byte CD-ROM sectors) as the slot's adjust step.
### Added — Phase 1 scaffold (initial commit)

- `Sun4mMachine` single `[Machine]` class covering SS5 / SS4 / SS10 / SS20 / LX / Classic via constructor configId.
- `Sun4mMachineConfig` variant table with CPU clock, RAM size, IDPROM machine-type byte, default framebuffer, max-CPU count per variant — values mirror the legacy `Emulated.Machines/Sun/Sun4/Sun4MachineConfig.cs` sun4m rows.
- Bus composition via canonical `MachineBuilder`:
  - SPARC v8 CPU on the canonical `SystemBus`.
  - Main RAM at `0x00000000` (32-64 MiB per variant).
  - 1 MiB OpenBIOS PROM placeholder (0xFF fill) at `0xFFD00000`.
  - Two Z8530 SCCs at `0x71000000` (keyboard / mouse) and `0x71100000` (serial console).
  - Mostek 48T02 placeholder for the MK48T08 NVRAM + TOD at `0x71200000`.
  - SunESPBoard NCR 53C90 + DMA gate at `0x78800000` / `0x78400000`, DMA wired to the flat bus.
  - SunLance AMD Am7990 Ethernet at `0x78C00000`.
  - cgthree placeholder for the TCX framebuffer at `0x50000000`.
  - IOMMU / SLAVIO regions reserved as flat-RAM stubs at their canonical addresses.
- IDPROM seeded from `SunIdpromBlob.Format(IdpromMachineType)` into the first 32 bytes of NVRAM at construction and after `Reset()`.
- 33 unit tests: variant config round-trip (8 configId aliases → 6 variants), Sun-4c-id rejection (10 cases throw with guidance), unknown-id rejection, IDPROM byte uniqueness across variants, SS10 / SS20 multi-CPU flag, six-variant construction smoke + Reset + Run.

### Not yet

- SRMMU 3-level page walk (Phase 2)
- Sun4mIommu (Phase 3)
- SlavioIntCtl / SlavioTimer / SlavioMisc (Phase 4)
- SunTcx framebuffer + MK48T08 NVRAM (Phase 5)
- Real PROM loader + boot-progress tests (Phase 6)
