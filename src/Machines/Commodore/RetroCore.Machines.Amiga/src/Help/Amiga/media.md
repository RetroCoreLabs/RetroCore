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

## A CD

The Amiga 1200 and the Amiga 4000 can have a CD drive on the IDE cable, beside one hard disk. Set `cdrom` = on in
"Configure", put `.iso` or `.cue` files in <!--=folder:Media/CD-->`Machines/Amiga/Media/CD`<!--/-->, and mount one in the row of the CD drive.

- Kickstart does not start from a CD, and Workbench needs a CD file system of its own to read one.
- With the CD drive fitted there is no second IDE hard disk.

## Disks, tapes and CDs of the Amiga 3000

The Amiga 3000 has a SCSI port on its board, with the addresses 0 to 6. A hard disk is usually at 6. The console says what a drive is:

```
machine.mount scsi "disk.hdf" --unit 6
machine.mount scsi "index.tape" --unit 4 --type tape
machine.mount scsi "disc.iso" --unit 2 --type cdrom
```

Commodore's Amiga Unix 2.1 installs from its two floppies and a tape at address 4, on a disk at address 6.

## The network

The Amiga 3000 and the Amiga 4000 can have Commodore's A2065 Ethernet card. In "Configure" set `a2065` = on, and `net` = nat for a network that needs
no set-up on your computer. The program on the Amiga must know the card: Amiga Unix does, Workbench needs a driver and a
network program (not tested).

## A folder of your computer as a disk

The Amiga 1200 and the Amiga 4000 show a folder of your computer as a disk on the Workbench, with nothing to install on the Amiga.

1. Press "Disks".
2. In the row "Folder of this computer as a disk" press "Folder..." and choose the folder.
3. Reset the Amiga. The folder is there as `PC0:`, and as a disk with the folder's name.

In the console:

```
machine.mount folder "/path/to/the/folder"
machine.reset
```

| What | How it is shown |
|---|---|
| A folder | a drawer; one without an icon gets one |
| A `.lha`, `.lzh` or `.lzx` archive | an open drawer: programs in it start without unpacking |
| Any other file | a file |

**RetroCore never writes into the folder.** What the Amiga saves, changes or deletes goes to `Machines/Amiga/Saves` in the
RetroCore data folder, in a folder with the same name. Delete that folder and everything is as it was at first.

- Names of drawers are cut to 25 characters, because Workbench 3.1 shows no more than 30 with the `.info` of the icon.
- The Amiga cannot rename a drawer that comes from your computer. It can copy it.
- A file you put into the folder is seen after the next reset.
- The Amiga cannot start from this disk. It needs a floppy or a hard disk with Workbench on it.
