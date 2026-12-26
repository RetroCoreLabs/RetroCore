# IBM SDLC on the S/370 lines, and what RetroIO could do with it

Written 2026-12-04. Analysis only: nothing in RetroIO is changed by this document, and
`RetroIO.Hdlc` stays as it is (it is battle-tested; any change there needs Ronny's OK and a byte
compare). This is a proposal for Ronny to decide on.

## 1. Why this document

The 3705's SDLC lines can now reach a far end as HDLC frames over TCP (`station=hdlc`,
`HdlcFrameStation` in `RetroCore.Devices.S370.CommLines`), in the same byte-stuffed stream that
nd100x `--hdlc` and the HDLC gateway use. Ronny asked whether, after looking at the frames, IBM SDLC
support could go into RetroIO. This document says what the frames look like, how they differ from the
HDLC and LAPB that RetroIO already handles, and what an IBM SDLC piece in RetroIO would be.

## 2. Where the frames come from (and what was not available)

**No frames were captured from a TK5 run, and none can be today.** TK5 has no real NCP: with
`ncp-hle` the 3705's high-level emulation hands PIUs straight to the 3274's SNA half, with no line in
between (README of `RetroCore.Devices.S370.CommLines`, "The link below the 3274"); with `real` mode
and IBM's read-only storage, the 3705 waits for an NCP load that TK5's loader stand-in never sends
(`s370-3705-2703-plan.md`, section 1.2a). So no SDLC bits ever cross a 3705 line in a TK5 run.

The frames below are therefore the ones our own SDLC 3274 sends and takes
(`Ibm3274SdlcStation`, `Ibm3274Sna`), which are written from the IBM manuals, and the PIUs used by
its unit tests (`Ibm3274SnaTests`). They show the formats; they are not a recording of a real IBM
host. A real capture becomes possible once an NCP runs on the 3705, or with an `hdlc` line connected
to real IBM equipment through a synchronous line adapter.

Manuals used: GA27-3093-3 *IBM Synchronous Data Link Control General Information* (frame, flags,
zero insertion, frame check, commands and responses, FRMR), GA23-0061-2 *IBM 3274 Control Unit
Description and Programmer's Guide* chapter 5 (what a 3274 does on SDLC, its XID), GA27-3136-5
*SNA Reference Summary* (transmission header, request header, request codes, XID I-field).

## 3. What an SDLC frame on our 3705 lines looks like

On the line (GA27-3093-3 pages 31-32): flag `01111110`, the frame, the frame check, a flag. Inside the
frame a 0 is inserted after five 1s; seven or more 1s are an abort; NRZI is a line option
(`nrzi=on`). Low-order bit first. The frame check is the ISO 3309 16-bit check, the same as in HDLC
and LAPB, so `RetroIO.Hdlc`'s `HdlcFcs` checks it unchanged.

In the TCP stream of `station=hdlc` the same frame is: `7E`, the frame and its two check bytes with
`7E`/`7D` escaped as `7D` and the byte XOR `20`, `7E`.

| Field | Size | Content on our lines |
|---|---|---|
| Address | 1 byte | always the **secondary** station's address, in commands and in responses (the 3274: `address=C1` by default) |
| Control | 1 byte (modulo 8) | information, supervisory or unnumbered; bit 4 (`10`) is poll in a command, final in a response |
| Information | 0 to n bytes | in an information frame: one PIU (below); in XID: the station's identification; in TEST: anything, echoed |
| Frame check | 2 bytes | ISO 3309, low-order byte first |

### 3.1 Frames our 3274 exchanges (from `Ibm3274SdlcStation`, GA23-0061-2 pages 5-56 to 5-60)

Shown as they sit in the stream between the flags, without the two check bytes:

| Direction | Frame | Meaning |
|---|---|---|
| 3705 to 3274 | `C1 BF` | XID command with poll: who are you? |
| 3274 to 3705 | `C1 BF 02 00 01 7t tt tt` | XID response with final: format 0, PU type 2, block number X'017', terminal identification `ttttt` (20 bits) |
| 3705 to 3274 | `C1 93` | SNRM with poll: set normal response mode |
| 3274 to 3705 | `C1 73` | UA with final |
| 3705 to 3274 | `C1 11` | RR with poll, N(R) 0: anything to send? |
| 3274 to 3705 | `C1 11` | RR with final: nothing |
| 3705 to 3274 | `C1 10 <PIU>` | information frame, N(S) 0, N(R) 0, poll |
| 3274 to 3705 | `C1 31` | RR with final, N(R) 1: the frame arrived |
| 3705 to 3274 | `C1 53` | DISC with poll |
| 3274 to 3705 | `C1 1F` / `C1 97 <3 bytes>` | DM with final / FRMR with final and the rejected control, the counts and the reason bits (GA27-3093-3 page 41, figure 19) |

### 3.2 Inside an information frame: one PIU

A PIU is a transmission header (TH), a request or response header (RH) and a request or response unit
(RU). On a line to a 3274 the TH is FID2 (GA27-3136-5):

| Bytes | Field | Example: ACTPU from the host (`Ibm3274SnaTests`) |
|---|---|---|
| 0 | FID2 (`2x`), mapping field (first `08` / last `04` segment), expedited flow (`01`) | `2D`: FID2, whole message, expedited (session control goes expedited) |
| 1 | reserved | `00` |
| 2 | DAF' (destination: 0 = the PU, 2 and up = LUs) | `00` |
| 3 | OAF' (origin: the SSCP is 0, the PLU of a session 1 in our tests) | `00` |
| 4-5 | sequence number | `00 00` |
| 6-8 | RH: request/response, category (FMD, NC, DFC, SC), chain, response wanted, bracket, change direction | `6B 80 00`: session control request, first and last in chain, definite response |
| 9.. | RU | `11 01 ...`: ACTPU, cold |

So one information frame on the line is, for example:

```
C1 10 | 2D 00 00 00 00 00 | 6B 80 00 | 11 01 ...
addr ctl  TH (FID2)          RH         RU (ACTPU)
```

Large RUs are cut into segments (mapping field) and each segment is one frame; the 3274 takes an
information field of up to 265 bytes (`Ibm3274SdlcStation`, its `MaximumInformation`).

## 4. How SDLC differs from the HDLC and LAPB RetroIO has

The framing is the same. Everything above the framing is different.

| | IBM SDLC (on these lines) | LAPB in RetroIO (`RetroIO.Lapb`) |
|---|---|---|
| Framing, check, abort | flags, zero insertion on the line; ISO 3309 check | the same check; on a byte link escaping instead of zero insertion |
| Who speaks when | **normal response mode**: one primary (the 3705) polls; a secondary sends only when polled, and its last frame carries final | **asynchronous balanced mode**: both ends are equal and send when they like |
| Address | the secondary's address, one byte, in both directions; `FF` is broadcast, `00` no station; a station can also have a **group address** (one command to several stations) | A (`03`) or B (`01`) chosen by direction and command/response (ITU variant), or by frame kind with a node number (ND variant) |
| Several stations on one line | yes (multipoint: the primary polls each address in turn) | no: point to point |
| Mode setting | SNRM (modulo 8), SNRME (modulo 128); DISC; UA, DM | SABM (modulo 8); DISC; UA, DM |
| Identification | XID: the station says what it is (PU type, block number, terminal identification); SNA needs it to activate a switched 3274 | none (ND carries a node number in SABM/UA/DISC/DM) |
| Other unnumbered frames | TEST (echo), UI, SIM/RIM (initialisation), CFGR (configure, loop test), BCN (beacon), RD (request disconnect) | FRMR only |
| Supervisory | RR, RNR, REJ (REJ optional; the 3274 has only RR and RNR) | RR, RNR, REJ |
| Window | 7 (modulo 8) or 127 (modulo 128) | 7 (modulo 8) |
| What the information field is | an SNA PIU (TH + RH + RU) | an X.25 packet, or an XMSG/SINTRAN message |
| Line signals | half duplex is common: the primary turns the line around (request to send, carrier) after the poll | duplex, always on |

What this means for RetroIO: `RetroIO.Hdlc` already reads and writes the frames byte for byte (the
tests of `HdlcFrameStation` prove it against `HdlcEncoder`). `RetroIO.Lapb` cannot be used for SDLC: its
addressing, mode setting and balanced mode are LAPB's, and SDLC's polling, XID and multipoint are not
in it. Bending LAPB to do SDLC would change a battle-tested package for a different protocol.

## 5. Proposal: an IBM SDLC piece in RetroIO

**A new package, `RetroIO.Sdlc`, on top of `RetroIO.Hdlc`, with no change to `RetroIO.Hdlc` or
`RetroIO.Lapb`.** It takes frames (from `HdlcDecoder`, or from a bit-level receiver such as ours) and
gives them meaning; it never frames bytes itself.

Three layers, each usable alone:

1. **Frame decoder** (`SdlcFrame`): address (with broadcast, no-station and group), command or
   response (known from the direction, since the address does not say it), control field for modulo
   8 and 128, every SDLC command and response by name (SNRM, SNRME, DISC, UA, DM, FRMR with its
   reason bits, XID, TEST, UI, SIM, RIM, CFGR, BCN, RD, RR, RNR, REJ), N(S), N(R), poll/final.
   Pure, no state; one frame in, one description out.
2. **SNA decoder** (`SnaPiu`): FID2 and FID4 transmission headers, the RH bits by name, request codes
   by name (ACTPU, ACTLU, BIND, UNBIND, SDT, CLEAR, NOTIFY, ...), segment reassembly, and the XID
   I-field (format 0 and format 3). This layer is about SNA, not about the line, so it could also be
   its own package (`RetroIO.Protocols.Sna`) used by the 3274, the NCP high-level emulation and any
   tool; RetroCore's `Ibm3274Sna` already holds the formats and could move onto it later.
3. **Station logic** (optional, later): a secondary station state machine (normal response mode,
   answer only when polled, the 7-frame window, FRMR conditions of GA27-3093-3 page 40), and perhaps a
   primary that polls. RetroCore's `Ibm3274SdlcStation` is that secondary today, written from the same
   manuals; once it is in RetroIO, RetroCore would use it from there instead of keeping its own.

### What it would let other tools do

- **Read captures**: a dissector for the `station=hdlc` stream, the way `hdlc_tcp.lua` reads the ND
  XMSG stream - each frame named (`XID cmd P`, `I N(S)=0 N(R)=0 P`), each PIU split into TH, RH and RU
  with the request named. Usable in a log, a command line tool or a Wireshark plug-in.
- **Talk to the 3705 from outside**: a program that is an SDLC secondary (a 3274, or a 3705 at the
  other end of a trunk) over TCP, so the emulated 3705 can be tested against something that is not our
  own code.
- **hdlcgw on real IBM lines**: the HDLC gateway boards already put frames from a real synchronous
  line onto TCP. With SDLC decoding on the PC side, the same boards could sit on a real IBM SDLC line
  and show or bridge what a real 3705 or 3274 sends. I have not verified whether the boards can
  receive NRZI or run at IBM line speeds; that needs checking in the HDLCGW repository before anything
  is promised.
- **One SNA layer** for everything that speaks SNA: the 3274 here, the NCP high-level emulation, and a
  future TN3270-to-SNA gateway.

### What it would not do

- It would not change `RetroIO.Hdlc` (framing stays one implementation) or `RetroIO.Lapb`.
- It would not try to make SDLC look like LAPB.
- It would not carry line signals: the TCP stream has none (see the stated departure in the README of
  `RetroCore.Devices.S370.CommLines`, "HDLC frames over TCP").

## 6. Open questions for Ronny

- Whether to start `RetroIO.Sdlc` at all, and whether the SNA decoder is part of it or its own package.
- Whether RetroCore's 3274 should later move onto the RetroIO station logic, or stay as it is.
- Which real hardware, if any, should be the first target for SDLC on a real line.
