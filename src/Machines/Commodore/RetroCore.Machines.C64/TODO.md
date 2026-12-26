# TODO — RetroCore.Machines.C64

```status
package: RetroCore.Machines.C64
phase: in-flight — BOOTS + RENDERS + TYPES + JOYSTICK + SID audio + virtual keyboard + LOADS programs/disks (HLE trap AND authentic bit-level IEC bus) + CARTRIDGE (.crt Type-0/Ultimax); into retrocore-cli + Avalonia UI (76 tests)
boots: yes — KERNAL cold-start prints "COMMODORE 64 BASIC V2"; VIC renders it; typing through the matrix echoes the correct PETSCII (verified end-to-end); both joysticks wired to CIA1; SID audio chain emits sound; chips are scheduler-ticked; virtual keyboard is physical layout with a right-aligned function-key column. LOADING: .prg drag-drop auto-RUN (IProgramLoadable); KERNAL $FFD5 LOAD trap serves LOAD"$"/LOAD"name" from 4 HLE drives (devices 8-11) over .d64/.d71 images or a host folder (folder-as-disk); IStorageMountable + Avalonia Storage window (Mount/Folder/Eject per device); real-ROM `LOAD"$",8`/`LOAD"NAME",8,1` verified end-to-end from BASIC
tests: 81 passing, 0 ignored (banking, RAM, colour RAM, I/O addressing, reset vector, real-ROM boot-to-banner + rendered screen, auto-ROM boot, capability wiring, scheduler, keyboard decode + CIA1 scan + typed echo + virtual layout, joystick both ports, SID audio, .prg/.p00 load + auto-RUN, KERNAL LOAD trap [SA0 relocate / SA1 own-addr / directory / file-not-found / non-disk decline / multi-drive dev9], real-ROM LOAD from BASIC, LOAD"$",8 listable vs LOAD"$",8,1 screen-dump footgun, storage-slot mount, CIA2↔IECBus wiring [ATN/CLK/DATA out + CLK/DATA in read-back, drive ATN ack], real-ROM LOAD over the bit-level bus with the trap DISABLED, .crt cartridge insert→ROML $8000 / ROMH $A000 / Ultimax $E000 + eject, bank-switched Ocean $DE00 bank-select + MagicDesk bank/bit-7 disable, KERNAL SAVE trap→folder PRG + non-disk fall-through). Cross-package: Devices.IEC 49 (incl. folder/.d64/.d71/.d81 write round-trips). Cross-package: Buses.IEC 14, Devices.IEC 42 (incl. IecSerialController↔IECDiskDrive full-transfer round-trip of all 256 byte values; 1581 .d81 directory/read/blocks-free/error-map/bad-size).
phase3-iec: DONE — LOAD over the bit-level IEC serial bus with the KERNAL trap DISABLED works (LoadOverBus_TrapDisabled_RealKernal_LoadsFile passes). CIA2↔IECBus wired (6 wiring tests) + the drive serial FSM proven correct (IecSerialTransferTests round-trips all 256 byte values) + real-KERNAL end-to-end. Fixes that mattered: atomic IecController.SetLines; RFD-arming (device must see CLK held low before honouring a CLK release — fixed the OPEN→TALK hang); protocol-cited talker bit timing (Ts=80µs setup / Tv=70µs valid, ≥60µs for a C64 listener; TYE=250µs EOI). C128 fast-serial groundwork: SRQ drivable (IecController.SetSrq).
blocker: REMAINING for full machine: C128 fast-serial burst FSM (SRQ drivable now — groundwork only); other .crt mappers (Final Cartridge III/Funplay/EasyFlash — bank 0 only); .d71 side-2 SAVE + dir-chain extension; virtual-keyboard PETSCII GRAPHIC glyphs. DONE: .d81 (D81DiskImage, 1581); .crt cartridge (C64CrtImage + ICartridgeMachine, Type-0 8K/16K + Ultimax via C64Pla ROML/ROMH overlays — drag-drop + cold-reset); bank-switched mappers Ocean(5)+MagicDesk(19) via $DE00 expansion register (C64IoBlock.OnExpansionWrite); SAVE (IWritableDiskImage on folder/.d64/.d71/.d81 + KERNAL $FFD8 trap)
```

**Status:** **Briefed** (2026-05-17, 1094 lines) — ready for porting agent
**Wave:** 1
**Briefing:** [`src/docs/architecture/c64-machine-port-briefing.md`](src/docs/architecture/c64-machine-port-briefing.md)
**Briefing-agent honest unknowns:** VIC-II / SID / CIA / MOS6510 absent from `Chips.MOS` on master (prerequisite blocker); exact BASIC main-loop PC bounce range needs legacy trace; MOS6510 CPU port ownership unclear (CPU package vs machine package); `IExpansionCard.GameLine`/`ExromLine` shape not verified; `ISystemBus.InstallOverlay`/`SetOverlayEnabled` visibility not verified; VIC-II memory-fetcher signature shape; C64 power-on RAM pattern via builder
**CPU dependency:** `RetroCore.CPU.MOS6502` ✅ on master
**Chip dependencies (survey from legacy first):** VIC-II (graphics), SID (sound), CIA × 2 (I/O), PLA (memory bank logic), keyboard matrix
**Owner:** unassigned
**Last update:** 2026-05-17

## Scope

Port the Commodore 64 from `Emulated.Machines/Commodore/C64/` into the canonical NuGet machine pattern. Iconic home computer, MOS6502 @ 1 MHz, 64 KB RAM, 320×200 / 160×200 color, multi-channel SID audio, color cartridges.

## Blockers

1. Briefing not yet written (will be drafted in a parallel agent run).
2. Chip survey not yet done — VIC-II / SID / CIA / PLA may or may not be on master in `Chips.MOS`. Verify before agent starts.

## Quick start for the porting agent

1. Read this TODO and the master index at `src/PORT-STATUS.md`.
2. Read the briefing end-to-end.
3. Read these skills: `retrocore-machine-integration`, `retrocore-csharp`, `retrocore-cpu-design` (for context).
4. Survey `src/Chips/RetroCore.Chips.MOS/src/` for VIC-II / SID / CIA / PLA — if absent, file a chip-port TODO first and STOP.
5. Follow the briefing's commit cadence.
6. Update Status in this TODO and in `src/PORT-STATUS.md` at every major milestone.
7. Mark Owner to your agent ID when claiming.
8. Boot regression gate: running the C64 startup BASIC banner (`READY.`) is the target. SunOS-style milestone: PC reaches the BASIC interpreter's main idle loop.

## Joystick

Done 2026-11-18: both control ports go through the shared controller code (`src/docs/architecture/controller-input-design.md`); the CIA #1 bits and the manual pages are in `Chips.MOS/src/CIA/MOS6526/CommodoreControlPorts.cs`. Tests `C64JoystickTests`.

