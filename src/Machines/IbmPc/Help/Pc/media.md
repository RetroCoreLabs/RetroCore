# Disks

Put your files in these folders of the RetroCore data folder. The program finds them there by name.

| What | Folder | Files |
|---|---|---|
| floppies | <!--=folder:Media/Disks-->`Machines/PCAT/Media/Disks`<!--/--> | `.img`, `.ima`, `.dsk` |
| <!--only: pcat286, pcat386, pcat486, pcat486-cs4031-->hard disks | <!--=folder:Media/HardDisks-->`Machines/PCAT/Media/HardDisks`<!--/--> | `.img`, `.vhd` |
| <!--only: pcat286, pcat386, pcat486, pcat486-cs4031-->CDs | <!--=folder:Media/CD-->`Machines/PCAT/Media/CD`<!--/--> | `.iso`, `.cue` |

## A floppy

1. Press "Disks".
2. In the row of the drive, press "Mount..." and choose the file. The first drive is A, the second B.
3. Press "Reset" to start from it.

In the console. Unit 0 is A, unit 1 is B:

```
machine.mount floppy "pcdos330.img" --unit 0
machine.reset
```

What the machine writes to a floppy goes into the file at once. Work on a copy, or put the floppy in read-only:
`--readonly`.

<!--only: pcxt-->
The drives take 160, 180, 320, 360 and 720 KB floppies.
<!--end-->

<!--only: pcat286, pcat386, pcat486, pcat486-cs4031-->
## A hard disk

A disk has the size of one of the drive types of the BIOS, and it never grows. The first line lists the sizes, the second
makes a disk of drive type 2, the third puts it in:

```
machine.newdisk hdd mydisk.img
machine.newdisk hdd mydisk.img --size 2
machine.mount hdd mydisk.img
machine.reset
```

In the window: "Disks", "New disk..." in the row of the hard disk.

## A CD

The CD drive is a part you add. "Configure" has `cdrom`: turn it on. Or start with it:

```
RetroCore --machine pcat486-cs4031 --cdrom=true
```

Then put the CD in, in the "Disks" window or with:

```
machine.mount cdrom "freebsd-2.2.8-mini.iso"
```

The PC does not start from a CD. The systems on CD come with a floppy that starts them.
<!--end-->
