# QNX 2 (QNX 2.15C and QNX 2.21)

[Back to the index](README.md)

QNX 2 is the late-1980s QNX from Quantum Software Systems: a small real-time multi-user system
for the IBM PC, AT and PS/2. Two releases are tested here:

- **QNX 2.15C** (1989), four 360 KB floppies: Boot, Boot Utilities, Utilities 1 and 2. It runs
  on a PC, XT, AT or PS/2.
- **QNX 2.21 for AT and PS/2** (1993), one 1.44 MB floppy with both kernels on it: one for real
  mode (`os.2.21pcat`, "IBM PC, AT, PS/2 or compatible running in real mode") and one for
  protected mode (`os.2.21atp`, "IBM AT, PS/2 or compatible running in protected mode").

This page covers the PC/AT and the PC/XT (machine `pcxt`, package `RetroCore.Machines.PCXT`).

## Status

| Machine | QNX 2.15C | QNX 2.21 |
|---|---|---|
| PC/XT (`pcxt`, 8088) | green: boots from the floppy, takes the date, `qnx` logs in, `date` answers; with the Boot Utilities disk put in the drive, `files` lists its drivers and its 44 commands (`XtQnx2Tests.Qnx215c_BootsFromTheFloppy_LogsIn_AndRunsCommands`, 1 m 26 s, 2026-11-20) | not for this machine (needs an AT) |
| 286 (`pcat286`) | green: boots, `qnx` logs in, `date`, `files` (`PcAtQnx2Tests.Qnx215c_On286_BootsFromTheFloppy_LogsIn_AndRunsCommands`, 23 s) | green: boots, logs in, `unpack` and `chattr`, then `files` (`PcAtQnx2Tests.Qnx221_On286_BootsFromTheFloppy_LogsIn_AndRunsCommands`, 1 m 10 s) |
| 386 (`pcat386`) | green (`PcAtQnx2Tests.Qnx215c_On386_BootsFromTheFloppy_LogsIn_AndRunsCommands`, 19 s) | green from the floppy (`PcAtQnx2Tests.Qnx221_On386_BootsFromTheFloppy_LogsIn_AndRunsCommands`, 1 m 2 s); installed by its own `install` onto a 20 MB IDE disk, starts from it in protected mode (`PcAtQnx2Tests.Qnx221_On386_BootsFromTheInstalledHardDisk_InProtectedMode`, 8 s); see [Hard disk install](#hard-disk-install) ; serial logins on COM1 and COM2 through the terminal tabs, two users at once (`PcAtQnx221SerialLoginTests.Qnx221_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtQnx221SerialLoginTests.Qnx221_TwoUsersOnCom1AndCom2_AtTheSameTime`), see [Serial logins](#serial-logins) |
| 486 plain, 486 CS4031 | not tried | not tried |

All runs 2026-11-20. The floppy boots of 2.21 start the real-mode kernel: at the shell bit 0 of
CR0 (the protection-enable bit) is 0, measured on both boards and written in each report.

## Media

Commercial software, offered as abandonware by WinWorld (https://winworldpc.com/product/qnx/22).
The tests read the disks from the machine's media folder `Media/Disks/` (the PC/AT one for the
PC/AT tests, the PCXT one for the XT test), mount them from memory and never write the files.

| File | From | Size | SHA-256 |
|---|---|---|---|
| `qnx-2.15c-boot.img` | WinWorld "QNX 2.15C (1989) (5.25-360k)", `boot.img` | 368 640 | `9992653638818da026af537c30f0e950d2d7b59cf8c1368925594bd6eeba6b43` |
| `qnx-2.15c-bootutil.img` | same archive, `bootutil.img` | 368 640 | `e063997f5aaeb888b0c2bc0e8fcccce668fbb24f12edaf7ccd3f87fde093460b` |
| `qnx-2.15c-util1.img` | same archive, `util1.img` | 368 640 | `84665f98aa2e51de530f3aa0ba4b6258ba095a50ec60686103dda0f37c6d7889` |
| `qnx-2.15c-util2.img` | same archive, `util2.img` | 368 640 | `c58fde9bc6dd77bd1e36d1a912643177f070f0e3813cd3940d54ed1385c1ea44` |
| `qnx-2.21-at.img` | WinWorld "QNX 2.21 for AT and PS2 (1993) (3.5-1.44mb)", `qnx.img` | 1 474 560 | `9855e70e5f3ada86ca01e1994890615da94e44bbde3612e4a7ed215811cb5591` |

The archives as downloaded, their SHA-256 and the manuals (QNX 2.1, March 1988; QNX 2.2x,
September 1994; the 2.21 manual) are kept in the PC/AT media folder under
`Downloads/winworldpc/`, each with a `SOURCE.txt`. The disks are not DOS disks; a DOS tool
cannot open them. No serial number, licence key or copy protection was asked for by either
release in these runs.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat286` | none (the floppy boots were run with no hard disk) | 1.44 MB; the tests mounted the 360 KB QNX 2.15C disks and the 1.44 MB QNX 2.21 disk in it | A: then C: (this BIOS has no setting for it) | - |
| `pcat386` | type 2: 615 cylinders, 4 heads, 17 sectors (21 MB), for `qnx-2.21-386-20MB.img`; none for the floppy boots | 1.44 MB, as for the 286 | A: then C: (this BIOS has no setting for it); take the floppy out to start from the hard disk | - |

The 486 boards were not tried with QNX 2.

| Machine | Settings |
|---|---|
| `pcxt` (PC/XT) | none to make: the XT has no BIOS setup program and no battery-backed settings, so QNX asks for the date at every start. It starts from the floppy in A:; the Boot Utilities disk goes in B: (the setup) or is put in A: when asked (the test). |

## Setups

| Setup | Board | What differs |
|---|---|---|
| QNX 2.15C - floppy | `pcat286`, `pcat386` | the boot floppy in A: and the Boot Utilities disk in B:, both read-only |
| QNX 2.21 - floppy | `pcat286`, `pcat386` | the 1.44 MB AT floppy `qnx-2.21-at.img`, read-only |
| QNX 2.21 - serial login on COM2 | `pcat386` | `qnx-2.21-386-20MB-serial.img`: the install run to its end, with COM2's interrupt turned on in the start-up file; Ctrl-z on the COM2 tab |
| QNX 2.21 - hard disk | `pcat386` | the disk QNX 2.21 installed (`qnx-2.21-386-20MB.img`, type 2, 21 MB); starts in protected mode |
| QNX 2.15C | `pcxt` (PC/XT) | the same two 2.15C floppies as on the AT boards, on the XT's standard cards |

There is no QNX 2 setup for the CS4031 board (not tried there).

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat386
machine.mount floppy qnx-2.21-at.img
```

1. On an AT QNX reads the date from the clock chip. With no valid time in the chip (the tests run
   with no battery) it prints "The system date is not defined" and goes on. On the XT it asks:
   type the date as the prompt shows it, for example `20 nov 89 10 30 am`, and Enter.
2. At `Login:` type `qnx` and Enter. The `$` is the shell prompt.
3. `date` prints the date. `files /drivers` lists a folder.
4. QNX 2.15C: the boot disk holds only the core; `files`, `install` and the drivers are on the
   Boot Utilities disk. Put it in the same drive (`machine.mount floppy qnx-2.15c-bootutil.img`)
   and type the command again.
5. QNX 2.21: some commands are packed to save room, as `.z` files (the 2.2 Installation Note).
   Unpack one and let everyone run it: `unpack /cmds/files.z` then `chattr /cmds/files a=+e`.

## Hard disk install

QNX 2.21's `install` program was walked on the 386 with an empty 20 MB disk (AT drive type 2,
615 cylinders, 4 heads, 17 sectors), answering from the screen
(`PcAtQnx2Tests.Diagnose_Qnx221_Install_On386`, Explicit, answers in its run settings). Seen,
in order:

1. The welcome page, then "Will you be using a non-US keyboard with QNX?" (Enter = NO).
2. Step 1: the controller list; 3 = "AT (with caching)", "recommended for IDE". It runs
   `mount disk 3 /drivers/disk.atc` and asks "Is your drive 21 Megabytes containing 613 tracks,
   4 heads and 17 sectors/track (y/n)?" (y).
3. The partition table program: `c`, type `7`, start `1`, end `612`; it shows
   "qnx (7) 1 612 612 41616"; `s` saves, `q` quits.
4. Step 2: `dinit 3 +hard -p`, no known bad tracks, then `dcheck 3 +mark -p`:
   "Checking 41616 blocks (20808K)", "Disk is OK".
5. Step 3: `backup 1:/ 3:/ -pause s=c +newest +all` copies the whole floppy to the disk, then
   `search 3 1` and the unpack of every `.z` file in `3:/cmds` and `3:/drivers`, then "Do you
   have another floppy in drive 1 to backup (y/n)?".

6. "n" (no other floppy). Step 4: the kernel to start from the disk, "a. os.2.21atp" (protected
   mode) or "b. os.2.21pcat" (real mode): `a`. "Do you wish to write the QNX boot loader (y/n)?":
   `y`; it runs `boot 3:/netboot/os.2.21atp d=3:/drivers/disk.atc -p +q`.
7. The partition program again: `b` marks the partition bootable (a `*` appears), `s`, `q`.
8. "We have created a default system initialization file", then optional settings (walked
   2026-11-22, see below).

The probe stopped there and the disk was kept as `HardDisks/qnx-2.21-386-20MB.img` in the PC/AT
media folder (21 411 840 bytes, SHA-256
`DDF20705CD51F2937398DB74169A7F2A0BF44875EF79EF331FEC8CBDD393D363`). It starts on the 386 with no
floppy, in protected mode (CR0 bit 0 set at the shell), `qnx` logs in and `files /drivers`
lists the unpacked drivers (`PcAtQnx2Tests.Qnx221_On386_BootsFromTheInstalledHardDisk_InProtectedMode`,
8 s, green 2026-11-20). Because the probe ended while the installer still had the start-up file
open, the boot prints "3:/config/sys.init.0 : file busy" first.

The answers, in order, for the probe's `QnxAnswers` run setting (`~` is Enter):
`~|~|~|~|3|y|~|~|c|7~|1~|612~|s|q|~|~|~|n|~|a|y|~|b|s|q`.

A whole install run takes about 17 minutes of wall time.

**The install run to its end** (2026-11-22). After step 8 the installer asks, in order: "What
type of monitor do you have (m/c/h/e/v)?" (`v`), "Will you be using programs that run in
graphics mode (y/n)?" (`n`), "Do you wish to use the extended text mode (y/n)?" (`n`), "Would you
like cyan characters (y/n)?" (`n`), "Would you like a second console mounted for you (y/n)?"
(`n`), then says 'Password file containing userid "qnx" created', asks "Will you be using QNX in
a networked configuration (y/n)?" (`n`) and to press a key to continue, and ends with "You should
now be able to boot from hard disk" at the shell prompt. The answers in full:
`~|~|~|~|3|y|~|~|c|7~|1~|612~|s|q|~|~|~|n|~|a|y|~|b|s|q|~|v|n|n|n|n|n|n` (the last `n` answers "Press Enter to continue"). That disk is kept as
`HardDisks/qnx-2.21-386-20MB-complete.img` (and `unittest-qnx-2.21-386-20MB-complete.img`;
21 411 840 bytes, SHA-256 `3E793791B57446F8E74EDB0E4B65C1936A1E865537CE947888F3DADC7CA289CA`).
It starts with no "file busy": the start-up file `/config/sys.init.0` runs (its clock task
shows in `tsk`) and `qnx` logs in.

## Serial logins

QNX 2 is a multi-user system: every serial port can carry a terminal with its own login, beside
the consoles. Measured on QNX 2.21 (protected-mode kernel) from the installed hard disk on the
`pcat386`, through the desktop app's terminal tabs, 2026-11-21.

**Ports.** QNX looks for serial ports at 3F8 (COM1), then 2F8 (COM2), then a list of others
that `osconfig` can change, and names the first `$mdm` and the second `$term1` (QNX 2.2
Operating System manual, technical note on serial ports). `stty <$mdm` answers
"$tty3 = $mdm, Serial at 03F8" and `stty <$term1` "$tty4 = $term1, Serial at 02F8", both at
1200 baud, 8 data bits, no parity. The terminal tabs COM1 and COM2 are those two ports.

**COM2 needs its interrupt turned on.** "COM1 (port 3F8) uses interrupt 4 while COM2 (port 2F8)
uses interrupt 3 ... By default, QNX only enables interrupt 4. To use a serial adapter which has
been configured for interrupt 3, you must explicitly turn on interrupt 3 with the STTY command"
(same note). As super user: `stty inton=3 >$term1`. Without it only one character comes out on
COM2, as the manual's trouble list says ("The symptom of this is a single character being
echoed"); measured the same here.

**Logging in.** On the terminal, type Ctrl-z: login asks for a user id (Operating System manual,
5.1.6 "Logging In From A Terminal"). Ctrl-z is ignored on terminals until the system-up flag is
set, which happens when `/config/sys.init` has run (Utilities manual, SYSUP). On the kept hard
disk the start-up file does not run (see [Known problems](#known-problems)), so type `sysup` on
the console first. `ontty $term1 login &` typed at the console is no way round it: login answers
"You may not redirect your input."

**Several users.** The kept disk has no `/config/pass`, and without password protection every
login, whatever name, runs as the super user (255.255). To have real users, write
`/config/pass` (five lines per user: name, then password, user number, login directory and
login command, each after one tab; Operating System manual, "Adding a new user") and type
`passon` (it cannot be turned off again). The test adds `qnx` (255.255) and `guest` (0.12, home
`/user/guest`, made with `mkdir` and `chattr /user/guest g=0 m=12`); guest's shell prompts with
`%`, qnx's with `$`, and `tsk` lists both shells with their user numbers.

**The setup.** "QNX 2.21 - serial login on COM2" (`pcat386`) starts
`qnx-2.21-386-20MB-serial.img`: the disk of the install run to its end (see
[Hard disk install](#hard-disk-install)) with `stty inton=3 >$term1` added to the end of its
start-up file `/config/sys.init.0`. The start-up file runs at boot and sets the system-up flag,
so nothing has to be typed on the console: open the COM2 tab, type Ctrl-z and log in as `qnx`.
It was written by `PcAtQnx221SerialLoginTests.Qnx221_MakesTheSerialLoginDisk`, which also writes
`unittest-qnx-2.21-386-20MB-serial.img` for the tests. COM1 (`$mdm`) uses interrupt 4, which QNX
turns on by itself, so Ctrl-z works there too.

**What is tested** (desktop app host, terminal tabs; `RetroCore.Desktop.Tests`, Explicit):

| Test | What it proves |
|---|---|
| `PcAtQnx221SerialLoginTests.Qnx221_LogsInOnCom2_ThroughTheTerminalTab` | green 2026-11-21: `stty inton=3 >$term1` and `sysup` on the console, Ctrl-z on the COM2 tab, qnx logs in, `files /drivers` lists `disk.atc`, `tsk` shows a task on tty 4 |
| `PcAtQnx221SerialLoginTests.Qnx221_MakesTheSerialLoginDisk` | green 2026-11-22: writes the setup's disk; `dump /config/sys.init.0` shows the added stty line |
| `PcAtQnx221SerialLoginTests.Qnx221_SerialDisk_LogsInOnCom2_WithNothingTypedFirst` | green 2026-11-22: the written disk; Ctrl-z on the COM2 tab with nothing typed on the console, qnx logs in, `tsk` lists a shell on tty 4 |
| `PcAtQnx221SerialLoginTests.Qnx221_TwoUsersOnCom1AndCom2_AtTheSameTime` | green 2026-11-22: qnx on the COM1 tab and guest on the COM2 tab at once; `tsk` lists qnx's shell on tty 3 as 255 255 and guest's on tty 4 as 0 12 |

The COM2 test was shown to fail: without `stty inton=3` the COM2 tab never shows `Login:`.

## Known problems

- The floppy copy in step 3 is slow: about 22 minutes on QNX's own clock for the one 1.44 MB
  disk on the 386 (about 16 minutes of wall time for the whole run). The floppy controller
  models the disk turning, so QNX reading one sector per turn would give this; it has not been
  compared with a real AT, so it is not known whether it is right.
- From the hard disk, with the protected-mode kernel, the sign-on reads "QNX Version 3.21"; from
  the floppy (real-mode kernel) it reads "QNX Version 2.21". That is right: QNX's knowledge base
  says QNX2 and QNX3 are the same software, QNX3 being the protected-mode version and QNX2 the
  real-mode one. So "QNX 3" is QNX 2 in protected mode, not a separate release.
- The other boards (286 hard disk, 486) were not tried with the hard disk install.
- The PC/XT cannot start from its hard disk at all yet (the XT-IDE gap in the package's
  TODO.md), so QNX 2.15C was not installed on the XT's disk.

## Pictures

PC/XT, QNX 2.15C (pictures in the XT package, `RetroCore.Machines.PCXT/docs/images/qnx-2/`):

![XT: the date prompt](../../RetroCore.Machines.PCXT/docs/images/qnx-2/xt-01-date-prompt.png)
![XT: sign-on and Login:](../../RetroCore.Machines.PCXT/docs/images/qnx-2/xt-02-login.png)
![XT: date](../../RetroCore.Machines.PCXT/docs/images/qnx-2/xt-04-date.png)
![XT: files /drivers from the Boot Utilities disk](../../RetroCore.Machines.PCXT/docs/images/qnx-2/xt-05-files-drivers.png)
![XT: files /cmds](../../RetroCore.Machines.PCXT/docs/images/qnx-2/xt-06-files-cmds.png)

PC/AT 286, QNX 2.15C and 2.21:

![286: QNX 2.15C sign-on](images/qnx-2/at-286-215c-01-login.png)
![286: QNX 2.15C files /drivers](images/qnx-2/at-286-215c-05-files-drivers.png)
![286: QNX 2.21 sign-on](images/qnx-2/at-286-221-01-login.png)
![286: QNX 2.21 unpack](images/qnx-2/at-286-221-05-unpack.png)
![286: QNX 2.21 files /drivers](images/qnx-2/at-286-221-06-files-drivers.png)

PC/AT 386, QNX 2.15C and 2.21:

![386: QNX 2.15C date](images/qnx-2/at-386-215c-03-date.png)
![386: QNX 2.21 sign-on](images/qnx-2/at-386-221-01-login.png)
![386: QNX 2.21 files /drivers](images/qnx-2/at-386-221-06-files-drivers.png)
![386: the installed hard disk starts, protected mode](images/qnx-2/at-386-221-hd-01-login.png)
![386: files /drivers on the hard disk](images/qnx-2/at-386-221-hd-05-files-drivers.png)

## Networking

QNX 2 cannot use the NE1000 or NE2000 cards we have. Found 2026-11-21:

- QNX's own network runs only on Corman ARCnet cards (QNX support note, qnx.com knowledge base
  solution 919): the Corman CT-N108 (QNX part 003049), on an ISA bus at 8.33 MHz or less, about
  90 KB/s. Each card has a node number (1-255), a boot ROM for booting over the network, and
  keeps a boot file name in its own memory. Which chip the card uses is not known.
- The QNX 2 manuals name no card; they point at a leaflet that came with the card, which we do
  not have. Our disks have no Ethernet driver; `net` (packed `net.z` on 2.21) only lists the
  machines on the network, and 2.15C has `netboot`, `alive` and `who`.
- TCP/IP for QNX 2 existed only as a commercial product (Andre Koppel's QNX2 TCP/IP, still sold
  by SWD) for NE-compatible cards. We do not have it.

- Serial lines (checked in the 1988 and 1994 manuals, 2026-11-21): no SLIP, PPP, HDLC, X.25 or
  UUCP for QNX 2 was found. Serial ports carry terminals, printers and modems only: `qtalk` (dial-out
  terminal), `qcp` (file copy over a modem line) and modem login. QNX's knowledge base says QNX made
  no TCP/IP for QNX 2; SLIP came with QNX 4, PPP with QNX 6.

To network two QNX 2 machines we would need an emulated Corman ARCnet card, its manual and a
dump of its boot ROM. It is a later item in the plan.
