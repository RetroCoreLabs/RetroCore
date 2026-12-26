# RetroCore.Devices.S370.Dasd

IBM count-key-data disk drives (2311, 2314, 3330, 3330-11, 3340, 3350, 3375, 3380, 3390) behind
their storage control (2841, the 2314's own, 3830 Model 1 and Model 2, 3880, 3990) as one device
on the S/370 channel (`RetroCore.Buses.S370Channel`).
Volumes are CKD image files opened with `RetroIO.Storage.Ckd`.

## Attaching it to a machine

```csharp
var disk = new S370Dasd(S370DasdProfile.Ibm3350(), () => machineTimeNs);
channels.Attach(0x190, disk);
// also clock "disk" on the machine scheduler (it is an ISchedulableDevice)
disk.Mount(CkdImage.Open(path, writable: true));
```

The disk must be clocked on the machine's scheduler (`ISchedulableDevice.Clock`): device end
after a seek and control unit end after an erase come from there. Mounting a volume raises the
not-ready-to-ready status, so the program sees one interruption from the drive after a mount.

`CkdImage.Open` (RetroIO) waits when Windows says another program holds the file (often the
virus scanner just after the file was written): it tries again for up to 2 seconds, then passes
the error on unchanged.

The clock must return the same machine time (ns) the channel subsystem's scheduler ticks carry.
The disk implements `IS370ChainAwareDevice`: the channel subsystem calls `ChainEnded()` when a
channel program ends, which resets the file mask, the write prerequisites and the no-record-found
index count (GA26-1592-5 page 28).

## Commands built (GA26-1592-5 page numbers unless noted)

| Command | Code | Source |
|---|---|---|
| No-op, Recalibrate, Seek, Seek Cylinder, Seek Head | 03 13 07 0B 1B | pp 22-26 |
| Set File Mask, Set Sector, Read Sector, Restore | 1F 23 22 17 | pp 28-30, 48 |
| Space Count (3830, 3880) | 0F | p 27, GA26-1661-9 p 4-11 |
| Read and Reset Buffered Log (24 bytes; 32 on the 3990; not 2314/2841) | A4 | p 50, Figure 32 p 97; GA26-1661-9 p 4-64; SVA reference pp 182-194 |
| Search HA / ID Equal / High / Equal or High | 39 31 51 71 (+80 multitrack) | pp 34-37 |
| Search Key Equal / High / Equal or High | 29 49 69 (+80) | pp 38-40 |
| Read HA, Count, R0, Data, Key and Data, CKD | 1A 12 16 06 0E 1E (+80) | pp 41-46 |
| Read IPL | 02 | p 47, GA26-1661-9 p 4-56 |
| Read Multiple CKD (3880 only) | 5E | GA26-1661-9 p 4-54 |
| Write R0, Write CKD, Erase, Write Data, Write Key and Data | 15 1D 11 05 0D | pp 55-60 |
| Sense (24 bytes; 32 on the 3990) | 04 | p 49, Figures 22-26; GA26-1661-9 ch 9, 12; 3990: SVA reference pp 44, 145-165 |
| Sense ID (3880 seven bytes; 3990 twelve bytes) | E4 | GA26-1661-9 p 4-58; 3990: SVA reference pp 45-46 |
| Read Device Characteristics (3990 with 3390 models 1, 2, 3, 9 and other sizes) | 64 | SVA reference pp 35-42, Appendix A pp 223-224 |
| Device Reserve / Release on a 3830: command reject (no two-channel switch) | B4 94 | pp 51-52 |
| Write Home Address | 19 | p 54, GA26-1661-9 p 4-72, Memorex 3890-2 p 3-66 |
| Read / Write Special Home Address (3375, 3380, 3390) | 0A 09 | GA26-1661-9 pp 4-48, 4-74; Memorex 3890-2 pp 3-76 to 3-79 |
| Define Extent, Locate Record, Write Update Data / Key and Data, Write CKD Next Track (3880 with the speed matching buffer; 3990) | 63 47 85 8D 9D | GA26-1661-9 pp 4-23 to 4-31, 4-85 to 4-87; Memorex 3890-2 pp 3-5 to 3-21, 3-68 to 3-70 |
| Locate Record Extended, Read Track (3990) | 4B DE | reference behaviour (see below); Memorex 3890-2 pp 3-60, 3-61 |
| Diagnostic Control (3880 with 3330, 3350, 3380; 3990), Diagnostic Sense/Read (3990) | F3 C4 | GA26-1661-9 p 4-91; SVA reference pp 48-56; Memorex 3890-2 pp 3-78 to 3-84 |
| Reset Allegiance, Sense Subsystem Status, Set Subsystem Mode, Read Configuration Data (3990) | 44 54 87 FA | Memorex 3890-2 p 3-45; SVA reference pp 57-64, 71-73, 79-88, 100-106 |

Also modelled: file mask (p 28), multitrack and end of cylinder (p 66), end-of-file unit
exception (p 69), no record found after two index points (Figure 24), invalid track format,
the chaining prerequisites for writes, erase of the rest of the track after a format write.

## The 3990 source

IBM's own 3990 reference (GA32-0099, also GA32-0274 for the 3990-3/-6) was not found. The
3990 is built from the reference of a control unit made to be compatible with the IBM 3990
Model 3, which documents that interface and marks where it differs: **StorageTek 9500 Shared
Virtual Array Reference, MP4005C (June 2000)** ("SVA reference"). Its Memorex counterpart, the
**Memorex 3890-2 Product Reference Manual (1990)**, agrees on the Sense and Sense ID lengths
and the Sense ID layout. Kept under `Machines/S370/Downloads/docs.oracle.com/` and
`Downloads/bitsavers/Memorex-3890-2/` in the media folder.

What the 3990 gives:

- **Sense**: 32 bytes. Every unit check this drive raises is a program check (command
  reject, file protected, end of cylinder, no record found, invalid track format), which the
  SVA reference reports in the 24-byte compatibility layout (format 0, page 145): bytes 0-2
  and 7 as on the 3880; byte 4 the device (the drive does not know its channel address, so
  `PhysicalDrive` is given); bytes 5-6 the last seek address (cylinder 2048-256 in byte 6
  bits 0-3, head in bits 4-7, page 153); byte 27 bits 0-2 (compatibility layout, device valid,
  track valid, page 161); bytes 29-31 the track address (page 162). A Sense with no unit check
  before it is "unsolicited", format 0 message 0 (page 44).
- **Sense ID**: FF 3990 CC 3390 *model* 00 40 FA 01 00 (page 46 Table 2-15). Without a volume,
  bytes 4-6 are zero (page 45).
- **Read Device Characteristics**: Table A-1 for the model the volume's cylinders give
  (1113, 2226, 3339 or 10017 primary cylinders, with or without the alternate cylinders);
  another size is the smallest model that holds it with its own cylinder count.
- **Cache**: the cache and the nonvolatile storage are reported off line ("disabled for
  maintenance"), so the cache mode bits of Define Extent change nothing and Set Subsystem
  Mode cannot turn them on.

**Chosen, not from a source:** the storage control is a 3990 Model 3 on a synchronous channel
(model byte CC; the SVA reference documents only the Model 3); the bytes the SVA reference
fills with its own hardware (sense bytes 11-12 cluster and cache size, 15-16 maker, 17-19
serial number, 20-21 subsystem ID, 22-23 fault symptom code, 26 configuration; Read Device
Characteristics bytes 54-57 SVA features and "real" codes) are zero; in an unsolicited sense
bytes 29-31 stay zero with byte 27 bit 2 off.

## Status the drive raises on its own

| What | 3830 (3330) | 3880 (3350, 3380), 3990 |
|---|---|---|
| Seek, Seek Cylinder with motion | channel end at once, device end when the arm arrives, busy meanwhile (pp 14, 24) | channel end and device end at once; the arm moves with the next Set Sector, search, read, write or Space Count, or when the chain ends; a command meanwhile gets busy and then a device end (GA26-1661-9 pp 4-5, 4-6, 2-8, 2-9) |
| Recalibrate | channel end, device end at cylinder 0 (p 23) | the same (GA26-1661-9 p 4-4) |
| Volume mounted (not ready to ready) | device end (p 15; attention "not used by the 3830") | 3380, 3390 (Memorex 3890-2 p 3-4): attention, device end, unit exception (pp 2-5, 2-6); 3350: device end (p 2-9) |
| New chain while the rest of a track is erased after a format write | busy and status modifier, control unit end when index comes round (p 19) | the same (GA26-1661-9 pp 2-7, 2-9); 3990 the same (GC26-4497-0 p 15: control unit busy while the storage path is busy; that the erase holds the path is taken from the 3880) |

Read and Reset Buffered Log counts Seek commands and key and data bytes read or searched; its
error and overrun counts are always zero because the emulated drive has none.

## Rotation and timing

Record positions come from the manuals' track-layout formulas (GA26-1592-5 p 70 for 3330,
GA26-1661-9 p 5-9 for 3330/3350/3380, GX26-4577-0 for 3390). Times:

| Drive | Seek 1 / average / full (ms) | Revolution (ms) | Source |
|---|---|---|---|
| 3330 | 10 / 30 / 55 | 16.7 | GA26-1592-5 p 3 |
| 3350 | 10 / 25 / 50 | 16.7 | GX20-1983-0 |
| 3380 | 3 / 16 / 30 | 16.6 | GA26-1664-3 Figure 15, GX26-4577-0 |
| 3390 | 1.5 / 9.5 / 18 | 14.1 | GX26-4577-0 |

**Two timing modes** (`InstantTiming`, the machine's `disk-speed` setting). Real: the times
above pass in machine time. Instant (the machine's default): the same rotation model runs on the
disk's own time, which runs ahead of machine time by what the commands took, so the records
found, the orientation, the index count and the status bytes and their order are those of real
timing, but a command ends after zero machine time, and a seek's device end and the end of the
erase after a format write come at the next scheduler tick. A busy that real timing presents to a
command that comes while a seek or erase is still going does not happen in instant timing,
because it has already ended. Between commands the disk turns with machine time in both modes.

**Chosen, not from a manual:** the seek curve between the three figures (straight lines,
average at one third of the cylinders); the split of a record's cells into count, key and data
parts; 3390 R0 position and 224 sectors; the 3380 spindle/actuator mapping in sense byte 4;
Seek Head counting as a Seek in the buffered log, Recalibrate not; buffered log byte 18 = 0
(interface A); a Space Count argument shorter than three bytes taken as zero in the rest.

## Drive profiles

| Profile | Control unit | Track rule | Sense | Timing | Source |
|---|---|---|---|---|---|
| `Ibm2311()` | 2841 | 61 + 537 (KL+DL)/512 (+20 with a key), last record KL+DL (+20); 3625 a track | 6 bytes, Figures 15-16 | 25 ms turn; seek 25/75/135 ms | GA26-5988-7, X20-1705-1 |
| `Ibm2314()` | 2314 | 101 + 2137 DL/2048 (146 + 2137 (KL+DL)/2048 with a key), last record DL (45+KL+DL); 7294 a track | 6 bytes, Figure 23 | 25 ms turn; seek 25/75/135 ms | A26-3599-4 pp 12-13, 19, 24 |
| `Ibm3330()` | 3830-1 | KL+DL+135/191, 128 x 105 cells | 24 bytes | 16.7 ms; 10/30/55 ms | GA26-1592-5 |
| `Ibm3330Model11()` | 3880 | as the 3330 | byte 6: cyl 512, 256 | as the 3330 | GA26-1661-9 ch 8, p 4-59; GA26-1615-3 |
| `Ibm3340(bool)` | 3880 | KL+DL+167/242, record 1 at 353, 64 x 140 cells | ch 10 | 20.24 ms; 10/25/50 ms | GA26-1661-9 p 5-9, ch 10; GA26-1619-4; GX20-1979-0 |
| `Ibm3350()` | 3880 | KL+DL+187/267, 128 x 156 cells | ch 9 | 16.7 ms; 10/25/50 ms | GA26-1661-9 |
| `Ibm3350On3830Model2()` | 3830-2 | as the 3350 | Figures 32-37 | as the 3350 | GA26-1617-5 |
| `Ibm3375()` | 3880 | KL, DL rounded to 32, +384/544, record 1 at 832, 196 x 192 cells | ch 11 | 20.2 ms; 19 ms every seek | GA26-1661-9 p 5-9, ch 11; GA26-1666-2 Figure 1 |
| `Ibm3380()`, `Ibm3390()` | 3880, 3990 | see the layout rule docs | | | |

The 2311 and 2314 charge the last record on a track less than the others. A record being
written is always the last on the track (the rest is erased), so the capacity check uses the
last-record length and the next record's start uses the full length. Both formulas reproduce
the manuals' records-per-track tables exactly (A26-3599-4 Figure 14; the X20-1705-1 card).
Where record 1 starts on those two drives is derived, not read: a revolution is rate x time
(2314: 312,000 B/s x 25 ms = 7800; 2311: 3900), and record 1 starts so that a full-track record
ends at index (7800 - 7294 = 506; 3900 - 3625 = 275).

The 3375 manual (GA26-1666-2) gives only the average seek, 19 ms, and no one-cylinder or
full-stroke figure, so every 3375 seek takes 19 ms. The 3340 profile has rotational position
sensing installed (a special feature, GA26-1661-9 p 5-8).

## Record overflow (3330, 3340, 3350, 2311, 2314)

A segment that continues on the next track has flag byte bit 4 set (GA26-1592-5 p 67,
GA26-1661-9 p 5-3). The CKD image format keeps no flag byte; the flag is stored as the top bit
of the count's cylinder number (the drives with overflow have far fewer than 32768 cylinders).
This is the convention found on the TK5 paging volume: track 1/6 record 5 has the count
8001 0006 05 00 0556 and the other 2730 bytes are record 1 of track 1/7. The drive hides the
bit in every count it returns or compares.

Read CKD, Read Key and Data, Read Data and Write Data go on at index into record 1's data on
the next head, multitrack bit or not. Past the last head, or where the file mask or the
extent forbids the head switch, the drive ends with unit check: byte 1 bit 2 (end of cylinder)
or bit 5 (file protected) with bit 7 (operation incomplete), and the restart code 06 read or
05 write in byte 3 (byte 5 on the 2311/2314). Write Special CKD writes a segment with the flag
set; it is rejected on the 3375 and 3380, and on the 3880 after a search that found an
overflow segment (GA26-1661-9 p 4-81).

## Not modeled yet (throws `NotSupportedException`)

One stop is left: writing a count whose own cylinder number is 32768 or more on a drive with
record overflow (3330, 3340, 3350, 2311, 2314). The image format keeps the overflow flag in that
bit, so the record would read back as an overflow segment. Storing both needs one more bit per
record in the file, that is a new image format version (`RetroIO.Storage.Ckd`).

The image format also has no home address flag byte, skip bytes, cell number or physical
address. Every track is a good primary track; a home address that says otherwise is command
reject, invalid argument. Storing them needs a per-track area in the file (a new format version).

## Reference behaviour, no IBM source found

These are not in any manual read (the list at the end); another implementation's behaviour was
read as a specification:

- Locate Record Extended's 20-byte parameter list, and Define Extent after Read IPL.
- A read-only volume answers a write with equipment check and write inhibited (3340, 3375,
  3380, 3390; the 3330 and 3350 have a write inhibit switch and keep command reject).
- Read Sector after Set Sector is 0 where the manual says "unpredictable" (3375, 3380, 3390).
- An overflow record whose next track has no record 1: no record found, operation incomplete.
- Read Device Characteristics of a 3390 of a size between the models.
- Zeros in the skip, cell and physical address fields of Read Special Home Address.
- Diagnostic Load, Diagnostic Write and Read Diagnostic Status 1 (53, 73, 44) on the 3830 and
  3880, and Diagnostic Sense/Read (C4) on the 3880, are command reject: the tests they run and
  the trace buffer are in none of the manuals.

**Chosen, no source at all:** the level at which a full usage counter gives unit check (half of
what it holds); Read Sector after Set Sector on the 3830-2 (minus 4, the same drive on a 3880);
the sense message of a data check after a wrong Space Count (format 4 message 2 or 3 for the
key or data area); Read Configuration Data names the maker IBM, plant 00, serial number zero.

## Other limits

- A 3330 or 3340 behind the 3830-2: GA26-1617-5 covers them, but only the 3350 profile
  (`Ibm3350On3830Model2`) is built.

Not built and not throwing (no source):
- The Set Sector adjustment "to compensate for channel reselection delay" (GA26-1592-5 p 29,
  GA26-1661-9 p 4-17): neither manual gives the amount, so the sector start is used as it is;
  Set Sector 0 connects at index, not "just before" it.
- Diagnostic Control 0A (Prepare Remote Support Access Code) and the subcommands the SVA
  reference does not support are command reject; the 3990 commands Perform Subsystem Function
  (27), Read Subsystem Data (3E) and Read Message ID (4E) are command reject, invalid command.
- TEST I/O while a 3880 arm moves after the chain answers "available": the channel subsystem
  does not ask the device during TEST I/O, so only a command gets the busy (and the device end
  that follows). Read HA always returns flag byte 0.

## Documents

GA26-1592-5 (3830/3330 reference), GA26-1617-3, GA26-1661-9 (3880 description),
GX20-1983-0, GA26-1638-0, GA26-1664-3 (3380), GX26-1678-0, GX26-4577-0 (3390),
GX20-1920-1, A26-3599-4, GX20-1710-2 (2314), GA26-5988-7 (2841), X20-1705-1 (2311),
GA26-1615-3 (3330 series), GA26-1619-4 and GX20-1979-0 (3340), GA26-1666-2 (3375, from
vtda.org), GA26-1617-5 (3830-2 with the 3350, from vtda.org). For the 3990: StorageTek MP4005C (9500 SVA Reference) and 96213
(FlexLine V2Xf SVA Reference), Memorex 3890-2 Product Reference Manual, GC26-4497-0. IBM's GA32-0099 and
GA32-0274 were not found (searched 2026-12-02).
