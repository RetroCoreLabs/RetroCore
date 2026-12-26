# IBM PC Xenix 2.00

[Back to the index](README.md)

IBM's own edition of Microsoft Xenix for the PC/AT (1986), a 286 protected-mode Unix. It comes
on 1.2 MB floppies.

## Status

It does not install on any board yet.

| Board | Status | Test |
|---|---|---|
| 286 | the INSTALL floppy loads the kernel, which stops at its maintenance-mode `#` prompt | `PcAtOtherOsBootTests.Diagnose_IbmXenix200_Install_On286` |
| 386 | being looked at; not past the kernel start | `PcAtOtherOsBootTests.Diagnose_IbmXenix200_Install_On386` |
| 486 plain | red: the Bochs BIOS does not start (see the index) | `PcAtOtherOsBootTests.Diagnose_IbmXenix200_Install_On486` |
| 486 CS4031 | no banner: the kernel walks a list whose link is 0 | `PcAtOtherOsBootTests.Diagnose_IbmXenix200_Install_OnAmi486Board` |

These are diagnostic tests: they record what happens and pass when the run ends. Run for these
pictures on 2026-11-18: `Diagnose_IbmXenix200_Install_On286`.

## Media

Commercial software. The RetroCore online media list names Internet Archive item
`ibm-pc-xenix-2.00` (one zip of raw 1.2 MB floppies). Every file is 1 228 800 bytes, in
`Media/Disks/`:

| File | Disk | SHA-256 |
|---|---|---|
| `ibm-xenix-2.00-install.img` | INSTALL | `43c33e66f76c08d8d295d3bcc755405f33b74b04c82703fdbe906eaa4019c52d` |
| `ibm-xenix-2.00-disk1.img` | 1 | `d4637bd1b3e09996233d09ab1bbfa43e48f684e03a34b408b52148ae004df593` |
| `ibm-xenix-2.00-disk2.img` | 2 | `49c34e91ae925996a46c1ff71a45466136f166f1cdd2366db1a95cdaf98324f3` |
| `ibm-xenix-2.00-disk3.img` | 3 | `510c00ccd1320d22ab8db63c442e5e1472954444dfaf8baf20850a4d5e94833d` |

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat286` | a blank 20 MB disk, the type `machine.slots` shows for it (the installation stops before it uses the disk) | 1.2 MB | A: then C: (this BIOS has no setting for it) | - |
| `pcat386` | a blank 20 MB disk, the type `machine.slots` shows for it (the installation stops before it uses the disk) | 1.2 MB | A: then C: (this BIOS has no setting for it) | - |
| `pcat486-cs4031` | Not Installed (the test runs the INSTALL floppy only) | 1.2 MB | C:, A: (the BIOS's default); with no hard disk the BIOS starts from A: | - |

The installation stops on every board (see Status), so these settings are not proven by a
finished install.

The plain 486 (`pcat486`) starts no OS today (see the index); its BIOS has no setup program.

## Setups

There is no setup for IBM Xenix 2.00: no test has reached a working system with it (see Status).

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

```
retrocore-cli --machine pcat286
machine.mount floppy ibm-xenix-2.00-install.img
```

Enter at "Press Enter for default", Enter at "Loaded, press Enter to start". It ends at the
`#` prompt of maintenance mode. What a real installation does from there has not been looked
up (not verified).

## The hard disk

None yet: the install has not got past its first floppy.

## Drivers

None.

## Known problems

- Stops at maintenance mode on the 286, and earlier on the other boards; the open work is
  item 5 of `src/docs/pcat386-boot-plan.md`. No BUGS.md row yet.

## Pictures

![Boot prompt](images/ibm-xenix-2.00/01-boot-prompt.png)
![Kernel loaded](images/ibm-xenix-2.00/02-loaded.png)
![The maintenance-mode prompt](images/ibm-xenix-2.00/03-maintenance-prompt.png)
