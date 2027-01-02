# Changelog

## [0.1.0] - Unreleased

### Added - the keys of the tape recorder (2027-01-02)

- The tape recorder has the cassette row of the storage window and the `tape.*` commands: play, stop, record on an empty
  tape, rewind, wind to the end, and the place and the length in time.

### Added - registers by name (2026-12-31)

- The registers of the PIA and of the cassette interface are shown by the Chip Inspector and the chip commands. A look at
  the keyboard port does not take the key, and a look at the cassette page does not switch the output.

### Added

- Scaffolded from `src\eng\_template`.
- `AppleIMachine : MachineBase` — composes `CpuMOS6502` + `AppleIBus` + `AppleIKeyboard` + `AppleIDisplay`, implements `IGraphicsMachine` + `IInputMachine`.
- `AppleIBus : ISystemBus` — 64 KB flat memory with IO handlers at `$D010..$D013` and write-protection for the ROM region `$E000..$FFFF`.
- `AppleIKeyboard` — PIA-style keyboard at `$D010` (data + strobe) / `$D011` (control bit 7 = ready). Host keys translated to Apple I uppercase ASCII.
- `AppleIDisplay : IDisplayChip` — 40×24 character terminal. Apple I character set with scroll-on-CR, 280×192 framebuffer.
- Embedded Apple BASIC + Krusader + WozMon ROMs (ported verbatim from `Emulated.Machines/Apple/Apple_I/ROMChips/AppleBasic.cs`) loaded at `$E000..$FFFF` on construction.
- Reset vector at `$FFFC/$FFFD` points at WozMon (`$FF00`).

### Changed

- The ROM bytes are no longer in the source code: the byte array file under `src` is gone. The `system` ROM slot is required, and the 8 KB image is a file the user puts in `<data folder>/Machines/AppleI/ROMs` (`apple1.rom`). Without it the machine reports the ROM as missing and does not start.
