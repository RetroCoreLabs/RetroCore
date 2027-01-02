# RetroCore.Chips.Nec

NEC silicon emulators for the RetroCore ecosystem. The companion Intel support
chips (8259 PIC, 8253 PIT, 8255 PPI, 8237A DMA) live in
`RetroCore.Chips.Intel`; the IBM PC board-level peripherals live
in `RetroCore.Chips.Ibm`. This package is the home for NEC parts.

## Contents

| Chip | Type | Summary |
|------|------|---------|
| `UPD765FDC` | `ChipBase` + `IIODevice` | NEC uPD765A / Intel 8272A Floppy Disk Controller. Three-phase command/execution/result protocol, IRQ6 generation, DMA channel-2 byte transfer (`DmaRead`/`DmaWrite`/`TerminalCount`), and auto-detection of 360KB / 720KB / 1.2MB / 1.44MB flat disk images. Implements the essential command set: SPECIFY, RECALIBRATE, SEEK, SENSE INTERRUPT/DRIVE STATUS, READ/WRITE DATA, READ ID, FORMAT TRACK. |

## Design notes

- **Standard IBM PC mapping.** Construct at base port `0x3F0`, length `8`, so the
  chip claims `0x3F0`-`0x3F7`: DOR (`0x3F2`), MSR (`0x3F4`, read-only), DATA FIFO
  (`0x3F5`), DSR/CCR (`0x3F6`/`0x3F7`).
- **Side-effect-aware reads.** The Main Status Register (`0x3F4`) is a pure status
  poll, but the DATA register (`0x3F5`) advances the result/execution FIFO on read.
  `ReadPort` performs the side effect; `PeekPort` is the side-effect-free debug read
  (the Cli `chip.read` browser) and never advances the FIFO.
- **No host Logger dependency.** The chip references only the Abstractions and
  Chips.Base packages — it carries no logging.
- **Self-contained flat-image drive.** The nested `FloppyDrive` is a simple
  tracks × heads × sectors × 512 flat-image model (load from file, read/write
  sector). It is not the Western Digital `FloppyDisk` (a different format model).
- **A disk that keeps its ID fields.** `InsertTrackDisk` puts an `IFloppyTrackDisk` (of
  `RetroCore.Abstractions`) into a drive: a disk that says for each track which sectors
  it has, with the C, H, R and N of each ID field and the error bits a read of the
  sector gives. READ DATA, READ DELETED DATA, WRITE DATA, WRITE DELETED DATA, READ ID
  and FORMAT A TRACK then work on those sectors, with the answers of NEC's data sheet
  of December 1978: ND for a sector that is not on the track, MA for a track without
  ID fields, DE and DD for checksum errors, CM and the SK bit for the deleted data
  mark, EN after the last sector, NW for a write-protected disk, NR for side 1 of a
  drive with one head. READ A TRACK and the SCAN commands are not built. A flat image
  still has the two DELETED commands as invalid commands.
- **The non-DMA mode.** After SPECIFY with ND = 1 each byte of the execution phase goes
  through the data register: RQM and the interrupt rise for each byte, a read or a
  write of the data register takes them down, and bit 5 of the main status register is
  set while the execution phase lasts. A byte that is not taken before the next one is
  due ends the command with OR.
- **A board without the PC's adapter.** `UseOwnLines` is for a board that has the chip
  alone (the ZX Spectrum +3): the drive is picked by the unit number of each command
  through a rule the board gives, and the interrupt is not held back by a digital
  output register. `EmptyDriveReadsWriteProtected` says what the write protect line of
  an empty drive gives. `RemoveDrive` takes a drive away again, with the disk in it: the
  opposite of `InstallDrive`.

## License

MIT — see the repository root.
