# Changelog

## [0.1.0] - Unreleased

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
