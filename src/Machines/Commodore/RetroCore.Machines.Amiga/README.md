# RetroCore.Machines.Amiga

**First start:** [the machine's help](src/Help/Amiga/about.md) has the Kickstart ROM, floppies, hard disks. In the program:
`machine.help amiga500`.

Four machines, all PAL. They share everything but the processor, two of the three custom chips and the memory map.

- **Amiga 1200** (`amiga1200`): MC68EC020 at 14.18758 MHz, 2 MB chip memory, advanced chip set (Alice, Lisa, Paula),
  IDE port. See "Amiga 1200" below.
- **Amiga 3000** (`amiga3000`): MC68030 and MC68882 at 25 MHz, 2 MB chip memory, 16 MB fast memory, enhanced chip set,
  SCSI port for disks, tapes and CDs, battery clock. See "Amiga 3000" below.
- **Amiga 4000/030** (`amiga4000`): MC68EC030 at 25 MHz, 2 MB chip memory, 16 MB fast memory, the same chips as the
  Amiga 1200, IDE port, battery clock. See "Amiga 4000/030" below.
- **Amiga 500** (`amiga500`): described first.

## Amiga 500

MC68000 at 7.09379 MHz, 512 KB chip memory, up to 1.5 MB slow memory,
original chip set (Agnus, Denise, Paula), two 8520 CIAs. One to four floppy drives, keyboard, mouse,
joystick, sound, and two hard disk units that can be fitted: the A590 (SCSI) and an IDE port.

### Kickstart

The machine holds no ROM. Put a Kickstart file (256 KB or 512 KB) in the `ROMs` folder of the
machine's data folder. Kickstart 1.0, 1.1, 1.2, 1.3,
2.04, 3.1 and 3.1.4 are known by their checksum, under any file name, and can be chosen with for
example `--rom=1.3`. With no choice the machine takes `kickstart.rom`, and without that file the first
of 3.1, 3.1.4, 1.3, 2.04, 1.2, 1.1, 1.0 that is in the folder. 3.1.4 needs `icon.library` from a disk: with
it, put the Install3.1.4 disk in a second drive (`--floppy-drives=2`) beside the Workbench disk.

Workbench has been started from floppy with Kickstart 1.3, 2.04, 3.1 and 3.1.4.

### Options

| Option | What |
|---|---|
| `--rom=1.3` | Which Kickstart |
| `--slowram=0`, `512`, `1024`, `1536` | Memory in the trapdoor, in KB |
| `--clock=off` | Leaves out the battery clock |
| `--floppy-drives=1` to `4` | DF0 to DF3 |
| `--a590=on` | A590 SCSI hard disk unit; it needs its boot ROM (`a590.rom`) to start from disk |
| `--a590ram=0`, `512`, `1024`, `2048` | Memory in the A590, in KB |
| `--ide=on` | IDE port, for Kickstart 3.1.4 |
| `--keyboard=us`, `gb`, `no`, `dk`, `se` | Which keyboard the on-screen keyboard shows |

Floppy images (`.adf`, 880 KB) go in `Disks`, hard disk images in `HardDisks`. The hard disk drives show
up only when the A590 or the IDE port is fitted.

### Memory

| Address | What |
|---|---|
| `$000000-$1FFFFF` | Chip memory, repeated; the ROM while the overlay is on |
| `$A00000-$BFFFFF` | CIA-A and CIA-B |
| `$C00000-$D7FFFF` | Slow memory (`--slowram=0`, `512`, `1024` or `1536` KB); chip registers where there is none |
| `$DC0000-$DCFFFF` | Battery clock, on the odd bytes |
| `$DA0000-$DBFFFF`, `$DD0000-$DEFFFF` | IDE port, when fitted |
| `$DE0000-$DFFFFF` | Chip registers |
| `$E80000-$EFFFFF` | Where a card in the expansion slot shows itself |
| `$F80000-$FFFFFF` | Kickstart |

### Battery clock

The clock of the A501 memory card (OKI MSM6242B). It starts from the time of the computer RetroCore runs on.
A program can set it to another time; the difference is kept in the `Nvram` folder of the machine's setup.
The Workbench 1.3 disk reads it at the start with `SetClock load`; `SetClock save` sets it.

**One disk file is for one RetroCore window at a time.** A second window starts without the disk and says so in the red
line at the top. Close the first window, or mount the disk read-only in the second one.
**On macOS the second window is not stopped**: both write their own changes, and the disk is damaged.

## Amiga 1200

| Address | What |
|---|---|
| `$000000-$1FFFFF` | Chip memory; the ROM until the first write to CIA-A |
| `$200000-$9FFFFF` | Fast memory of a card in the trapdoor (`--fastram=0`, `1024`, `2048`, `4096`, `6144` or `8192` KB), or more chip memory (`--chipram=4096` or `8192` KB) |
| `$A80000-$B7FFFF`, `$E00000-$E7FFFF` | Kickstart, seen again |
| `$BF0000-$BFFFFF` | CIA-A and CIA-B |
| `$D80000-$DEFFFF` | Gayle: IDE port at `$DA0000-$DBFFFF`, its number at `$DE1000` |
| `$DF0000-$DFFFFF` | Chip registers |
| `$E80000-$EFFFFF` | Where a card in the expansion slot shows itself |
| `$F80000-$FFFFFF` | Kickstart |

Kickstart 3.0, 3.1 and 3.1.4 for the A1200 are known by their checksum, under any file name: `--rom=3.0`. With no
choice the machine takes `kick-a1200.rom`, and without that file the first of 3.1, 3.0, 3.1.4 in the folder. The options
are `--rom`, `--chipram`, `--fastram`, `--cpucard`, `--fpu`, `--floppy-drives`, `--cdrom` and `--keyboard`. The IDE port is always there, and there is no battery clock.

### Processor card

`--cpucard=blizzard1230-16` puts a Blizzard 1230 IV (1995) in the trapdoor: a 68030 with its MMU at 50 MHz, and memory
of its own. The number is the memory in MB: 1, 2, 4, 8, 16, 32, 64 or 128. `--cpucard=none` takes the card out. The card
takes the place of `--fastram`; the two together are refused.

- The card needs its own ROM, `blizzard-1230-iv.rom` (32,768 bytes), in the `ROMs` folder.
- Its memory lies round `$48000000`, half below and half above: 128 MB is `$44000000-$4BFFFFFF`.
- Hold the key `2` while the machine starts to switch the card off, for old programs. The 68EC020 then runs, without the
  card's memory. Power off brings the card back, and so do Ctrl and both Amiga keys held for more than 10 seconds.
- `--fpu=68882` puts a floating point chip in the socket of either card, which was sold empty.
- Not there: the battery clock and the SCSI kit.

`--cpucard=blizzard1230iii-32` puts the older Blizzard 1230 III (1995) in its place, with 4, 8, 16 or 32 MB: the same
processor, and memory round `$1E000000`, below 1 GB, where Amiga Unix can use it.

- It works with the normal Kickstart and without a ROM file of its own: a small program written for RetroCore puts
  Kickstart in the last 512 KB of the card's memory, where it is read faster, and gives the rest to the system. With the card's
  own ROM in the `ROMs` folder as `blizzard-1230-iii.rom` (16, 32 or 64 KB) that is used instead. No copy of it was at
  hand, so this has not been tried.
- The addresses have not been seen on a real card. Holding the key `2` does nothing here.
- How long either card waits for the main board and for its own memory is an assumption. No source for it was found.

A folder of the host can be a disk (`PC0:`): `machine.mount folder <path>`, then a reset. Archives (`.lha`, `.lzh`, `.lzx`) in it are
shown as open drawers. The folder is never written to: changes go to `Saves` in the machine's home. It is a made-up
Zorro II card with a driver in its ROM; the code is in `src/Folders`.

Workbench 3.0 and 3.1 start from floppy, and Workbench 3.1 has been installed on a hard disk image with its own install
program and starts from it.

### Screen modes

The picture has the size of the mode that a program chooses, on the Amiga 1200 and the 4000. Border included:

| Mode | Dots and lines of the screen | Picture | Pictures a second |
|---|---|---|---|
| PAL, high resolution, interlaced or not | 640 x 512, 640 x 256 | 752 x 572 | 50 |
| PAL, super high resolution | 1280 x 512, 1280 x 256 | 1504 x 572 | 50 |
| NTSC | 640 x 400, 640 x 200 | 752 x 482 | 59 |
| Multiscan Productivity | 640 x 480 without flicker | 720 x 481 | 57 |
| DblPAL | 640 x 512 without flicker | 784 x 551 | 48 |
| Euro72 | 640 x 400 without flicker | 720 x 401 | 68 |
| Super72 | 800 x 600 interlaced, 800 x 300 | 976 x 614 | 70 |

Workbench only offers a mode whose monitor driver is in `Devs/Monitors`. The drivers are on the Storage disk of Workbench
3.0 and 3.1, in the drawer `Monitors`: drag for example `Multiscan` and its icon to `Devs/Monitors`, start the machine
again, and choose the mode with the program `ScreenMode` in the drawer `Prefs`. A picture larger than the window is shown
smaller; make the window larger to see every dot of the 1280 modes.

Kickstart 3.0 and 3.1 read an IDE disk by cylinder, head and sector. A disk image made elsewhere should be a
multiple of 516,096 bytes (16 heads of 63 sectors); what is above that cannot be read.

## Amiga 3000

| Address | What |
|---|---|
| `$000000-$1FFFFF` | Chip memory; the ROM for as long as port A of CIA-A says so |
| `$BF0000-$BFFFFF` | CIA-A and CIA-B |
| `$C00000-$CFFFFF`, `$DF0000-$DFFFFF` | Chip registers |
| `$DC0000-$DC7FFF` | Battery clock, a Ricoh RP5C01A |
| `$DD0000-$DD3FFF` | SDMAC, with the WD33C93 SCSI chip behind it |
| `$DE0000-$DE7FFF` | Registers of Fat Gary and RAMSEY |
| `$E80000-$EFFFFF` | Where a card in an expansion slot shows itself |
| `$F80000-$FFFFFF` | Kickstart |
| up to `$07FFFFFF` | Fast memory of the board, which grows down from there |

Kickstart 2.04 (37.175), 3.1 (40.55 and 40.68) and 3.1.4 for the A3000 are known by their checksum. The usual file is
`kick-a3000.rom`. The options are `--rom`, `--fastram`, `--floppy-drives`, `--a2065`, `--net` and `--keyboard`, as on the Amiga 4000.
The MMU and the floating point chip are always there.

The SCSI port has the addresses 0 to 6. A disk is usually at 6. A tape and a CD are mounted with their type:

```
machine.mount scsi disk.hdf --unit 6
machine.mount scsi index.tape --unit 4 --type tape
machine.mount scsi disc.iso --unit 2 --type cdrom
```

A tape is a `.tap` file, or a folder with one file for each file of the tape and a list of them named `index.tape`.

**Commodore's own Unix.** Amiga Unix 2.1 (System V Release 4) installs from its two floppies and its tape:

1. Kickstart 2.04 (`--rom=2.04`), an empty disk image at SCSI address 6 (450 MB holds everything on the tape), the tape at 4,
   and the boot floppy in DF0.
2. Put in the root floppy when it is asked for, choose the keyboard, and type `install`.
3. Say how the disk is divided and what to install. "Everything on the tape" (297 MB) takes a little over two hours of the
   Amiga's own time, the standard set (67 MB) less.
4. When it says that the system is halted, take out the floppy and reset. The first start asks for a name, the time zone, the
   date and passwords, and then shows the login.

Stop it with `shutdown -y -g0 -i0` before the machine is switched off.

## Amiga 4000/030

| Address | What |
|---|---|
| `$000000-$1FFFFF` | Chip memory; the ROM for as long as port A of CIA-A says so |
| `$BF0000-$BFFFFF` | CIA-A and CIA-B |
| `$C00000-$CFFFFF`, `$DF0000-$DFFFFF` | Chip registers |
| `$DC0000-$DC7FFF` | Battery clock, a Ricoh RP5C01A |
| `$DD2020`, `$DD3020` | IDE port and its interrupt flag |
| `$DE0000-$DE7FFF` | Registers of Fat Gary and RAMSEY |
| `$E80000-$EFFFFF` | Where a card in an expansion slot shows itself |
| `$F80000-$FFFFFF` | Kickstart |
| up to `$07FFFFFF` | Fast memory of the board, which grows down from there |

Kickstart 3.0 (39.106), 3.1 (40.68 and 40.70) and 3.1.4 for the A4000 are known by their checksum. The usual file is
`kick-a4000.rom`. The Kickstart of the A1200 is another one. The options are `--rom`, `--floppy-drives`, `--keyboard` and:

- `--cpu=68ec030`, `68030`, `68040` or `68060`: the machine was sold with a 68EC030, which has no MMU. `68030` puts in the
  processor with its MMU, at the same 25 MHz. `68040` and `68060` have the MMU and the floating point unit inside, so `--fpu`
  is not used with them. The 68040 runs at 25 MHz and the 68060 at 50 MHz, with the same board memory. The 68060 starts with its floating point unit switched off, after power on,
  after a reset and after the RESET instruction: Kickstart 3.1 knows nothing of the 68060 and does not get to its first task
  with the unit on. A system made for the 68060 switches it on (Unix does).
  Workbench 3.1 restarts without end on the 68060, as on a real machine: Commodore's `68040.library` on its disk
  uses an instruction the 68060 lacks. Use Workbench 3.1.4, or rename the library on the disk.
- `--fpu=none` or `68882`: the floating point chip in the socket beside the processor. The socket was empty in the shop.
- `--cdrom=on`: a CD drive (ATAPI) as slave on the IDE cable, for `.iso` and `.cue` images. It takes the place of the second
  hard disk. The Amiga 1200 has the same option. Kickstart does not start from it.
- `--a2065=on`: Commodore's A2065 Ethernet card in a Zorro II slot. `--net=nat` connects it to the router built into RetroCore,
  which needs no set-up on the host: the Amiga gets the address 10.0.2.15 by DHCP and reaches the internet. The other values of
  `net` and `--net-device` connect it to a real network or to other machines. `--net-forward=tcp:2323:23` passes port 2323 of
  the host on to port 23 of the Amiga. The last three bytes of the card's Ethernet address are random, and stay the same for the machine.
- `--fastram=0`, `1024`, `2048`, `4096`, `8192` or `16384` KB. 16 MB is the most the board takes, and the usual size here.

A folder of the host can be a disk, and the [screen modes](#screen-modes) are the same, as on the Amiga 1200.

### Unix

Amiga Unix (System V Release 4) starts from the IDE port with the ready disk "68030, IDE" of
[amigaux.org](https://amigaux.org/), version 1.1.6. It needs the MMU and the floating point chip:

```
--cpu=68030 --fpu=68882
```

![Amiga Unix starts, root logs in, and the X desktop opens with a terminal, a clock, a calculator and a turning solid](../../../docs/images/readme/amiga-unix.gif)

- Seen running with Kickstart 3.1 and 16 MB: login, the C compiler and the X window system (`startx`). With Kickstart 3.1.4
  and 8 MB it was started to its first question.
- Network: add `--a2065=on --net=nat`. Unix finds the card by itself, as `aen0`, asks for an address at the start, and
  `apkg update` fetches the package list from the internet. With `--net-forward=tcp:2323:23` a telnet program on the host gets
  the login question of the Amiga on port 2323 (`root` may log in on the Amiga's own screen only).
- With `--cpu=68040` or `--cpu=68060` take the ready disk for the 68040 and 68060 (the one with `k46` in its name) and no
  `--fpu`. Seen on both with Kickstart 3.1 and 16 MB: the first set-up, login, `uname`, `df`, `ps`, awk with `exp`, `sin`,
  `log` and `atan2` right to 16 decimals, and the halt. These two processors leave a part of their floating point
  instructions to Unix, which has the software for it.
- Unix writes to its disk. Halt it with `init 0` before the machine is switched off, as on the real one.
- The first start asks some questions and then works for a long time before it shows the login.
- On an Amiga 1200 with the Blizzard 1230 IV its loader stops with "no fast memory below 0x40000000": the memory of that
  card is above. The makers list the card as not supported. With the Blizzard 1230 III it works,
  seen from the first set-up to login and `init 0`:
  `--cpucard=blizzard1230iii-32 --fpu=68882`, the same IDE disk and Kickstart 3.1.

**From the install CD.** Give the machine a CD drive (`--cdrom=on`), an empty disk image of 200 MB or more on the IDE port, the
first of the two boot floppies of amigaux.org in DF0 and the CD in its drive. The program asks for the second floppy, and
then for the disk.
At its first look it may not find the CD: press RETURN, and answer the question again. When it is done, take the floppy and the
CD out and reset the machine.
On the Amiga 3000 the CD drive is a unit on the SCSI bus (address 2) and the disk is unit 6. With Kickstart 2.04, `--fastram=16384` and
a disk image of 900 MB the install ran through, and Unix started from that disk to the login.

Not there: high density floppies (the drive reads 880 KB disks) and Zorro III cards. The burst and
page modes of RAMSEY are not counted: each long from the fast memory takes the five clocks of its plain cycle. How long
the processor waits for the chip memory and the ROM is an assumption. No source for it was found.
