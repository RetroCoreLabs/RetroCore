# First start

## The ROM file

RetroCore holds no ROM files. Put the boot ROM in the folder <!--=folder:ROMs-->`Machines/Sun2/ROMs`<!--/--> of the
RetroCore data folder. Make the folder when it is not there. One of the two files is enough; the first is taken when both
are there.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help sun2 start`.
<!--/-->

## Start the machine

Choose "<!--=name-->Sun-2<!--/-->" in the machine list and press Start. In the console:
<!--=start-->`machine.start sun2`<!--/-->.

The machine tests its 4 MB of memory first, about 21 million instructions. Then it starts from the disk on SCSI
target 0.

Hold **F11** and press **A** to stop it. The boot ROM answers with its prompt, `>`.
