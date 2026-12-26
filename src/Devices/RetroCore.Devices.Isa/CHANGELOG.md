# Changelog — RetroCore.Devices.Isa

## Unreleased

- The ISA cards of the PC family, moved here from `RetroCore.Machines.PCAT` so
  every PC-class machine uses the same cards: serial card, AST FourPort, parallel printer
  adapter and its printer, AdLib, IBM Game Control Adapter, NE2000 and its station address
  store, IBM AT fixed disk and diskette adapter, second IDE channel, and the VGA display
  adapter. Namespace `RetroCore.Devices.Isa`. Card ids, jumpers and saved card lists are
  unchanged.
