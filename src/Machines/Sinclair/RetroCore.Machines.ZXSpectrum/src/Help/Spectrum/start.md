# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/ZXSpectrum/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there. Amstrad, who owns them, allows
everybody to pass them on free of charge. The
[README of the machine](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sinclair/RetroCore.Machines.ZXSpectrum/README.md#rom) says where they are.

<!--only: zxspectrum128-->
This machine needs `128-0.rom` and `128-1.rom`. Without them it starts as a 48K machine.
<!--end-->

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help zxspectrum start`.
<!--/-->

## Start the machine

Choose "<!--=name-->ZX Spectrum<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start zxspectrum`<!--/-->.

<!--only: zxspectrum, zxspectrumplus-->
`(C) 1982 Sinclair Research Ltd` is on the screen. Press Enter.
<!--end-->
<!--only: zxspectrum128-->
The menu is on the screen: choose with the arrow keys and Enter.
<!--end-->

## Keys

| Spectrum | PC |
|---|---|
| CAPS SHIFT | left Shift |
| SYMBOL SHIFT | right Shift, Ctrl or Alt |

<!--only: zxspectrum, zxspectrumplus-->
At the start of a line each key is a whole word: J is `LOAD`, P is `PRINT`, R is `RUN`. The on-screen keyboard shows them.
<!--end-->

A game pad is the joystick. The option `joystick` chooses the interface: Kempston, Sinclair or cursor keys.
