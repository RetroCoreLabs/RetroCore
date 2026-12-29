# First start

## The ROM file

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/Accp/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help accp start`.
<!--/-->

## Start it

Choose "ND ACCP (Samson)" in the machine list and press Start. In the console: `machine.start accp`.

The self-test takes some seconds. It ends with `Selftest failed`, because the processor boards are not there, and then
`ACCP:`, where it takes commands.
