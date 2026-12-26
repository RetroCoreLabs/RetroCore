# RetroCore.Buses.ATA

Machine-agnostic **ATA (IDE / CompactFlash) bus** for the RetroCore ecosystem.

Models one ATA channel — the 8-register task file, the 16-bit PIO data path, the
master/slave device select, and the `/INTRQ` line — independent of how a machine
wires it into its address space. CompactFlash in *True-IDE mode* is ATA, so the
same model serves CF cards and IDE/PATA hard disks; concrete drives live in
`RetroCore.Devices.ATA`.

This package contains the protocol only (refs `Abstractions` + `Common`). A host
machine maps the task file with a thin cartridge adapter — for the Tandy CoCo /
Dragon that adapter adds the classic 8↔16-bit data latch — and backs the drive
image through the `StorageManager` block callbacks, exactly as the SCSI and IEC
bus/device packages do.

See `DOCS/Architecture/coco-storage-expansion-plan.md` for the full design.

## Layout

- `AtaBus` — one IDE channel: master + slave slots, task-file register routing,
  16-bit data port, `/INTRQ`.
- `AtaDevice` — abstract drive base: task file, IDENTIFY, `READ`/`WRITE SECTORS`
  (+ `MULTIPLE`), LBA28 + CHS translation. Subclass it and implement the block
  read/write hooks.
- `AtaEnums` — `AtaRegister`, `AtaStatus`, `AtaError`, `AtaCommand`.
- `IAtaConfigurable` — geometry / IDENTIFY metadata.
- `AtaBusDevice` — what the channel holds: a disk (`AtaDevice`) or a packet device.
- `AtapiCdRomDevice` — an IDE (ATAPI) CD-ROM drive. See below.
- `ICdRomMedium` — a disc: its blocks, its track list (`CdTrack`) and, for raw
  images, whole 2352-byte sectors.
- `StreamCdRomMedium` — an `.iso` file or any seekable stream of 2048-byte blocks:
  one data track.
- `CueSheet`, `CueSheetCdRomMedium` — a `.cue` sheet and the BIN files it names:
  one or several files, tracks MODE1/2048, MODE1/2352, MODE2/2352 and AUDIO, with
  INDEX 00/01, PREGAP, POSTGAP and FLAGS. A sheet with anything else is refused with
  its line number; a missing BIN file is refused with its name.
- `CdRomImage` — the one opener every machine uses: takes `.iso` and `.cue`
  (`CdRomImage.FileExtensions` also lists `.bin`, so a drive slot offers it and says why
  not), gives the reason a file cannot be mounted (`Problem`) and a one-line description of
  a disc (`Describe`). A `.bin` never goes in alone: it is refused with a plain message that
  names the CUE sheet beside it that lists it (`CueSheetBeside`), or says there is none.

## CD-ROM drive

`AtapiCdRomDevice` follows ATA/ATAPI-4 (T13/1153D revision 18) and SFF-8020i
revision 2.6. It leaves the packet signature (01h 01h 14h EBh) after every reset,
answers IDENTIFY PACKET DEVICE, takes 12-byte command packets with the full PIO
protocol (byte count limit, interrupt reason, one interrupt per data block), and
runs every mandatory packet command of SFF-8020i Table 37, plus SET CD SPEED.
The other optional commands (the PLAY commands, SCAN, LOAD/UNLOAD CD) are refused
with ILLEGAL REQUEST / INVALID COMMAND OPERATION CODE.

Discs of several tracks:

- READ TOC formats 0, 1 and 2 list every track with its control bits (audio
  tracks 0h, or 1h with pre-emphasis; data tracks 4h) and the lead-out.
- READ (10) and READ (12) read Mode 1 and Mode 2 Form 1 blocks. An audio or
  Form 2 block ends the command with ILLEGAL MODE FOR THIS TRACK (ILI set), a
  pre-gap or a change of data mode with END OF USER AREA ENCOUNTERED; the blocks
  before it are sent first.
- READ CD and READ CD MSF send the fields of Table 99 (sync, headers, user data,
  EDC/ECC, CD-DA) from raw images, and check the expected sector type.
- READ HEADER gives a raw sector's own mode and address. READ SUB-CHANNEL format 1
  gives the track, index and absolute/relative address of the last block read
  (negative relative address in a pre-gap).
- SET CD SPEED: any speed of 176 KB/s or more is taken; the current speed in mode
  page 2Ah is the lower of the asked speed and the drive's 706 KB/s.

Limits, all stated in the code where they apply:

- PIO only. No DMA, no overlapped commands, no command queuing. IDENTIFY PACKET
  DEVICE word 49 says so, a packet with the DMA bit set is aborted when it would
  move data, and SET FEATURES refuses every DMA mode.
- One session. Track 1 starts at logical block 0 (MSF 00:02:00); a pre-gap of
  track 1 in a CUE sheet is not addressable. An `.iso` (or MODE1/2048 track) has
  no sync, headers or EDC/ECC, so READ CD asks only for its user data. C2 error
  bytes are zero-filled; sub-channel data from READ CD is refused.
- Mode 2 sectors are taken as CD-ROM XA (Form 1 or Form 2 from the sub-header);
  a non-XA Mode 2 sector cannot be told apart in an image.
- No CD audio playback yet (play commands refused, READ SUB-CHANNEL audio status
  00h), no ISRC or catalogue number (reported as not valid), no WAVE files in a
  CUE sheet.
- The host side puts a disc in with `InsertMedium` and presses the eject button
  with `EjectMedium`; the button does nothing while the host has locked the disc in.
