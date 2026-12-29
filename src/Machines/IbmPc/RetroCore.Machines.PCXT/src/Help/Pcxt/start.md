# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/PCXT/ROMs`<!--/--> of the RetroCore data
folder, or in a folder in it. Make the folder when it is not there. The files of IBM can be found at
[minuszerodegrees.net](https://www.minuszerodegrees.net/bios/bios.htm).

The machine needs the two files of one BIOS. The option `bios` chooses which:

| `bios` | BIOS | Files |
|---|---|---|
| `ibm-1986-05`, the usual one | IBM, 9 May 1986 | U19 and U18 of `09MAY86` |
| `ibm-1986-01` | IBM, 10 January 1986 | U19 and U18 of `10JAN86` |
| `ibm-1982` | IBM, 8 November 1982. Knows 360 KB floppies only | U19 and U18 of `08NOV82` |
| `glabios` | GLaBIOS, free | `glabios.rom` |
| `turbo-xt` | Turbo XT BIOS 3.1, free | `pcxtbios.rom` |
| `own` | your own | `bios.rom` |

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help pcxt start`.
<!--/-->

## Start the machine

Choose "<!--=name-->IBM PC/XT<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start pcxt`<!--/-->.

The BIOS counts the memory, which takes about 20 seconds, and then starts from the floppy in drive A. Without a floppy
an IBM BIOS starts BASIC.

Next: [put a floppy in](../../../../Help/Pc/media.md).
