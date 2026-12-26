# PC/AT: X.25 / HDLC and better graphics - research and decisions (2026-11-20)

What was looked into for the PC/XT and PC/AT machines, what was found, and what Ronny decided.
Every claim says whether it was **checked** (source code, our media, or a manual read) or is
**not checked** (found in a single web page, or from memory). Nothing here was built.

## Decisions

| Question | Decision |
|---|---|
| PCI on the PC/AT? | **No.** PCI was not normal on 386/486 boards (see below). The PC/AT stays ISA-only. |
| A new graphics card for higher resolutions? | **Not now.** The Cirrus GD5428 (1 MB / 2 MB) stays the only SVGA card. |
| Cirrus 2 MB and the card BIOS | BIOS 1.41 stays the default even with `memory=2M`; pick BIOS 1.21 to use the second megabyte. Documented in the card README and the OS pages. |
| X.25 on the PC machines | **Dropped** for Linux and QNX. OS/2 findings kept below for later. |
| QNX 2 (late-1980s QNX) | **Add** as an OS to install and test on the PC/XT and the PC/AT. |

## PCI on 386 / 486 boards

- 386: no PCI boards known (not checked; nothing found).
- 486: PCI came late. Intel's first PCI chipset, the 420TX "Saturn", came out in late 1992; PCI 486
  boards date from 1993 on. Most 486 boards were ISA, or ISA plus VL-bus. Little documentation of
  the 420TX survives and none of its registers.
  Sources: os2museum.com "Intel 420TX Chipset", dosdays.co.uk "Intel Chipsets".
- Our PC/AT gives every board eight ISA slots (two 8-bit, six 16-bit), the CS4031 board included
  (checked in `RetroCore.Machines.PCAT/src/PcAtMachineBase.cs`).

## Better graphics cards (ISA)

Drivers found in the box on our own install media (checked: Windows 3.11 `SETUP.INF`, Windows 95
`MSDISP.INF`, OS/2 Warp 3 `OS2IMAGE\DISP_*`):

| Card | Windows 3.11 / WfW | Windows 95 | OS/2 Warp 3 | Work to build (estimate) |
|---|---|---|---|---|
| S3 86C928 / 801 / 805 | no own driver | yes, up to 1600x1200 | yes | medium-large (new drawing engine) |
| ATI Mach32 | 8514/A driver, 1024x768x256 (needs the 8514/A side) | yes | yes | large (two chip designs) |
| Tseng ET4000 | no own driver | yes, to 1024x768x256 | yes | small, but no gain over the Cirrus |
| Cirrus GD5434 | no own driver | yes, to 1280x1024 true colour | not checked | small, but the real chip was VL-bus/PCI only |

Other systems: Slackware 3.3 media had no X disk sets (now downloaded, see below); QNX 4.25's CD
lists Photon drivers for Cirrus, S3, Mach32 and VESA in its runtime packages (read from package
lists, files not seen); MINIX 2.0.4 has no graphics.

### Driver and media downloads (2026-11-20)

All under the PC/AT media folder `%USERPROFILE%\OneDrive\Documents\RetroCore\Machines\PCAT\Downloads\`,
each with a `SOURCE.txt` (URL, date, size, SHA-256):

- Slackware 3.3 X sets x1-x26, xap1-xap5, xv1-xv3 (XFree86 3.3.1), `kernel.org-mirror\slackware-3.3-x-xap-xv\`.
- Windows 3.1 drivers: Cirrus 5426/5428 v1.5 (ours is v1.43), S3 801/805/928, Mach32, ET4000 and
  ET4000/W32, SciTech Display Doctor / UniVBE 5.3.
- OS/2 drivers: IBM Cirrus 5426-5434 v0.41 (1996), Cirrus 542x v1.42b, S3, Mach32, ET4000/W32, GRADD 0.97.

### OS/2 on the 2 MB Cirrus card

- With the Cirrus driver from the Warp 3 CD and BIOS 1.21, OS/2 drops to plain VGA on 1 MB and 2 MB
  cards alike. Every card register the driver reads matches the Cirrus manual, and both BIOSes give
  the same VESA answers (checked by trace). Stays red, BUGS.md row.
- With IBM's newer driver v0.41 and BIOS 1.21, OS/2 runs 1024x768 in 65,536 colours on the 2 MB card
  (test `Os2Warp3_TwoMegabyteCard_IbmDriver041_RunsIn1024x768x65536`, see `docs/os2-warp3.md` of the
  PC/AT package). So the card model works; the old driver's own check is what to trace.

## X.25 / HDLC

Goal looked at: a PC guest talking X.25 (LAPB on the wire, X.29 terminal logins, file transfer) to
the ND-100 SINTRAN machines through the HDLC hub (RetroIO.Hdlc, RetroX25).

### What we already have

- A Z8530 SCC chip: `RetroCore.Chips.Zilog/src/SCC/Z8530/`. It has the SDLC
  registers but does **not** send or receive SDLC/HDLC frames yet (comment in `Z8530SCC.cs`).

### Linux (checked in the kernel source)

| Kernel | X.25 / LAPB | HDLC cards |
|---|---|---|
| 2.0.30 (Slackware 3.3) | none: no `net/x25`, no `net/lapb` | `drivers/char/scc.c` (plain Z8530 cards: PA0HZP, BayCom USCC, DRSI, ...) and `pi2.c` / `pt.c` (Z8530 plus DMA), all for AX.25 packet radio; `sdla.c` is Frame Relay only |
| 2.2.26 / 2.4.37 | X.25 and LAPB present (experimental option) | Z8530 drivers (`z85230.c` with `sealevel.c`, `hostess_sv11.c`) run **sync PPP only**; X.25 only on MultiGate/COMX and Sangoma (X.25 in card firmware), and in 2.4 on c101/n2/... |

- `x25_asy.c` (X.25 over an async COM port): 0x7E/0x7D byte framing, **no checksum** - not real HDLC.
- `lapbether.c` (LAPB over Ethernet): Ethernet type 0x6003 plus a 2-byte length - not plain LAPB.
- x25-utils: routing, tracing, and a telnet its own README calls test-only and non-standard. No X.29
  PAD that dials out was found.
- Conclusion: a new Z8530 card gives **no** X.25 under Linux. Possible only with a 2.2/2.4 kernel, a
  hub adapter for one of the two non-standard framings, and a PAD program written by us. Dropped.

### OS/2 (web research; mostly not checked)

- X.25 came only with IBM Communications Manager/2 1.1 / 1.11 (1993-94): switched and permanent
  circuits, an X.25 API, SNA over X.25 (QLLC). Whether it had an X.29 PAD: not checked.
- Cards: IBM Realtime Interface Co-Processor (ARTIC) family - X.25 Interface Co-Processor/2 (Micro
  Channel only; 80186, Z8030 SCC, 512 KB RAM, 16 KB PROM; the X.25 code is loaded from disk; full
  technical reference on ardent-tool.com), and ISA family members (Multiport Model 2, original
  Realtime Interface Co-Processor) whose CM/2 support is not checked. Driver `ICARICIO.SYS`.
- Warp 3 and Warp Connect have no X.25 stack: Warp Connect's only X.25 item (`X25RME.ZIP`, LAN
  Distance) says all PAD functions are done by an external PAD (checked on our CD).
- Missing to do it: CM/2 1.1 or 1.11 base install (only 1.0 found, on WinWorld; IBM's server has the
  1.11 fixes), a dump of the card PROM, and the ISA card's documents.

### QNX (web research; not checked)

- QNX 4 / 6: the only X.25 product found is CorLink X.25 (Corman Technologies, later Gandacar,
  around 2004), on Eicon smart cards (68000 on the card). No download, no firmware found. Nothing
  X.25 on our QNX 4.25 CD (raw search; package lists not opened).
- QNX 2 (about 1986-1991): no X.25 product found at all. One lead not followed: Corman also made the
  Arcnet cards QNX 2 networking needed.
- QNX 2 itself and its manuals are on WinWorld (QNX 2.15C 1989, 2.21 1993), which led to the decision
  to add QNX 2 as an OS.

### Not looked into further

DOS, Windows 3.11 / 95 and NT X.25: from memory only, all through smart cards (Eicon and others)
and vendor software we do not have. A cheaper path that needs no card and no guest X.25 was noted
but not chosen: a terminal program on a COM port into an X.28 PAD provided by RetroX25.
