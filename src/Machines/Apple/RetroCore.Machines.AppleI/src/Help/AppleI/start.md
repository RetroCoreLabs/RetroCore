# First start

## The ROM file

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/AppleI/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help applei start`.
<!--/-->

The file holds BASIC, the assembler Krusader and the monitor. The
[README of the machine](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Apple/RetroCore.Machines.AppleI/README.md#roms) says what is known about where it came
from.

## Start the machine

Choose "<!--=name-->Apple I<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start applei`<!--/-->.

The monitor shows `\`. It waits for an address.

## BASIC

Type, with Enter after each line:

```
E000R
PRINT 2+2
```

`>` is the sign of BASIC.

## Keys

| Apple I | PC |
|---|---|
| CLEAR SCREEN | Home |
| RESET, back to the monitor | End |

The screen of this computer cannot rub out a letter: Backspace writes `_`, and the monitor forgets the letter before it.
