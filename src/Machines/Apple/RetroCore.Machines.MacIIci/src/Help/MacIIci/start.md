# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/Macintosh/ROMs`<!--/--> of the RetroCore
data folder. Make the folder when it is not there. All Macintosh machines share it, and the name of the ROM file is free: the
program knows a ROM by its contents. It is in the
[Macintosh ROM Archive](https://archive.org/details/mac_rom_archive_-_as_of_8-19-2011) on the Internet Archive.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help macIIci start`.
<!--/-->

The IIci also needs `342s0440-b.bin` in the same folder, 1,024 bytes, MD5 `862b8598cecdbc934658c4cb599a8142`: the program of
the chip that reads the keyboard and the mouse. Without it the screen stays grey.

## A System floppy

The IIci needs System 6.0.4 or later. System 6.0.7 is in
[Mac System Software 6.0.7](https://archive.org/details/mac-system-software-6.0.7.7z) on the Internet Archive. Unpack it and
put `System Tools.img` (819,200 bytes) in <!--=folder:Media/Disks-->`Machines/Macintosh/Media/Disks`<!--/-->.

## Start the machine

1. Choose "Macintosh IIci" in the machine list and press Start. In the console: <!--=start-->`machine.start macIIci`<!--/-->.
2. Press "Disks", then "Mount..." in the first floppy row, and choose the file.

The Mac looks for a hard disk first, then starts from the floppy.
