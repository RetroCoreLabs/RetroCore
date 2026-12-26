# ZX Spectrum port — handoff (2026-06-18)

Self-contained handoff for the next person on the Sinclair ZX Spectrum port.
Read this + `TODO.md` + `PORT-PLAN.md` before touching the code.

## Status: 48K + 128 boot, interactive; tape WIP

- **48K / Spectrum+** boot to the **© 1982 Sinclair Research** banner, run BASIC,
  take keyboard input, load `.sna`/`.z80` snapshots. DAP-verified, regression-locked.
- **128** boots its real **menu** (Tape Loader / 128 BASIC / Calculator / 48 BASIC /
  Tape Tester, © 1986) and is **interactive** — cursor-down + ENTER selects 128
  BASIC and typing echoes (framebuffer-verified).
- **All ROMs load from disk — nothing embedded.** Slots `system48` (`48.rom`),
  `editor128` (`128-0.rom`), `basic128` (`128-1.rom`) in `<root>\Machines\ZXSpectrum\ROMs`.
- **Cassette (.tap)** — **fully loads standard programs** (`LOAD ""` drives the real
  48K ROM loader through a complete header+data load; regression
  `RomTapeLoad_LoadsBasicProgram`). The historic "data-bit decode" failure was a
  `TapePlayer` end-of-block bug, now fixed — see "Open work" below.

**106 tests green** (28 `Chips.Sinclair` + 78 `Machines.ZXSpectrum`); `CPU.Z80`
296 green.

THE 128-MENU FIX (root cause of the old "boots 48 BASIC" bug): the 128's ROM 1
(`basic128`) must be the genuine **`128-1.rom`** (MD5 `6e09e5d3…`), NOT the plain
48K image — the editor cross-calls ROM 1 via `RST $28`, so the wrong ROM 1 sends
it to 48 BASIC. DON'T infer the 128 boot state from ROM paging (`$0001`) — the
128 menu/editor runs in ROM 1 too; dump the framebuffer to a BMP and LOOK
(`Diag_128K_DumpScreenBmp`), and disassemble ROM 0 locally via `m.Z80.Disassembler`
(`Diag_128K_DisassembleRom0Boot`) — no external reference needed.

## Open work (priority order)

1. **`.tap` decode — DONE (was the open item).** Standard header+data blocks now
   load to completion. Root cause was NOT Z80 timing (the `LD-EDGE` loop is
   canonical 59 T/iter; the isolated bit decode straddles the `$05CE LD A,$CB / CP B`
   threshold cleanly: '0'→B=$C1, '1'→B=$DE). It was a `TapePlayer` end-of-block bug:
   the LAST data bit's second pulse was collapsed into the 3.5M-T inter-block pause,
   so the ROM's final `LD-EDGE-2` ($05E3) reading the **parity byte** never got its
   terminating edge → every byte decoded perfectly, then the block failed its
   checksum. Every earlier bit gets that terminator free from the next bit's leading
   edge; the block's last bit has none. Fix: hold the last pulse full-length, then
   emit one trailing edge (new `Phase.BlockGap`) before the silent gap. Regression:
   `RomTapeLoad_LoadsBasicProgram` (end-to-end) + `TapePlayer_LastBitEmitsTrailingEdge…`
   (pure player). Remaining tape work: `.tzx` + a Tapes storage slot; verify on real
   game `.tap`s. Files: `src/Tape/TapePlayer.cs`, `src/Tape/TapImage.cs`.
2. **128 host speed (~25 FPS) — FIXED.** It was NOT the emulation (the 128 core runs
   46× real-time flat-out; self-throttled standalone it hits an exact 50 fps). The bug
   was shared: `Chips.Base/SoundMixer.BufferedSamples` summed generated−consumed across
   ALL chips, so the 2-chip 128 (Beeper + AY) reported ~2× the audio backlog of a 1-chip
   machine. The host (`Emulation.Hosting`) sleeps the emulation while
   `BufferedSamples > 4096` (fixed high-water) → the 128 tripped back-pressure twice as
   hard → exactly half speed (~1.75 MHz). Fix: `BufferedSamples`/`BufferCapacity` are now
   per-chip. A/B verified via the real engine + a draining consumer (buggy 128 = 1.74 MHz
   ratio 0.49; fixed = 3.36 MHz ratio 0.93). Regression:
   `Chips.Base SoundMixerTests.BufferedSamples_IsPerChip_NotScaledByChipCount`.
3. **128 snapshots** — bank-aware `.z80` v2/3 + 128 `.sna` (8 banks + `$7FFD`).
4. `.tzx` (turbo + typed-block superset) + a Tapes storage slot.

## Two packages

- **`src/Chips/RetroCore.Chips.Sinclair`** (NEW)
  - `src/Ula.cs` — the ULA. `DisplayChipBase, IIODevice`. 256×192 attribute-cell
    video (zero-alloc rasterise in `GetDisplayBuffer`), 50 Hz IM 1 interrupt
    (`Tick` counts 69888 / 70908 T-states → `OnInterruptRaised` + VSync), port
    `$FE` (`IsMappedPort` = even ports / A0 low). `[Chip]` + `[ChipRegisterMap]`
    decorated; debug-safe `PeekPort` (non-advancing keyboard scan). Owns the 16 KB
    screen bank; `SetScreenSource` repoints it for the 128K shadow screen.
  - `src/Beeper.cs` — the user's MIT 1-bit beeper, ported to the new
    `ChipBase, ISoundChip` push-per-chip style (16× fixed-point downsample +
    512-tap DC filter kept verbatim).
  - `src/UlaPalette.cs`, `UlaConstants.cs`, `UlaRegisters.cs`, `Variants/UlaVariant.cs`.

- **`src/Machines/Sinclair/RetroCore.Machines.ZXSpectrum`**
  - `src/ZXSpectrumMachine.cs` — one `[Machine(Id="zxspectrum")]` class,
    enum-variant. MachineBuilder bus. **Calls `bus.SetIOPortMask(16)`** — the ZX
    decodes the full 16-bit I/O port (keyboard rows A8–A15, `$7FFD`); MachineBuilder
    defaults Z80 to 8-bit, which would silently break the keyboard. Run loop ticks
    ULA + Beeper per T-state, AY at CPU/2.
  - `src/ZXSpectrumVariant.cs` / `ZXSpectrumConfig.cs` — table-driven; add a model
    = enum value + `ForVariant` row + ROM bytes.
  - `src/Keyboard/ZXSpectrumKeyboard.cs` — 8×5 matrix on the reusable
    `MatrixKeyboardBase`; the full virtual-keyboard layout override.
  - `src/Memory/PagedRamWindow.cs`, `src/IO/Spectrum128PagingPort.cs`,
    `src/IO/Ay128PortAdapter.cs` — 128K paging + AY decode.
  - `src/Joystick/ZXSpectrumJoystick.cs` — Kempston (`$1F`) + Sinclair.
  - `src/Snapshot/` — `SnaSnapshot`, `Z80SnapshotFile` (v1 + v2/3 48K),
    `ZXSnapshotState`, `ZXSnapshotLoader`. Reusable + decoupled from the machine.
  - `src/Rom/ZXSpectrumRoms.cs` — embedded 48K ROM (SHA-1
    `5ea7c2b824672e914525d1d5c419d71b84a426a2`).

## The keyboard model (validated against real ZX 48K)

CAPS SHIFT and SYMBOL SHIFT are **real matrix cells**, not modifier flags. Matrix
(column, row) mirrors the A8–A15 wiring exactly: row0 = CAPS/Z/X/C/V, … row7 =
SPACE/SYM/M/N/B. `ReadRows(rowSelect)` ANDs every selected row's columns and is
active-low; the ULA adds bits 5–7.

- Left Shift → CAPS SHIFT cell (0,0). Right Shift → SYMBOL SHIFT cell (1,7).
- `!@#$%&'()_ ; " : £ ? / * , .` are registered as **control-chars** on their base
  keys with SYMBOL SHIFT as the matrix ctrl cell, so typing the character presses
  base-cell + SYM-cell (the ZX chord). Layout-independent.
- Backspace/Delete → CAPS + 0 (DELETE). CAPS + SPACE → BREAK (emergent).
- CAPS + SYM can be held together → Extended mode.
- On-screen ENTER emits `'\r'` (the Char→QueueChar path; the HostKey-output path
  didn't reach this matrix machine). CAPS/SYM keys carry a Host output so the
  on-screen latch holds the cell.
- `IVirtualKeyboardMachine.TryGetKeyCell` is implemented (maps host key → cell)
  so physical keys highlight the on-screen key — this was the "nothing lights up"
  bug; the interface has TWO members and only `GetKeyboardLayout` was done.

## How to run / verify

```
! dotnet run -c Release --project src\Apps\RetroCore.Desktop   # Avalonia UI
```
…or the SDL host with MCP/DAP:
```
! src\UI\RetroCore.UI.Sdl2\start-cli.bat --machine zxspectrum
```
Then `machine.start zxspectrum` (48K), `machine.start zxspectrumplus` (Spectrum+),
or `machine.start zxspectrum128` (128 — boots its editor menu when `128-0.rom` is
in `Machines\ZXSpectrum\ROMs`). In the Avalonia gallery each is its own card.
DAP on 4711; `FRAMES` ($5C78) incrementing proves it's alive. Tests: `dotnet test`
the two `tests/` projects (run perf in **Release** — the 5M floor fails under
Debug + load).

Variant catalogue entries live in `src/ZXSpectrumVariants.cs` (thin no-arg
subclasses of the now-unsealed `ZXSpectrumMachine`; `[Machine]`/`[MachineRom]` are
Inherited=false so each re-declares its own; `[MediaDirectory]` is Inherited=true).

## Known gaps / NEXT (see TODO.md)

1. **128 menu — DONE.** ALL ROMs load from disk (`<RetroCore root>\Machines\ZXSpectrum\ROMs`,
   `%MyDocuments%\RetroCore` on Windows; no ROM is embedded). Slots: `system48`
   (`48.rom`, MD5 `4c42a2f0…`) for 48K/Spectrum+; `editor128` (`128-0.rom`, MD5
   `b4d2692…`) + `basic128` (`128-1.rom`, MD5 `6e09e5d3…`) for the 128. **The 128
   needs BOTH 128 ROMs.** ROOT CAUSE of the old "derail into 48 BASIC": ROM 1 was
   falling back to the plain embedded 48K image, but the editor cross-calls ROM 1
   via `RST $28` ($023D → 48K CL-ALL etc.) and the 128's ROM 1 is a *modified* 48K
   ROM — the plain image diverges → 48 BASIC. Genuine `128-1.rom` fixes it; the
   menu renders (framebuffer-verified). Regression:
   `Spectrum128K_BootsItsMenu_NotDerailedTo48Basic`. KEY DEBUG TECHNIQUE: don't
   infer the 128 boot state from ROM paging (`$0001`) — the 128 menu/editor runs
   in ROM 1 too. Dump the framebuffer to a BMP and LOOK (`Diag_128K_DumpScreenBmp`),
   and disassemble ROM 0 locally with `m.Z80.Disassembler` (`Diag_128K_DisassembleRom0Boot`)
   — no external reference needed. NEXT: 128 bank-aware `.z80` v2/3 + 128 snapshot
   state; investigate the ~25 FPS / ~1.75 MHz host timing.
2. **`.tap`/`.tzx` tape** — greenfield: TZX/TAP pulse parser + a tape player
   driving `Ula.SetEarInput` (hook exists) + a Tapes storage slot.
3. **Contended-memory timing** — deferred, documented limitation (matches legacy).
4. The Avalonia UI build needs the C64 machine to compile (shared reference).

## Gotchas that bit (don't re-discover)

- Z80 `OpHALT` must rewind PC (park on the opcode) — else the ROM's EI/HALT main
  loop runs away and the interrupt return is corrupted (post-banner hang).
- `SetIOPortMask(16)` is mandatory for the ZX (16-bit I/O decode).
- Most `.z80` files in the wild are v2/v3, not v1.
- The real rasteriser/citations are in legacy `Chips/Screen.cs`, not `ScreenV3.cs`
  (a stub) — the briefing cited the wrong file.
