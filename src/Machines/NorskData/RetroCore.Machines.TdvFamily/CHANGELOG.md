# Changelog — RetroCore.Machines.TdvFamily

## Unreleased

- The registers of the control ports are shown with their names and bits by the Chip Inspector and the chip commands. The last value written to the two write-only ports is
  shown too (2026-12-31).

- `TdvTerminalMachine` takes the model's 8085 clock in its constructor, next to the timer clock.
  `CpuHz` is the TDV 2215's.

- `TdvTerminalMachine.CpuSpeedFactor` (1, 2, 4, 8) and `CurrentCpuHz`: the 8085 can run faster
  than the real 2.4576 MHz while the 8253 baud timer, frame, keyboard line and sounder keep their
  real rates. The scheduler is built in one place (`RegisterScheduledDevices`) so it can be built
  again at the new clock.
- While a host is attached to serial0, its queue also holds bytes back after the terminal sends
  XOFF and while it holds RTS off (DTR was already obeyed), so bytes the host sent before it saw
  the stop cannot overflow the terminal's 256-byte buffer.
- New package. The board parts the TDV 2200 family shares moved here unchanged from
  `RetroCore.Machines.TDV2215`: `TdvControlPorts`, `TdvDisplay`, `TdvMemoryMap`,
  `TdvPrinterLine`. Their namespace is now `RetroCore.Machines.TdvFamily`; their behaviour is the
  same, and the TDV 2215's tests run against them unchanged.
- `TdvTerminalMachine`: the 8085 machine itself (bus, interrupts, run loop, host line cable,
  serial ports, printer, sounder), moved out of `TDV2215Machine`. A model hands in its data
  through `BuildParts`: mapper PROM, chip-select table, character generator, attribute PROM,
  keyboard, factory set-up memory, attribute width.
- `TdvChipSelectEntry`: the memory map takes a chip-select table (ROM, RAM or empty behind each
  of the eight selects). `TdvMemoryMap.BuildTdv2215Selects` gives the 2215's.
- `TdvKeyboardBase`: the keyboard line, the terminal's commands and the modifiers, shared by the
  2215's keyboard and the 9 S's 4580. `TdvBeeper` moved here.
- The attribute register and attribute RAM can be 4 bits (2215) or 8 bits (2200/9 S) wide.
