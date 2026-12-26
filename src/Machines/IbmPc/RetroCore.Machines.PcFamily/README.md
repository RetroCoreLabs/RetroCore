# RetroCore.Machines.PcFamily

The board base shared by every PC-family machine in RetroCore (IBM PC/XT, PC/AT and their
clones). A machine derives from `PcFamilyMachineBase` and gives only its own data; the base
holds the mechanism.

## What the base holds

- **The ISA slots and the card list** (`IIsaBoard`, `IIsaCardMachine`): which card is in which
  slot, with which jumpers, the `--isa-list=`, `--isaN=` and `--isaN.portM=` arguments, card
  ROMs, the problems a card list could not fit, and the card catalogue (every card of
  `RetroCore.Devices.Isa` and the Sound Blaster of `RetroCore.Chips.Creative`).
- **The serial lines**: COM1 to COM4 on serial cards, AST FourPort lines, their consoles
  (`IConsoleHost`), the `tty0`..`tty3` connections, and the serial mouse (`IPointerInputMachine`).
- **The printers** of the fitted parallel printer adapters (`IPrinterMachine`,
  `IPrinterPortMachine`).
- **The game port joysticks** and the machine time the game ports measure on.
- **The NE2000 station addresses**, kept in the machine's home folder, and the `ne2000-mac`
  setting.

## What a machine gives

| Data | How |
|---|---|
| The width of each slot | constructor argument `slotWidths` |
| The default card list | `DefaultCardLines` |
| Cards built around its own chips (disk adapter, video card) | `AddBoardCard` |
| How a slot reaches its interrupt and DMA controllers, memory, option ROMs and mixer | the abstract `DriveSlotIrqLine`, `AttachSlotDma`, `DetachSlotDma`, `SetSlotDmaRequest`, `AttachSlotMemory`, `DetachSlotMemory`, `InstallSlotOptionRom`, `RemoveSlotOptionRom`, `AddSlotSound`, `RemoveSlotSound` |
| Older settings the card list replaced (only the PC/AT has any) | override `ApplyOldSettings` and `OptionsCoveredByCards` |
| Words about one of its board cards in the card list | override `BoardCardDetails` |

## Used by

- `RetroCore.Machines.PCAT` (PC/AT 286, 386 and 486 models).

## License

MIT — see [LICENSE](LICENSE).
