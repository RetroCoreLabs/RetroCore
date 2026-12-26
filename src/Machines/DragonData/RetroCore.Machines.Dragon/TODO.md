# TODO — RetroCore.Machines.Dragon

```status
package: RetroCore.Machines.Dragon
phase: done
boots: yes (Dragon 32 + Dragon 64)
tests: 111 passing
blocker: —
```

**Status:** Done — on master, regression gate met.
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

Dragon 32 + Dragon 64 (MC6809 + MC6883 SAM + MC6847 VDG + MC6821 PIA × 2 + MC6850 ACIA). Canonical SystemBus + MachineBuilder. DragonDOS cartridge implements `IExpansionCard` (active expansion card pattern, see memory `nuget_expansion_card_pattern.md`).

## Follow-up work

### Recently fixed (2026-10-21)

- **"Real-speed tape read stores one byte twice" (Juxtaposition) was the
  test, not the tape read.** Traced block by block, every data block of
  `ju-cas.cas` lands where the file says with quick load on and off; at
  the end of block 117 ($710E) memory is the same both ways, $71A8 = $0A,
  $71A9 = $3E. A few thousand instructions after the motor stops for the
  last time, the game's own loader at $0351 moves $1C00-$7FFE up one byte
  (`LDX #$8000 ; LDA -2,X ; STA ,-X ; CMPX #$1C00 ; BHI`), in both modes.
  `Juxtaposition_SameMemoryBothWays` copied memory at the first 17,000
  instruction frame boundary after the stop, which fell at a different
  point inside that move in each mode. It now steps one instruction at a
  time near the end of the tape and copies memory at the instruction that
  stops the motor after the last block; the same memory both ways.

- **CSAVE to a `.cas` file, and a tape counter.** The tape slot can be
  attached to a file that does not exist yet (Storage window "New…",
  or `machine.mount tape <path>` on the CLI); CSAVE creates it.
  `DragonCassetteRecorder` times the DAC output on PIA1 port A in CPU
  cycles while the motor runs: from each up crossing of the middle level
  $80 to the next down crossing, half a cycle of 1200 Hz is a 0 and half a
  cycle of 2400 Hz a 1 (ROM routine CasByteOut, table TapeSineTab). Bytes
  start where $55 then $3C shows them. They are written at the tape
  position, over existing bytes or on the end, and the file is written
  back when the motor stops. One position (`DragonCassette.Position`,
  `ITapeDeck`) serves play and record; the Storage window shows it in
  bytes and as time at 1200 baud, with Set, Rewind and To end. Tests:
  `DragonCassetteSaveTests`.

- **Quick load for `.cas` tapes (machine option `quick-load`, default OFF).**
  One `[MachineOption]` on the Dragon 32 and Dragon 64, so it shows on the
  CLI (`--quick-load=true`) and in the per-machine config window. When on,
  the CPU reaching the ROM's tape bit read routine CasBitIn (address from
  the BASIC ROM's jump table entry at offset $27: $BDA5 on the Dragon 32 and
  the Dragon 64's 32K ROM, $FCAA in its 64K ROM) gets the routine carried
  out by `DragonCassetteQuickLoader`: the same PIA1 port A reads in the same
  order, CasTemp $82, B, the flags and the BSR return addresses below the
  stack pointer left as the ROM leaves them, without spending the cycles
  of the timing loops. Source: the Dragon ROM disassembly
  https://github.com/prime6809/DragonRom. Juxtaposition reaches its title
  in 9.5 million emulated cycles instead of 131.5 million. Tests:
  `DragonQuickLoadTests`.

- **Dragon 32 Juxtaposition title picture drawn as bands.** Reference
  screenshots: https://archive.worldofdragon.org/index.php?title=Juxtaposition:_Barons_of_Ceti_V
  A second emulator at the same title screen and ours had the same SAM
  state (V = 6, display at $0400), the same VDG pins (A/G = 1,
  GM2-GM0 = 100, CSS = 0) and the same video RAM, and our 256 x 192
  framebuffer held the right picture. The fault was the size the
  `MC6847VDG` reported: `UpdateDisplayCapabilities` gave 128 x 96 for
  SAM V = 6 (and other wrong sizes for V = 1..5), and the host copies
  Width x Height pixels out of the framebuffer, so each 256-wide line
  was shown as two 128-wide rows. The wrong size table is as old as the
  Dragon port (a0353710b); the host code that copies by those sizes came
  with the cross-platform Avalonia front end (2a0c1c137). The VDG now reports
  256 x 192 in every mode (MC6847 data sheet: every mode fills the same
  active area). Tests: `MC6847VDGTests.Capabilities_StayFramebufferSize_InEverySamMode`
  and `Dragon32JuxtapositionScreenTests` (tape path in
  `DRAGON_JUXTAPOSITION_CAS`, skips without it). Not yet looked at in
  the running Avalonia UI.

### Recently fixed (2026-05-17)

- **VDG bus-registration gap.** The `MC6847VDG` is a DMA-style chip that
  reads display memory through an `OnReadMemory` callback rather than
  being mapped via `AttachMemoryDevice`. As a result it was invisible to
  `bus.GetRegisteredDevices()` / `GetScheduledChips()` etc., so the new
  Cli `chip.list` browser showed only SAM + PIA × 2 and missed the VDG.
  Fixed in `Dragon32Machine.cs` + `Dragon64Machine.cs` with a
  `_bus.RegisterDevice(_vdg)` call. Validated by
  `RealMachineChipDiscoveryTests.Dragon32_chip_inventory_includes_known_chips_and_is_not_empty`.
