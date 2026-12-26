# RetroCore.Devices.S370.Tcu2703

The IBM 2703 Transmission Control as an I/O device of the RetroCore IBM System/370 machines,
written from IBM's manuals:

- IBM 2703 Transmission Control, Component Description, GA27-2703-2 (1970);
- IBM 2702/2703 OEM information, A27-3012-0 (1968), for the bit and character tables;
- IBM 2741 Communications Terminal, GA24-3415-3, for the terminal at the far end.

## What it is

- `Ibm2703`: one line set. It is the scheduled device of its lines: it sleeps until a line's next
  bit time, the far end's next poll or a timer, and then runs the lines up to the machine's time.
  After a reset it answers every selection with Busy, Status Modifier and Control Unit End for
  5.1 ms and gives Control Unit End to each line it refused (page 29).
- `Tcu2703Line`: one line, one subchannel (page 13). It holds the line's command, sense byte,
  'enable' latch, mode and shift, and the four-byte data word, and moves bits through a
  `CommLine` of `RetroCore.Devices.S370.CommLines` at the line's bit times: one start bit, the data
  bits, the stop bits, character by character.
- `Tcu2703Group`: the settings of a line set (terminal control, 1-8 lines, speed, switched or
  leased, telnet ports).

Terminal controls: Telegraph Terminal Control Type II (Teletype Model 33/35 on TWX, 110 bits a
second, page 44), IBM Terminal Control Type I with the 2741 Break feature (IBM 2741 in
correspondence or PTTC/EBCD code, 134.5 bits a second, page 39), and the Synchronous Terminal
Control for EBCDIC: binary synchronous lines, 2400 bits a second by default (pages 47-64,
`Tcu2703Line.Bsc.cs`).

Commands (Figure 7, page 26): Write, Read, Inhibit (Read without the timeout), Prepare, Enable,
Disable, Break (one character of space per byte, telegraph lines), Sense, No-Op and the 2702 Sad
commands; Test I/O gives Status Modifier. Poll, Search, Dial, Reserve, Release and undefined codes
are rejected as the manual gives them for these lines. Halt I/O ends Write, Read, Enable, Prepare
and Break as pages 15 and 27-30 describe. Sense bits are set as pages 31-34.1 give them; the next
command resets them, except No-Op and Sense.

## Binary synchronous lines

Half duplex: request to send on while sending, off while receiving (page 50). Bits go out bit 7 of
the byte first (page 51), one character after the other with no gap; the receiver hunts for two SYN
characters in the bit stream and is then in character phase (page 48). The block check is CRC-16
(`BscBlockCheck` of CommLines; Table II, page 53).

- **Set Mode** (23) takes one byte; bit 1 is the Error Index byte mode (page 56). It must come
  before Enable, after every reset and Disable.
- **Enable** ends at once on a leased line, when the call comes on a switched one; Halt I/O before
  the call gives Unit Exception. **Disable** ends the call and the enabling (pages 56.1-57).
- **Write** sends a character of marks, a pad and two SYN characters, then the data (page 58). SOH
  or STX starts text mode and the block check (without itself); ETB or ETX sends the check and a
  pad and turns the line round; ITB sends the check and two SYN characters and goes on; two SYN
  characters go in every second of text (page 48). DLE STX starts transparent mode: a DLE from
  storage goes out doubled, DLE SYN fills time, and the command-chained second Write's DLE ETB,
  DLE ETX or DLE ITB ends the block (page 59, Figure 15). A Write that runs out of count sends a pad
  and ends.
- **Read** deletes SYN and the check characters, compares the check (Data Check on a mismatch),
  ends on ETB or ETX after the check, on ENQ, NAK, EOT (Unit Exception) or a DLE-stick reply (ACK 0,
  ACK 1, WACK, RVI) followed by a valid pad; an invalid pad is stored as data (pages 49-49.1, 58).
  In transparent mode DLE DLE gives one DLE, DLE SYN is deleted, DLE and another character set Data
  Check. In Error Index mode a byte follows each ITB, ETB and ETX (bit 4 data check). Three seconds
  without SOH, STX, an ending character or a new SYN sequence: Timeout. The count running out:
  Lost Data.
- **Prepare** ends when two SYN characters come; the command-chained Read takes what follows (page 57).
- **Poll** sends the poll list up to ENQ, keeps the index character after it, sends a pad and
  listens: a reply that is not EOT ends it with Status Modifier and the chained Read stores the index
  and then the reply; an EOT reply sends the next entry; three seconds without character phase end
  it with Status Modifier and Timeout, which ends the chained Read with Unit Check (pages 61-62).
- **Halt I/O** as pages 63-64 give it for each command. Dial, Address Prepare, Search, Break and
  Inhibit are rejected (no Autocall, no Station-Selection feature).
- The 2703's eight bytes of a synchronous line (page 12) sit between the channel and the line: a
  Write takes four bytes at a time from the channel, a Read gives four at a time; characters that
  arrive in phase before the chained Read wait there.

## What is not built

What the manuals leave open, and what is not built (Wrap, Poll on IBM Type I, LRC), is answered
by the one line that meets it, as the 2703 answers a command it cannot carry out; the other lines go
on, and the machine's run is never stopped. See the rows `IBM 2703` in `Nuget/BUGS.md`.

- **At initial selection** (Wrap, Poll on an IBM Type I line, Break on a 2741 Break line, a binary
  synchronous Enable before Set Mode): Unit Check alone, sense Command Reject (X'80'). Page 30: a
  command not acceptable to the 2703 gets Unit Check at initial selection; pages 31-34.1: Command
  Reject is "a command that is not defined or cannot be executed by the 2703".
- **At a command's start or in the middle of an operation** (LRC after EOB, and the binary
  synchronous cases the manual leaves open): that one command ends with Channel End, Device End and
  Unit Check, sense Equipment Check (X'10'; page 31, a check condition detected within the 2703).
- The machine's problem list names each gap with its manual page, once per line, so a program that
  polls a line again and again does not fill it.

The sense byte is per line (MCW-2), Intervention Required is for a data set or line that is not
ready (page 34), and nothing in the manual stops a whole line set, so none of these touch another
line. (An earlier version stopped the whole line set with Intervention Required and condition code 3
for every line; the 2703 manual has no such stop.)

## Use

```csharp
Ibm2703 tcu = new Ibm2703(new Tcu2703Group { Kind = Tcu2703LineKind.Teletype, Lines = 8 }, stations);
for (int i = 0; i < tcu.LineCount; i++) channels.Attach((ushort)(0x020 + i), tcu.Line(i));
scheduler.RegisterDeviceByInterval(tcu, 1, "2703 at 020");
```

`stations` holds the far end of each line, usually a `StartStopTerminalStation` with a
`Teletype33Terminal` or `Ibm2741Terminal` and a `TelnetTerminalPort` (all in CommLines), or null.
In the S/370 machine the device list entry `2703:020:tty:8:33320` does all of this; for binary
synchronous lines `2703:670:bsc:4:37670:127.0.0.1:2400:leased` gives each line a `TcpLineStation`
(CommLines), a TCP line end that carries the line's bits and request to send as records.

## Tests

`tests/Tcu2703Tests.cs` runs channel programs against a real `S370ChannelSubsystem` and terminal
models at the far end; `tests/Tcu2703BscTests.cs` does the same for binary synchronous lines with a
test station (`tests/BscTestStation.cs`) that records the bits sent and sends characters;
`tests/Tcu2703StopTests.cs` covers what is not built. Every test was seen to fail with a deliberate
fault in the code.
