# RetroCore.Buses.Isa

The PC's ISA bus for the RetroCore emulation framework: plug-in cards with jumpers, in
numbered 8-bit and 16-bit slots.

The design is `src/docs/architecture/isa-plugin-cards-design.md`.

## Ships

- `IIsaCard`: a card. `GetResources(settings)` says what the card claims for its jumpers and
  works before the card is built into a machine; `GetSerialPorts(settings)` lists its serial
  ports; `Install(slot, settings, roms)`, `Uninstall()` and `Reset()`.
- `[IsaCard]`, `[IsaJumper]` (the real choices from the card's manual, the factory setting,
  hexadecimal or not) and `[IsaCardRom]` on the card's class.
- `IsaJumperSettings`: one card's jumper values; refuses a value that is not a choice.
- `IIsaSlot`: what a card may do to the machine. `MapIo` and `MapMemory` put the card's own
  chips straight on the machine's normal system bus (there is no second port decoder);
  `SetIrq`, where the bus combines the cards on one line; `AttachDma` and `SetDmaRequest`;
  `Clock` through the machine's scheduler; `AddSound` into its mixer; `Nanoseconds`, the
  machine's time, which never goes backwards. A card may only use what it claimed, and
  everything is taken off again when it comes out.
- `IIsaBoard`: what the motherboard gives the bus; the machine implements it (every PC-family
  machine through `PcFamilyMachineBase` in `RetroCore.Machines.PcFamily`).
- `IsaBus`: the slots. A 16-bit card is refused in an 8-bit slot. `FindClashes()` warns,
  in plain words, about two cards that claim the same port, address, line or channel; it never
  refuses (decision D4).
- `IsaCardCatalogue`: every card type in the loaded packages, found by its attribute.
- `IsaCardSetup`: the card list of a machine: which card is in which slot, its jumpers and what
  its serial ports are connected to. It reads and writes the machine arguments
  `--isaN=CARD[,JUMPER=VALUE...]`, `--isaN=empty` and `--isaN.portM=CONNECTION` (so the list is
  a line of an .ini startup script, `ToIniLine`), and the saved form (`IsaSlotEntry`, the
  `IsaSlots` section of a machine's settings). `FindWarnings` gives every clash and misfit in
  plain words; `SerialPorts` gives the rows of the one "Serial ports" list (decision D6).
- `GamePort.PcGamePort` and `GamePort.PcGamePortDevice`: the PC game port (IBM Options and
  Adapters Vol. 2, Game Control Adapter pages 1-7), four NE558 one-shots and four buttons, used
  by every card that has one (the IBM Game Control Adapter in `RetroCore.Devices.Isa`, the Sound
  Blaster's joystick port). Its two joysticks are controller ports `joystickA` and `joystickB`;
  a stick position becomes a resistance through the shared `AnalogInput` conversion.
- `IIsaCardMachine`: what a machine with a card list gives the hosts (its catalogue, its
  default and current list, a card to ask about settings not fitted yet). The configuration
  window and the `isa.slots` / `isa.cards` commands work through it only.

## Status

- Done: the contracts, the clash check, the catalogue, bus tracing (phase 1b), the card list
  with its arguments, .ini line, saved form and configuration window (phase 2). The cards are in
  the shared card package `RetroCore.Devices.Isa` (since 2026-11-18; they were in the PC/AT
  machine package), and the card list in `PcFamilyMachineBase` (`RetroCore.Machines.PcFamily`).
- Card ROMs (written 2026-11-16, later than the line below): one card declares a ROM with
  `[IsaCardRom]` today, the Sound Blaster 2.0 (`sb20.dsp`, its DSP program); where that file comes
  from is in the `RetroCore.Chips.Creative` README. A card's ROMs are looked for in the
  `IsaCards/ROMs` folder under the RetroCore machines folder, or where `--rom:<card>.<slot>=PATH`
  points.
- Option ROMs: a card maps one with `IIsaSlot.MapOptionRom` (since 2026-11-18, the VGA card).
- Not built yet: the NE2000's boot ROM socket. A card's jumper defaults are its factory settings; a machine's default card
  list (the PC/AT's is in `PcAtDefaultCards`) sets a jumper only where the machine needs it,
  and `IsaCardSetup.MachineDefaultJumper` says what that is.
