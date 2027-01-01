# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/Coco/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there. The three Color Computers share it. The
files are in the Color Computer Archive: [BASIC](https://colorcomputerarchive.com/repo/ROMs/XRoar/CoCo/BASIC_OS/) and
[disk](https://colorcomputerarchive.com/repo/ROMs/XRoar/CoCo/DOS/).

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help coco3 start`.
<!--/-->

## Start the machine

Choose "<!--=name-->Tandy Color Computer 3<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start coco3`<!--/-->.

BASIC is ready at once: `OK`.

## Keys

| Color Computer | PC |
|---|---|
| CLEAR | Home |
| BREAK | Esc |
| ALT, CTRL, F1, F2 (Color Computer 3) | left Alt, Ctrl, F1, F2 |

BASIC takes capital letters.
<!--only: coco2-->
BASIC shows a small letter as a capital with the colours turned round. To see small letters, type
`POKE 359,57: POKE 65314,PEEK(65314) OR 16`; then `PRINT CHR$(97)` shows an `a`.
<!--end-->
A game pad is the joystick; "Key joystick" in the toolbar makes one of the keyboard.
