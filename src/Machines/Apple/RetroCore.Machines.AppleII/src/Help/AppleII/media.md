# Floppies and tapes

Put your files in these folders of the RetroCore data folder.

| What | Folder | Files |
|---|---|---|
| floppies | <!--=folder:Media/Disks-->`Machines/AppleII/Media/Disks`<!--/--> | `.dsk`, `.do`, `.po`, `.woz` |
| hard disks, for the [SCSI card](cards.md) | <!--=folder:Media/HardDisks-->`Machines/AppleII/Media/HardDisks`<!--/--> | `.hdv`, `.po`, `.img`, `.hda` |
| tapes | <!--=folder:Media/Tapes-->`Machines/AppleII/Media/Tapes`<!--/--> | `.wav`, `.cas` |

## DOS 3.3

Download `Apple_DOS_v3.3_1980_Apple.do` from the [Internet Archive](https://archive.org/details/appledos) into the floppy
folder. Then in the console:

```
machine.create appleiiplus
machine.mount disk "Apple_DOS_v3.3_1980_Apple.do"
machine.run
```

Or start the machine, press "Disks" and put the floppy in: the machine starts from it by itself. After that a floppy can be
changed at any time, and the program goes on.

Type `CATALOG` for the list of files, `RUN NAME` to start a BASIC program, `BRUN NAME` for a machine code program.

## Two drives, and writing

There are two drives. For the second one:

```
machine.mount disk "MYDISK.dsk" --unit 1
```

DOS uses it when a command ends with `,D2`: `CATALOG,D2`.

What a program writes on a floppy goes into the file at once. Put a floppy in read-only to keep its file as it is: the
machine then finds it write protected. Keep a copy of a disk you care about.

- `INIT HELLO` makes an empty disk of the one in the drive, and everything on it is gone. It also works on a file of 143,360
  zero bytes.
- A `.dsk`, `.do` or `.po` file holds 16 sectors on each of 35 tracks, and nothing else. A program that makes another format
  needs a `.woz` file.
- The volume number of a disk is not in such a file. It is always 254.
- Disks of 13 sectors, older than DOS 3.3, need another ROM in the drive card and are not read.

## Tapes

Type `LOAD`, put the tape in, and press Return: the tape plays from its start as soon as it goes in.

To save, put in a new file whose name ends in `.wav`. That is an empty tape. Then type `SAVE`. The file is written one second
after the computer is done. Several programs can go on one tape. Take the tape out and put it in again to load from it. A tape
with something on it is never recorded over.

### The keys of the recorder

The window "Disks" has a row under the tape with the keys of a cassette recorder. Each key is also a command for the
console.

| In the row | Command | What it does |
|---|---|---|
| rewind | `tape.rewind` | winds the tape back to its start |
| play | `tape.play` | plays on from where the tape stands |
| stop | `tape.stop` | holds the tape until play. On an empty tape it stops the recording and writes it to the file |
| record | `tape.record` | goes on recording after stop. Only there for an empty tape |
| wind to the end | `tape.end` | winds the tape to its end |
| the bar | `tape.seek 1:30` | shows where the tape is, in time. Drag it to move the tape |
| the box "go to" | `tape.seek 90` | type a time (`90` or `1:30`) and press Enter |

- Under the bar: the time and the length of the tape and what the recorder is doing. `tape.status` says the same in the
  console.
- The computer does not switch the motor of this recorder: a tape plays from the moment it goes in, whether or not the
  computer listens.
- An empty tape records from the moment it goes in, and cannot be wound. A tape with something on it is only played.

The keys were not tried by hand in the window; the recorder behind them and the row are tested.
