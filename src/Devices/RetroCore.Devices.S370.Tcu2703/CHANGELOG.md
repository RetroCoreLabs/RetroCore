# Changelog

## Unreleased

- `Ibm2703` refuses an `HdlcFrameStation` far end with a message saying why (a 2703 line carries
  binary synchronous or start-stop characters, not SDLC frames) and what to use instead. Test
  `A_binary_synchronous_line_refuses_an_hdlc_frame_far_end`.

- Change: what is not built, or left open by the manual, no longer stops the whole line set. At
  initial selection (Wrap, Poll on an IBM Type I line, Break on a 2741 Break line, a binary
  synchronous Enable before Set Mode) the command gets Unit Check with Command Reject on that line
  only (GA27-2703-2 page 30, pages 31-34.1). Met at a command's start or in the middle of an
  operation (LRC after EOB, the binary synchronous cases) that one command ends with Channel End,
  Device End and Unit Check, sense Equipment Check (page 31). Other lines go on; no Intervention
  Required, no condition code 3. Each gap is named to the problem list once per line. Removed:
  `Ibm2703.Stopped` and the line's `IS370OperationalDevice` (they existed only for the stop). The
  machine's line status says "last thing not built" instead of "STOPPED".
- Binary synchronous lines (GA27-2703-2 pages 47-64, `Tcu2703Line.Bsc.cs`): Set Mode (with the
  Error Index byte mode), Enable, Disable, Write, Read, Prepare and Poll with their status, sense,
  timeouts and Halt I/O endings; SYN fill and sync hunting, text and transparent mode with DLE, the
  CRC-16 block check sent and checked, pads, the eight-byte buffer of a synchronous line. Dial,
  Address Prepare and Search are rejected (features not installed). What the manual leaves open stops
  the line set (BUGS.md rows `IBM 2703 BSC`; changed since, see above). New command codes `Tcu2703Commands.SetMode` and
  `AddressPrepare`; `Tcu2703Line.CharacterPhase`, `TransparentMode`, `ErrorIndexMode`.

- Fix: a path that is not built, met at initial selection or a command's start (TK5 sent Disable
  to a binary synchronous line), threw out of the channel call and ended the whole run. It now stops
  the line set as a device problem: Unit Check with Intervention Required for that command and any
  still running, then condition code 3 for every line of the set (`Ibm2703.Stopped`).
- First version: the IBM 2703 line set (`Ibm2703`) with one subchannel per line (`Tcu2703Line`),
  start-stop commands, status and sense from GA27-2703-2, Telegraph Terminal Control Type II
  (Teletype on TWX) and IBM Terminal Control Type I with the 2741 Break feature (IBM 2741, both codes),
  run bit by bit in machine time on the scheduler. Wrap, Poll on IBM Type I, binary synchronous lines
  and LRC stop the line set with a message (BUGS.md rows `IBM 2703`).
