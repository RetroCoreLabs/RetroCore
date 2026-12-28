# RetroCore.Chips.Sun — TODO

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Sun\TODO.md`

## Boot-blocking work for consumer machines

Consumer machines reference these items by id (S2 / S3 / S4) from
their own TODO files rather than duplicating the checklist.

Consumers: Sun4m (blocked NOW for SunOS boot on S2/S3), Sun4c
(blocked LATER at M3), future Sun2/Sun3 variants for the layout
helpers.

### S2. NVRAM CHRP partition checksum

OBP prints `nvram error detected, zapping pram` because the CHRP
system-partition checksum doesn't match what `Sun4mNvramLayout`
writes. SunOS reads the same partition and falls back to defaults
when the checksum is bad.

- [ ] Compute + store CHRP partition checksum after env-vars are
      written in `Sun4mNvramLayout` (formula per
      `openbios/forth/admin/nvram.fs` — XOR of partition bytes).
- [ ] NUnit test in `Chips.Sun.Tests`: round-trip nvram, run the
      OpenBIOS checksum verifier, assert "no zap" path.
- [ ] Sun4c will get its own `Sun4cNvramLayout` later — the
      checksum helper should be a static method on a shared class
      so both layouts call it.

### S3. NVRAM default `boot-device` entry

Consumer machines today seed `input-device=keyboard` and
`output-device=screen` but not `boot-device`. OBP picks its own
default; for `scsi0`-mounted images we want it to land on the right
target.

- [ ] Add `boot-device=disk:a` (OpenBIOS convention) to the default
      env-vars helper used by consumer machines.
- [ ] Make sure consumers can override via their `machine.start
      --args` path (`--boot-device=...`).

### S4. Bt458 CMAP fast-path cache

Not boot-blocking. `GetDisplayBuffer()` is the main suspect behind
Sun4m's 2 fps interactive observation; Sun4c will hit the same wall.

- [ ] Precompute `uint argbCmap[256]` on CMAP write; render path
      uses indexed lookup instead of byte-read + 3 array lookups +
      bitwise compose.
- [ ] NUnit test in `Chips.Sun.Tests`: `GetDisplayBuffer()`
      allocates zero per call when CMAP is stable.

## Outstanding chip-metadata decoration

Every display chip in this package needs the same Cli-browser decoration
applied to the Motorola MC6847 VDG (see
`src/Chips/RetroCore.Chips.Motorola/src/Video/MC6847/MC6847VDG.cs`
for the canonical example) and documented in the
`retrocore-chip-cli-decoration` skill.

Required additions:

1. **`SupportedVideoModes`** on the `[Chip]` attribute — declare every
   resolution / colour depth the silicon can output. For monochrome
   bwtwo this is a single mode; for the CG family it's the supported
   pixel-format / depth list per board variant.
2. **`CrystalHz`** on the `[Chip]` attribute — pixel-clock crystal
   frequency in Hz. Lets the Cli `video.info` command show the actual
   pixel rate alongside the scheduler frequency.
3. **`RecordFrameRendered()`** call at the end of every successful
   frame render (typically inside `Tick()` or wherever `HasNewFrame`
   is set). Drives the zero-alloc `FrameRateTracker` so the Cli
   `video.stats` command reports actual FPS, dropped frames, and
   last-frame-time.
4. **`[ChipRegisterMap]` + `[ChipRegisterBits]`** decoration on the
   chip's CSR / P4 / S4 register enums where they exist (BWTWO P4
   register, CgThree control register, CgFour FB-control register,
   CgSix S4 register, Bt458 RAMDAC palette). Mark every
   side-effect-on-read register `RegisterAccess.ReadHasSideEffects`
   AND **override `PeekByte`** (using the DRY `bool peek = false`
   helper pattern from skill §4) so `chip.read --peek` is safe.

## Per-chip status

| Chip                                          | Source file                                                       | Status                                                                                                |
|-----------------------------------------------|-------------------------------------------------------------------|-------------------------------------------------------------------------------------------------------|
| `SunBwTwo` (Sun-2/3/3x/4 monochrome)          | `src/SunBwTwo.cs`                                                 | `[Chip(66, …)]` present. Needs `SupportedVideoModes` (1152×900×1bpp), `CrystalHz`, `RecordFrameRendered`. |
| `SunCgThree` (Sun-4c colour, 8bpp)             | `src/SunCgThree.cs`                                               | Same — add `SupportedVideoModes` (1152×900×8bpp), `CrystalHz`, `RecordFrameRendered`.                    |
| `SunCgFour` (Sun-3 8bpp + mono overlay)       | `src/SunCgFour.cs`                                                | Same; document the mono-overlay + colour planes as separate `SupportedVideoModes` entries.              |
| `SunCgSix` (Sun-4c GX accelerator, 8bpp)      | `src/SunCgSix.cs`                                                 | Same; native + supported modes from the S4 register.                                                    |
| `SunCgTwoBoard` (Sun-2 colour, 8bpp Multibus) | `src/SunCgTwoBoard.cs`                                            | Same.                                                                                                  |

## Reference

- Decoration recipe: `~/.claude/skills/retrocore-chip-cli-decoration/SKILL.md`
- Sun display memory-map cross-reference:
  `~/.claude/projects/E--Dev-Repos-Ronny-RetroCore/memory/reference_sun_display_memmap.md`
- Canonical decorated example: MC6847 VDG (Motorola Chips package).

## Notes

- These chips already implement `IDisplayChip` via `ChipBase`; the
  `DisplayCapabilities` surface is wired but the new
  `SupportedVideoModes[]` + `CrystalHz` fields haven't been
  populated.
- `RecordFrameRendered()` lives on `DisplayChipBase`; SunBwTwo etc.
  derive from `ChipBase` directly (Path C composition — multi-window
  memory layout). Either (a) add a `FrameRateTracker` field on each
  chip and call `Record` from `Tick()`, or (b) lift the tracker into
  the `IDisplayChip` default-interface surface so Path C chips get
  it for free.
