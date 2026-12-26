# BBC Micro variants — hardware implementation handoff prompt

> **Copy-paste this whole file as the task for the next BBC LLM.** It is a
> self-contained delegation prompt. The catalogue scaffolding already exists;
> your job is to make the three WIP variants hardware-faithful.

---

## Context — what already exists (do NOT redo)

The BBC Micro family is already split into five unique catalogue machines, using
the same unsealed-base + thin-sealed-subclass pattern ZX Spectrum and CoCo use:

| Catalogue id | Class | File | Fidelity today |
|---|---|---|---|
| `bbcmicro` | `BBCMicroMachine` (the unsealed base) | `src\BBCMicroMachine.cs` | **Model B — fully wired** |
| `bbcmicroa` | `BbcModelAMachine` | `src\BBCMicroVariants.cs` | **Model A — fully wired** (16 KB) |
| `bbcmicrobplus64` | `BbcModelBPlus64Machine` | `src\BBCMicroVariants.cs` | **WIP — best-effort Model B** |
| `bbcmicrobplus128` | `BbcModelBPlus128Machine` | `src\BBCMicroVariants.cs` | **WIP — best-effort Model B** |
| `bbcmaster128` | `BbcMaster128Machine` | `src\BBCMicroVariants.cs` | **WIP — best-effort Model B** |

Package root: `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Acorn\RetroCore.Machines.BBCMicro`

The variant is selected by a `configId` string passed to the base constructor
(`base("b+64")`, `base("master")`, …). It is parsed in
`src\BBCMicroMachineConfig.cs : BBCMicroMachineConfig.ParseConfigId` into the
`BBCMicroMachineVariant` enum, then `ForVariant` returns an immutable
`BBCMicroMachineConfig` (variant identity, RAM size, `IsSupportedInV1` flag).

**The current best-effort build** (`src\BBCMicroMachine.cs : Build`) constructs
ALL variants so they appear in the catalogue, but clamps flat RAM to 32 KB and
always uses an NMOS 6502 — the `Build` method has a clearly-commented
`flatRamEnd` clamp and a single existing variant branch (the Econet ROM slot
selection). All 136 package tests pass with this scaffolding.

**Your job:** replace the best-effort path for the three WIP variants with real
hardware, flipping each to `IsSupportedInV1 = true` (in
`BBCMicroMachineConfig.ForVariant`) only once it reaches a locked regression
anchor.

---

## Rules (non-negotiable — same as the rest of RetroCore)

1. **Port — don't reinvent.** The reference emulator is **BeebEm**
   (`E:\Dev\Emulators\6502\beebem-windows`) plus MAME `bbc.cpp`. Match their
   memory maps / paging registers; cite file+line in comments. Clean-room: do
   NOT copy their source verbatim or name them in shipped artifacts beyond a
   citation comment. The authoritative SHEILA decode doc is already referenced in
   memory `reference_beebem_econet`.
2. **No LINQ, no `foreach`, no `async`/`await`.** Indexed `for`. Named delegates,
   no `Action`/`Func`/`EventArgs`. Zero-alloc hot paths (the bus read/write path
   is hot — use the existing `IMemoryDevice` fast-path style already in the package).
3. **One public type per file**; filename matches type; `dotnet format` clean.
4. **Tests are real and you RUN them.** Never assume green. A variant is only
   "supported" when a regression test locks a late-boot anchor (a banner or a
   known memory state), per the repo's "NEVER mark Done without a verified anchor"
   rule.
5. **Commits never mention Claude / AI.**
6. **PORT-STATUS sync:** any change here is under `Machines.*`, so after each
   change run `pwsh src\eng\scripts\sync-port-status.ps1` and reconcile drift.
   Update `Machines.BBCMicro\TODO.md`'s `status` fence as variants reach anchors.

---

## The hardware to implement, per variant

### Model A (`bbcmicroa`) — fidelity polish only (already boots)
Model A is functionally wired (Model B with 16 KB RAM). One known
inaccuracy to fix: **Model A had no user-port VIA**. Today `Build` instantiates
the user VIA unconditionally (`BBCMicroMachine.cs`, the `userVia` local + the
`UserVia` IRQ wiring). Gate it on `config.Variant != ModelA` (or wire it but
leave it unmapped / non-asserting). Add a test that a Model A `*FX`/user-port
probe behaves like real hardware. Low priority.

### Model B+ 64K (`bbcmicrobplus64`) — shadow-screen paging
The B+ adds 12 KB of "shadow" screen RAM and 20 KB usable, paged via the
**ACCCON-style control at `$FE34`** (on the B+ it is the "paged RAM" / shadow
control, a precursor to the Master's ACCCON). When shadow mode is on, the video
controller reads screen memory from the shadow bank while the CPU sees main RAM
in the same address window. Implement:
- the extra RAM banks as banked `IMemoryDevice`s (not a flat region — the 16-bit
  space is full),
- the `$FE34` paging register decode in `Sheila` (the SHEILA I/O block — see
  `src\Sheila.cs`),
- the video fetch reading the shadow bank when enabled (`BbcVideoUla` /
  `BbcVideoOutput`).
Reference: BeebEm `BeebMem.cpp` B+ paging; MAME `bbc.cpp` `bbcbp` map.
Anchor: B+ MOS banner + a shadow-mode MODE 0/128 screen rendering correctly.

### Model B+ 128K (`bbcmicrobplus128`) — B+ 64K + sideways RAM
Everything from B+ 64K, plus four 16 KB **sideways-RAM** banks selectable through
`ROMSEL` (`$FE30`). The existing `SidewaysRomBank` (`src\` — used for ROM slots)
needs RAM-bank support (writable banks 0–3 vs read-only ROM banks). Reference:
BeebEm B+128 sideways-RAM handling. Anchor: `*SRLOAD` / write-to-sideways-RAM
round-trips and a banner.

### Master 128 (`bbcmaster128`) — the big one
- **65C02 CPU.** The CPU core already exists (`CpuMOS6502` supports a CMOS level —
  see `CpuLevel6502`). In `Build`, select the 65C02 level for
  `config.Variant == Master128` instead of the hardcoded `CpuLevel6502.NMOS`.
- **ACCCON paging at `$FE34`** (the full Master version: bits select shadow RAM,
  filing-system RAM `$C000-$DFFF`, OS-hi vs RAM, etc.). Implement in `Sheila`.
- **128 KB layout:** 64 KB main + 64 KB split into shadow screen, filing-system
  RAM, and 4 sideways-RAM banks. Banked `IMemoryDevice`s, not flat.
- **Different ROM set:** MOS 3.20 (not OS 1.20), integral ADFS + View/ViewSheet +
  Edit + Terminal + BASIC IV in the sideways banks. Add Master-specific
  `[MachineRom]` slots (the base's slots are Inherited=false, so re-declare the
  Master ROM set ON `BbcMaster128Machine` — see how `ZXSpectrum128Machine`
  re-declares `editor128`/`basic128`). Note: `Build` currently hardcodes
  `RomManager.Resolve(typeof(BBCMicroMachine))` — parameterize it to resolve the
  ACTUAL machine type so the Master loads its own ROMs.
- **CMOS RAM + RTC** for the Master's configuration (`*CONFIGURE`) — a small
  battery-backed store + a real-time clock chip; persist via the package's NVRAM
  folder convention.
- **Keyboard:** Master adds a numeric keypad; extend `BbcKeyboardMatrix`.
Reference: BeebEm `BeebMem.cpp` Master paging + `bbc.cpp` `bbcm` map; the Master
Reference Manual (look in `E:\Dev\RetroDocs` by-machine BBC).
Anchor: the Master MOS 3.20 boot banner ("Acorn MOS" / "BBC Master") in MODE 7,
locked by a regression test.

---

## Definition of done (per variant)

1. The distinguishing hardware is emulated (not best-effort).
2. `BBCMicroMachineConfig.ForVariant` flips that variant's `IsSupportedInV1` to
   `true`, and the best-effort RAM clamp / CPU fallback in `Build` no longer
   applies to it.
3. A regression test boots the real variant ROMs to a verified late anchor.
4. The variant's `[Machine]` Description drops the "WIP" wording; the catalogue
   DisplayName drops "(WIP)".
5. `Machines.BBCMicro\TODO.md` status fence updated; `sync-port-status.ps1` green.
6. Full package test suite run and green (currently 136 tests).

---

## Files you will touch

- `src\BBCMicroMachineConfig.cs` — `IsSupportedInV1` per variant; any new config fields.
- `src\BBCMicroMachine.cs` — `Build`: per-variant CPU level, banked memory, remove
  the best-effort clamp for now-supported variants, parameterize `RomManager.Resolve`.
- `src\BBCMicroVariants.cs` — drop "(WIP)" labels; add Master `[MachineRom]` slots.
- `src\Sheila.cs` — `$FE30` ROMSEL / `$FE34` ACCCON decode.
- `src\SidewaysRomBank.cs` (or sibling) — writable sideways-RAM banks.
- `src\BbcVideoUla.cs` / video output — shadow-bank screen fetch.
- `src\BbcKeyboardMatrix.cs` — Master keypad.
- `tests\BBCMicroMachineTests.cs` (+ new per-variant test files) — boot anchors.

Start with **Master 128** (highest user value) or **B+ 64K** (smallest scope) —
your call; do ONE variant end-to-end (to a locked anchor) before starting the next.
