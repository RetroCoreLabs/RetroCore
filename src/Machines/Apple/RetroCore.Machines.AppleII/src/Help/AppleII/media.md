# Floppies and tapes

Put your files in these folders of the RetroCore data folder.

| What | Folder | Files |
|---|---|---|
| floppies | <!--=folder:Media/Disks-->`Machines/AppleII/Media/Disks`<!--/--> | `.dsk`, `.do`, `.po`, `.woz` |
| tapes | <!--=folder:Media/Tapes-->`Machines/AppleII/Media/Tapes`<!--/--> | `.wav`, `.cas` |

## DOS 3.3

Download `Apple_DOS_v3.3_1980_Apple.do` from the [Internet Archive](https://archive.org/details/appledos) into the floppy
folder. Then in the console:

```
machine.create appleii
machine.mount disk "Apple_DOS_v3.3_1980_Apple.do"
machine.run
```

Or start the machine, press "Disks" and put the floppy in: the machine starts from it by itself. After that a floppy can be
changed at any time, and the program goes on.

Type `CATALOG` for the list of files, `RUN NAME` to start a BASIC program, `BRUN NAME` for a machine code program.

The machine has one drive, and it cannot write: every floppy is write protected. It reads disks of 16
sectors only: older disks of 13 sectors need another ROM in the drive card.
