# COHERENT 4.0.1

[Back to the index](README.md)

COHERENT 4.0.1 (1992, Mark Williams Company) is a Unix-like system for the 386. It installs
from five 1.44 MB floppies: the boot disk (disk 1) partitions the hard disk and makes the file
system, then the system starts from the hard disk and copies disks 2 to 5.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (this is the 386 version) | |
| 386 | not tested | |
| 486 plain | not tested (the Bochs BIOS starts no OS today, see the index) | |
| 486 CS4031 | green: installs from the five floppies onto a blank 68 MB disk, starts from the hard disk, root logs in, `uname -a` names COHERENT 4.0.1 (21 minutes, passed 2026-11-22) | `PcAtOtherOsBootTests.Coherent401_OnAmi486Board_InstallsFromFiveFloppies_StartsFromTheHardDisk_AndLogsIn` |

The network was not tried.

## Media

From the Internet Archive item `coherentv401` ("Coherent v4.0.1, by Mark Williams Company",
raw sector images and a scan of the manual). The item page states no licence. The files there
are named `Coherent v4.0.1 (Disk 1) Boot (Mark Williams Company)(1992).img` and so on; here
they are renamed:

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `coherent-4.0.1-disk1.img` | `Media/Disks/` | 1 474 560 (the boot disk) | `a2182425c10afb8a5181aa42545e7f46bfc4a35c992b522e0dc6329c016dedac` |
| `coherent-4.0.1-disk2.img` | the same | 1 474 560 | `5633a8612e5614367c5739d0545f2c530c142c68d9528b3c1e83f6cd33634ace` |
| `coherent-4.0.1-disk3.img` | the same | 1 474 560 | `50f20e92099014dd369961dc08cb270f673abd29d0a0f39af0c2534fed3b1c57` |
| `coherent-4.0.1-disk4.img` | the same | 1 474 560 | `5c0c53c199182d47df8285130f0965f3c47242a5f0075ef4f2d3281af4d3566f` |
| `coherent-4.0.1-disk5.img` | the same | 1 474 560 | `373d61bf650c07248822d2a700d5c5addc78a050fe17bf0c443997027da6b082` |

The installer asks for the serial number from the card in the kit; the test types
`136722287`, and the kernel prints it at every start. root has no password after the install.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 36: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `coherent-4.0.1.img` and for the blank disk the installation uses | 1.44 MB | A:, C: for the installation (the test sets it); either order for the installed disk | |

The other boards were not tried with COHERENT 4.0.1.

## Setups

| Setup | Board | What it holds |
|---|---|---|
| COHERENT 4.0.1 | `pcat486-cs4031` | the installed disk `coherent-4.0.1.img` (type 36, 68 MB), standard cards |
| COHERENT 4.0.1 - starts the installer | `pcat486-cs4031` | disk 1 in A:, standard cards. No hard disk: add a blank type 36 disk as C: (`machine.newdisk hdd coherent.img --size 36`, `machine.mount hdd coherent.img`), and put in disks 2 to 5 when asked. |

Both carry BIOS settings saved by the board's setup program for a type 36 disk and a 1.44 MB
drive A: (the same settings file as the MS-DOS 6.22 setup).

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat486-cs4031
machine.mount hdd <a copy of coherent-4.0.1.img>
```

The disk starts by itself. Log in as `root` (no password); the prompt is `root:`.
`uname -a` answers `retro retro 4.0.1 COHERENT i386`. Type `sync` before you stop the machine.

## The hard disk

Built by the install test on a blank 68 MB disk (drive type 36). The answers, in order:

1. Disk 1 in A:, boot order A: first. `begin` at the boot prompt, Enter, Enter at the welcome.
2. Virtual consoles `y`; Enter for the U.S. 101-key keyboard table; monochrome adapter `n`,
   colour adapter `y`, `2`, Enter.
3. The serial number. Daylight saving `n`, `y` (correct), time zone `1`, `y`.
4. Disk controller `1`, alternate polling `n`, Enter at the geometry
   (`at0: ncyl=1024 nhead=8`), Enter.
5. COHERENT master boot `y`; Enter; Enter; values correct `y`; `n` (do not zero the partition
   table), Enter.
6. fdisk: `2` (change), partition `0`, bases and sizes in cylinders `y` `y`, COHERENT `y`,
   base cylinder `1`, size `1022`; `1` (make active), `y`, partition `0`; `0` (done), `y`
   (write). Enter.
7. New file system on partition 0 `y`, Enter. Site name `retro`, domain Enter, Enter.
8. Take disk 1 out, Enter: the board starts COHERENT from the hard disk.
9. At each "Insert a disk from the installation kit": disks 2, 3, 4 and 5 in turn, Enter.
10. Passwords `n`, another login `n`, Enter, modem `n`, printer `n`, Enter. Manual pages `2`
    (left compressed), Enter; dictionary `2` (left compressed).
11. Take disk 5 out. Tour `n`.
12. The installer's script (`/etc/brc.install`) now checks the file system it is running from
    and restarts if the check repaired anything. It repairs the free-block count and the free
    list each time (`yes`, `yes`); the check after the restart is clean.
13. `Coherent 386 login:` root, `uname -a`, `sync`.

The repairs in step 12 are not lost data: on the installed disk, after `sync`, a check by hand
(`/etc/fsck`, 2026-11-22) finds nothing to repair in any of its five phases.

The test keeps the disk as `HardDisks/unittest-coherent-4.0.1.img` (71 303 168 bytes; SHA-256 of the copy made on 2026-11-22 `aa6d3d56fda093062acd68e27d38a70a7104c2f63e807aba911c9d2ff7c9a6c9`);
`coherent-4.0.1.img` is the setup's copy of it.

## Drivers

What the kernel found (2026-11-22): `com1` at 3F8 and `com2` at 2F8 (8250A/16450), no UART at
`com3` and `com4`; the IDE disk `at0` with 1024 cylinders, 8 heads, 17 sectors. The network was
not tried.

## Known problems

None seen.

## Pictures

The install, from the test:

![Boot prompt](images/coherent-4.0.1/install/01-boot.png)
![Welcome](images/coherent-4.0.1/install/02-welcome.png)
![fdisk](images/coherent-4.0.1/install/03-fdisk.png)
![Restart onto the hard disk](images/coherent-4.0.1/install/04-reboot.png)
![Insert a disk](images/coherent-4.0.1/install/05-insert-disk.png)
![Users](images/coherent-4.0.1/install/06-users.png)
![Manual pages](images/coherent-4.0.1/install/07-manual-pages.png)
![Tour](images/coherent-4.0.1/install/08-tour.png)
![Login from the hard disk](images/coherent-4.0.1/install/09-login-from-hard-disk.png)
![uname -a](images/coherent-4.0.1/install/10-uname.png)
