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
