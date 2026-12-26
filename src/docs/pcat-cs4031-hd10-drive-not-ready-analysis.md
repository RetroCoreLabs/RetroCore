# PC/AT 486 CS4031 board: hd10.img gives "DRIVE NOT READY ERROR"

Written 2026-11-18. Sections 1 to 6 were research only (reading the source and the bytes).
**The section "Measured answer" just below was measured the same day** and replaces the
guesses in sections 3 and 4 where they differ. Anything not proven is marked **not verified**.

## Measured answer (2026-11-18, traced)

How it was measured: the explicit diagnostic
`PcAtHd10BiosSettingsTests.Diagnose_Hd10_WithSavedCmos_TraceTheBoot` builds the CS4031 board
with the AMI BIOS, loads a COPY of the saved CMOS file (`cmos-pcat486-cs4031.bin`: 0Eh = 00h,
10h = 40h "A: 1.44 MB", 12h = F0h / 19h = 20h "C: type 32"), mounts copies of `hd10.img` and
`pcdos330.img`, and logs every INT 13h call with its answer (AH, CF), every floppy controller
and IDE port access and every CMOS 0Eh access. The run setting `TraceFolder` names the folder
with the copies; `TraceFloppy=none` and `TraceHardDisk=none` leave a drive empty.

**What the BIOS does, step by step, with the saved settings (before the fix below):**

1. Power-on test of drive C: INT 13h AH=14h, 09h (set parameters for type 32: 15 heads,
   17 sectors), 11h, 08h, then **AH=04h verify, cylinder 1022, head 14, sector 17** (CX=FED1h,
   DH=0Eh), the end of a type-32 drive.
2. Our drive answered that verify with **success** (AH=00h), although the 306 x 4 x 17 drive has
   no such sector. **That was our bug**: READ VERIFY (40h/41h) never checked the address. ATA-1
   (X3T10 791D rev 4c, §9.19) says verify is "identical to the Read Sectors command, except that
   DRQ is never set"; a sector the drive does not have is ID Not Found.
3. Boot (INT 19h at F000:F727): the saved boot order is A: first. With pcdos330.img in A: the
   first read answers 06h (disk changed, normal), the second reads the boot sector, and **PC-DOS
   3.30 starts from the floppy** and asks for the date. The 360 KB disk in a drive the CMOS calls
   1.44 MB was read correctly.
4. With A: empty, the A: read answers **80h** (time out, no diskette), the BIOS reads C:'s
   master boot record and the DOS boot sector (both on cylinder 0, the same place under 4 or
   15 heads), and DOS's boot sector then reads cylinder 1 under the BIOS's 15 heads, which on
   this 4-head disk is another place. **The start then stops with nothing on the screen.**

**After the fix** (`AtaDevice.VerifySectors`; and the Error register now holds IDNF alone for a
missing sector, not IDNF + ABRT, ATA-1 §7.2.9, so the AMI BIOS reports 04h "sector not found"
instead of 01h "bad command"): the power-on test's verifies of sectors 17 down to 1 all answer
04h, and the BIOS stops with **"C: drive error / Press <F1> to RESUME"**, as a real board with
a real 306 x 4 x 17 drive set up as type 32 does. CMOS 0Eh bit 3 stays clear, so after F1 the
boot still tries C: (step 4 above). With pcdos330.img in A: and F1, DOS starts from A:.

**Where "DRIVE NOT READY ERROR" comes from, measured:** it needs the A: read to answer 80h (no
diskette in A:) AND the hard disk to be skipped or to fail. With NOTHING mounted the power-on
test shows "HDD controller failure", sets CMOS 0Eh bit 3 (seen: 08h), and after F1 the boot
skips C: and prints exactly "DRIVE NOT READY ERROR / Insert BOOT diskette in A: / Press any key
when ready". So the screen that was seen means that at power-on time **A: held no diskette and
the BIOS found no drive C:** (or C: could not be read). With hd10.img and pcdos330.img both in
their drives at power-on, that screen does not come, with the saved settings or with the right
ones. Why the drives were empty in that run is **not verified**: in the desktop app the saved
disks are mounted after the machine has started (`RestoreMachineMedia` runs after
`BootMachine`), so whether the BIOS's power-on test can run before the mount is the next thing
to check.

**The right BIOS settings for hd10.img** (proven by `AmiBios_Hd10_WithType1And360Floppy_
BootsPcDosToTheCPrompt`): Hard Disk C: type 1 (306 cylinders, 4 heads, 17 sectors, 10 MB),
Floppy Drive A: 360 KB. PC-DOS 3.30 starts from C: to the `C>` prompt. The mismatched settings
(type 32, 1.44 MB, A: empty) are pinned by `AmiBios_Hd10_WithType32And144Floppy_FailsWith
CDriveError_AndDosNeverStarts`: "C: drive error", F1, no DOS. Both tests are `[Explicit]`.

**What was changed for the user:** nothing in their settings (decided by Ronny). When the saved
BIOS settings do not match a mounted disk, the status line now says so and says how to fix it
in the BIOS setup (part B of the same work).

## What was seen

Board `pcat486-cs4031`, AMI BIOS file `CHIPS_1.AMI` (65 536 bytes). Hard disk C: is
`hd10.img` (10 653 696 bytes). Floppy A: holds `pcdos330.img`. The screen shows
"DRIVE NOT READY ERROR" and then "Insert BOOT diskette in A:", twice. The BIOS summary
says "Hard Disk C: Type : 32".

## Short answer

There are **two separate faults**, and the message names neither of them directly.

1. **Hard disk: the CMOS says type 32, the disk is type 1.** The saved CMOS file was kept,
   so the machine did not write the right type. The drive is built 306 x 4 x 17; the BIOS
   believes it is 1024 x 15 x 17. The hard disk boot fails silently (why exactly is
   **not verified**, see section 3).
2. **Floppy: the saved CMOS says drive A: is a 1.44 MB drive, the disk is a 360 KB disk.**
   "DRIVE NOT READY ERROR" is chosen from the result of the **floppy A:** read, not the
   hard disk (section 4). Why that read gives a "not ready" class error is **not
   verified**.

## 1. The drive type table in CHIPS_1.AMI

File offset = offset in segment F000 (the 64 KB image ends at FFFFF). The table is at
**F000:E401**, 16 bytes per type, type 1 first: bytes 0-1 cylinders, byte 2 heads, bytes
5-6 write precompensation, bytes 12-13 landing zone, byte 14 sectors per track.

| Type | File offset | Bytes | Cyl | Heads | Sectors | Size |
|---|---|---|---|---|---|---|
| 1 | E401 | `32 01 04 00 00 80 00 00 00 00 00 00 31 01 11 00` | 306 | 4 | 17 | 20 808 sectors, 10.2 MB |
| 32 | E5F1 | `00 04 0F 00 00 FF FF 00 08 00 00 00 00 04 11 00` | 1024 | 15 | 17 | 261 120 sectors, 127.5 MB |

hd10.img is 10 653 696 / 512 = **20 808 sectors = exactly type 1**. Its partition table
agrees: one FAT12 partition (type 01) from cylinder 0 head 1 sector 1 to cylinder 304
head 3 sector 17, signature 55AA present.

## 2. Where type 32 came from

Code: `src/Machines/IbmPc/RetroCore.Machines.PCAT/src/PcAtMachineBase.cs`.

- `ReadBiosDriveTypes` reads the table above out of the BIOS (it checks the first entry is
  306/4/17, which CHIPS_1.AMI passes).
- `TryChooseDriveType` picks the smallest type that holds the image. For 20 808 sectors
  that is **type 1** (exact fit; type 23, 306/4/17 too, loses the tie to the classic type).
- `MountHardDiskFile` builds the drive with that geometry (`AtaDiskConfig` 20 808 sectors,
  306/4/17) and calls `WriteCmosDriveType`.
- `WriteCmosDriveType` **does not write the CMOS when `_cmosFromBattery` is set**, that is
  when the CMOS was loaded from the saved file. It only logs "the saved CMOS keeps its drive
  type; set it in the BIOS setup". This is on purpose: a real board never changes its CMOS
  when a drive is fitted.

The saved file `Nvram\cmos-pcat486-cs4031.bin` holds 12h = F0h and 19h = 20h, so the BIOS
reads type 32. The type 32 was put there earlier, by the user in BIOS setup or by a mount of
a bigger disk while the CMOS was still the machine's own defaults (which one is **not
verified**; the board's config file now names `os2-warp3-ami486.img`, and its size was not
checked). So the machine does not *pick* 32; it keeps what was saved, and the drive and the
CMOS then disagree.

Same file, same rule for the floppy: `MountFloppy` writes CMOS 10h from the image size only
when the CMOS is not from the saved file. The saved file has 10h = 40h: **A: = 1.44 MB**,
B: none. `FitFloppyDrivesToCmos` then fits an 80-track drive. `pcdos330.img` is 368 640
bytes, a 360 KB 5.25" disk.

## 3. How our IDE drive answers the type-32 shape

Code: `src/Buses/RetroCore.Buses.ATA/src/AtaDevice.cs` and
`src/Devices/RetroCore.Devices.ATA/src/AtaHardDisk.cs`.

- **INITIALIZE DRIVE PARAMETERS (91h)** (`RunCommand`): takes any shape. It stores heads =
  (drive/head register & 0Fh) + 1 and sectors = sector count, sets status Ready + Seek
  Complete, no error, interrupt. For type 32 it accepts 15 heads, 17 sectors without
  complaint.
- **Reads** (`BeginRead` / `ComputeLba`): the CHS address is turned into a sector number
  with the heads/sectors from 91h. A sector number at or past `TotalSectors` (20 808)
  ends the command with Error = ID Not Found + Aborted (14h), status Ready + Seek
  Complete + Error. **The drive never reports "not ready"**: DRDY is always set.
- Inside 20 808 but past the end of the file: reads as zeros (`AtaHardDisk.ReadBlock`).
  Not the case here, the file is the full 20 808 sectors.
- **SEEK, RECALIBRATE and READ VERIFY** answer success at once with no range check.

With 15 heads / 17 sectors, cylinder 0 head 0 sector 1 is still sector 0, and the partition
start (C0 H1 S1) is sector 17 under both shapes. So the boot sector and the partition boot
sector **can** be read under type 32. What makes the BIOS give up on the hard disk is
therefore **not verified**. Candidates, in order of what the code makes likely:

- the AMI POST tests the drive at the far end of its type (cylinder 1023 / head 14), gets
  ID Not Found from us, marks the drive failed, and the boot code then skips it. The boot
  code does skip the hard disk when CMOS 0Eh bit 3 is set (section 4). The saved CMOS has
  0Eh = 00h, so if this bit is set it is set during this POST. I did not find the place in
  the ROM that sets it (a byte-pattern search for "read CMOS 0Eh / OR 8" found nothing; this
  is a search, so it proves nothing either way).
- the INT 13h read of sector 1 itself returns an error. Nothing in our drive explains that
  for C0 H0 S1.

**What a real drive does.** No ATA standard or drive manual is in the media Manuals folders
(only Cirrus, IBM Options and Adapters, Sound Blaster) and none in the repo docs; the
repo only quotes X3T10 791D rev 4c (ATA-1) §7.2.13 and §9.12 for 91h ("the drive sets BSY,
saves the parameters, clears BSY, and generates an interrupt"). That text agrees with what
we do on 91h. From memory, **not verified against the document**: later ATA versions say
that if the requested translation is not supported the drive fails media access commands
with ID Not Found until a valid one is set, and a sector outside the drive's range gives ID
Not Found. Both match our model. **So our drive is most likely not the cause, and it never
says "not ready"**; the real fault on the hard disk side is the CMOS/drive disagreement.
The ATA documents should be fetched into the PCAT Manuals folder to settle this.

## 4. Where "DRIVE NOT READY ERROR" is printed in CHIPS_1.AMI

Strings (file offset = F000 offset):

| Offset | Text |
|---|---|
| 7250 | "  DISKETTE BOOT FAILURE" |
| 7268 | "  INVALID BOOT DISKETTE" |
| 7280 | "  DRIVE NOT READY ERROR" |
| 7298 | "Insert BOOT diskette in A:", CR LF, "Press any key when ready " |

The boot code (INT 19h path) at **F000:F758** (disassembled from the file):

```
F773 xor dx,dx / xor ax,ax / int 13h         ; reset
F779 mov al,cs:[B198] / call 8300 / je F7CA  ; boot order: C: first -> F7CA
; --- A: first ---
F782 call F810                               ; read A: sector 1
F785 si=7250, jcxz F792                      ; four failures -> DISKETTE BOOT FAILURE
F78A si=7268, jnc F7F9                       ; read OK -> check sector, boot
F78F si=7280                                 ; error code with bit 7 -> DRIVE NOT READY
F792 read CMOS 0Eh, test al,8, jnz F7AD      ; hard disk marked failed -> skip it
F79B dl=80h, call F810, jcxz/jc F7AD
F7A4 cmp es:[bx+1FE],AA55 / je F808          ; boot the hard disk
F7AD int 18h                                 ; prints [si], then 7298, waits for a key
; --- C: first ---
F7CA same hard disk try (CMOS 0Eh bit 3, read, 55AA)
F7E5 dl=0, call F810                         ; then A:
F7EA si=7250 if four failures, si=7268 if OK, else si=7280; int 18h
; --- read one sector, up to four tries ---
F810 cx=4: int 13h AX=0201h CX=0001h; on error reset (AH=0) and
     shl ah,1 / jc -> stop early with CX not zero
```

INT 18h points (vector table at FEF3) to E000 -> F73B, which, when called from F7AD, goes
to F7B2: print the message in SI, print "Insert BOOT diskette in A:", wait for a key, start
again at F758. That loop is why the text comes more than once.

So, as far as can be read statically: **"DRIVE NOT READY ERROR" means the INT 13h read of
floppy A: (DL=0) failed with an error code that has bit 7 set** (80h is the floppy "time out
/ drive not ready" code in the IBM BIOS convention), and the hard disk try also did not
boot. In both boot orders the message comes from the floppy result. The hard disk failure
itself prints nothing.

Why the floppy read gives a bit-7 error is **not verified**. What the code shows: the BIOS
drives A: as a 1.44 MB drive (500 kbit/s), the disk is 360 KB (250 kbit/s), and
`UPD765FDC` ends a read at the wrong rate with "missing address mark" after its sector-not-
found time. A missing address mark is normally code 02h, not 80h. Whether the AMI floppy code
times out before our controller finishes, or tries other rates, or maps the status
differently, needs a trace of the INT 13h AH and the FDC result bytes.

## 5. Fix plan

The root cause is **the saved CMOS describing drives that are not the ones fitted**: a
type-32 hard disk and a 1.44 MB floppy drive, with a type-1 disk and a 360 KB disk in them.
On a real board this is a user setup error, and the real BIOS would fail the same way.
So: no change to how the machine writes the CMOS, and no special case for hd10.

Steps, in order:

1. **Measure before changing anything.** On the CS4031 board with this saved CMOS, record
   (a) every ATA command with its CHS and our answer during POST and the boot, (b) every
   INT 13h call and its AH return, (c) the FDC result bytes of the A: reads, (d) CMOS 0Eh
   after POST. This settles sections 3 and 4 and says which piece, if any, is our bug.
2. **If the floppy read returns a bit-7 code because our FDC is too slow or never ends**,
   that is our bug: fix the FDC timing/termination against the 82077AA / uPD765 data
   sheets. If instead the BIOS really reports 80h for a wrong-density disk, that is the
   hardware behaviour and stays.
3. **If the AMI POST tests the last cylinder and gets ID Not Found**, our drive is behaving
   as a real 306/4/17 drive would; the BIOS is right to fail it. No drive change.
4. **Make the mismatch visible to the user** (not a workaround: it does not change what the
   machine does). When a disk or diskette is mounted and the saved CMOS keeps a type that
   does not match it, show a plain on-screen note, as `ShortHardDiskNote` already does for
   a short image: "C: is set to type 32 (1024 x 15 x 17, 127 MB) in the BIOS setup; this disk
   is type 1 (306 x 4 x 17). Set type 1 in the BIOS setup." Same for A: (1.44 MB drive, 360 KB
   disk). Today it is only a log line. This needs a decision from Ronny (wording, and whether
   it is wanted).
5. Fetch the ATA-1 (X3T10 791D) and ATA-2/3 documents into the PCAT Manuals folder and quote
   the 91h and ID Not Found rules in `AtaDevice.cs`.

## 6. Test to add

In `src/Machines/IbmPc/RetroCore.Machines.PCAT/tests/PcAtCs4031BoardTests.cs`, using the
helpers in `AmiCs4031Setup.cs` (`PreparedBoard`, `SetDrivesAndRestart`, `RunUntil`):

- **`AmiBios_BootsPcDosFromHd10_WithType1`** (Explicit, runs minutes): fresh board, mount
  `hd10.img` from the media HardDisks folder (fail, not skip, when it is missing, naming the
  folder, as the other hard disk tests do), set C: = type 1 and boot order C: first in the
  BIOS setup, no diskette, restart, and wait for the PC-DOS prompt `C>`. Proves the drive,
  the BIOS and the type-1 geometry boot together.
- **`AmiBios_Hd10WithType32_FailsTheWayARealBoardDoes`** (Explicit): same disk, C: = type 32
  in setup. Assert what step 1 measured (expected: no boot from C:, the INT 18h text). This
  pins the mismatch behaviour so a later change cannot hide it.
- If step 1 shows our FDC causes the bit-7 floppy error: a unit test in
  `Chips.Nec/tests/UPD765FDCTests.cs` for a READ DATA at the wrong data rate that asserts the
  result phase, ST0/ST1 and the interrupt arrive within the data sheet's time.

## Files read

- `src/Machines/IbmPc/RetroCore.Machines.PCAT/src/PcAtMachineBase.cs`
  (`ReadBiosDriveTypes`, `TryChooseDriveType`, `WriteCmosDriveType`, `MountHardDiskFile`,
  `MountFloppy`, `FitFloppyDrivesToCmos`)
- `src/Buses/RetroCore.Buses.ATA/src/AtaDevice.cs` (`RunCommand`, `BeginRead`,
  `ComputeLba`, `AbortCommand`)
- `src/Devices/RetroCore.Devices.ATA/src/AtaHardDisk.cs`
- `src/Chips/RetroCore.Chips.Nec/src/Floppy/UPD765/UPD765FDC.cs` (data rate check)
- `Nuget/BUGS.md` (ATA busy time row)
- The BIOS file, the saved CMOS file, hd10.img and pcdos330.img in the user's RetroCore
  media folder for the PC/AT.
