# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added - new disks of any kind through the storage slots
- `StorageSlotRegistry.SetImageSizes` takes kinds of new disk (formatted or not, with their maker), not only hard disk
  sizes. `GetImageSizes` gives the list with the formatted kinds first.
- `StorageSlotRegistry.CreateImage` and `MachineBase.CreateImage` have a form that takes the host's maker
  (`IStorageImageMaker`) for the kinds that are not made of zeros. The checks are the same for every maker: the
  folder rule, and an existing file is never overwritten. A file the maker fails on, or writes at another size than
  declared, is taken away again. Zeros and the fixed VHD are made as before, byte for byte.
- The storage slots make the unformatted `.dsk` container themselves (`StorageImageSize.DskContainerMaker`), from
  `CpcDiskImage.NewUnformatted`, with no maker from the host. `CpcDiskImage.UnformattedKind` gives the kind a machine
  declares, and `CpcDiskImage.TryNewUnformatted` the file of such a kind. A kind whose numbers give no file, or a file
  of another size than declared, is refused.

### Added - one reader for the image a storage slot is given (2027-01-02)
- `StreamBytes.ReadWhole` gives everything a stream holds, from its start. The machines had a copy of this each.

### Added - a machine can say where a program file starts (2027-01-02)
- `IProgramStartAddress`, for a machine that starts a loaded program itself, as the C64 does with RUN.

### Added - which free ROMs start a machine (2027-01-02)
- `FreeRoms` gives the free files for the ROMs a machine misses, and only when they are enough to start it.

### Added - the silence after a motor start of the cassette recorder can be given by the machine (2027-01-02)
- `CasTape(cpuClockHz, startSilenceCycles)` takes the CPU cycles a tape gives no signal for after it starts to move.
  The Color Computer gives the wait of Color BASIC after motor on, 65536 turns of 8 cycles (0.586 second): a tape
  with leaders of 24 bytes now loads there, where 41 were needed. `CasTape(cpuClockHz)` keeps the half second.

### Added - the .dsk disk image of the Amstrad and Spectrum +3 machines, track by track (2027-01-02)
- `CpcDiskImage` reads and writes a `.dsk` file in its two forms ("MV - CPC" and "EXTENDED CPC DSK") as an
  `IFloppyTrackDisk`: the sectors of each track with their ID fields and the two status bytes, tracks that were never
  formatted, sectors of their own sizes. Written sectors and formatted tracks are handed to a writer piece by piece. A
  file does not grow; a sector kept several times gives its first copy. `NewUnformatted` makes the file of a blank disk.

### Added - quick load of tapes through the BASIC ROM, for the Dragon and the Color Computer (2027-01-02)
- `CasRomQuickLoader` does four tape routines of the BASIC ROM in one step each: the read of a bit, the read of a byte,
  the wait after motor on and the search for the leader. `CasRomRoutines` describes the routines of one ROM and is made
  only when the bytes of the ROM are those of the listing (`ForDragonBasic`, `ForColorBasic`). A tape that ends inside
  a routine gives the routine back to the ROM. Nothing is stepped over while the debugger has a breakpoint or a trace.

### Added - the reason of a refused program file without the file's name (2027-01-02)
- `ProgramFileLoader.ReasonOf(path, problem)` gives the reason alone from the problem of a load, for a host that names the
  file itself: a file dropped on the window now shows why the machine refused it. `ProgramFileLoader.Refusal(path, reason)`
  makes the text with the file's name; the loader and `IProgramLoadable.TryLoadProgramFile` use it, and their texts are the
  same as before.

### Changed - the cassette recorder of the Dragon and the Color Computer is written new (2027-01-02)
- `CasTape` is written new from the printed descriptions of the tape format: Tandy's Color Computer Technical Reference
  Manual of 1981, "Inside the Dragon" of 1983 and "Color BASIC Unravelled II". Its members are the same. The package
  carries no notices of other projects any more.

### Added - the keys of the cassette decks, and a note with a loaded file (2027-01-02)
- `CasTape` (Dragon, Color Computer) and `AppleCassette` (Apple I, Apple II) are an `ITapeTransport`: play, stop and record
  keys, the state, the place and the length in time, and on a `.cas` tape the names of the programs as named places.
- `MachineBase.TryLoadFile(path, out note)` and `ProgramFileLoader.TryLoad(..., out problem, out note)` hand on what a
  machine says about a file it took; a machine that says nothing needs no change.

### Added - every clocked chip in the chip tools (2026-12-31)
- `MachineBase` hands the devices of its scheduler to the bus (`ISystemBus.ClockedDevices`), so a chip that is on no bus
  address is in the list of the Chip Inspector and `chip.list` too. `DeviceScheduler.GetDevices` gives them.

### Fixed
- `Run` on a machine that a debugger holds runs nothing and returns 0. Before, each call after a data or register breakpoint
  ran one more instruction, and the chips with it. A machine with a loop of its own asks `IsHeldByDebugger` first.

### Added
- A run starts with `CpuBase.PrepareToRun`, which checks the options of the CPU. A machine whose CPU was asked for accurate
  timing and got no clock gives an error, not a machine that runs wrong.
- `MachineHelpChapters` has the chapter `cards`, for machines with slots.
- `IMultiCpuDebugMachine.HasBus` tells whether a processor that shares a bus with another one has it now.
- `RunScheduledAhead` and `IScheduledCpuRunAhead` (2026-12-30): the shared run loop for a CPU that can run many
  instructions at once between two chips' clocks. `RunScheduled` is as it was.
- `ProgramFileLoader` (2026-12-29) loads a program file into any machine: the machine's own formats its own way,
  S-record, Intel HEX and plain bytes through the debugger's memory writes. A load that fails leaves memory as it was.
- `IProgramLoadable.TryLoadProgramFile` (2026-12-29) loads a program file and tells why when it cannot.
- `IecDeviceCard.FrontPanel` (2026-12-29) finds the front panel of a drive.

### Fixed
- `StorageSlotRegistry.RegisterSlots` passes on the sizes a drive offers for a new disk (2026-12-29); they were lost.

### Fixed
- Battery-backed memory (2026-12-28) is written to its file within a second of the machine's time after a
  change, also on a slow machine: 25 million instructions, the only measure before, are over 25 seconds at
  1 MHz. The file is replaced in one step, so a killed program never leaves half of one.
- `DiskImageFile.Open` gives `DiskImageInUseException` on Linux too when another program keeps the
  image to itself (`FileShare.None`); it passed on the system's own error.

### Added
- **`RetroCore.Machines.Base.Help`** (2026-12-28) - each machine's own help in chapters, compiled into its package:
  `[MachineHelp]` names the sets of chapter files, `MachineHelp` gives the chapters, `HelpConsoleText` writes them as
  plain text. ROMs, folders, options and keys are made from the attributes. It takes the place of `MachineHelpText`
  with its one `<Type>.About.md` and of `MachineAboutPage`.
- **`net=tap:CARD` and `net=tcp:HOST[:PORT]` in the settings window** (2026-12-28) - `HostNetworkOptions` has labels,
  descriptions and fields for every choice of `net`. `EthernetManager.HostNetworkProblem` says why the network asked for
  is not there; `ApplyHostNetworking` no longer throws for that, so the machine's other options are still applied.
- **`StorageSlotRegistry.MediaProblem(slotId, unit, path, deviceType)`** (2026-12-28) - judges the file
  for the kind of device the user chose, as the mount does.
- **`SpeedLimiter`** (2026-12-27) - holds a machine at its rated speed from its run loop. It keeps the
  cycles short of a batch from one `Run` call to the next, and can follow the scheduler's clock for a
  machine whose CPU is held by another chip. The C64 uses it; the other machines with a limiter follow.
- **`MachineBase.SetHostPaces`, `HostPaces`** (2026-12-27) - the program that runs the machine says that it
  holds the speed; the throttles of all the machine's CPUs are off meanwhile. The engine sets it while a
  machine is attached.
- **`MachineInputHelper.MachineKeyFor`** (2026-12-09) - the key a machine gets for a PC key: the
  PC keypad Enter stays keypad Enter only for a machine whose key list claims it
  (`KeyboardLayout.ClaimsPcKey`), every other machine gets the big Enter as before. Used by the
  engine's input dispatch and the SDL test tool.
- **`MachineBase.WakeMachineThread`, `HostSleep.Microseconds(long, WaitHandle)`** (2026-12-05) - ring the
  machine's wake bell (`DeviceScheduler.Bell`) from any thread, and a sleep that ends on it. `Stop` rings
  it, so a machine thread asleep in an idle wait sees the stop at once.
- **`MachineBase.CoprocessorRunBehindOption`, `CoprocessorRunBehindHelp`, `ApplyCoprocessorRunBehind`**
  (2026-12-03) - the shared `coprocessor-run-behind` setting (microseconds, 0 = exact, the default) that a
  machine declares and passes to `DeviceScheduler.RunBehindNanoseconds`.
- **Scheduler (2026-12-03)** - `DeviceScheduler` keeps its devices sorted by next due tick (a heap and a
  list of the devices due on the next tick), so a due tick looks only at the devices due then; same calls,
  order and clocks as before (`DeviceSchedulerOrderTests`, recorded with the old scan). New
  `DeviceScheduler.RunBehindNanoseconds` for `IRunBehindDevice` devices. See the scheduler's docs/README.md.
- **`MachineBase.ToolbarPanelName`, `ApplyGivenHostDisplayOptions`** (2026-12-02) - the `toolbar-panel`
  option kept for the host; the host options of a list, without resetting those not in it.
- **`HostSpeedMeter`, `HostSleep`** (2026-12-02) - how fast a machine that runs at host speed executes
  while it executes and how much of the time that is; a sleep of less than a millisecond.
- **`MachineBase.RunsAtHostSpeed`** (2026-12-02) - a machine that counts real time itself is run with the
  host's full-speed loop whatever the speed setting is. False unless a machine overrides it.
- **Media folder rule** (2026-11-03) - `StorageSlotRegistry.MountFile` refuses a file whose folder holds
  another kind of media than the drive takes: a file in the machine's floppy folder never goes into a
  hard-disk drive, a file in its hard-disk folder never into a floppy drive, and the same for tapes and
  CD-ROMs. The folder is the one after the last `Media` folder in the path, read from the machine's own
  `[MediaDirectory]` declarations (new `StorageSlotRegistry.MachineType`, set by `MachineBase`), and from
  the standard names when it declares nothing. `MediaProblem` gives the same reason before a mount.
  Cause: a PC/AT floppy image in the floppy folder was mounted as a hard disk and grown to 10 MB.
- **New disk images** - `StorageSlotRegistry.SetImageSizes`, `GetImageSizes` and `CreateImage`: a slot
  lists the sizes of new disk it offers, and a new image is created at exactly one of them, raw or as a
  fixed VHD, never over an existing file and never in the wrong folder. `MachineBase` forwards both.
- **`Storage.FixedVhd`** - reads and writes the fixed VHD format (Microsoft's "Virtual Hard Disk Image
  Format Specification" 1.0): the 512-byte trailer with its checksum, the old 511-byte trailer, refusal
  of dynamic, differencing and damaged files, creating a new fixed VHD at full size, and the spec's
  geometry calculation.
- **The file storage backend reads fixed VHDs** - a fixed VHD's handle shows only the disk bytes, so the
  guest can never write over the trailer; a VHD that cannot be used fails the mount with the reason.
  A file without a trailer is shown whole, as before.
- **Speed setting** - `MachineBase.ApplyRunSpeed(factor, fullSpeed)` puts the host's speed
  setting on the machine's own CPU throttle (`SpeedFactor`, and `TurboMode` at full speed), so a
  machine that holds its clock with `DelayClockSpeedTicks` follows a 200 % or full-speed setting
  instead of holding the old speed. The C128 overrides it to reach its Z80 too. Shared limits
  `MinSpeedPercent` (10), `MaxSpeedPercent` (1000), `DefaultSpeedPercent` (100) and
  `ClampSpeedPercent`.
- **Pre-mount media check** - a slot can register a `StorageMediaProblemHandler(unit, path)`;
  `StorageSlotRegistry.MediaProblem` asks it and `MachineBase` forwards
  `IStorageMountable.MediaProblem` to it. Without a handler every file is fine.
- **Drive models in the storage registry** — `StorageSlotRegistry.MountFile` takes a drive
  model, checks it against the device type's list, uses the type's default when none is named,
  and passes it to the slot's typed mount handler (`StorageMountTypedFileHandler` now carries
  it). A slot can register a `StorageDescribeUnitHandler`, read through `DescribeUnit`.
  `MachineBase` forwards both.
- **`MachineConsole` and `HistoryBufferedConsole` implement `IConsoleOutputActivity`** — the
  observation event `OnBytesEmitted` fires on both emit paths before delivery, whether or not a
  receiver is attached, so a byte trace sees every emitted byte without changing who gets it.
- **Cartridge details** — `CartridgeInfo.Details` (a list of `CartridgeDetail` label/value
  pairs), `CartridgeInfo.GetDetail`, and `CartridgeInfo.FromCard` that builds the record from
  whatever card a port holds. A card adds its own facts by implementing the optional
  `Expansion.IDescribedExpansionCard`; `RomCartridge` reports its kind, size and where it maps.
- **`CartridgeInspection.Describe(machine)`** returns a `CartridgeReport`: whether the machine
  has a slot, the slot facts from `[CartridgeSupport]` (file types, hot-swap, reset), and the
  inserted cartridge. Front ends lay it out; they do not work it out. Small shared helpers:
  `YesNo`, `AddressRange`, `FindDetail`.
- `MachineStorageManager.MountSnapshot(slot, unit, path)`: mounts an image file so the guest
  can write to it while the file stays untouched. Written blocks are kept in memory
  (`SnapshotStorageHandle`) and dropped at unmount.
- **`IKeyCodeMachine`** — opt-in beside `IInputMachine` for machines whose keyboard sends key codes
  of its own down a line (the TDV-2215), so the on-screen keyboard's `KeyOutput.Code` outputs reach
  the keyboard as the key would: `SendKeyCode(byte)`. Never instead of `IInputMachine`.
- `MachineBase.DrainConsoleInput()` — the machine thread's delivery of console bytes that
  transports (each on its own thread) and UI paste queued in the machine's ports. Walks
  `IConsoleHost.Consoles` and calls `IQueuedInputConsole.DeliverQueuedInput` on every port that
  queues. Hosts (`EmulationEngine`, retrocore-cli) call it next to the keyboard drain; a machine's
  own `Run` may call it too so its ports work without a host.
- `CharacterDeviceManager.DetachTransport(IConsoleTransport)` — detach one transport, whichever device it
  is on.
- `CharacterDeviceManager.OnTransportAttached` / `OnTransportDetached` (delegate
  `CharacterDeviceTransportChanged`) — a machine learns which transports sit on its ports.
  Attached is raised before the transport opens, so a subscriber can hook its `OnStateChanged`
  first; detached after it closed. The TDV-2215 uses them to model the cable on its host line.
- Initial package skeleton.
- `MachineBase` abstract class — lean composition over `ISystemBus` + `CpuBase`,
  `RunState` lifecycle, cooperative `Stop()` via volatile flag, protected
  `EnterRunning`/`EnterStopped`/`EnterHalted`/`EnterPaused` helpers for concrete
  machines.
- `MachineRunState` enum (Stopped / Running / Paused / Halted).
- `MachineDescriptionAttribute` for class-level machine metadata
  (FolderName, WindowTitle, ScreenWidth/Height, XFactor/YFactor, Description).

### Changed
- `MachineStorageManager` prints sizes through the shared `ByteSizeFormatter` instead of its
  own private copy.

### Fixed
- `StorageSlotRegistry.RegisterSlots(IStorageMountable)` registers every slot a separate component
  owns (the Commodore IEC drive bay), so a machine answers storage through `MachineBase` the same way
  whatever type a caller holds it as. The C64, C128 and Commodore LCD use it; before, their drives
  answered only through private interface members, so the main window found no slot and showed no
  Disks button. A slot that takes folders now accepts an existing folder in `MountFile`.
- `StorageSlotRegistry.MountFile` on a slot with no file handler opened the file and never closed
  it, so an ejected image stayed locked until the process ended. The registry now owns that stream
  and closes it on eject, when other media goes into the unit, and when the slot is removed.

### Intentionally NOT in this package
- UI concerns (keyboard, mouse, joystick, SDL input, display buffers, sound mixers).
- Storage, media, directory, ROM, and connection management services.
- DAP / debugger integration.

These capabilities will land in separate domain packages (`Machines.Input`,
`Storage.*`, `Debugger.*`, etc.) when a concrete machine actually needs them.
Solid completion of one minimal machine teaches us where the real seams are;
a grab-bag base class does not.
