# Changelog — RetroCore.Machines.PcFamily

## Unreleased

- The registers of the system control ports, the DMA page registers, the CS4031 and the XT-IDE card of the PC machines are shown with their names and bits by the Chip Inspector and the chip commands (2026-12-31).

- The board base every PC-family machine shares, `PcFamilyMachineBase`, moved here from
  `RetroCore.Machines.PCAT` (`PcAtMachineBase`) so the PC/XT uses the same
  mechanism: the ISA slots and card list, the serial lines and consoles, the printers, the game
  port joysticks and the NE2000 station addresses. Card ids, saved card lists, .ini lines and
  help text are unchanged.
