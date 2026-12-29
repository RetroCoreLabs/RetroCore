# IBM VGA — clean-room port (Phase 1)

Full path: `src\docs\architecture\vga-port.md`

Clean-room (MIT) IBM VGA adapter for the PC/AT family. Behaviour is aligned to the
documented VGA register set and cross-checked against MAME and dosbox-x
(`E:\Dev\Emulators\x86\dosbox-x\src\hardware\vga_*.cpp`) — **no reference code copied**.

## Where it lives

- `src\Chips\RetroCore.Chips.Ibm\src\Video\Vga\`
  - `VgaEnums.cs` — ports, CRTC/SEQ/GC/ATC register indices, Misc/Status bit flags,
    all decorated with `[Description]` / `[ChipRegisterBits]` metadata.
  - `IbmVgaCard.cs` — register files, DAC, capabilities, synthetic retrace timing,
    `Reset`, config recompute. `[Chip]` + four `[ChipRegisterMap]` banks.
  - `IbmVgaCard.Io.cs` — `IIODevice` surface (ports `0x3B0`-`0x3DF`).
  - `IbmVgaCard.Memory.cs` — `IMemoryDevice` planar engine (write modes 0-3, read
    modes 0-1, chain-4 / odd-even / planar addressing, latches, set/reset, bit mask).
  - `IbmVgaCard.Render.cs` — text 03h, packed 256 (13h), planar 16-colour (10h/12h).
- Tests: `src\Chips\RetroCore.Chips.Ibm\tests\IbmVgaCardTests.cs` (23 tests).

## Design notes

- The card OWNS its 256 KB display memory as an `IMemoryDevice` over
  `0xA0000`-`0xBFFFF`. VGA memory is not plain RAM: one CPU byte write can touch all
  four planes through the latches and raster-op hardware.
- Memory is held as one 32-bit cell per byte offset, packing the four planes (plane 0
  = bits 0-7 … plane 3 = bits 24-31), so a masked read-modify-write hits all planes at
  once — the classic VGA helper-table layout (`ExpandTable` / `FillTable`).
- Text mode is faithful: character codes in plane 0, attributes in plane 1, glyphs in
  plane 2 (where the BIOS uploads its font). The renderer reads glyphs straight out of
  plane 2 — **no embedded font ROM**.
- Synthetic raster timing in `Tick()` drives the Input-Status-1 retrace bits the BIOS
  polls and latches a frame at the start of vertical retrace. It is not a
  cycle-accurate CRTC FSM (not needed for the listed modes).
