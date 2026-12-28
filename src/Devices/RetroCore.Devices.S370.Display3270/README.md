# RetroCore.Devices.S370.Display3270

An IBM 3278 display station on a locally attached (channel, non-SNA) 3274 D unit, for the
RetroCore IBM System/360 and System/370 machines. The operator uses a normal TN3270 client
(x3270, wc3270, Vista tn3270) over TCP.

- `Ibm3270Display`: the channel device (`IS370Device`, `IS370SignalingDevice`, `ISchedulableDevice`).
- `Tn3270Server`: listens on the configured port, one client at a time, at every address the listen setting gives: `all` (every network card, the default), `local` (this computer only), a network card's name (its IPv4 addresses) or an IPv4 address (`HostListenAddresses` in Abstractions).
- `Tn3270SharedEndpoint`: the station offered through the machine's shared serial server
  (`IBlockTerminalEndpoint`): the server picks it for a TN3270 client and this runs the session
  over the server's connection; also shows a client the "all busy" text on its own screen. Its
  constructor with an `IStationDevice`, model, group and name serves any other display station: the
  displays of the SNA 3274 in `RetroCore.Devices.S370.CommLines` use it.
- `Ibm3270Records.FullWrite`: the write that puts a Read Buffer reply back on a client, used by both kinds
  of 3274.
- `Tn3270ServerSession`: plain TN3270 server negotiation and record framing, no socket.
  `Resume` goes on from a terminal-type question another server already asked;
  `Tn3270SessionOptions` say which type forms are taken (defaults: as before).
- `Ibm3270Settings`: port, listen address, model (2 to 5), shared server on/off, group, command times.
- `Ibm3270Greeting`, `Ibm3270GreetingFile`, `Ibm3270GreetingScreen`, `IDisplayStationPeer`: the
  greeting screen a client is shown when it connects (see below).
- `Ibm3287Printer`, `Ibm3287Printout`, `Ibm3287Settings`: the 3287 printer (see below).

The screen buffer, fields, orders and reads are RetroIO's shared `Display3270` model
(RetroIO.Protocols.Tn3270); the telnet layer is RetroIO.Protocols.Telnet. Both come from
GitHub Packages (BUGS.md, "RetroIO's and RetroFrame's packages come from GitHub Packages").

## Built

- Power: the display is on while a TN3270 client is connected. Off: any command but Sense gets
  unit check, Intervention Required (Figure 1-19 bit 1; Figure 3-4). A client that connects gets
  an empty, unlocked screen (or the greeting screen, below) and the program gets Device End (Figure 3-6 part 1, "not available" to
  "available"); one that goes takes the screen and the read state with it, and no status is raised.
- Write endings (page 3-7; Figure 3-5, page 3-8): Write, Erase/Write, Erase/Write Alternate,
  Write Structured Field and the Write after Select RMP/RBP end with channel end alone; device
  end follows after the buffer transfer (`Ibm3270Settings.TransferNanoseconds`, default 0, a
  chosen value), timed from when the channel takes the channel end. A refused stream gives CE,
  then DE with unit check and sense Operation Check (Figure 3-6 part 2, page 3-10).
- Command chaining after a write (`IS370CommandChainingDevice`): when the channel takes the
  channel end of a Write Structured Field, or of a write whose WCC has Start Print, with command
  chaining, the write's own device end carries unit check, sense Operation Check (Figure 3-6 part
  2, page 3-10, display and printer columns), and that ends the chain. After a query WSF the
  Attention still follows: the query field was valid, and no page says the unit check takes it
  back (this device's reading).
- Channel commands of the 3274 B/D units (GA23-0061-2 Figure 1-8, page 1-14): Write X'01',
  Erase/Write X'05', Erase/Write Alternate X'0D', Read Buffer X'02', Read Modified X'06',
  Erase All Unprotected X'0F' (immediate: channel end, device end later), Select RM X'0B'
  (immediate), No Operation X'03' (channel end and device end at selection), Sense X'04',
  Sense ID X'E4' (FF 3274 1D). Any other code: unit check, sense Command Reject (Figure 3-4).
- Sense byte and its reset rules (pages 1-73, 1-74); Operation Check when the data stream is
  refused.
- All seven local read states (Figure 1-16 part B, page 1-60): Normal, Data Pending Enter, Data
  Pending Read, Data Pending Stacked Enter, Retry Enter, Retry Read, Retry Stacked Enter, and the
  host acknowledgments (page 1-62: a query reply is acknowledged by any write or WSF, enter data
  by a write with keyboard restore, EAU, or any write in Data Pending Enter); Attention on Enter,
  PF, PA, Clear, SYS REQ and after a Read Partition Query, given to the channel through
  `IS370DeviceSignals.StatusPending`.
- Select RB X'1B', RMP X'2B', RBP X'3B', WRT X'4B' (pages 1-71, 1-72): immediate (channel end,
  device end later); the wrong next command gets CE, DE, UC with sense Operation Check (Figure
  3-5, page 3-8). After Select RMP/RBP the Write must be exactly WCC SBA xx; the read then starts
  at that address (Read Buffer from it; Read Modified leaves out fields whose attribute is before
  it; an unformatted buffer is read from 0, page 1-47). The device takes `IS370ChainAwareDevice`:
  a Select whose program ended asks nothing of the next program.
- Write Structured Field X'11' (3274 D: the first byte is the length of the first field, page
  1-24). Read Partition Query (only `00 05 01 FF 02`, and only as the last field, page 1-35;
  otherwise CE, DE, UC, Operation Check). The whole WSF, the query included, goes to the client,
  which builds the query reply from what it really is. Its reply (AID X'88') comes back as an
  inbound record: it becomes the query reply, the state goes to Data Pending Read (or Data
  Pending Stacked Enter after an enter, page 1-66), Attention follows (never before the WSF's
  device end), and the next Read Modified sends it.
- RESET key (Figure 1-16 part B, row "Reset Key"): the client's RESET is done inside the client
  and never sent; the keyboard (locked after an AID, System Lock) is the client's. The device
  refuses a key only by its read state (any Data Pending or Retry state).
- SYS REQ: a non-SNA client sends the Test Request Read, the heading SOH % / STX and the
  modified fields (page 1-48); on a local D unit SYS REQ is the test request function (page C-8).
  The record is kept as it came; Attention.
- Orders, WCC, AID keys and 12/14-bit addresses: the RetroIO model (GA23-0059-4).
- TN3270 (RFC 1576 section 4): DO TERMINAL-TYPE, SB SEND, a terminal type IBM-3278-n or
  IBM-3279-n (optional -E), then EOR and BINARY both ways. A channel-attached display
  (`Ibm3270Display`, on its own port or the shared server) takes any model 2 to 5 and runs at the
  client's model while it is connected: its alternate screen is that model's size (a 3278-4 client
  gets 43 rows on a display set up as model 2), and it goes back to its own model when the client
  goes. This is how a local 3270 works on the reference mainframe emulator, which sets the
  display's model from the client's terminal type (`Tn3270SessionOptions.TakeClientModel`). A
  station behind a 3274 on a line keeps its configured model, and the client must name it.
- TN3270E (RFC 2355), off by default (`Ibm3270Settings.Tn3270E`, `Ibm3287Settings.Tn3270E`,
  `Tn3270SessionOptions.OfferTn3270E`): offered after the terminal type; a client that refuses
  goes on in plain TN3270. DEVICE-TYPE REQUEST takes IBM-3278-n[-E] (display) or IBM-3287-1
  (printer); CONNECT must name the device (its address) or its group; ASSOCIATE is for a printer
  whose `PartnerDisplay` names that display, otherwise REJECT with INV-ASSOCIATE, UNSUPPORTED-REQ
  or INV-NAME. The reply is IS type CONNECT name. FUNCTIONS: RESPONSES, and DATA-STREAM-CTL for a
  printer (required there). BIND-IMAGE, SYSREQ and SCS-CTL-CODES are SNA or LU type 1 functions
  (sections 10.3, 10.5) and are left out of the agreed set. Records carry the 5-byte header with
  ERROR-RESPONSE and a sequence number that wraps after 32767 (section 10.4). A NEGATIVE-RESPONSE
  becomes unit check with sense Command Reject, Intervention Required or Operation Check (section
  10.4.1; status 3 Component Disconnected is given Intervention Required); the display then sends
  its whole screen again. ERR-COND-CLEARED becomes device end. ALWAYS-RESPONSE from the client is
  answered positive.
- NVT: the station has no NVT function. Plain TN3270: BINARY or EOR turned off leaves 3270 mode;
  the session asks for it once more and, when it is back, the device sends its whole screen.
  TN3270E NVT-DATA (section 9.1: the client has erased its screen) is dropped and the whole screen
  goes again as 3270-DATA. Data outside 3270 mode is dropped with a notice.
- ATTN and SYS REQ over telnet: IAC BREAK (RFC 1576 section 8) and IAC IP (RFC 2355 section 11)
  are ATTN; a non-SNA server ignores them, and on a local 3274 ATTN outside an SNA LU-LU session
  gives only Input Inhibit Minus Function (GA23-0061-2 page C-10), so the session gives a notice
  and nothing else. IAC IP in plain TN3270 "may" be ignored by a non-SNA server (RFC 1576 section
  9) and is. IAC AO (SYS REQ under the SYSREQ function) is ignored: that function is SNA only
  (RFC 2355 section 10.5.2); SYS REQ comes as the test-request record above.

## Greeting screen (2026-12-07)

Ronny's decision: a TN3270 client that connects is shown a greeting before the program writes
anything. `Ibm3270Display.Greeting` (an `Ibm3270Greeting`, set by the machine; null or `Enabled`
false = the empty screen as before) is sent to the client as one Erase/Write with keyboard restore.
It is only what the client sees: the device's own screen stays empty, the program gets the same
Device End as before, every field is protected and none is modified (a key on it sends the AID and
the cursor only), and the program's first Erase/Write replaces it.

Layout on the default 24 by 80 screen:

- rows 0 to 5, RetroCore's own block (Ronny's limit: at most 7 rows), label plain, value
  intensified: `RetroCore: <version> (<commit>)  built: <date>`, `Host: <name>  system: <OS,
  architecture>`, `Date: <now, with UTC offset>`, `Server: <ip:port>  client: <ip:port>`,
  `Machine: <name>, model <CPU model>, CPU id <id>, <n> processor`, `Device: <0C0>  terminal:
  <3279-2-E>`. Version and commit: the program's informational version (retrocore-cli or the window
  app); build date: the `BuildDate`/`BuildTime` the build recorded, else the program file's date,
  marked `(file)`. Server and client: from the station's own TN3270 server
  (`IDisplayStationPeer`); through the shared serial server only the client's address is known
  (from its holder text), the server address shows `not known`;
- row 6 empty;
- rows 7 to 23: TK5's greeting file (`herclogo.txt`, the file TK5 ships at the root of its folder),
  drawn by `Ibm3270GreetingFile` in its own format (`@SBA row,col`, `@SF` with H/P/I, `@NL`,
  `@ALIGN NONE|LEFT|RIGHT|CENTER`, `$(NAME)` variables). Its own information block (the text before
  its first `@ALIGN` other than NONE: emulator version, host, LPAR, device number) is not drawn; its
  orders still move the position, so TK5's picture lands on rows 7 to 23 as the file puts it.
  Variables filled with RetroCore's values: VERSION, BDATE, HOSTNAME, HOSTOS, HOSTOSREL, HOSTOSVER,
  HOSTARCH, HOSTNUMCPUS, LPARNAME (the machine's name: a System/370 has no LPAR), CCUU, ccuu, CUU,
  cuu, DEVN, CPUMODEL, CPUSERIAL, DATE, TIME. Not filled, shown by name and reported through
  `Problem`: CSS and SUBCHAN (a System/370 has neither), BTIME (BDATE carries the time), and
  environment variables (never read). A file with an order the format does not have is not drawn
  at all (reported); a field below row 23 is left out (reported). The file is only read, at each
  connection.

## Where the screen is (changed 2026-12-07)

The client holds the screen the operator works on; the device works the way the reference local
3270 does:

- Every write (Write, Erase/Write, Erase/Write Alternate, Erase All Unprotected, Write Structured
  Field) goes to the client unchanged except for the command code.
- An AID key: the client's inbound record (AID, cursor, modified fields) is the enter data, kept
  unchanged; Data Pending Enter and Attention. Nothing is sent to the client. The program's read
  command gets the record as it came.
- A read with nothing waiting asks the client: a Read Buffer (any state but Data Pending Enter)
  and a Read Modified in Normal state send the same read command to the client, and the read ends
  when the client's record has come. A Select RM in Normal state sends the client nothing and
  gives device end after the immediate command time; only a Read Modified chained right after it
  asks the client (TK5's VTAM chains Select RM in front of plain writes, and a real 3274 builds
  the stream inside the control unit). The one difference: that Read Modified gets the client's
  buffer as it is when the Read Modified runs, not when the Select ran. The channel operation stays working meanwhile (`IS370SignalingDevice.NoEndYet`). A
  Select RBP or RMP applies to that record (Read Buffer from the address; Read Modified leaves
  out fields whose attribute is before it). A client that goes while the device waits ends the
  read with unit check, sense Data Check, as the reference does.
- The device keeps a screen model of its own (`Screen`): every write is applied to it, which is
  how a refused stream is found (Operation Check), and it is what the device sends the client
  again after the client lost its screen (a TN3270E negative response, 3270 mode coming back).
  It holds what the program wrote; what the operator typed and has not sent is only at the
  client, so a screen sent again after such an event does not have it. The Clear key clears it.

Before 2026-12-07 the device asked the client for its whole buffer (Read Buffer) on every key
that sends data and loaded it into its model, and it answered the query from its model; both
cost 10 to 70 ms per screen under TK5 and differed from the reference.

## Shared serial server (2026-12-02)

Ronny decided that 3270s share the machine's one shared-server port (design:
`src/docs/architecture/serial-port-shared-server-design.md`, "3270 terminals"). That
server asks each client for its terminal type; a TN3270 client is handed to a
`Tn3270SharedEndpoint`, whose session checks that it would have asked the same, reads the
client's answer and goes on. A type may carry `@ADDRESS` or `@GROUP` (`IBM-3278-2@0C0`) there.
The own server (`Tn3270Server`) stays, for a station given a port of its own.

## IBM 3287 printer (2026-12-02)

`Ibm3287Printer` is a 3287 (models 1 and 2) on the same local 3274 D unit, in 3270 data stream
mode, for example TK5's printer at 0C7. Sources: GA23-0061-2 (Figure 1-8 commands, Figure 1-9
WCC, pages 2-19 to 2-24 printers, Figures 3-3 to 3-6 status) and GA23-0059-4 chapter 8 (Table 8-1,
the WCC for printers).

- Commands: Write, Erase/Write, Erase/Write Alternate, Read Buffer, Read Modified, Erase All
  Unprotected (immediate), No Operation, Sense, Sense ID (FF 3274 1D), Select RM/RB/RMP/RBP/WRT
  (immediate, with the same chain checks as the display), Write Structured Field. A write
  (also the Write after Select RMP/RBP, pages 1-71, 1-72) ends with channel end alone; device
  end follows when the buffer transfer is over, or, with Start Print, when the printout is done,
  timed from when the channel takes the channel end. Busy alone while printing.
- Start Print is held until the channel program ends (`ChainEnded`). A command chained after the
  write (or after any Write Structured Field) gives unit check, sense Operation Check, on the
  write's device end (Figure 3-6 part 2, page 3-10), and the print is suppressed (Figure 1-19,
  Operation Check item 3): it is never made.
- Read Partition Query: answered by the device as for a display (pages 1-35, 1-65): device end,
  then Attention, Data Pending Read; Read Modified sends the reply and goes to Retry Read (Read
  Modified sends it again); Read Buffer sends the buffer; any write, WSF or EAU acknowledges it
  (page 1-62). The reply is the one "for a control unit with a device without an EAB" (page 1-50):
  AID X'88', Usable Area with the 3287 values of pages 1-52 to 1-54 (hard copy, 14-bit
  addressing, width X'84', depth X'66', dot spacing, matrix 10 by 8, buffer size) and Implicit
  Partition in the printer form of page 1-58 ("in reply to a Query directed to ... any non-SNA
  printer device"). The buffer size in Usable Area is the alternate size: page 1-54 says
  "equivalent to display sizes" and the display rows give each model's largest size (this
  device's reading).
- Write Structured Field: the fields go to the buffer and the client; an Outbound 3270DS write
  with Start Print in its WCC prints like a Write.
- System reset (`IS370ResettableDevice`) returns the printer from the alternate size to the
  default (page 1-20) with an Erase/Write, WCC 0, which also clears the buffer; the manual does
  not say what a reset leaves in the buffer.
- SCS: not received. Page 2-25 and page 1-3 give SCS only to a printer working as LU type 1
  (SNA), and the SCS Data structured field is for "a printer in an LU type 1 session" (page 1-34);
  a non-SNA local 3287 is not one.
- Printout (`Ibm3287Printout`): WCC bits 2-3 pick 40, 64 or 80 positions per line, or
  unformatted (NL, EM, CR, line length 132 or `MaxPrintPosition`). Formatted lines of only nulls,
  attribute positions or nonprint characters are left out; NL, EM and CR print as spaces there.
  A valid FF (first print position) skips to the next form, except on a form already at its first
  line. Text: line feed per printer line feed, form feed U+000C, carriage return U+000D for CR.
  Code page 037.
- Output: each printout is added to `OutputFile` (a host text file), and every write record goes
  on, in TN3270 codes, to a TN3270 printer client when one is attached; the client prints it.
- Ready: with an output file always; without one only while a client is attached. Not ready: unit
  check, sense Intervention Required; becoming ready: device end.
- `Tn3270SharedEndpoint(printer, settings, address)`: kind `3287`, model 1; its TN3270 session
  takes terminal type `IBM-3287-1` only (`Tn3270SessionOptions.Printer`). That name is the
  printer device type of RFC 2355 section 7.1 (TN3270E); a plain TN3270 printer client sending
  it as its telnet terminal type is the form taken here, not an RFC rule.
- Settings (`Ibm3287Settings`): output file, shared server on/off, group, maximum print position,
  alternate size (1920, 2560, 3440 or 3564), transfer and print times (default 0, chosen).

Not built for the 3287: the printer's own TN3270 server port (the shared server is the way in),
cancel print and the PA keys, operator-set lines per inch and page length, TN3270E PRINT-EOJ (a
non-SNA local 3287 has no end of bracket to send it on). Nulls in an unformatted printout print as
spaces and no line is left out: page 2-23 gives the leaving-out rule for formatted printouts only.

The shared server hands out printers: a client with terminal type `IBM-3287-1` (optionally
`@ADDRESS` or `@GROUP`) is given a free endpoint of kind `3287`.

## Not built (each fails loudly or is listed here)

- RESET key in Data Pending Enter and Retry Enter (Figure 1-16 part B: both go to Normal). The
  client does RESET itself and never sends it, so the device cannot see it; a key sent in those
  states is refused with a notice.
- A client that never answers a read command the device sent it keeps the channel operation
  working until the client goes (the reference behaves the same).
- Read Partition with a read operation (RB, RM, RMA) and Query List: not in the 3274's list
  (page 1-35 gives only `01 FF 02`); ended with Operation Check.
- After a query is acknowledged in Data Pending Stacked Enter / Retry Stacked Enter, the state
  goes back to Data Pending Enter (Figure 1-16 part B); the figure names no new Attention, so none
  is raised.
- TN3270E settings and `PartnerDisplay` are in the settings classes; the machine's device list
  (Machines.S370) does not set them yet, so there is no .ini line or help line for them.
- 3274 timings: command times are settings, default 0 (a chosen value).

## Note on the RetroIO package

The device keeps the local read states of the 3274 itself. When the program sends a Read Partition
Query after Enter, the device passes it to the client and stacks the enter data behind it
(GA23-0061-2 Figure 1-16 part B). The query reply must come from the client.

A client built on the RetroIO screen model refuses that query by default, with an error and no
reply: on a network a display does so (GA23-0059-4 page 3-18). Set
`Display3270.LocalAttachment = true` (RetroIO 0.1.0-alpha.12 or newer) in a client that is to act as
a display on a local 3274; it then answers. The device's own copy of the screen never gets an
Enter, so the setting would do nothing there.

Not known: what other TN3270 client programs do with such a query. With one that does not answer,
the device waits for a query reply that never comes, and the program gets no Attention.
