# RetroCore.Chips.Rictor

Chips designed by **Daryl Rictor** for 65xx-family buses.

## 65SPI (`Spi65Controller`)

An SPI master in a CPLD, here in the four-select "/B" form by Andre Fachat. Source:
the 65SPI/B datasheet Rev 4/B 1.1 (26 January 2013), which carries Rictor's original
register descriptions.

| Offset | Read | Write |
|---|---|---|
| 0 | SPI data in (clears TC; with FRX also starts a shift) | SPI data out (starts a shift) |
| 1 | Status: TC IER BSY FRX TMO ECE CPOL CPHA | Control: IER FRX TMO ECE CPOL CPHA |
| 2 | INT3-0 in bits 7-4, divisor in bits 3-0 | SCLK divisor |
| 3 | Slave selects /SEL0-3 (bits 0-3), IEN0-3 (bits 4-7) | same |

- The shifter is timed: SCLK = source / (2 x (divisor + 1)), eight SCLK periods per
  byte, the source being PHI2 or the external clock pin (rate given by the board).
  Tick the chip once per PHI2 cycle.
- The chip drives an `SpiBus` from `RetroCore.Buses.SPI`.
- Starting a shift while one is in progress, and shifting with TMO set, throw: the
  datasheet does not say what the bus then carries.
- `[Chip]`, `[ChipRegisterMap]` and a side-effect-free `PeekByte` for the chip browser.

## Used by

- The MOOH cartridge for the Dragon 64, at `$FF6C-$FF6F`.
