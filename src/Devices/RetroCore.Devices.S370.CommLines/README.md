# RetroCore.Devices.S370.CommLines

Communication lines of the RetroCore IBM System/370 machines, in machine time: line clock, modem
signals, and what is at the far end. Used by the type 2 scanner in `RetroCore.Devices.S370.Comm3705`.

- `LineClock`: the bit times of a speed, without drift; a speed may be given in thousandths of a bit a second (the 2741's 134.5).
- `CommLine`: a line with its modem. Clear to send follows request to send after the turnaround time.
  A leased line has data set ready on; a switched line rings while the far end is there and data
  terminal ready is off.
- `Ibm3274SdlcStation`: an IBM 3274 as SDLC secondary (GA23-0061-2 pages 5-56 to 5-60, GA27-3093-3):
  SNRM, DISC, TEST, XID, RR, RNR, information frames, DM, UA, FRMR; modulo 8; it speaks only when
  polled. Without an SNA half (`lus=0`) the first information frame stops the station with a problem
  message.
- `Ibm3274Sna` and `Ibm3274SnaUnit`: the 3274's SNA half (GA23-0061-2 chapter 5, formats from
  GA27-3136-5): the physical unit (ACTPU, DACTPU) and 1 to 32 display logical units, LU type 2 at local
  addresses 2 and up (ACTLU, DACTLU, BIND with the checks of Figure 5-22, UNBIND, SDT, CLEAR, CANCEL,
  CHASE, BID, Notify), FID2 transmission headers with segments both ways, sequence numbers, chains,
  brackets, the half-duplex flip-flop direction and pacing. Each display is a TN3270 client on the
  machine's shared 3270 server (named like `660-020-02`: the 3705, the line, the LU); a connected client
  is a display with its power on. The outbound 3270 data stream is checked by RetroIO's screen model, the
  same one the channel 3270 uses, before it goes to the client; a bad one gets sense X'1005'. Requests it
  does not carry out get a negative response and a problem message; the list is in `Nuget\BUGS.md`, rows
  `IBM 3274 SNA`.
- `TcpLineStation`: the far end over TCP, one connection at a time: it listens on a port, or calls the
  far end (`call=HOST:PORT`) and calls again every second while the far end is not there.
  `LineTcpConnection` is that listening or calling, for every far end over TCP; `ITcpLineEnd` is what
  the machine's host service starts and closes.
- `StartStopTerminalStation`: a start-stop terminal behind a full-duplex modem: one start bit, the
  data bits, the stop bits, bit by bit in both directions. What the characters mean is an
  `IStartStopTerminal`; the person behind it an `ITerminalHost`.
- `Teletype33Terminal`: Teletype Model 33 on TWX, eight levels, level 1 first, level 8 a mark,
  two stop bits (GA27-2703-2 page 44, A27-3012-0 Figure 2-37); prints what is typed itself.
- `Ibm2741Terminal` and `Ibm2741Code`: IBM 2741 in correspondence or PTTC/EBCD code (GA24-3415-3
  Figures 6 and 10, every row checked for odd parity), its line control (EOA when the call comes up,
  Return = NL and EOT, EOT and EOA from the computer, the attention space, page 11-13) and case shifts.
- `TelnetTerminalPort`: the person over telnet, one connection on one port (RetroIO.Protocols.Telnet):
  echo and suppress go-ahead offered, CR LF and CR NUL fold into the return key, BREAK and IP are
  the break or attention key. `ILineHangUp`: data terminal ready off on a switched line closes it.
- `SdlcBitSender`, `SdlcBitReceiver`: flags, zero insertion, NRZI, abort. The frame check is
  `RetroIO.Hdlc`'s `HdlcFcs`. Its byte framing does not run on the line (the line is bit-stuffed); it
  is used only after these two have made whole frames, by `HdlcFrameStation`.
- `HdlcFrameStation` (`station=hdlc`): the far end of an SDLC line as whole frames over TCP, in the
  stream nd100x `--hdlc` and the HDLC gateway use. See "HDLC frames over TCP" below.

## The link below the 3274

`Ibm3274Sna` talks to the link below it through `ISnaPeripheralLink`: `Send` a PIU, `Report` a
problem, and the `MessageReceived`, `LinkReset` and `Answering` events. `Ibm3274SdlcStation` is that
link on an SDLC line; the 3705's NCP high-level emulation (Comm3705, mode `ncp-hle`) is that link
with no line, the NCP's boundary function handing PIUs over directly.

## Query without change direction (a known departure from the manuals, decided)

GA23-0061-2 pages 1-35 and 1-65 say a 3274 rejects a Read Partition Query whose chain has no change
direction (or has end bracket) with negative response X'0829'. TSO on TK5 sends its query that way:
its terminal mode MHP3278E says "extended data stream", TSO then asks the display what it can do
right after its first screen, while it holds the direction of the half-duplex flip-flop session,
and waits for the answer. With X'0829' TSO shows IKT00405I and loops. **Ronny decided on 2026-12-04
that this 3274 departs from the manual here**: it passes the query to the display and sends the
query reply as soon as the display gives it, out of turn, inside the host's bracket, with change
direction on its last element. Only the query reply goes out of turn; anything else the operator
sends still waits for the direction. With this, TSO logon through the 3705 reaches the TSO welcome.

This is against the manuals; kept as a known departure, decided by Ronny on 2026-12-04 so that TK5 need not change (Nuget BUGS.md). Investigated 2026-12-04 from the
bytes of a whole run: TSO's BIND says query supported (byte 15 X'80', from TK5's mode MHP3278E,
which SNASOL forces), the RH reaches the 3274 as the host wrote it, and TSO itself leaves the change
direction off its query. The fix is in TK5 or TSO, not here; once it is made, this 3274 refuses the
query with X'0829' again.

## Line file

The fifth value of a 3705 in the device list names it (`3705:660:II:128:*:lines.txt`).

```
# a comment
clocks 600
line 020 speed=9600 modem=leased turnaround=10 station=3274 address=C1 id=00000 nrzi=off lus=4 model=2
line 023 speed=4800 modem=switched station=tcp port=33705 listen=127.0.0.1
line 024 speed=9600 modem=leased station=tcp call=othermachine:33706
line 025 speed=9600 modem=leased station=hdlc port=33707 nrzi=on
```

`clocks`: one to four business machine clocks (45 to 2400; default 600). `line`: an interface address
020 to 07F (scanner 1). Settings and defaults are in `CommLineFile.Help`, which `s370.line-status`
shows for a 3705 without lines. The 10 ms turnaround is a chosen value. `lus` (0 to 32) gives the 3274
an SNA half with that many displays, all of 3278 `model` 2 to 5.

A scan of 96 addresses takes 192 microseconds on a 3705-II models E to H: too long for 9600 bits a
second. The control program sets the upper scan limit; the scanner really loses the bits otherwise.

## TCP records

Each way: a type byte, a length of two bytes (high-order first), the bytes.

| Type | Content |
|---|---|
| 1 | hello: one byte, version 1; first in each direction |
| 2 | request to send: one byte, 0 or 1 |
| 3 | bits: two bytes (how many), then the bits, eight to a byte, low-order bit first |

The connection is the telephone connection. Bits received are played at the line speed, a record
without a gap. A peer that breaks the rules is cut off.

A line listens, or calls (`call=HOST:PORT`): the end that called sends its hello first, the end that
answered replies with its own. A calling line calls again every second (a chosen value) while the far
end is not there, and after the connection went. Two RetroCore machines link two lines this way, one
listening and one calling: a 3705 trunk to a 3705, or a bsc line to a bsc line.

## HDLC frames over TCP (`station=hdlc`)

For an SDLC line only. What the 3705 sends is taken apart into frames by `SdlcBitReceiver` (flags,
zero deletion, NRZI with `nrzi=on`, the frame check); each good frame goes over TCP as one HDLC frame
made by RetroIO.Hdlc's `HdlcEncoder`. Frames from TCP (`HdlcDecoder`) are played onto the line at its
speed by `SdlcBitSender`, with 16 zeros, flags, zero insertion and the frame check. The stream:

```
7E  address control information... check-low check-high  7E
```

with `7E` and `7D` inside sent as `7D` and the byte XOR `20` (only those two are escaped:
`HdlcFramerOptions.Xmsg`, what real ND machines and the HDLC gateway send; any escaping is read).
The check is the same on the line and in the stream, so a frame crosses unchanged. No hello, no
other records: frames only. It listens (`port=`), or calls (`call=HOST:PORT`) and calls again every
second while the far end is not there.

Dropped, in both directions, and counted (`DroppedFromLine`, `DroppedFromTcp`): a bad check, an
aborted frame (seven ones on the line, `7D 7E` in the stream; a line abort is not counted), a frame
not ending on a byte boundary, a frame shorter than 4 bytes or longer than 4105 with its check (the
HDLC gateway's `GW_FRAME_MAX`), and frames from TCP past 128 waiting. The link level above sends again.

**Line signals: a stated departure, decided 2026-12-04.** The stream has no request to send, carrier
or idle. So the far end is there (ring, data set ready on a switched line) while the TCP connection
is there; its carrier is on from the first bit of a frame from TCP to the flag after the last frame
waiting, a burst as a polled secondary answers on a half-duplex line; this end's request to send goes
nowhere, and when it goes off a frame half received is forgotten. A real duplex line between two
3705s keeps both carriers on with flags between frames; that is not built, because it makes the
scanner take every bit all the time. A 2703 refuses this far end: its lines carry binary synchronous
or start-stop characters, not SDLC frames.
