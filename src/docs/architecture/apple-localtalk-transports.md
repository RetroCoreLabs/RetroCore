# LocalTalk transports - how frames leave an emulated Mac

Written 2026-11-18. Research only: nothing here is built. The main design (what the emulated Mac
does inside) is in [apple-localtalk-networking-design.md](apple-localtalk-networking-design.md),
written by another session. This document is about the CABLE: how LocalTalk frames get from an
emulated Mac to another emulated Mac, to real Apple hardware, and to our emulated printers.

Marks used: **(verified)** = read in source code or a downloaded document in this session;
**(not verified)** = from memory or a summary, not checked.

## 1. The words used here

| Word | What it means |
|---|---|
| LocalTalk | Apple's cable network for Macs and printers, 1985 on. Every Mac has it built into the printer port. |
| LLAP | "LocalTalk Link Access Protocol" - the frame format on the LocalTalk cable: 1 byte destination node, 1 byte source node, 1 byte type, then data, then a 2-byte check sum (CRC). Data up to 600 bytes. |
| Node ID | A number 1-254 each machine picks for itself on the cable. 255 = "everybody" (broadcast). 0 is not used. |
| Control frames | Short LLAP frames with no data: ENQ (0x81, "is anyone using this node number?"), ACK (0x82, "yes I am"), RTS (0x84, "may I send to you?"), CTS (0x85, "yes, go"). Type numbers from the TashTalk source and docs (verified); meanings from Inside AppleTalk (not verified this session). |
| SDLC / HDLC | The bit-level frame wrapping: flag byte 0x7E between frames, and a 0 bit inserted after five 1 bits in the data ("bit stuffing") so data never looks like a flag. |
| FM0 | The way bits are put on the wire on LocalTalk: the line changes level at the start of every bit, and changes once more in the middle for a 0. The receiver recovers the clock from these changes, so there is NO separate clock wire. |
| SCC | The Zilog 8530 serial chip in every Mac. In SDLC mode it does the flags, bit stuffing, CRC and FM0 itself. |
| RS-422 | A wire standard: each signal travels on a pair of wires as the difference between them. LocalTalk uses it at 230.4 kbit/s. |
| Carrier sense | "Listen before you talk": a node waits until the cable has been quiet before it sends. |
| LToUDP | "LocalTalk over UDP": a convention used by several emulators and adapters to carry LLAP frames as network packets. Details in 3.1. |
| TashTalk | A tiny open-source adapter: one PIC microcontroller that speaks LocalTalk on one side and a fast serial line on the other. Details in 3.2. |
| EtherTalk | AppleTalk carried on Ethernet instead of LocalTalk. |
| Hub | A program every member connects to; each frame one member sends is copied to all the others - a cable in software. |

## 2. The one thing that blocks everything: our SCC has no SDLC mode

Read in `src\Chips\RetroCore.Chips.Zilog\src\SCC\Z8530\Channel.cs` (266 lines,
verified): the channel holds the SDLC write registers (WR10-WR14), but the receive path is
character-at-a-time asynchronous, and the comment on RR0 says "hunt mode (async: always reads 1)".
I found no flag detection, no CRC, no frame end, no FM0. So today an emulated Mac CANNOT send a
LocalTalk frame. Every transport below needs the SCC to run SDLC mode first, at the level the
real chip does (end-of-frame status in RR1, CRC, Tx underrun / end-of-message). That work belongs
to the main design document. The transports here only decide what goes on the "cable" once the
SCC produces frames.

Two choices exist for where to cut:

- **Cut at the frame** (bytes between flags, plus "frame ended good/bad/aborted"). The SCC model
  does the flag, stuffing and CRC logic internally in its own model of the chip, and hands out
  whole frames. Simple, fast, and what every existing transport carries.
- **Cut at the bit stream** (the stuffed bits, or even FM0 half-bits). Closest to the wire, but
  every transport and every peer must then do bit work at 230,400 bits per second.

Recommendation further down: cut at the frame, but keep bit-level code available for the
hardware path (section 6).

## 3. How LocalTalk is carried today (outside RetroCore)

### 3.1 LToUDP - the de-facto standard between emulators

- UDP multicast group **239.192.76.84**, port **1954** (verified in tashtalkd's `ltoudp.py`; the
  last two numbers spell "LT"). Multicast TTL 1, so it stays on the local network.
- Each datagram: **4-byte sender ID, then the LLAP frame without its 2 CRC bytes**
  (verified: tashtalkd sends `sender_id + frame[:-2]`). The sender ID in tashtalkd is its process
  number, big-endian. A receiver drops a datagram carrying its own sender ID (its own echo).
- tashtalkd does NOT forward RTS/CTS frames to UDP, and does not forward an ENQ that its adapter
  already answered (verified). So on LToUDP the RTS/CTS handshake is NOT carried: it is answered
  locally on each side. Only ENQ/ACK (node number claim) and data frames travel.
- Who speaks it: Mini vMac 37 and later (from the MultiTalk README summary, not verified), the
  Snow emulator (verified on its documentation page: port B, "Enable LocalTalk (UDP)"),
  tashtalkd, MultiTalk, TashRouter.
- Licence: it is a convention, not a library. Nothing to license.
- **Can a RetroCore Mac join?** Yes, once the SCC makes frames: send each finished frame as one
  datagram, receive datagrams and play them into the SCC receiver. That one feature gives us
  instant talk with Mini vMac, Snow, and - through a TashTalk - real Macs and printers.
- Weak points: UDP multicast does not cross the internet or most VPNs; a Windows firewall prompt;
  no join/leave, no login; frames can be lost (AppleTalk's upper layers retry, so this is
  tolerable).

### 3.2 TashTalk - the adapter for real hardware

All verified in the downloaded docs (Downloads, section 10):

- One Microchip **PIC12F1840** (8 pins) plus one RS-422/485 transceiver whose receiver output
  floats high when nobody drives the bus (they list SN65HVD08, SN65HVD11/12, ISL83076E, GM3085E).
- Host side: a UART at **1 Mbit/s** with **CTS flow control** (128-byte buffer, CTS drops at half
  full). A normal USB serial chip that does 1 Mbit/s and hardware flow control works; ready-made
  boards exist (TashTalk USB, Raspberry Pi hats).
- Host to adapter: `0x01` + frame (host supplies the CRC; the adapter sends RTS, waits for CTS,
  retries up to 32 times); `0x02` + 32-byte bitmap of node IDs the adapter answers ENQ and RTS for;
  `0x03` + feature byte (bit 7 adapter computes CRC, bit 6 adapter checks CRC; firmware 2.1+);
  `0x00` = no-op.
- Adapter to host: every frame seen on the cable, with `0x00` as escape: `00 FF` literal 0x00,
  `00 FD` frame done, `00 FE` framing error, `00 FA` aborted, `00 FC` CRC wrong.
- It sends three flag bytes before each frame "in imitation of the Macintosh"; the Apple IIgs needs
  that.
- **Licence: GPL-3.0** (from the repository page). We would only TALK to it over a serial port,
  so the licence does not reach our code. We must not copy its source into RetroCore.
- **Can a RetroCore Mac join?** Yes - either via LToUDP + tashtalkd on a PC/Raspberry Pi, or with
  a RetroCore "TashTalk transport" that opens the COM port itself and speaks the protocol above.
  The second needs no Python and no multicast.

### 3.3 Apple's own boxes (not verified, from memory - no documents read this session)

- LocalTalk PC card (for IBM PCs) and Apple's LocalTalk-to-Ethernet bridges/routers (also Asante,
  Dayna, Shiva FastPath). All need the real box and are only useful if Ronny already has one.
  Nothing for us to build against; listed so the option is not forgotten.

### 3.4 EtherTalk, netatalk, routers

- **EtherTalk** puts AppleTalk on Ethernet (802.3 with SNAP headers; not verified this session).
  A Mac with Ethernet (IIci with a card, or Open Transport Macs) can use it instead of LocalTalk.
- **netatalk** (Linux AppleTalk file and print server). Version 2.x has AppleTalk/DDP; version 4
  brought AppleTalk back (not verified). It speaks EtherTalk, not LocalTalk, so a LocalTalk Mac
  reaches it only through a router.
- **TashRouter** (Tashtari, Python) and **MultiTalk** (sfiera, Go) route between LToUDP/TashTalk
  and EtherTalk (from the TashTalk README, verified that the projects exist and what they claim).
- **Can a RetroCore Mac join?** Through LToUDP + TashRouter/MultiTalk, yes - with no extra code on
  our side. This is the cheap way to reach netatalk for file sharing and printing.

## 4. Can Ronny's HDLC gateway hardware drive a LocalTalk cable?

What the hardware is (verified in the HDLCGW repository's `README.md`, `kicad\README.md`, and
`src\external\libxmsg\src\libhdlc\esp32s2\spi_rx_task.c`):

- **HDLCGW board:** WEMOS/LOLIN S2 Mini (ESP32-S2) + two **MAX3490E** RS-422 transceivers, one for
  DATA, one for CLOCK. The receiver uses the ESP32-S2's SPI port in slave mode, clocked by the far
  end's clock wire (GPIO 12). Line rate in use 307,200 bit/s.
- **RC422Dev:** Raspberry Pi Pico (RP2040); the HDLC cable notes refer to its `sdlc.pio` program
  that takes a data pin and a clock pin. (I could not find the RC422Dev source on this disk; the
  shape is from `HDLC-Cable-Measurements.md`, not from the code.)

How that compares with LocalTalk:

| Need of LocalTalk | HDLCGW (ESP32-S2) | RC422Dev (Pico) |
|---|---|---|
| No clock wire, clock recovered from FM0 | No: its receiver needs the clock wire | Not in today's PIO program; the RP2040's PIO can do it (not verified, no code exists) |
| FM0 coding | No | Possible in PIO (not verified) |
| 230,400 bit/s | Bit rate fine | Bit rate fine |
| Half-duplex shared bus: driver switched off when not sending | MAX3490E is full duplex, driver always on | Depends on its board (not verified) |
| Transceiver input must float high when idle | MAX3490E: not checked | not checked |

So:

- **HDLCGW as it is cannot drive LocalTalk.** Its receive side depends on a clock wire LocalTalk
  does not have. Changing that means oversampling the data line and decoding FM0 in software
  on the ESP32-S2 - possible on paper, not tried, and the ESP32-S2 is already busy with WiFi.
- **The Pico is the realistic DIY path:** a PIO program for FM0 receive (edge timing) and FM0
  send, plus a half-duplex transceiver (e.g. one of the TashTalk list) with its driver-enable on a
  GPIO. The rest (flags, stuffing, CRC) libhdlc already has. Not verified; it would be new
  firmware for the RC422Dev session to own.
- **The safe path: buy or build a TashTalk** (about 2 euro of parts, or a ready USB board). It is
  proven against real Macs, IIgs and LaserWriters, and its protocol is fully documented above.
- **Cable side:** a real LocalTalk network is either Apple's LocalTalk boxes (transformer
  coupled, mini-DIN-3) or PhoneNET-style boxes on phone wire. A TashTalk board plugs into such a
  box or straight into the Mac's mini-DIN-8 printer port with a direct cable (from the TashTalk
  project pages; wiring not verified).
- An FPGA is not needed for 230.4 kbit/s.

## 5. A TCP framing for our own LocalTalk network

### 5.1 Frame-level vs bit-stream

| | Frame-level (recommended) | Bit-stuffed byte stream |
|---|---|---|
| What goes on TCP | 2-byte length + LLAP frame (+ status) | the HDLC bit stream, flags and stuffing included, packed in bytes |
| Who decodes | nobody; every end already has frames | every end runs an HDLC bit decoder |
| hdlcgw / RC422Dev reuse | the gateway already turns its line into whole frames (pane A forwards "frames ... unchanged" - hdlcgw skill), so frame-level suits it too | only useful if a gateway were a dumb bit pipe, which ours are not |
| Matches existing tools | a TCP hub like RetroServer already runs (separate from the XMSG hub), and LToUDP | nothing uses it |
| Timing | lost anyway over TCP | lost anyway over TCP - carrying bits does not bring back timing |

Bit-stream framing gains nothing: TCP destroys the timing that would make bits meaningful,
and both of Ronny's gateways already deal in whole frames. **Use frames.**

### 5.2 The timing problem, and how to handle it

On a real cable a sender transmits RTS, and the receiver must answer CTS within a few hundred
microseconds (inter-frame gap about 200 us, inter-dialog gap about 400 us - figures from Inside
AppleTalk, not verified this session). Over TCP a round trip is far longer. Therefore:

- **Answer RTS/CTS locally, never across the network** - exactly what TashTalk and tashtalkd do.
  The transport at each emulated Mac sees a data frame leave the SCC and puts it on the network;
  when the emulated Mac sends an RTS to node N, the transport itself replies CTS on behalf of N
  if N is known to be on the network. Real hardware behind a TashTalk gets the same service from
  the TashTalk (its `0x02` node bitmap).
- **Do NOT forward RTS/CTS** frames on the network (same rule as tashtalkd).
- **ENQ/ACK (node number claims) DO travel**, so two Macs never pick the same number. A hub may
  additionally answer ENQ for numbers it knows are taken (section 7.3).
- **Carrier sense / collisions:** on TCP there are none. The transport reports the line as idle
  to the emulated SCC whenever it is not playing a received frame in, so the guest's "wait for
  quiet" always succeeds quickly. Frames that arrive while one is being played in are queued.
- **Pace received frames at the real bit rate** into the emulated SCC (one byte about 35 us at
  230.4 kbit/s), so guest drivers see the same interrupt rhythm as on hardware.

Whether the Mac's driver needs any of this faked inside the emulated machine (for example the
missing-clock / carrier lines on the SCC) is a question for the main design document.

## 6. Options, costs, recommendation

| # | Option | What we get | Cost |
|---|---|---|---|
| A | SCC SDLC mode (in the main design) | prerequisite for everything | the big piece; real chip behaviour |
| B | LToUDP transport | talk to Mini vMac, Snow, tashtalkd, TashRouter/MultiTalk -> real Macs, netatalk | small (a few hundred lines); LAN only |
| C | TCP hub (RetroServer, section 7) | many RetroCore Macs anywhere, with login, capture, printer and file server nodes | medium; its own LocalTalk hub, separate from the XMSG hub |
| D | TashTalk transport (COM port) | real Mac / LaserWriter / ImageWriter LQ directly, no Python, no multicast | small; needs the adapter (buy or build, few euro) |
| E | Pico FM0 firmware (RC422Dev) | our own adapter on hardware Ronny has | firmware work in another repo, not proven |
| F | HDLCGW ESP32 FM0 | - | not recommended: no clock wire; full-duplex driver |

**Recommendation:** A first, then B (fastest proof: two emulators talk; also our Mac vs Mini vMac),
then D with a bought/built TashTalk for real hardware, then C. E only if Ronny wants his own
adapter; F not at all.

## 7. RetroServer as the shared LocalTalk cable (LOW PRIORITY)

### 7.1 What RetroServer is (verified, read only)

The RetroServer repository: a file server service (TNFS, Econet/AUN) with a REST/SignalR admin API
and the RetroAdmin desktop app; protocol code lives in RetroIO packages. Its plan
(`src\docs\PLAN-XMSG-X25.md`) adds an XMSG node and an Ethernet **hub**: package
`RetroIO.Protocols.Xmsg.Hub` (`HubServer.cs`), configured by `xmsghub-config.json`, admin page
"XMSG Hub". The hub wire format (from `HubServer.cs` comments, verified): a 5-byte hello
`'R' 'E' 'T' 'H'` + version byte (1 = machine, 2 = hub, 3 = machine with login, 4 = hub with
login), then each frame as a **big-endian 2-byte length + frame**. Hub-to-hub links add an origin
ID and a TTL against loops. It records frames (a ring and a pcap writer). Login and TLS are
planned for non-local connections.

### 7.2 How a LocalTalk hub fits

- **A separate LocalTalk hub, NOT the XMSG hub (Ronny, 2026-11-18).** The XMSG hub carries ND
  XMSG/Ethernet traffic and must never be mixed up with Apple LocalTalk. The LocalTalk hub is its
  own service in RetroServer: its own class, its own TCP port, its own settings and its own admin
  page, and it carries only LocalTalk frames. The XMSG hub above is described only because it is an
  existing example of a TCP hub in RetroServer; generic TCP connection code may be shared through a
  common base, but no XMSG code path, config file or port is used for LocalTalk. Proposed wire
  format: hello `'R' 'L' 'T' 'K'` + version, then 2-byte length +
  one record. Proposed record: 1 status byte (0 = good frame, later room for "aborted"), then the
  LLAP frame **without CRC** (same as LToUDP; each end computes the CRC for its own wire).
  Not built; this is a proposal.
- **Joining and leaving:** connect + hello = joined; socket closed = left. The hub tells nobody;
  AppleTalk finds out on its own.
- **Node IDs and collisions:** the Macs choose their own numbers by sending ENQ, as on a real
  cable; the hub forwards ENQ and ACK to everyone. The hub also learns, per connection, which
  source numbers it has seen, and may answer an ENQ for a taken number at once (helps when a
  member is slow). Two members that both claim a number are shown in the admin page.
- **RTS/CTS** are answered at each member (5.2), never sent to the hub.
- **Replaces or complements:** it complements LToUDP (B): the hub can have an optional LToUDP
  bridge port so Mini vMac / Snow / tashtalkd on the same LAN join the same segment. It replaces
  point-to-point "Mac-to-Mac TCP" entirely - one design for 2 or 20 machines.
- **Real hardware on the hub:** a TashTalk on a PC running a RetroCore/RetroServer TashTalk
  member (option D as a hub client), or later the Pico (E) as a hub member over USB or WiFi.
  HDLCGW/RC422Dev already forward frames to TCP, so a LocalTalk firmware on the Pico would join
  the hub with the same hello.
- **Capture:** the existing pcap writer can store LLAP (Wireshark has a link type for LocalTalk;
  number not verified).

### 7.3 Printer and file server nodes on the hub

- **Printer node:** RetroServer joins as a node (claims a number with ENQ), answers NBP lookups
  as type "LaserWriter" (and/or "ImageWriter"), accepts PAP (the printer access protocol over
  ATP) and receives the PostScript job; RetroCore's printer plan already has its own PDF writer
  (memory: printer emulation plan) - a LaserWriter needs a PostScript interpreter to make a PDF,
  which is a big separate item (not decided). An ImageWriter over LocalTalk is the ImageWriter
  LQ / ImageWriter II with LocalTalk card - its byte stream would go into the ImageWriter model.
- **File server node:** an AppleShare (AFP over ASP/ATP) server on RetroServer's storage, like
  its TNFS/Econet shares. Large: AFP 2.x is a big protocol. netatalk via TashRouter is the
  shortcut that needs no code (option B).
- All of this needs DDP, NBP, ATP, PAP, ASP in C#. Natural home: RetroIO protocol packages,
  hosted by RetroServer.

### 7.4 Step plan for the hub (LOW PRIORITY - after steps 1-4 of section 8)

1. Spec the hello and record format in RetroIO; unit tests: encode/decode, wrong hello refused.
2. LocalTalk segment in the hub: copy to all but the sender; tests with three in-memory members.
3. ENQ learning and duplicate-number warning; tests: claim, collide, release on disconnect.
4. RetroCore Mac transport "hub client"; test: two emulated Macs boot, Chooser on one sees the
   other's name (needs AppleTalk active on both; an end-to-end, long test, `[Explicit]`).
5. Optional LToUDP bridge port; test with recorded datagrams.
6. Printer node: DDP+NBP+ATP+PAP; test: a Mac prints a page, the job bytes arrive. PDF output
   depends on the PostScript decision.
7. File server node: AFP; plan separately.

## 8. Step plan with tests (main track)

1. **SCC SDLC mode** (main design doc). Tests from the Z8530 manual: flag hunt, CRC, end-of-frame
   bits, underrun/EOM, abort; a loopback test of one frame.
2. **Frame cut + transport interface** in the Mac machine package: one interface "send frame /
   frame received / line idle". Test: SCC -> transport -> SCC loopback, byte exact.
3. **Local RTS/CTS + ENQ policy** (5.2). Tests: RTS to a known node gets CTS without network;
   RTS/CTS never reach the transport; ENQ does.
4. **LToUDP transport.** Tests: datagram format (4-byte sender ID + frame, no CRC), own echo
   dropped, too short dropped. Live check: our Mac sees a Mini vMac or Snow in the Chooser.
   Settings as an .ini line + help line (RetroCore rule).
5. **TashTalk transport** (COM port, 1 Mbit/s, CTS). Tests: escape decoding (`00 FF/FD/FE/FA/FC`),
   frame length rule for `0x01`, node bitmap `0x02`. Live check with a real Mac or LaserWriter.
6. Hub (section 7.4, low priority).

## 9. Open points (not verified)

- RC422Dev source was not found on this disk; its board's transceiver type is unknown.
- LLAP timing numbers and control-frame meanings are from memory of Inside AppleTalk; the
  document was not read this session.
- Whether Mini vMac 37 speaks plain LToUDP as above was not checked against its source.
- Whether the MAX3490E receiver floats high when the bus is idle was not checked.

## 10. Downloads

- `<media root>\Machines\Macintosh\Manuals\TashTalk-docs\`
  README.md, protocol.md, transceivers.md, pinout.md, other_info.md (TashTalk repository docs, GPL-3.0 project)
- `<media root>\Machines\Macintosh\Manuals\tashtalkd-ltoudp\ltoudp.py`
  (the LToUDP bridge source; read as a spec only, never run)

## Sources

- TashTalk repository: https://github.com/lampmerchant/tashtalk
- TashTalk protocol: https://github.com/lampmerchant/tashtalk/blob/main/documentation/protocol.md
- TashTalk transceivers: https://github.com/lampmerchant/tashtalk/blob/main/documentation/transceivers.md
- tashtalkd LToUDP source: https://github.com/lampmerchant/tashtalk/blob/main/tashtalkd/daemon/protocol/ltoudp.py
- Same file, mirror: https://git.applefritter.com/Macintosh-SW/tashtalk/src/commit/e7cbd5e51972c6983c9e40dc40677ddd1890f223/tashtalkd/daemon/protocol/ltoudp.py
- TashRouter: https://github.com/lampmerchant/tashrouter/
- PicoATP: https://github.com/lampmerchant/picoatp
- MultiTalk: https://github.com/sfiera/multitalk/ and https://pkg.go.dev/github.com/sfiera/multitalk
- MultiTalk UDP package: https://pkg.go.dev/github.com/sfiera/multitalk@v0.2.0/internal/udp
- TailTalk / TashTalk USB: https://github.com/feralfirmware/tailtalk , https://github.com/FeralFirmware/TailTalk/tree/main/TashTalkUSB , https://docs.rs/tashtalk/0.2.0/tashtalk/
- Forum threads: https://68kmla.org/bb/threads/tashtalk-usb.52115/ , https://68kmla.org/bb/index.php?threads/usb2lt-tashtalk-usb-to-localtalk.45282/ , https://68kmla.org/bb/goto/post?id=522653 , https://68kmla.org/bb/goto/post?id=475540
- Snow LToUDP: https://snow-docs.pages.dev/manual/network/ltoudp
- NetBoot / LocalTalkMonitor (LToUDP users): https://git.applefritter.com/Macintosh-SW/NetBoot/src/branch/master/NetBoot.py , https://git.applefritter.com/Macintosh-SW/NetBoot/src/branch/master/LocalTalkMonitor.py
- IP over LocalTalk draft: https://rfc1380.potaroo.net/ietf/all-ids/draft-ranch-ipoverlocaltalk-00.txt
- Apple DDP document: https://developer.apple.com/legacy/library/documentation/Mac/pdf/Networking/DDP.pdf
- Transceivers: https://www.ti.com/product/SN65HVD08 , https://www.ti.com/product/SN65HVD11 , https://www.ti.com/product/SN65HVD12 , https://www.ti.com/product/SN75HVD12
- Local (read only, sibling repositories, named not located): HDLCGW `README.md`, `kicad/README.md`,
  `docs/HDLC-Cable-Measurements.md`; libxmsg `src/libhdlc/esp32s2/spi_rx_task.c`; RetroServer
  `README.md`, `src/docs/PLAN-XMSG-X25.md`; RetroIO `RetroIO.Protocols.Xmsg.Hub/src/HubServer.cs`;
  this repo `src/Chips/RetroCore.Chips.Zilog/src/SCC/Z8530/Channel.cs`.

## Shared HDLC framing (Ronny, 2026-11-18)

The hubs stay separate (LocalTalk hub and XMSG hub never mix), but the **HDLC framing is shared**:
flags (0x7E), bit stuffing and unstuffing, the 16-bit frame check sequence, abort and idle handling
are the same for LocalTalk (SDLC), ND XMSG over HDLC and X.25 LAPB. One framing library does it
for all of them, used by the emulated serial chips (the Z8530 frame mode for the Mac, the Z80 SIO
that already has its own bit-level SDLC code), the gateways and the hubs. LocalTalk adds only what
is its own: FM0 line coding, the LLAP header (destination, source, type) and its access rules.

Already in the RetroIO repository (read 2026-11-18, not yet compared line by line):
 - `RetroIO.Hdlc` (`HdlcEncoder.cs`, `HdlcFramerOptions.cs`);
 - `RetroIO.Link` (`Links/Framing/HdlcFrameCodec.cs`, `Abstractions/HdlcConstants.cs`);
 - `RetroIO.Protocols.Xmsg.Hdlc/HdlcDeframer.cs` and a second `HdlcEncoder.cs` in
   `RetroIO.Protocols.Xmsg.Live`.

So framing code already exists in more than one place. **`RetroIO.Hdlc` is the reference: it is
battle-tested on real hardware and must not change by accident (Ronny, 2026-11-18).** The other
copies move onto `RetroIO.Hdlc`, not the other way round. Anything LocalTalk needs that it lacks is
ADDED beside it without changing its existing behaviour, and any change to it at all needs Ronny's
OK first, with its existing tests unchanged and green, plus a recorded byte-for-byte comparison of
its output before and after. RetroCore's `SioChannel` SDLC code and the new Z8530 frame mode use it
too, rather than a third copy.
