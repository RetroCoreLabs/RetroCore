# GEOS 128 in RetroCore

From the first start to a printed page. How GEOS works inside, and how it was measured:
[GEOS128.md, the technical notes](GEOS128.md).

[1. Quick start](#1-quick-start) · [2. The disks](#2-the-disks) · [3. Floppy drives](#3-floppy-drives) ·
[4. Hard disk](#4-hard-disk) · [5. Memory](#5-memory) · [6. Mouse and joystick](#6-mouse-and-joystick) ·
[7. Printing](#7-printing) · [8. Keep it all](#8-keep-it-all) · [9. The programs](#9-the-programs) ·
[10. Problems](#10-problems) · [11. What was tested](#11-what-was-tested)

![The deskTop on the 80-column screen](screenshots/geos/desktop-80.png)

## 1. Quick start

You need:

| What | Where it goes in the RetroCore data folder |
|---|---|
| The ROM files of the C128 | `Machines/C128/ROMs`. The list: [First start](src/Help/C128/start.md#the-rom-files) |
| The ROM file of the 1571 drive, `1571-rom.310654-05.bin` | `Drives/1571/ROMs` |
| The four GEOS disks, [GEOS128_d64.zip](https://retro-bobbel.de/zimmers/cbm/geos/c128/GEOS128_d64.zip) | unpacked in `Machines/C128/Media/Disks/GEOS128` |

1. Start RetroCore with the 40/80 key down, for 80 columns:

   ```
   RetroCore --machine c128 --column=80
   ```

2. Put a 1571 with its real ROM on device 8, and the boot disk in it. In the console:

   ```
   machine.iec.attach 8 lle1571
   machine.mount drive "GEOS128/GEOS128.D64" --unit 0
   ```

   In the window: menu Machine, "IEC Devices…", kind "Commodore 1571 (genuine ROM / LLE)", address 8, "Attach", then
   "Mount image…".

3. In the C128, type:

   ```
   RUN"GEOS128"
   ```

4. Choose the tab "80 columns": the window opens on "40 columns". After about one minute the deskTop is there.

### 40 columns

Start without `--column=80`. GEOS then comes on the tab "40 columns".

The 40/80 key is read only when GEOS starts. To change later: menu `geos`, `switch 40/80`, and choose the other tab.
A program can be made for one of the screens only: `pad color mgr` asks to change to 40 columns.

![The deskTop on the 40-column screen](screenshots/geos/desktop-40.png)

## 2. The disks

| File | Name in GEOS | What is on it |
|---|---|---|
| `GEOS128.D64` | System 128 | the boot disk: the deskTop, `128 CONFIGURE`, mouse, joystick and printer drivers, `preference mgr`, `pad color mgr`, `alarm clock`, `PAINT DRIVERS`, `128 RBOOT`, `CONVERT` |
| `APPS128.D64` | Applications 128 | geoWrite, geoPaint, photo manager, calculator, note pad, fonts |
| `WRUTI128.D64` | WriteUtility 128 | geoMerge, Text Grabber, geoLaser, text manager, fonts |
| `SPELL128.D64` | geoSpell 128 | geoSpell and its dictionary |

**Licence.** `READ128.TXT` in the archive: copyright Click Here Software Co. You may use the disks yourself. You may not
pass them on in any form. That is why they are not in RetroCore.

**Always work on copies.** GEOS writes to its disks, also to the boot disk: "select input", "save configuration" and the
preference manager change it. RetroCore writes every change into the image file by itself. Keep the zip file, or make a
copy of the folder first.

| Image | For the drive | Room in GEOS |
|---|---|---|
| `.d64` | 1541, 1571 | about 165 KB, one side |
| `.g64` | 1541, 1571 with real ROM | the raw tracks of one side; for disks with copy protection. Read and written. Not tried with GEOS |
| `.d71` | 1571 | 331 KB, two sides |
| `.d81` | 1581 | 790 KB |

## 3. Floppy drives

### Which kind

GEOS sends its own program into the drive. Only a drive that runs its real ROM can run that program:

| Kind | For GEOS |
|---|---|
| `lle1541`, `lle1571`, `lle1581`: "genuine ROM / LLE" | yes |
| `1541`, `1571`, `1581`: "HLE", and `dir`, a folder as a disk | no. GEOS stops and waits for ever |

GEOS starts from the 1571 or the 1541. The 1571 is the best choice: GEOS starts faster from it, and it reads `.d71`.
There is no boot disk for the 1581 on these disks; use the 1581 as drive B.

The ROM file of each drive, with size and checksum: [Two kinds of drive](../Help/Commodore/media.md#two-kinds-of-drive).

### Device numbers

| Device | In GEOS | `--unit` of `machine.mount` |
|---|---|---|
| 8 | drive A | 0 |
| 9 | drive B | 1 |
| 10 | drive C | 2 |
| 11 | not used by the standard CONFIGURE | 3 |

A new C128 has a drive on 8 only. A number without a drive must stay empty, or hold a real-ROM drive. A number you
empty stays empty at the next start.

### A second drive

Attach it before GEOS starts. In the console:

```
machine.iec.attach 9 lle1571
machine.mount drive "GEOS128/APPS128.D64" --unit 1
```

`machine.iec.attach` starts the C128 again, so do it before `RUN"GEOS128"`. GEOS finds the drive by itself: the icon B
is on the right of the deskTop. Click on it to open the disk.

`machine.iec.list` shows the drives, `machine.iec.detach 9` takes one away.

### Change a disk

Put the other image in with "Change…" in "IEC Devices", or with `machine.mount`. Then click on the icon of the drive in
GEOS, so that it reads the new disk.

### CONFIGURE

`128 CONFIGURE` tells GEOS which drives there are. It runs by itself at every start. For a normal second drive you do not
need it; for a RAM disk you do.

1. Double click on `128 CONFIGURE`.
2. Click on the box beside the kind of drive, under "Drive A", "Drive B" or "Drive C". `No Drive` takes a drive away.
3. Menu `file`, `save configuration`. This writes it to the boot disk.
4. Menu `file`, `quit`.

Drive C can be a RAM disk beside two real drives. It cannot be opened itself: click on its icon, and click again on the
icon of drive A or B. The two drives change places.

CONFIGURE shows "1541" for a 1571 on drive A. That is a value saved in the file on this boot disk, and it works.

![CONFIGURE with a RAM disk as drive B](screenshots/geos/configure.png)

### An empty disk

RetroCore has no command that makes an empty `.d64`, `.d71` or `.d81`. Copy an image you do not need, and format the copy
in BASIC, before GEOS starts. On device 9:

```
HEADER "WORK",I01,D0,U9
```

Type `Y` after `ARE YOU SURE?` and press Return. Everything on that disk is gone. It takes one to two minutes.

- The 1571 formats both sides. If the image was a `.d64`, RetroCore makes a new `.d71` file with the same name beside it,
  goes on with that, and puts the `.d64` back as it was.

Then click on the drive in GEOS. It says "This is a NON-GEOS disk. Convert it?". Click `YES`. Files that are on the disk
stay there. An empty `.d71` then has 331 KB free.

GEOS can format a disk too, in the menu `disk`. Not tried.

### Copy a file

1. Open the disk that has the file.
2. Click on the icon of the file. Wait a moment and click again: the icon now follows the pointer.
3. Click on the icon of the other drive.

With the keyboard: click on the file, then CONTROL + B copies it to drive B. CONTROL + A is for drive A (from the manual,
not tried).

### Files from the internet

GEOS files often come as `.CVT` files. The program `CONVERT` on the boot disk makes a GEOS file of one that is already on
a disk. [Step 4 and 5 of the hard disk chapter](#step-4-the-other-configure) show it for one file.

## 4. Hard disk

The CMD HD is a hard disk for the serial bus. GEOS uses one part of it, a partition of the type 1581, as drive B: 790 KB.
GEOS still starts from the floppy in drive 8. RetroCore runs the real ROM of the hard disk, so you set it up as its first
owner did: format, system, partition. It takes about half an hour, once.

### What you need

| File | Where it goes in the RetroCore data folder |
|---|---|
| the ROM of the hard disk, `cmd_hd_bootrom_v280.bin`, 32,768 bytes, MD5 `d0d97a52d3455aac4e23afcfadaa3a59`. It is still sold, and not free | `Drives/CMDHD/ROMs` |
| [cmd-hard.d64.gz](https://retro-bobbel.de/zimmers/cbm/demodisks/cmd/cmd-hard.d64.gz), the disk with the programs for the hard disk | unpacked in `Machines/C128/Media/Disks` |
| [CONHD128.CVT](https://cbmfiles.com/geos/geosfiles/CONHD128.CVT), a `128 CONFIGURE` that knows the CMD HD, 23,414 bytes | alone in a folder of its own, for example `Machines/C128/Media/Disks/from-the-net` |
| a fresh copy of the boot disk `GEOS128.D64` | for example `Machines/C128/Media/Disks/GEOS-HD` |

All of it is licensed software, for your own use.

### Step 1: the drives

```
RetroCore --machine c128 --column=80 --expansion=reu1750
```

In the console:

```
machine.iec.attach 8 lle1571
machine.iec.attach 9 cmdhd
machine.newdisk drive geos-hd.dhd --unit 1 --size HD-20
machine.mount drive geos-hd.dhd --unit 1 --keep true
machine.mount drive cmd-hard.d64 --unit 0
machine.speed full
```

`--keep true` keeps the disk in the setup. `HD-20` is a disk of 19 MB; `HD-40`, `HD-100` and `HD-200` are larger.
In the window: "IEC Devices…", "Attach" for both drives, then "New disk…" at number 9.

The buttons of the real drive are under number 9 in "IEC Devices". In the console: `machine.iec.press 9` shows them.

### Step 2: format it and put its system on it

Press "Install mode", or `machine.iec.press 9 install`. Wait until the light ACTIVITY stays off. Then type:

```
RUN"LLFORMAT"
```

| The screen says | Press |
|---|---|
| `PRESS <RETURN> TO CONTINUE` | Return |
| the list of drives, `PRESS RETURN TO CONTINUE` | Return |
| `CONTINUE (Y/N)?` | Y, Return |
| `ARE YOU SURE (Y/N)?` | Y, Return |
| `FORMAT SUCCESSFUL` | |

```
RUN"CREATE SYS"
```

| The screen says | Press |
|---|---|
| `PRESS <RETURN> TO CREATE THE NEW SYSTEM` | Return |
| `SYSTEM STARTING BLOCK = 384` | Return |
| `CLEAR AREA BELOW SYSTEM?` | N |
| `PRESS RESET ON HD TO REBOOT DOS`, after some minutes | go on with step 3 |

### Step 3: the partition and the number

Press "Configuration mode", or `machine.iec.press 9 configure`. Wait until ACTIVITY stays off.

```
RUN"HD-TOOLS.128"
```

Press Return. In the menu:

1. `4`, a new partition. Press `+` until TYPE is 1581, then Return. Type the name `GEOS1581`, Return, `Y`, and any key.
   If this is not the first partition, choose it with `2`, the default partition: GEOS uses that one.
2. `1`, the default device number. `Y`, then `-` three times, from 12 to 9. Return, `Y`, and any key.
3. `6`, the end, and any key.

Press "RESET", or `machine.iec.press 9 reset`. Wait half a minute.

```
DIRECTORY U9
```

shows `GEOS1581` and `3160 BLOCKS FREE`.

### Step 4: the other CONFIGURE

The file must get onto the boot disk. Put the copy of the boot disk in drive 8, and attach a folder as drive 10:

```
machine.mount drive GEOS-HD/GEOS128.D64 --unit 0 --keep true
machine.iec.attach 10 dir
```

In "IEC Devices…", number 10, press "Mount folder…" and choose the folder with `CONHD128.CVT`. Then type in the C128:

```
BLOAD"CONHD128.CVT",B1,U10
BSAVE"CONHD128.CVT",B1,U8,P1923 TO P25335
DIRECTORY U8
```

The file must have 93 blocks. The numbers are right for this file only.

Take the folder out again. GEOS waits for ever when a drive without a real ROM is there:

```
machine.unmount drive --unit 2 --keep true
machine.iec.detach 10
machine.setup.saveas "GEOS HD"
machine.speed normal
```

### Step 5: GEOS

1. `RUN"GEOS128"`, and [choose the mouse](#choose-the-mouse-once).
2. Click on `128 CONFIGURE`, wait, click again, carry it to the waste basket and click. Without that there is no room.
3. Press `2` for the second page and open `CONVERT`.
4. Click twice on the button "PG" with the arrow down. Click on `CONHD128.CVT`, `Convrt`, `YES`. "File is now in Geos
   format": `OK`, `Quit`.
5. Press `3` for the third page and open the new `128 CONFIGURE`, with 2.1 on its icon.
6. Under "Drive B" click on the box beside `1581`. Menu `file`, `save configuration`, then `file`, `quit`.
7. Click on the new icon B, `GEOS1581`. "This is a NON-GEOS disk. Convert it?" `YES`. 790 Kbytes free.

Files are copied to it as to any other [drive](#copy-a-file). Do not press SWAP or RESET on the hard disk while GEOS runs.

### The next time

```
RetroCore --machine c128 --setup="GEOS HD"
```

and `RUN"GEOS128"`. Drive B is there with its files.

Not tried: more than one partition in GEOS, starting GEOS from the hard disk, a hard disk with geoRAM.

## 5. Memory

GEOS runs without extra memory. With it, you get a RAM disk: a drive B as fast as the memory.

"Configure…" in the menu Machine, page "Cards", `expansion`:

| Choice | Memory | For GEOS |
|---|---|---|
| `reu1750` | 512 KB | **choose this one**: works with the disks as they are |
| `georam512` | 512 KB | works only with other boot files, `GR71128.CVT` and `CONGR128.CVT` from [cbmfiles.com](https://cbmfiles.com/geos/geos-12.php), on the boot disk |
| `reu1764`, `reu1700` | 256 KB, 128 KB | not tried |
| `georam1024`, `georam2048` | 1 MB, 2 MB | not tried |

RetroCore does not have the memory cards of CMD (RAMLink and others).

The video memory of the 80-column chip (`vdc-ram`, 16 or 64 KB) makes no difference on these disks: no program on them
was found that uses more than 16 KB.

### Make a RAM disk

1. `expansion` = `reu1750`. To keep the RAM disk when the machine is off, write a file name in `expansion-file`, for
   example `ramdisk.reu`, with its full path: without one it is in the folder RetroCore was started from.
   "Save + reboot". Or at the start:

   ```
   RetroCore --machine c128 --column=80 --expansion=reu1750 --expansion-file=ramdisk.reu
   ```

2. Start GEOS. Double click on `128 CONFIGURE`. It must say "RAM expansion: 512K".
3. Under "Drive B" click on the box `RAM 1571`.
4. To keep the RAM disk: click on the **lower** box under "RAM expansion", the one beside "DMA for MoveData". The two
   boxes are crossed in this program: the lower one turns RAM Reboot on.
5. `file`, `save configuration`, then `file`, `quit`.

Drive B is now "RAM 1571", 331 KB free.

### Start again with the RAM disk

```
BOOT"128 RBOOT"
```

The boot disk must be in drive 8, and `expansion-file` the same file.

- **`RUN"GEOS128"` empties the RAM disk.** `128 CONFIGURE` makes it new at every start from disk.
- The file is written when the machine is closed, not before. Menu File, "Exit", then "Stop and close". Do not end
  RetroCore by force.
- The file is exactly as long as the memory: 524,288 bytes for the 1750. RetroCore refuses a file of another length.

## 6. Mouse and joystick

The 1351 mouse is in port 1 of a new C128. GEOS reads its mouse there. But the boot disk starts with the joystick driver,
so the first time you have to choose the mouse.

### Choose the mouse, once

1. Press Tab + I and hold it for about a second. Tab is the Commodore key: this is "select input".
2. The pointer is in the list already. Move it down onto `128 COMM 1351` with the cursor keys and press Return. The box
   closes, and GEOS writes the choice to the boot disk.

The next start has the mouse at once. `128 COMM 1351(a)` moves the pointer faster.

![select input](screenshots/geos/select-input.png)

### The mouse of this computer

RetroCore takes the mouse on a click in the picture of the machine. That click does not go to GEOS. **Ctrl+Alt+G** gives
the mouse back.

"Settings", page "Machines", "When the machine takes the mouse", has three choices: "On a click in the picture", "When the
pointer moves into the picture", "Never".

### Joystick

`128 JOYSTICK` reads a joystick in port 1. The boot disk starts with it. Take the mouse out of that port first:
"Configure…", `mouse` = `none`, or at the start `--mouse=none`.

Port 1 is the second game pad at first. Menu View, "Joysticks…", "Control port 1", "Input from" chooses another:

- "Game pad 1": the first game pad.
- "Keyboard": the arrow keys, fire is the right Ctrl key. Turn it on with Ctrl+Alt+J or the button "Key joystick". While
  it is on, the arrow keys do not reach the C128. In the console:

  ```
  machine.controller.setup control1 source=keyboard
  machine.controller.keyboard on
  ```

The keyboard was tried, a game pad not.

### Without a mouse

| Keys on the PC | What they do |
|---|---|
| cursor keys | move the pointer |
| Return | click; in a box, the default button |
| Tab + I | select input |
| Tab + Z | open the selected file |
| Ctrl + B | copy the selected file to drive B |
| Ctrl + A | copy the selected file to drive A (from the manual, not tried) |
| Esc | RUN/STOP: stop what is going on (from the manual, not tried) |

## 7. Printing

RetroCore has one printer for the serial bus, the **Commodore MPS-803**. GEOS prints pictures of the page on it, with its
own letters.

### Attach the printer

Do it before GEOS starts.

1. "IEC Devices…", kind "Commodore MPS-803 printer". The address goes to 4 by itself. "Attach".
2. The PDF files are off at first. Menu Machine, "Configure…", page "Printers", tick "PDF folder", "Save + reboot".

"Save + reboot" keeps the 40/80 key.

Or in the console:

```
machine.iec.attach 4 printer-mps803
machine.print.setup iec4 pdf=on
```

### Print from geoWrite

1. Open drive B with the applications disk and double click on `GEOWRITE 128`.
2. `Create`, type a name, Return. Type your text.
3. Menu `file`, `print`. A box opens: quality, pages, paper. Click OK.

![The print box of geoWrite](screenshots/geos/geowrite-print.png)

### Print from geoPaint

Menu `file`, `print`. It starts at once, without a box. It takes several minutes; "Printing..." is on the screen until it
is done.

### Where the page is

- **PDF files:** `Machines/C128/Printouts/c128-iec4-0001.pdf` in the RetroCore data folder, one file for each page GEOS
  prints. The next one gets the next number. Open them with any PDF reader.
- **On the screen:** menu Machine, "Printer…". "Pages" shows the paper. "Save as PDF…" saves what you see.
- **In the console:** `machine.print.list`, then `machine.print.save 0 letter.pdf`. Give a full path, or the
  file is in the folder RetroCore was started from.

![The top of the printed page](screenshots/geos/printed-page.png)

### Which driver

| Driver on the boot disk | With the MPS-803 of RetroCore |
|---|---|
| `MPS-803` | **use this one.** It is the first printer driver on the disk, so GEOS already uses it |
| `Star NL-10(com)` | no: RetroCore does not have this printer |
| `ASCII Only` | not tried |

Another driver is chosen in the menu `geos`, `select printer`. Not tried. The printer icon at the bottom of the deskTop
shows the name of the driver.

geoLaser prints on an Apple LaserWriter over a serial line. RetroCore has no such printer.

## 8. Keep it all

RetroCore can keep the drives, the disks in them, the printer, the memory and the 40/80 key as a setup:

1. Attach the drives and the printer, in the window or in the console. Put the disks in with the window "IEC Devices":
   a disk mounted in the console is kept only with `--keep true`.
2. Menu Machine, "Configure…", page "Setups": write a name, for example `GEOS`, and press "Save as". In the console:

   ```
   machine.setup.saveas "GEOS"
   ```

3. The next time:

   ```
   RetroCore --machine c128 --setup="GEOS"
   ```

   and type `RUN"GEOS128"`.

GEOS keeps its own part on the boot disk: the mouse, the printer driver, CONFIGURE and the preferences.

### Date and time

GEOS starts at 03/23/92, 01:00 PM, every time. It has no way to ask RetroCore for the time. Set it in the menu `geos`,
`preference mgr`, and type slowly:

- Click "TIME SET". Type `A` or `P`, then six digits, hours, minutes, seconds: `P031500`. Return.
- Click "DATE SET". Type six digits, month, day, year: `122926`. Return.
- "EXIT".

A click somewhere else before Return drops what you typed.

## 9. The programs

| Program | Disk | What was tried |
|---|---|---|
| deskTop | System | open disks, select, convert, copy a file, turn the page of the window, 40 and 80 columns |
| `128 CONFIGURE` | System | RAM disk as drive B, RAM Reboot, save |
| `preference mgr` | System | opens and saves. See [Problems](#10-problems) for the colours |
| `pad color mgr` | System | on 80 columns it asks to change to 40 |
| `alarm clock` | System | opens, the time runs, closes. The clock of the deskTop stands still meanwhile |
| geoWrite 128 | Applications | new document, type, save, open again after a restart, print |
| geoPaint | Applications | draw, save, open again after a restart, print |
| calculator, note pad, photo manager | Applications | open, answer, close |
| geoMerge, Text Grabber, geoLaser, text manager | WriteUtility | open, answer, close. No real work done with them |
| geoSpell 128 | geoSpell | opens its list of documents and closes. No document checked |
| `CONVERT` | System | makes a GEOS file of a `.CVT` file |
| `PAINT DRIVERS` | System | not tried |

geoPaint: the tools are hidden at the start. Click on the wrench at the top. The pencil: click, wait some seconds, move,
click again.

![geoPaint with its tools](screenshots/geos/geopaint.png)

geoWrite and geoPaint save when you choose `quit` in the menu `file`.

## 10. Problems

| What you see | What to do |
|---|---|
| the picture stays grey, or GEOS stops when a disk is opened | a drive of the kind "HLE" is on 8 to 11. `machine.iec.list` shows it. Detach it, or attach the `lle` kind |
| `?FILE NOT FOUND` after `RUN"GEOS128"` | another disk is in drive 8. `machine.iec.state 8` shows which |
| the drive cannot be attached | its ROM file is missing. The message names the folder |
| the screen shows nothing new after `RUN"GEOS128"` | choose the other tab, "80 columns" or "40 columns" |
| the mouse does not move the pointer | click in the picture first. Then [choose the mouse](#choose-the-mouse-once): the disk starts with the joystick driver |
| two pointers, or the mouse is stuck in the window | Ctrl+Alt+G |
| "This is a NON-GEOS disk" | click `YES` to use it in GEOS. The files on it stay |
| the RAM disk is empty | GEOS was started with `RUN"GEOS128"`. Use `BOOT"128 RBOOT"` |
| `BOOT"128 RBOOT"` ends with `BREAK` | RAM Reboot was off. Click on the lower box in CONFIGURE and save |
| "RAM expansion: NONE" in CONFIGURE | `expansion` is not set, or it is a geoRAM with the standard boot disk |
| blue letters on green after the preference manager | SAVE before the first EXIT stores wrong 80-column colours. The program does that itself. Click `DEFAULT`, then `SAVE`, then `EXIT` |
| nothing is printed | the printer must be on device 4: `machine.iec.list` |
| there is no PDF file | tick "PDF folder", see [Attach the printer](#attach-the-printer). The page is in the window "Printer…" all the same |
| "Reset" gives a black or broken picture | GEOS was started with `BOOT"128 RBOOT"` after the power was off. It then has no reset routine in memory. Use "Power Cycle" |
| the arrow keys do nothing | the keyboard joystick is on. Ctrl+Alt+J turns it off |
| the program is slow | GEOS with a real-ROM drive needs more of your computer than BASIC. **Machine > Speed > Full speed** makes long waits short |

## 11. What was tested

By tests that start GEOS from the real disks, work it with the mouse and save pictures. They are in
[tests/Geos](https://github.com/RetroCoreLabs/RetroCore/tree/main/src/Machines/Commodore/RetroCore.Machines.C128/tests/Geos):

| What | Test |
|---|---|
| start from the 1571, 80 and 40 columns | `Geos128_Boots_To_DeskTop_80Columns`, `..._40Columns` |
| start from the 1541 | `Geos128_Boots_To_DeskTop_80Columns_From1541` |
| US and Norwegian KERNAL | `..._80Columns_UsKernal`, `..._80Columns_NorwegianKernal` |
| change between 40 and 80 columns | `Geos128_Switch4080_GoesToThe40ColumnScreenAndBack` |
| mouse, select input | `Geos128_Mouse1351_...`, `Geos128_SelectInput_WritesTheChoiceToDisk_AndTheNextBootUsesTheMouse` |
| joystick | `Geos128_DeskTop_JoystickButton_OpensTheGeosMenu_80Columns` |
| 1571 and 1581 as drive B: convert, copy | `Geos128_ConvertsA1571Disk_AsDriveB`, `Geos128_Drive1581_AsDriveB_...` |
| CMD HD as drive B | `Geos128_CmdHd_AsDevice9_...` (two tests) |
| 1750: RAM disk, kept in a file | `Geos128_Configure_WithReu1750_...`, `Geos128_ExpansionFile_ARamDiskWithACopiedFile_IsThereInANewMachine` |
| geoRAM 512 KB | `Geos128_Configure_WithGeoRam512_MakesARamDisk_AndItIsThereAfterARestart` |
| geoWrite: save and print | `Geos128_GeoWrite_...` (two tests) |
| geoPaint: draw, save and print | `Geos128_GeoPaint_...` |
| the other programs | `Geos128_ApplicationsDisk_...`, `Geos128_WriteUtilitiesDisk_...`, `Geos128_GeoSpell_...`, `Geos128_AlarmClock_...`, `Geos128_PreferenceManager_...` |
| 64 KB video memory, chip version 2 | `Geos128_Vdc64K_...`, `Geos128_VdcVersion2_...` |

By hand in the program: every step of chapters 1 to 8 that is not marked "not tried", on Linux. Taking the
mouse with a click was not: it is covered by the program's own tests.

How to run the tests: [GEOS128.md](GEOS128.md#how-to-run-the-tests).

Not tried by anybody: a `.g64` disk in GEOS, 1700, 1764 and the larger geoRAM, three real drives, select printer, format in
GEOS, a comparison with a real C128.
