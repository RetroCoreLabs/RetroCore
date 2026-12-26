# Slackware 3.3

[Back to the index](README.md)

Slackware 3.3 (1997) is one of the oldest Linux distributions, here with the Linux 2.0.30
kernel. It needs a 386 or later. Free software.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (Linux 2.0 needs a 386) | |
| 386 | green: root shell from the boot and root floppies; a full install from floppies onto the IDE disk, which then starts by itself to a root shell | `PcAtOtherOsBootTests.Slackware33_On386_BootsToLoginAndRootGetsAShell`, `PcAtOtherOsBootTests.Slackware33_On386_InstallsOnTheHardDiskAndBootsFromIt` |
| 386, network | green: from the installed hard disk, the NE2000 driver module finds the card and `ping` gets three replies from the test gateway | `PcAtNe2000OsTests.Slackware33_HardDisk_Ne2000_PingsTheTestGateway_On386` |
| 386, serial logins | green: logins on COM1 and COM2 through the desktop app's terminal tabs, two users at once | `PcAtSlackware33SerialLoginTests.Slackware33_LogsInOnCom2_ThroughTheTerminalTab`, `PcAtSlackware33SerialLoginTests.Slackware33_TwoUsersOnCom1AndCom2_AtTheSameTime` |
| 486 plain | red: the Bochs BIOS does not start (see the index) | `PcAtOtherOsBootTests.Slackware33_On486_BootsToLoginAndRootGetsAShell` |
| 486 CS4031 | green: root shell from floppies | `PcAtOtherOsBootTests.Slackware33_OnAmi486Board_BootsToLoginAndRootGetsAShell` |

Run for these pictures on 2026-11-18: `Slackware33_On386_BootsToLoginAndRootGetsAShell` and
`Slackware33_On386_InstallsOnTheHardDiskAndBootsFromIt` (the install runs for about half an
hour); the network picture by `Slackware33_HardDisk_Ne2000_PingsTheTestGateway_On386`, passed
2026-11-18 (about 6 minutes).

## Media

Official download: the Slackware 3.3 tree on the kernel.org mirror,
<https://mirrors.edge.kernel.org/slackware/slackware-3.3/> (checked 2026-11-18: it lists
`bootdsks.144`, `rootdsks` and `slakware`). The floppies are made from it:

- Boot floppy: `bootdsks.144/bare.i`, padded with zero bytes to 1 474 560 bytes.
- Network boot floppy: `bootdsks.144/net.i`, padded the same way.
- Root floppy: `rootdsks/color.gz`, kept packed (the kernel unpacks it into a RAM disk), padded
  the same way.
- A1 to A9 (only for the install): the mirror has folders `slakware/a1/` to `a9/`, not disk
  images. Make an empty DOS-formatted 1.44 MB floppy image for each and copy the folder's files
  onto it, for example on Linux `mkfs.fat -F 12 -C slackware-3.3-a1.img 1440` then
  `mcopy -i slackware-3.3-a1.img a1/* ::`. mkfs writes a random volume serial number, so your
  images will not match the checksums below; the files on them will.
- N6 (only for the network test): the same for the folder `slakware/n6/`. Its one package,
  `tcpip.tgz`, has `ifconfig`, `route`, `ping` and `telnet`; the A series has none of them.

| File | Folder | SHA-256 |
|---|---|---|
| `slackware-3.3-boot-bare.img` | `Media/Disks/` | `816fde5727b26571441818b57852a38536854c929e04cf9ad54af9938f236ad4` |
| `slackware-3.3-boot-net.img` | `Media/Disks/` | `d63cd609efbecd850860a60c4ba232f73de19e4a07f1da755ecd1050caa59533` |
| `slackware-3.3-root-color.img` | `Media/Disks/` | `f7395907564e3420e1a098e4d3cc3d67c6847cd938abeb415e3b6409e7c5da2c` |
| `slackware-3.3-a1.img` | `Media/Disks/` | `6ebb0a06455f7ea8ad30a4d98cb317e572add7a162b3a075fe062227e3f0cc8f` |
| `slackware-3.3-a2.img` | `Media/Disks/` | `b218ff36ab381e7517560ae8b5ae73ad8a49f8032ba4a3d443349c74ac1cc857` |
| `slackware-3.3-a3.img` | `Media/Disks/` | `1f552951794f2d14c7d73d37f27b8ab4e38218e7d5673ede3a0aa508cb1e1bba` |
| `slackware-3.3-a4.img` | `Media/Disks/` | `3b8ba17477b62aad91e28619f1f8446755904d7b15abc199a5a44aee01241737` |
| `slackware-3.3-a5.img` | `Media/Disks/` | `8d9988a915af15aa5885d2da23b4714418dc6cefa74e5feccebbee63e97ecdf4` |
| `slackware-3.3-a6.img` | `Media/Disks/` | `44458dc20bd75e5a11c92c5aa30f81fb67bcef3b992a1609d52ac28c02fce70b` |
| `slackware-3.3-a7.img` | `Media/Disks/` | `77c28e17a06e958d96ea1d64c515961700ef266ecb5d32ffa822cf5a5441be20` |
| `slackware-3.3-a8.img` | `Media/Disks/` | `90acd0f5470be2de9cf30c25c57e0244e488a12412b3c480884b90277cba8af5` |
| `slackware-3.3-a9.img` | `Media/Disks/` | `f0e732b175e4b99f52966f75003eb1493d765b7339bd44662063d96ed07a7086` |
| `slackware-3.3-n6.img` | `Media/Disks/` | `b8cfbfc4c6c58298a311be5e1dd90052aa4adf6cf5fca74f9dc07d23cf6166f8` |

Every image is 1 474 560 bytes. The media folder also has `slackware-3.3-a-series-SOURCE.txt`,
`slackware-3.3-n6-SOURCE.txt` and `slackware-3.3-boot-net-SOURCE.txt` with the checksum of
every file copied from the mirror (`n6/tcpip.tgz`:
`3fbd8e3ebd263c228e3f5bc743a8145aed7af2354cce283d09163c61c84b0ef1`).

The online media list cannot mount these from the catalogue (BUGS.md, "Online media: the
Slackware 3.3 boot and root floppies cannot be mounted from the catalogue"): make them by hand.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat386` | type 28: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `slackware-3.3-installed.img` and for the blank disk the installation uses | 1.44 MB | A: then C: (this BIOS has no setting for it) | `--ext-ram=15232` |
| `pcat486-cs4031` | Not Installed (the tests start Slackware from floppies only on this board) | 1.44 MB | C:, A: (the BIOS's default); with no hard disk the BIOS starts from A: | - |

The plain 486 (`pcat486`) starts no OS today (see the index); its BIOS has no setup program.

## Setups

| Setup | Board | What differs |
|---|---|---|
| Slackware 3.3 - floppies | `pcat386` | the boot floppy (bare.i) in A:, the colour root disk in B:; 16 MB (`--ext-ram=15232`) |
| Slackware 3.3 - hard disk | `pcat386` | the installed disk `slackware-3.3-installed.img` (type 28, 68 MB); 16 MB |
| Slackware 3.3 - serial login on COM2 | `pcat386` | `slackware-3.3-serial.img`: the installed disk with logins on COM1 and COM2 and a user `tester` (no password); 16 MB |
| Slackware 3.3 - floppies | `pcat486-cs4031` | the same two floppies; the board's own 16 MB |

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

The root floppy is unpacked into memory, so give the board 15 232 KB above 1 MB:

```
retrocore-cli --machine pcat386 --machine-args "--ext-ram=15232"
machine.mount floppy slackware-3.3-boot-bare.img
```

1. At `boot:` press Enter.
2. At "VFS: Insert root floppy" put the root floppy in, `machine.mount floppy slackware-3.3-root-color.img`, and press Enter.
3. At `slackware login:` type `root` (no password).

## Serial logins

Linux is a multi-user system: every serial port can carry its own login, and several people can
be logged in at once, one per port, beside the six text consoles.

**How to turn one on.** init starts a login program for each `respawn` line of `/etc/inittab`
in the current run level, and starts it again when the user logs out; `init q` makes init read
the file again (inittab(5), init(8)). The installed disk's inittab already has the two serial
lines, commented out:

```
#s1:12345:respawn:/sbin/agetty 19200 ttyS0 vt100
#s2:12345:respawn:/sbin/agetty 19200 ttyS1 vt100
```

Log in as root on the console, take the `#` off the line for the port (`s2` is COM2) and type
`init q`. In one go: `sed 's/^#s2:/s2:/' /etc/inittab > /tmp/inittab && cp /tmp/inittab /etc/inittab && init q`.

**Ports.** `ttyS0` is COM1 and `ttyS1` is COM2; the `pcat386` has both on its standard cards,
and the terminal tabs COM1 and COM2 in the desktop app are those two ports. Terminal type: the
line says `vt100`, which the tab understands. Speed: 19200 baud, from the line.

**Several users.** The installed disk has only `root` (no password). Slackware 3.3 keeps the
passwords in `/etc/shadow`, so a second user needs a line in both files. The disk already has a locked user `guest`, so pick another name. For a quick try
(no password, Bourne shell):
`echo 'tester:x:201:100:Tester:/tmp:/bin/sh' >> /etc/passwd && echo 'tester::10000:0:99999:7:::' >> /etc/shadow`;
for real use `adduser`. Then log in as root on one tab and as tester on the other; `who` lists
both.

**The setup.** "Slackware 3.3 - serial login on COM2" (`pcat386`) starts
`slackware-3.3-serial.img`: a copy of the installed disk with the `s1` and `s2` lines turned on
and the user `tester` added, shut down cleanly with `halt`. It was written by
`PcAtSlackware33SerialLoginTests.Slackware33_MakesTheSerialLoginDisk`, which also writes
`unittest-slackware-3.3-serial.img` for the tests. Start it, open the COM2 (or COM1) tab, press
Enter and log in as `root` or `tester`.

**What is tested** (desktop app host, terminal tabs; `RetroCore.Desktop.Tests`, Explicit):

| Test | What it proves |
|---|---|
| `PcAtSlackware33SerialLoginTests.Slackware33_LogsInOnCom2_ThroughTheTerminalTab` | green 2026-11-21: the `s2` line on, root logs in on the COM2 tab, `ls /` lists `vmlinuz`, `who` shows `ttyS1` |
| `PcAtSlackware33SerialLoginTests.Slackware33_TwoUsersOnCom1AndCom2_AtTheSameTime` | green 2026-11-21: root on the COM1 tab and tester on the COM2 tab at once, each answers a sum, `who` lists `root ttyS0` and `tester ttyS1` |
| `PcAtSlackware33SerialLoginTests.Slackware33_MakesTheSerialLoginDisk` | green 2026-11-21: writes the setup's disk, ends at "System halted" |

The COM2 test was shown to fail: with only the `s1` line turned on in place of `s2`, the COM2 tab
never shows `login:`.

## The hard disk

Built by the test `Slackware33_On386_InstallsOnTheHardDiskAndBootsFromIt`, which keeps the
result as `slackware-3.3-installed.img` in `Media/HardDisks/` (71 303 168 bytes; the run of
2026-11-18, 55 minutes, gave SHA-256
`ba6c99bcf17345d476b1aa7404fc7946a927d07a521ed8daab0e0a2045e8d2ec`; another run gives other bytes,
because the disk records times). To start it yourself: `machine.mount hdd <a copy of it>` on the
386 board with `--ext-ram=15232`, no floppy; log in as root at `darkstar login:`. The disk is 1024 cylinders x 8
heads x 17 sectors (68 MB): exactly the drive type the BIOS picks for that size; the machine
never grows an image, so a smaller file fails partway through. The steps, as the test types
them (found first in a hand session on 2026-11-06):

1. Start from the boot and root floppies and log in as root (above).
2. `echo -e "\033[9;0]"` (stops the screen going blank while the packages install), then
   `fdisk /dev/hda`: `n`, `p`, `1`, first cylinder `1`, last cylinder `1024`, `w`.
3. `setup`. In the menu: `t` (TARGET), Enter for /dev/hda1, Enter to format it, Enter for the
   inode density, Enter to go on to SOURCE.
4. SOURCE: `2` (install from floppy disks), Enter for the first drive, Enter to go on.
5. SERIES SELECTION: Enter (the default, the A series), Enter to go on to INSTALL.
6. SELECT PROMPTING MODE: Down five times to NONE, Enter, Enter to confirm.
7. Put in A1 to A9 as each is asked for (`machine.mount floppy slackware-3.3-a1.img`, ...).
8. INSTALL LINUX KERNEL: Enter; "INSERT INSTALLATION BOOTDISK": the boot floppy, Enter.
9. CONFIGURE YOUR SYSTEM: Enter; MAKE BOOTDISK: `c` (skip); modem, mouse, CD-ROM, fonts: Tab
   then Enter (no) for each.
10. LILO: Enter, Enter (no append line), Enter (master boot record), Enter (no delay), `l`,
    `/dev/hda1`, `Linux`, `i` (install).
11. TIMEZONE: Enter. SETUP COMPLETE: Enter. Back in the menu: `e` (exit).
12. `umount /mnt; sync`, take the floppy out and reset. LILO starts Linux from the hard disk;
    log in as root at `darkstar login:`. `mount` shows `/dev/hda1 on / type ext2 (rw)`.

## Drivers

**Network (NE2000), green.** The installed hard disk has the kernel of the `bare.i` floppy, which
has no network card driver built in, and none of the network programs. What the test does, on
the 386 with the default NE2000 (300h, IRQ 2, which is IRQ 9 on the AT):

1. Start the installed disk and log in as root at `darkstar login:`.
2. `modprobe ne io=0x300 irq=9` loads the driver (`/lib/modules/2.0.30/net/ne.o`, from the A
   series `modules` package). It prints `eth0: NE2000 found at 0x300, using IRQ 9.`
3. Put disk N6 in A: and install the TCP/IP programs:
   `mount -t msdos /dev/fd0 /mnt; installpkg /mnt/tcpip.tgz; umount /mnt`.
4. `ifconfig eth0 10.0.2.15 netmask 255.255.255.0 up`, then
   `route add -net 10.0.2.0 netmask 255.255.255.0 eth0` (Linux 2.0's `ifconfig` does not add
   the route to the local network; without it the next command answers "SIOCADDRT: Network is
   unreachable"), then `route add default gw 10.0.2.2`.
5. `ping -c 3 10.0.2.2`: "3 packets transmitted, 3 packets received, 0% packet loss".

The test gateway answers ARP and ping for 10.0.2.2 inside the test; with `retrocore-cli` you
need a host network instead. The `net.i` boot floppy has the NE2000 driver built in and finds the
card the same way, but its root floppy has no `ping`.

## Known problems

- The plain 486 does not start (BUGS.md, "PC/AT 486 with the Bochs BIOS does not boot").

## Pictures

From the floppies:

![boot:](images/slackware-3.3/01-boot-prompt.png)
![The kernel asks for the root floppy](images/slackware-3.3/02-insert-root-floppy.png)
![slackware login:](images/slackware-3.3/03-login.png)
![root's shell](images/slackware-3.3/04-root-shell.png)

The install onto the hard disk:

![fdisk](images/slackware-3.3/install/01-fdisk.png)
![The setup menu](images/slackware-3.3/install/02-setup-menu.png)
![Format the partition](images/slackware-3.3/install/03-format-partition.png)
![Install from floppy disks](images/slackware-3.3/install/04-source-floppies.png)
![Series selection](images/slackware-3.3/install/05-series-selection.png)
![Prompting mode](images/slackware-3.3/install/06-prompting-mode.png)
![Insert disk a1](images/slackware-3.3/install/07-insert-disk-a1.png)
![LILO](images/slackware-3.3/install/08-lilo.png)
![Setup complete](images/slackware-3.3/install/09-setup-complete.png)
![Login from the hard disk](images/slackware-3.3/install/10-login-from-hard-disk.png)
![The root file system is the hard disk](images/slackware-3.3/install/11-root-on-hard-disk.png)

The network, from the installed hard disk:

![ping gets three replies from the test gateway](images/slackware-3.3/05-ne2000-ping.png)
