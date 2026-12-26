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

## License

MIT — see the repository root.
