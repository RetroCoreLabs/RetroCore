# TODO — RetroCore.Machines.ZXSpectrum

```status
package: RetroCore.Machines.ZXSpectrum
phase: 48K + Spectrum+ + 128 boot from disk; 128 BOOTS+NAVIGATES its menu into 128 BASIC; .sna/.z80 load; .tap cassette LOADS standard programs (full header+data block decode) (16 / 16)
boots: 48K yes (© 1982 banner, interactive). 128 yes — boots + is INTERACTIVE: cursor-down+ENTER selects 128 BASIC and typing echoes (framebuffer-verified). Needs 128-0.rom + 128-1.rom in the ROMs folder.
tests: 108 green (80 Machines.ZXSpectrum + 28 Chips.Sinclair); CPU.Z80 296 green
blocker: none for boot/interactivity/tape/speed. .tap is a byte-stream CHARACTER device (CharacterDeviceManager) — a host transport (file/TCP) streams it in and the run-loop pump feeds the streaming TapePlayer codec; NOT a block-storage slot. Open: .tzx + 128 snapshots. (128 host speed FIXED — was a shared SoundMixer back-pressure bug, see below.)
```

**Status:** **48K DONE + interactive. 128 BOOTS ITS MENU** (2026-06-18). All ROMs load from disk — the embedded 48K ROM was removed. ROOT CAUSE of the earlier "derail into 48 BASIC": the 128's ROM 1 (`basic128` / `128-1.rom`) was falling back to the plain embedded 48K image, but the 128 editor cross-calls ROM 1 via `RST $28` into routines that differ from the plain 48K ROM → it booted 48 BASIC. Supplying the genuine `128-1.rom` (MD5 `6e09e5d3…`) fixes it — the 128 menu renders (framebuffer-verified). See [`HANDOFF.md`](HANDOFF.md).
**Wave:** 1
**Briefing:** [`src/docs/architecture/zxspectrum-machine-port-briefing.md`](src/docs/architecture/zxspectrum-machine-port-briefing.md)
**Key briefing decisions:** Two-package plan — NEW `Chips.Sinclair` package (housing the ULA chip) + the machine. ULA = `IIODevice + IDisplayChip + ISchedulableDevice`, owns 256x192 framebuffer, 50 Hz IM 1 IRQ, port $FE keyboard/border/beeper mux. Enum-variant covers 16K/48K/128K/+2/+2A/+3 — 48K and 128K are flagship configIds for v1; others throw `NotImplementedException`. AY-3-8912 reused from existing `Chips.GeneralInstruments`.
**Briefing-agent honest unknowns:** `MemoryMapper.Chip(..., useFastPath:false)` read routing for contended memory; `InstallOverlay`/`SetOverlayEnabled` hot-swap allocation; existing Beeper chip shape; 48K ROM SHA; 128K ROM image availability; `IIODevice.ReadPort` receiving full 16-bit Z80 port; contended-memory timing (argued both sides; recommended deferred); banner attribute-RAM check pattern needs legacy boot trace
**CPU dependency:** `RetroCore.CPU.Z80` ✅ on master
**Chip dependencies (survey first):** ULA (Uncommitted Logic Array — Sinclair custom; will need its own port in `Chips.Sinclair` or similar), AY-3-8912 (sound for 128K models — likely `Chips.GeneralInstruments`)
**Owner:** unassigned
**Last update:** 2026-06-17

## Done (2026-09-04) — hand-ticks removed; DeviceScheduler owns every clocked chip

`Run()` drove the ULA, beeper, tape and AY by hand, which breaks HARD RULE #0 of the
`retrocore-machine-integration` skill. They are now registered in `RegisterScheduledDevices()`
(ULA and beeper at the CPU clock, AY at CPU/2) and `Run()` advances the scheduler with
`DeviceScheduler?.ProcessTicks(cycles)` — one scheduler tick is one T-state, so every rate is
unchanged. `_ayCycleAccumulator` is gone.

**The tape needed care and is the interesting part.** The old loop ran ULA, then beeper, then
the tape's EAR update, so a tape pulse's level does not reach the ULA until the FOLLOWING
T-state — and the ROM loader times pulse EDGES in a tight loop, so that one-tick lag matters.
Two things preserve it exactly: the scheduler fires due devices in registration order, and the
`TapePlayer` is created lazily on tape load, so its pump registers *after* the ULA and beeper.
The coupling itself lives in a new nested `TapeEarPump : ISchedulableDevice` (step the player
one T-state, push `EarLevel` into `Ula.SetEarInput`) — the scheduler cannot express a
cross-chip hand-off on its own. `AttachTapeToScheduler()` unregisters the previous pump before
registering the new one, or every tape load would leave another dead device being clocked.

Suite 82/82, including the tests that would catch exactly this:
`Machine_InsertTape_FeedsEarLevelWhileRunning`, `RomTapeLoad_LoadsBasicProgram` and
`TapeCharacterDevice_StreamedBytes_DriveTheCodec`.
Analysis: `src/docs/architecture/machine-construction-and-clocking-uniformity.md`.

## Done (2026-06-15 → 06-17)
- `Chips.Sinclair` package: `Ula` (DisplayChipBase + IIODevice, 256x192 attr video, 50 Hz IM1, port $FE, FLASH, zero-alloc rasterise, [Chip]+[ChipRegisterMap] decorated) + `Beeper` (new ISoundChip push style). 28 tests.
- `Machines.ZXSpectrum`: 48K + Spectrum+ boot; 128K banked memory (`PagedRamWindow`) + `$7FFD` paging + AY-3-8912 via `Ay128PortAdapter`. MachineBuilder bus, 16-bit I/O decode (`SetIOPortMask(16)`). 48K ROM embedded.
- **Z80 HALT fix** (`CPU.Z80/src/Z80Instructionset.Load.cs` OpHALT rewinds PC) — was the post-banner hang; 296 Z80 tests still green.
- Input: full 8x5 matrix on `MatrixKeyboardBase`; Left Shift→CAPS, Right Shift→SYMBOL SHIFT; `!@#…` symbol chars via the ctrl-cell mechanism; Backspace→CAPS+0 (DELETE); ENTER; CAPS+SPACE=BREAK (emergent). Kempston `$1F` + Sinclair joysticks.
- Virtual keyboard: full 48K face (5 legend zones/key, colour-coded) + renderer `AboveKey`/`BelowKey` + per-legend colour (shared, additive); `TryGetKeyCell` for press-highlight.
- Snapshots: reusable `.sna` + `.z80` (v1 + v2/3 48K) loaders; drop works in Avalonia (`IProgramLoadable`) + SDL/CLI (`TryLoadFile`).
- Wired into retrocore-cli + UI.RetroCore. Perf gate 13.3M instr/sec.
- **All ROMs loaded from disk — embedded 48K ROM REMOVED.** New `system48` `[MachineRom]` slot (`48.rom`, MD5 `4c42a2f0…`) for 48K/Spectrum+; `editor128` (`128-0.rom`) + `basic128` (`128-1.rom`) for the 128. `BuildComponents` resolves all via `RomManager`; `BuildBus48K`/`BuildBus128K` take the resolved bytes. `ZXSpectrumRoms` is now just disk-presence helpers (`Has48kRom`/`Has128kRoms`/`Has128kRom1`); the `EmbeddedResource` + `src/Rom/48.rom` are gone.
- **128 MENU BOOTS — fixed.** Root cause was ROM 1: the `basic128` fallback used the plain 48K image, but the editor cross-calls ROM 1 via `RST $28` (the 128's ROM 1 is a *modified* 48K ROM). With genuine `128-1.rom`, the menu renders. Regression: `Spectrum128K_BootsItsMenu_NotDerailedTo48Basic` (checks the menu box in the upper bitmap). Diagnostics kept: `Diag_128K_WhichRomIsMappedAtReset`, `Diag_128K_DumpScreenBmp`, `Diag_128K_DisassembleRom0Boot`.
- **Variant catalogue entries** (`ZXSpectrumVariants.cs`, CoCo/Apple II family pattern): `ZXSpectrum128Machine` (id `zxspectrum128`) + `ZXSpectrumPlusMachine` (id `zxspectrumplus`) — thin no-arg subclasses of the now-unsealed `ZXSpectrumMachine`, sharing `FolderName="ZXSpectrum"`. The 128 (and Spectrum+) appear as their own CLI ids + Avalonia gallery cards. 5 tests.
- **128 menu is interactive** — `Spectrum128K_MenuIsInteractive_EntersBasicAndTypes`: cursor-down + ENTER selects 128 BASIC and typing echoes (framebuffer-verified). Note: 128 BASIC renders via the shadow screen (bank 7).
- **Cassette (.tap) — FULLY LOADS standard programs.** `Tape/TapePlayer.cs` (pulse-level state machine: pilot 2168 / sync 667+735 / bit 855·1710 / 1 s pause) + `Tape/TapImage.cs` (.tap parse + block build w/ XOR parity). `MountTape`/`InsertTape`/`RewindTape` + `.tap` wired into `TryLoadFile` / `IProgramLoadable`. Run loop feeds the EAR pin per T-state when a tape plays. `LOAD ""` drives the real 48K ROM loader through a complete header+data load (regression `RomTapeLoad_LoadsBasicProgram` asserts PROG..VARS + the loaded line). **THE BUG (fixed):** the loader read every byte perfectly then timed out on each block's **parity byte** and failed the checksum. Root cause = `TapePlayer` end-of-block collapsed the LAST data bit's second pulse into the 3.5M-T inter-block pause, so the ROM's final `LD-EDGE-2` ($05E3) never got its terminating edge. Every earlier bit got that terminator free from the next bit's leading edge; the block's last bit has none. Fix: hold the last pulse at full 855/1710 T, then emit ONE trailing edge (new `Phase.BlockGap`) before the silent gap. (NOT a Z80 T-state bug — the `LD-EDGE` loop is canonical 59 T/iter and the isolated bit decode straddles the `$05CE LD A,$CB / CP B` threshold cleanly: '0'→B=$C1, '1'→B=$DE.)

## NEXT
- **.tap loads — DONE.** Standard header+data blocks load to completion (`RomTapeLoad_LoadsBasicProgram`).
- **Cassette as a CHARACTER device — DONE (replaced the block-storage slot).** The cassette is a byte-stream character device, not a block device. `ZXSpectrumMachine` creates a `MachineConsole("tape")` and registers it with the base `CharacterDeviceManager` (`MachineBase.CharacterDevices`). A host transport streams raw `.tap` bytes into it (`console.attach tape file:<path>` → `FileTransport`); the run-loop `PumpTapeDevice()` drains the device into the streaming `TapePlayer` codec, which parses `.tap` blocks out of the byte stream and decodes them to EAR pulses (decoding lives OUTSIDE the device). `InsertTape(bytes)` feeds the same streaming codec directly for in-memory bytes (drag-drop, `MountTape`). `.tap` is back in `IProgramLoadable.ProgramFileExtensions`, so the `DropClassifier` routes a dropped `.tap` as a Program → `LoadProgramFile` → `IsTape` → `InsertTape`. Tests: `TapeCharacterDevice_IsRegistered` + `TapeCharacterDevice_StreamedBytes_DriveTheCodec` + `StreamingPlayer_*` (ZX) + `ZXSpectrum_tap_classifies_as_program_routed_to_tape` (UI.RetroCore) + `FileTransport*` (Transports.Tcp). Remaining tape work: `.tzx` (turbo + typed-block superset); verify on real game `.tap`s (multi-block, custom loaders may differ).
- **128 host speed (~25 fps) — FIXED.** Root cause was NOT the emulation (the 128 core runs 46× real-time flat-out; the machine self-throttle hits an exact 50 fps standalone). It was a SHARED bug in `Chips.Base/SoundMixer.BufferedSamples`: it summed generated−consumed across ALL chips, so the 128 (Beeper + AY = 2 chips) reported ~2× the audio backlog of a 1-chip machine for the same latency. The host (`Emulation.Hosting/EmulationEngine`) sleeps the emulation while `BufferedSamples > 4096` (fixed high-water), so the 128 tripped back-pressure twice as hard → exactly half speed (~1.75 MHz, 25 fps). Fix: `BufferedSamples` + `BufferCapacity` are now per-chip. A/B verified end-to-end via the real engine + a draining audio consumer: buggy 128 = 1.74 MHz (ratio 0.49), fixed 128 = 3.36 MHz (ratio 0.93). Regression: `SoundMixerTests.BufferedSamples_IsPerChip_NotScaledByChipCount`. Benefits every multi-sound-chip machine.
- 128 host speed: ~25 FPS / ~1.75 MHz reported — investigate 128 frame T-state count / IM1 timing (128 = 70908 T/frame vs 48K 69888) or per-T-state AY/ULA cost.
- 128K bank-aware `.z80` v2/3 + 128K snapshot state (8 banks + `$7FFD`).
- Contended-memory timing (documented limitation; deferred).
- Decorate the AY adapter / paging port / joystick for `chip.*` (ULA + Beeper already decorated).

## Scope

Port the Sinclair ZX Spectrum from `Emulated.Machines/Sinclair/ZXSpectrum/`. Z80 @ 3.5 MHz, 16/48/128 KB RAM, ULA-driven 256×192 attribute-cell color, single-bit beeper sound (48K) + AY-3-8912 (128K), tape loading.

## Blockers

1. Briefing pending.
2. **No `Chips.Sinclair` package on master** — the ULA needs a home. Decide: new package, or fold into `Chips.Atari` / `Chips.MOS` / etc.? Briefing must decide.
3. AY-3-8912 status in `Chips.GeneralInstruments` — verify before agent starts.

## Quick start for the porting agent

1. Read briefing + `src/PORT-STATUS.md` + skills.
2. If `Chips.Sinclair` doesn't exist, scaffold it AND the ULA chip before the machine.
3. Variant scope: pick 48K and 128K as the two flagship configIds; +2 / +3 etc. are follow-ups.
4. Follow briefing commit cadence.
5. Boot regression gate: ZX Spectrum copyright banner on screen + cursor blinking.

## Joystick

Done 2026-11-18: Kempston, ZX Interface 2 (two joysticks) and cursor interfaces from their manuals, chosen by the `joystick` setting; the sockets are controller ports (`src/docs/architecture/controller-input-design.md`). Tests `ZXSpectrumJoystickInterfaceTests`, `ZXSpectrumJoystickTests`. Open: the +2/+3 built-in sockets are declared (`ZXSpectrumConfig.HasJoystickSockets`) but those models do not run yet.

