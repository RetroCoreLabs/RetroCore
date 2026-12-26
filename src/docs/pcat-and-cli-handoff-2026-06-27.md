# Handoff — PC/AT 286 refresh validation, launcher fixes, AT hard-disk (open), `kb.keys` chord command

**Date:** 2026-06-27
**Areas touched:** `RetroCore.Machines.PCAT`, `RetroCore.Chips.Intel` (PIT),
`RetroCore.Commands.BuiltIn` (`kb.*`), `RetroCore.UI.Sdl2` (`start-at.bat`),
`RetroCore.Cli/README.md`.

This handoff covers four threads worked this session. Two are **DONE + committed**, one is a
**user-facing launcher fix (uncommitted)**, one is **NEW (uncommitted)**, and one is an
**OPEN bug with a half-done analysis** (AT hard disk not seen by FDISK).

---

## 1. REFRESH TIMING — DONE + COMMITTED (`b11e00c85`)

**Goal was:** validate the Award 286 BIOS `REFRESH TIMING` POST failure *before* touching the
shared Intel x86 cycle model, per the investigation spec.

**Outcome — the BIOS-visible refresh path (chip + CPU↔PIT coupling) is provably correct and
reference-aligned. The residual failure is isolated to the 286 instruction cycle model (Case B).**

What was proven (all measured, deterministic virtual time — NO host wall-clock):

- The device scheduler advances the PIT from emulated CPU cycles only
  (`DeviceScheduler.CurrentTime = cpuTick * nsPerTick`); no `DateTime`/`Stopwatch`/`TickCount`.
- PIT counter 1 (DRAM refresh) is programmed **mode 2, reload 18** (control word `0x54` at
  `F000:0E54`). The chip emits an OUT falling edge every **~20 PIT ticks** (= reload 18); port-0x61
  bit 4 toggles **99k×** during boot. Refresh-detect path is alive.
- Reference-aligned via two agents: MAME `pit8253.cpp` + `at.cpp` `portb_r` ("15.085us") and
  dosbox-x `keyboard.cpp` `read_p61` (`fmod(t,0.030)>0.015`) — our port-0x61 bit-4
  divide-by-two toggle and counter-1 mode-2 OUT waveform are **faithful**.
- The BIOS refresh count lands at **DX = 1010**, below the PASS floor (`1372 < DX ≤ 2287`).
  The counting loop retires too few iterations because the prefetch-floor in the 286 cycle model
  over-charges tight loops.

**Code added (committed):**
- `Chips.Intel/src/PIT/I8253.cs` — debug accessors `GetCounterMode`, `GetCounterReload`,
  `GetCounterModeNumber` (the last one fixes a *display* gotcha: the `Mode` enum stores
  pre-shifted control-word values so `(int)Mode.Mode2 == 4` — a trace printing the raw int showed
  a mode-2 counter as "mode 4"; it is NOT a chip bug).
- `Machines.PCAT/tests/PcAtFloppyBootTests.cs` — 4 `Refresh_*` tests:
  - `Refresh_port61_bit4_toggles_at_expected_pit_interval` (CI, ROM-free)
  - `Refresh_pit_is_not_host_wall_clock_driven` (CI, ROM-free)
  - `Refresh_pit_channel1_programming_is_decoded` (CI, ROM-free)
  - `Refresh_loop_trace_guard` (golden trace; ROM-gated, `Assert.Ignore` without the Award ROM) —
    measures the **chip-level** refresh interval (counter-1 OUT falling edges vs scheduler PIT ticks),
    NOT the BIOS-observed (aliased) interval.

**NEXT (separate branch, not done):** retune the Intelx86 prefetch-floor in
`CPU.Intelx86/src/CycleTiming/CycleTables.cs` and validate against the MOO SingleStepTests cycle
corpus. See `[[project_intelx86_cycle_accurate]]`. Keep this OFF the chip work.

---

## 2. `start-at.bat` launcher — BIOS + floppy fixes — UNCOMMITTED

File: `RetroCore.UI.Sdl2/start-at.bat`. Two user-reported problems, both fixed:

**(a) Wrong BIOS (SysVue instead of Award).** `RomManager` resolves the `bios` slot by matching
candidate filenames in order (`atbios.rom, openat.rom, ami286.rom, ibm5170.rom, bios.rom`). The
user's `…\PCAT\ROMs` has 14 images; `atbios.rom` (= a SysVue BIOS) wins, and `sweep_award286.rom`
is not even a candidate name. The diagnostic tests only get Award because they write a temporary
`roms.override.json` and delete it.
**Fix:** `start-at.bat` now writes `…\PCAT\roms.override.json` → `{ "bios": ".../sweep_award286.rom" }`
on every launch when that file is present (and prints `[start-at] BIOS pinned to Award 286: …`).
The override file was also written once by hand so the next launch already boots Award.
*Gotcha:* the `Diag_286_*` boot tests create-and-DELETE `roms.override.json`, so after running those,
re-run `start-at` to recreate it.

**(b) No floppy mounted.** start-xt and start-at have identical floppy logic but each scans its OWN
machine home. `pcdos330.img` lived only in `…\Machines\PCXT\Media\Disks`; the PCAT home had
no `Media\Disks` folder at all, so start-at found nothing.
**Fix:** when no floppy is found in the PCAT home, `start-at.bat` creates `Media\Disks` and seeds
`pcdos330.img` from the PCXT home (then a `%~dp0`-relative repo FDC fixture as fallback).
The file was also seeded once by hand.

**TODO:** commit `start-at.bat`. (The hand-written `roms.override.json` and seeded `pcdos330.img`
live under `%MyDocuments%\RetroCore\Machines\PCAT\…`, outside the repo — not committed, by design.)

---

## 3. OPEN BUG — AT hard disk: FDISK reports "No fixed disks present"

**Symptom:** on `pcat286`, `machine.slots` shows `hdd 0` mounted (`hd10.img`, 10 MB), but DOS FDISK
says "No fixed disks present". It WORKS on the PC/XT (`pcxt`), which reaches its disk a
different way (not via AT CMOS).

**Root cause (analysed, high confidence — NOT yet fixed):**
- PCAT wires the disk to an AT/IDE (ATA) channel at `0x1F0`/IRQ14 (`PcAtMachineBase.MountHardDisk`,
  `AtIdeAdapter`), register-compatible with the WD1003 the Award BIOS drives.
- `SetupCmos()` (`PcAtMachineBase.cs` ~line 663) sets floppy type (0x10), equipment (0x14), memory,
  century, checksum — **but NEVER sets CMOS reg 0x12 (the fixed-disk type)**. It stays 0, so the
  286 BIOS concludes there is no fixed disk.
- Additionally, the IDE drive geometry comes from `AtaDiskConfig.FromBytes` → `FromSectors` =
  **16 heads / 63 sectors** (LBA-style). The Award **286** BIOS predates IDENTIFY auto-detect; it
  uses a fixed drive-type TABLE indexed by CMOS 0x12 and (for the disk to be usable) the reported
  geometry must match a table type the BIOS knows.

**Why it's not a trivial one-liner:** the 10,485,760-byte (`hd10.img`, 20480-sector) image does not
map cleanly to a standard AT type. Type 1 = 306×4×17 = 20,808 sectors (10.65 MB) is slightly LARGER
than the image, so FDISK using the full reported geometry would read past EOF. The fix is coordinated:
  1. `SetupCmos`/`MountHardDisk` must set CMOS 0x12 (high nibble = drive 0, low = drive 1; nibble
     0xF = "use extended type byte 0x19/0x1A") to a type whose geometry the drive is configured to,
     and `RecomputeChecksum()` afterwards.
  2. The IDE drive must be built with that standard geometry (not 16/63), and must honour
     `INITIALIZE DEVICE PARAMETERS` (0x91) for CHS↔LBA translation (the ATA device already has this
     per the package XML — verify).
  3. The bundled blank disk size should match a standard type exactly (e.g. Type 1 = 306/4/17 =
     10,653,696 bytes, or Type 2 = 615/4/17 = 21,411,840 bytes ≈ the iconic AT 20 MB), so
     FDISK/FORMAT use the full disk with no past-EOF access.

**Recommended next step (was in flight when interrupted):** spin a READ-ONLY reference agent to nail
the exact mechanism against 86Box / PCem / MAME / dosbox-x / RetroDocs before implementing:
  - CMOS 0x12 nibble encoding (0 = none; 0xF = extended type in 0x19 drive0 / 0x1A drive1).
  - The AT drive-type table (cyl/heads/spt for types 1-4, 47/48) — cite the source.
  - Type 47 user-defined geometry CMOS layout (BIOS-specific — verify, don't guess).
  - Whether the Award 286 issues INITIALIZE DEVICE PARAMETERS, and the must-match-vs-must-be-≥
    geometry rule.
Then implement a generic type-picker in `MountHardDisk` (largest standard type that fits the image)
+ set CMOS 0x12, and make `start-at.bat` create the bundled blank at a clean type size.
**Do NOT guess the type-47 CMOS layout** (CLAUDE.md: never assume; align with reference).

---

## 4. NEW — `kb.keys` chord command — UNCOMMITTED

**Why:** Windows 11 intercepts physical CTRL+ALT+ESC (Award AT BIOS SETUP key) and CTRL+ALT+DEL
before they reach the SDL window, so a user cannot press BIOS/firmware hot-keys on the guest.

**What:** new `kb.keys` command (alias `kb.chord`) in
`Cli.BuiltInCommands/src/Modules/KeyboardCommandModule.cs`. Deliberately SEPARATE from `kb.queue`
(text) — it drives the physical key path `IInputMachine.KeyDown`/`KeyUp`, which becomes make/break
scancodes in the guest's keyboard controller.

```
kb.keys CTRL|ALT|ESC      # Award 286 AT BIOS SETUP
kb.keys CTRL|ALT|DEL      # reboot
kb.keys CTRL+ALT+ESC      # '+' separator
kb.keys SHIFT F10         # space separator
```

- Separators: `|`, `+`, or whitespace. Keys pressed in order, released in REVERSE (modifiers held
  while the action key is tapped). No inter-key delay (correct for FIFO controllers like the AT 8042).
- Name resolution in `TryResolveKey`: friendly aliases (CTRL/ALT/SHIFT default to LEFT; RCTRL/RALT/
  ALTGR/RSHIFT; ESC/ENTER/TAB/SPACE/DEL/INS/BKSP/HOME/END/PGUP/PGDN/arrows/BREAK/CAPS/PRTSC…), single
  digits 0-9 → D0..D9, then `Enum.TryParse` fallback for letters A-Z, F1-F24, and any exact `HostKey`
  name. Every token is resolved BEFORE any key is pressed, so a typo never leaves a key stuck down.
- Source is **heavily commented** (rationale, press/release order, separators, full alias table,
  applicability, and a "help-doc note" flagging the `<remarks>` block as the single source of truth
  for generated help). The friendly-name table in the `kb.keys` `<remarks>` must be kept in sync with
  `TryResolveKey`.
- Tests: 6 new in `KeyboardCommandModuleTests.cs` (chord down/up order, `+`/space separators,
  letters/digits/F-keys, unknown-key abort-without-pressing, no-machine, no-arg). **All 29 keyboard
  tests pass.**
- Docs: documented in `RetroCore.Cli/README.md` (new "Keyboard injection (`kb.*`)" section).

**Applicability caveat:** works on any `IInputMachine`; most reliable on FIFO keyboards (PC/AT). On a
scanned-matrix keyboard the immediate down-then-up *could* land in one scan window — the primary
target (PC/AT hot-keys) is unaffected.

---

## Pending commits (this session's work)

Suggested to commit together (mine only — do NOT sweep the pre-existing unrelated changes below):
- `RetroCore.UI.Sdl2/start-at.bat`
- `RetroCore.Commands.BuiltIn/src/Modules/KeyboardCommandModule.cs`
- `RetroCore.Commands.BuiltIn/tests/KeyboardCommandModuleTests.cs`
- `RetroCore.Cli/README.md`
- (this handoff doc)

**Already committed:** `b11e00c85` (REFRESH validation — `I8253.cs` accessors + 4 `Refresh_*` tests).

**NOT mine — leave alone (pre-existing uncommitted working-tree changes):**
`Machines.PCAT/src/PcAtMachineBase.cs`, `Machines.PCAT/src/PcAt286Machine.cs`,
`Machines.PCAT/TODO.md`, and the untracked `Machines.PCAT/tests/PcAtVgaDiagnosticTests.cs`.
These were already dirty at the start of the session and were not touched here.

---

## Quick verification commands

```
# refresh validation (3 CI tests run without ROM; the 4th needs the Award ROM)
dotnet test src\Machines\IbmPc\RetroCore.Machines.PCAT\tests\RetroCore.Machines.PCAT.Tests.csproj -c Debug --filter "FullyQualifiedName~Refresh_"

# kb.keys + all keyboard commands
dotnet test src\Commands\RetroCore.Commands.BuiltIn\tests\RetroCore.Commands.BuiltIn.Tests.csproj -c Debug --filter "FullyQualifiedName~Keyboard"

# PORT-STATUS sync (run after any Machines.* change)
pwsh src\eng\scripts\sync-port-status.ps1
```

## Cross-references
- `[[project_pcat_at_boot]]` (memory) — full PCAT boot history incl. the REFRESH conclusion.
- `pcat-award286-bios-disasm.txt` — Ghidra disasm of the Award 286 BIOS. The listing is kept outside the repository: it holds every byte of the BIOS.
- `Machines.PCAT\HANDOFF-at-boot.md` — earlier AT-boot handoff (protected-mode / exception test).
