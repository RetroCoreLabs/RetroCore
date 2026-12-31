# Changelog — RetroCore.Buses.Isa

## Unreleased

- The registers of the game port are shown with their names and bits by the Chip Inspector and the chip commands (2026-12-31).

- The card, slot and board contracts, the three card attributes, jumper settings, the
  resources a card claims, the clash check (warnings only), the slots with their widths and
  shared interrupt lines, and the card catalogue.
- The card list (phase 2): `IsaCardSetup` (which card is in which slot, its jumpers and what
  each of its serial ports is connected to), read and written as machine arguments
  (`--isaN=CARD[,JUMPER=VALUE...]`, `--isaN=empty`, `--isaN.portM=CONNECTION`), as an .ini
  line and as the saved `IsaSlotEntry` list; its warnings in plain words and its serial port
  rows. `IIsaCardMachine` is what a machine with a card list gives the hosts.
- A card moved to another slot takes its serial port settings along (decision D5), in either
  order (taken out first or put in first); `SetCard` and `ClearSlot` also carry its jumpers,
  a `--isaN=` line carries only the port settings.
- A card's jumper defaults are its factory settings; `IsaCardSetup.MachineDefaultJumper` gives
  what a machine's default card list sets instead, so a window and `isa.slots` can show both.
  `IIsaCardMachine.CardDetails` gives what a card's jumpers do not say (the PC/AT NE2000's
  station address). Breaking for anyone implementing `IIsaCardMachine`: one new member.
