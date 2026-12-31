# Changelog — RetroCore.Devices.Isa

## Unreleased

- The registers of the AdLib, AST FourPort, NE2000 and diskette adapter cards are shown with their names and bits by the Chip Inspector and the chip commands (2026-12-31).

- The ISA cards of the PC family, moved here from `RetroCore.Machines.PCAT` so
  every PC-class machine uses the same cards: serial card, AST FourPort, parallel printer
  adapter and its printer, AdLib, IBM Game Control Adapter, NE2000 and its station address
  store, IBM AT fixed disk and diskette adapter, second IDE channel, and the VGA display
  adapter. Namespace `RetroCore.Devices.Isa`. Card ids, jumpers and saved card lists are
  unchanged.
