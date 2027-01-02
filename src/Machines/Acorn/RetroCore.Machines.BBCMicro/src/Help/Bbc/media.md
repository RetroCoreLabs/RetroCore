# Disks, tapes and cartridges

Put your files in these folders of the RetroCore data folder.

| What | Folder | Files |
|---|---|---|
| floppies | <!--=folder:Media/Disks-->`Machines/BBCMicro/Media/Disks`<!--/--> | `.ssd`, `.dsd`, `.adf`, `.adl` |
| tapes | <!--=folder:Media/Tapes-->`Machines/BBCMicro/Media/Tapes`<!--/--> | `.uef` |
| cartridges | <!--=folder:Media/Cartridges-->`Machines/BBCMicro/Media/Cartridges`<!--/--> | `.rom` |

## A floppy

The disk ROM (`dfs`) must be in the ROM folder.

1. Press "Disks". In the first disk row press "Mount..." and choose the file.
2. Type:

```
*DISC
*CAT
```

`*CAT` lists the files. Start a BASIC program with `CHAIN "NAME"`, a machine code program with `*RUN NAME`.

In the console:

```
machine.mount disk "game.ssd"
```

## A tape

Put the tape in, then type:

```
*TAPE
CHAIN ""
```

Not tested by hand.

### The keys of the recorder

The window "Disks" has a row under the tape with the keys of a cassette recorder. Each key is also a command for the
console.

| In the row | Command | What it does |
|---|---|---|
| rewind | `tape.rewind` | winds the tape back to its start |
| play | `tape.play` | plays on from where the tape stands |
| stop | `tape.stop` | holds the tape until play |
| wind to the end | `tape.end` | winds the tape to its end |
| the bar | `tape.seek 1:30` | shows where the tape is, in time. Drag it to move the tape |
| the box "go to" | `tape.seek 90` | type a time (`90` or `1:30`) and press Enter |

- Under the bar: the time and the length of the tape and what the recorder is doing. `tape.status` says the same in the
  console.
- The computer does not switch the motor of this recorder: a tape plays from the moment it goes in, so type `*TAPE` and
  `CHAIN ""` first, or wind the tape back after typing them.
- The time counts the data of the tape, 120 bytes a second. The tones between the files are not played and not counted,
  so the tape is shorter than the real one.
- This recorder does not record, and it does not show the names of the files on the tape.

The keys were not tried by hand in the window; the recorder behind them and the row are tested.

## A cartridge

Press "Cartridge" and choose the ROM file. Not tested by hand.
