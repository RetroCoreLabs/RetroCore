# First start

## The Kickstart ROM

RetroCore holds no ROM files. Put your Kickstart in the folder <!--=folder:ROMs-->`Machines/Amiga/ROMs`<!--/--> of the
RetroCore data folder. Make the folder when it is not there. Kickstart is still sold; it is not free.

The program knows these versions by their contents, so the file name is free:

| Kickstart | Bytes | Workbench that goes with it |
|---|---|---|
| 3.1 (40.63) | 524,288 | 3.1 |
| 3.1.4 (46.143) | 524,288 | 3.1.4 |
| 1.3 (34.5) | 262,144 | 1.3, and most games of the time |
| 2.04 (37.175) | 524,288 | 2.04 |
| 1.2 (33.180) | 262,144 | 1.2 |
| 1.1 and 1.0 | 262,144 | 1.1 and 1.0; made for the Amiga 1000 |

A file named `kickstart.rom` is taken first. Without it the machine takes the first version of the table that is in the
folder. To choose one: "Configure", `rom`, or in the console:

```
machine.start amiga500 --args "--rom=1.3"
```

## Start the machine

Choose "Amiga 500" in the machine list and press Start. In the console: <!--=start-->`machine.start amiga500`<!--/-->.

The Kickstart asks for a disk with a picture. Next: [put a floppy in](media.md).

## The clock

The machine has a battery clock and takes the time of your computer. Workbench 1.3 reads it at the start. A time you set in
the Amiga is kept with the setup. `clock` = off under "Configure" takes the clock out.

## Keys, mouse and joystick

| Amiga | PC |
|---|---|
| left Amiga key | left Windows key |
| right Amiga key | right Windows key, or the Menu key |
| Help | Insert |
| Ctrl + both Amiga keys | starts the Amiga again |

The mouse is in port 1. A game pad is the joystick in port 2; "Key joystick" in the toolbar makes one of the keyboard.
