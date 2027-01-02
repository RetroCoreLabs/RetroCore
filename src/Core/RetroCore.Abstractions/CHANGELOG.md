# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added - a new disk image can be any kind of disk, not only a size
- `StorageImageSize` describes one kind of new disk image: besides the id, the name and the size it now says
  whether the disk is formatted (`IsFormatted`), which maker writes it (`Maker`: `ZerosMaker` or `LayoutMaker`) and
  what the maker needs (`MakerOption`, for a layout its id). The size is kept in bytes, so a container file that is
  not a whole number of 512-byte sectors fits. `StorageImageSize.Unformatted` and `StorageImageSize.FromLayout` make
  the two usual kinds. The two constructors for hard disk sizes are unchanged and give an unformatted disk of zeros.
- `StorageImageSize.DskContainerMaker`: the maker of an unformatted `.dsk` container file. Its option is four numbers:
  cylinders, sides, sectors a track has room for, and the size code of a sector, as in `40,1,9,2`.
- `IStorageImageMaker`: the maker a host hands in for the kinds that are not made of zeros.
- `IStorageMountable.CreateImage` has a second form that takes the maker. The first form is unchanged.

### Added - free ROM files a machine can be started with (2027-01-02)
- `MachineFreeRomAttribute` names, next to a machine's ROM slot, a free file that fills it: name, licence, project page,
  address, size and SHA-256.
- The list of ROM versions found on disk also offers a known version whose
  file has another of the slot's usual names.

### Changed - every device writes its own debug read (2027-01-02)
- `IMemoryDevice.PeekByte` and `IIODevice.PeekPort` have no body of their own any more. Before, a device without one got
  its normal read, and a debugger that looked at it could clear a flag or move a queue on. A device class without its own
  no longer compiles: give the value the normal read would give, and change nothing in the device.

### Added - write-only registers that tools can show
- `ChipRegisterBitsAttribute.DebugReadGivesWrittenValue`: a write-only register whose debug read gives the value last
  written is shown by the chip tools. Without it a write-only register stays hidden, because a command register often
  shares its address with a status register.

### Added - a floppy disk as tracks of sectors with ID fields (2027-01-02)
- `IFloppyTrackDisk` and `FloppySectorId`: a disk that says for each track which sectors it holds, with the C, H, R and N
  of each ID field, the two status bytes a read of the sector gives, and the data; it takes a written sector and a
  formatted track. For disk controllers that find a sector by its ID field.

### Added - the keys, the state and the time of a cassette deck (2027-01-01)
- `ITapeTransport`: play, stop, record, rewind, wind to the end, a state (`TapeDeckState`), the place and the length in
  seconds, named places on the tape and a note in words. `ITapeDeckMachine.GetTapeTransport` gives it for a storage slot;
  `TapeDecks` holds the words and numbers the storage window and the `tape.*` commands share. `ITapeDeck`, the counter in
  bytes, stays as it was.

### Added - a part can state no year
- `ChipAttribute.YearIsStated`: false for a part whose `[Chip]` gives no `Year`, such as board logic, a memory window or
  a keyboard matrix. Tools show no year for it; before, they showed 1970.

### Added - names for the channels of a chip
- `ChipIndirectRegisterMapAttribute.ChannelNames`: a chip whose data sheet calls its channels A and B (or its ports
  A and B) says so, and tools show "channel A" where they showed "ch0". `ChannelLabel(channel)` on the attribute and on
  `ChipRegisterDescriptor` gives the text to show. A chip that gives no names is shown by number as before.

### Fixed - registers on the ports of a chip that also has memory (2026-12-31)
- `ChipRegisterMapAttribute.OnPorts`: the registers of the map are I/O ports. A chip with ports and memory, such as the
  ULA of the ZX Spectrum, showed a byte of its screen memory in place of the port.

### Added - chips behind a card, chips only the clock knows, and word ports (2026-12-31)
- `IIODevice16.PeekPort16`: the word a read would give, with nothing changed. A card must write its own; there is no
  default that reads.
- The registers of an `IIODevice16` are words, one port each; `ChipRegisterInspection.TryResolveWordPort` finds one by number.
- `IChipHost.ChipsOnBoard`: a card or a board hands out the chips behind it, and `ChipDiscovery` lists them.
- `ISystemBus.ClockedDevices`: what the machine's clock steps. `ChipDiscovery` lists the chips among it.
- `ChipRegisterDescriptor.IsReadable` is true for every register behind an address register, also a write-only one: the
  chip hands over what it keeps.

### Added - chip registers of two and four bytes (2026-12-31)
- `ChipRegisterMapAttribute.RegisterWidthBytes` and `ByteOrder`, and `[ChipRegisterWidth(n)]` on one register. A map
  with a register wider than a byte must state its byte order.
- `IMemoryDevice.Peek16` and `Peek32`: a wide read that changes nothing, put together from `PeekByte` unless the chip says otherwise.
- `IIndirectRegisterFile.PeekIndirectRegister32`, and `RegisterWidthBytes = 4` on the indirect map.
- `IRegisterRegionFilter`: a class with several shapes says which of its register maps an object has.
- A member of a register enum or a bit enum marked `[Browsable(false)]` is not listed.
- `ChipRegisterInspection.TryResolveRegister`, `WriteRegister` and `TryReadRegister`, which hands over the reason when a
  chip cannot say what a register holds.

### Added - an access to memory says which chip made it (2026-12-31)
- `ISystemBus.ChipsOnBus` and `AccessingChip`: the names of the chips that read or write memory by themselves, and the
  one whose access is being told. A bus without such chips needs nothing new.
- `IMemoryStreamer.RecordChipAccess`: an access of a chip. A recorder that does not have it gets the access as before,
  with `MemoryAccessType.DMA` in its type.
- `Chip` in `MemoryAccessEvent`, `BusActivitySample` and `BusTraceRecord`: 0 is the processor.

### Added - a chip with a 32-bit data bus gets a long in one access (2026-12-31)
- **`IWordBusDevice.TakesLongs`**: true for a device that wants an aligned long as one `Read32` or `Write32`. The
  default is false: a long is two words, as before.

### Added - a device can say that its addresses changed (2026-12-30)
- **`IMovableDevice`**: the bus asks `IMemoryDevice.IsMappedAddress` once for each address and remembers the answer. A
  device whose answer can change while it is on a bus raises `AddressesChanged`. `ChipBase` has the event already.
### Added - the number of the program that runs
- `IProgramNumberSource`: an address translator tells the number it tells programs apart by.

### Added - the cache windows of a CPU can carry generated code (2026-12-30)
- `InstructionWindow`: `Keys`, `Translations`, `NoTranslation` and `Block` for a CPU that makes host code from the
  blocks; `Close(place)` closes one block and leaves the others. The arrays are pinned.
- `DataWindow`: its arrays can be read, and `IsPinned` says that they never move.

### Added - options a model does not have (2026-12-29)
- `MachineOptionAttribute.NotOnThisModel`: a model takes away an option its base class declares.
- `MachineOptionParser.UnknownNames`: the saved names that are no option of a machine.

### Added - a ROM slot can name the file it was tested with (2026-12-28)
- **`MachineRomAttribute.TestedSize`** and **`TestedMd5`**. The machine's help shows them. Another file is
  still taken; `Sizes` and `Md5` refuse it, as before.

### Added - a value of a choice can have a default (2026-12-28)
- `MachineOptionParameter.Default`, written `name:Label:int:1:65535:3094` or `name:Label:text:DEFAULT`. The field starts
  with it, and the setting's text may leave the value out (`listen` reads as `listen:3094`).
- `MachineOptionParser.ReadArgs` reads the option values out of an argument list.

### Added - a drive with a front panel, and disk sizes without a geometry (2026-12-29)
- **`IIecFrontPanel`**: the buttons and lamps on the front of a drive on the serial bus, as the operator panel
  elements every host already shows. `IIecDriveStates.FrontPanelOf` finds it; implementers must add it.
- **`StorageImageSize`** can be a plain number of sectors with a name ending of its own.
- Removed: `IecDeviceKindInfo.HasRemovableDisk`. Every drive takes a disk now.

### Added — one place that knows a held file (2026-12-27)
- **`HeldFile.IsHeldByAnother(error)`** tells whether an error from opening a file means that
  somebody else holds it, on Windows (32, 33), Linux (11) and macOS (35, not measured).

### Added - a sound mixer is told the machine's speed (2026-12-27)
- **`ISoundMixer.SetRunSpeed(speed)`**. Optional: a mixer that does not implement it ignores the speed.

### Added - a display chip can say when a picture is finished (2026-12-27)
- **`IDisplayChip.PictureDone`** and the delegate `PictureDoneHandler`. Optional: a chip that does not
  implement it is shown in frames of a fixed length, as before.

### Added — the test data folder can be outside the data folder, with the RETROCORE_TESTDATA variable (2026-12-26)
- **`RetroCorePaths.GetTestDataRoot()`** (new) is the one place that says where the test data files
  are: the folder the environment variable `RETROCORE_TESTDATA` names when it is set and not empty
  (that folder holds the data set folders itself); else `TestData` in the data root, as before. A
  value that is not a full path is an `InvalidOperationException` that names the variable and the
  value. For a PC whose data root is copied to a cloud drive: the recorded processor tests are
  about 12 GB.
- New `TestDataEnvironmentVariable`, `TestDataSubfolder` and `GetTestDataFromEnvironment()`.

### Changed — one rule for the data folder, with the RETROCORE_HOME variable (2026-12-26)
- **`RetroCorePaths.ResolveUserDataRoot()`** (new) is the one rule for where the user's data folder
  is, the same on Windows, WSL, Linux, macOS and GitHub Actions: the folder the environment variable
  `RETROCORE_HOME` names when it is set and not empty; else the folder the pointer file
  `data-root.json` in the user's `RetroCore` folder names; else that folder itself. The pointer file
  is only read. A pointer file that is there but broken is an `InvalidDataException` that names the
  file; a `RETROCORE_HOME` that is not a full path is an `InvalidOperationException`.
- **`GetRoot()`** follows that rule when no host or test gave folders. Before, it fell back to
  `GetPlatformRoot()` (Windows `Documents\RetroCore`, macOS `~/Library/Application Support/RetroCore`,
  Linux `$XDG_DATA_HOME/retrocore`), which never read the pointer file, so the tests and the
  programs looked in different folders on Linux and macOS.
- New `HomeEnvironmentVariable`, `FixedFolderName`, `PointerFileName`, `GetFixedFolder()`,
  `GetHomeFromEnvironment()` and `HomeFromVariableValue(value)`.
- `GetPlatformRoot()` is unchanged: the place the files were in before 2026-12-04, which the hosts
  take over on their first start.

### Added — a keyboard's PC keys in its key list (2026-12-09)
- **`PcKey`**, and `KeyDefinition.Id` / `KeyDefinition.PcKeys` (two optional constructor
  arguments): a key of a `KeyboardLayout` names the PC keys, with modifiers, that press it, so a
  machine's keyboard is one list. `KeyboardLayout.ClaimsPcKey` looks a PC key up.

### Changed — the pointer file replaces RETROCORE_ROOT (house UI guide section 17, settled 2026-12-04)
- **`RetroCorePaths`** no longer reads the `RETROCORE_ROOT` environment variable, and
  `RootEnvironmentVariable` is gone: the hosts name the data root from the pointer file
  `%USERPROFILE%\RetroCore\data-root.json` (RetroFrame `AppFolders`) and give it with `UseFolders`.
  The `%RETROCORE_ROOT%` startup-script variable stays (it is the data root).
- The data root holds everything: `GetSettingsRoot` is the data root itself (config.json at the top,
  where it always was), `GetThemesRoot` is `DATAROOT/Themes`, `GetCacheRoot` is `DATAROOT/Cache`;
  `SettingsSubfolder` is gone. `GetDataRoot` (the hidden folder) keeps `Logs` and `crash.log` only.
  `GetSettingsFileToRead` gives the file at the top of the data root.
- New **`HasGivenFolders`**, and **`UseFoldersUntilDisposed(home, data)`** with **`FoldersScope`**: a
  test gives its own temporary folders and the earlier ones come back on dispose.

### Added — a general command-line reader (2026-12-04)
- **`CommandLine.OptionTable`**, **`OptionSpec`**, **`OptionResult`**, **`OptionValues`**: a program
  declares each option once (names, kind of value, range or words, help line, .ini line, which
  programs use it and what it means where it is ignored); the table reads `--opt value` and
  `--opt=value`, keeps the other arguments, gives one sentence per problem naming the option and what
  it takes, and builds the help text. `OptionValues` reads a whole number, a percentage, a port, one of
  a list of words or a file that must exist the same way everywhere. No RetroCore knowledge, so it
  could move to RetroFrame. RetroCore's start options (Cli.Hosts `StartOptions`) are the first user.

### Changed — one home folder and one hidden folder (2026-12-04)
- **`RetroCorePaths.GetRoot`** is the RetroCore HOME (Settings, Machines, Exports): `RETROCORE_ROOT`,
  else the folder a host gave with the new **`UseFolders(home, data)`** (RetroFrame `AppFolders`,
  through Cli.Hosts `RetroCoreHome`), else the old platform folder.
- New: **`GetSettingsRoot`** (`HOME\Settings`), **`GetThemesRoot`** (`HOME\Settings\Themes`),
  **`GetExportsRoot`**, **`GetDataRoot`** (the hidden folder, `%LOCALAPPDATA%\RetroCore`),
  **`GetLogsRoot`**, **`GetCacheRoot`**, **`GetSettingsFileToRead`** (reads a settings file where it
  was until it is first saved in `Settings`), and the folder-name constants.

### Added
- **`IRunBehindDevice`** (2026-12-03) - a sleeping device with a processor of its own that the
  scheduler may let run behind the machine: `MaximumRunBehindNanoseconds` (its hardware limit) and
  `CanRunBehindNow` (false while it counts steps with the host in scheduler clocks). Its own timing stays
  exact; only what it starts by itself may be seen up to the machine's run-behind time late.
- **`ToolbarPanelOption`** (2026-12-02) - the `toolbar-panel` option (auto, none, usual) of every
  machine with an operator panel, declared on `IOperatorPanelMachine`.
- **Original operator panels** (2026-12-02) - `OperatorPanelLayout.IsOriginal` and `Shapes`
  (`OperatorPanelShape`), `OperatorPanelElement.PlaceAt`, lamp and toggle offsets, roller legends,
  levers, face text and angles of a rotary, and `OperatorKeyColour.Blue`.
- **`IWakeableDevice.AttachHostWake`** (2026-12-05) - a sleeping device's wake for work a host thread hands
  over (a byte, a deck, a key). Any thread calls it after queuing the work; the scheduler wakes the device
  on the machine thread at its next tick and rings the machine's wake bell. A default that does nothing,
  so existing devices are unchanged. Replaces looking for host work on a clock (`WakeClocks.NextLook`).
- **`WakeClocks.NextLook`** (2026-12-02) - the next look of a device that looks for host events at regular
  times, on whole multiples of its period, so many such devices look together.
- **`WakeClocks.Until`** (2026-12-02) - how many clocks a device may sleep when its next work is due at a
  known machine time; the call that ends the sleep comes before the due time.
- **`IMemoryDevice.Read16` / `Read32` / `Write16` / `Write32`** (2026-11-03) - a device can answer
  a halfword or word access in one call. The defaults go byte by byte in address order, the way the
  bus has always reached a device, so a device that does not override them sees no change.
- **`StorageImageSize` and `IStorageMountable.GetImageSizes` / `CreateImage`** (2026-11-03) - a drive
  lists the sizes of new, empty disk image it offers (cylinders, heads, sectors per track), and a new
  image is created at exactly one of them. The defaults offer nothing.
- **`[NoMediaDirectory(type)]` and `MediaDirectoryAttribute.ForMachine(type)`** - a model can take
  away a media folder it would inherit from its base class, for hardware it does not have; every
  reader of the folder declarations now goes through `ForMachine`. The Macintosh 128K and 512K
  no longer list a hard-disk folder (no SCSI port), 2026-11-03.
- **`IWakeableDevice`, `DeviceWake` and `SchedulerTick.Clocks`** (2026-11-03) - a scheduled device
  can sleep: after each call it answers how many of its own clocks pass before one has work
  (`ClocksUntilWork`, or `NoWorkUntilWoken`), and the scheduler skips them. The next call's
  `Clocks` says how many clocks it stands for (1 for an ordinary call). Before anything from
  outside changes the device (a register access, a received byte), the device calls the
  `DeviceWake` it was given, and the scheduler first hands it the clocks it slept through.
- **`IStorageMountable.MediaProblem(slotId, unit, path, deviceType)`** (2026-12-28) - the same question for a
  mount as a chosen kind of device (a SCSI target set to CD-ROM). Default: the answer without a kind.
- **`IStorageMountable.MediaProblem(slotId, unit, path)`** - says, before a mount, why a file
  cannot go into a unit, in plain words for the user; null when it can. A host asks it for
  every file it offers in a mount dialog, so an image the drive cannot read is marked and kept
  out instead of being mounted and read by the guest as "not a disk" (the Macintosh 512K
  and an 800K disk, 2026-11-02). Default: no problem with any file.

### Removed
- **`Media.OnlineMediaSourceAttribute`** — the web archives a machine's software comes from are
  no longer attributes on the machine classes. They moved into `Sources/online-sources.json`,
  shipped inside `RetroCore.Media.Catalogue`, so a machine package says nothing about websites. `IMediaCatalogueProvider`
  is unchanged; its docs now point at the JSON.

### Added
- **Register access widths** — `Chips.ChipRegisterAccessWidthAttribute` (on a register enum
  field: its size and the `Chips.AccessWidths` it takes), `Chips.IWrongWidthAccessDevice` (the
  chip is told of a refused access, to set its own error bit), `Chips.AccessWidthRule` and
  `ChipRegisterInspection.GetAccessWidthRules`. The memory space refuses an access of another
  width before any byte of it reaches the chip.
- **Release details** — `Media.MediaReleaseDetails` (emulator name, machine model, CPU, rating,
  genres) on every `MediaCatalogueItem` (`Details`, never null; `WithDetails`), and
  `Media.MediaRating` (score 0 to 100, votes, the database, its own score and id, `Stars`).
- **Site parameters** — `OnlineMediaSourceAttribute.Parameters` (`name=value` strings, read by
  `ParameterMap`) and `IMediaCatalogueProvider.UseParameters(root, parameters)`, which hands them
  to the provider and refuses what it does not take.
- **Storage drive models** — `Storage.StorageDriveModel` names one drive a unit can be (id,
  display name, description). `StorageDeviceType` can now list the drive models of its type
  with a default (`Models`, `DefaultModelId`, `HasModels`, `TryGetModel`), so a SCSI disk
  target can be a Sun disk, a Micropolis or a Seagate. `MountedMediaInfo.DriveModel` reports the
  model a unit holds. `IStorageMountable` gains `MountFile(..., deviceType, driveModel)` and
  `DescribeUnit(slotId, unit)`, both with default bodies so existing machines are unchanged.
- **Console byte trace** — `Machines.Console.ConsoleByteTrace` taps any number of console ports
  and records every byte the guest sends or receives into one bounded ring, drained as runs that
  share a port and a direction (`ConsoleTraceRun`); per-port `ConsoleTracePort` carries live TX
  and RX totals that run whether or not the port is traced. `ConsoleTraceFormatter.FormatLine`
  is the one hex-dump line layout every front end shows. The tap listens on the new
  `IConsoleOutputActivity.OnBytesEmitted` (the mirror of `IConsoleInputActivity`), raised in
  addition to delivery, because the delivery events give the burst subscriber precedence and a
  watcher on them would either steal bursts from a transport or miss them.
- **`Text.ByteSizeFormatter`** — one shared way to print a byte count ("512 B", "16 KB",
  "1.44 MB"): 1024-based units, a whole unit with no decimals, otherwise up to two, culture
  invariant. Replaces six private copies in the storage manager and the desktop windows.
- **Online media contract (`Media/`)** — `[OnlineMediaSource(siteId, root)]` lets a machine
  class say which web archive holds its software and where; `IMediaCatalogueProvider` is the
  per-site contract (browse, search, resolve files, download, invalidate index, and since
  2026-10-31 `UntypedItems`, `RecordExtensions`, `CheckForUpdates`, `IndexCheckedAtUtc` for
  typed releases and index change checks, `BuildIndex` with `MediaCatalogueItemsAvailable` to
  hand over an index as it grows; `MediaCatalogueItem.KnownExtensions` carries a release's media
  file types, `Cover` a listed screenshot and `Category` what the site files it under, `MediaCatalogueCapabilities.Indexed` says a site keeps an index), with
  `MediaCatalogueItem` / `MediaCatalogueFile` / `MediaCatalogueRelease` / `MediaCatalogueFolder`,
  `MediaCatalogueQuery`, `MediaCatalogueCapabilities` and the `MediaCatalogueProgress` delegate.
  Synchronous by project rule. Providers live in `RetroCore.Media.Catalogue`.
- **Bus activity (`Diagnostics/`)** — the bus-neutral model behind a live bus heat map, for any
  host: `BusActivityKind` (read / write / fetch / I/O / DMA / control / data / command),
  `BusActivityMap` (positions folded into cells, per-kind hit counts, fading heat, totals;
  single-threaded by design), `BusActivityRing` (lock-free single-producer ring for the
  emulation-thread to viewer hand-off, drops the oldest when behind), `IBusActivitySource` +
  `BusActivitySourceBase` (one bus as a stream of samples: name, position label, extent, kinds,
  attach / detach / pump, plain-words descriptions). Implementations live in each bus package
  (`MemoryBusActivitySource` in SystemBus, `IecBusActivitySource`, `ScsiBusActivitySource`,
  `AtaBusActivitySource`, `EconetBusActivitySource`); the host maps `DebugBuses` entries to them
  in `Emulation.Hosting.BusActivitySources`.
- **`MmuInspection` + `MmuSnapshot`** (`Cpu/`) — finds every `IMmuInspectable` a machine has
  (the CPU first, then bus chips, each once), takes a copy of status and mappings under the lock,
  tells which rows changed since the previous copy, parses an address box. Behind the Avalonia MMU
  inspector and its `HasMmu` menu gate; the Cli `mmu.*` commands can use the same discovery.
- **`MemorySearch` + `DebugByteReader`** (`Diagnostics/`) — "find in memory" shared by every
  front end: pattern syntax (hex pairs with or without separators, or ASCII text) and the
  bounded forward / backward scan through a side-effect-free byte reader.
- **`MemoryDumpFormatter` + `NumberBase`** (`Diagnostics/`) — dump numbers padded to the width a
  base needs for a bit width (hex / octal / decimal), the CPU's declared presentation mapped to a
  base, and byte joining in a CPU's byte order.
- **`ISystemBus.GetMemoryRegions()` + `MemoryRegionInfo` / `MemoryRegionKind`** — the whole
  memory map as the bus consults it: fast RAM and ROM ranges with their names, overlays with
  their live enabled state, memory-mapped devices, per memory space. Default empty; the
  canonical `SystemBus` implements it. Built for the host's Memory Map window, which used to
  reflect into the bus's private arrays for this.
- **`ChipRegisterInspection`** (`Chips/`) — the one place that turns a chip's `[Chip]`,
  `[ChipRegisterMap]`, `[ChipIndirectRegisterMap]` and `[ChipRegisterBits]` attributes into
  something a tool can show: `DescribeRegisters` (one `ChipRegisterDescriptor` per register,
  stride and base offset applied), `ReadRegister` (debug-safe peek by default, live on request,
  indirect register files by channel), `WriteByte`, `DecodeBits` (`ChipBitDecode` per enum
  member, multi-bit fields included), name/number resolution and radix parsing. The Cli
  `chip.*` commands and the Avalonia chip inspector both go through it, so a chip decorated
  once is inspectable everywhere and the two surfaces cannot drift apart.
- **`ChipDiscovery.Collect` / `CollectVisible`** — walks every device list on an `ISystemBus`
  (registered, memory, 8- and 16-bit I/O, per-space, scheduled), reports each chip once with
  its memory-space name and scheduler frequency. Lifted from the Cli host's attach snapshot.
- **`KeyOutputKind.KeyCode` and `KeyOutput.Code(byte)`** — an on-screen key that sends one raw key
  code as the machine's own keyboard would, for keyboards on a serial line whose keys have no host
  key to stand in for them (a terminal's ROLL UP, DEL CHAR, ER PAGE). The machine takes it through
  `IKeyCodeMachine.SendKeyCode` in Machines.Base.
- **`IQueuedInputConsole`** — a console port that queues what `TryWriteByte` is given (from any
  thread) and hands it to its chip only from `DeliverQueuedInput`, which the machine thread calls.
  The machine is one thread; this is the hand-off for transports and paste.
- **`IIODevice.PeekPort` / `IMemoryDevice.PeekByte`** — debug-safe read
  default-interface methods. Forward to `ReadPort` / `ReadByte` by
  default; chips with side-effecting reads override to return state
  without mutating it. Used by the Cli `chip.read` / `chip.decode` /
  `chip.dump` commands so a status register isn't accidentally cleared
  by a debugger peek.
- **`ISystemBus.GetMemoryDevices()` / `GetIODevices()`** — default
  no-op interface methods; the canonical `SystemBus` overrides them to
  return the memory mapper's / 8-bit IO port mapper's device list. Used
  by tooling that enumerates every chip on the bus.
- `ChipRegisterMapAttribute` — class-level attribute linking a chip to
  its register-offset enum.
- `ChipRegisterBitsAttribute` — applied to register-enum values to
  declare a `[Flags]` bit-decode enum and access semantics.
- `RegisterAccess` enum —
  `Unspecified | ReadOnly | WriteOnly | ReadWrite | ReadHasSideEffects`.
- Initial package skeleton carved out of the RetroCore monorepo.
- `ISystemBus`, chip contracts (`IChip`, `IMemoryDevice`, `IIODevice`,
  `IIODevice16`, `IEnhancedSchedulableDevice`).
- Bus contracts (`ICartridge`, `IMemoryView`, `CartridgeType`).
- Memory enums (`Endian`, `DataSize`, `MemoryAccessType`, `ReadFlags`).
- Named event delegates replacing `EventHandler<T>` and bare `Action<>`.
- `IMemoryStreamer` minimal diagnostic contract.
