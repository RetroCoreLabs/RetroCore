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

Not tested by hand on this machine; the automatic tests read and write tapes.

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
