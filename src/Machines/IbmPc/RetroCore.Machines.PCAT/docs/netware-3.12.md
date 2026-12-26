# NetWare 3.12

[Back to the index](README.md)

NetWare 3.12 (1993, Novell) is a file server for the 386 and up. It starts from MS-DOS:
`SERVER.EXE` on the DOS disk loads the server, which then takes over the machine. The server's
own files live on a NetWare volume called SYS, on a NetWare partition. Here the DOS disk is C:
and the SYS volume is on a second disk, D:, so the MS-DOS disk keeps its whole size.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (needs a 386) | |
| 386 | not tested | |
| 486 plain | not tested (the Bochs BIOS starts no OS today, see the index) | |
| 486 CS4031 | green: installs from MS-DOS onto a second 68 MB disk, loads the NE2000 driver with IPX and IP, PING to the test gateway gets every reply, and after a restart the server starts by itself from C: and mounts SYS (1 h 5 min, passed 2026-11-23) | `PcAtOtherOsBootTests.NetWare312_OnAmi486Board_InstallsFromMsDos_PingsTheGateway_AndStartsFromTheHardDisk` |

## Media

From the Internet Archive item `NovellNetWare_312_3_12` (Novell NetWare 3.12 floppy images). The
item page states no licence. The install uses ten of the floppies, renamed here:

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `netware-3.12-install.img` | `Media/Disks/` | 1 474 560 (INSTALL) | `43eae1f1e56b4478b1276b7b2827abe284d49dcebcf9e0f5f768b1b55285ceb0` |
| `netware-3.12-unicode.img` | the same | 1 474 560 (UNICODE) | `e37a5edc0430eb076239c9364a469850fe34a6c89e9c5f1fb0c157b6d66477b5` |
| `netware-3.12-system1.img` | the same | 1 474 560 | `d4a1020aaa6c13ef95190c58fb61144e5631a459c21d00758133667ae2c0e3b3` |
| `netware-3.12-system2.img` | the same | 1 474 560 | `15c68ee3f6d2f81ab97f25cbf8e9a0da7503ebe7f25d4248131b7fb50a67bc05` |
| `netware-3.12-system3.img` | the same | 1 474 560 | `ad07bb04f10d44695fcb70e4625b4cf942fc3225ef7b0ac54d8d910408c24acf` |
| `netware-3.12-system4.img` | the same | 1 474 560 | `64b682c3483363c1685cd6a6ece0a353e6711db537ed2465d3d2bc6b35bb107f` |
| `netware-3.12-system5.img` | the same | 1 474 560 | `e3c3ebea5c210dabf09e347a2d320b35d8cb8493147dd22dbccbaa5d46f70813` |
| `netware-3.12-system6.img` | the same | 1 474 560 | `92c4d3b6fb9a3ba651a4a40580c4122a8020aa6f0848a58c9b8f06b7c36a3b25` |
| `netware-3.12-system7.img` | the same | 1 474 560 | `0c261ab47e3a4f7f640bf5485e76904d47b0042d8778ae8b0e9715f28c33aa13` |
| `netware-3.12-system8.img` | the same | 1 474 560 | `5d851a7db27797b38f6376588143d6d7b13080369a6ea010ecfea25f3fa5db17` |

The same item also has the client and extra disks (DOS and Windows workstation, OS/2
workstation, Macintosh, NetView, Basic MHS, migration); they are copied to `Media/Disks/` with
their names (`netware-3.12-wsdos-1.img` and so on) but no test uses them yet.

The kit is a 10-user licence; the server prints `Novell NetWare v3.12 (10 user)`.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Hard disk D: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|---|
| `pcat486-cs4031` | type 36: 1024 cylinders, 8 heads, 17 sectors (68 MB), the MS-DOS 6.22 disk with the server's start-up files | not installed: NetWare's own disk driver (`ISADISK`) finds the second drive without the BIOS | 1.44 MB | A:, C: for the installation (the test sets it); either order for the installed disks | |

The other boards were not tried with NetWare 3.12.

## Setups

| Setup | Board | What it holds |
|---|---|---|
| NetWare 3.12 | `pcat486-cs4031` | C: `netware-3.12.img` (MS-DOS 6.22 with the server, type 36), D: `netware-3.12-sys.img` (the SYS volume), standard cards. The server starts by itself. |
| NetWare 3.12 - starts the installer | `pcat486-cs4031` | C: `netware-3.12-install-dos.img` (a copy of the MS-DOS 6.22 disk), D: `netware-3.12-install-sys.img` (blank, 68 MB), the INSTALL disk in A:, standard cards. Type `A:` and `INSTALL` at the DOS prompt, and put in the other disks when asked. |

Both carry BIOS settings saved by the board's setup program for a type 36 disk as C: and a
1.44 MB drive A: (the same settings file as the MS-DOS 6.22 setup). The installer setup uses its
own copy of the DOS disk, so the installation never writes to `msdos-6.22-ami486.img`.

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat486-cs4031
machine.mount hdd <a copy of netware-3.12.img>
machine.mount hdd <a copy of netware-3.12-sys.img> --unit 1
```

MS-DOS starts, and its `AUTOEXEC.BAT` starts the server. The console prompt is `RETRO:`.
`VOLUMES` lists SYS, `CONFIG` shows the network card and both protocols. Type `DOWN` and then
`EXIT` before you stop the machine.

## The installation

What the test types, in order. C: is a copy of the MS-DOS 6.22 test disk; D: is a blank 68 MB
disk.

1. At `C:\>` the INSTALL disk goes in A:; `A:`, `INSTALL`. Enter at the note about frame types,
   Enter for "Install new NetWare v3.12", Enter for "Retain current disk partitions" (the DOS
   partition stays).
2. Server name `RETRO`, Enter for the internal network number it offers, Enter for the DOS
   directory `C:\SERVER.312`.
3. SYSTEM_1, SYSTEM_2 and the UNICODE disk when asked. F10 to accept the locale, Enter for DOS
   file names, Enter (no special set commands), Yes to let `AUTOEXEC.BAT` start `SERVER.EXE`,
   Enter for its path.
4. The server starts. At `RETRO:`: `LOAD ISADISK`, Enter for port 1F0, Enter for interrupt E;
   then `LOAD INSTALL`.
5. Disk Options, Partition Tables, the second drive (`Device # 1 ISA Type 036`); Escape at "No
   partition table exists", Yes to create one; Create NetWare Partition, Escape, Yes. The
   partition takes cylinders 0 to 1022.
6. Volume Options, Insert: the new volume is SYS (Escape, Yes). Open SYS, move to Status (only
   Name, Segments and Status take the cursor, so two Downs), Enter, Enter: Mounted.
7. System Options, Copy System and Public Files: the INSTALL, UNICODE and SYSTEM_1 to SYSTEM_8
   disks in turn. Each disk takes several minutes.
8. Create STARTUP.NCF File, save it; Return To Main Menu; Exit Install.
9. The network: `LOAD NE2000`, Enter for port 300, interrupt 2 (`\b2`), `BIND IPX TO NE2000
   NET=1`; `LOAD NE2000 PORT=300 INT=2 FRAME=ETHERNET_II NAME=NEII`; `LOAD TCPIP`;
   `BIND IP TO NEII ADDR=10.0.2.15 MASK=255.255.255.0`.
10. `LOAD PING`, host name `10.0.2.2`, Enter, then Escape to start: every ping gets its reply.
    Escape, Yes to leave. `VOLUMES`, `CONFIG`.
11. `LOAD INSTALL` again, System Options, Create AUTOEXEC.NCF File: the lines for what is loaded
    now, plus `load TCPIP` and the `bind IP` line added at the end; save; Exit Install.
12. `DOWN`, `EXIT`. The floppy comes out and the machine restarts: DOS starts the server, which
    loads the disk driver, mounts SYS, loads the NE2000 for both frame types and binds IPX and
    IP by itself. `VOLUMES` shows SYS, then `DOWN`.

The test keeps the two disks as `HardDisks/unittest-netware-3.12.img` (C:, SHA-256 of the copy
made on 2026-11-23 `a27771018cf71d0b7f2ee656ed4b3bc446dabea315426adb99826fb57cfee1db`) and
`HardDisks/unittest-netware-3.12-sys.img` (D:,
`e7ec54ba2c6d3859ca8d6cda80767928909629989ed97e00decd8ea4e499ce75`), both 71 303 168 bytes;
`netware-3.12.img` and `netware-3.12-sys.img` are the setup's copies of them.

## Network

| What | Value |
|---|---|
| Card | NE2000 at port 300h, interrupt 2 (the card's defaults) |
| IPX | frame 802.2 (the driver's default), network number 1 |
| IP | frame Ethernet II, board name `NEII`, address 10.0.2.15, mask 255.255.255.0 |
| Test gateway | 10.0.2.2: PING got 8 of 8 replies in the test (2026-11-23) |

## Known problems

The server shows the date 1 January 2026 as `Saturday January 1, 1926`. This is NetWare's own
doing, not the emulator's (checked 2026-11-23):

- The clock chip holds what a real one holds in 2026: year 26 in register 09h (the MC146818
  keeps only two digits) and century 20 in 32h.
- NetWare's `SERVER.EXE` reads seconds, minutes, hours, day, month and year (registers 00h,
  02h, 04h, 07h, 08h, 09h) straight from the chip, keeps the year as 0 to 99, and never reads
  the century byte. It works out the day of the week itself.
- With year 93 in the chip the same disks print `Friday  January 1, 1993`, the right date and
  the right day, `PcAtOtherOsBootTests.NetWare312_InstalledDisks_PrintsTheClockChipsDate_ForAYearInThe1900s`.

So a year below 80 comes out as 19xx, with a day of the week that is wrong for either century.
Novell's year 2000 update for 3.12 (`312Y2KP2.EXE`, "NetWare 3.12 Year 2000 Fixes", January
1998, on Novell's minimum patch list) is not installed on this disk.

## Pictures

The install, from the test:

![The note about frame types](images/netware-3.12/install/01-frame-type-note.png)
![Install menu](images/netware-3.12/install/02-install-menu.png)
![Locale](images/netware-3.12/install/03-locale.png)
![Server console](images/netware-3.12/install/04-server-console.png)
![INSTALL.NLM](images/netware-3.12/install/05-install-nlm.png)
![Disk drives](images/netware-3.12/install/06-disk-drives.png)
![NetWare partition](images/netware-3.12/install/07-netware-partition.png)
![Volume SYS](images/netware-3.12/install/08-volume-sys.png)
![System options](images/netware-3.12/install/09-system-options.png)
![Files copied](images/netware-3.12/install/10-files-copied.png)
![PING](images/netware-3.12/install/11-ping.png)
![VOLUMES](images/netware-3.12/install/12-volumes.png)
![CONFIG](images/netware-3.12/install/13-config.png)
![AUTOEXEC.NCF](images/netware-3.12/install/14-autoexec-ncf.png)
![Started from the hard disk](images/netware-3.12/install/15-started-from-the-hard-disk.png)
