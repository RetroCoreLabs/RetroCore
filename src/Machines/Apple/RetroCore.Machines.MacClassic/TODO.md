# TODO — RetroCore.Machines.MacClassic

```status
package: RetroCore.Machines.MacClassic
phase: done
boots: yes
tests: 148 passing without System disks (plus the Explicit diagnostics); stock-ROM floppy boots to the Finder on the 128K, 512K, Plus and SE through the real IWM, SCSI boots on the Plus and SE
blocker: —
```

**Status:** Done — Mac Plus boots a real System floppy (both with the patched ROM and, since 2026-11-01, with the STOCK ROM driving the real IWM controller) AND a SCSI System 7 hard disk to the Finder desktop; Mac SE boots the SCSI System 7 disk and the patched-ROM floppy to the Finder too (framebuffer-verified regression tests).
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-11-01

**Absolute pointer mode — ADDED 2026-09-08 (off by default).** `IAbsolutePointerMachine` lets a
host place the pointer at an absolute guest-screen pixel instead of feeding the machine's mouse
hardware, by writing the System's own low-memory cursor globals (MTemp $0828, RawMouse $082C, and
CrsrNew $08CE copied from CrsrCouple $08CF). That bypasses the guest acceleration curve and all
accumulated drift, so the guest pointer lands exactly under the host pointer — what a WINDOWED host
wants. Buttons still travel the real hardware path either way. Leave it OFF for a grabbed or
full-screen host and for programs that read the mouse hardware directly. Shared implementation is
`Machines.Base/Apple/MacLowMemoryPointer`; drive it from the CLI with `mouse.absolute on` and
`mouse.moveto x y`.

**Mouse pointer movement — FIXED 2026-09-08.** The 128K, 512K and Plus took mouse clicks but the
pointer never moved. VIA PA7 is SCC W/REQ, an INPUT the SCC drives; the port had it as "PA7 low
pulses the SCC reset" and called `Reset()` from the Port A output handler. PA7 is low in virtually
every value the ROM writes to Port A, so the SCC was reset on nearly every Port A write, clearing
WR9 MIE, WR1 ExtIntEnable and WR15 DCD_IE within microseconds of the ROM setting all three. The
mouse quadrature lines then toggled DCD for ever and no transition became an interrupt. The button
kept working the whole time because it is a level on VIA PB3 that the ROM polls and needs nothing
from the SCC. Locked in by `MacCompactMousePointerMovesTests` (asserts the System's own RawMouse
low-memory global moves, not that the chip pins wiggled — the pin-level tests passed throughout).
Two earlier fixes in the same area were real defects but not this one: the SCC write window was
never attached, and the channel / data-command address pins were swapped.

Apple Macintosh 128K / 512K / Plus / SE (MC68000 @ 7.8336 MHz + MOS6522 VIA + Z8530 SCC + IWM + NCR5380 SCSI + MacKeyboard + RBV/VDC framebuffer). Scheduler-driven chip ticking via `DeviceScheduler.ProcessTick()`; `ChipBase` implements `ISchedulableDevice` natively (memory `feedback_capability_contracts_in_abstractions.md`).

**Floppy: two paths, chosen by the `floppy` machine option (default `chip`; `patched-rom` is the fast one). The option is declared with `[MachineOption]` on the machine, so it shows in `machine.info`, is passed as `--floppy=chip|patched-rom` through `machine.start --args`, and is saved per machine by the host's machine configuration window. Changing it ejects the floppies, rewrites the installed ROM for the new path (patched driver in or out) and resets. In code: `MacFloppyMode.EmulatedChip` = chip, `MacFloppyMode.PatchedRom` = patched-rom.**

- **patched-ROM path = `--floppy=patched-rom` (VERIFIED 2026-06-15; the default until 2026-11-01):** the Mac Plus boots a real 800K System floppy to the Finder desktop (Apple menu bar + System Tools disk icon + Trash), driven by the Mac Plus V3 ROM with its `.Sony` driver replaced by the host-served Sony driver (`HostFloppyDriver`, the host side of the Macintosh Disk Driver contract; rewritten 2026-10-31 for two drives, eject and a poll call). Locked in by `MacClassicBootTests.RealRom_MacPlus_BootsToFinderDesktop`. Key bring-up fixes: run loop uses `ExecuteOneSafe` (vector A-line Toolbox traps), level-sensitive interrupt re-assertion each instruction, VBL (VIA CA1) injection, HostFloppyDriver attached BEFORE the IWM (first-wins mapper), and the `actual = length` `SonyPrime` fix.
  - **ROM patch lives in code (2026-10-31):** `CompactMacFloppyDriverRomPatch` installs the replacement `.Sony` driver (284 bytes, hand-assembled, written from the Device Manager contract) into the STOCK Plus ROM at load time and recomputes the ROM checksum, so the power-on checksum test runs for real instead of being patched out. The old pre-patched ROM file still works (it is re-patched the same way); it is no longer needed.
  - **Two drives (2026-10-31):** the driver opens both connectors (`_AddDrive` twice: drive 1 internal, drive 2 external), so a disk mounted on floppy unit 1 appears on the desktop. The driver's accRun asks the host which drive got a disk (host-call function 4) and posts the disk-inserted event itself (`_PostEvent`, diskEvt), which is what makes a disk mounted or swapped while the machine runs show up. A guest Eject reports back (`HostFloppyDriver.DiskEjected`) so the host slot releases the image; the drive stays installed and takes the next disk. A host unmount shows as "no disk" (a disk pulled out by hand). Tests: `HostFloppyDriverTests`.
  - **Host side written anew (2026-12-27)** from Inside Macintosh II chapters 6 and 7, volumes IV and V, and Technical Note #272: `src/Floppy/HostFloppyDriver.cs` (the calls), `HostFloppyDrive.cs` (a drive and its status record), `HostFloppyDisk.cs` (blocks and file tags). `DiskDriverBesideTheRomTests` makes the same calls to the driver in the stock Plus ROM and to this one and compares the answers. A floppy mounted from a file is written in the file at once, on both paths.
  - `MacFloppySaveTests` (explicit) copies a file or folder in the Finder, starts a new machine from the same file, and finds the copy: 128K, 512K, Plus and SE on the chip path, Plus and SE on this one.
  - The file tags of a disk are kept only while it is in the drive: a plain 400K or 800K image has no room for them. What Format Disk leaves in the data fields on a real Macintosh is unknown; zeros are written.
  - **System 6.0.7 starts on this path too, on the Plus and the SE (2026-12-27).** It stopped with "address error": when it puts its own Time Manager in, it disposes of the first task in the timer queue, which the stock floppy driver puts there when it opens. The small driver in the ROM now makes such a task (`_InsTime`). Gates `RealRom_System607_BootsOnThePatchedRomPath` and `Open_LeavesATimerTaskThatNeverRuns`.
  - **Swapping disks in one drive works on this path (2026-12-27).** The Finder's "Please insert the disk" box stayed after the disk was put in, because the driver looked for a new disk only when a program called SystemTask, and that box does not. The small driver now has a vertical retrace task that looks twice a second, as the stock driver has one. Gates `ADiskPutIn_IsAnnounced_WhileTheProgramDoesNothing` and (explicit) `CopyToANewDisk_WithOneDrive_AsksForTheDisksInTurn`.
  - **System 7.0 starts to its Installer on the Plus and the SE, on both floppy paths (2026-12-28).** On the chip path it stopped with "address error": VIA PA7, the SCC's request line, always read low, so the ROM's disk driver put bytes on the stack all the time it waited for a sector and the stack grew into the heap. The line now rests high. The SCC does not model the request function (WR1 bits 5 to 7), so serial bytes that come in during a disk access are not saved by the driver. Gates `SerialRequestLine_IsHigh_WhenNothingWasReceived` and (explicit) `System70_StartsTheInstaller`.
  - **Tried in the Finder (2026-12-28), explicit tests with pictures in `MacFloppySaveTests`:** Erase Disk one-sided and two-sided, initializing a blank disk, a write-protected disk (padlock, nothing changed), and a copy to a second disk with one drive.
  - The Mac SE's ROM takes the patch too: the driver is found by its header, not at a fixed place.
- **Iwm = `--floppy=chip` (the default since 2026-11-01; real floppy chip, STOCK ROM — BOOTS TO THE FINDER):** `SWIM1Controller` (Chips.Apple) attached over the IWM window, written from Apple's documents (spec note `src\docs\hardware\MAC-FLOPPY-IWM-SWIM-SONY-SPEC-NOTES.md`): the IWM state latches and register select, mode/status/handshake, the 2^23 FCLK enable hold, the MSB-valid data register, a Sony drive per connector with every sense and control register, GCR tracks built by `MacGcrCodec` and served at 16 us a byte, a write path that stores written sectors. SEL = VIA PA5; on the SE, VIA PA4 picks the internal bay. Driven by the STOCK (unpatched) ROM's own `.Sony` driver. Gate: `RealRom_MacPlus_StockRom_BootsFloppy_ToFinderDesktop` (menu bar at 48M instructions, Finder with disk icon and Trash by 200M, 356,788 GCR bytes read; screenshot `screenshots\macplus-stock-rom-floppy-finder.png`).
  - **What it took, beyond the controller (all measured on the ROM, see the boot-test diagnostics):** the ROM's drive-present poll reads drive register CA2 CA1 CA0 SEL = 1110 (Inside Macintosh lists DRVIN at 1111; both answer 0 now). The VIA must run at the E clock (CPU/10 = 783.36 kHz): the ROM times the spindle with VIA T2 ($418A90: T2 at $FFFF, fifteen TACH edges, 29,870 counts expected for track 0) and the Classic had ticked it at the CPU clock. The device scheduler must keep fractions of a tick (`TickScheduledDevice`): a rate that is not a whole number of ticks was rounded, which ran the VIA 25 percent fast and gave the ROM 37,325 counts. And the fast 68K core (the default build, one tick per instruction) must have its tick valued as one average instruction, `AverageCyclesPerInstruction` = 8 CPU clocks, not one clock; the run loop advances the scheduler by the instruction's cycles when the core counts them (`MC68KCpu.CountsCycles`) and fires the VBL per frame of CPU clocks (7,833,600 / 60.15), not per 40,000 instructions. With all of that the stock ROM boots in the default fast build (menu bar at 57M instructions, Finder by 200M) and in the cycle-accurate build alike.
  - **Two drives:** drive 0 reads StorageManager unit 0, drive 1 unit 1. EJECT ejects (`SWIM1Controller.DiskEjected` releases the image), a mount/unmount calls `NotifyMediaChanged` so the old track is dropped and the disk-switched flag set.
  - Both paths boot. On the patched-ROM path the same controller sits in the window and sees no disk, because the floppy slot routes mounts to the host-served driver there (the old copied `IWMController` register skeleton and its enums were deleted 2026-11-01).

**SCSI (Plus / SE) — Mac Plus BOOTS System 7.0.1 from a SCSI hard disk to the Finder desktop (2026-10-31).**
Gate: `RealRom_MacPlus_BootsFromScsiHardDisk_ToFinderDesktop` (stock ROM, chip path, no
floppy, `hd1.img` read-only at SCSI ID 0). It asserts blocks were read from the disk and the Finder
menu bar is on screen (desktop at about 28M instructions; 1099 bus selections, 2165 block reads),
then runs 30M more and saves `_macclassic_plus_scsi_boot.bmp` next to the test binary.

Two defects had to go for that, both found by reading the ROM, not by guessing:

- **The ROM never saw the SCSI chip.** At power-on the Plus ROM (offset `$3E4`) compares the long
  words at `$420000` and `$440000`; equal means "512Ke board, no SCSI" and the SCSI boot scan at
  `$7D40` (gated on bit 7 of low-memory `$B22`) is skipped. On a real Plus A17 is decoded into the
  ROM enable while A18 and A19 are not, so `$420000` is open bus and `$440000` mirrors the ROM
  start. The machine had installed the 128 KB image once at `$400000` and left the rest of the
  window unmapped, so both reads returned the bus default and matched. `LoadRom` now installs the
  window per board (`InstallRomWindow`): Plus/SE every 256 KB with the gap open, 128K/512K mirrored
  every image size. Tests: `LoadRom_Plus_DecodesA17_*`, `LoadRom_MacSE_256KRom_*`,
  `LoadRom_Mac512_MirrorsThePlusRomEvery128K_*`. The old note below this one ("the ROM resets the
  bus once and NEVER scans") described this symptom and blamed the ROM; the cause was ours.
- **The compact-Mac NCR5380 could not move data.** The package's own thin chip model decoded five
  commands and its READ(6) latched one byte. It is gone from this machine: the Plus/SE now use the
  same stack as the Mac IIci (`NCR5380SCSI` host adapter at ID 7 on a `SCSIBus`, `MacScsiController`
  ticked by the scheduler, `SCSIFullDevice` hard disks created through `SCSIDeviceFactory`, block
  I/O on the StorageManager). The board decode is `CompactMacScsiDecoder` in Chips.Apple: address
  bits 4-6 select the register (reads on the even base `$580000`, writes on the odd base `$580001`,
  exactly the two pointers the ROM's SCSI Manager keeps at `$17296`), address bit 9 is the
  pseudo-DMA path that holds the processor until DRQ while the chip is in DMA mode. `MacScsiHardDisk`
  and the `INcr5380Target` wiring were removed from this package.

Not done / open:

- **Mac SE BOOTS System 7.0.1 from SCSI to the Finder (2026-10-31)**, gate
  `RealRom_MacSE_BootsFromScsiHardDisk_ToFinderDesktop` (desktop at about 54M instructions, 2393
  block reads). Two SE board facts had to be modelled, both found by reading the SE ROM and the
  boot data, not by guessing:
  - **ADB transceiver.** The SE ROM parks in its ADB start-up (ROM `$3306..$3364`: DDRB bits 4/5
    out for the ADB state lines, IER `$84` for the shift-register interrupt, `btst #5,$15D(ADBBase)`
    until the transceiver answers). The SE now carries the same arrangement as the IIci: `ADBBus`
    with keyboard and mouse, `AppleADBModem` swapped for `AppleADBModemPic` running the real
    342S0440-B firmware when `342s0440-b.bin` sits next to the ROM (`TryLoadAdbFirmwareFromDirectory`,
    called by `TryLoadRomFromDirectory`), VIA PB4/PB5 as the state lines, PB3 as the interrupt,
    CB1/CB2 through the shift register bit by bit. Keyboard and mouse input go to the ADB bus on
    the SE. The scheduler shim and the firmware calibration are shared with the IIci
    (`AppleADBModemScheduler`, `ADBBus.ApplyPicFirmwareCalibration`).
  - **Overlay and PA4.** On the SE, VIA PA4 is the floppy drive select, not the overlay switch, and
    the power-on ROM overlay ends on the first write to RAM address space. The machine treated PA4
    as the overlay on every model, so when the SE ROM selected a drive the ROM came back over RAM
    under the running System (MemTop at `$108` read the ROM's own bytes `04C2204F`) and the
    processor crashed into a stack of exception frames at `$5FFFFC`. Now: `MemoryOverlay.DisableOnWrite`
    in the SystemBus (the overlay switches itself off on the first write into its range), set for
    the SE's "ROM-Overlay"; PA4 ignored for the overlay on the SE. Tests
    `Overlay_MacSE_EndsOnTheFirstWriteToRam_NotOnPortA`, `Overlay_MacPlus_IsControlledByPortA_Bit4`.
  - **Done later the same day:** PA4 is routed to the SWIM1 as the SE's drive-select line
    (`SwimDriveSelectBoard.SePortA4`: PA4 high = external drive, PA4 low with control bit 5 picks the
    first or the second internal drive; the second is not fitted). The SCSI interrupt reaches the
    processor on level 2 through the PB6 mask (`WireScsiInterrupt`, low = pass), SE only. The patched ROM
    patch (`CompactMacFloppyDriverRomPatch`, was `MacPlusPvRomPatch`) finds the `.Sony` DRVR by its header in any
    compact-Mac ROM instead of a fixed offset, so the SE ROM takes the same in-ROM driver (header at
    `$34680`); the Plus-only checksum-compare restore is now guarded. `RealRom_MacSE_BootsFloppy_ToFinderDesktop`
    boots System Tools on the SE in patched-ROM path (desktop at about 50M). Not modelled: the sound enable on PB7.
  - **Regression found and fixed while doing it (Plus and SE, patched-ROM path):** the desktop came up with a
    "Please insert the disk: System Tools" dialog. Measured with the new `HostFloppyDriver.DiagControlCodes`:
    the guest issued control code 7 (Eject) once, right after the stub's first periodic poll
    announced the boot disk as newly inserted. The start-up code had already mounted that volume, so
    the System read the announcement as a swap and ejected it, and the periodic task then stopped.
    Rule now: Poll never announces a disk the guest has already accessed (disk-in-place byte 2), and
    the presence writer never drops that byte from 2 back to 1. A second disk present at power-on is
    still announced and mounted, proven by
    `RealRom_MacPlus_BootsFloppy_WithASecondDiskInserted_MountsBothAndEjectsNeither` (second-disk
    block reads, no code 7; the frame shows both disk icons).
- SCSI IRQ is not wired on Plus/SE (the Plus ROM polls; its SCSI interrupt check at `$401A46` is
  branched over). Revisit if a guest driver needs it.
- A SCSI boot runs about 25x slower per instruction than the floppy boot because every pseudo-DMA
  byte pumps the chip and the bus until DRQ. Correct, but worth a look if the gate gets slow.
- Unmount forgets the device and releases the image but the device object stays on the bus until
  Reset (the bus has no public remove); it answers "not ready" meanwhile. Same as the IIci.

## Mac 128K and 512K: their own ROM, the 400K drive's speed (2026-11-02)

- The 64 KB ROMs (28BA61CE, 28BA4E50) came from the Internet Archive's Macintosh ROM Archive
  and now sit in the ROMs folder; `ExpectedRomSize` is 64 KB for the two models and
  `GetExpectedChecksum` names their own checksums. The Plus image is refused for them (it drives
  an 800K drive and a SCSI chip they do not have). `floppy=patched-rom` is refused on them: the
  64 KB ROM has no driver header the patch knows.
- First boot attempt gave Sad Mac 0F0004 (divide by zero) at ROM offset $1EC0: the 400K drive's
  speed calibration. The ROM sets speed value 128, then 256, measures the tachometer each time
  and divides by the difference; our drive turned at a fixed speed, so the difference was zero.
  The mechanism (Guide chapter 2 "Disk-speed control", Inside Macintosh III "The Sound
  Generator" and "The Disk Interface"): the board reads one sound-buffer word per scan line, the
  low byte is a six-bit shift-register code (seed 11, step = shift right, bit0 XOR bit1 into bit 5,
  read from the ROM at $1C12), and the pulse train it makes powers the motor. Modelled:
  `MacDiskSpeedControl` (board side, decodes a frame of codes to the ROM's step count),
  `SWIM1Controller.DriveKind = SingleSided400K` + `SetSpeedControlLevel` (drive side: speed and
  TACH follow it, SIDES = 0, one head). ASSUMPTION, in BUGS.md: the motor's speed per pulse width
  is linear and anchored so the ROM's two probes land on 394 and 590 rpm.
- Gates `RealRom_Mac128_StockRom_BootsFloppy_ToFinderDesktop` and `..._Mac512_...`: System 1.1
  (Finder 1.1g, 400K, Internet Archive `mac-system-software-1.1g`) to the Finder, menu bar at 14M
  instructions, about 290,000 GCR bytes. Screens: `screenshots/mac128-stock-rom-floppy-finder.png`,
  `screenshots/mac512-stock-rom-floppy-finder.png`. The "HD 20 Startup" System 2.1 disk from the
  archive boots RenéDiag (Apple's HD20 service program), not the Finder.
- Not modelled: the high byte of the sound-buffer word (the sound itself) on the compact Macs.

## Sound (2026-11-02)

Landed: `MacCompactSound`, one sample per scan line from the sound buffer, VIA volume and PB7
enable (timer 1 toggles reach it through `MOS6522VIA.PortBPin7`), into a `SoundMixer` through
`IAudioMachine`. Open: the eight volume levels are derived from the schematic, not measured;
the boot beep's length under the fast core (both in BUGS.md). Not tried: the Sound Driver's
four-tone and free-form synthesizers under a booted System (they only write the buffer, so they
should work), and the System's own beep volume from PRAM.

## Other follow-up work

- **Reconcile `Reset()` vs `ColdReset()` (correctness, flagged by the SCSI hand-off):** `MacClassicMachine.Reset()` currently does `Array.Clear(_ram, …)` — but per `MachineBase` the soft `Reset()` must PRESERVE RAM and only `ColdReset()` (→ `Bus.ClearVolatileMemory()`) zeroes it. Move the RAM clear out of `Reset()` (rely on the base `ColdReset()` / fresh allocation), or override `ColdReset()` for the Mac's overlay re-arm. Low risk to the boot tests (a freshly-constructed machine has zero RAM anyway), but do it so a warm RESET behaves like real hardware. Have the boot tests call `ColdReset()` for a true power-on.
