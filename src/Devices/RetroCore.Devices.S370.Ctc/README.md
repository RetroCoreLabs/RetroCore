# RetroCore.Devices.S370.Ctc

The System/370 channel-to-channel adapter (CTC) for the RetroCore IBM System/370 machines. The
adapter joins a channel of one machine to a channel of another; here the two machines are two
emulators, and the cable between them is a TCP connection.

The authority is IBM GA22-6983-0, *IBM System/370 Special Feature Description:
Channel-to-Channel Adapter* (March 1972). Page numbers below are that manual's.

- `S370CtcAdapter`: one side of the adapter, the channel device at that side's address
  (`IS370Device`, `IS370SignalingDevice`, `IS370HaltableDevice`, `IS370ResettableDevice`,
  `ISchedulableDevice`).
- `CtcSettings`: which side (X or Y), listen address and port, or the host and port to connect to,
  the request timeout and the reconnect wait; on the X side also high-speed data mode and the
  starting position of the I/O interface switch.
- `CtcCommand.Decode`: the command decode of Figure 1.

## Sides

The manual calls the two channels X and Y; the adapter sits in the X system (page 5). Here the X
side keeps the adapter's state (both command registers, the attention, EOF, ready and inhibit
compatibility latches) and the Y side asks it over the link. Which side listens and which
connects is a separate setting.

## Built

- Commands (Figure 1): write, write end-of-file, read, read backward, control, no-operation,
  the two modified no-operations, sense command byte, sense adapter state. All five modifier bits
  pass through to the other side's sense command byte.
- Matching (pages 8-10, Figure 3): a read or write waits with zero initial status and raises
  attention on the other side; the matching command starts the transfer; a command that does
  not match gets busy and attention. A control is immediate (channel end), and its device end
  comes when the other side issues sense command byte; until then the side answers busy.
- Data transfer (page 10): a byte is taken from the writing channel, then given to the reading
  channel, until either stops. The writer therefore gives one byte more than the reader takes
  when the reader stops first, and the wrong-length table of page 13 comes out of the channel's
  own count rules.
- Compatibility and extended modes (pages 5, 12): unit check and unit exception only in extended
  mode; write end-of-file and sense adapter state decode as write and sense command byte in
  compatibility mode; in extended mode a matching command must wait until its attention is taken.
- Ready and not ready (page 8), halt I/O and halt device (page 11), system reset (page 11), with
  the sense bits of page 9.
- High-speed data mode (page 6, `CtcSettings.HighSpeedDataMode`, X side): the adapter takes two
  bytes from the writing channel before the reading channel can stop (page 13 note), so the
  writer gives two bytes more than the reader takes when the reader stops first (page 10). Page 13
  row 5 (reader two short: wrong length on the reader only) comes out of the channel's count rules.
  Row 4's "reader one short, no wrong length on the writer" is marked "(compatibility mode)" in the
  table; it is read as "normal mode": with two bytes taken ahead the writer is asked for one byte
  past its count, which is row 3 (wrong length on both).
- The I/O interface switch and the I/O INTF DSBLD indicator (page 11, Figure 2):
  `S370CtcAdapter.SetInterfaceSwitch` (X side; the switch is on "the operator's console", taken as
  the X system's console, where the adapter is) and `InterfaceDisabledIndicator`. At DSBL the
  adapter goes offline to the Y side once, on both sides at the same time, no operation runs with
  the adapter, no command chain runs, no status is pending or stacked at the adapter, and no
  control is outstanding. It stays offline until the switch is moved to ENBL. Offline: Y's
  commands get no response: condition code 3 (GA22-7000-4 page 193), a halt or system reset from Y does not
  reach the adapter (GA22-6974-4 page 23: system reset reaches a unit "in the online mode"), the Y
  side is not ready (Figure 2; counts in extended mode only, page 12), and status for Y (an
  attention from an X command) is held, because an offline unit gates off its line drivers
  (GA22-6974-4 page 30) and cannot ask Y's channel for service; it is raised at ENBL. An attention
  withdrawn while held (the commands matched first) never reaches Y.
- Lost link: seen from X, the Y machine is gone, which is its channel being offline to the
  interface: a system reset of the Y side (GA22-6974-4 page 24, "when the channel is offline to the
  I/O interface"), handled like an interface disconnect (page 11). Seen from Y, the X system is gone:
  "When channel X power is off, the adapter is disabled" (page 5) and does not respond to its
  address: START I/O, TEST I/O and HALT I/O from Y give condition code 3 (GA22-7000-4 page 193).

## Check conditions that cannot happen here

Sense bits 2 to 6 (page 6, defined on page 7) stay zero, and page 9 items 4 and 5 never arise:
buffer data check (parity on the data buffer), equipment check (a logic error in the adapter,
including command code parity), selection check (select-out propagated while selected), control
sequence check (an adapter control sequence out of order, a logic error) and status generation
check (status byte parity). Each is a parity error or a failure of the adapter's own circuits; here
there are no parity bits and no circuits, and the TCP link delivers bytes whole and in order. A
message from the other machine that does not fit the protocol is reported through `Problem` and
ignored; it is not a failure of the adapter and is not turned into one of these bits.

## Choices and limits

- Page 11 condition 2 ("no command chaining operation is in progress") follows the channel's
  command-chaining indication (`IS370CommandChainingDevice.StatusTaken`; GA22-6974-4 page 22:
  chaining is indicated when status is accepted and "is valid until reselection is made"). The
  side's interface is in use from a selection until status is taken without chaining.
- Status the adapter raises on its own (attention, the device end of a control or of the ready
  change) stays in the adapter until the CPU accepts the interruption (GA22-7000-4 page 226). It
  is "pending in the adapter" (page 11 condition 3) for that whole time, and a pending attention
  is still there for an interface disconnect from either side to reset (page 13).
- Y side waiting for an answer from X: `RequestTimeoutMilliseconds` (default 5000 ms, a chosen
  value); no answer in time drops the link.
- Not operational on the Y side (`IS370OperationalDevice`): the channel asks before each
  selection; Y asks X, which keeps the adapter online until that selection, or Y's next interface
  report, arrives, so the switch never takes the adapter away between the check and the command.
  A link lost in exactly that gap is answered as a not-ready X side (unit check; sense adapter
  state gives intervention required). The real adapter losing power in the middle of a selection
  is an interface error the manuals read here do not describe; this is our choice.
- An operation in progress on the Y side when the link goes: the manuals read here do not say what
  Y's channel sees when the adapter loses power in the middle of an operation (page 12's power-off
  procedure first takes the adapter offline, which waits for every operation to end). Here it ends
  with channel end, device end and unit check, as for a halt on the other side (page 11). This is
  our choice, not the manual's.
- The device type for configuration lists is 0x3088; the System/370 adapter has no Sense ID
  (X'E4' decodes as sense adapter state).
- Timing: the transfer takes as long as the two machines need to pass the bytes; the manual's
  rate is "established by the speed of the slower channel" (page 5).
- High-speed data mode needs block multiplexer channels on both sides (page 6). The channel tells
  the adapter its type (`IS370ChannelTypeAwareDevice`): attaching the X side to another kind of
  channel throws; the Y side sends its type when the link comes up, and X reports a problem and
  drops the link when it is not a block multiplexer.

## Channel features used

- TEST I/O after the attention was taken gives attention until the commands match (page 10 item 3;
  page 13, "Attention"): `IS370TestStatusDevice`.
- Compatibility mode, attention not yet taken, matching START I/O: the match goes on and the
  attention is reset (page 11 item 1; page 12, "A Read-Write Match is Always Performed");
  extended mode gives busy and attention (page 11 item 2), and in extended mode a write
  end-of-file also gets busy and attention while an attention waits (page 5 item 3):
  `IS370StatusSelectingDevice`.
- Not responding to its address (X system off or link gone, page 5; offline to Y, page 11):
  condition code 3: `IS370OperationalDevice`.

## Wire protocol (ours)

One TCP connection, either direction. Every message is framed as:

| Bytes | Meaning |
|---|---|
| 2 | length of what follows (type + payload), big end first |
| 1 | message type |
| n | payload |

Numbers inside payloads are big end first. The first message each way is Hello; a peer that is
the same side, or speaks another version, is refused and the connection closed.

| Type | Name | Direction | Payload |
|---|---|---|---|
| 01 | Hello | both | version (2), side (0 = X, 1 = Y) |
| 02 | Select request | Y to X | request number (4), command byte |
| 03 | Select reply | X to Y | request number (4), initial status, decoded command, sense data byte, attention number given with this status (4, 0 = none), 1 when the adapter did not respond (offline to Y) |
| 04 | Halt request | Y to X | request number (4), 1 when an operation was in progress |
| 05 | Halt reply | X to Y | request number (4), status for the halting side |
| 06 | Attention taken | Y to X | attention number (4) |
| 07 | Transfer ended | Y to X | none |
| 08 | System reset | Y to X | none |
| 0A | Test request | Y to X | request number (4) |
| 0B | Test reply | X to Y | request number (4), status TEST I/O shows for Y (attention or zero) |
| 0C | Probe request | Y to X | request number (4) |
| 0D | Probe reply | X to Y | request number (4), 1 when the adapter is online to Y (X then holds it online until Y's next selection or interface report) |
| 0E | Channel type | Y to X | Y's channel type (0 selector, 1 byte multiplexer, 2 block multiplexer) |
| 09 | Interface state | Y to X | 1 when Y's interface is in use (operation, channel program, pending status, control waiting), number of adapter events (types 10 to 13) Y has carried out on this connection (4) |
| 10 | Add status | X to Y | unit status, attention number (4) |
| 11 | Withdraw attention | X to Y | attention number (4) |
| 12 | End operation | X to Y | ending unit status |
| 13 | Start transfer | X to Y | bit 0: this side writes; bit 1: high-speed data mode |
| 20 | Next | reader to writer | none |
| 21 | Byte | writer to reader | the data byte |
| 22 | Writer end | writer to reader | none |
| 23 | Reader end | reader to writer | none |

Attention numbers: each attention the adapter raises for a side gets the next number, so a side
can drop an attention that already reached its program another way (as busy and attention to a
START I/O) or that was withdrawn because the commands matched first.

The X side counts the adapter events it sends Y on each connection; an Interface state report
counts only when Y has carried out all of them, so status still on its way to Y keeps the adapter
online. Both counts start at zero when a connection comes up.

The transfer is one byte per Next/Byte pair, the order of page 10. In high-speed data mode the
reader asks for two bytes at the start, so the writer stays two bytes ahead. That costs two messages per
byte; it is what keeps the residual counts and wrong-length indications right, because the
writer must not give a byte the reader would not have asked for.

## Tests

`tests/S370CtcAdapterTests.cs` runs two machines, each with the real `S370ChannelSubsystem`,
joined over loopback (listen port 0): write on X read on Y after attention and sense command
byte, with wrong length on the writer only for equal counts; a shorter read (wrong length on the
reader only, the writer gives one byte more); control and its device end; busy and attention on a
mismatch; write end-of-file and unit exception in extended mode; halt, not ready, unit check and
sense adapter state; the Figure 1 decode. High-speed data mode (on block multiplexer channels):
page 13 row 5, and a reader one short giving wrong length on both. The interface switch: the
indicator stays out while a command waits or while the adapter holds status for a side, lights
when both sides are idle, Y's command is not accepted, status for Y is held until ENBL; in
extended mode offline makes Y not ready until Y gives a command. A lost link resets the Y side.

`tests/S370CtcChannelFeatureTests.cs`: TEST I/O attention until a match, condition code 3 with the
X machine gone, a matching command taken while the attention is held (compatibility mode) and
busy and attention (extended mode), the indicator waiting while chaining is indicated, and
high-speed data mode refused on other channel types.
