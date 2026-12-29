# First start

## The ROM file

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/Macintosh/ROMs`<!--/--> of the RetroCore
data folder. Make the folder when it is not there. All Macintosh machines share it, and the name of the file is free: the
program knows a ROM by its contents. All of them are in the
[Macintosh ROM Archive](https://archive.org/details/mac_rom_archive_-_as_of_8-19-2011) on the Internet Archive.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help macclassic start`.
<!--/-->

<!--only: macse-->
The SE also needs `342s0440-b.bin` in the same folder, 1,024 bytes, MD5 `862b8598cecdbc934658c4cb599a8142`: the program of the
chip that reads the keyboard and the mouse.
<!--end-->

## A System floppy

The ROM alone shows a floppy with a question mark. The Mac starts from a disk with a System on it.

<!--only: mac128, mac512-->
System 1.1 is in [Mac System Software 1.1g](https://archive.org/details/mac-system-software-1.1g.-7z) on the Internet
Archive. Unpack it and put `System Disk.img` (409,600 bytes) in
<!--=folder:Media/Disks-->`Machines/Macintosh/Media/Disks`<!--/-->.

This Mac reads floppies of 400 KB only.
<!--end-->
<!--only: macclassic, macse-->
System 6.0.7 is in [Mac System Software 6.0.7](https://archive.org/details/mac-system-software-6.0.7.7z) on the Internet
Archive. Unpack it and put `System Tools.img` (819,200 bytes) in
<!--=folder:Media/Disks-->`Machines/Macintosh/Media/Disks`<!--/-->.
<!--end-->

## Start the machine

1. Choose "<!--=name-->Macintosh Plus<!--/-->" in the machine list and press Start. In the console:
   <!--=start-->`machine.start macclassic`<!--/-->.
2. Press "Disks", then "Mount..." in the first floppy row, and choose the file.

The Mac sees the floppy by itself and starts from it. The desktop is there after about a minute.
