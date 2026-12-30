# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/AppleII/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there. All Apple II machines share it. The
files are on the [Asimov archive](https://mirrors.apple2.org.za/ftp.apple.asimov.net/emulators/rom_images/). The
[table of the ROM files](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Apple/RetroCore.Machines.AppleII/README.md#roms) says which file there holds
which ROM.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help appleii start`.
<!--/-->

The floppy drive needs two more files in the same folder, 256 bytes each:

- `3410027A.bin`, MD5 `2020aa1413ff77fe29353f3ee72dc295`,
- `3410028A.bin`, MD5 `c4f38c35eae48ec5416f7c8d670aa068`.

## Start the machine

Choose "<!--=name-->Apple II<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start appleii`<!--/-->.

<!--only: appleii-original-->
This model starts in the monitor, with the `*` sign. Ctrl+B and Enter start BASIC.
<!--end-->
<!--only: appleii, appleiiplus, appleii-jplus, appleii-clone, appleiie, appleiie-enhanced-->
BASIC is ready at once, with the `]` sign.
<!--end-->

## The monitor

The option "monitor" in the settings of the machine: a colour monitor, or one that is black and white, green or amber. Text in
80 columns is easiest to read on the last three.

<!--only: appleii-original-->
## The board

The option "board" in the settings of the machine: revision 1, or revision 0, the first one. Revision 0 has four colours in high
resolution (black, white, violet and green), and all its text has violet and green edges.
<!--end-->

## Keys

| Apple | PC |
|---|---|
| Open Apple | left Alt |
| Solid Apple | right Alt |
| Reset on a ][, ][+ and J-Plus | Pause/Break |
| Reset on an //e and the clone | Ctrl + Pause/Break |

Reset keeps the program in memory. On an //e, Reset with Open Apple held starts the machine again from the beginning, as
"Power cycle" does. The on-screen keyboard has the Reset key too.

A game pad is the joystick. "Key joystick" in the toolbar makes one of the keyboard.
