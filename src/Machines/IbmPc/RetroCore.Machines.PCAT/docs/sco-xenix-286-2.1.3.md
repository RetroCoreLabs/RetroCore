# SCO Xenix 286 2.1.3

[Back to the index](README.md)

Xenix was Microsoft's licensed Unix (System V), sold for PCs by the Santa Cruz Operation (SCO).
Xenix 286 runs in the 286's protected mode. Release 2.1.3 comes on 360 KB floppies.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | green: installs from its floppies onto a blank 20 MB disk, starts from it, root logs in and the shell works | `PcAtScoXenix286InstallTests.ScoXenix286_InstallsFromFloppies_StartsFromTheHardDisk_AndLogsIn` |
| 286, serial logins | green: logins on COM1 and COM2 through the desktop app's terminal tabs, two users at once (2026-11-22) | `PcAtXenix286SerialLoginTests.ScoXenix286_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtXenix286SerialLoginTests.ScoXenix286_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| 386 | stops after its boot line | `PcAtOtherOsBootTests.Diagnose_ScoXenix286_N1_On386` |
| 486 plain | not tried | |
| 486 CS4031 | not tried | |

Run for these pictures on 2026-11-18: `ScoXenix286_InstallsFromFloppies_StartsFromTheHardDisk_AndLogsIn`
(about eight minutes).

## Media

Commercial software. The RetroCore online media list names the Internet Archive item
`sco-xenix-86-286-3860-collection`, which holds a 7z of SCO Xenix 286 2.1.3 on 360 KB floppies.
Match your copies against these:

| File | Folder | Disk | SHA-256 |
|---|---|---|---|
| `sco-xenix-286-2.1.3-n1.img` | `Media/Disks/` | N1, installation, boot | `3ec91f02ddec0bd5b93cf482671b1f30e2fa2151c450bb3b5ab172cd8d3d286c` |
| `sco-xenix-286-2.1.3-n2.img` | `Media/Disks/` | N2, installation, file system | `51f8f541da2526ed0dda4491a5e242fe39c38a0a3f65514bab29bb893f789ef1` |
| `sco-xenix-286-2.1.3-n3.img` | `Media/Disks/` | N3 (not used by the test) | `675d84522e32c82781759d6c55f695bd0a24b03db2c5b0cab1c480f30862b2fd` |
| `sco-xenix-286-2.1.3-b1.img` | `Media/Disks/` | B1, Basic Utilities | `078fc81145c98cc117f8d363c71ceb896d50d58ca02ea621892cbca1668b8669` |
| `sco-xenix-286-2.1.3-b2.img` | `Media/Disks/` | B2 | `fdf2700ae59c4254f8641f54e678157a9277531af286cea7434bb0183f4a4385` |
| `sco-xenix-286-2.1.3-b3.img` | `Media/Disks/` | B3 | `3f96978737d3326b4eb8c0bdb125bb74b51af6e82013ae5cdb593ce5bf8aa0c0` |

Each floppy is 368 640 bytes. The serial number and activation key the test types are the
pair PCjs publishes for its own copy of this release (pcjs.org, SCO Xenix 286 2.1.3):
`pcjs.org!` and `tjmbrmbz`.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat286` | type 2: 615 cylinders, 4 heads, 17 sectors (20 MB), for the blank disk the installation uses | 360 KB | A: then C: (this BIOS has no setting for it) | - |

The 386 board is not set out here: Xenix 286 stops there after its boot line.

## Setups

| Setup | Board | What differs |
|---|---|---|
| SCO Xenix 286 2.1.3 - serial login on COM2 | `pcat286` | `sco-xenix-286-2.1.3-serial.img`: the installed disk with logins on COM1 and COM2 and a user `guest` (no password) |
| SCO Xenix 286 2.1.3 - starts the installer | `pcat286` | the N1 floppy only; add a blank 20 MB hard disk (type 2) first |

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

The install test keeps the disk it installs on: after the login it shuts Xenix down with `haltsys` and saves the disk as `sco-xenix-286-2.1.3-installed.img` in `Media/HardDisks/` (and `unittest-sco-xenix-286-2.1.3-installed.img` for the tests).

The file `sco-xenix-286-2.1.3-b1.img` in `Media/HardDisks/` (10 653 696 bytes) is not an installed disk: its first 368 640 bytes are the B1 distribution floppy, it has no partition table, and the rest holds only about 22 KB that is not zero (checked 2026-11-21); the 286 BIOS answers "DISK BOOT FAILURE" on it. How it was made is not recorded.

```
retrocore-cli --machine pcat286
machine.mount hdd <a copy of sco-xenix-286-2.1.3-installed.img>
```

At `Boot :` press Enter; Ctrl+D at "give root password for system maintenance" goes on to
normal start-up; Enter keeps the time; log in as `root` (the install sets no root password).

## The hard disk

Built by the test on a blank disk of 615 cylinders x 4 heads x 17 sectors (drive type 2,
21 411 840 bytes), on the 286 board. A blank disk: `machine.newdisk hdd xenix286.img --size 2`. The steps
as the test types them (the answers were read off the screens of a run on 2026-11-08):

1. N1 in A:, the blank disk as C:. At `Boot :` press Enter.
2. "Insert filesystem floppy": N2, Enter. "Do you wish to continue? (y/n)": `y`.
3. fdisk: `2` (the whole disk for Xenix), Enter, `q`.
4. Bad tracks: `q` (no scan). Default swap: Enter. Manual layout: `n`.
5. "Hit Any Key to Reboot": N1 back in, Enter. At `Boot :` type `xenix rootdev=hd(40,0)`.
6. "volume N1 is inserted": Enter. Serial number `pcjs.org!`, activation key `tjmbrmbz`.
7. B1, B2, B3 as asked.
8. Time zone: daylight saving `n`, North America `y`, zone `2` (Eastern).
9. "You have now installed the Xenix minimum run time system": `1` (stop here).
10. Take the floppy out, Enter to restart. From the hard disk: Enter at `Boot :`, Ctrl+D,
    Enter for the time, log in as `root`. `expr 6 \* 7` prints 42.

## Drivers

None set up.

## Serial logins

Xenix is a multi-user system: each serial port can carry its own login beside the consoles.
Measured on the kept disk (`sco-xenix-286-2.1.3-installed.img`) on the `pcat286`, through the
desktop app's terminal tabs, 2026-11-22.

**What the disk has.** `/etc/ttys` holds one line per terminal: `1` or `0` (on or off), the
label of its line speed in `/etc/gettydefs`, and the device. The installed disk has 14 lines,
the console and the screens `tty02` to `tty14`, and none for the serial ports, although
`/dev/tty1a` (COM1) and `/dev/tty2a` (COM2) are there. There is no `enable` for terminals in
this release (`/bin/enable` belongs to the print spooler) and no `/usr/lib/uucp/Devices`, so no
modem dialer runs on a port. Label `m` is 9600 baud, the one the console lines use.

**How to turn one on.** As root: `echo 1mtty2a >> /etc/ttys` (and `echo 1mtty1a >> /etc/ttys`
for COM1), then restart: `haltsys`, a key at "Press Any Key to Reboot", and the normal start.
init reads `/etc/ttys` when it starts the logins. Sending init a hangup signal (`kill -1 1`)
does not do it here: measured, it took Xenix to "Type CONTROL-d to proceed with normal
startup", the single-user question of a fresh start.

**Logging in.** On the tab press Enter for `login:`. Root has no password. Root's `.profile`
runs `tset`, which asks `TERM = (ansi)`; Enter takes ansi.

**Several users.** For a second user with no password:
`echo 'guest::201:50:Guest:/tmp:/bin/sh' >> /etc/passwd`. Then log in as root on one tab and
guest on the other; `who` lists `root` on `tty1a` and `guest` on `tty2a`.

**The setup.** "SCO Xenix 286 2.1.3 - serial login on COM2" (`pcat286`) starts
`sco-xenix-286-2.1.3-serial.img`: a copy of the kept disk with both lines added and the user
guest, shut down with `haltsys`. It was written by
`PcAtXenix286SerialLoginTests.ScoXenix286_MakesTheSerialLoginDisk`, which also writes
`unittest-sco-xenix-286-2.1.3-serial.img` for the tests. Start it, go through the start-up on
the console (Enter at `Boot`, Ctrl+D, Enter for the time), then open the COM2 (or COM1) tab and
press Enter.

**What is tested** (desktop app host, terminal tabs; `RetroCore.Desktop.Tests`, Explicit):

| Test | What it proves |
|---|---|
| `PcAtXenix286SerialLoginTests.ScoXenix286_LogsInOnCom2_ThroughTheTerminalTab` | green 2026-11-22: the `tty2a` line added and Xenix restarted, root logs in on the COM2 tab, `who` lists root on `tty2a` |
| `PcAtXenix286SerialLoginTests.ScoXenix286_TwoUsersOnCom1AndCom2_AtTheSameTime` | green 2026-11-22: root on the COM1 tab and guest on the COM2 tab at once; `who` lists `tty1a` and guest on `tty2a` |
| `PcAtXenix286SerialLoginTests.ScoXenix286_MakesTheSerialLoginDisk` | green 2026-11-22: writes the setup's disk, ends at "Press Any Key to Reboot" after `haltsys` |
| `PcAtXenix286SerialLoginTests.ScoXenix286_SerialDisk_LogsInOnCom2_WithNothingChangedFirst` | green 2026-11-22: the written disk; guest logs in on the COM2 tab with nothing changed on the console, `who` lists guest on `tty2a` |

The COM2 test was shown to fail: without the `tty2a` line the COM2 tab never shows `login:`.

## Known problems

- On the 386 board it stops after its boot line (BUGS.md, "PC/AT 386, SCO Xenix 286 2.1.3 stops
  after its boot line").

## Pictures

![Boot prompt](images/sco-xenix-286-2.1.3/01-boot-prompt.png)
![Insert N2](images/sco-xenix-286-2.1.3/02-insert-n2.png)
![fdisk](images/sco-xenix-286-2.1.3/03-fdisk.png)
![Serial number](images/sco-xenix-286-2.1.3/04-serial-number.png)
![Insert B1](images/sco-xenix-286-2.1.3/05-insert-b1.png)
![Time zone](images/sco-xenix-286-2.1.3/06-time-zone.png)
![Run-time system installed](images/sco-xenix-286-2.1.3/07-run-time-system-installed.png)
![Login from the hard disk](images/sco-xenix-286-2.1.3/08-login.png)
![root's shell](images/sco-xenix-286-2.1.3/09-root-shell.png)
