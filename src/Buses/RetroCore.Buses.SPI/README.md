# RetroCore.Buses.SPI

Machine-agnostic **SPI bus** for the RetroCore ecosystem.

Models one SPI bus: up to eight slave-select lines, the shared MISO line with its
pull-up, and the byte exchange between a master and the selected slave. It holds no
address map; a master chip (for example the 65SPI controller in
`RetroCore.Chips.Rictor`) owns the registers and calls the bus once
per shifted byte. Slave devices (for example the SD card in
`RetroCore.Devices.SD`) implement `ISpiDevice`.

## Layout

- `ISpiDevice` - a slave: told when its select line changes, and handed each byte
  the master shifts while it is selected.
- `SpiBus` - the select lines and the MISO line. A line that no device drives reads
  as `$FF` (pull-up).
- `SpiMode` - the clock polarity and phase pair (modes 0 to 3).

## Used by

- The MOOH cartridge for the Dragon 64 (65SPI master, SD card on select line 0).
