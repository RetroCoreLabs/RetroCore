# Changelog

## Unreleased

- `HdlcFrameStation` (`station=hdlc`): the far end of an SDLC line as HDLC frames over TCP. Line bits
  become frames (`SdlcBitReceiver`: flags, zero deletion, NRZI, check) sent byte-stuffed by
  RetroIO.Hdlc's `HdlcEncoder` (the stream of nd100x `--hdlc` and the HDLC gateway: `Xmsg` escaping,
  frames up to 4105 bytes); frames from TCP (`HdlcDecoder`) are played at line speed by
  `SdlcBitSender` (new `Continue`, for the next frame in the same burst). Listens or calls. Bad
  checks, aborts and too long frames are dropped both ways. Line signals are a stated departure
  (README "HDLC frames over TCP"). Tests `HdlcFrameStationTests` (byte-for-byte against the encoder,
  NRZI on and off, drops both ways, one burst; red with the wrong bytes, with bad checks let
  through, and with one frame per burst).

- A TCP far end can call out: `call=HOST:PORT` in the line file (`CommLineSettings.CallHost`,
  `CallPort`) calls the far end instead of listening, and calls again every second while it is not
  there or after the connection went; the calling end sends its hello first. So two RetroCore
  machines link two lines, one listening and one calling. The listening and calling is
  `LineTcpConnection`, shared by every TCP far end; `ITcpLineEnd` is what host services start.
  Tests `TcpLineCallTests` (two stations, loopback, port 0; red without the caller's hello and
  without the retry) and `A_line_can_call_its_far_end`.

- `Ibm3274SnaUnit`: BIND byte 5 bits 2-3 (the response the 3274 asks for) are read with mask X'30'; the code read bits 4-5. TK5's X'90' gave the same answer both ways. Test `Bind_byte_5_bits_2_and_3_give_the_response_the_3274_asks_for` (red before the fix).

- `ISnaPeripheralLink`: what `Ibm3274Sna` needs from the link below it (send a PIU, report, and the
  received, reset and answering events). `Ibm3274SdlcStation` implements it over SDLC; the 3705's NCP
  high-level emulation implements it directly. `Ibm3274SdlcStation.WriteIdentification` gives the XID.
- `Ibm3274SnaUnit`: a Read Partition Query in a chain without change direction is passed to the
  display and its query reply is sent out of turn, in the host's bracket with change direction. This
  is a deliberate departure from GA23-0061-2 pages 1-35 and 1-65 (which reject it with X'0829'),
  decided by Ronny on 2026-12-04 so TSO on TK5 works through the 3705 unchanged (README "Query
  without change direction"). Before, the reply waited for a change direction that never came and
  the session hung. Test `A_query_without_change_direction_is_answered_out_of_turn`.

- Start-stop terminals at the far end of a line: `StartStopTerminalStation` frames characters bit by bit,
  `Teletype33Terminal` (TWX, 110 bits a second) and `Ibm2741Terminal` with the 2741 code charts
  (`Ibm2741Code`, correspondence and PTTC/EBCD, GA24-3415-3 Figures 6 and 10) model the terminals, and
  `TelnetTerminalPort` is the person behind one, over telnet (RetroIO.Protocols.Telnet).
- `LineClock` and `CommLineSettings.MilliBitsPerSecond` run speeds that are no whole number of bits a
  second (134.5); the clock counts bits in blocks of 1000 seconds.
- `ILineHangUp`: data terminal ready off on a switched line hangs up the far end.
- The 3274's SNA half: physical unit and display logical units (LU type 2), BIND checks of
  GA23-0061-2 Figure 5-22, sessions, chains, brackets, direction, pacing, segments; the displays are
  TN3270 clients on the machine's shared 3270 server. Line file settings `lus` and `model`.
- The station raises `Answering` before it answers a poll, so the SNA half can queue what waits.
- Tests for a frame one bit short of its last byte, an answer only to a poll, receive not ready held
  over polls, information refused in the frame reject condition, and a leased line that never rings.
- First version: line clock, modem signals, line file, SDLC bit sender and receiver, the link half of an
  IBM 3274 SDLC station, and a line end over TCP.
