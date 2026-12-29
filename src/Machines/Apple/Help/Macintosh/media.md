# Disks

Put your files in these folders of the RetroCore data folder. The program finds them there by name.

| What | Folder | Files |
|---|---|---|
| floppies | <!--=folder:Media/Disks-->`Machines/Macintosh/Media/Disks`<!--/--> | `.img`, `.dsk` |
| <!--only: macclassic, macse, macIIci-->SCSI hard disks | <!--=folder:Media/HardDisks-->`Machines/Macintosh/Media/HardDisks`<!--/--> | `.img`, `.hfv` |

## A floppy

The files must hold the plain contents of the disk: 409,600 bytes for 400 KB, 819,200 bytes for 800 KB. Files of Disk Copy
(`.dc42`, `.image`) do not work.

```
machine.mount floppy "System 6.0.7 System Tools.img" --unit 0
```

Unit 0 is the drive in the computer, unit 1 the second drive. The Mac sees a new disk by itself.

To take a disk out, drag it to the Trash on the Mac. "Eject" in the "Disks" window pulls the disk out without telling the
Mac, which goes on showing it.

<!--only: mac128, mac512-->
A disk of 800 KB gives "This is not a Macintosh disk". Press Eject there, not Initialize.
<!--end-->

<!--only: macclassic, macse, macIIci-->
## A hard disk

The Mac looks for its hard disks when it starts: put the disk in, then press "Reset".

```
machine.mount scsi "MacDisk.img" --unit 0
machine.reset
```

To start from it, the file must be a whole Mac hard disk, with its partition map and driver. A file with only the files
of a disk (one HFS volume) goes in, but the Mac does not start from it. RetroCore cannot make a new Mac hard disk.
<!--end-->
