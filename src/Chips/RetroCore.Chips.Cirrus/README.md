# RetroCore.Chips.Cirrus

Cirrus Logic display chips for the RetroCore emulation framework.

## CL-GD5428 (`CirrusGd5428`)

The CL-GD5428 (1993) is a super-VGA chip: a complete IBM VGA with extension registers added at
register indexes the VGA does not use. The chip here is built on the IBM VGA chip of
`RetroCore.Chips.Ibm` (`IbmVgaCard`), so every VGA register, mode and picture is
that chip's own code. Out of reset the extensions are locked and the chip behaves as a plain
VGA; every IBM VGA test runs again on this chip to prove it.

Source: Cirrus Logic, *CL-GD542X Technical Reference Manual*, January 1994 (chapter 9 for the
extension registers, appendix D1 for the extended modes and banks). Page numbers in the code
are the manual's own.

What is built:

- **Unlock and ID.** SR6 unlocks the extensions with the pattern xxx1x010 (reads 12h), and any
  other value locks them (reads 0Fh). CR27 reads 98h: bits 7:2 = 100110, the CL-GD5428.
- **Extension registers.** SR7-SR1F, GR9-GR39 and CR19-CR27 hold what the guest writes, with
  the manual's reset values (the VCLK synthesisers, SR17, GRC) and read-only bits (SRF bits 2:0,
  SR17 bits 5:3, CR25, CR27). The cursor position registers SR10/SR11 take their low three bits
  from the index byte, as the manual says.
- **Memory and banks.** 1 or 2 MB of display memory (`SetInstalledMemory`). The second
  megabyte is reached only with SRF bit 7 (DRAM bank select, the second bank's RAS1* strobe,
  TRM 9-12); without it the address wraps at 1 MB, and on a 1 MB card the missing bank reads
  all ones (the data pins' pull-ups, data book table 1-5). The cursor patterns sit in the top
  16 KB of the memory addressed. GR9 (and GRA in dual-bank mode, for
  A8000h-AFFFFh) is added to the CPU address in 4 KB steps, or 16 KB steps with GRB bit 5.
  CR1B bit 1 widens the address wrap from 256 KB to the whole memory; CR1B also carries the
  display start address bits 16-18 and the offset register's bit 8.
- **Packed pixels.** SR7 bit 0 turns on true packed-pixel addressing, eight pixels to a
  character clock.
- **Hidden DAC register.** Reached by four reads of 3C6h in a row; picks 5-5-5, mixed 5-5-5 and
  palette, 5-6-5 or 8-8-8 pixels.
- **Extended pictures.** 256 colours and 15, 16 and 24 bits a pixel, sized from the CRT
  controller's registers.

- **Hardware cursor.** The 32 x 32 or 64 x 64 mouse pointer the chip draws itself from the top
  16 KB of display memory (SR10-SR13, appendix D3), in two colours from three extra DAC entries,
  with transparent and inverted pixels.
- **Extended write modes.** BY8 and BY16 addressing, write modes 4 and 5 (one CPU bit a pixel,
  foreground and background colour from GR0/GR1/GR10/GR11) and write mode 1 through the
  eight-byte latches (GRB, appendix D6).
- **BitBLT engine.** GR20-GR39 (appendix D8): copies both ways, the 16 raster operations,
  colour expansion, 8 x 8 patterns, transparency, and the CPU as source or destination. A
  display-to-display operation runs on the chip's clock with GR31 showing it busy, at an
  estimated rate (a BUGS.md row).

What is not built yet stops the machine with `CirrusNotModeledException` instead of drawing a
wrong picture: write-mode and BitBLT forms the manual does not describe, the linear memory
window (SR7 bits 7:4) and the signature generator (SR18). Each gap, and each value the manual
leaves open, is a row in `Nuget/BUGS.md` under "Cirrus CL-GD5428".

The ISA card that carries this chip and Cirrus Logic's video BIOS is `gd5428`
(`CirrusGd5428Card`) in `RetroCore.Devices.Isa`.

## Licence

MIT. See `LICENSE`.
