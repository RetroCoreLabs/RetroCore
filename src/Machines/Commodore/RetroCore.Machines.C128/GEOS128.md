# GEOS 128 on the RetroCore Commodore 128: technical notes

These are the technical notes: what the boot disk does step by step, and what was measured. How to use GEOS, from the
first start to a printed page: [GEOS.md](GEOS.md).

Every statement names where it comes from:

- **disk**: read from the bytes of the boot disk `GEOS128.D64` (file, address in the disassembly).
- **source**: the reverse engineered GEOS 2.0 source by Maciej Witkowiak and Michael Steil,
  `https://github.com/mist64/geos` (file and routine named).
- **manual**: the "GEOS 128 2.0 User's Manual Addendum" (Berkeley Softworks), text at
  `https://archive.org/details/GEOS_128_2.0_Users_Manual_Addendum`, and the "GEOS Version 2.0
  User Manual" (1988-07), text at
  `https://archive.org/details/GEOS_Version_2.0_User_Manual_1988-07_Berkeley_Softworks`.
  The texts are machine-read scans; key names in them are often garbled.
- **inferred**: a conclusion drawn from the above, not seen running.
- **unknown**: not found out.

## Where the disks come from

- Archive: `https://retro-bobbel.de/zimmers/cbm/geos/c128/GEOS128_d64.zip`, 340,783 bytes,
  SHA-256 `29048b90bfd23ddd71ef383d2cf75fc8e092cb7c737076ef291298020050a1d7` (measured on the
  downloaded file).
- It holds four D64 disk images (174,848 bytes each, 35 tracks, no error bytes) and `READ128.TXT`.
- Licence, from `READ128.TXT`: the archive is copyrighted by Click Here Software Co. It may be
  used for one's own use. It may not be passed on in any form. For that reason no byte of these
  disks is in the repository, and the tests copy the disks from the data folder at run time.
- `READ128.TXT` also says (its own words):
  "Problems were experienced when setting the drive emulation to 1541. However, we found that the
  1541-II setting worked flawlessly", "Be sure to have true drive emulation turned on", and "To
  boot GEOS 128 on an emulator, attach GEOS128.D64 to drive 8 and use RUN"GEOS128"". It ends: "this
  copy of GEOS will run perfectly well on a real 128 using a standard 1541 or 1541-II."

## How to install

Unpack the archive into the folder `Machines/C128/Disks/GEOS128/` under the RetroCore data folder:

| File | Disk name | What it is |
|---|---|---|
| `GEOS128.D64` | `System 128` | boot disk |
| `APPS128.D64` | `Applications 128` | geoWrite 128, geoPaint, desk accessories, fonts |
| `WRUTI128.D64` | `WriteUtility 128` | geoMerge, Text Grabber, geoLaser, fonts |
| `SPELL128.D64` | `geoSpell 128` | geoSpell and its dictionary |
| `READ128.TXT` | | the licence and notes quoted above |

The tests never mount these files. They copy them to a temporary folder first.

## How to start

1. C128 in C128 mode (not C64 mode: the loader is a BASIC 7.0 program at $1C01).
2. One disk drive, device 8, with `GEOS128.D64` in it. The manual says "Never boot GEOS 128 2.0
   with more than one disk drive on" (manual, addendum, "Booting GEOS 128 2.0").
3. Set the 40/80 DISPLAY key before starting: down for 80 columns, up for 40 columns.
4. Type `RUN"GEOS128"` and press RETURN (`READ128.TXT`).

The original Berkeley disk started by itself at power-on, or with `LOAD"GEOS",8,1` (manual). This
disk is not that disk: it has no boot sector program (track 1 sector 0 does not start with `CBM`;
disk) and its two boot files are named `GEOS128` and `GEOBOOT128`.

## What is on the boot disk

Directory order, from the disk (type numbers are the GEOS file types):

| # | File | Blocks | GEOS type | Notes (from the file's header block) |
|---|---|---|---|---|
| 1 | `GEOS128` | 2 | 1 (BASIC) | class `GEOS128  V1.00`, author `CMD` |
| 2 | `GEOBOOT128` | 152 | 1 | class `GeoBoot_128 V1.0`, author `Bosacki/Collette` |
| 3 | `128 CONFIGURE` | 79 | 14 (auto-exec) | class `128 Config  V2.0` |
| 4 | `128 DESKTOP` | 137 | 4 (system) | class `128 desk B3 V2.0` |
| 5 | `128 JOYSTICK` | 3 | 15 (input driver) | |
| 6 | `MPS-803` | 5 | 9 (printer driver) | |
| 7 | `preference mgr` | 23 | 5 (desk accessory) | |
| 8 | `pad color mgr` | 22 | 5 | |
| 9 | `alarm clock` | 15 | 5 | |
| 10 | `PAINT DRIVERS` | 18 | 6 (application) | |
| 11 | `128 RBOOT` | 2 | 2 (assembly) | restart from the RAM expansion |
| 12 | `Star NL-10(com)` | 4 | 9 | |
| 13 | `ASCII Only` | 3 | 9 | |
| 14 | `128 COMM 1351` | 3 | 15 | |
| 15 | `128 COMM 1351(a)` | 3 | 15 | |
| 16 | `CONVERT` | 20 | 6 | |

The GEOS kernel is not a file of its own on this disk. It is inside `GEOBOOT128`, as a plain
memory picture (disk). Compared byte by byte with the reference binaries of the source
(`reference/bsw128/kernal.bin`, `kernal2.bin`, `lokernal.bin`):

- the bank 0 part ($C000-$FFFF, "back") is the same as `kernal2.bin`: 0 differences;
- the low part $9D80-$9FFF is the same as `lokernal.bin`: 0 differences;
- the bank 1 part ($C000-$FFFF, "front") differs from `kernal.bin` in 378 bytes: the joystick
  driver that is already in place at $FD00-$FE7F (the reference has zeros there), the five bytes
  $FF00-$FF04, and two 3-byte spots at $CAAD and $CB55 that are operands the code changes while
  it runs.

So for the kernel the source can be trusted for this disk. The disk driver at $9000-$9D7F has no
reference binary for the 128 in the source tree; it was compared by reading the disassembly next
to `drv/drv1541.s` and it follows that file routine by routine with the `bsw128` lines in.

## Boot sequence, step by step

### 1. `RUN"GEOS128"` (KERNAL load)

`GEOS128` loads to $1C01. It is one BASIC line, `10 SYS7184`, followed by machine code at $1C10
(disk, file `GEOS128`):

| Address | What it does |
|---|---|
| $1C10 | `JSR $FF90` with A=0: KERNAL messages off |
| $1C15 | `JSR $FF68` (SETBNK) with A=1, X=0: load into RAM block 1, file name in block 0 |
| $1C1C | `JSR $FFBD` (SETNAM): 10 characters at $1C49, `GEOBOOT128` |
| $1C25 | `JSR $FFBA` (SETLFS): file $50, device from $BA (the device last used, so the one `GEOS128` came from), secondary address 1 |
| $1C2E | `JSR $FFD5` (LOAD) with A=0: load to the address in the file |
| $1C37 | on error: `JMP ($0302)`, back to BASIC |
| $1C3C | $D506 = $06 (lowest 8 KB shared between the RAM blocks), $FF00 = $7E (RAM block 1 everywhere, I/O in), `JMP $2F3C` |

`GEOBOOT128` is 38,226 bytes and loads to $2B19-$C06A in RAM block 1. All of it is read by the
KERNAL's own serial routines: 152 blocks through the drive's own ROM, no fast loader (disk).

### 2. The boot code inside `GEOBOOT128` ($2B19)

$2F3C is `JMP $2B19`. The code at $2B19 (disk; it does the same things as `_ResetHandle` in the
source file `kernal/start/start128.s`, but is not the same code):

| Address | What it does |
|---|---|
| $2B19 | `JSR $2CE9`: reads $E0A9 and, only when it holds $78, calls a routine through $02CD. Purpose: looks like a check for a CMD device (inferred; unknown what the called routine is) |
| $2B1C | interrupts off, stack reset, the three vectors at $FFFA-$FFFF pointed to $FF25 |
| $2B3C | CIA 2 interrupts off; $D030 = $FC: 8502 at 1 MHz; $D011 = $1B |
| $2B4E-$2BF1 | copies the kernel into place: $BF70-$C06A to $FF05-$FFFF and $806B-$BF6A to $C000-$FEFF with $D506 = $4A/$4B (shared top RAM, so RAM block 0); $3000-$6FFF to $C000-$FFFF with $D506 = $40 (RAM block 1); $7000-$7FFF to $9000-$9FFF (disk driver and low kernel) |
| $2BF3 | clears $8400-$88FF |
| $2BFB | **40 or 80 columns**: `LDA $D505`, `AND #$80`, `EOR #$80`, `STA $3F`. $3F is `graphMode` (source, `inc/geossym.inc`); $80 means 80 columns. $D505 bit 7 reads 0 when the 40/80 DISPLAY key is down, so key down gives 80 columns |
| $2C04 | `JSR $C271` (FirstInit), `JSR $FE80` (start the input driver) |
| $2C0A | $848C (`interleave`) = 8; $848D (`NUMDRV`) = 1; $8489 (`curDrive`) = the device in $BA; the drive type of that device ($8486 + device) = **1, a 1541, whatever the drive really is** |
| $2C1E | `JSR $2D2B`: does nothing unless A is $23; A is 1 here (inferred: a path for CMD devices) |
| $2C21 | `JSR $C247` (GetDirHead): **the first disk access by GEOS itself**. This is where the fast loader takes over, see step 3 |
| $2C24 | $88C5 (`firstBoot`) = 0; the CIA 1 clock registers are written ($DC0B = $81, $DC0A-$DC08 = 0); the date variables $8516-$8518 are set to 92, 3, 23 |
| $2C5F | interrupt vector $FFFE/$FFFF = $FF05 in both RAM blocks; 8 bytes of code copied to $03E4 |
| $2C99 | **40 or 80 columns again**: $D505 bit 7 is read a second time into $3F, then `JSR $C2DD` (SetNewMode) switches the screen |
| $2CA5 | draws the grey background rectangle: 640 by 200 when $3F is not 0, else 320 by 200 |
| $2CC3 | copies $B8 bytes from $2E84 to $5000 and jumps to $5000 |

No call to PutDirHead or any other writing routine is in this boot code (disk, $2B19-$2F3B and
$5000-$50B7). The source's `start128.s` does write block 18/0 when the byte at offset 189 of that
block is not `B`; this disk's boot code does not have that part. (On this disk that byte is $00.)

### 3. Where the fast loader takes over and code is sent into the drive

The disk driver in the boot image is the GEOS 1541 driver (disk, $9000-$9D7F; source
`drv/drv1541.s` with `bsw128`). Its jump table is at $9000. Routines, from the disk:

| Address | Routine (source name) |
|---|---|
| $9479 | InitForIO |
| $9504 | DoneWithIO |
| $9544 | Hst_RecvByte (bytes from the drive) |
| $9593 | Hst_SendByte (bytes to the drive) |
| $95ED | SendDOSCmd (5 bytes through the KERNAL) |
| $9663 | EnterTurbo |
| $96DD | SendCODE |
| $971C | SendCHUNK |
| $9749 | ExitTurbo |
| $9769 | PurgeTurbo |
| $9778 | NewDisk |
| $97D5 | ReadBlock |
| $981E | WriteBlock |
| $9847 | VerWriteBlock |
| $98BD | start of the code that is sent to the drive |

What happens on the first disk access (GetDirHead, which calls EnterTurbo):

1. **InitForIO** ($9479): interrupts off; saves $D030, $D01A, $D015 and the processor status;
   **writes 0 to $D030, so the 8502 runs at 1 MHz for all disk access**; sprites off; CIA 1 and
   CIA 2 interrupts off; $0314/$0318 pointed to $94FA; $DD02 = $3F; CIA 2 timer A set to 1 and
   started; waits for the raster line in $D012 to change 44 times; then keeps the low 3 bits of
   $DD00 in $8E.
2. **SendCODE** ($96DD): sends the drive code with the KERNAL's own serial routines
   ($FFB1 LISTEN, $FF93 SECOND with $FF, $FFA8 CIOUT, $FFAE UNLSN). These are reached through
   `JSR $9DA0` (source `kernal/128k/banking.s`, `CallCBMKERNAL`), which sets $FF00 = $4E and the
   low bits of $D506 to 5 for the call.
   - Command, sent 27 times: the 3 characters `M-W`, the drive address low and high, the count
     $20, then 32 bytes.
   - Drive addresses $0300, $0320, ... $0640: 864 bytes, $0300-$065F. The code itself ends at
     $0649; $064A/$064B hold the address to run next and $064C/$064D the track and sector.
   - The last piece is left out when $848D is 0 (source, `SendCHUNK`).
3. **EnterTurbo** then sends the 5 bytes `M-E` $E2 $03: run the drive code at $03E2.
4. From then on every block goes over GEOS's own two-bit protocol on $DD00 (host) and $1800
   (drive). The host times it against the raster line: before each byte it waits while
   `($D012 - $31) AND 6` is 0 (disk, $954E and $95B0; source `Hst_RecvByte_1`).

The drive-side code (disk, the bytes at $98BD moved to $0300; source `DriveCode` in
`drv/drv1541.s`). Entry points:

| Drive address | Routine | What it does |
|---|---|---|
| $0320 | Drv_SendByte | sends a block from $0700 to the host |
| $0325 | Drv_SendByte_0 | sends the 1-byte job result ($00 of the drive's zero page) |
| $03E2 | DriveStart | entry of `M-E`: interrupts off, saves $49, clears bit 5 of $180F, waits, then the loop |
| $03FE | DriveLoop | LED off, receives a 2-byte address into $064A, LED on, buffer pointer $73/$74 = $0700, jumps to that address |
| $0420 | Drv_ExitTurbo | motor off through ROM $F98F, $1C0C = $EC, back to the drive ROM |
| $0439 | Drv_ChngDskDev | sets the device number in $77/$78 |
| $057C | Drv_WriteSec | receives 256 bytes into $0700, then writes the sector |
| $058E | Drv_ReadSec | reads the sector named in $064C/$064D into $0700 |

Registers and memory the drive code touches (disk):

- VIA 1: $1800 (serial lines), $1805 (timer 1 high, used as a time-out), **$180F** (bit 5 cleared
  at $03E7: on a 1571 that bit picks 2 MHz, so this puts a 1571 at 1 MHz; on a 1541 the write
  does nothing useful).
- VIA 2: $1C00 (motor, LED, stepper, density), $1C01 (data to the head), $1C03 (port A direction),
  $1C0C (read or write mode).
- Zero page: $00 (job result), $12/$13 and $16-$19 (disk ID and header), $20, $22 (current
  track), $31-$33, $3A, $3E, $3F, $43, $45, $48-$4A, $50, $70-$74, $77, $78. Stack page from
  $01BB (the coded sector) and the buffer $0700-$07FF.
- Drive ROM routines called: $F24B (sectors on a track), $F3B1 (read a block header), $F4CA (read
  a block), $F510 (find a block header), $F5E9 (checksum), $F78F (code the buffer for writing),
  $F97E (motor on), $F98F (motor off).

**The write path** is in the code from the start (it is sent with everything else at the first
disk access). `Drv_WriteSec` at $057C leads to the write part at $05C8: checksum, the write
protect bit of $1C00 (bit 4; when 0 the job ends with result 8), `JSR $F78F`, `JSR $F510`, then
$1C03 = $FF, $1C0C switched to write, and the bytes are put into $1C01 one per byte-ready signal
($05F9-$0616). It is first used when the host first calls WriteBlock ($981E) or VerWriteBlock
($9847). After a write GEOS reads the block back to check it (source, `__VerWriteBlock`).

### 4. Auto-exec files, then the deskTop

The code moved to $5000 (disk; same idea as `Boot7` to `Boot13` in the source's `start128.s`):

1. reads the directory blocks, starting at 18/1, with GetBlock ($C1E4);
2. for every entry whose GEOS type (entry byte $18) is 14, auto-exec, it loads and runs the file
   with LdApplic ($C21D). When that program ends through EnterDeskTop the boot code gets control
   again at $50A2 and goes on with the next entry. On this disk the only such file is
   `128 CONFIGURE`;
3. at the end of the directory: sets $848D to 1 if it was 0, $88C5 (`firstBoot`) = $FF, and
   jumps to EnterDeskTop ($C22C, which goes to $F300).

EnterDeskTop (source, `kernal/load/load1a.s`, `_EnterDeskTop`): opens the disk, loads the file
named by `DeskTopName`, and takes it only when its class name says version 2.0 or later (the
characters at offsets 13 and 15 of the class name; on this disk `128 desk B3 V2.0`). When no
such file is found it shows a dialog box asking for a disk with the deskTop and tries again.

The GEOS main loop is `_MainLoop` at **$C0DD** in the bank 1 kernel (disk; source
`kernal/mainloop/mainloop1.s`). It ends with `JMP $9D83`, which jumps back to $C0DD. A machine
that sits in the deskTop keeps passing $C0DD with $FF00 = $7E.

### 5. When the disk is first written

- Not by `GEOS128` or the boot code in `GEOBOOT128` (disk, see step 2).
- By `128 CONFIGURE` at boot: no (measured: the drive never switched to writing during the
  boot, see the last section). It has a "save configuration" menu item that writes its own file
  (disk, text in record 1; manual).
- By the deskTop when it opens the boot disk: no (measured, same run).
- Writers later on (measured, see "With the devices around the machine"): "select input" lets the
  chosen driver file and the first input driver change places in the directory (sectors 18/1
  and 18/9 change); the preference manager's SAVE makes the file `Preferences`; `save
  configuration` in `128 CONFIGURE` writes its own file; geoWrite makes and saves its document
  on the application's disk. "select printer" (manual, addendum, Appendix B) was not tried.

## Copy check and serial number

- The original Berkeley boot disk was copy protected and installed itself on first start: the
  manual describes a first boot that asks for the "Backup System" disk and then asks whether to
  key the boot disk to applications installed before (manual, addendum, "Step 2: Install GEOS 128
  2.0"). The source's read-me says the original loader refused to start from a copy and that a
  serial number was given to the kernel on first boot.
- This disk does not have that loader. Its boot code holds no check of the disk and no write
  (disk, step 2 above).
- The serial number is already in the kernel picture: the bytes at $9F54/$9F55 are $8D $FD,
  serial $FD8D (disk). That is the value the source has for GEOS 128 (`kernal/serial/serial1.s`).
  `GetSerialNumber` ($C196, code at $CBDD) reads it from there.
- The kernel has two traps that break it when the serial number code was tampered with (source,
  `config.inc` `trap1`/`trap2`, `kernal/files/files6a.s`). They compare the kernel with itself
  and do not touch the disk.
- The deskTop on this disk shows no install question on first start (measured, see the last
  section).
- Applications are keyed to the serial number the first time each is started; that writes the
  application's own disk, not the boot disk (manual, "Install Your Applications"; inferred that
  the applications on `APPS128.D64` may still ask for this).

## Drives accepted as device 8

- The boot code does not look at what the drive is. It sets the boot device's type to 1 (1541)
  and uses the 1541 driver that is in the boot image (disk, $2C0A).
- The 1541 driver works through the drive's VIA registers at $1800 and $1C00 and through 1541
  ROM routines at $F24B-$F98F. A 1571 has the same registers and, in its 1541 mode, the same ROM
  routines at those addresses (inferred from the driver clearing $180F bit 5, which only means
  something on a 1571; not checked against the 1571 ROM routine by routine). `READ128.TXT` names
  only the 1541 and 1541-II.
- `128 CONFIGURE` can tell the drive types apart (disk, record 0, code at $0B7F-$0C8E): it sends
  `M-R` to read drive memory 32 bytes at a time, 256 bytes from **$E580**, and looks for the
  characters `15` followed by two more digits; when nothing is found it reads again from
  **$A6C0**. `41` gives type 1 (1541), `71` type 2 (1571), `81` type 3 (1581), anything else $FF,
  no answer 0. The 1541-II ROM and the 1571 ROM both hold their model number in that range from
  $E580 ("CBM DOS V2.6 1541", "CBM DOS V3.0 1571") and the 1581 ROM holds it from $A6C0 ("CBM DOS
  V10 1581"); checked against the ROM files in the data folder.
- `128 CONFIGURE` carries its own copies of the disk drivers: record 2 is a 1541 driver (`M-E`
  to $03E2), record 3 a 1571 driver (`M-E` to **$03FF**, code sent to $0300-$06FF in 32 pieces of
  32 bytes; source `drv/drv1571.s`), record 4 a 1581 driver (`M-E` to $040F), record 5 the RAM
  disk driver (disk). The address after `M-E` on the bus tells which driver is in use: $03E2 or $03FF.
  Measured with a real-ROM 1571 as device 8: the driver does not change. `M-E` goes to $03E2
  before and after CONFIGURE has read the drive's model (see the last section). Why CONFIGURE
  keeps the 1541 driver for a 1571 (the saved configuration inside the file, or what it read at
  $E580-$E5DF): unknown.
- A CMD device as boot device: the boot code has extra paths for it ($2CE9, $2D2B). Not looked
  into further.

### Burst and 2 MHz

- None of the code on this disk touches the C128's fast serial registers: no access to $DC0C and
  none to $DC0E in the disk drivers (disk; the boot image, and the three drivers inside
  `128 CONFIGURE` were searched). GEOS 128 uses only its own protocol on $DD00.
  The one write to $DC0E in the kernel ($F3F3) is in the I/O set-up, not a disk routine: it writes $00 or $80 (the 50/60 Hz bit of the clock, from $0A03).
- The source has a separate burst driver, `drv/drv1571burst.s`; it is not on this disk.
- The 8502 is put at 1 MHz for every disk access: InitForIO writes 0 to $D030 and DoneWithIO
  puts the old value back (disk, $9492 and $9508). The keyboard scan does the same (source,
  `kernal/keyboard/keyboard1.s`).
- The KERNAL load of `GEOBOOT128` can use burst if the drive and the machine offer it: that part
  is the C128 KERNAL's own LOAD, not GEOS.

## Input driver and printer driver

- The joystick driver is already inside the boot image at $FD00-$FE7F. It is the file
  `128 JOYSTICK` (3 bytes differ, variables) (disk). So a joystick works with nothing loaded.
- The joystick driver reads **control port 1**: it writes $FF to $DC00 and reads $DC01 (disk,
  $FE11-$FE16; source `input/joydrv.s`). Bits 0-3 are the directions, bit 4 the button.
- `128 COMM 1351` reads the mouse through the SID registers $D419 and $D41A and the button
  through $DC01, and changes $DC00, $DC02 and $DC03 while it does (disk, file `128 COMM 1351`).
  So the mouse is in control port 1 too (inferred from $DC01 being the button port).
- Which driver is used after boot: "If you own a joystick, it will already have been activated"
  (manual). The chosen driver is the first file of its kind on the disk: "select input" "Moves a
  selected input device ... to the default position" and it "will remain the active input device"
  at the next boot (manual). On this disk `128 JOYSTICK` is the first input driver and `MPS-803`
  the first printer driver. That GEOS loads the first input driver file at boot is measured: on
  a disk copy where `128 COMM 1351` and `128 JOYSTICK` have changed places in the directory, the
  mouse moves the pointer straight after the boot, and the joystick driver's rest place of the
  pointer (0,0) becomes the mouse driver's (8,8)
  (`Geos128_Mouse1351_MovesThePointer_SelectsAnIcon_OpensTheGeosMenu_80Columns`).
- How far the pointer moves (measured, and read from the file `128 COMM 1351`, load address
  $FD00): one mouse count is 4 pixels across and 2 down on the 80-column screen, 2 and 2 on the
  40-column screen, at the pointer speed of this disk (`maxMouseSpeed` $8501 = $7F). The code at
  $FE2F-$FE56 doubles the count and halves it by `maxMouseSpeed` >> 5 through the table
  `01 01 01 00`; $FD8E-$FD95 doubles X when `graphMode` ($3F) bit 7 is set (80 columns).
- To pick another input driver without a working pointer (manual, "Step 3: Activate Your Mouse"):
  hold the Commodore key and press I; the "Select Input Device" box lists `128 JOYSTICK`,
  `128 COMM 1351 (a)` and `128 COMM 1351`; move the pointer with the cursor keys onto a name,
  press RETURN, move to OK, press RETURN. The (a) driver moves the pointer faster.
- Printer: "Choose select printer from the geos menu", click the driver name, click OK (manual,
  "Activating Your Printer Driver"). No keyboard shortcut is given for it.

## CONFIGURE (drive B, RAM disk)

From the manual (GEOS 2.0 manual, "CONFIGURE"; addendum, "The CONFIGURE 2.0 File") and the texts
inside the file (disk, record 1):

- Open `128 CONFIGURE` from the deskTop (double click, or select it and use open in the file
  menu). It also runs by itself at every boot because its type is auto-exec.
- The screen shows boxes for `Drive A`, `Drive B`, `Drive C` and a `RAM expansion` box showing the
  size found (`NONE`, 64K ... 512K).
- To add a drive: in the drive's box click `No Drive`; a box says "Plug in & turn ON new drive.
  (Must be set to device 8 or 9)" (for drive C: "8 or 10"); connect it and click OK. To remove
  one: click `No Drive`, "If you are able to, please turn OFF and/or unplug drive x."
- The kinds offered are 1541, 1571, 1581 and, with a RAM expansion, `RAM 1541`, `RAM 1571`,
  `Shadowed 1541` and `Dir Shadow 1581`. A RAM disk is made by picking `RAM 1541` or `RAM 1571`
  for a drive.
- The RAM expansion box has `RAM Reboot` and `DMA for "MoveData"`.
- `save configuration` in the file menu stores the set-up in the CONFIGURE file on the disk, so
  it is used at the next boot ("Unable to save configuration: Can't find "CONFIGURE" file." is
  the error text). `quit` in the file menu goes back to the deskTop.
- RAM expansion units named by the manual: 1750 (512K) and 1764 (256K).
- How CONFIGURE finds the RAM expansion and what it writes to it: unknown (not disassembled; the
  kernel's part is in the source under `kernal/reu/` and `kernal/128k/`). That it finds a 1750
  and makes a working RAM disk in it is measured, see "With the devices around the machine".
- At the boot `128 CONFIGURE` asks the device numbers 8, 9 and 10 what they are, with `M-R`
  messages for drive memory from $E580 and from $A6C0 (measured: the messages on the bus). A
  number that answers is taken for a drive.

### Keeping the RAM disk between sessions

Start the machine with `--expansion=reu1750 --expansion-file=<file>` (or `georam512`). The
memory of the expansion is read from the file at the start and written back when the machine
closes; a file that is not there yet starts as empty memory. The file must be exactly as
long as the memory (524288 bytes for both), any other length is refused.

That alone does not bring the RAM disk back, because of how GEOS starts:

- **A boot from disk (`RUN"GEOS128"`) empties the RAM disk.** `128 CONFIGURE` runs at every
  boot, and its routine that makes drive B a RAM 1571 ($07B7 in its first record, loaded at
  $0406) calls $098A whenever the drive is not a RAM 1571 already; $098A writes a new header
  ("RAM 1571", "GEOS format V1.0") to track 18 sector 0 and an empty directory block to
  18/1. Read from the program on the boot disk, and measured: after such a boot the RAM
  disk showed 0 files.
- **`BOOT"128 RBOOT"` starts GEOS from the expansion and keeps the RAM disk.** `128 RBOOT`
  (on the boot disk, load address $1C00) fetches 128 bytes from the expansion at $00BC40 to
  $C000 and jumps there. Those bytes, and the rest GEOS needs, are only in the expansion
  when RAM Reboot is on in CONFIGURE (bit 5 of `sysRAMFlg`, $88C4; CONFIGURE's code at $0D7E
  stores the reboot code only then). It is off at the start. With it off, `128 RBOOT` ends
  in BASIC's monitor (measured: "BREAK", the expansion held zero bytes at $BC40).
- **The box that turns RAM Reboot on is the LOWER one**, drawn beside the words "DMA for
  MoveData", not the one beside "RAM Reboot". Read from the standard `128 CONFIGURE` (second
  record, loaded at $11B6: box 1 at lines 133-143 flips bit 7, box 2 at lines 161-171 flips
  bit 5, the words "RAM Reboot" are written at line 141) and measured (a click on the upper
  box changed `sysRAMFlg` from $50 to $D0). Whether a real C128 shows the same crossing is
  not measured.

So: in CONFIGURE pick RAM 1571 for drive B, click the lower box under "RAM expansion", save
the configuration, close the machine; next time start with the same `--expansion-file` and
type `BOOT"128 RBOOT"`. The boot disk must be in drive 8 (GEOS loads the deskTop from it).
Test: `Geos128_ExpansionFile_ARamDiskWithACopiedFile_IsThereInANewMachine`.

## A hard disk (CMD HD)

The guide for users, with a faster way to copy `CONHD128.CVT`: [GEOS.md](GEOS.md#4-hard-disk).

Done on 2026-12-29 with the window and the console of the desktop program only, on the 40-column screen,
real-ROM 1571 as device 8, 1750 RAM expansion. The explicit tests `C128CmdHdInstallTests`,
`C128CmdHdDosTests` and `Geos128_CmdHd_AsDevice9_*` do the same on the 80-column screen.

GEOS uses a partition of the type 1581 on the hard disk as drive B: 790 Kbytes. The hard disk must be
device 9, and GEOS starts from the floppy on device 8 (CMD HD manual, section 5).

**What it needs.** Nothing of it comes with RetroCore; all of it is licensed software for own use.

| File | Where it goes | From |
|---|---|---|
| `cmd_hd_bootrom_v280.bin`, 32,768 bytes, the ROM of the drive | `Drives/CMDHD/ROMs` in the data folder | sold with the drive and by its present makers |
| `cmd-hard.d64`, CMD's utilities disk with LLFORMAT, CREATE SYS and HD-TOOLS | `Machines/C128/Disks` | `https://retro-bobbel.de/zimmers/cbm/demodisks/cmd/cmd-hard.d64.gz` |
| `CONHD128.CVT`, 23,414 bytes, the CONFIGURE that knows a CMD HD | a folder of its own | `https://cbmfiles.com/geos/geosfiles/CONHD128.CVT` |
| a copy of `GEOS128.D64` | `Machines/C128/Disks` | see "Where the disks come from" |

**The drive.** Machine > IEC Devices: the kind `lle1571` on 8 and `cmdhd` on 9. **New disk…** at number 9
makes a disk file of 19, 38, 95 or 191 MB and puts it in.

**The drive's system.** Put `cmd-hard.d64` in drive 8. Then:

1. Button **Install mode** at number 9. Wait until the ACTIVITY lamp stays off.
2. `RUN"LLFORMAT"`: RETURN, RETURN, `Y` RETURN, `Y` RETURN. It ends with FORMAT SUCCESSFUL.
3. `RUN"CREATE SYS"`: RETURN, RETURN, `N`. It ends with PRESS RESET ON HD TO REBOOT DOS.
4. Button **Configuration mode**. Wait until ACTIVITY stays off.
5. `RUN"HD-TOOLS.128"`, RETURN. In its menu:
   - `4`: a new partition. `+` changes the type until it says 1581, RETURN, a name, RETURN, `Y`.
   - `2`: the default partition is the 1581 one: `Y`, `+` or `-`, RETURN, `Y`.
   - `1`: the default device number is 9: `Y`, `-` three times (from 12), RETURN, `Y`.
   - `6`: the end.
6. Button **RESET**. About 25 seconds of machine time later `DIRECTORY U9` shows the partition.

**CONFIGURE.** The CONFIGURE on the GEOS disk does not know the drive.

1. Attach the kind `dir` on 10 and mount the folder with `CONHD128.CVT` in it. Copy the file onto the GEOS
   disk in drive 8:

   ```
   10 OPEN 2,10,2,"CONHD128.CVT,P,R"
   20 OPEN 3,8,3,"CONHD128.CVT,P,W"
   30 B$="":FOR I=1 TO 100:GET#2,A$:S=ST
   35 IF A$="" THEN A$=CHR$(0)
   40 B$=B$+A$:IF S THEN I=100
   45 NEXT:PRINT#3,B$;:IF S=0 THEN 30
   50 CLOSE 3:CLOSE 2:PRINT "COPIED ";S;DS$
   ```

   The file is 93 blocks long on both disks. Then eject the folder and detach number 10: GEOS with a RAM
   expansion waits for ever on a drive there that cannot run its code (see "GEOS and the drives of the machine").
2. Machine > Configure, Cards: `expansion` = 1750 REU. Save it in the setup (`machine.setup.save`).
3. Start GEOS. Drop `128 CONFIGURE` (2.0) in the waste basket; without that there is no room to convert.
4. Open `CONVERT`, choose `CONHD128.CVT`, `Convrt`, `YES`. The file is now `128 CONFIGURE` 2.1.
5. Open it. Drive B: 1581. File menu: `save configuration`, then `quit`.
6. Click the drive B icon: "This is a NON-GEOS disk. Convert it?" YES. The window shows 790 Kbytes free.

Do not press SWAP or RESET on the drive while GEOS runs (CMD HD manual, section 5).

A file copied onto drive B was there after the program was closed and the C128 started from its setup.

## Keys that work without a mouse

From the manual (addendum, "Step 2", "Step 3", "Keyboard Shortcuts" and Appendix B; GEOS 2.0
manual, menu summaries). The scan lost many key names; where a letter could not be read it says
so. "C=" is the Commodore key.

| Keys | What they do | Source |
|---|---|---|
| cursor right / SHIFT + cursor right | pointer right / left | manual, "Step 2" |
| cursor down / SHIFT + cursor down | pointer down / up | manual, "Step 2" |
| RETURN | click at the pointer; in a dialog box, the default button | manual; source `kernal/dlgbox/dlgbox1e2.s` |
| C= + I | select input device | manual, "Step 3" and Appendix B |
| C= + Z | file menu: open the selected file | manual, GEOS 2.0 menu summary (letter read from a garbled scan) |
| C= + O | disk menu: open the disk | manual (letter read from a garbled scan) |
| C= + A, C= + B | make drive A or drive B the open one | manual, "Keyboard Shortcuts" (garbled) |
| C= + SHIFT + A, C= + SHIFT + B | put drive C in the place of drive A or B | manual, "Activating Drive C" |
| CONTROL + A, CONTROL + B | copy the selected files to drive A or to drive B | manual |
| number keys 1-9, 0, SHIFT + 1-8 | go to disk note pad page 1-9, 10, 11-18 | manual |
| RUN/STOP | stop an operation that has started | manual |
| other C= + letter shortcuts for duplicate, rename, info, print, delete, undo delete, close, copy, validate, erase, format, select, page, RESET | exist, letters not readable in the scan | manual, Appendix B |

Notes:

- The cursor keys moving the pointer is stated by the manual for the dialog boxes and for the
  menus. In the kernel source only RETURN for the default dialog button was found; the cursor key
  handling is unknown in code (inferred to be in the deskTop or in the input driver).
- The `geos` menu has `switch 40/80`; no key is given for it. The 40/80 DISPLAY key is "only used
  when you boot" (manual, "Switching Column Modes").
- A joystick in control port 1 is the surest way for a test to move the pointer and click: the
  joystick driver is in memory from the start (disk).

## How far it boots in RetroCore today (measured)

Measured 2026-12-26 with the test bench in `tests/Geos/` (`Geos128Bench.cs`, tests in
`Geos128BootTests.cs`). Machine: C128 with the Norwegian KERNAL, real-ROM 1571 as device 8 (ROM
file `1571-rom.310654-05.bin`), attached with the 8502 starting first and the KERNAL trap off
(`C128RealRomDriveSettings`). The disk is a copy of `GEOS128.D64`. Times are emulated time since
the reset. The bench saves a picture of both displays every 2 seconds and writes them, with a
table of every sample, into `RetroCoreTestReports/C128/Reports/` and
`RetroCoreTestReports/C128/Screenshots/` in the computer's temporary folder.

**Result: GEOS 128 boots to the deskTop in 40 columns and in 80 columns, with nothing written to
the disk, and the deskTop answers the joystick.**

| Test | What it proves | Result |
|---|---|---|
| `Geos128_Boots_To_DeskTop_80Columns` | deskTop on the VDC screen, 640x200: drawn with the disk opened at 54 s, at rest at 68 s after the reset | passes |
| `Geos128_Boots_To_DeskTop_40Columns` | deskTop on the VIC screen, 320x200: drawn with the disk opened at 54 s, at rest at 68 s | passes |
| `Geos128_Boots_To_DeskTop_80Columns_BurstNotWired` | the same with the fast serial lines not wired: the KERNAL loads `GEOBOOT128` with the slow protocol; deskTop drawn at 140 s, at rest at 154 s | passes |
| `Geos128_DeskTop_JoystickButton_OpensTheGeosMenu_80Columns` | the joystick button in control port 1 opens the geos menu | passes |

The deskTop check is two fixed parts of the picture: the menu bar words `file view disk select
page options` and the disk window title `System 128` (`Geos128DeskTopCheck.cs`). It fails on every
sample before the deskTop has opened the disk and passes on every sample after.

### What the screen shows, stage by stage (80 columns, burst wired; 40 columns is the same within 0.2 s)

| Time | Screen | 8502 | Drive |
|---|---|---|---|
| 0 - 4.3 s | C128 start-up, then `READY.` | KERNAL and BASIC | idle loop of the ROM ($EC12-$EC2D) |
| 4.3 - 5.8 s | `RUN"GEOS128"` typed | | |
| 6 - 27 s | `SEARCHING FOR 0:GEOS128` | KERNAL burst load, loop at $F4BC/$F4BF | 1571 ROM burst send, loop at $9758-$975E; head moves from track 18 down to track 10 |
| 27.7 s | 40 columns: the VIC switches to bitmap mode and shows the uncleared bitmap memory for one sample; 80 columns: VDC register 25 is $87 (bitmap) from the next sample on | boot code at $2B89/$2BBA (the copy loops), then $FF00 = $7E | |
| 27.7 - 28.9 s | grey start pattern | SendCODE through the KERNAL ($E388, $FF00 = $4E, $D506 = $45): 27 messages, then one more | |
| 28.9 - 32 s | grey | GEOS fast loader, waiting loop at $965D/$9660 | GEOS drive code ($03D0-$03DA idle loop, $04D6/$04D9) and ROM $F55D-$F565 (find a block header) |
| 32.0 - 32.2 s | grey | three KERNAL messages `M-R` for $E580, $E5A0, $E5C0, 32 bytes each: `128 CONFIGURE` asks the drive what it is | back in the ROM |
| 33.5 s | grey | `M-E` $03E2 | drive code runs again (it was still in drive memory) |
| 36.1 - 37.7 s | grey | `M-W` 27 times for $0300-$065F, then `M-E` $03E2 | |
| 38 - 50 s | grey | fast loader ($965D/$9660) | reading, tracks 18 to 27 |
| 50 s | menu bar, clock `03/23/92 01:00 PM`, empty disk pad, printer and waste basket | deskTop code | |
| 52 - 54 s | window title `System 128`, `16 files, 0 selected, 123 Kbytes used, 42 Kbytes free`, eight file icons, disk icon | | reading tracks 2 to 30 |
| 66 s | the printer icon's name changes from `Printer` to `MPS-803` | | |
| 68 s on | no more change | GEOS main loop (addresses $C9F4-$CA12, $CE72-$CE79, `JMP` at $9D83), $FF00 = $7E, $D506 = $40; 2 MHz in 80 columns, 1 MHz in 40 columns | GEOS drive code idle loop $03D0-$03DA, motor off after 2 s, head on track 18 |

The other display: in 80 columns the VIC shows black once GEOS runs (after one sample of
unreadable characters at 27.7 s). In 40 columns the VDC picture is black from the reset to the
end; GEOS sets VDC register 25 to $80 and register 26 to $00 (black on black).

### Facts the run settled

- **No write during boot.** The drive's head was never switched to writing (VIA 2 CB2 never went
  low) in any of the four runs. So the questions left open above ("does `128 CONFIGURE` write at
  boot", "does the deskTop write when it opens the boot disk") are answered for this disk: no.
  The boot does not depend on the drive being able to write.
- **No install question, no copy check.** The deskTop opens the disk directly.
- **The 1541 driver stays in use with a 1571.** After `128 CONFIGURE` has read the drive's model
  with `M-R`, the next `M-E` still goes to $03E2 (the 1541 driver's entry), not $03FF (the 1571
  driver's). The code sent is $0300-$065F both times.
- **The real-ROM 1571 runs the GEOS 1541 drive code.** The drive ROM routines the code calls
  ($F24B-$F98F) do their work in the 1571 ROM 310654-05: every block the boot asked for was read, and the files it loaded ran.
- **Burst is used only by the KERNAL.** With the fast serial lines wired the KERNAL loads the two
  boot files in 21 s; not wired, in 107 s (373 bytes a second read off the bus). From the first
  `M-E` on the two runs take the same time (39 s to the deskTop at rest).
- **With burst wired the KERNAL also sends GEOS's first 27 `M-W` messages over the fast serial
  lines.** The bus sniffer (which reads the CLK and DATA lines only) cannot read them in that run;
  in the run without burst the same 27 messages read as `M-W` for $0300-$065F followed by `M-E`
  $03E2. The second batch (36 s) is sent the slow way in both runs.
- **KERNAL messages before GEOS** (read in the run without burst): `I`, `#`, `U1:13 0 01 00`
  (the KERNAL's look at the boot sector at reset), `UI`, `U0` + $1F + `0:GEOS128` (the KERNAL's
  fast load request) then `0:GEOS128`, and the same pair for `GEOBOOT128`.
- **40 or 80 columns** follows the 40/80 key as described above: `--column=80` gives $D505 = $37
  and the deskTop on the VDC, `--column=40` gives $D505 = $B7 and the deskTop on the VIC.
- **Input.** The joystick button in control port 1, pressed for a quarter of a second with the
  pointer where the boot leaves it (top left corner), opens the geos menu: `switch 40/80`,
  `GEOS info`, `deskTop info`, `select printer`, `select input` (shown with the shortcut C= I),
  `preference mgr`, `pad color mgr`, `alarm clock`.
- **Drive kinds.** The real-ROM 1571 and the real-ROM 1541 (ROM file `1541-II.251968-03.bin`)
  both boot GEOS as device 8 (`Geos128_Boots_To_DeskTop_80Columns_From1541`: deskTop at rest
  after 76 s; the KERNAL loads the boot files with the slow protocol). The read-me's remark
  about the 1541 and 1541-II could not be compared. The
  drives that are not real-ROM ones (`1541`, `1571`, `1581` kinds) cannot run GEOS's drive code,
  because they have no drive processor: not tried, inferred.

### Open points

- The first sample after the VIC switches to bitmap mode shows uncleared memory as a noisy
  picture. A real machine would show the same memory; not compared.
- What was tried after the deskTop is in the next section.

### How to run the tests

All GEOS tests are `[Explicit]` (each takes minutes): run them by name from the C128 test
project, for example `dotnet test --filter "Name=Geos128_Boots_To_DeskTop_80Columns"`. They need
the C128 ROMs in `Machines/C128/ROMs`, the drive ROMs in `Drives/1571/ROMs` (and
`Drives/1541/ROMs`, `Drives/1581/ROMs` for the tests with those drives) and the four disks in
`Machines/C128/Disks/GEOS128` under the RetroCore data folder, and fail with a text naming the
missing file otherwise. Every test works on copies of the disks in a temporary folder; the
files in the data folder are never mounted.

## With the devices around the machine (measured)

Measured 2026-12-26 with the tests in `tests/Geos/Geos128DeviceTests.cs`, each on copies of the
disks, 80-column screen, real-ROM 1571 as device 8. Every test writes a report and pictures
like the boot tests. The 1351 driver is made the first input driver on the disk copy before
the boot (the two directory entries change places), except in the "select input" test.

| What | Test | Result |
|---|---|---|
| 1351 mouse in control port 1 moves the pointer, a click selects an icon, a click on `geos` opens the menu | `Geos128_Mouse1351_MovesThePointer_SelectsAnIcon_OpensTheGeosMenu_80Columns` | passes |
| "select input" (Commodore key + I) writes the choice of `128 COMM 1351` to the disk, and a second machine started from that disk has the mouse | `Geos128_SelectInput_WritesTheChoiceToDisk_AndTheNextBootUsesTheMouse` | passes |
| `switch 40/80` to the 40-column screen and back | `Geos128_Switch4080_GoesToThe40ColumnScreenAndBack` | passes |
| preference manager, SAVE makes the file `Preferences`; second machine shows one file more | `Geos128_PreferenceManager_Save_WritesItsFile_AndItIsThereAfterARestart` | passes; see the note on colours |
| 1750 RAM expansion: `128 CONFIGURE` shows "RAM expansion: 512K", `RAM 1571` for drive B, `save configuration`, the RAM disk opens (331 Kbytes free); second machine has the RAM disk without being told | `Geos128_Configure_WithReu1750_MakesARamDisk_AndItIsThereAfterARestart` | passes |
| applications disk in a second 1571 (drive B): the deskTop opens it, `GEOWRITE 128` starts, a new document is typed into and saved by `quit`; the text is in the image file; second machine shows the document | `Geos128_GeoWrite_FromDriveB_NewDocument_IsOnTheDiskAfterARestart` | passes |
| geoWrite prints the document on the MPS-803 on device 4 | `Geos128_GeoWrite_PrintsTheDocument_OnTheMps803` | passes; see the note on the printed page |
| real-ROM 1581 as drive B with an empty `.d81`: GEOS finds the drive, converts the disk, copies a file onto it | `Geos128_Drive1581_AsDriveB_ConvertsTheDisk_CopiesAFile_AndItIsThereAfterARestart` | passes |
| VDC with 64 KB (`--vdc-ram=64`): boot to the deskTop; `pad color mgr` answers "This program runs in 40 column mode only. Switch modes?" (VDC registers 25/26/28 = $87/$E0/$2F as with 16 KB) | `Geos128_Vdc64K_BootsToTheDeskTop_AndPadColorManagerAnswers` | passes; no program on these disks was found that sets colours on the VDC |
| boot from a real-ROM 1541 as device 8 | `Geos128_Boots_To_DeskTop_80Columns_From1541` | passes |

Facts these runs settled:

- **Disk writes.** GEOS's own drive code writes through the real-ROM 1571's write head, and what
  it wrote is in the image file: "select input" changes sectors 18/1 and 18/9 (two write
  switches, the first with the drive's processor at $05F5); the preference manager's SAVE
  makes `Preferences` (sectors 6/3, 6/11, 18/0, 18/17 change).
- **Menus of the deskTop on the 80-column screen** (pointer places used by the tests): the word
  `geos` at (16,6); its items at x 40 and y 20 (`switch 40/80`), 74 (`select input`), 88
  (`preference mgr`), 102 (`pad color mgr`), 116 (`alarm clock`). After a menu opens GEOS puts
  the pointer on it itself.
- **RAM expansion.** `ramExpSize` ($88C3) is 8 after a boot with a 1750. After `RAM 1571` is
  picked for drive B, `driveType` of drive B ($848F) is $82 and `NUMDRV` ($848D) is 2.
- **GEOS and the drives of the machine.** `128 CONFIGURE` and the deskTop find out which
  drives exist by talking to the device numbers. A new C128 in RetroCore has one drive, on
  device 8; 9 to 11 hold nothing until a drive is added (how: the README of this folder,
  "Disk drives"). That matters to GEOS: with a RAM expansion the deskTop opens device 10
  when it starts and takes only "device not present" as "no drive" (deskTop code at $277F to
  $278F). When a machine still started with a plain drive on every number, GEOS sent its
  drive code to device 10 (27 `M-W` and `M-E` $03E2), which that kind of drive cannot run,
  and waited for ever at $969F (`EntTur2` in `drv/drv1571.s` of the GEOS source; measured
  2026-12-26). A drive added for GEOS must be a real-ROM kind.
- **Second drive.** With a second real-ROM 1571 as device 9, `driveType` is `01 02` (GEOS
  takes the boot drive for a 1541 and drive B for a 1571) and the deskTop shows both disks.
- **geoWrite 128** starts from drive B with no install question on these disk images, makes a
  document of the class `Write Image V2.1`, and `quit` in the `file` menu saves it.
- **1581.** At the boot GEOS reads the 1581's model from $A6C0, sets `driveType` of drive B to
  3 and sends its 1581 drive code (`M-W` for $0300-$04FF, `M-E` $040F). An empty disk with the
  1581's own format gives "This is a NON-GEOS disk / Convert it?"; YES writes "GEOS format V1.0"
  into the header sector, and the window shows 790 Kbytes free.
- **Note on colours after the preference manager.** After SAVE and then EXIT on the 80-column
  screen, VDC register 26 is $34 (blue on green) where it was $E0, and it is $34 again at the
  next boot from the saved `Preferences`. Without SAVE, EXIT leaves $E0. Read from the file
  `preference mgr` (load address $4A00): SAVE ($4ED0, $4F08) copies the bytes at $5F67 and
  $5F68 into the file's data; only the routine at $4E08 writes those two bytes, and it runs at
  EXIT, not before; in the program file they hold $34 and $85, which look like left-over bytes
  of other code (measured in memory before and after SAVE: $34, $85, with the 40-column
  colours `screencolors` still $BF). So a SAVE before the first EXIT stores $34 as the
  80-column colours. After the EXIT `scr80polar` ($88BC) is $00 where it was $40 and
  `scr80colors` ($88BD) is $34: the stored values, so the saved file is read back when the
  manager ends (inferred from the values; that path was not followed in the code). This is
  the program's own doing as far as its bytes show; a real C128 was not compared.
- **Note on the printed page.** GEOS prints a line as bit image rows of 7 dots, and the printer
  model feeds 7 dots after each, so the rows meet. A white gap that an earlier PDF had between
  them came from the drawing of the PDF, not from the printer, and is fixed; the test checks
  that the rows are whole steps of 7 dots apart.

Tried later, with the tests named in [GEOS.md](GEOS.md#11-what-was-tested): geoPaint, the desk
accessories, the spell checker and write utility disks, a 512 KB geoRAM, the CMD HD.

Not tried: "select printer", a boot with the 1581 as the only drive (there is no GEOS boot `.d81`
on these disks).
