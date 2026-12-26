# SCO Xenix 386 2.3.4

[Back to the index](README.md)

Xenix 386 is the 32-bit Xenix (Unix System V) from the Santa Cruz Operation, for the 386 and
later. Release 2.3.4 comes on 1.44 MB floppies; the Development System (C compiler and tools)
2.3.0d is a separate set.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (needs a 386) | |
| 386 | green: installs from its floppies onto a blank 62 MB disk, root logs in, the Development System compiles and runs a C program; the kept disk starts and logs in, over the modem, and in the desktop app on the COM2 tab and on COM1 and COM2 as two users at once; red: the older machine-level COM1 login (BUGS.md) | `PcAtScoXenix386InstallTests.ScoXenix386_InstallsFromFloppies_StartsFromTheHardDisk_AndCompilesC`, `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_StartsAndLogsIn`, `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_LogsInOnASerialTerminal`, `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_AnswersACallOnTheModem_AndLogsIn`, `PcAtXenix386SerialLoginTests.ScoXenix386_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtXenix386SerialLoginTests.ScoXenix386_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| 486 plain | red: the Bochs BIOS does not start (see the index); before that it stopped after the boot prompt | `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_StartsAndLogsIn_On486` |
| 486 CS4031 | green: the kept disk starts and root logs in | `PcAtScoXenix386InstallTests.ScoXenix386_StandardDisk_StartsAndLogsIn_OnAmi486Board` |

Run for these pictures on 2026-11-18: `ScoXenix386_StandardDisk_StartsAndLogsIn` (passed) and
`ScoXenix386_InstallsFromFloppies_StartsFromTheHardDisk_AndCompilesC` (about an hour).

## Media

Commercial software. The operating system: Internet Archive item
`sco-xenix-86-286-3860-collection`, "Sco Xenix 386 Operating System Vers 2.3.4 - 3.5 1.44Mb
Disks" (the RetroCore online media list names this item). The Development System is "SCO Xenix
Development System 2.3.0d", 3.5-inch disks; the online media list has no source for it. The copy
used here had 1024 bytes too many at the end of each image (a note a copy program added, not
disk data), cut off before use. Every file below is 1 474 560 bytes.

| File | Disk | SHA-256 |
|---|---|---|
| `sco-xenix-386-2.3.4-n1.img` | N1, boot | `f81d5ce21a4c491128060615e3770cbff80125e80c28f78d2802b793ae3d13e2` |
| `sco-xenix-386-2.3.4-n2.img` | N2 | `9aa01a92f3234523fa8a524a2446cd6059e81d048689940d5b159de393325ee6` |
| `sco-xenix-386-2.3.4-b1.img` | B1, basic utilities | `a36ca6f57ef8663c1d758d570248a1d6dadeed6df9c99a0ef4ab6274079c8a87` |
| `sco-xenix-386-2.3.4-x1.img` | X1, extended utilities | `e5cb96e88eb68f72b6197e11b64b60df28081c9e69b1e6853e9ce5c5957dc80a` |
| `sco-xenix-386-2.3.4-x2.img` | X2 | `4afe6cd022f113f469d76a03576ae77e8967fb4e8307c12840b893a1daa9db9a` |
| `sco-xenix-386-2.3.4-x3.img` | X3 | `fbbf3e0736cf10737f8b5fe2b5391d8d275a0da1a6cd599859b9d0d35842a511` |
| `sco-xenix-386-2.3.4-x4.img` | X4 | `71dbbc3618a8816bd83efce57350f298f037e9419d708b3169399667a35d2bad` |
| `sco-xenix-386-devsys-2.3.0d-d1.img` | Development System D1 | `304e7713dd1241400cb5c03ae91a6aa641a3616ca7d90ef188138970eab1b4f3` |
| `sco-xenix-386-devsys-2.3.0d-d2.img` | D2 | `bcf11dc3d11f4de610e101d24a99711168cbcc683a2578f2d3e75f001aef899b` |
| `sco-xenix-386-devsys-2.3.0d-d3.img` | D3 | `3ce107ade475ccafdd379dfc408ba65348268b28449b795d30ca00180487dfd0` |
| `sco-xenix-386-devsys-2.3.0d-d4.img` | D4 | `1dc77e8577636819e582425aad02f0c913c56c51e68fc9d92cda3adc48535426` |
| `sco-xenix-386-devsys-2.3.0d-d5.img` | D5 | `e9e5d624f5dd0129ab4be0d2f59a22d4126dceed3144864a52365e4773811983` |
| `sco-xenix-386-devsys-2.3.0d-d6.img` | D6 | `26fbe53c299ce4a9181cbf9299c34f25d5f76a16c5988844d7c98891073eac24` |

All in `Media/Disks/`. Serial numbers and keys: the operating system's pair is the one PCjs
publishes for its own copy (`pcjs.org!`, `khrpljip`); the Development System's pair is the one in
the readme of its download (`sco005715`, `eyxtnkko`). The test sets the password `root!root` for
root, backup and sysadm (the installer wants at least five characters).

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat386` | type 4: 940 cylinders, 8 heads, 17 sectors (62 MB), for `sco-xenix-386-2.3.4-standard.img` and for the blank disk the installation uses | 1.44 MB | A: then C: (this BIOS has no setting for it) | - |
| `pcat486-cs4031` | type 4: 940 cylinders, 8 heads, 17 sectors (62 MB), for `sco-xenix-386-2.3.4-standard.img` | 1.44 MB | C:, A: (the BIOS's default) | - |

The plain 486 (`pcat486`) starts no OS today (see the index); its BIOS has no setup program.

## Setups

| Setup | Board | What differs |
|---|---|---|
| SCO Xenix 386 2.3.4 | `pcat386` | the installed disk `sco-xenix-386-2.3.4-standard.img` (type 4, 62 MB); standard cards |
| SCO Xenix 386 2.3.4 | `pcat486-cs4031` | the same disk, plus BIOS settings saved for it |
| SCO Xenix 386 2.3.4 - serial login on COM2 | `pcat386` | its own disk `sco-xenix-386-2.3.4-serial.img`: logins on COM1 and COM2, a user `guest`; see [Serial logins](#serial-logins) |

The first two setups share the one disk, so what one writes the other sees.

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

The finished disk is kept as `sco-xenix-386-2.3.4-standard.img` in `Media/HardDisks/`
(65 454 080 bytes, drive type 4: 940 x 8 x 17; SHA-256
`a2e6cddf85a9f13d923950cc2edca5691e2bd336f85c52a50f12e3ab8e8e055c`). A read-only backup is in
`Media/Backups/`.

```
retrocore-cli --machine pcat386
machine.mount hdd <a copy of sco-xenix-386-2.3.4-standard.img>
```

At `Boot :` press Enter; Ctrl+D at "give root password for system maintenance"; Enter keeps the
time; log in as `root` with `root!root`.

Serial terminal: see [Serial logins](#serial-logins). The older machine-level test of a login on
COM1 (`ScoXenix386_StandardDisk_LogsInOnASerialTerminal`) is red since 2026-11-21 (BUGS.md, "PC/AT
386, SCO Xenix 386 2.3.4: no login on COM1 after the modem dialer"); a modem on the line answers a call and the
caller logs in (`ScoXenix386_StandardDisk_AnswersACallOnTheModem_AndLogsIn`). The tests' own
remarks give the details.

## Serial logins

Xenix is a multi-user system: every serial port can carry its own login, and several people can
be logged in at once, one per port, beside the console.

**How to turn one on.** Log in as root on the console and type `enable tty2a` for COM2 (or
`enable tty1a` for COM1). That marks the line on in `/etc/ttys` and init starts a getty there
at once (SCO Xenix System Administrator's Guide, "Adding Terminals"; enable(C)). `disable tty2a`
turns it off again. `tty1a`/`tty2a` are COM1/COM2 without modem control (use these for a
terminal); `tty1A`/`tty2A` are the same ports with modem control (for a modem).

**Ports.** The `pcat386` has COM1 and COM2 on its standard cards; Xenix finds both at start
(`%serial 0x03F8 ... unit=0` and `%serial 0x02F8 ... unit=1`). The terminal tabs COM1 and COM2 in
the desktop app are those two ports. Terminal type: answer `ansi` (the default at root's
`TERM = (ansi)` question) or `vt100`; the tab is an ANSI/VT100 terminal. Speed: getty's default
entry, 9600 baud.

**COM1 and the modem dialer.** The kept disk's `/usr/lib/uucp/Devices` lists a Hayes 2400 modem
on COM1 ("ACU tty1A - 1200-2400 /usr/lib/uucp/dialHA24"), so getty on tty1a first runs the
modem dialer. For a terminal on COM1, take that line out:
`sed '/tty1A/d' /usr/lib/uucp/Devices > /tmp/Devices && cp /tmp/Devices /usr/lib/uucp/Devices`.
With the dialer in place a login on COM1 does not come today (BUGS.md, "PC/AT 386, SCO Xenix 386
2.3.4: no login on COM1 after the modem dialer").

**Several users.** The kept disk has only `root`. A second user for a quick try (no password,
Bourne shell): `echo 'guest::201:50:Guest:/tmp:/bin/sh' >> /etc/passwd`; for real use `mkuser`.
Then log in as root on one tab and as guest on the other; `who` lists both.

**Wait a moment at `login:`.** What is typed in the first second after getty shows `login:` is
thrown away (BUGS.md, "PC/AT 386, SCO Xenix 386 2.3.4: keys lost at the first login"); type your
name when the screen has settled.

**The setup.** "SCO Xenix 386 2.3.4 - serial login on COM2" (`pcat386`) starts
`sco-xenix-386-2.3.4-serial.img`: a copy of the kept disk with tty1a and tty2a enabled, the
modem line taken out of Devices and the user `guest` (no password) added, shut down cleanly with
`haltsys`. It was written by `PcAtXenix386SerialLoginTests.ScoXenix386_MakesTheSerialLoginDisk`,
which also writes `unittest-sco-xenix-386-2.3.4-serial.img` for the tests. Start it, open the
COM2 (or COM1) tab, press Enter and log in as `root` (`root!root`) or `guest`.

**What is tested** (desktop app host, terminal tabs; `RetroCore.Desktop.Tests`, Explicit):

| Test | What it proves |
|---|---|
| `PcAtXenix386SerialLoginTests.ScoXenix386_LogsInOnCom2_ThroughTheTerminalTab` | green 2026-11-21: `enable tty2a`, root logs in on the COM2 tab, `ls /` lists `xenix`, `who` shows `tty2a` |
| `PcAtXenix386SerialLoginTests.ScoXenix386_TwoUsersOnCom1AndCom2_AtTheSameTime` | green 2026-11-21: root on the COM1 tab and guest on the COM2 tab at once, each answers a sum, `who` lists `root tty1a` and `guest tty2a` |
| `PcAtXenix386SerialLoginTests.ScoXenix386_MakesTheSerialLoginDisk` | green 2026-11-21: writes the setup's disk, ends at "Press Any Key to Reboot" |

The COM2 test was shown to fail: with `disable tty2a` in place of `enable tty2a` the COM2 tab never
shows `login:`.

## The hard disk

Built by the install test on a blank 62 MB disk (drive type 4). A blank disk:
`machine.newdisk hdd xenix386.img --size 4`. The steps as the test types them:

1. N1 in A:, the blank disk as C:. `Boot :` Enter; "Please press <RETURN>" Enter.
2. Keyboard `1` (US). Hard disk controller `1` (the standard AT one). Continue `y`.
3. dkinit: `q` (keep the BIOS's drive values). fdisk: `2` (whole disk for Xenix), Enter, `q`.
4. Bad tracks: `q` (no scan), Enter for the default room. divvy: Enter (default swap), `n` (no
   separate /u), `n` (no manual changes).
5. Serial number `pcjs.org!`, activation key `khrpljip`.
6. "Press Any Key to Reboot": take N1 out first, then Enter.
7. From the hard disk: Enter at `Boot :`, B1 when asked. Root password twice. Time zone: not in
   North America `n`, `CET`, `-1`, no summer time `n`.
8. `1` (stop the installation here). Take B1 out, Enter.
9. Start again: Enter, Ctrl+D, Enter, log in as root.
10. `custom`, set `1` (Operating System): X1, option `1`, packages `ALL`, then X1 to X4 as asked;
    "only a root filesystem?" `y`; passwords for backup and sysadm; N1 and N2 as asked; the link
    kit's serial number and key (the same pair).
11. Option `6`, set `2` (Development System): D1, option `1`, packages `ALL`, then D1 to D6;
    serial `sco005715`, key `eyxtnkko`; curses choice `2`; N2 when asked; `q` to leave custom.
12. Proof: `cd /tmp; echo 'main(){printf("%d%c",6*7,10);}' > h.c; cc -o h h.c && ./h` prints 42.

The test throws its disk away; the kept standard disk came from an earlier run of these steps
(not verified that it matches byte for byte; a disk records the times it was written).

## Drivers

Serial terminal and modem: see "Try it yourself". Network: not tried.

## Known problems

- Keys can be lost at the first login (BUGS.md, "PC/AT 386, SCO Xenix 386 2.3.4: keys lost at
  the first login").
- On the plain 486 the kept disk stopped after its boot prompt (BUGS.md, "PC/AT 486, SCO Xenix
  386 from the hard disk stops after its boot prompt"); today that board does not start at all
  (BUGS.md, "PC/AT 486 with the Bochs BIOS does not boot").

## Pictures

The kept disk starting on the 386:

![Start-up](images/sco-xenix-386-2.3.4/standard-disk/01-start-up.png)
![Login](images/sco-xenix-386-2.3.4/standard-disk/02-login.png)
![root's shell](images/sco-xenix-386-2.3.4/standard-disk/03-root-shell.png)

The install:

![Boot prompt](images/sco-xenix-386-2.3.4/install/01-boot-prompt.png)
![Keyboard](images/sco-xenix-386-2.3.4/install/02-keyboard.png)
![fdisk](images/sco-xenix-386-2.3.4/install/03-fdisk.png)
![divvy, swap space](images/sco-xenix-386-2.3.4/install/04-divvy-swap.png)
![Serial number](images/sco-xenix-386-2.3.4/install/05-serial-number.png)
![Insert B1](images/sco-xenix-386-2.3.4/install/06-insert-b1.png)
![Run-time system installed](images/sco-xenix-386-2.3.4/install/07-run-time-system-installed.png)
![Login after the install](images/sco-xenix-386-2.3.4/install/08-login.png)
![custom](images/sco-xenix-386-2.3.4/install/09-custom.png)
![custom, packages](images/sco-xenix-386-2.3.4/install/10-custom-packages.png)
![Insert Development System D1](images/sco-xenix-386-2.3.4/install/11-insert-d1.png)
![Curses choice](images/sco-xenix-386-2.3.4/install/12-curses-choice.png)
![The C program prints 42](images/sco-xenix-386-2.3.4/install/13-c-program-runs.png)
