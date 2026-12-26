# FreeBSD 2.2.8

[Back to the index](README.md)

FreeBSD 2.2.8 (November 1998) is the last release of the FreeBSD 2.2 line, a BSD Unix for the
386 and later. It installs from a boot floppy and a CD (or the network) with the menu
program `sysinstall`.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (needs a 386) | |
| 386 | not tested | |
| 486 plain | not tested (the Bochs BIOS starts no OS today, see the index) | |
| 486 CS4031 | green: installs from the boot floppy and the mini CD onto a blank 127.5 MB disk, starts from the hard disk, root logs in, `uname -a` names 2.2.8-RELEASE (31 minutes, passed 2026-11-21) | `PcAtOtherOsBootTests.FreeBsd228_OnAmi486Board_InstallsFromTheCd_StartsFromTheHardDisk_AndLogsIn` |
| 486 CS4031, serial logins | green: logins on COM1 and COM2 through the desktop app's terminal tabs, two users at once (2026-11-22) | `PcAtBsdSerialLoginTests.FreeBsd228_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtBsdSerialLoginTests.FreeBsd228_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| 486 CS4031, NE2000 | green: ed0 finds the card at 300h, IRQ 9; `ping` gets 3 of 3 replies from the test gateway (passed 2026-11-21) | `PcAtNe2000OsTests.FreeBsd228_HardDisk_Ne2000_PingsTheTestGateway_OnAmi486Board` |

Run for these pictures on 2026-11-21.

## Media

Free software (BSD licence), from the FreeBSD project's archive,
`ftp-archive.freebsd.org/pub/FreeBSD-Archive/old-releases/i386/2.2.8-RELEASE/`: the boot
floppy `floppies/boot.flp` and the CD image `ISO-IMAGES/2.2.8/2.2.8-mini.iso` (the "mini" CD
holds the distribution sets but not the extras of the full CD set). The floppy's MD5 matches
the release's `CHECKSUM.MD5`.

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `freebsd-2.2.8-boot.img` | `Media/Disks/` | 1 474 560 (one 1.44 MB floppy) | `7c99181f8af036510a3b80ee8b422f9614496c7f537918e6c9985e52a3fa8489` |
| `freebsd-2.2.8-fixit.img` | `Media/Disks/` | 1 474 560 (the repair floppy, not used by the tests) | `eed7d90ffddb1b98d6d8275f3ef7425333108ea7f19332fe369ff593ad5973f1` |
| `freebsd-2.2.8-mini.iso` | `Media/CD/` | 146 571 264 | `1689343283a65a77306bfae7d43c71d00f69c48cc918af649149860f6ce37ad4` |

No serial number or key. root has no password after the install.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 32: 1024 cylinders, 15 heads, 17 sectors (127.5 MB), for `freebsd-2.2.8.img` and for the blank disk the installation uses | 1.44 MB | A:, C: for the installation (the test sets it); either order for the installed disk | `--cdrom=true` |

The other boards were not tried with FreeBSD 2.2.8.

## Setups

| Setup | Board | What it holds |
|---|---|---|
| FreeBSD 2.2.8 | `pcat486-cs4031` | the installed disk `freebsd-2.2.8.img` (type 32, 127.5 MB), the mini CD in the CD drive (CD drive on), standard cards |
| FreeBSD 2.2.8 - serial login on COM2 | `pcat486-cs4031` | `freebsd-2.2.8-serial.img`: the installed disk with logins on COM1 and COM2 and a user `tester` (no password); no mouse, so COM1 is a terminal |
| FreeBSD 2.2.8 - starts the installer | `pcat486-cs4031` | the boot floppy in A:, the mini CD in the CD drive (CD drive on), standard cards. No hard disk: add a blank one first (`machine.newdisk hdd freebsd.img --size 32`, then `machine.mount hdd freebsd.img`). |

Both carry BIOS settings saved by the board's setup program for a type 32 disk and a 1.44 MB
drive A: (the same settings file as the OS/2 Warp 3 setup).

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat486-cs4031 --machine-args "--cdrom=true"
machine.mount hdd <a copy of freebsd-2.2.8.img>
```

The disk starts by itself after a few seconds at `boot:`. Log in as `root` (no password).
`uname -a` answers `FreeBSD myname.my.domain 2.2.8-RELEASE ...`.

Network: the kernel on the disk has ed0 set to the NE2000's 300h, IRQ 9 (see below). With the
desktop app's network on, `ifconfig ed0 inet <address> netmask <mask> up` and
`route add default <gateway>` set it up by hand; nothing in `/etc/rc.conf` sets it at start.

## The hard disk

Built by the install test on a blank 127.5 MB disk (drive type 32). The steps as the test
types them:

1. Boot floppy in A:, mini CD in the CD drive, boot order A: first. At `boot:` type `-c` and
   Enter (start the kernel's configuration).
2. Kernel Configuration Menu: Down, Down, Enter (CLI mode). At `config>`:
   `disable wt0`, `disable mcd0`, `disable ie0`, `disable ep0`, `disable fe0`, `disable le0`,
   `disable ze0`, `disable zp0` (all of these probe 300h, where the NE2000 is),
   `port ed0 0x300`, `irq ed0 9` (the kernel's own setting is 280h, IRQ 10), `quit`.
3. sysinstall: `6` and Enter (Express).
4. FDISK: `a` (whole disk), Enter (Yes, a real partition entry), Down, `s` (bootable), `q`.
   Boot manager: Down, Space (Standard), Enter.
5. Disklabel: the disk is too small for the automatic layout (it asks for 80 MB for /usr), so
   by hand: `c`, size `96M`, FS, mount point `/`; `c`, Enter (the rest), Swap; `q`.
6. Distributions: `6`, Space (Minimal), Enter. Media: Enter (CDROM). Last chance: Enter (Yes).
   Enter at the two warnings (no /usr, no /var file system).
7. When the sets are in: `n` (no general configuration menu). Tab, Enter (Exit Install);
   take the floppy out; Enter (Yes). The board starts from the hard disk.
8. `login:` root, `uname -a`, `halt`.

The changes made in step 2 are written into the kernel on the hard disk: its first start says
"recording kernel -c changes" and finds `ed0 at 0x300-0x31f irq 9`.

The test keeps the disk as `HardDisks/unittest-freebsd-2.2.8.img` (133 693 440 bytes; SHA-256 of the copy made on 2026-11-21 `7f34ec506a5306775d782abe877a2a442fafa616dfdbf3df24301be7d7f2c285`);
`freebsd-2.2.8.img` is the setup's copy of it.

## Drivers

What the kernel found, read with `dmesg` on the installed disk (2026-11-21): `wdc0` with the
hard disk `wd0` (127MB, 1024 cyls, 15 heads, 17 S/T), `wdc1` with the ATAPI CD-ROM `wcd0`,
and `ed0 at 0x300-0x31f irq 9`, "type NE2000 (16 bit)".

## Serial logins

FreeBSD 2.2.8 is a multi-user system: each serial port can carry its own login, beside the consoles.

**How to turn one on.** init starts a getty for each line of `/etc/ttys` whose status is `on`,
and reads the file again on a hangup signal (ttys(5), init(8)). On the installed disk the
serial lines are there, turned off (read 2026-11-22):

```
ttyd0   "/usr/libexec/getty std.9600"   dialup  off secure
ttyd1   "/usr/libexec/getty std.9600"   dialup  off secure
```

Log in as root on the console, change `off` to `on` on the port's line and send init the
signal. For COM2 in one go:
`sed -e '/^ttyd1/s/off/on/' /etc/ttys > /tmp/ttys && cp /tmp/ttys /etc/ttys && kill -HUP 1`.

**Ports.** The kernel finds `sio0 at 0x3f8-0x3ff irq 4` and `sio1 at 0x2f8-0x2ff irq 3`. `ttyd0` is COM1 and `ttyd1` is COM2; the terminal tabs COM1 and COM2 in the
desktop app are those two ports.

**Board.** Both disks are type 32 of the CS4031 board's AMI BIOS (1024 cylinders, 15 heads,
17 sectors, 127.5 MB); the `pcat386`'s BIOS has no type that holds them. That board's mouse
setting puts a serial mouse on COM1 by default and the mouse then has the port, so a terminal
on COM1 needs the mouse off (`--mouse=none`). Measured 2026-11-22: with only `--tty0=terminal`
COM1's modem status read 00 (no carrier), and getty never got past opening the line.

**Several users.** The installed disk has only `root` (no password). For a second user with no
password: `echo 'tester::1001:20::0:0:Tester:/tmp:/bin/sh' >> /etc/master.passwd && pwd_mkdb -p
/etc/master.passwd` (master.passwd(5), pwd_mkdb(8)); for real use `adduser`/`useradd`. Then log in
as root on one tab and tester on the other; `who` lists both.

**The setup.** "FreeBSD 2.2.8 - serial login on COM2" (`pcat486-cs4031`) starts `freebsd-2.2.8-serial.img`: a copy of the installed disk
with both lines on and the user tester, shut down with `halt`, with the BIOS settings of the
"FreeBSD 2.2.8" setup and no mouse. It was written by
`PcAtBsdSerialLoginTests.FreeBsd228_MakesTheSerialLoginDisk`, which also writes
`unittest-freebsd-2.2.8-serial.img` for the tests. Start it, open the COM2 (or COM1) tab and log in as `root` or
`tester`.

**What is tested** (desktop app host, terminal tabs; `RetroCore.Desktop.Tests`, Explicit):

| Test | What it proves |
|---|---|
| `PcAtBsdSerialLoginTests.FreeBsd228_LogsInOnCom2_ThroughTheTerminalTab` | green 2026-11-22: the `ttyd1` line on, root logs in on the COM2 tab, `who` lists root on `ttyd1` |
| `PcAtBsdSerialLoginTests.FreeBsd228_TwoUsersOnCom1AndCom2_AtTheSameTime` | green 2026-11-22: root on the COM1 tab and tester on the COM2 tab at once; `who` lists root on `ttyd0` and tester on `ttyd1` |
| `PcAtBsdSerialLoginTests.FreeBsd228_MakesTheSerialLoginDisk` | green 2026-11-22: writes the setup's disk, ends at the kernel's halt message |

The COM2 test was shown to fail: without the `sed`/`kill -HUP 1` line the COM2 tab never shows `login:`.

## Known problems

None seen. Only the Minimal set was installed; the other sets and X were not tried.

## Pictures

The install, from the test:

![The boot floppy's `boot:` prompt](images/freebsd-2.2.8/install/01-boot-prompt.png)
![Kernel Configuration Menu](images/freebsd-2.2.8/install/02-kernel-configuration-menu.png)
![ed0 moved to 300h, IRQ 9](images/freebsd-2.2.8/install/03-kernel-configuration-ed0.png)
![sysinstall](images/freebsd-2.2.8/install/04-sysinstall-main-menu.png)
![FDISK](images/freebsd-2.2.8/install/05-fdisk.png)
![One bootable FreeBSD slice](images/freebsd-2.2.8/install/06-fdisk-slice.png)
![Standard master boot record](images/freebsd-2.2.8/install/07-boot-manager.png)
![Root and swap](images/freebsd-2.2.8/install/08-disklabel.png)
![The Minimal set](images/freebsd-2.2.8/install/09-distributions-minimal.png)
![From the CD](images/freebsd-2.2.8/install/10-media-cdrom.png)
![The sets are in](images/freebsd-2.2.8/install/11-install-done.png)
![Started from the hard disk](images/freebsd-2.2.8/install/12-login-from-hard-disk.png)
![uname -a](images/freebsd-2.2.8/install/13-uname.png)

The ping on the NE2000:

![ping](images/freebsd-2.2.8/01-ne2000-ping.png)
