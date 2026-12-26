# Handoff — CoCo 3 / NitrOS-9 gshell: from "crashes" to "renders blank"

**Date:** 2026-06-17
**Audience:** a fresh LLM picking up the CoCo 3 GIME work.
**Full path of this file:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Tandy\RetroCore.Machines.Coco\HANDOFF-gshell-video.md`

---

## TL;DR

The long-running CoCo 3 corruption bug is **FIXED**. NitrOS-9 Level 2 (EOU) boots from the
Glenside IDE, and **`gshell` (the MultiVue GUI) now runs without crashing** — the CPU stays in
healthy kernel code. The remaining problem is purely **GIME native-graphics rendering**: the
gshell desktop displays as a near-blank screen (solid yellow = palette index 0). Our GIME video
*read* path is verified correct against the reference C emulator; the open question is why the
**first screen block (the one the video base points at) reads empty** while later screen blocks
have content.

**79/79 Coco tests pass. Code is clean (all temp diagnostics removed). PORT-STATUS in sync.**

---

## How to reproduce / drive the machine

1. Start the host (it serves an MCP on :46000 and DAP on :4711):
   ```
   cmd /c "E:\Dev\Repos\Ronny\RetroCore\src\UI\RetroCore.UI.Sdl2\start-coco3.bat --dap"
   ```
   The batch file applies `machine.rom disk hdblba.rom` + `machine.mount ide 68IDE.VHD` and stops
   at the BASIC "OK" prompt. **Host build is sometimes blocked by unrelated uncommitted C64 /
   AtariST "unused field" errors** — pre-build once with
   `dotnet build -c Release -p:TreatWarningsAsErrors=false` so the `dotnet run` finds it up-to-date.
2. Drive via the `retrocore` MCP: `kb.queue DOS\r` (boots NitrOS-9, ~20s), then `kb.enter` (skip the
   time prompt), wait ~45s for the shell, then **the user types `gshell` on the SDL window** (scripted
   `kb.queue` into OS-9 is unreliable — drops keys; live SDL typing works).
3. Inspect: `chip.dump "GIME TCC1014"`, `mmu.map`, `mmu.status`, `display.save <path.bmp>`,
   `cpu.pc`, `cpu.disasm`, `mem.dump <addr> --count=N` (logical only).
4. DAP also works for register reads: connect to `127.0.0.1:4711`, `debug_evaluate PC` / `S` / etc.
   (Physical-address data watchpoints are NOT functional on this 6809 DAP; only logical.)

---

## The fix that stopped the crash (already landed)

Three GIME MMU corrections in `src\Gime\Gime.cs`, derived from the reference doc
`E:\Dev\Emulators\Dragon\VCC\docs\COCO3_MMU.md` + source `E:\Dev\Emulators\Dragon\VCC\tcc1014mmu.cpp`:

1. **ROM-overlay write protection** (`WriteCpu`): CPU writes to the top four physical blocks
   (`stdMapBase+4 .. stdMapBase+7` = blocks 60-63 on 512K) are **discarded** while in ROM mode
   (`!_samTy`), except the MC3 constant-RAM vector page. Mirrors VCC `MemWrite8`:
   `if (MapType | block<VectorMaska | block>VectorMask) write; else drop`.
2. **MMU bank reset values** = the standard top-of-RAM map (`_stdMapBase + (i & 7)` for all 16 banks),
   not zero.
3. **MMU bank write masking** to the RAM block width (`value & _blockMask`).

Tests updated to the correct discard semantics: `Write_UnderRomWindow_IsDiscarded_InRomMode`,
`RomGating_AllRam_WhenSamTySet`, `Mc3_ConstantRamAtFe00`. New `GimeMmuReferenceTests.cs` (13 tests)
locks MMU behavior against the reference.

**RAM stays 512 KB.** 2 MB was a red herring — the reference + MAME run gshell fine at 512K. Do not
bump RAM.

---

## The remaining bug — GIME graphics renders blank

### What we know for certain
- At the gshell screen: `$FF98=$80` (graphics, BP=1), `$FF99=$35` (200 lines, HRES=5 → 80 bytes/row,
  CRES=01 → 2 bpp → 320×200×4-colour), video base `$FF9D:$FF9E = $EC:$00` → physical `$76000` = block 59.
- grfdrv (`level2/cmds/grfdrv.asm`, NitrOS task 1) allocates **4 consecutive screen blocks** via
  `F$AlHRAM` and maps them into **task-1 pages 4-7** (`stb >$FFAC/$FFAD/$FFAE/$FFAF`, ~line 547). For
  gshell these are **blocks 59, 60, 61, 62**. Video base = block 59 (the first block).
- The OS is **healthy** during all this (PC in kernel code, no derail). Task switching works
  (live capture showed `task=1`, the task-1 banks used correctly).
- `display.save` → **solid yellow** = palette[0] (`$30` = RGB(AA,AA,00)). Yellow everywhere means the
  video DMA reads **all index-0 (zeros)** at the base.
- A live `WriteCpu` diagnostic (since removed) captured grfdrv filling **block 62** (4th screen block,
  logical `$E0xx` page 7) with `$AA` (the MultiVue 50%-gray dither) — `samTy=True`, `dropped=False`,
  so those writes **landed**.

### The contradiction to resolve
Block 62 (4th screen block) got the dither, but block 59 (video base, 1st block) reads **empty**.
So the desktop content is (at least partly) in RAM, but **not at the address the video base points
to**. Either:
- **(A)** grfdrv never wrote block 59 in our run (its page-4 / `$8000` writes didn't reach
  `_ram[$76000]`), or
- **(B)** our video base is off by N blocks (should show block 62, not 59), or
- **(C)** grfdrv fills the visible area only and block 59 holds a header/non-pixel region we then
  misread, or
- **(D)** a write-protection / TY-state interaction drops the page-4 writes specifically.

### Decisive next experiment
Re-add the temporary `WriteCpu` diagnostic (see git history / memory for the exact closure) but this
time log **ALL** writes to physical blocks **59, 60, 61** (not just 62), with PC + task + `_samTy`.
Launch gshell. Determine:
- Does block 59 (`$76000-$77FFF`) ever get written? With what values, from what PC, in which task,
  with `_samTy` = ?
- If block 59 IS written but the video still shows zeros → the video base / `ReadPhysical` indexing is
  wrong (compare `GimeVideo.RenderGraphics` base usage against `Gime.VideoBaseAddress` once more).
- If block 59 is NEVER written → grfdrv's first-block writes are being dropped or misrouted; check the
  task-1 page-4 path in `Gime.WriteCpu` / `ResolveBlock` for block 59 specifically (note 59 < 60 so the
  ROM-overlay guard does NOT apply to it — so a drop there would be a *different* bug).

Alternatively, read physical `$76000` directly after gshell draws (map it into a logical page via the
MMU, or add a one-off `ReadPhysical` debug command) and compare to `$7C000` (block 62) which we know
has the dither.

---

## Verified-correct (do NOT chase these)
From two expert C-vs-C# comparison agents against `E:\Dev\Emulators\Dragon\VCC`:
- **GimeVideo read path** (base decode, HRES/CRES geometry, 2bpp MSB-first unpack, 6-bit RrGgBb
  palette→ARGB) — matches VCC exactly.
- **MMU at 512K** (translation, ROM overlay, write-protect range, reset state, size constants) —
  faithful to VCC.
- Only real 512K divergence found: **MMU bank read-back returns `& _blockMask` (6-bit) vs VCC's raw
  written byte** — LOW impact (physical block round-trips through the write mask; NitrOS doesn't test
  the top 2 bits). Optional parity fix: keep a separate raw `_mmuBanksRaw[16]` for read-back.
- `$FF9B` DistoOffset / `VidMask` / 8 MB MmuPrefix are unmodelled — **harmless at 512K**, would matter
  only at 2 MB+.

Two agents are resumable if deeper digging is wanted (display `a2a5099760785a9b8`, mmu
`a315edea6e41c5fdf`).

---

## After the video: the user's other requests (queued)
1. **Keyboard responsiveness.** The user noted ours feels sluggish vs the reference (sometimes need to
   hold a key ~1s). Align the matrix scan/debounce. (Note: it intermittently "works fine" — timing/
   focus dependent.) Reference: `E:\Dev\Emulators\Dragon\VCC` keyboard handling.
2. **Floppy / CoCo-SDC boot path.** The reference boots EOU from **floppy `68EMU.dsk` + CoCo SDC
   `68SDC.VHD`** (NOT HDB-DOS LBA — so no "HDB-DOS 1.5R1 LBA" banner). Our path uses HDB-DOS IDE
   (`hdblba.rom` + `68IDE.VHD`). The user wants us to also boot the floppy + SDC images. This needs a
   **CoCo SDC** device (we don't have one). IDE (`68IDE.VHD`) and SDC (`68SDC.VHD`) are different
   controllers. Reference SDC sim is in VCC. Files in
   `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\Coco\Media\` (Disks\68EMU.dsk,
   HardDisks\68SDC.VHD, HardDisks\68IDE.VHD).
3. **Comprehensive code comments** from the user's NitrOS-9 docs — but **do NOT mention VCC, MAME, or
   any other emulator by name in source comments** (hard rule).

## Key references
- NitrOS-9 source (WSL): `\\wsl.localhost\Ubuntu\home\ronny\repos\nitros9` — grfdrv at
  `level2\cmds\grfdrv.asm`; user-authored docs `DOCS\NITROS9_GSHELL_INTERNALS.md`,
  `DOCS\NITROS9_MMU_DISPLAY_IO_API.md`, `DOCS\NITROS9_MMU_DISPLAY_IO_API.md`.
- Reference C emulator: `E:\Dev\Emulators\Dragon\VCC` (`tcc1014mmu.cpp`, `tcc1014registers.cpp`,
  `tcc1014graphics.cpp`, `docs\COCO3_MMU.md`, `docs\GimeRegisters.txt`).
- Our code: `src\Gime\Gime.cs`, `src\Gime\GimeVideo.cs`, `src\Gime\GimeRegister.cs`,
  `src\Coco3Machine.cs`, `src\CocoModelConfig.cs`.
- Memory file with the full saga: `project_reusable_ata_storage.md` in the auto-memory dir.
