# Floppies and hard disks

Put your files in these folders of the RetroCore data folder.

| What | Folder | Files |
|---|---|---|
| floppies | <!--=folder:Media/Disks-->`Machines/Tiki100/Media/Disks`<!--/--> | `.dsk`, 400 KB or 800 KB |
| hard disks | <!--=folder:Media/HardDisks-->`Machines/Tiki100/Media/HardDisks`<!--/--> | `.img`, `.hdd` |

More than 90 floppies with programs are on [djupdal.org](https://www.djupdal.org/tiki/program/disk/).

The machine has two floppy drives, A and B:

```
machine.mount floppy "tkjer401.dsk" --unit 0
machine.mount floppy "programs.dsk" --unit 1
```

A new floppy in a running system: press Ctrl+C at `A>`, so that the system reads it.

## A hard disk

```
machine.mount hdd "disk.img"
```

The ROM version 2.03 W looks for a hard disk first: `rom` = v203w under "Configure". Not tested by hand.
