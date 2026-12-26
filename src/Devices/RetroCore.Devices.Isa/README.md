# RetroCore.Devices.Isa

The ISA plug-in cards of the PC family for the RetroCore emulation framework. One package,
used by every PC-class machine (the PC/AT models today, the PC/XT next), so no machine keeps
its own copy of a card.

The bus, the slots, the card attributes and the card list are in `RetroCore.Buses.Isa`. The
design is `src/docs/architecture/isa-plugin-cards-design.md`.

## Ships

| Card class | Card id | Width | What it is |
|---|---|---|---|
| `PcSerialCard` | `serial` | 8 | One NS16450 serial port at COM1-COM4 (`PcSerialLine` is its line to a console, file or printer). |
| `AstFourPortCard` | `fourport` | 8 | AST FourPort: four NS16450 ports on one shared interrupt line, or COM1 and COM2 plus two more. |
| `ParallelPrinterAdapterCard` | `parallel` | 8 | IBM Parallel Printer Adapter at 378h or 278h, IRQ 7, with its printer (`ParallelPrinter`). |
| `AdLibCard` | `adlib` | 8 | AdLib Music Synthesizer Card: a YM3812 at 388h-389h. |
| `GameControlAdapterCard` | `gameport` | 8 | IBM Game Control Adapter: the game port at 201h. |
| `VgaDisplayAdapterCard` | `vga` | 8 | IBM PS/2 Display Adapter: the machine's VGA chip and its video BIOS on a card. |
| `CirrusGd5428Card` | `gd5428` | 16 | Cirrus Logic CL-GD5428 super-VGA card with 1 MB, or 2 MB with the card setting `memory=2M` (`--isa5=gd5428,memory=2M`), and Cirrus Logic's video BIOS (1.41 by default, ROM slot `gd5428.bios`; 1.41 stays the default with `memory=2M` too and still reports 1 MB, so pick BIOS 1.21 (`--rom:gd5428.bios=` the 5428.bin file) to get the 2 MB modes in Windows 95; OS/2 Warp 3 then drops to plain VGA, BUGS.md); the chip is `RetroCore.Chips.Cirrus`. A video card like `vga`, so only one of the two is fitted. |
| `Ne2000Card` | `ne2000` | 16 | NE2000 Ethernet card: a DP8390 with 16 KB of buffer RAM (`Ne2000StationAddresses` keeps each machine's station addresses). |
| `Ne1000Card` | `ne1000` | 8 | NE1000 Ethernet card: the NE2000's code (`NovellEthernetCard`) at 8 bits with 8 KB of buffer RAM, for 8-bit slots. |
| `AtFixedDiskDisketteCard` | `atdisk` | 16 | IBM AT Fixed Disk and Diskette Drive Adapter: first IDE channel and the floppy controller. |
| `SecondIdeChannelCard` | `ide2` | 16 | A second IDE channel at 170h, for the CD-ROM drive. |

The card ids, jumpers and their choices are the ones saved card lists and .ini lines use; they
did not change when the cards moved here from the PC/AT package (2026-11-18).

The Sound Blaster 2.0 card is in `RetroCore.Chips.Creative`, next to its DSP program.

## Status

- Moved out of `RetroCore.Machines.PCAT` on 2026-11-18 with no change in
  behaviour. The tests of a card on its own are here; the tests of a card in a PC/AT machine
  stay in the PC/AT package.
- Each card's sources (manual and page) are in its class comment.
