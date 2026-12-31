# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/C128/ROMs`<!--/--> of the RetroCore
data folder. Make the folder when it is not there.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help c128 start`.
<!--/-->

- `c128_c64part.kernal.bin` is needed for C64 mode, `z80bios.bin` for CP/M.
- The tested `c128_c64part.kernal.bin` is a Norwegian version.

## Start the machine

Choose "<!--=name-->Commodore 128<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start c128`<!--/-->.

## 40 or 80 columns

The window has a tab for each screen, "40 columns" and "80 columns". It opens on "40 columns". The machine starts with
40. To start with the 40/80 DISPLAY key down, for 80 columns, start RetroCore with:

```
RetroCore --machine c128 --column=80
```

Or choose it once: "Configure", `column`, 80, "Save + reboot".

## Keys

CAPS LOCK is Caps Lock: one press puts it down, the next lets it up. "Virtual Keyboard" shows the whole keyboard,
with HELP, LINE FEED and NO SCROLL.

## C64 mode

Type `GO64`, press RETURN, and answer `Y`. "Reset" goes back to the C128.

## Mouse and joystick

The 1351 mouse is in port 1. "Configure", `mouse`, moves it to port 2 or takes it out. **Ctrl+Alt+G** gives the mouse
back to this computer. A game pad, or the number keys at the right of the keyboard, is the joystick in port 2.
