# Operating systems

Each system has its own page on GitHub with the files, their checksums, the BIOS settings and every step. The table says
what was seen working on this machine.

<!--only: pcat286-->
| System | Files | On this machine |
|---|---|---|
| [ELKS 0.9.2](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/elks-0.9.2.md), free | floppy | starts, log in as `root` |
| [MINIX 2.0.4](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/minix-2.0.4.md), free | floppy or hard disk | starts, log in as `root`. The floppy takes about 10 minutes to load: that is right for MINIX on a 6 MHz 286, which reads one sector each turn of the disk. Use the 386 (about a minute and a half) or the hard disk |
| FreeDOS 1.3, free | floppy `144m/x86BOOT.img` of [FD13-FloppyEdition.zip](https://www.ibiblio.org/pub/micro/pc-stuff/freedos/files/distributions/1.3/official/FD13-FloppyEdition.zip) | starts after about three minutes; the installation was not tried |
| [PC-DOS 3.30](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/pc-dos-3.30.md) | floppy or hard disk | starts |
| [QNX 2.15C and 2.21](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/qnx-2.md) | floppy | starts, log in as `qnx` |
| [SCO Xenix 286 2.1.3](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/sco-xenix-286-2.1.3.md) | floppies | installs on a hard disk |
<!--end-->
<!--only: pcat386-->
| System | Files | On this machine |
|---|---|---|
| [MINIX 2.0.4](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/minix-2.0.4.md), free | floppy or hard disk | starts, log in as `root` |
| [ELKS 0.9.2](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/elks-0.9.2.md), free | floppy | starts, log in as `root` |
| FreeDOS 1.3, free | floppy `144m/x86BOOT.img` of [FD13-FloppyEdition.zip](https://www.ibiblio.org/pub/micro/pc-stuff/freedos/files/distributions/1.3/official/FD13-FloppyEdition.zip) | starts; the installation was not tried |
| [Slackware Linux 3.3](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/slackware-3.3.md), free | floppies | installs on a hard disk; needs `ext-ram` = 15232 |
| [PC-DOS 3.30](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/pc-dos-3.30.md) | floppy or hard disk | starts |
| [QNX 2.15C and 2.21](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/qnx-2.md) | floppy | starts; 2.21 installs on a hard disk |
| [QNX 4.0 demo](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/qnx-4.0-demo.md) | floppy | starts to its desktop; needs `ext-ram` = 15232 |
| [SCO Xenix 386 2.3.4](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/sco-xenix-386-2.3.4.md) | floppies | installs on a hard disk |
<!--end-->
<!--only: pcat486-->
| System | Files | On this machine |
|---|---|---|
| [PC-DOS 3.30](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/pc-dos-3.30.md) | 360 KB floppy or hard disk | starts |
<!--end-->
<!--only: pcat486-cs4031-->
| System | Files | On this machine |
|---|---|---|
| [FreeBSD 2.2.8](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/freebsd-2.2.8.md), free | floppy and CD | installs on a hard disk |
| [NetBSD 1.3.3](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/netbsd-1.3.3.md), free | floppy | installs on a hard disk |
| [FreeDOS 1.3](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/freedos-1.3.md), free | floppy and CD | the installer starts, not tried further |
| [MINIX 2.0.4](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/minix-2.0.4.md) and [ELKS 0.9.2](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/elks-0.9.2.md), free | floppy | start, log in as `root` |
| [MS-DOS 6.22](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/ms-dos-6.22.md) | floppies | installed by hand |
| [Windows 3.11](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/windows-3.11.md) | floppies, on MS-DOS 6.22 | installed by hand; also with sound and at 1024 x 768 |
| [Windows 95](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/windows-95.md) | floppy and CD | installed by hand; also with sound and network |
| [OS/2 Warp 3](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/os2-warp3.md) | floppies and CD | installed by hand; also with sound |
| [NetWare 3.12](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/netware-3.12.md) | on MS-DOS 6.22 | installs on a second disk |
| [COHERENT 4.0.1](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/coherent-4.0.1.md) | floppies | installs on a hard disk |
| [SCO UNIX 3.2.0](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/sco-unix-3.2.0.md) | floppies | installs on a hard disk |
| [QNX 4.0 demo](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/qnx-4.0-demo.md) | floppy | starts to its desktop |
| [Quake](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/quake-shareware-1.01.md), [Duke Nukem 3D](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/duke-nukem-3d-shareware.md) | CD, on MS-DOS 6.22 | run |
<!--end-->

## A quick try

<!--only: pcat286-->
ELKS is one free floppy: download
[fd1440-minix.img](https://github.com/ghaerr/elks/releases/download/v0.9.2/fd1440-minix.img) into the floppy folder, then in
the console:

```
machine.create pcat286
machine.mount floppy "fd1440-minix.img"
machine.run
```

At `login:` type `root`. There is no password.
<!--end-->
<!--only: pcat386-->
MINIX is one free floppy: download
[combo-1440kB.img.gz](https://github.com/davidgiven/minix2/releases/download/v1/combo-1440kB.img.gz), unpack it into the
floppy folder, then in the console:

```
machine.create pcat386
machine.mount floppy "combo-1440kB.img"
machine.run
```

At the menu press `=`. At `login:` type `root`. There is no password.
<!--end-->
<!--only: pcat486-->
With a PC-DOS 3.30 floppy, in the console:

```
machine.create pcat486
machine.mount floppy "pcdos330.img"
machine.run
```

Press Enter at the questions for the date and the time. `A>` is there.
<!--end-->
<!--only: pcat486-cs4031-->
MINIX is one free floppy: download
[combo-1440kB.img.gz](https://github.com/davidgiven/minix2/releases/download/v1/combo-1440kB.img.gz), unpack it into the
floppy folder, then in the console:

```
machine.create pcat486-cs4031
machine.mount floppy "combo-1440kB.img"
machine.run
```

Set "Floppy Drive A:" to 1.44 MB in the [BIOS settings](start.md#the-bios-settings). At the menu of MINIX press `=`. At
`login:` type `root`. There is no password.
<!--end-->

## A login on a serial port

The tabs "COM1" and "COM2" are terminals on the two serial ports. MINIX (from the hard disk), Slackware, FreeBSD, NetBSD,
QNX 2.21 and SCO Xenix give a login there; the page of each system says how to turn it on.
