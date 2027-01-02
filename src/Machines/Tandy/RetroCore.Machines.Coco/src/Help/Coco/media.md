# Tapes, floppies and cartridges

Put your files in these folders of the RetroCore data folder.

| What | Folder | Files |
|---|---|---|
| tapes | <!--=folder:Media/Tapes-->`Machines/Coco/Media/Tapes`<!--/--> | `.cas` |
| floppies | <!--=folder:Media/Disks-->`Machines/Coco/Media/Disks`<!--/--> | `.dsk`, `.vdk`, `.jvc` |
| cartridges | <!--=folder:Media/Cartridges-->`Machines/Coco/Media/Cartridges`<!--/--> | `.rom`, `.ccc` |

## A tape

1. Press "Disks", then "Mount..." in the tape row. In the console: `machine.mount tape "game.cas"`.
2. Type `CLOAD` and `RUN` for a BASIC program, `CLOADM` and `EXEC` for a machine code program.

The tape runs at the speed of the real one: a game takes some minutes.

### Quick load

The setting **quick-load** (tab "Media", off by default) makes a tape load far faster. The ROM's waiting for the tape
motor, its search for the leader and its reading of bits and bytes are done in one step each. The program still gets
every byte from the tape signal, so what is loaded is the same. A program with its own tape routines loads at real
speed. The setting can be changed while a tape loads.

```
machine.start coco2 --args "--quick-load=true"
```

A program of 16 KB loads in 86 seconds of Color Computer time without quick load and in 1 second with it. Quick load
works with Color BASIC 1.2, 1.3 and the ROM of the Color Computer 3; with another BASIC ROM the tape loads at real speed
and the log says so.

Not tested by hand on this machine; the automatic tests read and write tapes.

### The keys of the recorder

The window "Disks" has a row under the tape with the keys of a cassette recorder. Each key is also a command for the
console.

| In the row | Command | What it does |
|---|---|---|
| rewind | `tape.rewind` | winds the tape back to its start |
| play | `tape.play` | the tape plays while the computer has the motor on, as during `CLOAD` |
| stop | `tape.stop` | holds the tape, also while the computer has the motor on |
| record | `tape.record` | what the computer saves is recorded from where the tape stands. Not there for a read-only tape |
| wind to the end | `tape.end` | winds the tape to its end, to save after what is on it |
| the bar | `tape.seek 1:30` | shows where the tape is, in time. Drag it to move the tape |
| the box "go to" | `tape.seek GAME` | type a time (`90` or `1:30`) or the name of a program and press Enter |
| the list of programs | `tape.seek --place 2` | the programs on the tape with the time each starts at; pick one to go to it |

- Under the bar: the time and the length of the tape, what the recorder is doing, and the name of the program the tape
  is at. `tape.status` says the same in the console, and lists the programs.
- A tape that goes in has its play key down, so `CLOAD` needs no key. "Ready, the computer starts the tape" means that a
  key is down and the computer has the motor off.
- `CSAVE` records with the play key down too: the recorder sees that the computer is sending. The record key is for
  being sure.

The keys were not tried by hand in the window; the recorder behind them and the row are tested.

## A floppy

The file `disk11.rom` must be in the ROM folder.

1. Press "Disks" and put the floppy in.
<!--only: coco1, coco2-->
2. The first time, press "Power Off" and "Power On": BASIC looks for the disk card only then.
<!--end-->
<!--only: coco3-->
2. There is no need to restart: the disk card is always in.
<!--end-->
3. `DIR` lists the files. `RUN "NAME"` starts a BASIC program, `LOADM "NAME"` and `EXEC` a machine code program.

## NitrOS-9

NitrOS-9 is a free system with more than one program at a time. Download the file for your machine from the
[NitrOS-9 releases](https://sourceforge.net/projects/nitros9/files/releases/) and unpack it into the floppy folder. Then in
the console:

<!--only: coco1, coco2-->
```
machine.create coco2
machine.mount disk "nos96809l1v030300coco1_40d_1.dsk"
machine.run
```

It does not start on this machine: it needs the 64 KB memory mode, which is not built for the Color Computer 1 and 2.
<!--end-->
<!--only: coco3-->
```
machine.create coco3
machine.mount disk "nos96809l2v030300coco3_40d_1.dsk"
machine.run
```
<!--end-->

Type `DOS`.
