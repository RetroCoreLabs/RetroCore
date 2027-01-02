# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/ZXSpectrum/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there. Amstrad, who owns them, allows
everybody to pass them on free of charge. The
[README of the machine](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Sinclair/RetroCore.Machines.ZXSpectrum/README.md#rom) says where they are.

<!--only: zxspectrum128-->
This machine needs `128-0.rom` and `128-1.rom`. Without them it starts as a 48K machine.
<!--end-->
<!--only: zxspectrumplus2-->
This machine needs its own two files `plus2-0.rom` and `plus2-1.rom`: the two halves of the ROM chip of the +2, 16384 bytes
each. Without them it starts as a 48K machine. The files of the ZX Spectrum 128 are not the ones of the +2.
<!--end-->
<!--only: zxspectrumplus2a, zxspectrumplus3-->
This machine needs its own four files, 16384 bytes each: `plus3-41-0.rom`, `plus3-41-1.rom`, `plus3-41-2.rom` and
`plus3-41-3.rom` (version 4.1), or `plus3-40-0.rom` to `plus3-40-3.rom` (version 4.0). The +2A and the +3 use the same
files. All four must be of one version; when both versions are in the folder, 4.1 is used. Without them the machine
does not reach its menu.
<!--end-->
<!--only: zxspectrum16k-->
This machine uses `48.rom`, the same file as the 48K: the ROM finds out by itself how much memory there is.
<!--end-->

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help zxspectrum start`.
<!--/-->

## Start the machine

Choose "<!--=name-->ZX Spectrum<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start zxspectrum`<!--/-->.

<!--only: zxspectrum, zxspectrumplus, zxspectrum16k-->
`(C) 1982 Sinclair Research Ltd` is on the screen. Press Enter.
<!--end-->
<!--only: zxspectrum128-->
The menu is on the screen: choose with the arrow keys and Enter.
<!--end-->
<!--only: zxspectrumplus2-->
The menu is on the screen, with four lines: Tape Loader, 128 BASIC, Calculator and 48 BASIC. Choose with the arrow keys
and Enter.
<!--end-->
<!--only: zxspectrumplus2a, zxspectrumplus3-->
The menu is on the screen, with four lines: Loader, +3 BASIC, Calculator and 48 BASIC. Choose with the arrow keys and
Enter.
<!--end-->

## Keys

| Spectrum | PC |
|---|---|
| CAPS SHIFT | left Shift |
| SYMBOL SHIFT | right Shift, left Ctrl, right Ctrl or left Alt |
| ENTER | Enter |
| BREAK SPACE | Space |
| DELETE | left Shift and 0 |
| cursor left, down, up, right | left Shift and 5, 6, 7, 8 |

<!--only: zxspectrum, zxspectrumplus, zxspectrum16k-->
At the start of a line each key is a whole word: J is `LOAD`, S is `SAVE`, P is `PRINT`, R is `RUN`. The on-screen keyboard
shows them.
<!--end-->

A sign such as `"` can be typed as on the PC keyboard. On the Spectrum itself `"` is SYMBOL SHIFT and P.

## Joystick

Game pad 1 is the joystick. The option `joystick` chooses the interface that is plugged in, and it can be changed while the
machine runs:

| Option | The game calls it | Read by the game as |
|---|---|---|
| `kempston` | Kempston | port 31 |
| `sinclair` | Sinclair, Interface 2 | joystick 1: the keys 6 7 8 9 0; joystick 2: the keys 1 2 3 4 5 |
| `cursor` | Cursor | the keys 5 6 7 8 and 0 |

<!--only: zxspectrumplus2-->
The +2 has two joystick sockets of its own, JOYSTICK 1 and JOYSTICK 2, and the option starts as `sinclair`: game pad 1 is
JOYSTICK 1 and game pad 2 is JOYSTICK 2. In a game choose "Sinclair" or "Interface 2". Most games use JOYSTICK 1.
<!--end-->
<!--only: zxspectrumplus2a, zxspectrumplus3-->
This machine has two joystick sockets of its own, JOYSTICK 1 and JOYSTICK 2, and the option starts as `sinclair`: game
pad 1 is JOYSTICK 1 and game pad 2 is JOYSTICK 2. In a game choose "Sinclair" or "Interface 2". Most games use JOYSTICK 1.
<!--end-->

Without a game pad: Ctrl+Alt+J makes keys of the PC the joystick, and the same keys make them a keyboard again. Not tested by
hand on this machine.

[Saved games and tapes](media.md) says how to load a game.
