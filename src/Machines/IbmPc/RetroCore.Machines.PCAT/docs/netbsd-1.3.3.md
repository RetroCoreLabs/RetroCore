# NetBSD 1.3.3

[Back to the index](README.md)

NetBSD 1.3.3 (December 1998) is a BSD Unix for the 386 and later. It installs from one boot
floppy with the menu program `sysinst`, which reads the distribution sets from a CD, the
network, floppies or a disk.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (needs a 386) | |
| 386 | not tested | |
| 486 plain | not tested (the Bochs BIOS starts no OS today, see the index) | |
| 486 CS4031 | green: installs from the boot floppy and a sets disk onto a blank 127.5 MB disk, starts from the hard disk, root logs in, `uname -a` names NetBSD 1.3.3 (12 minutes, passed 2026-11-21) | `PcAtOtherOsBootTests.NetBsd133_OnAmi486Board_InstallsFromASetsDisk_StartsFromTheHardDisk_AndLogsIn` |
| 486 CS4031, serial logins | green: logins on COM1 and COM2 through the desktop app's terminal tabs, two users at once (2026-11-22) | `PcAtBsdSerialLoginTests.NetBsd133_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtBsdSerialLoginTests.NetBsd133_TwoUsersOnCom1AndCom2_AtTheSameTime` |

The network was not tried: see [Drivers](#drivers).

## Media

Free software (BSD licence), from the NetBSD project's archive,
`archive.netbsd.org/pub/NetBSD-archive/NetBSD-1.3.3/i386/`: the boot floppy
`installation/floppy/boot.fs` and the sets in `binary/sets/`. The MD5 values match the
release's `MD5.floppy` and `MD5.sets`. There is no CD image of this release.

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `netbsd-1.3.3-boot.img` | `Media/Disks/` | 1 474 560 (one 1.44 MB floppy) | `ce6d146ff8bb1a5e54d0920395577de9233932f2603f919a5995e2b738746404` |
| `kern.tgz` | `Downloads/archive.netbsd.org/NetBSD-1.3.3-i386/` | 1 091 188 | `a47f9b9d2736d97c4cc61beb1c9da75903d9a962140aa3187ecc82e478b295e9` |
| `base.tgz` | the same | 9 684 028 | `a382f2d815254695810cb968a24b378c6fe4249c865ad35d0bee926dc9ae29ad` |
| `etc.tgz` | the same | 54 548 | `e146594c710dbc0a58a94107b97bc26de2d0c4c572f10b9a388b93aadd7fcdea` |

`comp.tgz`, `man.tgz`, `misc.tgz` and `text.tgz` are in the same folder and are put on the
sets disk too, but the test does not install them. No serial number or key. root has no
password after the install.

**The sets disk.** sysinst can read the sets from an "unmounted file system" on another disk.
The test makes one: a temporary copy of the MS-DOS 6.22 test disk
(`HardDisks/unittest-msdos-6.22-ami486.img`, 68 MB) with the sets copied into its root folder,
mounted as D: (the second disk on the first IDE channel). To do the same by hand, copy the
`.tgz` files onto any DOS hard disk image and mount it as the second hard disk.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 32: 1024 cylinders, 15 heads, 17 sectors (127.5 MB), for `netbsd-1.3.3.img` and for the blank disk the installation uses | 1.44 MB | A:, C: for the installation (the test sets it); either order for the installed disk | D: the sets disk during the installation (type 36, 68 MB, set by the mount) |

The other boards were not tried with NetBSD 1.3.3.

## Setups

| Setup | Board | What it holds |
|---|---|---|
| NetBSD 1.3.3 | `pcat486-cs4031` | the installed disk `netbsd-1.3.3.img` (type 32, 127.5 MB), standard cards |
| NetBSD 1.3.3 - serial login on COM2 | `pcat486-cs4031` | `netbsd-1.3.3-serial.img`: the installed disk with logins on COM1 and COM2 and a user `tester` (no password); no mouse, so COM1 is a terminal |
| NetBSD 1.3.3 - starts the installer | `pcat486-cs4031` | the boot floppy in A:, standard cards. No hard disk and no sets disk: add a blank type 32 disk as C: (`machine.newdisk hdd netbsd.img --size 32`, `machine.mount hdd netbsd.img`) and a DOS disk holding the sets as D: (see Media). |

Both carry BIOS settings saved by the board's setup program for a type 32 disk and a 1.44 MB
drive A: (the same settings file as the OS/2 Warp 3 setup).

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat486-cs4031
machine.mount hdd <a copy of netbsd-1.3.3.img>
```

The disk starts by itself. Log in as `root` (no password); Enter at "Terminal type? [pc3]".
`uname -a` answers `NetBSD  1.3.3 NetBSD 1.3.3 (GENERIC) #0: ...`.

## The hard disk

Built by the install test on a blank 127.5 MB disk (drive type 32), with the sets disk as D:.
The steps as the test types them (each menu answer is a letter and Enter):

1. Boot floppy in A:, boot order A: first. sysinst: `a` (install), `b` (yes).
2. Disk `wd0` (Enter). BIOS geometry 1024/15/17 is right: `b` (continue). IDE (Enter). Do not
   exclude the last cylinder (Enter). `b` (the entire disk).
3. `c` (custom; the disk is smaller than the 144 MB the standard layout wants), megabytes
   (Enter), root `96`, swap `31`, Enter for each of wd0e to wd0h (no more partitions), `b`
   (partitions are ok), disk name (Enter), `b` (yes, write the disk). Enter when the file
   systems are made.
4. `b` (custom sets) and `a` to `j` to turn every optional set off, `x`.
5. Medium `e` (unmounted fs): device `wd1e`, file system `msdos`, directory `/`, `d`
   (continue). Enter (no file names shown). Enter when the sets are unpacked, Enter at
   "installation ... is now complete".
6. Take the floppy out; `d` (reboot). The board starts from the hard disk.
7. `login:` root, Enter at the terminal type, `uname -a`, `halt`.

The test keeps the disk as `HardDisks/unittest-netbsd-1.3.3.img` (133 693 440 bytes; SHA-256 of the copy made on 2026-11-21 `3545b5a1a694a986c5c483cd77abd1376195f16627302707eb7a8f2389587bb6`);
`netbsd-1.3.3.img` is the setup's copy of it.

## Drivers

What the kernel of the install floppy found (2026-11-21): `wdc0` with `wd0` (127MB) and
`wd1` (68MB), the floppy drive, `com0`, `com1`, and `ne1 at isa0 port 0x300-0x31f irq 10`,
"NE2000 Ethernet".

The network is not usable as it is. NetBSD's GENERIC kernel looks for ne0 at 280h, IRQ 9 and
ne1 at 300h, IRQ 10 (its INSTALL file), and it does not ask the card for its interrupt: it
found our card at 300h and took IRQ 10, but the card is on IRQ 9 (2 on its jumpers). The
NE2000's jumpers offer 300h, 320h, 340h or 360h and IRQ 2, 3, 4 or 5, so neither of NetBSD's
two settings can be matched with jumpers. A kernel built with `ne1 at isa? port 0x300 irq 9`
would fit; that was not tried. Whether this release can change it at start (as FreeBSD's `boot -c` does) was not checked.

## Serial logins

NetBSD 1.3.3 is a multi-user system: each serial port can carry its own login, beside the consoles.

**How to turn one on.** init starts a getty for each line of `/etc/ttys` whose status is `on`,
and reads the file again on a hangup signal (ttys(5), init(8)). On the installed disk the
serial lines are there, turned off (read 2026-11-22):

```
tty00   "/usr/libexec/getty std.9600"   unknown off secure
tty01   "/usr/libexec/getty std.9600"   unknown off secure
```

Log in as root on the console, change `off` to `on` on the port's line and send init the
signal. For COM2 in one go:
`sed -e '/^tty01/s/off/on/' /etc/ttys > /tmp/ttys && cp /tmp/ttys /etc/ttys && kill -HUP 1`.

**Ports.** The ports are `tty00` and `tty01` in `/etc/ttys`. `tty00` is COM1 and `tty01` is COM2; the terminal tabs COM1 and COM2 in the
desktop app are those two ports. Root's `.profile` asks "Terminal type? [unknown]" on a serial line; `vt100` suits the tab.

**Board.** Both disks are type 32 of the CS4031 board's AMI BIOS (1024 cylinders, 15 heads,
17 sectors, 127.5 MB); the `pcat386`'s BIOS has no type that holds them. That board's mouse
setting puts a serial mouse on COM1 by default and the mouse then has the port, so a terminal
on COM1 needs the mouse off (`--mouse=none`). Measured 2026-11-22: with only `--tty0=terminal`
COM1's modem status read 00 (no carrier), and getty never got past opening the line.

**Several users.** The installed disk has only `root` (no password). For a second user with no
password: `echo 'tester::1001:20::0:0:Tester:/tmp:/bin/sh' >> /etc/master.passwd && pwd_mkdb -p
/etc/master.passwd` (master.passwd(5), pwd_mkdb(8)); for real use `adduser`/`useradd`. Then log in
as root on one tab and tester on the other; `who` lists both.

**The setup.** "NetBSD 1.3.3 - serial login on COM2" (`pcat486-cs4031`) starts `netbsd-1.3.3-serial.img`: a copy of the installed disk
with both lines on and the user tester, shut down with `halt`, with the BIOS settings of the
"NetBSD 1.3.3" setup and no mouse. It was written by
`PcAtBsdSerialLoginTests.NetBsd133_MakesTheSerialLoginDisk`, which also writes
`unittest-netbsd-1.3.3-serial.img` for the tests. Start it, open the COM2 (or COM1) tab and log in as `root` or
`tester`.

**What is tested** (desktop app host, terminal tabs; `RetroCore.Desktop.Tests`, Explicit):

| Test | What it proves |
|---|---|
| `PcAtBsdSerialLoginTests.NetBsd133_LogsInOnCom2_ThroughTheTerminalTab` | green 2026-11-22: the `tty01` line on, root logs in on the COM2 tab, `who` lists root on `tty01` |
| `PcAtBsdSerialLoginTests.NetBsd133_TwoUsersOnCom1AndCom2_AtTheSameTime` | green 2026-11-22: root on the COM1 tab and tester on the COM2 tab at once; `who` lists root on `tty00` and tester on `tty01` |
| `PcAtBsdSerialLoginTests.NetBsd133_MakesTheSerialLoginDisk` | green 2026-11-22: writes the setup's disk, ends at the kernel's halt message |

The COM2 test was shown to fail: without the `sed`/`kill -HUP 1` line the COM2 tab never shows `login:`.

## Known problems

- The kernel names the processor "Cyrix 486DLC" (BUGS.md, row "486 CPU: DIV leaves the flags
  unchanged, so NetBSD 1.3.3 calls the 486 a "Cyrix 486DLC""). NetBSD runs normally.
- No network with the GENERIC kernel (see Drivers).

## Pictures

The install, from the test:

![sysinst](images/netbsd-1.3.3/install/01-sysinst-menu.png)
![The disks](images/netbsd-1.3.3/install/02-disks.png)
![Custom layout](images/netbsd-1.3.3/install/03-custom-layout.png)
![Root and swap](images/netbsd-1.3.3/install/04-partitions.png)
![File systems made](images/netbsd-1.3.3/install/05-file-systems-made.png)
![Only the sets always installed](images/netbsd-1.3.3/install/06-sets.png)
![Medium](images/netbsd-1.3.3/install/07-medium.png)
![The sets disk](images/netbsd-1.3.3/install/08-unmounted-fs.png)
![Sets unpacked](images/netbsd-1.3.3/install/09-sets-unpacked.png)
![Started from the hard disk](images/netbsd-1.3.3/install/10-login-from-hard-disk.png)
![uname -a](images/netbsd-1.3.3/install/11-uname.png)
