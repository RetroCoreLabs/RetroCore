# RetroCore.Machines.TdvFamily

The board parts shared by the Tandberg TDV 2200 family of terminals on the RetroCore NuGet stack:
the TDV 2215 (`RetroCore.Machines.TDV2215`) and the TDV 2200/9 S, sold to Norsk
Data as the ND-320, with its graphics board (`RetroCore.Machines.TDV2200`).

The two main boards are close relatives: the same 8085, the same serial chips, the same TMS9927
video timer and the same control latches at I/O 50h, 60h and 70h, written in the same order by
both firmwares (see `src/docs/tdv2200-9s-hardware-facts.md`). The parts here run on
either; a terminal model gives its own data.

## What is in the box

| Part | Type |
|------|------|
| Control port 1 (50h), control port 2 and status buffer (60h), attribute register (70h) | `TdvControlPorts` |
| Character generator display driven by the TMS9927, attributes through the U55 PROM | `TdvDisplay` |
| Memory map behind the 82S129 mapper PROM U27, with the screen RAM / set-up memory window | `TdvMemoryMap` |
| Printer line on the printer MC6850 (connector E2) | `TdvPrinterLine` |
| The 8085 terminal machine every model derives from | `TdvTerminalMachine`, `TdvTerminalParts` |
| One entry of a model's chip-select table | `TdvChipSelectEntry` |
| The keyboard line and command set every keyboard shares | `TdvKeyboardBase` |
| The keyboard's sounder (bell and click) | `TdvBeeper` |

Each model brings its own keyboard on top of `TdvKeyboardBase`: the TDV 2215 package has
`TdvKeyboard` (layout 129903), the TDV 2200 package `Tdv4580Keyboard` (the 4580, ROM 965313).

How each part behaves, and where each fact comes from, is in the TDV 2215 package's README; the
code moved here unchanged.

## License

MIT License - see [LICENSE](LICENSE)
