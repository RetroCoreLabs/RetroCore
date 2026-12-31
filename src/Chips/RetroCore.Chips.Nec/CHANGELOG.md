# Changelog — RetroCore.Chips.Nec

All notable changes to this package will be documented in this file.

## [Unreleased]

### Added - registers by name (2026-12-31)

- The uPD765's status bytes, the command it is on, its phase and the times it was given are shown by the Chip Inspector and the chip commands. A look at
  a port no longer wakes the controller.

### Fixed — the uPD765 floppy controller reads a disk only at the data rate it was recorded at (2026-11-02)

The data-rate registers (DSR at 0x3F6, CCR at 0x3F7, bits 1-0: 00 = 500,
01 = 300, 10 = 250, 11 = 1000 kbit/s, Intel 82077AA datasheet) were ignored,
so a disk read at any rate. A real controller at the wrong rate finds no
sector headers. The controller now keeps the selected rate (250 kbit/s after
a chip reset, the datasheet default and what an IBM PC/XT controller always
runs at), each mounted disk carries the rate of its density (360 KB and
720 KB: 250; 1.2 MB and 1.44 MB: 500; 2.88 MB: 1000), and READ DATA,
WRITE DATA and READ ID at another rate end with abnormal termination and
ST1 MA (missing address mark). Found on SCO Xenix 386 2.3.4: the PC/AT BIOS
read its 1.44 MB boot disk at 250 kbit/s, recorded 720 KB media, and the
kernel then read the root directory with 9 sectors per track and could not
start `/etc/init`. A software reset through DOR bit 2 keeps the selected rate;
what the real chip does there is not verified. Not modelled: a 360 KB disk in
a 360 rpm 1.2 MB drive reads at 300 kbit/s (the model has no drive speed).
Tests: the data-rate cases at the end of `tests/UPD765FDCTests.cs`. The
geometry and offset tests now select the rate for their format before
reading, as a BIOS does.

### Fixed — WRITE DATA of several sectors keeps DMA running and writes them all (2026-11-02)

WRITE DATA stopped after one sector: DRQ dropped when the first sector's
buffer filled, the DMA count was never spent and the command never finished.
It is a multi-sector command like READ DATA: DRQ now stays up across sectors
until the terminal count, a terminal count on a sector boundary reports R as
the next sector, and running past EOT sets ST1 EN. Found on SCO Xenix 286
2.1.3, which writes its floppy swap area two sectors at a time. Test:
`WriteData_of_two_sectors_keeps_drq_up_and_writes_both`.
