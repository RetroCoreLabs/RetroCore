# Tapes, floppies and cartridges

Put your files in these folders of the RetroCore data folder.

| What | Folder | Files |
|---|---|---|
| tapes | <!--=folder:Media/Tapes-->`Machines/Dragon32/Media/Tapes`<!--/--> | `.cas` |
| floppies | <!--=folder:Media/Disks-->`Machines/Dragon32/Media/Disks`<!--/--> | `.vdk`, `.dsk`, `.jvc` |
| cartridges | <!--=folder:Media/Cartridges-->`Machines/Dragon32/Media/Cartridges`<!--/--> | `.rom`, `.ccc` |

## A tape

1. Press "Disks", then "Mount..." in the tape row. In the console: `machine.mount tape "game.cas"`.
2. Type `CLOAD` and `RUN` for a BASIC program, `CLOADM` and `EXEC` for a machine code program.

The tape runs at the speed of the real one: a game takes some minutes. The option `quick-load` makes it faster.

## A floppy

The file `dragondos-1.0.rom` must be in the ROM folder.

1. Press "Disks" and put the floppy in.
2. The first time, press "Power Off" and "Power On": BASIC looks for the disk card only then.
3. `DIR` lists the files. `RUN "NAME"` starts a program.

In the console:

```
machine.create dragon32
machine.mount disk "game.vdk"
machine.run
```

<!--only: dragon64-->
## NitrOS-9

NitrOS-9 is a free system with more than one program at a time. Download `nos96809l1v030300d64.zip` from the
[NitrOS-9 releases](https://sourceforge.net/projects/nitros9/files/releases/) and unpack it into the floppy folder. Then in
the console:

```
machine.create dragon64
machine.mount disk "nos96809l1v030300d64_40d_1.dsk"
machine.run
```

Type `BOOT`.
<!--end-->
