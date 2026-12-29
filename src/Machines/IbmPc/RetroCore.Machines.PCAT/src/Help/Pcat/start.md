# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/PCAT/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there. All PC/AT machines share it.

<!--only: pcat486-->
The BIOS of this machine is free. Download the two files:

- [BIOS-bochs-latest](https://raw.githubusercontent.com/bochs-emu/Bochs/master/bochs/bios/BIOS-bochs-latest). Rename it to
  `BIOS-bochs-latest.rom`.
- [VGABIOS-lgpl-latest.bin](https://raw.githubusercontent.com/bochs-emu/Bochs/master/bochs/bios/VGABIOS-lgpl/VGABIOS-lgpl-latest.bin).

Tested with the files of 28 December 2026. The project changes them now and then; then the MD5 sums are not those below.
<!--end-->

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help pcat386 start`.
<!--/-->

## Start the machine

Choose "<!--=name-->IBM PC/AT<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start pcat386`<!--/-->.

<!--only: pcat286-->
The BIOS lists its tests and counts the memory. Esc skips the memory test. Then it starts from floppy A, and from the
hard disk when no floppy is in.
<!--end-->
<!--only: pcat386-->
The BIOS counts the memory and starts from floppy A, and from the hard disk when no floppy is in. With neither it says
`Diskette drive type not configured or No system diskette present`.
<!--end-->
<!--only: pcat486-->
The BIOS tries floppy A, then the hard disk. With neither it says `FATAL: No bootable device.`
<!--end-->
<!--only: pcat486-cs4031-->
The first time the BIOS stops at `Press <F1> to RESUME`: its settings are empty, as on a new computer.
<!--end-->

## The BIOS settings

<!--only: pcat286, pcat386-->
The first time, the machine takes the types of the drives from the disks that are in. It then keeps them, as a real computer
does. When you later put in another size of floppy, or a hard disk, the BIOS says that the drives do not match, or it does
not find the disk. Set the drives again in the setup program of the BIOS, or empty the settings:
[The BIOS does not find the disk](../../../../Help/Pc/problems.md#the-bios-does-not-find-the-disk).
<!--end-->
<!--only: pcat286-->
Ctrl+Alt+Esc while the BIOS shows `<PRESS CTRL-ALT-ESC FOR SETUP>` opens the setup program. It hangs while the printer card
is fitted: set slot 3 to "empty" on the page "Cards" first. F10 saves, F1 leaves.
<!--end-->
<!--only: pcat386-->
F1 opens the setup program when the BIOS asks for it. Item 1 has the drives.
<!--end-->
<!--only: pcat486-->
This BIOS has no setup program and needs none.
<!--end-->
<!--only: pcat486-cs4031-->
Put the disks in first, then set the drives once:

1. Press F1. The setup program opens.
2. Press Enter on STANDARD CMOS SETUP, and any key at the warning.
3. Press Down six times to "Hard Disk C:". Press Page Down until it shows the type of your disk: `machine.slots` in the
   console names it. Without a hard disk: "Not Installed".
4. Press Down twice to "Floppy Drive A:". Press Page Down until it shows the size of your floppy.
5. Press Esc. For an installation from floppies: ADVANCED CMOS SETUP, Down twelve times to "System Boot Up Sequence", Page
   Down to "A:, C:", Esc.
6. Press F10, Y and Enter. The machine starts again.

Change them again when you put in a disk of another type: Del while the BIOS counts the memory opens the setup program (not
tested).
<!--end-->

## Memory

<!--only: pcat286, pcat386, pcat486-->
The option `ext-ram` is the memory above the first megabyte, in KB. Slackware and QNX 4 need `15232`:

```
RetroCore --machine pcat386 --ext-ram=15232
```
<!--end-->
<!--only: pcat486-cs4031-->
The option `ram` is the memory in MB: 1, 2, 4, 8, 16 or 32.
<!--end-->
