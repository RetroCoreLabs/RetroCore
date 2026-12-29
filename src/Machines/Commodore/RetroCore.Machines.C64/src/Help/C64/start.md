# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/C64/ROMs`<!--/--> of the RetroCore
data folder. Make the folder when it is not there. They can be found at
[zimmers.net](https://www.zimmers.net/anonftp/pub/cbm/firmware/computers/c64/index.html).

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help c64 start`.
<!--/-->

## Start the machine

Choose "<!--=name-->Commodore 64<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start c64`<!--/-->.

The screen shows `**** COMMODORE 64 BASIC V2 ****` and `READY.`

## Joystick and mouse

A game pad, or the number keys at the right of the keyboard, is the joystick in port 2. The 1351 mouse is off until
"Configure" has `mouse` = `port1` or `port2`.
