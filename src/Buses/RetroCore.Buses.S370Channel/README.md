# RetroCore.Buses.S370Channel

The IBM System/360 and System/370 channel subsystem for RetroCore: the part between the CPU's
I/O instructions and the devices.

- Channel address word (CAW), channel command words (CCW), channel status word (CSW), in the
  formats of GA22-7000-4 "Input/Output Operations" (pages 209-211, 227-228).
- The device interface every S/370 device package implements. The channel code never names a
  device type, address or count: devices are configured per machine.

Status (2026-12-02): formats, the device table, TEST CHANNEL, TEST I/O, START I/O, and running
channel programs: data transfer through `IS370DataPath`, data chaining, command chaining (with
the status-modifier skip to CCW + 16), transfer in channel, skip, read backward, incorrect
length and SLI, program and protection checks, and the interruption queue the CPU takes from.
Also built, each from GA22-7000-4:

- HALT I/O and HALT DEVICE (pages 199-203, 224): condition codes, zero status stored, command
  chaining suppressed, the subchannel working until the device's status. A device that reacts
  to the halt signal implements the optional `IS370HaltableDevice`.
- START I/O FAST RELEASE (pages 204-206): on a block-multiplexer channel with control register 0
  bit 0 on, conditions 2-6 come later as an interruption with deferred condition code 1 in CSW
  bits 6-7; otherwise it does the SIO function.
- CLEAR I/O (pages 197-199, 225): the CLRIO function on a block-multiplexer channel with block
  multiplexing on, otherwise the TIO function. A cleared working operation's later status comes
  with unit status only.
- STORE CHANNEL ID (page 206): `StoreChannelId(channel)`; the CPU's STIDC handler must call it
  (it is not on `IS370Channels`).
- Indirect data addressing (pages 196, 216-217, 234): IDAW list, 2K block boundaries, forward
  and read backward, first IDAW checked by START I/O.
- Program-controlled interruption (pages 215-216, 233): an interruption while the program runs,
  not stacked, folded into the ending CSW when not taken before the end.
- Immediate operations (pages 205, 214, 222): channel end from `Select`; START I/O ends with CC 1
  and status when the first CCW does not chain; no incorrect length.
- START I/O to a device whose interruption is still queued: CC 2 (page 205 table).
- Channel types: `InstallChannel(n)` is a byte-multiplexer channel, `InstallChannel(n, type)`
  picks selector, byte or block multiplexer.
- Selector channels and burst mode (pages 188, 194, 224-225): one subchannel shared by all the
  channel's devices; the channel is working from START I/O to the channel end of the last
  operation, so SIO, TIO (to the working device), HIO and TCH give 2; a device's status is taken
  only while the subchannel is free. HALT I/O ends the burst at once: an interruption with key,
  CCW + 8, count and incorrect length (subject to SLI) and no unit status, then channel end alone
  with unit status only. STIDC gives type 0000; IPL works on a selector channel.
- Block multiplexer with multiplexing inhibited (control register 0 bit 0 zero at START I/O, page
  189): the operation runs in burst mode as on a selector channel; START I/O FAST RELEASE does the
  SIO function; IPL works.
- Channel-available interruption (page 227): after condition code 2 to any instruction except HIO
  and HDV on a block-multiplexer channel, once the busy condition is gone: CSW all zero, I/O address
  the channel with device 0; reset by any other (non-PCI) interruption from that channel;
  suspended by a new busy; TCH gives 1 while it waits.
- A chain waiting for device end that gets control unit end with unit check or unit exception
  (page 224): the chain ends with that status, no channel end.
- Optional device interfaces (`IS370OptionalDevices.cs`): `IS370TestStatusDevice` (TEST I/O
  status that is not an interruption), `IS370StatusSelectingDevice` (the device answers a
  selection itself while holding status), `IS370OperationalDevice` (not operational: SIO, TIO,
  HIO, HDV give 3, IPL is not completed), `IS370CommandChainingDevice` (`CommandStarting(command,
  commandChaining)` before each command; `StatusTaken(status, commandChaining)` whenever the
  channel takes status, true only when it goes on to the next command) and
  `IS370ChannelTypeAwareDevice` (`ChannelAttached(type)` at attach).
- `IS370SelectionRefusedDevice` (optional): `SelectionRefused(answer)` when START I/O, START I/O
  FAST RELEASE or the IPL read is refused with busy at initial selection because the device is
  working or holds status (page 205, conditions 4 and 5), and when TEST I/O stores busy for a
  working device (page 208). The channel answers those without calling `Select`, so this is how
  the device learns its busy answer was given (a 3420 owes a device end "when a tape unit becomes
  not busy after selection was attempted while it was busy", GA32-0021-1 page 38).
- Devices on two (or more) paths (pages 186, 191: "Input/output devices accessible through more
  than one channel have a distinct address for each path of communications"):
  `IS370MultiPathDevice` has the per-path form of every device question (`PendingStatusOn`,
  `BusyOn`, `OperationalOn`, `SelectOn`, `ExecuteOn`, `ConnectOn`, `ChainEndedOn`,
  `SystemResetOn`, `SelectsWithPendingStatusOn`, `SelectionRefusedOn`). The machine attaches each
  path with `Attach(address, device, path)`, on another channel of the same subsystem or on another
  subsystem (another machine); the subsystem makes an `S370DevicePath` for it, so every path has
  its own signals, subchannel, interruption conditions, busy and system reset. Existing
  single-path devices are unchanged. What a machine (`RetroCore.Machines.S370`) does to put a
  device on two channels: install the second channel (or build the second machine's subsystem),
  call `Attach(addressA, device, 0)` and `Attach(addressB, device, 1)`, and clock the device on
  the scheduler once, not once per path. Two subsystems sharing a device must be clocked from the
  same machine time.
- Status held in the device (page 226: "The conditions responsible for the requests are preserved
  in the devices or channels until accepted by the CPU"; only a condition "associated with an
  operation at the subchannel" is taken into the subchannel). Status a device raises on its own
  after the operation at the subchannel is over (attention, control unit end, a later device end)
  becomes an interruption condition but stays in the device - `PendingStatus` keeps showing it -
  until the CPU takes the interruption, or TEST I/O or START I/O clears it; status added meanwhile
  goes in the same CSW. CHANGED BEHAVIOUR (2026-12-02): START I/O to a device whose attention or
  device end is waiting now gives condition code 1 with busy and that status (page 205 condition
  4; page 225: such conditions "can be cleared by START I/O"), where it gave condition code 2
  before; HALT I/O and CLEAR I/O treat the subchannel as available. A selector channel does not
  present such status while a burst operation holds it (page 226). A condition the device
  withdraws before it is taken is dropped. Ending status of an operation is still taken into the
  subchannel at once.
- Devices that end an operation later (Execute returns `IS370SignalingDevice.NoEndYet`, then
  `EndOperation`) and raise status on their own (`StatusPending`): that status becomes an
  interruption condition once the subchannel is available (page 229), so attention waits until
  the current operation's status has been accepted.
- Channel end now, device end later (pages 189, 205, 214, 222, 224, 235), for immediate
  operations (a 3270 Select or Erase All Unprotected) and data operations alike. The device
  returns channel end without device end, stays busy, and later sets `PendingStatus` to device
  end and calls `IS370DeviceSignals.StatusPending`. With command chaining the subchannel stays
  working (START I/O gives CC 0 and stores nothing) and that device end decides the chain:
  device end alone chains to CCW + 8, with status modifier to CCW + 16, with unit check, unit
  exception or attention it ends the chain with the device-end status, no channel end, and the
  current key, CCW address and count. Without chaining, channel end goes to the program at once
  (START I/O CC 1 for an immediate first CCW) and the device end is its own interruption with
  zero key, address and count. HALT I/O while waiting suppresses the chaining.
- Initial program loading (GA22-7000-4 pages 54-55): `StartInitialProgramLoad(address, ended)`
  runs the implied read IPL CCW (command 02, data address 0, count 24, chain command and SLI on,
  key 0, CCW address 0), so chaining goes on at 8, or 16 after status modifier. PCI flags in the
  IPL CCWs are ignored. The read goes to the device 1 ms of machine time after the call, the
  least the interface allows after a system reset (IBM System/360 and System/370 I/O Interface
  Channel to Control Unit OEMI, GA22-6974-4 page 20, "Read"). At the channel end of the last
  operation no interruption condition is made; the `S370IplEndedHandler` is told the unit and
  channel status and whether the operation completed (only channel end, device end and status
  modifier, no channel condition). A device end given later on its own is an ordinary
  interruption condition. Not operational: 3.
- I/O system reset (page 195): `IoSystemReset()` ends every subchannel's operation, clears every
  interruption condition, drops an IPL in progress, and signals system reset to every device that
  implements the optional `IS370ResettableDevice`. For a device without it the subsystem clears
  the status the device holds and drops the ending of an operation it was running. `Reset()` is
  the same plus the channels' clock back to zero, for a machine reset that restarts machine time.
  The subsystem also implements the CPU's `IS370ChannelReset`, so SIGNAL PROCESSOR program reset
  and initial program reset (orders 07, 08) reset the channels.
- Search loops (SEARCH ID EQUAL / TIC *-8 / READ DATA): status modifier with device end skips
  one CCW, whether the device gives it with channel end or after it (pages 214, 229).
- Incorrect length on output (page 233, "Long Block on Output"): a device that asks for more
  bytes after the count is used up gets the stop (GA22-6974-4 page 21, "Stop": command out in
  answer to the first service in after the channel finds the operation complete) and the
  operation gets incorrect length unless SLI is on. Checked 2026-12-02 for the tape write.
- Command retry (page 220): these channels do not retry; a retry request (channel end, unit
  check, status modifier) reaches the program in the CSW, as the manual gives for a channel not
  capable of retry.
- Prefixing (pages 95-96): the subsystem implements the CPU's `IS370ChannelPrefixing`, so the
  CPU tells it each new prefix (SET PREFIX, initial CPU reset). The channels' own reads of the
  CAW (72) and stores of the CSW (64, and the status bytes 68-69) and the channel ID (168) go
  through the prefix, by the same rule as the CPU's `RealToAbsolute`; I/O data, CCWs and IDAWs
  stay absolute. Because the subsystem implements it, SET PREFIX to a nonzero value no longer
  stops the CPU with "not modeled yet" while these channels are attached.

Timing: each device says how long a command takes in machine nanoseconds; the subsystem is an
`ISchedulableDevice` and presents the ending status on the first scheduler tick at or after
that time, then chains to the next command or queues the interruption. A device with a
program running answers START I/O and TEST I/O with CC 2 (busy). A channel program that loops
runs on alongside the CPU, as on the real machine.

Chosen answers where IBM leaves the case to the model or does not say. None of them stops the
machine; each is one choice, made where the code gives it:
- TEST I/O, CLEAR I/O to another device during a burst (GA22-7000-4 pages 194, 199): condition
  code 2.
- HALT DEVICE during a burst (page 201): to the device that holds the burst, the burst ends,
  condition code 1 with zero status when the device got the signal, else 2; to another device,
  condition code 2, and when its subchannel works its chaining is suppressed and its transfer
  ends at the next byte.
- HALT I/O of a block-multiplexer burst (pages 202, 225): as a selector channel, the burst ends,
  condition code 2.
- A channel-available interruption together with another condition (page 227): the device's
  condition first; any interruption other than PCI resets channel-available. TEST I/O or CLEAR
  I/O that clears a condition leaves it pending.
- Chaining to a device that is not operational (pages 235 item 3, 238-240; GA22-7000-7 pages
  12-64, 12-69 to 12-74): interface control check with a limited channel logout, word
  X'04081704' at real 176, on a System/370 (GA22-7011-4: the Model 158 stores one).
- START I/O FAST RELEASE to a device that is not operational: condition code 0, then a CSW with
  deferred condition code 3 (bits 6-7), key, CCW address + 8 and count (GA22-7000-7 pages 12-26,
  12-67, 12-68).
- Status without device end while a chain waits for device end: ends the chain (GA22-6974-4
  pages 22-25, GA22-7000-4 page 224).
- An IDAW boundary crossed while skipping: no IDAW is fetched (GA22-7000-7 page 12-39).

Reference behaviour, no IBM source found: none is needed here beyond the choices above.
NOT built: the full channel logout and channel control checks (machine errors, which cannot
happen here).

Plan: `docs/architecture/s370-channels-devices-plan.md`.

## Activity for lamps

`ActivityOf(channel)` gives `S370ChannelActivity`: installed, working, the command of the running
operation, its CCW flags and the interruption pending. It is worked out when asked; nothing is kept
for it on the way of the data.

## Log

With the `channel` log part on (`S370Log`, command `s370.log channel on`) the subsystem writes the
I/O instructions with their condition codes (SIO with its CAW), every CCW that takes control,
ending status, queued and taken interruptions, CSW stores, the IPL operation and I/O system reset.
`S370ChannelLog` turns status bytes, CCW flags and CSWs into the manuals' short names (CE+DE,
CC+SLI) for the device packages' lines too. A device that implements `IS370AddressedDevice` is
told its address at attach time, so its own lines can name it; the address is for log lines only.
