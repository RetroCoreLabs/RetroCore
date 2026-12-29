# Disks and floppies

A drive has a name of two letters and a number. The card must be in the machine first.

| Drive | Card | Put in with |
|---|---|---|
| `FD0` | floppy | `device.add FX 0` |
| `BD0` to `BD3` | SMD disk | `device.add SMD 0` |
| `HD0` and up | Winchester disk | `device.add HD 0` |
| `SI0` and up | SCSI disk | `device.add SCSI 0` |

Attach an image with `device.attach`, and start from it with `device.boot`:

```
device.attach FD0 floppy.img
device.boot FD0
```

`machine.slots` lists every drive with the file that is in it.

## Look at the files on an image

`disk.dir` lists the files of a SINTRAN disk or floppy, and `disk.get` copies one out. Give the name of the image file, not
of the drive:

```
disk.dir floppy.img
```

They cannot change the image.
