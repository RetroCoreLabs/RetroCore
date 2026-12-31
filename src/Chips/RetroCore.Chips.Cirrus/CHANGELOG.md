# Changelog — RetroCore.Chips.Cirrus

## Unreleased

- The registers of the CL-GD5428 (extension registers, bit block mover and hidden DAC register) are shown with their names and bits by the Chip Inspector and the chip commands. A look at the hidden DAC
  register does not count as one of its reads (2026-12-31).

- Display memory of 1 or 2 MB (`SetInstalledMemory`): the second megabyte through SRF bit 7
  (DRAM bank select); a missing bank reads all ones; the cursor sits at the top of the memory
  addressed.
- `CirrusGd5428`: the Cirrus Logic CL-GD5428 super-VGA chip, built on the IBM VGA chip of
  `RetroCore.Chips.Ibm` (no copy of it). The unlock register SR6 and the chip ID
  CR27; the Sequencer, Graphics Controller and CRT controller extension registers with their
  reset values and read-only bits from the Technical Reference Manual; 1 MB of display memory;
  the bank registers GR9/GRA in 4 KB or 16 KB steps, single or dual bank; the extended address
  wrap and the display start and offset bits of CR1B; packed-pixel addressing (SR7 bit 0); the
  hidden DAC register; the extended pictures in 256 colours and 15, 16 and 24 bits a pixel.
- The hardware cursor (32 x 32 and 64 x 64) and the three extra DAC colours; BY8/BY16
  addressing, extended write modes 4 and 5 and the eight-byte latches; the BitBLT engine, run
  over time on the chip's clock.
- What is not built stops loudly with `CirrusNotModeledException`: write-mode and BitBLT forms
  the manual does not describe, the linear memory window, the signature generator.
- Tests: every register group against the manual, the banks, the pictures, and every IBM VGA
  test run again on the Cirrus chip with its extensions locked.
