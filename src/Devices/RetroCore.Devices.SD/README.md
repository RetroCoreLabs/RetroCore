# RetroCore.Devices.SD

An **SD memory card in SPI mode** for the RetroCore ecosystem.

`SdCard` is an SDHC card (block addressed, CCS = 1) that sits on an `SpiBus` from
`RetroCore.Buses.SPI`. It is written from the SD Physical Layer
Simplified Specification, chapter 7 "SPI Mode", and each rule in the source names
the part of the specification it comes from.

- Power-up in SD mode; CMD0 with a valid CRC7 and chip select low enters SPI mode.
- Commands: CMD0, CMD8, CMD9 (CSD v2.0), CMD10 (CID), CMD12, CMD13, CMD16, CMD17,
  CMD18, CMD24, CMD25, CMD55, ACMD41, CMD58, CMD59. Anything else answers as an
  illegal command and is listed in `UnsupportedCommands`.
- Real CRC7 on commands and registers and CRC16 on data blocks (`SdCrc`).
- Blocks are read and written through the StorageManager block callbacks
  (`IStorageCallbackReceiver`), so a machine registers the card with
  `AddController(id, card)` and mounts an image file the usual way. A read-only
  mount answers writes with the "write error" data response.
- `CommandReceived` reports every command, for logs and tests.

## Used by

- The MOOH cartridge for the Dragon 64 (`--cart=mooh --sd=<image>`).
