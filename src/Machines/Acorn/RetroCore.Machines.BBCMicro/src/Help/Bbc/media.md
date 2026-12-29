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

## A cartridge

Press "Cartridge" and choose the ROM file. Not tested by hand.
