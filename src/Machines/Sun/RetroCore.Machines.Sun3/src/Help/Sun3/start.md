# First start

## The ROM file

RetroCore holds no ROM files. Put the boot ROM in the folder <!--=folder:ROMs-->`Machines/Sun3/ROMs`<!--/--> of the
RetroCore data folder. Make the folder when it is not there.

<!--=roms-->
The program shows the file name, the size and the MD5 here. In the console: `machine.help sun3 start`.
<!--/-->

## Start the machine

Choose "<!--=name-->Sun-3<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start sun3`<!--/-->.

The machine tests itself and then starts SunOS from the disk on SCSI target 0.

## Stop it and start from another device

Hold **F11** and press **A**. F11 is the Stop key (L1) of the Sun keyboard. The boot ROM answers with its prompt, `>`.
To start from the tape on target 4, type:

```
b st(0,4,0)
```

## A colour screen

"Configure" has two settings, and the machine can have both screens at once, each with its own tab:

- `screen`: `on` or `off`, the black-and-white screen on the board.
- `p4`: `empty`, `cgfour`, `cgsix` or `cgeight`, the colour card in the P4 connector.

With `screen` = `off` and `p4` = `cgfour` SunView runs in colour. SunOS on `cgsix` and `cgeight`, and with both screens,
is not tested.

With both screens the boot ROM writes on the black-and-white one. To make it write on the card, stop it with F11 and A,
type `q 1f` and Return, then `20` and Return (`12` for `cgfour`), then `q` and Return, and press "Reset".
