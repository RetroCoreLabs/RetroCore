# First start

## The ROM files

RetroCore holds no ROM files. Put them in the folder <!--=folder:ROMs-->`Machines/Tiki100/ROMs`<!--/--> of the RetroCore data
folder. Make the folder when it is not there. Where they can be found on the
Internet is not known; the [README of the machine](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Tiki/RetroCore.Machines.Tiki100/README.md#roms) lists the
versions with their checksums.

<!--=roms-->
The program shows the file names, the sizes and the MD5 sums here. In the console: `machine.help tiki100 start`.
<!--/-->

## A system floppy

The ROM starts the system from a floppy. Download [tkjer401.zip](https://www.djupdal.org/tiki/program/disk/tkjer401.zip) and
put `tkjer401.dsk` in <!--=folder:Media/Disks-->`Machines/Tiki100/Media/Disks`<!--/-->.

## Start the machine

In the console:

```
machine.create tiki100
machine.mount floppy "tkjer401.dsk"
machine.run
```

Or choose "TIKI-100" in the machine list, press Start, put the floppy in with "Disks" and press "Reset".

`A>` is the sign of the system. `DIR` lists the files. Not tested by hand yet.

## Keys

| TIKI-100 | PC |
|---|---|
| BRYT | Esc |
| SLETT | Backspace |
| HJELP | Menu |
| ANGRE | Insert |
| GRAFIKK | the key left of 1 |
