# ELKS 0.9.2

[Back to the index](README.md)

ELKS, the Embeddable Linux Kernel Subset, is a Linux-like system for the 8086, 8088 and 286.
It runs in real mode, so it also runs on the later boards. Free software (GPL).

## Status

| Board | Status | Test |
|---|---|---|
| 286 | green: `login:`, root logs in, the shell answers | `PcAtOtherOsBootTests.Elks092_On286_BootsToLoginAndRootGetsAShell` |
| 286, serial logins | green: logins on COM1 and COM2 through the desktop app's terminal tabs, two users at once | `PcAtElks092SerialLoginTests.Elks092_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtElks092SerialLoginTests.Elks092_TwoUsersOnCom1AndCom2_AtTheSameTime`, `PcAtElks092SerialLoginTests.Elks092_SerialFloppy_LogsInOnCom2_WithNothingTypedFirst` |
| 286, network | green: the kernel's NE2000 driver takes the card, `net start ne0` starts the TCP/IP program, and `ping` gets three replies from the test gateway | `PcAtNe2000OsTests.Elks092_Floppy_Ne2000_PingsTheTestGateway_On286` |
| 386 | starts and `root` logs in, tried by hand on 29 December 2026 | |
| 486 plain | red: the Bochs BIOS cannot read a 1.44 MB floppy (see the index) | `PcAtOtherOsBootTests.Elks092_On486_BootsToLoginAndRootGetsAShell` |
| 486 CS4031 | green | `PcAtOtherOsBootTests.Elks092_OnAmi486Board_BootsToLoginAndRootGetsAShell` |

Run for these pictures on 2026-11-18: `Elks092_On286_BootsToLoginAndRootGetsAShell` and
`Elks092_Floppy_Ne2000_PingsTheTestGateway_On286`, both passed.

## Media

Official download: <https://github.com/ghaerr/elks/releases/tag/v0.9.2> (checked 2026-11-18:
the release lists `fd1440-minix.img`). Download it in a browser and rename it:

| File | Folder | From | Size | SHA-256 |
|---|---|---|---|---|
| `elks-0.9.2-fd1440-minix.img` | `Media/Disks/` | `fd1440-minix.img` | 1 474 560 | `36e7cb1e6d8619a766ffadaf840a917ebf6e6237ae124ff2ac4b949580701e04` |

The RetroCore online media list does not offer it: GitHub does not allow programs to list its
release files (BUGS.md, "Online media: the ELKS floppies cannot be listed from GitHub").

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat286` | none | 1.44 MB | A: then C: (this BIOS has no setting for it) | - |
| `pcat486-cs4031` | Not Installed | 1.44 MB | C:, A: (the BIOS's default); with no hard disk the BIOS starts from A: | - |

The plain 486 (`pcat486`) does not start this 1.44 MB floppy (see the index); its BIOS has no setup program.

## Setups

| Setup | Board | What differs |
|---|---|---|
| ELKS 0.9.2 | `pcat286` | the 1.44 MB floppy `elks-0.9.2-fd1440-minix.img`, read-only; standard cards |
| ELKS 0.9.2 - serial login on COM2 | `pcat286` | `elks-0.9.2-serial.img`: the floppy set to start logins on the console, COM1 and COM2, with a user `tester` (no password) |
| ELKS 0.9.2 | `pcat486-cs4031` | the same floppy, plus BIOS settings saved for it |

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat286
machine.mount floppy elks-0.9.2-fd1440-minix.img
```

At `login:` type `root` (no password). On the CS4031 board set Floppy Drive A: to 1.44 MB in the
BIOS setup first (see the index).

## The hard disk

ELKS runs from the floppy; installing it on a hard disk has not been tried (TODO.md).

## Drivers

**Network (NE2000), green.** ELKS takes its network settings from the text file `/bootopts` on
the floppy, read when it starts. On the release floppy those lines are switched off with `#`,
and the driver's default interrupt is 12, which a Novell NE2000 cannot use (its jumpers offer 2
to 5). The RetroCore default card is at 300h on IRQ 2, which is IRQ 9 on the AT. So in
`/bootopts` (for example with `vi /bootopts` and a restart; not tried here) switch these lines on and change the
interrupt to 9:

```
LOCALIP=10.0.2.15
GATEWAY=10.0.2.2
NETMASK=255.255.255.0
ne0=9,0x300,,0x80
```

The kernel then says `eth: ne0 at 300, irq 9` while it starts. Log in as root and type
`net start ne0`: it starts `ktcp` with the address, gateway and mask above and prints the card's
station address (`ktcp: /dev/ne0 mac 00.00.1b...`). `ping -c 3 10.0.2.2` then gets three
replies. The test makes the same four changes in its in-memory copy of the floppy (the image file
is only read), each line replaced by one of the same length so the file keeps its size. The test
gateway answers ARP and ping for 10.0.2.2 inside the test; with `retrocore-cli` you need a host
network instead.

## Serial logins

ELKS is a multi-user system: each serial port can carry its own login beside the consoles.

**How to turn them on.** The floppy's `/etc/inittab` already holds a getty line for each serial
port (read from the image 2026-11-21):

```
id:1:initdefault:
s0:2346:respawn:/bin/getty /dev/ttyS0
s1:46:respawn:/bin/getty /dev/ttyS1 9600
```

It starts in run level 1, "single user tty1 only". Run level 6, "multiuser console and serial",
has both lines. Log in as root on the console and type `init 6`: `ps` then lists
`/bin/getty /dev/ttyS0` and `/bin/getty /dev/ttyS1 9600` (measured 2026-11-21). `ttyS0` is COM1
and `ttyS1` is COM2; the terminal tabs COM1 and COM2 in the desktop app are those two ports.

**Several users.** The floppy has root (no password). For a second user with no password:
`echo 'tester::201:100:Tester:/tmp:/bin/sh' >> /etc/passwd`. Then log in as root on one tab and
tester on the other; `ps` lists both shells with their tty (`S0`, `S1`) and user. The floppy has
no `who`.

**The setup.** "ELKS 0.9.2 - serial login on COM2" (`pcat286`) starts `elks-0.9.2-serial.img`:
a copy of the floppy with the first line changed to `id:6:initdefault:` and the user `tester`
added. It was written by `PcAtElks092SerialLoginTests.Elks092_MakesTheSerialLoginFloppy`, which
also writes `unittest-elks-0.9.2-serial.img` for the tests. Start it, open the COM2 (or COM1)
tab and log in as `root` or `tester` at `login:`.

**What is tested** (desktop app host, terminal tabs; `RetroCore.Desktop.Tests`, Explicit):

| Test | What it proves |
|---|---|
| `PcAtElks092SerialLoginTests.Elks092_LogsInOnCom2_ThroughTheTerminalTab` | green 2026-11-22: after `init 6`, root logs in on the COM2 tab and `ps` lists root's shell on `S1` |
| `PcAtElks092SerialLoginTests.Elks092_TwoUsersOnCom1AndCom2_AtTheSameTime` | green 2026-11-22: root on the COM1 tab and tester on the COM2 tab at once; `ps` on the console lists root's shell on `S0` and tester's on `S1` |
| `PcAtElks092SerialLoginTests.Elks092_MakesTheSerialLoginFloppy` | green 2026-11-22: writes the setup's floppy; `cat /etc/inittab` shows `id:6:initdefault` |
| `PcAtElks092SerialLoginTests.Elks092_SerialFloppy_LogsInOnCom2_WithNothingTypedFirst` | green 2026-11-22: the written floppy; tester logs in on the COM2 tab with nothing typed on the console |

The COM2 test was shown to fail: without `init 6` the COM2 tab never shows `login:`.

## Known problems

- The plain 486 cannot read the floppy.

## Pictures

![login:](images/elks-0.9.2/01-login.png)
![root's shell answers](images/elks-0.9.2/02-root-shell.png)
![ping gets three replies from the test gateway](images/elks-0.9.2/03-ne2000-ping.png)
