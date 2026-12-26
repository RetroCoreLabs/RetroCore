# System/360 and System/370 channels and devices: detailed plan

Built: the channel package (`RetroCore.Buses.S370Channel`) and every device of section 6, on the
device list of `RetroCore.Machines.S370`; MVS 3.8J (TK5) IPLs to its master console. This file is
kept as the design record; what is still to do is in `src/Machines/Ibm/RetroCore.Machines.S370/TODO.md`.

This is the detailed design behind the channel, device and IPL steps of `s370-io-plan.md` (same folder). The CPU side is
in `s370-cpu-plan.md`. **Goal: IPL MVS 3.8J to the master console prompt.**

Words used in this document, explained once:

- **channel**: the part of the machine that moves data between main storage and devices on its
  own while the CPU runs other code. The CPU starts it, the channel interrupts when done.
- **control unit / device**: the box that runs a disk, printer or terminal, and the unit itself.
  In this design both are one C# object.
- **unit address**: the 12-bit address `cuu` = channel number (c) and unit (uu), e.g. `00C`.
- **CAW** (channel address word, storage address 72): where the channel program starts.
- **CCW** (channel command word, 8 bytes): one step of a channel program: command, data address,
  flags, byte count.
- **CSW** (channel status word, address 64): what the channel stores to tell the program how it
  ended.
- **IPL** (initial program load): booting the machine from a device.
- **CKD** (count-key-data): IBM disks store variable-length records, each with a count field, an
  optional key and the data.
- **machine time**: time counted in emulated CPU clocks by the DeviceScheduler. No host clock.
- **EBCDIC**: IBM's 8-bit character code.

## 1. What exists today (read, 2026-12-01)

- `src\CPU\RetroCore.CPU.S370\src\S370Opcodes.cs`: SIO (9C), TIO (9D), HIO (9E), TCH (9F) and
  STIDC (B203) are rows with handler `S370Handlers.NotModeled`. Bit 15 of the instruction tells
  SIO/SIOF, TIO/CLRIO and HIO/HDV apart (comment in the same file).
- `src\Machines\Ibm\RetroCore.Machines.S370\src\S370MachineBase.cs`: storage built with
  `MachineBuilder().Memory().Ram(...)`, `IProgramLoadable` copies a `.core` image to 0 and loads
  the PSW from 0. `Run` calls `_cpu.ExecuteOne()` in batches; no DeviceScheduler yet.
  Machines `s360-generic` and `s370-generic` with `[Machine(...)]`.
- Framework pieces this design uses (all read):
  - `src\Core\RetroCore.Machines.Base\src\MachineBase.cs`: `DeviceScheduler`
    property (null until `EnableDeviceScheduler`), `CharacterDevices`
    (`CharacterDeviceManager`), `Storage` (`StorageSlotRegistry`) and the `IStorageMountable`
    surface, `StorageManager` / `AddController`.
  - `src\Core\RetroCore.Machines.Base.Scheduler\src\DeviceScheduler.cs`:
    `RegisterDeviceByFrequency`, `ProcessTicks(int cpuCycles)`, `CurrentTime` as `EmuTime`.
  - `src\Core\RetroCore.Abstractions\src\Scheduling\IWakeableDevice.cs`: a device
    says how many clocks it has nothing to do (`ClocksUntilWork`, `NoWorkUntilWoken`) and gets a
    `DeviceWake` delegate. This is exactly what a channel needs: sleep until an operation ends.
  - `src\Core\RetroCore.Abstractions\src\Storage\IStorageMountable.cs`: slots,
    units, `MountFile`, `MediaProblem`, `DescribeUnit`, `CreateImage`.
  - `src\Core\RetroCore.Abstractions\src\Machines\Console\IMachineConsole.cs` and
    `ICharacterDeviceRegistry.cs`: byte-stream consoles (`TryWriteByte`, `OnBytesOutput`,
    `Encoding`) that the cli and the Avalonia app attach to.
  - `src\Core\RetroCore.Abstractions\src\Chips\ChipAttribute.cs` and the
    `retrocore-chip-cli-decoration` skill: `[Chip]` / `[ChipRegisterMap]` for `chip.*` commands.
  - `Nuget\_shared\localfeed\`: RetroIO packages, among them `RetroIO.Storage.Core`,
    `RetroIO.Storage.Local` and **`RetroIO.Protocols.Tn3270`** (a TN3270 protocol package
    exists; what it contains is not verified - read it before step D4).
- Naming: `NAMING.md` in the RCL standards folder gives the roots `RetroCore.CPU.*`, `.Chips.*`, `.Buses.*`,
  `.Devices.*`, `.Machines.*`; storage belongs to `RetroIO.*`.
- **Not verified:** how a machine adds its own `.ini` commands. The only command module found in
  the time spent was `src\Commands\RetroCore.Commands.BuiltIn\src\Modules\NetworkCommandModule.cs`
  (`net.forward`). Step M1 starts by finding the machine-command hook; if there is none, that is a
  question for Ronny, not a new mechanism made up on the side.

## 2. Packages

One shared channel mechanism; each device family supplies only its own commands, sense data and
media.

| Package | Holds | Depends on |
|---|---|---|
| `RetroCore.Buses.S370Channel` | channel subsystem: CAW/CCW/CSW, chaining, channel types, I/O instructions' device side, interruption queue, IPL sequence, the `IS370Device` interface, EBCDIC tables | Abstractions, Scheduler |
| `RetroCore.Devices.S370.Console` | 1052, 3215 | Buses.S370Channel |
| `RetroCore.Devices.S370.Display` | 3270 local (3274/3272 non-SNA) | Buses.S370Channel, RetroIO.Protocols.Tn3270 (if it fits) |
| `RetroCore.Devices.S370.UnitRecord` | 2540 / 3505 reader, 2540 punch, 1403 printer | Buses.S370Channel |
| `RetroCore.Devices.S370.Dasd` | CKD disks 2311, 2314, 3330, 3350 (one CKD engine, a geometry table per model) | Buses.S370Channel, RetroIO.Storage.Core |
| `RetroCore.Devices.S370.Tape` | 3420 with AWS files | Buses.S370Channel |
| `RetroCore.Machines.S370` (exists) | machines, device lists, IPL button, `.ini` commands | all above |

The CPU package does not reference the channel package. The CPU gets one small interface it
calls for the I/O instructions (`IS370ChannelSubsystem`, below), the machine joins them. This
keeps `RetroCore.CPU.S370` testable alone, as today.

Reading the CKD image formats (section 6.5) is storage, so it belongs in RetroIO
(`RetroIO.Storage.Ckd`, a new package there). **Open question 1**: whether that is wanted, or the
reader lives inside `RetroCore.Devices.S370.Dasd`.

## 3. Channel subsystem

Authority: GA22-7000-4 chapter "Input/Output Operations" (CAW, CCW, chaining, CSW, condition
codes of each I/O instruction) and chapter "Interruptions" (I/O interruption, masks);
GA22-6821-8 section "Input/Output" for System/360 differences; GA22-6974 (channel to control
unit OEM interface) for the status bits and the order of initial selection, busy and
status presentation.

### 3.1 Parts

- `S370ChannelSubsystem`: owns up to 16 channels, the interruption queue, and the device table
  (a flat array indexed by the 12-bit unit address, 4096 entries, null = not there).
- `S370Channel`: one per channel number, with its type (byte multiplexer, selector, block
  multiplexer) and its sub-channels.
- `S370Subchannel`: the running state of one channel program: current CCW, address, count,
  flags, the status waiting to be stored. A selector channel has one; a multiplexer channel has
  one per device (shared sub-channels for some control units are not modelled at first; say so
  in the code).

### 3.2 Running a channel program

1. SIO (or SIOF) with address `cuu`: the CPU calls `StartIo(cuu, caw)`. The channel reads the
   CAW at 72 (key bits 0-3, address bits 8-31), fetches the first CCW, checks it (program
   check: bits 37-39 not zero, count zero, invalid address, command code `x0` / TIC first),
   and offers the command to the device ("initial selection").
2. The device answers with an initial status. Zero status = accepted; condition code 0 for SIO.
   Busy, or unit check at once = CSW stored, condition code 1. Channel or sub-channel busy =
   condition code 2. Device not there = condition code 3. (Table in GA22-7000-4 under "START I/O".)
3. Data moves one CCW at a time, between storage and the device, in **machine time**: the
   device says how many bytes it can move and when (section 3.5).
4. At the end of a CCW, the flags decide:
   - **CD** (chain data, bit 32): next CCW gives a new address and count, same command.
   - **CC** (chain command, bit 33): when the device gives channel end + device end without
     unit check / unit exception, the next CCW's command starts. Status modifier (SM) skips
     one CCW (used by search commands on disks).
   - **SLI** (suppress length indication, bit 34): a count that does not match the record is not
     reported as incorrect length.
   - **SKIP** (bit 35): data read is not stored, address is not moved.
   - **PCI** (program-controlled interruption, bit 36): queue an interruption with the PCI bit
     in the CSW while the program goes on.
   - **TIC** (transfer in channel, command code `x8`): jump to another CCW; two TICs in a row
     = program check.
   - Read backward (command `xC`): data goes to storage from the end of the area downwards.
5. Incorrect length: the device ends before the count is used, or has more data than the count.
   Reported unless SLI is set; it stops chaining.
6. Channel end then device end: the CSW (key, CCW address + 8, unit status, channel status,
   residual count) is queued as an I/O interruption.

### 3.3 Channel types

- **Byte multiplexer** (channel 0 on most models): many slow devices at once, each with its
  own sub-channel. Used for console, reader, punch, printer.
- **Selector**: one device at a time; while a program runs, SIO to any device on it gets
  condition code 2.
- **Block multiplexer** (System/370 only): several devices at once, one block at a time each;
  disconnects during seeks. Needed for disks under MVS with more than one volume busy.
- The type is a per-channel setting in the machine configuration. System/360 machines refuse
  block multiplexer.

### 3.4 Instructions and condition codes

Each is listed with the manual sections that give its table of results. All are in GA22-7000-4
"Input/Output Instructions"; System/360 has SIO, TIO, HIO, TCH only.

| Instruction | What it does | Condition codes (summary; the manual table wins) |
|---|---|---|
| SIO | start a channel program | 0 started, 1 CSW stored, 2 busy, 3 not operational |
| SIOF (bit 15 = 1) | start, but the CPU does not wait for initial selection | 0 started (errors come later as an interruption with deferred condition code in the CSW), 1/2/3 as SIO |
| TIO | ask device state; clears a pending interruption of that device | 0 available, 1 CSW stored, 2 busy, 3 not operational |
| CLRIO (bit 15 = 1) | stop a program, keep its state in the CSW | 0 no operation, 1 CSW stored, 2 busy, 3 not operational |
| HIO | halt the device or sub-channel | 0 interruption pending, 1 CSW stored, 2 burst, 3 not operational |
| HDV (bit 15 = 1) | halt one device only | same codes, own table |
| TCH | ask channel state | 0 available, 1 interruption pending, 2 burst mode, 3 not operational |
| STIDC | store channel type and model at 168 | 0 stored, 1 CSW stored, 2 busy, 3 not operational |

These run on the machine thread inside the CPU instruction; nothing waits on another thread.

### 3.5 Timing in machine time

- The channel subsystem is one `IWakeableDevice` registered on the machine's DeviceScheduler at
  the CPU clock rate of the model. It keeps a small sorted list of "next event at clock N"
  entries (fixed-size array, no allocation in the run loop).
- A device reports, per operation, how long each part takes: time to first byte (seek,
  rotation, card feed), and a data rate. The channel turns these into clock counts. Values come
  from the device manuals (e.g. 1403 lines per minute, 3330 rotation 16.7 ms, 2540 1000 cards
  per minute). Where a manual gives no figure, the value is ours and the code says so.
- With nothing running, `ClocksUntilWork` returns `NoWorkUntilWoken`; SIO wakes it.
- `S370MachineBase.Run` gains a `DeviceScheduler.ProcessTicks(cycles)` call after each
  instruction batch, using the CPU's cycle count (CPU cycle counts per instruction are a CPU-plan
  item; until they exist, each instruction counts one clock and the code says so as a known
  timing gap in BUGS.md, not as a hidden default).

### 3.6 I/O interruptions

- One queue per channel, ordered by arrival. A pending interruption is taken when the PSW
  allows it:
  - **BC mode**: system mask bits 0-5 enable channels 0-5; bit 6 enables channels 6 and up
    (GA22-7000-4 "Program Status Word"; System/360 has bits 0-6 for channels 0-6 and bit 7
    external).
  - **EC mode**: PSW bit 6 (I/O mask) together with control register 2, one bit per channel
    (bit 0 = channel 0).
- Taking it: store the CSW at 64, the device address at old-PSW bits 16-31 (BC) or at storage
  location 186 (EC), swap old/new I/O PSW at 56 / 120. The swap code is in the CPU (C1).
- The CPU asks the channel subsystem "is an interruption pending for these enabled channels?"
  between instructions via one field (a 16-bit pending mask), so the check costs one AND.
- Attention from a device with no program running (console key, 3270 Enter) is queued as an
  interruption with just the attention bit.

### 3.7 CPU side interface (sketch)

```csharp
/// <summary>The channel side of the I/O instructions, called by the CPU on the machine thread.</summary>
public interface IS370ChannelSubsystem
{
    /// <summary>Bit n set = channel n has an interruption waiting.</summary>
    ushort PendingChannels { get; }

    /// <summary>SIO / SIOF. Returns the condition code; stores the CSW when the code is 1.</summary>
    int StartIo(ushort unitAddress, bool fast);

    /// <summary>TIO / CLRIO.</summary>
    int TestIo(ushort unitAddress, bool clear);

    /// <summary>HIO / HDV.</summary>
    int HaltIo(ushort unitAddress, bool deviceOnly);

    /// <summary>TCH.</summary>
    int TestChannel(int channel);

    /// <summary>STIDC.</summary>
    int StoreChannelId(int channel);

    /// <summary>Take the oldest interruption of an enabled channel: CSW stored, address returned.</summary>
    bool TryTakeInterruption(ushort enabledChannels, out ushort unitAddress);
}
```

## 4. Device interface

Authority for status bits: GA22-7000-4 "Unit Status" and "Channel Status"; GA22-6974 for
the order a control unit presents them.

```csharp
/// <summary>Unit status byte as stored in CSW bits 32-39.</summary>
[Flags]
public enum S370UnitStatus : byte
{
    None = 0,
    /// <summary>The device wants attention (operator key, 3270 Enter).</summary>
    Attention = 0x80,
    /// <summary>Status modifier: search matched, or skip the next CCW.</summary>
    StatusModifier = 0x40,
    /// <summary>Control unit end.</summary>
    ControlUnitEnd = 0x20,
    /// <summary>The control unit was busy.</summary>
    Busy = 0x10,
    /// <summary>Channel end: data transfer is over.</summary>
    ChannelEnd = 0x08,
    /// <summary>Device end: the device has finished.</summary>
    DeviceEnd = 0x04,
    /// <summary>Unit check: an error; the reason is in the sense bytes.</summary>
    UnitCheck = 0x02,
    /// <summary>Unit exception: an unusual end (end of file, tape mark).</summary>
    UnitException = 0x01,
}

/// <summary>Called by a device when it has status to give with no command running.</summary>
/// <param name="device">The device.</param>
/// <param name="status">The status, usually <see cref="S370UnitStatus.Attention"/>.</param>
public delegate void S370AsyncStatus(IS370Device device, S370UnitStatus status);

/// <summary>One I/O device as the channel sees it. All calls come on the machine thread.</summary>
public interface IS370Device
{
    /// <summary>The 12-bit unit address, channel and unit.</summary>
    ushort UnitAddress { get; }

    /// <summary>Device type for sense-ID and the configuration list (e.g. 0x3330).</summary>
    ushort DeviceType { get; }

    /// <summary>Raised for attention and other status with no program running.</summary>
    event S370AsyncStatus? AsyncStatus;

    /// <summary>
    /// Initial selection: the channel offers a command. Returns the initial status
    /// (None = accepted, Busy, UnitCheck with sense set, ...).
    /// </summary>
    S370UnitStatus StartCommand(byte command, int count, bool chained);

    /// <summary>
    /// Move data. For a write, <paramref name="data"/> holds bytes from storage; for a read
    /// the device fills it. Returns how many bytes were moved and whether the record ended.
    /// </summary>
    int Transfer(Span<byte> data, out bool recordEnded);

    /// <summary>Machine-time cost of the next step, in nanoseconds of emulated time.</summary>
    long NextStepTimeNs { get; }

    /// <summary>Ending status when the command is done (CE, DE, UC, UE, SM).</summary>
    S370UnitStatus EndCommand(bool incorrectLengthSeen);

    /// <summary>Halt from HIO / HDV / reset.</summary>
    void Halt();

    /// <summary>Sense bytes for command 04 (and for sense after unit check).</summary>
    ReadOnlySpan<byte> Sense { get; }

    /// <summary>System reset and IPL reset.</summary>
    void Reset();
}
```

Each device is also decorated with `[Chip]` and a `[ChipRegisterMap]` of its sense bytes and
state (see the `retrocore-chip-cli-decoration` skill), so `chip.read` shows it in the cli.

## 5. EBCDIC

- One table pair in the channel package: EBCDIC to Unicode and back. Which code page:
  **Open question 2**. Options: code page 037 (US/Canada, the common modern choice); the
  original System/370 "EBCDIC" chart in GA22-7000-4 Appendix (characters printable on a 1403
  TN chain only); both, selectable per console with an `.ini` setting.
- The CPU never translates; only console, printer, display and the host-side card-deck loader
  do.

## 6. Devices, in build order

### 6.1 1052 / 3215 console printer-keyboard

- Commands: write no carriage return (01), write with carriage return (09), read (0A), sense
  (04), no-op / control (03), audible alarm (0B). The "request" key gives attention.
- Reaches the user as an `IMachineConsole` named `console0` registered with
  `CharacterDevices.RegisterDevice`; cli and Avalonia already attach to that (same path as a
  serial console). The device converts EBCDIC to UTF-8 bytes; input bytes are buffered until
  Enter and then given to a pending read. A host key is mapped to "request" (which key:
  decided in the step, documented in help).
- Manual: IBM 3210/3215 Console Printer-Keyboard component description (bitsavers, form number
  **not verified**); 1052 in "IBM 2150 / 1052" manuals (**not verified**).

### 6.2 3270 local display

- **What MVS 3.8J needs - not fully verified.** From memory, the MVS 3.8J system generation
  allows console types 3277 (3270), 3215, 1052 and 2250; the public TK4- build uses a 3270 at
  address 010 as master console and a 3215-type device as a second console (TK4- user manual,
  scribd and peppe8o copies found, not read). So a 3215 may be enough to see the IPL messages;
  a 3270 is needed to run the system the way the public builds are set up. Check in the TK4-
  CONSOLxx / SYSGEN deck before step D4.
- Commands: write (01), erase/write (05), read buffer (02), read modified (06), select (0B),
  sense (04), no-op (03). Data stream: orders SBA, SF, IC, RA, EUA, PT with 12-bit/14-bit
  addresses; AID byte on Enter/PF/PA keys. Manual: IBM 3270 Information Display System
  Component Description, GA27-2749 (**number not verified**).
- Reaches the user two ways: a TN3270 port (RetroIO.Protocols.Tn3270 if it fits, so any
  tn3270 client works), and a built-in 80x24 screen as an `IDisplayChip` so the Avalonia window
  and the cli's display commands show it. Which first: **open question 3**.

### 6.3 Card reader 2540 / 3505 and punch

- Read (02), feed, sense; end of deck gives unit exception. A deck is a host file: 80-byte
  EBCDIC binary records, or ASCII text lines converted to EBCDIC (selectable on mount).
- Mount through `IStorageMountable` slot `reader`, unit = device.
- This is the first IPL device: a stand-alone program on cards.
- Manual: IBM 2540 Component Description A21-9033 (**not verified**).

### 6.4 1403 printer

- Write with carriage control (01, 09, 11, 19, ... space/skip codes), skip to channel (8B..),
  sense. Output to a host text file (UTF-8, form feed on channel 1 skip), one per printer,
  path set by `.ini`. Manual: IBM 1403 Component Description A24-3073 (**not verified**).

### 6.5 CKD disks 2311, 2314, 3330, 3350

- One CKD engine; per model a geometry row (cylinders, heads, track size, timing) from each
  model's component description. Cross-check figures: Hercules `dasdtab.c` has 2311: 200 cyl,
  10 heads, track 3625; 2314: 200 cyl, 20 heads, track 7294; 3330-1: 404 cyl, 19 heads, track
  13030 (read 2026-12-01; the IBM manuals are the authority).
- Commands: seek (07), seek cylinder (0B), seek head (1B), set file mask (1F), recalibrate (13),
  search ID equal / high / high-or-equal (31/51/71), search key (29...), search HA (39),
  read HA (1A), read R0 (16), read count (12), read data (06), read key and data (0E),
  read CKD (1E), read multiple CKD (5E), read IPL (02), write data (05), write key and data
  (0D), write CKD (1D), write R0 (15), erase (11), sense (04), reserve/release (B4/94),
  TIC handled by channel. Status modifier on a search match makes the channel skip the TIC.
- Image formats in the public MVS 3.8J builds: TK4- and TK5 ship Hercules images; Hercules'
  own header names are `CKD_P370` (plain) and `CKD_C370` (compressed, "CCKD")
  (`dasdblks.h`, read). Which of the two TK4- ships: **not verified** - the search results say
  TK4- DASD are compressed CCKD, which needs zlib and possibly bzip2 per track. The step starts
  by opening a real TK4- volume and dumping its first 512 bytes.
- The plain format is: a 512-byte header (type, heads, track size, ...), then one fixed-size
  slot per track holding the home address, R0 and records, ending with eight FF bytes. The
  compressed format adds a level-1/level-2 lookup table and per-track compression.
- Mount through `IStorageMountable` slot `dasd`, unit = unit address; `MediaProblem` refuses a
  file whose device type does not match the drive model; `CreateImage` makes an empty volume.
- Manuals: IBM 3330 Reference Manual GA26-1615 and 3350 GA26-1638, 2314 A26-3599,
  2311 A26-5988 (**all numbers not verified**; check on bitsavers.org/pdf/ibm/ before citing
  in code).

### 6.6 3420 tape with AWS files

- Read, write, read backward, write tape mark, rewind, rewind-unload, forward/back space block
  and file, sense. AWS file: each block has a 6-byte header (this block length, previous block
  length, flags new-record 80, tape-mark 40, end-of-record 20) - from Hercules `tapedev.h`
  as cross-check; the IBM side is the 3420 component description GA32-0021 (**not verified**).
- Needed for MVS install tapes; not on the path to IPLing an installed TK4- system.

## 7. Real IPL

GA22-7000-4 "Initial Program Loading": system reset; the channel does a read IPL (command 02,
count 24, address 0, flags command chain + SLI) to the chosen unit; the 24 bytes are a PSW at 0
and two CCWs at 8 and 16; chaining continues from address 8; when it ends with no error the
unit address is stored (BC: old-PSW bits 16-31 at 2-3; EC: location 186) and the PSW at 0 is
loaded. Errors leave the CPU stopped with the load light on.

- New `S370MachineBase.Ipl(ushort unitAddress)`; `.ini` command `ipl 00C` and help line.
- The `.core` loader stays for the generic machines (stand-alone CPU tests); it is not an IPL
  and its comment says so.
- For disks, read IPL reads record 1 of cylinder 0 head 0 (the disk manual is the authority).

## 8. Machine configuration

- Device list per machine, set by `.ini` lines (and help lines), e.g.
  `dev.add 00C 2540R`, `dev.add 01F 3215`, `dev.add 150 3350 mvsres.3350`,
  `chan.type 1 block`, `storage 8M`, `ipl 150`.
- Named models after the generic ones: a 360/40 and a 370/158 (storage size per model, CPU
  identity for STIDP, channel types). Exact storage size options per model from the model's
  functional characteristics manual (**not verified**).
- A "MVS 3.8J (TK4- layout)" configuration file with the device addresses the TK4- system
  expects (read from its Hercules configuration file when it is on disk; **not verified**).

## 9. Ordered work list with CPU dependencies

| Step | Work | Needs from the CPU |
|---|---|---|
| C1 | I/O interruption swap (BC), system mask bits 0-6, pending-check hook | BC interruption code exists; add the I/O class |
| H1 | Channel package: device table, CAW/CCW, chaining, CSW, SIO/TIO/HIO/TCH, BC masks, scheduler | C1 |
| D1 | 3215/1052 console, `console0`, EBCDIC table | H1 |
| R1 | Card reader + real IPL from a deck; stand-alone "hello" deck on the console | H1, D1 |
| D2 | 1403 printer | H1 |
| K1 | CKD engine + plain image format, 2311/2314 first (System/360 stand-alone programs) | H1 |
| K2 | 3330/3350 geometries; compressed format reader | K1 |
| C2 | EC mode PSW, control registers 0/2, I/O interruption in EC mode, SIOF, CLRIO, HDV, STIDC, block multiplexer | CPU-plan EC mode |
| C3 | Storage keys on channel data transfer (CAW key against storage key) | CPU-plan SSK/ISK |
| C4 | TOD clock, clock comparator, CPU timer, external interruptions | CPU-plan |
| C5 | DAT (channel uses real addresses; MVS builds real CCWs; no channel change needed) | CPU-plan DAT |
| D4 | 3270 display (local) | H1, C2 |
| T1 | 3420 tape AWS | H1 |
| M1 | Named 370 model, `.ini` device list, MVS 3.8J IPL to master console | all above |

## 10. Tests

All unit tests use values from the manuals, in each package's `tests` folder; no hard waits.

- **Channel (H1)**: each CCW flag alone and in pairs (CD, CC, SLI, SKIP, PCI), TIC, two TICs,
  program checks on a bad CCW, incorrect length with and without SLI, read backward, every
  condition code row of each I/O instruction (one test per table row), masks block and release
  an interruption, PCI interruption while the program goes on. A test device inside the test
  project supplies data and status.
- **Timing**: an operation of known length ends on the expected scheduler clock; nothing runs
  when no I/O is pending (the scheduler is not called).
- **Console**: write with/without carriage return produces the expected UTF-8; read gets the
  typed line in EBCDIC; request key gives attention.
- **Reader / IPL (R1)**: the IPL of a 3-card deck loads the PSW and runs; a deck that ends early
  gives unit exception.
- **CKD (K1/K2)**: search ID equal + TIC loop finds a record; read IPL from cylinder 0;
  write CKD then read back; image header checks; compressed track read matches the plain image
  of the same volume.
- **Milestones, [Explicit]** (long, run by name):
  1. IPL a stand-alone card deck that writes to the console (deck built in the test from bytes
     given in the test, no outside file).
  2. IPL a stand-alone program from a CKD volume.
  3. MVS 3.8J IPL from the TK4- volumes to the master console prompt (`IEE` messages, then the
     reply prompt), proving the screen/console text; needs the TK4- image on the media root,
     skipped-as-failed when missing per the testing skill.

## Decisions (Ronny, 2026-12-01)

- **Disk images:** the count-key-data image reader and writer is a new RetroIO package,
  `RetroIO.Storage.Ckd`. Later, RetroCommander may use it to read and write these disks.
- **EBCDIC:** code page 037 is the default. The table is chosen in the machine's settings,
  the same way as every other RetroCore machine setting, NOT with a new `.ini` line. Where
  this plan says ".ini setting", read "machine setting".
- **3270:** a TN3270 network port comes first, so any 3270 terminal program can connect.
- **MVS source:** the TK5 kit (MVS 3.8J with MVS already installed), which Ronny already has
  from Hercules. Where it is on disk, and its disk image format, are to be checked before the
  disk step.

## TK5 facts (read from disk by the hyperion session, 2026-12-01)

Kit folder (outside the repository): the Hercules `mvs-tk5` folder; its config is
`conf/tk5.cnf`, started by `mvs.bat`.

- Machine in the config: 370 architecture, CPU model 3033, 16 MB, one CPU.
- **Disks are 3390, 3380 and 3350, not 3330.** The IPL disk (the system residence volume) is
  `tk5res.390` at address 390, a 3390. Other volumes are catalogue, libraries, TSO, work,
  paging (3350 at 248) and spool (3350 at 249).
- **The disk images are COMPRESSED** (header `CKD_C370`), not plain `CKD_P370`. So
  `RetroIO.Storage.Ckd` must read the compressed format from the start, or the images are
  converted first. Not verified: the header fields after the magic (heads, track size,
  device-type byte).
- **Console:** by default a 3215 at address 009, with commands typed after a leading "/".
  An optional set-up adds a 3270 console at 010. So the 3215 console alone is enough for the
  first IPL. Which device MVS treats as its master console is set inside MVS (system
  generation and parmlib) and is not verified.
- **IPL:** from 390 with no load parameter. MVS then asks IEA101A ("specify system
  parameters"), answered with an empty reply.
- Other devices: printers 002 (3211) and 00E, 00F, 30E (1403); card readers 00C (3505) and
  10C; punches 00D and 10D (3525); tape 480 (3420); local 3270s at 0C0-0C6 and 3C0-3C7.
- **Warning:** the kit turns on instructions that a real System/370 does not have (an
  extension set, the message-security (crypto) instructions, and a TCP/IP instruction). The
  3390/3380 disks also arrived after the 370. A real-370 machine may therefore not boot TK5
  unchanged. This needs a decision before the MVS step.

## 3270 path (Ronny's diagram, 2026-12-01)

Diagram: `hercules-3270-flow.svg` in the S370 machine folder of the RetroCore documents
(outside the repository). Six parts from left to right: guest OS, CPU, channel, 3270 device,
TN3270 server, 3270 client program.

- **Writing a screen:** the OS builds the 3270 data stream in storage and a channel command
  (Erase/Write), then issues Start I/O. The channel passes each command to the 3270 device,
  which changes the local command code into the remote code (for example 05 becomes F5) and
  sends the stream over TCP to the client. At device end the CPU takes an I/O interruption,
  and the OS knows the write is done.
- **A key press:** the client sends the key (AID), the cursor address and the changed fields.
  The 3270 device keeps them and raises Attention. The OS takes the I/O interruption, issues
  Read Modified, gets the kept bytes, and another interruption says the input has arrived.
- Not verified in the diagram: which thread runs the channel commands, and the exact status
  bits on each path. In RetroCore everything runs on the machine thread; the TCP side hands
  bytes to it through a queue.

## Configuration, not fixed values (Ronny, through hyperion, 2026-12-01)

Nothing in the CPU, the channel code or the machine may assume one machine. The TK5 set-up
above is ONE example configuration, never a built-in.

- **Machine settings, all configurable:** main storage size, CPU architecture (System/360 or
  System/370), installed facilities (extended control, translation, MVS assists ...), CPU
  identity for STIDP (model, serial), storage-key start values, and the IPL device address
  and load parameter. The generic machines' 16 MB is only their default.
- **Device table:** any number of entries, each "device address, device type, arguments"
  (for example `0390 3390 tk5res.390`, `0009 3215-C`, `000C 3505 ...`), on any channel and
  control unit. Any mix of disks, consoles (1052, 3215, 3270), printers, readers, punches,
  tape, channel-to-channel adapters and communication controllers.
- **Pluggable device handlers looked up by type name:** each device package registers its
  types ("3215", "3270", "3390", "1403", "3420", ...) in a handler registry; the machine
  builds each table entry by looking up its type and passing it the arguments. The channel
  code only sees the device interface; it never names a device type, address or count.
- **Where the table lives:** in the RetroCore machine settings, the way every RetroCore
  machine is configured (Ronny, 2026-12-01: no new .ini files). Not decided yet: whether a
  Hercules configuration file (like TK5's `conf/tk5.cnf`) can also be read in as a way to fill
  the settings.
- Tests build their own small device tables; no test or default depends on TK5's addresses.

### Built 2026-12-02: the device table as settings

- `device0` ... `device15`: each a dropdown of device types (none, 3215, 3210, 1052, 3270) with one
  field per value; text form `TYPE:ADDRESS[:VALUES]`, address 3 hex digits (channel, device);
  a 3270 adds TCP port (0 = any free), model 2-5 and an IPv4 listen address.
- `channel0` ... `channel15`: byte-multiplexer (chosen default) or block-multiplexer.
- Types are looked up by name in `S370DeviceRegistry`. The dropdown list is fixed in the code,
  so a type registered at run time works in arguments and .ini lines but not in the dropdown.
- Default list (a chosen default): one 3215 console at 009.
- Not yet settings: CPU facilities.
