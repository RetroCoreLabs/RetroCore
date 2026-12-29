# Operating systems

All start from a floppy. Put the floppy in, start the machine and wait: the memory test comes first.

| System | Files | On this machine |
|---|---|---|
| [PC-DOS 3.30](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/pc-dos-3.30.md) | one 360 KB floppy | starts. Press Enter at the questions for the date and the time |
| [CP/M-86 1.10](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCXT/docs/cpm-86.md) | one 320 KB or 160 KB floppy | starts. It stops when a hard disk card is fitted |
| [QNX 2.15C](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/IbmPc/RetroCore.Machines.PCAT/docs/qnx-2.md) | 360 KB floppies | starts, log in as `qnx` |
| FreeDOS 1.3, free | the 720 KB floppy `720k/x86BOOT.img` of [FD13-FloppyEdition.zip](https://www.ibiblio.org/pub/micro/pc-stuff/freedos/files/distributions/1.3/official/FD13-FloppyEdition.zip) | starts after about three minutes; the installation was not tried |

In the console:

```
machine.create pcxt
machine.mount floppy "pcdos330.img"
machine.run
```

A 720 KB floppy needs the BIOS of 1986. The XT has no drive for 1.2 MB and 1.44 MB floppies.
