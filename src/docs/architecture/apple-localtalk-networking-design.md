# Apple LocalTalk networking - the Mac side (SCC SDLC, LLAP, the AppleTalk stack, printing)

Status: research and design only, 2026-11-18. No code has been written for this.
Companion document (written separately): [apple-localtalk-transports.md](apple-localtalk-transports.md)
covers how frames travel - TCP, the shared hub in RetroServer, the HDLC gateway (hdlcgw), real serial
ports and real Apple hardware. This document covers what happens INSIDE the emulated Mac and the
protocol nodes, and stops at the point where a frame leaves the emulator.

Rule for this document: everything marked **not verified** is a claim from a document or from
memory that nobody has checked against a running machine or a ROM.

---

## 0. Words used in this document

| Word | What it means |
|---|---|
| SCC | The Zilog Z8530 Serial Communications Controller, the Mac's two-channel serial chip. Channel A = modem port, channel B = printer port. |
| Async mode | The ordinary serial mode: each byte sent on its own with a start bit and stop bits. This is what a terminal or a serial printer uses. |
| SDLC / HDLC | A synchronous framing: a whole packet ("frame") is sent as one stream of bits, opened and closed by the flag byte `01111110` (0x7E), with a 16-bit checksum at the end. SDLC is IBM's name, HDLC the ISO name; for this purpose they are the same framing. |
| Flag | The byte 0x7E that marks the start and end of a frame. |
| Bit stuffing | The sender inserts a 0 after any five 1s in a row, so the data can never look like a flag. The receiver removes it. |
| Abort | Seven or more 1s in a row. It means "throw this frame away". |
| FCS / CRC | Frame Check Sequence: the 16-bit CRC-CCITT checksum at the end of each frame (polynomial x^16+x^12+x^5+1, started at all ones, sent inverted). A good frame including its FCS always leaves the remainder 0x1D0F (binary 0001110100001111). |
| FM0 | The line code LocalTalk uses ("biphase space"): the signal flips at the start of every bit, and a 0 adds an extra flip in the middle. The clock is therefore carried in the data. |
| DPLL | The SCC's built-in digital phase-locked loop: it recovers the bit clock from an FM0 signal. |
| Hunt | The SCC receiver state "looking for a flag". It is the SCC's carrier-sense: Hunt = 1 means no frame is on the line. |
| LocalTalk | Apple's cable and electrical signalling: 230.4 kbit/s, RS-422, FM0, SDLC framing. |
| LLAP | LocalTalk Link Access Protocol: the 3-byte header (destination node, source node, type) and the rules for who may talk when. |
| Node ID | An 8-bit LocalTalk address. 1-127 = workstations, 128-254 = servers, 255 = everyone (broadcast), 0 = not allowed. |
| DDP | Datagram Delivery Protocol: AppleTalk's packet layer above LLAP (sockets, like ports in TCP/IP). |
| NBP | Name Binding Protocol: turns a name like `My Printer:LaserWriter@*` into a node and socket. The Chooser uses it to fill its list. |
| ATP | AppleTalk Transaction Protocol: reliable request/response. |
| PAP | Printer Access Protocol: the print-job connection, built on ATP. |
| ASP / AFP | AppleTalk Session Protocol and AppleTalk Filing Protocol: what AppleShare file servers speak. |
| .MPP / .ATP / .XPP | The Mac's AppleTalk drivers: .MPP = LLAP + DDP + NBP, .ATP = ATP, .XPP = ASP and AFP calls. |
| Chooser | The Mac desk accessory that turns AppleTalk on and off and lists printers and file servers. |
| PRAM | The Mac's battery-backed parameter memory. It stores, among other things, "AppleTalk active" and the last node ID used. |

---

## 1. What our Z8530 does today

Files read (all under `Nuget\`):

- `RetroCore.Chips.Zilog\src\SCC\Z8530\Z8530SCC.cs` (1515 lines), `Channel.cs`,
  `Registers.cs`, `HelperEnum.cs`
- `RetroCore.Adapters.Console.Zilog\src\Z8530ChannelConsole.cs`,
  `MacSccSerialPorts.cs`, `Z8530PrinterPorts.cs`, `Z8530PrinterHandshake.cs` (commit 0ce44e84f)

What it does (read in the code):

- **Byte-level async only.** Writing the data register raises `OnChannelATransmit` /
  `OnChannelBTransmit` with the byte, at once; the transmit buffer is reported empty and "all sent"
  immediately (`WriteData`). Receiving is `TryQueueReceiveData(channelA, byte)`, which puts a byte in
  the receive FIFO and raises the receive interrupt.
- **WR4, WR6, WR7, WR11 are stored and read back, but nothing acts on them.** Choosing SDLC mode in
  WR4 (bit 5 set, bits 2-4 clear) changes nothing: there is no flag, no CRC, no bit stuffing, no
  framing, no hunt.
- **The register names for SDLC exist** (`RR1Flags.EndOfFrame`, `CrcFramingError`, residue codes;
  `RR0Flags.SyncHunt`, `TxUnderrun`, `BreakAbort`; `WR3` `ENTER_HUNT_MODE`, `ADDRESS_SEARCH_MODE`;
  `WR15` `SDLC_FIFO_ENABLE` and the RR4-RR14 mirror logic), but no code sets EndOfFrame, SyncHunt,
  TxUnderrun or BreakAbort from line activity.
- **No RTS output.** The chip has DCD and CTS inputs (`DCD_A/B`, `CTS_A/B`) but does not publish the
  RTS bit of WR5 to anything. On the Mac, RTS switches the LocalTalk line driver on and off (Guide to
  the Macintosh Family Hardware, p.361: "A line driver is enabled by lowering the SCC's Request To
  Send (RTS) output"). LocalTalk cannot work without it.
- **No DPLL, no clock-source selection** (WR11 / WR14 DPLL commands are stored only). The baud-rate
  generator is modelled for the zero-count interrupt.
- **Local loopback (WR14 bit 4)** is modelled for bytes: the Mac IIci POST self-test depends on it.
- `Z8530ChannelConsole` connects a channel to a terminal or a printer as a plain byte stream.
  `MacSccSerialPorts` gives each Mac `modem-port` (A) and `printer-port` (B).

**Already in the repository and worth reading (not copying blindly):**

- `RetroCore.Chips.Zilog\src\SIO\SioChannel.cs` (2735 lines) - the Z80 SIO has a
  bit-level synchronous and SDLC receiver and transmitter: `sdlc_receive`, `sync_receive`,
  `enter_hunt_mode`, `update_crc`, `tx_setup(... framing, crc_tx, abort_tx)`, bit-stuffing history,
  and the constant `SDLC_RESIDUAL = 0x1d0f`. The Z80 SIO and Z8530 share the SDLC design, so this is
  the nearest existing code. Whether it is correct has **not been verified** for this use.
- `RetroCore.Chips.Motorola\src\ADLC\MC6854` - the BBC Micro's Econet chip, another
  HDLC controller, and `RetroCore.Buses.Econet` - a shared-cable bus model that already
  does "many machines on one wire". Econet is the closest existing pattern for a LocalTalk bus.
- `RetroCore.Machines.MacIIci\DOCS\HANDOFF.md` notes that with the wrong VIA strap the
  IIci ROM goes to "the AppleTalk hardware-fault diagnostic mode at `SCC_SerialMonitor_StateMachine`".

### 1.1 What SDLC mode needs (from the Zilog SCC technical manual, 1986, section 5.3)

Receive:
1. WR4 = SDLC mode (bit 5 = 1, bits 4-2 = 0). WR7 = flag 0x7E. WR6 = this node's address.
2. The receiver always looks for flags. While no flag has been seen it is in Hunt; RR0 Sync/Hunt = 1.
   Both changes of Sync/Hunt can raise an external/status interrupt (WR15 bit 4).
3. **Address search** (WR3 bit 2): when set, only frames whose first byte equals WR6 or 0xFF reach
   the FIFO. WR3 bit 1 (sync-character load inhibit) narrows the match to the top four bits. When
   clear, every frame reaches the FIFO. **LLAP's first byte is the destination node**, so the Mac can
   let the SCC throw away frames for other nodes. Which setting the Mac driver uses is
   **not verified**.
4. Bit stuffing removed on receive. CRC is checked over everything between flags (WR3 bit 3 is
   ignored in SDLC mode); preset to ones when WR10 bit 7 = 1. The CRC result is valid only when
   RR1 End of Frame is set; the good remainder is 0x1D0F.
5. Closing flag: the last byte goes to the FIFO, the residue code (RR1 bits 1-3) is latched, CRC
   Error and End of Frame are put in the status FIFO. End of Frame reaching the top of the FIFO is a
   **special receive condition** (RR1); in "interrupt on special condition" modes the program must
   issue Error Reset (WR0) to unlock the FIFO. The last two CRC bits never reach the FIFO.
6. Seven 1s in a row = abort: RR0 Break/Abort set (external/status interrupt possible), receiver
   forced back into Hunt.
7. WR3 bit 5 (auto enables): DCD becomes a receiver enable.

Transmit:
1. Flags in WR7. The SCC does not send the address; it wraps the bytes the program writes in
   flags and CRC.
2. Reset Tx CRC (WR0 bits 7-6) while idling; WR5 bit 0 enables the CRC generator.
3. **Tx Underrun/EOM** decides the end of a frame: when both transmit buffer and shift register are
   empty, if the latch is reset the SCC sends the CRC then flags (or abort then flags if WR10 bit 2
   is set); then it sets Tx Underrun/EOM (external/status interrupt possible). The program resets
   the latch (WR0) after writing the first byte of a frame.
4. Send Abort (WR0) sends 8-13 ones and empties the transmit buffer.
5. Idle line: flags, or all 1s when WR10 bit 3 (mark idle) is set.
6. The zero inserter adds five bit times of delay between the shift register and TxD.
7. WR10 bits 6-5 choose NRZ/NRZI/FM1/FM0; the DPLL (WR14) recovers the clock in FM mode.

### 1.2 What the Mac needs on top of the chip

- **RTS drives the line driver.** Only when RTS is asserted does the Mac's frame reach the cable.
  Between transmissions the driver is high-impedance so others can talk (Guide, p.361).
- **The clock.** RTxC on both channels is 3.672 MHz on the classic Macs; on two-VIA machines port A
  can take an external clock when VIA vSync is low (Guide, pp.361-363, and the per-model chapters).
  3.672 MHz / 16 = 229.5 kHz, close to the nominal 230.4 kbit/s - which divider and which DPLL mode
  the driver programs is **not verified** (needs a trace of the ROM's SCC writes).
- **The driver polls, with interrupts off.** The Guide (p.362) says: "AppleTalk communications are
  not interrupt driven; during AppleTalk communications, the AppleTalk Driver has complete control
  of the computer." So the .MPP driver busy-waits on RR0/RR1 during a frame. Our SCC must therefore
  update RR0/RR1 **in step with emulated time**, bit by bit or byte by byte - not "instantly",
  because the driver's timing loops count on it.
  (The same page also says the driver "runs the SCC chip in asynchronous mode". That contradicts
  the Zilog manual and Inside AppleTalk appendix A, which name SDLC framing and the hunt bit. The
  contradiction is open; the ROM trace in step 1 of the plan settles it.)
- **VIA timing.** The SCC's W/REQ line is visible on VIA (A) bit 7 so the floppy driver can drain
  the SCC during a disk transfer (Guide, p.362). The LLAP timers (400 us gap, 200 us CTS wait,
  100 us backoff slots) are made by the driver in software from the CPU or VIA timers - **not
  verified** which.

### 1.3 The LLAP access rules the Mac runs (Inside AppleTalk, chapter 1 and appendix B)

- Frame: flags, destination, source, type, data (0-600 bytes; for DDP the first 2 bytes carry a
  10-bit length), FCS, closing flag, then an abort sequence that tells receivers the line is free.
  A valid LLAP packet is 5-603 bytes; the receiver drops anything under 3 bytes after FCS or over
  605 bytes.
- Types: 0x01-0x7F data (DDP uses 1 = short header, 2 = long header); 0x81 ENQ, 0x82 ACK,
  0x84 RTS, 0x85 CTS; other 0x80+ values are thrown away.
- Before sending: wait for the line to go idle, then 400 us (the inter-dialog gap, IDG), then a
  random 0..backoff-1 slots of 100 us. If the line becomes busy, defer and start again.
- Directed send: lapRTS, wait up to 200 us (inter-frame gap, IFG) for lapCTS, then the data frame.
  No CTS = treated as a collision; backoff doubles (max 16). 32 defers or 32 collisions = give up.
- Broadcast (destination 255): lapRTS to 255, then the data frame without waiting for a CTS.
- A sync pulse (the drivers on then off for two 1.5-bit-time intervals) goes before the RTS frame
  so other nodes see "missing clock" quickly.
- Node ID: a workstation picks 1-127 (a server 128-254), starting from the PRAM hint, and sends
  lapENQ to that ID. Any lapACK means "taken, pick again". Workstations send 20 sets of ENQs,
  servers 120. A node whose address is valid answers ENQ with ACK and RTS with CTS.
- Byte time 39 us worst case; a gap of more than 1.5 byte times inside a frame is an underrun.

### 1.4 What this means for a shared hub (RetroServer)

A real LocalTalk cable is one shared wire with microsecond timing. A TCP hub joining several
emulators cannot keep the 200 us CTS rule: one round trip over TCP is longer than that, and the
emulators do not run in lock-step. So the hub cannot carry the raw RTS/CTS dialog between machines.
Design rule for the Mac side, so it fits the hub cleanly:

1. **What leaves the emulator is one whole LLAP frame**: destination, source, type, data - without
   flags, stuffing or FCS (those belong to the wire format, and the gateway re-creates them for a
   real cable). The FCS result is still computed by our SCC on transmit, and checked on a frame
   that arrives, so frame damage from a real line is still seen.
2. **lapRTS / lapCTS / lapENQ / lapACK are answered locally, inside each emulator**, by a small
   "line model" next to the SCC. When the Mac sends lapRTS to node N, the line model answers lapCTS
   at once if node N is known to exist on the hub (the hub keeps the list of claimed node IDs), and
   stays silent if not. When the Mac sends lapENQ for ID N, the line model answers lapACK if the
   hub says N is taken. These control frames do not go on the hub (except the ID claim itself, as a
   message to the hub). This is the frame-level choice in section 4; it replaces the cable timing,
   not the Mac's own driver, which still runs unchanged.
3. **Data frames are delivered into the receiving Mac's SCC as bits/bytes in emulated time**, with
   the real flag/hunt/end-of-frame behaviour, so the receiving driver sees what it would see on a
   real cable. A frame that arrives while the Mac is not in a receive loop is held until the line
   model shows the line "busy" through the hunt bit; whether the Mac driver drops frames it is too
   slow for, as a real one would, is part of the test plan.
4. Broadcasts (destination 255) go to every node on the hub.

Whether point 2 is what Ronny wants, rather than carrying the real timing, is open decision D2.

---

## 2. Which Mac code drives LocalTalk

Measured 2026-11-18 by searching the ROM images in the media folder for driver names (counts of the
string in the image):

| ROM | .MPP | .ATP | .XPP |
|---|---|---|---|
| Macintosh 128K (28BA61CE) | 0 | 0 | 0 |
| Macintosh 512K (28BA4E50) | 0 | 0 | 0 |
| Macintosh Plus v3 (4D1F8172) | 2 | 3 | 0 |
| Macintosh SE (B2E362A8) | 2 | 3 | 2 |
| Mac II / IIx / IIcx (97221136) | 2 | 3 | 2 |
| Mac IIci (368CADFE) | 4 | 6 | 3 |

So the Plus, SE and IIci ROMs contain the .MPP and .ATP drivers; SE and later also .XPP. The 128K and
512K ROMs do not - there AppleTalk comes from the System file (**not verified** which file).
That the ROM drivers are the ones used, rather than newer copies from the System file (AppleTalk
Phase 2 versions replace the ROM ones), is **not verified**; it depends on the System version.

What the Mac needs before the Chooser shows anything:

1. "AppleTalk active" is chosen in the Chooser, and stored in PRAM. The SCC port B then belongs to
   AppleTalk and the printer port cannot be used for a serial printer at the same time.
   (Port B is the AppleTalk port: Guide p.360, "For most purposes, the AppleTalk Manager uses only
   port B".)
2. .MPP opens, programs the SCC for LocalTalk, acquires a node ID with lapENQ.
3. The Chooser shows icons for the drivers in the System Folder (e.g. "LaserWriter", "AppleShare").
   Clicking one sends an **NBP lookup** for that type, e.g. `=:LaserWriter@*`, broadcast; each
   printer answers with its name, and the names appear in the list. On a network with routers it
   first asks for the zone list (ZIP); on a single cable with no router there are no zones and the
   Chooser shows none (Live Wired, chapter 8 and 15). NBP gives up after about two seconds
   (Live Wired, chapter 15).
4. **For two Macs to see each other**: the Chooser lists nodes that register a name of the type
   the chosen icon looks for. A plain Mac does not register anything; with System 7 File Sharing on,
   it registers as an AFP server and shows under "AppleShare" (**not verified** for which System
   versions run on our machines).

So, from our machines, the minimum is: SCC port B in SDLC mode with RTS, hunt, end-of-frame, CRC,
abort and the RR0/RR1 interrupts behaving as in section 1.1, at the right speed in emulated time,
and the PRAM saving "AppleTalk active" (the PRAM is already kept, see `IBatteryBackedMemory`).

---

## 3. The AppleTalk stack a printer node needs

From Inside AppleTalk, 2nd edition (chapters 4, 7, 9, 10, appendix C):

| Layer | What it does | Key numbers |
|---|---|---|
| LLAP | node IDs, ENQ/ACK, RTS/CTS | section 1.3 |
| DDP | sockets inside a node | LLAP type 1 = short header (5 bytes: 10-bit length, dest socket, source socket, DDP type). Sockets 1-127 fixed, 128-254 handed out on request. |
| NBP | names | runs on socket 2 (the "names information socket"), DDP type 2. Lookup (LkUp) is broadcast on a single cable; each matching node sends LkUp-Reply with its name tuple (node, socket, enumerator, object:type@zone). |
| ATP | request / up to 8 response packets, retries, "exactly once" | DDP type 3. Max 578 bytes per response packet (from memory, **not verified** in the book). |
| PAP | the print connection | on ATP. OpenConn / OpenConnReply (connection ID, flow quantum, status string), SendData, Data (up to 512 bytes per ATP response), Tickle (keep-alive), CloseConn, SendStatus / Status. The **workstation pulls**: the printer sends SendData asking for data, the Mac answers with Data. Flow quantum on the LaserWriter = 8 (so up to 8 x 512 bytes per read). The LaserWriter takes one job at a time. |
| ASP | sessions for file servers | on ATP. |
| AFP | file server commands | on ASP. |
| AEP | echo | DDP type 4 (the Mac or a test can "ping" a node). |

### 3.1 What a printer receives

- **LaserWriter (PostScript)**: the Mac's LaserWriter driver opens a PAP connection and sends a
  PostScript program. Before the job it may also query the printer and send ("download") its
  "Laser Prep" dictionary. The answers it expects to queries are PostScript output sent back over
  PAP. Exactly which queries each driver version makes, and what replies it accepts, is
  **not verified**; it must be captured from a real run.
- **ImageWriter II / LQ with the LocalTalk Option card**: the same ImageWriter command codes that go
  over the serial cable (escape sequences and bitmap graphics), carried over AppleTalk. The NBP type
  name and whether it uses PAP is **not verified** - no document on disk describes the LocalTalk
  Option card's protocol (Apple Facts 4/95 only lists the card as a product, and says the ImageWriter
  II with the option supports one to three users).

### 3.2 Turning it into PDF with our printer chain

Our printer chain (see [printer-emulation-plan.md](printer-emulation-plan.md)) has port, model and
output layers and its own PDF writer. The ImageWriter II model (`ImageWriter2Printer`, id
`imagewriter2`) was built 2026-11-18 for the serial cable.

- **ImageWriter over LocalTalk**: once the PAP/ATP (or whatever the card uses) layer hands out the
  byte stream, it goes into the same ImageWriter model as the serial cable. No new rendering.
- **LaserWriter**: the data is PostScript. Options:

| Option | What it is | Cost / downside |
|---|---|---|
| P1. Pass the PostScript through | Save the job as a `.ps` file, and (if present) let an installed Ghostscript make the PDF. | Cheap. Needs an outside program for PDF; the driver's queries need hand-written answers. |
| P2. Our own PostScript interpreter | A PostScript Level 1 interpreter in C#, drawing through our PDF writer. | Large (months). PostScript is a full programming language plus fonts. |
| P3. Emulate a real LaserWriter | A 68000 machine running a real LaserWriter ROM (Adobe's interpreter), its bitmap fed to our PDF writer. | Needs the LaserWriter ROMs and hardware documents (none on disk). Medium-large, but it is the real mechanism: it answers the driver's queries exactly as the printer did. |
| P4. Use the ImageWriter only | Tell users to pick the ImageWriter in the Chooser. | No LaserWriter. |

Recommendation: P1 first (shows the whole chain end to end), P3 as the real target. Open decision D4.

### 3.3 A file server node (low priority, later phase)

For the Chooser and the Finder to use an AppleShare server, the node must have: a server node ID
(128-254, 120 ENQ sets), NBP name of type `AFPServer`, ASP (open session, commands, writes,
tickles, status - the status block names the server and its AFP versions) and AFP (log in, list
volumes, open volume, enumerate directories, read/write forks, Finder info, desktop database calls).
Exactly which AFP calls a System 6 or 7 Finder makes in what order is **not verified**; it needs a
capture. This is a large piece and it lives in RetroServer (see the transports document); this
document only fixes what the Mac side must deliver to it: whole LLAP frames, as in section 1.4.

---

## 4. Options and their cost

| # | Option | What it means | Cost / downside |
|---|---|---|---|
| A | SCC SDLC at **bit level** | The SCC really shifts bits: flags, stuffing, CRC, abort, hunt, residue, underrun, DPLL, all in emulated time. Frames on the "wire" are bit streams. | Most work in the chip (~1-2 weeks, **estimate**), slowest at run time (230,400 bit events a second per active line). Matches the chip manual exactly, can talk raw bit-stuffed HDLC to the gateway. |
| B | SCC SDLC at **byte level, frame-level outside** | Inside the chip the same registers, status bits, interrupts and timing as A, stepped once per byte time (~35 us); the frame is assembled and its CRC computed per byte. What leaves the emulator is a whole LLAP frame. | Less work, fast. Cannot show bit-level faults (residue codes for odd bit counts - LocalTalk never uses them). Bit stuffing and FM0 are done by the gateway or a shared helper when a real wire is used. |
| C | Virtual LocalTalk network inside RetroCore | Several emulated Macs in one RetroCore process on one bus object (like the Econet bus). | Easy timing (one clock). Does not reach other PCs or real hardware; RetroServer's hub covers that. |
| D | Emulated LaserWriter / ImageWriter node | A node (in RetroCore or RetroServer) that answers NBP, PAP and hands the data to our printer chain. | Medium. Needs the PostScript decision (section 3.2). |
| E | Mac IIci Ethernet | The IIci has NuBus slots; Ethernet cards (EtherTalk) exist. **Note only**, not part of this plan. | - |

Recommendation: **B inside the chip, with the line model of section 1.4 answering RTS/CTS/ENQ/ACK,
plus the shared hub.** It keeps the registers and interrupts the Mac driver sees real, at a cost the
machine can run at full speed. Option A remains possible later inside the same chip if a bit-level
need appears (open decision D1).

Rule check (RULE #0c, emulate the mechanism): the chip's registers, status bits, timing and
interrupts are the real mechanism and are modelled fully in both A and B. The line model in
section 1.4 does replace the cable's microsecond RTS/CTS timing, because a TCP network cannot carry
it; that is a change of the medium, not a shortcut inside the Mac, and it must be written down as such
in the code and in BUGS.md if chosen.

---

## 5. Step plan (each step has its tests)

1. **Trace the real driver.** Boot the Plus (then SE, IIci) ROM, turn on AppleTalk in the Chooser,
   log every SCC register write and read on channel B, every RTS change, and the VIA timer use.
   Output: the exact init sequence (WR4/WR10/WR11/WR14/WR3/WR5/WR6/WR7/WR15), clock mode, and the
   polling loop. Settles the "asynchronous mode" contradiction. *Test: a recorded trace file committed
   as a fixture.*
2. **Framing helpers (shared code, no chip yet)**: CRC-CCITT, bit stuffing and unstuffing, flag and
   abort detection, FM0 encode/decode. *Unit tests*: known frames with known FCS (the 0x1D0F residue),
   stuffing of 0x7E/0xFF runs, abort in the middle of a frame, FM0 round trip.
3. **Z8530 SDLC in the chip**, at the level chosen in D1: WR4 SDLC, WR7 flag, WR6 address and
   address search, hunt and RR0 Sync/Hunt, RR1 End of Frame / CRC error / residue, special receive
   condition, Error Reset, Tx CRC reset, Tx Underrun/EOM, Send Abort, mark/flag idle, RTS output
   event, auto enables. *Unit tests*: one test per behaviour quoted in section 1.1, written against
   the Zilog manual text; local loopback in SDLC mode (a frame sent comes back with End of Frame and
   no CRC error).
4. **Mac wiring**: channel B RTS -> line driver; a `localtalk` choice for `printer-port` next to
   `terminal` and `printer` (with its .ini line and help line, per the runtime options rule).
   *Test*: the Plus ROM with AppleTalk on gets a node ID on an empty line (no ACK) - the PRAM node
   hint changes; no SCC fault screen.
5. **Line model + in-process bus** (option C): two Macs in one process. *Test*: both get different
   node IDs; Mac 2 sends AEP echo to Mac 1 and gets the answer (needs a small test program, or
   System 7's File Sharing and the Chooser).
6. **Hub transport** (from the transports document) under the same line model. *Test*: the same
   two-Mac test across two processes.
7. **Two Macs see each other in the Chooser**: System 7 File Sharing on Mac 1, Chooser on Mac 2
   lists it under AppleShare. *Test*: a headless boot test that runs the NBP lookup and checks the
   reply; plus a screenshot run in the visible window for Ronny.
8. **Printer node, ImageWriter first** (depends on D3/D4): NBP name, the protocol the LocalTalk Option
   card uses (to be found), into the ImageWriter model, PDF out. *Test*: print a page from TeachText
   to the node; the PDF exists and has the expected text drawn.
9. **LaserWriter node**: NBP `LaserWriter`, PAP server (flow quantum 8, one job, status string),
   answers to the driver's queries captured from a real run, PostScript out per D4. *Test*: a print
   job reaches a `.ps` (and PDF) file; PAP unit tests for OpenConn/SendData/Tickle/CloseConn.
10. **Low priority, later: AppleShare file server node in RetroServer**: ASP and AFP as in 3.3.
    Steps: (a) capture a real System 6/7 AppleShare session; (b) ASP open/status/tickle/close with
    unit tests from the capture; (c) AFP login (guest) and volume list - the Chooser shows the server
    and its volume; (d) directory enumeration and read - the Finder opens a window; (e) write and
    create. Each step tested against the capture first, then a live Mac.
11. **Real hardware**: through hdlcgw (see the transports document). *Test*: a real Mac or a real
    LaserWriter sees the emulated node.

---

## 6. Open decisions for Ronny

- **D1 - how fine the SCC model is.** (a) Byte steps in emulated time, whole frames out
  (Recommended: fast, registers and interrupts real, enough for LocalTalk). (b) Real bit-by-bit
  shifting (slower and more work, but can feed raw bit-stuffed HDLC straight to the gateway).
- **D2 - who answers "may I send?" between Macs on the shared hub.** (a) Each emulator answers its
  own Mac's RTS/CTS and ENQ/ACK at once from the hub's list of nodes (Recommended: works over any
  network; the cable's microsecond timing is not reproduced, and this is written down). (b) Carry the
  real handshake over the network (faithful only when all machines run in lock-step on one PC;
  breaks over a normal network).
- **D3 - which printer first.** (a) ImageWriter (Recommended: our printer chain already plans an
  ImageWriter model and needs no PostScript) - but its LocalTalk card's protocol is not documented on
  disk yet. (b) LaserWriter first.
- **D4 - PostScript to PDF.** (a) Save the PostScript and convert with Ghostscript if installed,
  for now (Recommended as the first step, cheap). (b) Emulate a real LaserWriter running Apple's
  ROM (the real mechanism, needs ROMs and documents we do not have). (c) Write our own PostScript
  interpreter (months).

---

## Sources

Downloaded (in `Documents\RetroCore\Machines\Macintosh\Manuals\` in the media folder):

- Apple Tech Info Library 175, Macintosh 128K/512K data rates (AppleTalk 230.4K) -
  https://savagetaylor.com/TIL/TIL00175.pdf (`AppleTIL00175\TIL00175.pdf`)
- Apple Facts, April 1995 -
  https://vintageapple.org/applefacts/pdf/Apple_Facts_9504_4.95_April_1995.pdf
  (`AppleFacts-1995-04\`)
- Live Wired: Networking Made Simple, 1993 -
  https://vintageapple.org/macbooks/pdf/Live_Wired_Networking_Made_Simple_1993.pdf
  (`LiveWiredNetworking1993\`)
- Inside AppleTalk, 2nd edition (PDF) - https://www.tmetz.net/os/Apple/Inside_AppleTalk.pdf
  (`InsideAppleTalk2\`)
- Network General Sniffer Network and Protocol Reference, 1992 - original link
  https://bitsavers.computerhistory.org/communications/networkGeneral/20026-004_Sniffer_Network_Analyzer_Network_and_Protocol_Reference_199211.pdf
  (did not connect); fetched from the mirror
  http://www.bitsavers.org/communications/networkGeneral/20026-004_Sniffer_Network_Analyzer_Network_and_Protocol_Reference_199211.pdf
  (`SnifferProtocolReference1992\`)
- Zilog Z8030/Z8530 SCC Technical Manual, September 1986 -
  http://www.bitsavers.org/components/zilog/_dataBooks/00-2057-03_Z8030_Z-BUS_SCC_Z8530_SCC_Serial_Communications_Controller_Technical_Manual_Sep1986.pdf
  (`ZilogSccEsccUserManual\Z8530_SCC_Technical_Manual_Sep1986.pdf`). Tried first and not available
  (the server answers with an HTML page): https://www.zilog.com/docs/serial/scc_escc_um.pdf ,
  https://www.zilog.com/docs/serial/um0109.pdf
- Also on bitsavers, not downloaded: SCC_Users_Manual_1992.pdf and
  1995_Zilog_Serial_Communications_Controllers.pdf in http://www.bitsavers.org/components/zilog/_dataBooks/

Read on the web:

- Inside AppleTalk, appendix A, LocalTalk hardware -
  https://obsoletemadness.github.io/Inside-AppleTalk/books/inside-appletalk-second-edition/A-localtalk-hardware-specifications.html
- Inside AppleTalk, appendix B, LLAP access control -
  https://obsoletemadness.github.io/Inside-AppleTalk/books/inside-appletalk-second-edition/B-llap-access-control-algorithms.html
- Inside AppleTalk, chapter 1, LLAP -
  https://obsoletemadness.github.io/Inside-AppleTalk/books/inside-appletalk-second-edition/01-localtalk-link-access-protocol.html

Already on disk:

- Guide to the Macintosh Family Hardware, 2nd edition, 1990, pp.360-363
  (`Manuals\GuideToMacintoshFamilyHardware\`)
- Mac ROM images in `Machines\Macintosh\ROMs\` (driver-name search, section 2)

Related documents in this repository:

- [apple-localtalk-transports.md](apple-localtalk-transports.md) - transports, hub, gateway, real hardware
- [printer-emulation-plan.md](printer-emulation-plan.md) - the printer chain and PDF writer
- [mac-classic-machine-port-briefing.md](mac-classic-machine-port-briefing.md) - notes AppleTalk on SCC B as not modelled

## Additions from Ronny, 2026-11-20 (low priority)

- **Transport:** each emulated Mac sends the frames its SCC builds as byte-stuffed HDLC frames
  (the shared HDLC framing package) over TCP to RetroServer.
- **RetroServer roles:** file server (AppleShare), printer, and a **router** that passes traffic
  between different emulators (not only between RetroCore Macs).
- **Real hardware:** extend hdlcgw so it physically carries the LocalTalk traffic of real Macs.
  The machines to test with are Ronny's own **Quadra 610** and **Power Macintosh 6100/66**.
- Earlier work for this already exists: this document and `apple-localtalk-transports.md`.

## Plan update 2026-11-22 (low priority): RetroServer, RetroIO protocol packages, the gateway, Mac Ethernet

Ronny asked (2026-11-22) for RetroServer to support Mac networking, for the protocol code to live
in RetroIO (used by RetroServer, and by RetroCore if needed), and for the ESP32 HDLC gateway to
carry it. The order stays: protocol research, then a test in the emulator, then building.

### Facts checked against the documents

Page numbers are the page of the PDF file, counted from its first page. The files are in the media
folder under `Documents\RetroCore\Machines\Macintosh\Downloads\<source>\`, each with a SOURCE.txt
(address, date, size, SHA-256).

| Claim | Status | Where |
|---|---|---|
| Apple brought out the EtherTalk Interface Card (later called EtherTalk NB) and EtherTalk 1.0 for the Macintosh II in August 1987 | **Checked** | TIL 5510 (`AppleTIL05510`), PDF page 1 |
| EtherTalk 2.0 (June 1989) is AppleTalk Phase 2 and sends 802.3 frames; EtherTalk 1.0 sent Ethernet frames, and the two do not see each other without a router running both | **Checked** (new fact, matters for the protocol code) | TIL 5510, PDF page 2 |
| On the IIci: EtherTalk card revision K or L (L when the IIci's built-in video is used), EtherTalk 2.0.1 or 2.0.2 software | **Checked** | TIL 5510, PDF page 4 |
| MacTCP needs System 6.0.3 or later on the Plus, SE and II (System 3.4 on the 512K enhanced) | **Checked** | MacTCP Administrator's Guide, January 1989 (`MacTCP-AdminGuide-1989-01`), PDF page 16 |
| MacTCP runs over LocalTalk (through a DDP-IP gateway) and over Ethernet with an Ethernet card | **Checked** | same guide, PDF pages 16, 21-22 |
| MacTCP 2.0 needs System 6.0.5 or later | **Not checked**: the January 1989 guide is for the first version and does not name 2.0 | - |
| System 7.5 includes MacTCP | **Checked**: "The MacTCP control panel is integrated into System 7.5 and later" | TIL 20525 (`AppleTIL20525`), PDF page 2 |
| System 7.5.3 brings Open Transport 1.1 | **Not checked**: TIL 20525 only says System 7.1 and 7.5 can use either classic AppleTalk with MacTCP or Open Transport, and PCI Power Macs only Open Transport | TIL 20525, PDF page 2 |
| Asante EN/SC (SCSI to Ethernet) needs System 6.0.7 or later and supports the Plus, Classic, Classic II, LC, SE, SE/30, II, IIx, IIcx, IIsi, IIci, IIvx and the PowerBooks | **Checked** | Asante EN/SC documentation 1993 (`Asante-EN-SC-1993`), PDF pages 11, 15, 51, 91 |
| The EN/SC works with EtherTalk Phase 2 and MacTCP; Asante's SNMP agent ships MacTCP 1.1.1 | **Checked** | same, PDF pages 12, 51, 82 |
| Mac 128K/512K LocalTalk: SDLC framing, FM0, RS-422, 230.4 kbit/s, Z8530 SCC, LLAP | **Not re-checked today**; already cited from TIL 175 and Inside AppleTalk appendix A (see Sources above) | - |
| First built-in Ethernet on Quadra 700/900 (October 1991, AAUI); Centris 610/650 optional; Power Mac 7200/7500 AAUI + RJ45 (1995) | **Not checked**: none of the four documents covers these | - |
| SE/30 internal Ethernet card | **Not checked** in a document (the Asante list only names the SE/30 as a host for the SCSI adapter) | - |
| A Mac Plus + System 6.0.7 + EN/SC + MacTCP gives TCP/IP over SCSI Ethernet | **Partly checked**: each part is in the Asante and MacTCP documents above; no document shows that whole set-up | - |

### New pieces in the plan

1. **RetroServer is the LocalTalk/AppleTalk server** (its own service, never the XMSG hub):
   AppleShare file server (ASP, AFP), print server (PAP into the printer chain), and router
   between emulators and the real-hardware gateway. Sections 1.4, 3 and 4 still hold.
2. **Protocol code in RetroIO packages**, so RetroServer and RetroCore use the same code:
   LLAP, DDP, NBP, ATP, ZIP, ASP/AFP, PAP, and for Ethernet EtherTalk (Phase 1 Ethernet frames and
   Phase 2 802.3 frames, see TIL 5510) with AARP (AppleTalk address to Ethernet address). The
   flags, bit stuffing and checksum stay in the one shared HDLC framing package. Each protocol
   gets its tests from Inside AppleTalk and from captures of a real or emulated Mac.
3. **The ESP32 HDLC gateway (hdlcgw).** What it does today, read in its firmware and library
   (the hdlcgw repository: `src/HDLCGW/README.md`, `src/external/libxmsg/src/libhdlc/hdlc.h`
   and `esp32s2/spi_*_task.c`):
   - a clocked synchronous line: data plus a separate clock wire each way (two RS-422 drivers),
     plain NRZ bits shifted by the ESP32-S2's SPI unit, least significant bit first;
   - the firmware does the flags, bit stuffing and unstuffing, and abort detection; the CRC is
     CRC-16 as used by SDLC (the same checksum LocalTalk uses), but the PC adds it on sending and
     the gateway only passes frames with a good checksum back;
   - frames go to the PC byte-stuffed (RFC 1662: 0x7E flags, 0x7D escapes) over USB or TCP
     port 1362;
   - transmit clock 9600 to 983000 bit/s (230400 is inside that); the receiver takes the far
     end's clock.

   What LocalTalk needs that the gateway does not have: **FM0 coding** (the clock is in the data,
   one wire pair, no clock wire, so the receiver must recover the clock itself), **a shared bus**
   (the line driver must be switched off when not sending; LocalTalk is many nodes on one cable,
   not point to point), and **the LLAP handshake timing** (RTS, CTS and the data frame follow each
   other within microseconds, section 1.3), which a PC behind USB or WiFi cannot answer in time,
   so the gateway would have to answer RTS/CTS itself from a list of the nodes it speaks for.
   It may still turn out that "whole frames as bytes, as today" is the right interface to the PC,
   with FM0 and the handshake added in the gateway.

   **How to find out, in the emulator first:** build the SCC's SDLC mode (section 5, steps 1-3),
   boot the Plus with AppleTalk on, and record what the Mac's own driver does: every register
   write, every RTS change, every frame out, and the time between them in emulated time. That
   tells which parts are whole frames (that the gateway can carry as today) and which parts are
   line timing the gateway must make itself. Only after that, change the gateway firmware.
4. **Mac Ethernet**, onto the shared network layer of
   [host-networking-design.md](host-networking-design.md) (pcap with ND-Loopback as the default
   adapter, or the built-in NAT):
   - a NuBus Ethernet card for the IIci (and later the Mac II). Apple's EtherTalk NB card is the
     card TIL 5510 lists for both; its chip, its declaration ROM and its `.ENET` driver have to be
     found in the research step before choosing. Today the IIci has every NuBus slot empty
     (`MacIIciMachine.cs`);
   - a SCSI-to-Ethernet adapter in the style of the Asante EN/SC for the Plus (machine id
     `macclassic`), SE and Classic, on the existing NCR 5380 SCSI bus, System 6.0.7 or later. The
     SCSI commands the adapter answers and its driver have to be found in the research step;
   - test guests: MacTCP (TCP/IP, for example ping and a telnet client) and EtherTalk (the Chooser
     sees an AppleShare server on RetroServer over Ethernet).
   This replaces option E in section 4 ("note only").

### Added sources

- Apple Tech Info Library 5510, EtherTalk: History and User's Guide (3/95) -
  https://savagetaylor.com/TIL/TIL05510.pdf (`Downloads\AppleTIL05510\`)
- MacTCP Administrator's Guide, January 1989 -
  https://ftpmirror.your.org/pub/misc/bitsavers/pdf/apple/mac/developer/MacTCP_Administrators_Guide_198901.pdf
  (`Downloads\MacTCP-AdminGuide-1989-01\`)
- Apple Tech Info Library 20525, MacTCP Control Panel: How and Where to Obtain It (10/96) -
  https://savagetaylor.com/TIL/TIL20525.pdf (`Downloads\AppleTIL20525\`)
- Asante EN/SC and Mini EN/SC SCSI to Ethernet adapter documentation, 1993 -
  https://vintageapple.org/macbooks/pdf/Asante_EN-SC_%26_Mini_EN-SC_SCSI_to_Ethernat_Adapter_documentation_1993.pdf
  (`Downloads\Asante-EN-SC-1993\`)
