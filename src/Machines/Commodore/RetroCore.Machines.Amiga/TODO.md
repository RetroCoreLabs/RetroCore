# Amiga: what is not built yet

- A read of a write-only register gives `$FFFF`. On the real machine the read also writes the register,
  with the last word on the chip bus, and gives that word back when a chip used the bus just before.
- The clock counts of some 68000 instructions.
- The clock of an A501 memory card at `$DC0000`.
- NTSC, enhanced chip set, other models.
- Printer, serial port, network.
