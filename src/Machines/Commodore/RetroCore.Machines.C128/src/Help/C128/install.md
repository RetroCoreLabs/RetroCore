# GEOS 128 and CP/M

## GEOS 128

1. Download
   [GEOS128_d64.zip](https://retro-bobbel.de/zimmers/cbm/geos/c128/GEOS128_d64.zip) and unpack it into
   `Machines/C128/Media/Disks/GEOS128`. Work on a copy: GEOS writes to its disks.
2. Start RetroCore for 80 columns:

   ```
   RetroCore --machine c128 --column=80
   ```

3. In the console, put the boot disk in a "genuine ROM" drive:

   ```
   machine.iec.attach 8 lle1571
   machine.mount drive "GEOS128/GEOS128.D64" --unit 0
   ```

4. In the C128, type:

   ```
   RUN"GEOS128"
   ```

The deskTop is there after about one minute, on the tab "80 columns". Without `--column=80` it is on "40 columns".

Then:

1. Mouse: press Tab + I ("select input"), move onto `128 COMM 1351` with the cursor keys and press
   Return. Needed once.
2. geoWrite and geoPaint are on `APPS128.D64`. Put it in a second drive before GEOS starts:

   ```
   machine.iec.attach 9 lle1571
   machine.mount drive "GEOS128/APPS128.D64" --unit 1
   ```

3. Printer, also before GEOS starts. The pages come as PDF files in `Machines/C128/Printouts`:

   ```
   machine.iec.attach 4 printer-mps803
   machine.print.setup iec4 pdf=on
   ```

The guide has the rest, with pictures: the disks, every drive, a hard disk, a RAM disk, the mouse, printing, how to keep it
all, and
problems:
[GEOS 128 in RetroCore](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Commodore/RetroCore.Machines.C128/GEOS.md).

## CP/M

CP/M 3.0 needs `z80bios.bin`, the drive kind `lle1571` and a CP/M system disk. Disks are at
[zimmers.net](https://www.zimmers.net/anonftp/pub/cbm/demodisks/c128/).

1. Start RetroCore with `RetroCore --machine c128 --column=80`, and put the disk in with the console:

   ```
   machine.iec.attach 8 lle1571
   machine.mount drive "cpm.d64" --unit 0
   ```

2. Press "Reset". CP/M starts by itself and shows `A>` on the tab "80 columns".

Tried with the system disk of 28 May 1987. CP/M on the 40-column screen is not tested.

Turbo Pascal: start `TINST`, press S, and choose terminal 13, Lear-Siegler ADM-31.
