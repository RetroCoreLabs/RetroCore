# Network for the Sun machines

The steps are in the help of the machines. The same text is in the program: the ? button, or
`machine.help sun4m-lx network` in the console.

- [Network](Help/Sun/network.md): direct to this computer, NAT, the real network, and what to do when it does not work
- [Keep the address after a restart, and names from the internet](Help/Sparcstation/network.md), for SunOS 4.1.4
- [sun-network-linux.sh](../../docs/machines/sun/scripts/sun-network-linux.sh): makes the network card on Linux

## The machines

| Machine | `--machine` | In SunOS | Chip | Ethernet address | Tried with SunOS |
|---|---|---|---|---|---|
| Sun-2 (Multibus: Sun-2/120, Sun-2/170) | `sun2` | `ec0` | 3Com 3C400 | 08:00:20:de:ad:01 | not tested with SunOS; the boot PROM loads a program |
| Sun-2/50 | `sun2-50` | `ie0` | Intel 82586 | - | no card in RetroCore; does not start |
| Sun-3 | `sun3` | `le0` | AMD Am7990 | 08:00:20:01:02:03 | not tested with SunOS 4.1.4; the boot PROM loads a program |
| SPARCstation 1 | `sun4c-ss1` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation 1+ | `sun4c-ss1p` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation IPC | `sun4c-ipc` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation IPX | `sun4c-ipx` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation 2 | `sun4c` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | 4.1.4, way 1 |
| SPARCstation LX | `sun4m-lx` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | 4.1.4, ways 1 and 2 |
| SPARCclassic | `sun4m-classic` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation 4, 5 | `sun4m-ss4`, `sun4m-ss5` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |
| SPARCstation 10, 20 | `sun4m-ss10`, `sun4m-ss20` | `le0` | AMD Am7990 | 08:00:20:de:ad:01 | not tested |

The Ethernet address comes from the ID PROM of the machine; from the SPARCstation 1 on it lies in the battery
memory, which is kept with the setup. **New machines of one family all have the same address**, so two of them on
the same network disturb each other.

Which real Sun-2 and Sun-3 had which chip, from Sun's own manual pages (SunOS 3.0 and 4.0, section 4S):

| Page | Says |
|---|---|
| `ec(4S)` | 3Com on the Multibus of a Sun-2, at 0xE0000, interrupt level 3 |
| `ie(4S)` | Intel 82586 on the main board of the Sun-2/50 and 2/160, on a Multibus card in the Sun-2/120 and 2/170, and on the main board of a Sun-3 (the page of SunOS 3.0 names the Sun-3/75M) |
| `le(4S)` | AMD Am7990 on the Sun-3/50 and Sun-3/60 |

RetroCore puts the Am7990 in every Sun-3 model. Which card a Sun-2/120 or 2/170 was sold with: unknown; SunOS
knows both.

## The boot PROM of the Sun-2

PROM 1.0F starts with RARP and TFTP, revision R with Sun's older ND protocol. An ND server: not tested.

## What was tried

SunOS 4.1.4, on Linux.

- **SPARCstation LX, direct:** ping both ways, telnet, finger, a small answer on port 80, ftp from this computer with
  2,000,000 bytes both ways in active and passive mode, ftp typed in the Sun with get and put, the address and the
  default route after a restart, the internet through `--out` by the same commands typed by hand.
- **SPARCstation LX, NAT:** telnet and ftp from this computer, names from the internet, the address after a restart;
  ftp typed in the Sun (`ls`, `dir`, get and put of 777,777 bytes). The server of that test was on port 2100, not 21.
- **SPARCstation 2, direct:** ping both ways, telnet, finger.
- **Sun-2/120 and Sun-3/60, boot PROM only:** with a test server on the link `udp`, PROM 1.0F of the Sun-2 (`ec0`) and
  3.0.1 of the Sun-3 (`le0`) get their address (RARP), load 60,000 bytes (TFTP) and start them. **Not tested with
  SunOS**: there was no installed disk.
- **The real network:** not with SunOS 4.1.4. A Sun-3/60 with SunOS 4.1.1 was used that way on Windows, see
  [the general guide](../../docs/Ethernet_Networking_Guide.md).
