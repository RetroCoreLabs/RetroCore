# First start

## The ROM file

RetroCore holds no ROM files. EmuTOS is a free operating system for this computer:

1. Download
   [emutos-256k-1.4.zip](https://downloads.sourceforge.net/project/emutos/emutos/1.4/emutos-256k-1.4.zip) and unpack it.
2. Put `etos256uk.img` in the folder <!--=folder:ROMs-->`Machines/AtariST/ROMs`<!--/--> of the RetroCore data folder. Make
   the folder when it is not there.

An Atari TOS works too: name it `tos.img` and choose "Configure", `rom` = tos.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help atarist start`.
<!--/-->

## Start the machine

Choose "<!--=name-->Atari ST<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start atarist`<!--/-->.

The desktop is there after a few seconds.

## The screen

A new machine has the black and white screen. Most games need the colour screen: "Configure", `monitor` = color, or in the
console:

```
machine.start atarist --args "--monitor=color"
```

## Mouse, keys and joystick

- GEM draws its own arrow. Turn `host-cursor` off under "Configure": then the first click gives the mouse to the machine, and
  **Ctrl+Alt+G** gives it back.
- Alternate is the left Alt key, Control the left Ctrl key.
- A game pad is joystick 1. "Key joystick" in the toolbar makes one of the keyboard.
