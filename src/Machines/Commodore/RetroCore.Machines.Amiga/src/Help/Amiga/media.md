# Floppies and hard disks

## A floppy

Put `.adf` files, 880 KB, in <!--=folder:Media/Disks-->`Machines/Amiga/Media/Disks`<!--/--> of the RetroCore data folder.

1. Press "Disks".
2. In the floppy row press "Mount..." and choose the file.

The Amiga sees the disk by itself and starts from it. In the console:

```
machine.mount floppy0 "workbench.adf"
```

The machine has one drive, DF0. "Configure" has `floppy-drives` for up to four. The second drive is unit 1 of `floppy0`.

Workbench 3.1.4 asks for the disk "Install3.1.4" while it starts: give the machine two drives and put that disk in DF1.

**One disk file is for one RetroCore window at a time.** A second window starts without the disk and says so in the red
line at the top. Close the first window, or mount the disk read-only in the second one.
**On macOS the second window is not stopped**: both write their own changes, and the disk is damaged.

## A hard disk

Two units can be fitted, on the page "Cards" of "Configure":

| Option | What | Needs |
|---|---|---|
| `a590` = on | the A590, a SCSI unit, with up to 2 MB of memory (`a590ram`) | its boot ROM `a590.rom`, 16,384 bytes, in the ROM folder; Kickstart 1.3 or later |
| `ide` = on | an IDE port | Kickstart 3.1.4 |

Put the disk files in <!--=folder:Media/HardDisks-->`Machines/Amiga/Media/HardDisks`<!--/-->. `machine.slots` in the console
shows the drives of the unit after it is fitted.

A new disk is empty: it must be prepared on the Amiga with HDToolBox before Workbench can use it. Not tested by hand; a
Workbench 3.1.4 disk on the IDE port starts.
