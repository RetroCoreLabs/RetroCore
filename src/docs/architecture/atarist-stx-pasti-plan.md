# Atari ST `.stx` (PASTI) support — plan

Status: **Phase 1 (parser) DONE. Phase 2 Tier A (StxFloppyController overlay +
`.st`/`.stx` routing, weak bits) DONE** (6265d077f, weak-bit polarity fixed
591e575d8). **Tier B mostly DONE** (44728a1e5): Read Address (recorded IDs +
CRC), Read Track (recorded track image), ID_Track-gated Read Sector. **Timing
tables PARSED** (4b04dd73a) into `StxSector.TimingData`. No WD-core change.
Remaining: (a) the timing-DRIVEN read path — turn the controller's instant DRQ
into a scheduler-paced, table-derived per-byte cadence so a protection's MFP-timer
measurement matches (deferred until a real timing-protected title is in scope);
(b) actually launching the games — they reach the EmuTOS desktop because their
loaders bail for a game-specific reason (needs loader disassembly at `$1004`), NOT
an `.stx` gap.

Full path of this document:
`E:\Dev\Repos\Ronny\RetroCore\DOCS\Architecture\atarist-stx-pasti-plan.md`

## Goal

Boot copy-protected Atari ST games distributed as PASTI `.stx` dumps (e.g.
*Dungeon Master*) — the protection only survives in `.stx`, not in a plain
sector image (`.st`).

## Hard constraint (from the user)

**Do NOT modify the shared WD FDC core** (`Chips.WesternDigital\…\WD17XXFDC.cs`
+ `FloppyDriver.cs`). That chip is used by the Dragon, CoCo and BBC Micro. Any
`.stx` integration must be an **overlay / subclass / event-hook** that lives in
the Atari-specific packages, leaving the common controller untouched.

## Phase 1 — parser + data model (DONE)

100% original C#, clean-room (the PASTI binary layout was understood from
Hatari's `floppy_stx.c` / `floppy_stx.h`; no GPL code or comments copied). No
FDC dependency at all.

Landed in `Chips.Atari\src\Storage\Stx\`:
- `StxDiskImage` — parses the file header + every track block; `Parse(byte[])`,
  `LooksLikeStx`, `FindTrack(track, side)`.
- `StxTrack` — physical track/side, sectors, optional raw track image.
- `StxSector` — address field (track/head/sector/size + CRC), data, weak-bit
  ("fuzzy") mask, FDC status flags (`Fuzzy` / `Rnf` / `Crc` / `VariableTime` /
  `Deleted`), `SectorSize`.

Tests (`Chips.Atari\tests\Storage\StxDiskImageTests.cs`, 7 green): magic/length
rejection, header decode, "simple" 512-byte track (synthesised IDs),
full-descriptor track with a fuzzy sector + a record-not-found sector,
truncation rejection, and parsing the **real `Dungeon Master.stx`**.

### Empirical protection profile of `Dungeon Master.stx`

Parsing the real dump reports: **80 tracks, 800 sectors, exactly 1 fuzzy
(weak-bit) sector, 0 record-not-found, 0 variable-time, 0 track images.**

That is the key finding: Dungeon Master's protection is **a single weak-bit
sector**. The classic check is "read the sector twice and require the two reads
to differ" — a plain `.st` reads identically every time and fails the check.
So a *minimal* `.stx` read path (normal sector reads + weak-bit randomisation on
that one sector) is enough to boot Dungeon Master — we do NOT need the full
PASTI feature set (timing tables, track images, variable bit width) for it.

## Phase 2 — FDC integration (PLANNED)

### Decoupling point

`AtariSTDMA` currently holds a concrete `WD17XXFDC _fdc` and calls
`_fdc.PeekPort/ReadPort/WritePort` + consumes its `OnIrqtRequest` events
(`SetActiveFdc` already swaps which drive's FDC it mediates for — added for
drive B:). This is the single seam.

**Plan:** introduce an Atari-package-local abstraction for "a floppy device the
ST DMA can drive" — e.g. an interface `IAtariFloppyDevice` (PeekPort / ReadPort /
WritePort / `OnIrqtRequest`) **declared in `Chips.Atari`**. Then:
- A plain `.st`/`.img` disk keeps using `WD17XXFDC`, adapted to the interface by
  a tiny wrapper in `Chips.Atari` (the WD chip already exposes those exact public
  members — the adapter is pure forwarding, the WD core is untouched).
- A `.stx` disk is served by a NEW `StxFloppyController` (in `Chips.Atari`) that
  implements the same interface directly, backed by `StxDiskImage`.
- `AtariSTDMA._fdc` becomes `IAtariFloppyDevice`; `SetActiveFdc` takes the
  interface. (This is a change to the Atari DMA only — NOT the shared WD core.)

This satisfies the constraint: the common WD FDC is never edited; `.stx`
behaviour is a separate overlay device selected per-drive by the machine when an
`.stx` image is mounted.

### `StxFloppyController` responsibilities

It re-presents the WD1772 register/IRQ surface (Type I/II/III command shell +
DRQ/INTRQ), but its data comes from `StxDiskImage`. Scope it in two tiers:

**Tier A — minimal (boots Dungeon Master):**
- Type I (Restore/Seek/Step): mechanical, like the WD core (no media needed).
- Read Sector: look up the sector by the address-field ID in the current track;
  stream `StxSector.Data` to the DMA; surface the recorded `FdcStatus` (so an
  intentional CRC sector reports a CRC error).
- **Weak bits:** when `StxSector.HasFuzzyBits`, XOR fresh per-read randomness into
  the bit positions marked by `FuzzyMask` so two reads of that sector differ.
  Randomness must be seeded deterministically for tests (inject the RNG / a seed)
  — never `Math.Random()` on the hot path; vary by a counter for reproducibility.

**Tier B — full PASTI (other protected titles):**
- Read Address (return the sector's recorded ID field, including deliberate
  track/side/size mismatches).
- Read Track (return `StxTrack.TrackImage` — the raw MFM stream).
- Record-not-found sectors (address field, no data → RNF status).
- Variable-bit-width / timing tables (`ReadTime` + per-sector timing) for
  timing-based protection.

### Storage wiring

`FloppyDisk.AutoidentifyConfig()` currently returns `false` for `.stx`. The ST
mount path (`AtariSTMachine.WireFloppyStorage`) decides per-drive: if the mounted
image `LooksLikeStx`, build an `StxDiskImage` + `StxFloppyController` for that
drive and hand it to the DMA; otherwise use the existing `WD17XXFDC` path. (The
shared `FloppyDisk` / `AutoidentifyConfig` need not learn about `.stx` at all —
the ST machine routes `.stx` to its own controller.)

### Validation

1. Unit-test `StxFloppyController` Read Sector against synthetic `.stx` (normal
   sector returns its bytes; fuzzy sector returns two *different* reads).
2. Boot test: mount `Dungeon Master.stx` on the ST + Mega ST and assert it boots
   past the weak-bit protection check (no panic; reaches the title screen /
   game-loop anchor), mirroring the `AtariStGameBootPanicDiagnostic` pattern.
3. Regression: the entire existing `.st`/`.img` path is unchanged (WD core
   untouched); Dragon/CoCo/BBC suites stay green by construction.

## Out of scope (for now)

- Writing back to `.stx` (save games) — read-only first.
- `.ipf` (SPS CAPS) images — a different container; `floppy_ipf.c` exists as a
  later reference.
