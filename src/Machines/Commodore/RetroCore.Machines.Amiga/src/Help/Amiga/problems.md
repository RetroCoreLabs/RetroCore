# Problems

## "REQUIRED ROM MISSING"

There is no Kickstart in the ROM folder. The screen names the folder. Put the file there, then press "Power Off" and "Power
On".

## The picture asks for a disk again and again

The disk has no start-up part, or it is for another Kickstart. Many old games need Kickstart 1.3: `--rom=1.3`.

## A game does not start

- Try Kickstart 1.3 and less memory: `slowram` = 512 under "Configure".
- The joystick belongs in port 2.

## The mouse is gone

RetroCore gave it to the machine. **Ctrl+Alt+G** gives it back.

## No hard disk to be seen

The unit is not fitted: turn `a590` or `ide` on. With the A590 the file `a590.rom` must be in the ROM folder.

## Amiga 4000 with a 68060: the screen stays black and the machine restarts again and again

Workbench 3.1 loads Commodore's `68040.library` from its disk (the Workbench 3.0 disk holds that library too). It was written for the 68040 and uses an
instruction the 68060 does not have, so the machine restarts each time the library is loaded. A real Amiga with a 68060
does the same. Ways out:

- Start Kickstart and Workbench 3.1.4: `--rom=3.1.4`. Its disks have no `68040.library`.
- Or rename `Libs/68040.library` on the Workbench 3.1 disk, so that it is not found.
- Or use the 68040: `--cpu=68040`.
