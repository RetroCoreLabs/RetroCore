# Floppies and the hard disk

Put your files in these folders of the RetroCore data folder.

| What | Folder | Files |
|---|---|---|
| floppies | <!--=folder:Media/Disks-->`Machines/AtariST/Media/Disks`<!--/--> | `.st`, `.msa`, `.stx`, `.img` |
| hard disk | <!--=folder:Media/HardDisks-->`Machines/AtariST/Media/HardDisks`<!--/--> | `.img` |

## A floppy

1. Press "Disks".
2. In the first floppy row press "Mount..." and choose the file.
3. To start from the floppy, press "Reset". To see its files, open "Disk A" on the desktop.

In the console:

```
machine.mount floppy0 "game.st"
machine.reset
```

What the machine writes goes into the file at once. A `.stx` file cannot be written.

## The hard disk

Not tested by hand yet.

```
machine.mount acsi0 "disk.img"
machine.reset
```

It becomes drive C on the desktop.
