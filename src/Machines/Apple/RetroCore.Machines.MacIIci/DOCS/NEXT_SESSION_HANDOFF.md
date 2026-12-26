# Mac IIci — Next-Session Handoff

**Date written:** 2026-06-09
**HEAD at handoff:** `e67889ecc` (master)
**Package:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci`
**Goal (unchanged):** boot the real IIci ROM (`368CADFE`) past the SCC "Test-Manager"
serial monitor toward a Happy Mac / desktop — **no boot patches, no hacks**
(`feedback_no_rom_bypass_hacks`).

---

## 1. One-paragraph status

The IIci runs the real 512 KB ROM end-to-end with no trap interception and no patches.
Boot is now **deterministic** (after pinning the RTC — see §3) and ends in the same place
every time: the **SCC Test-Manager monitor poll loop at ROM `0x42AA4`** (live
`0x40842AA4`) at exactly **14,434,727 instructions**, with **D7 = `0x01020104`,
D6 = `0x00007FA0`**. This is a dead-end serial-debug monitor, not a crash. The boot took
the *normal* path through POST (ROM checksum passes, D6=0) — it is **not** forced into
the monitor by the VIA1 strap or a checksum failure. The remaining bug is a single
**chip-read-gated branch in the ROM window `[0x41202, 0x42E76]`** that routes *our* boot
into the Test-Manager while a real IIci diverges onto the OS path. Finding that one branch
+ the chip address it reads is the whole job that remains for this stall.

---

## 2. What is CLOSED (do not re-litigate these)

| Thread | Verdict | Evidence |
|---|---|---|
| VIA1 Port-A strap value | **`0xC7` is correct (PA0=1).** Do NOT change to `0xC6`/clear PA0. | MAME `via_in_a()` returns `0xc7` unconditionally — `E:\Dev\Emulators\mame\src\mame\apple\maciici.cpp:339`. Forcing PA0=0 makes boot *leave* the monitor → it is a **mask**, not a fix. |
| VIA1 register decode | **Matches MAME.** `0x50F01E00` = VIA1 reg 15 / Port A in both. | MAME `via_r` does `offset>>8 & 0x0f`; map `0x50000000-0x50001fff .mirror(0x00f00000)` at maciici.cpp:411. |
| ROM checksum | **Passes** (D6=0 at `0x411FC`). Not the gate. | Live trace + checkpoint test. |
| RBV pseudo-VIA reg 0x00/0x01 reads | **NOT the cause.** Forcing them to 0 left boot byte-identical. | This session; see `Chips.Apple/DOCS/RBV_MAME_Alignment_Handoff.md` §6. (Two RBV unit tests are red there as a *correctness* task, unrelated to boot.) |
| USP "bit 27" descriptor / signature thread | **Symptom, not cause.** USP bit 27 = 0 is the correct deterministic class-04 result; every `GETHARDWAREINFO` caller does `moveq #0,D2`. | ROM-decode team retraction; live-verified. |
| Other Mac-II-unique chips (ASC, SWIM, VIA1 6522) | **Clean vs MAME** — audited this session, no action. | Chip-audit agents. |

**Address convention (critical):** Ghidra ROM base = `0x40000000`; the CPU executes from the
`0x40800000` mirror. **Live PC = Ghidra address + 0x800000.** So Ghidra `0x42AA4` = live
`0x40842AA4`. I/O is at `0x50F00000`; MAME mirrors all I/O with `.mirror(0x00F00000)` so
`0x50000000 == 0x50F00000`.

---

## 3. What landed this session (committed)

| Commit | What |
|---|---|
| `dc732e20c` | retrocore-cli loads the real ROM from `%MyDocuments%\RetroCore\Machines\Macintosh` after `machine.create macIIci` + Reset (so `--machine macIIci` boots real ROM, not zeroed RAM). |
| `39e6ea56a` | `MacRTC.UseHostClock = false` in `MacIIciMachine` → **deterministic boot** (RTC no longer reads `DateTimeOffset.UtcNow`). This is what makes 14,434,727 reproducible. |
| `cef7ff99a` | Generic I/O mirror: new `MirrorDecoder : IMemoryDevice` + `SystemBus.AttachMirroredMemoryDevice(device, mirrorMask)` reproducing MAME's `.mirror()`. VIA1/SCC/ASC/SCSI/RBV/SWIM wrapped with `0x00F00000`. + 5 `MirrorDecoderTests`. |
| `e67889ecc` (this handoff's parent) | Corrected the `Via1PortAStrap` XML doc (MAME-cited); added `RealRom_DiagPOST_CheckpointTrace_ReportsExecutedTests` (locks the 0x42AA4 end state); committed the investigation docs; `.gitignore` for runtime `cfg/ nvram/ snap/`. |

---

## 4. The converged root cause + the plan

**Root cause (high confidence):** a chip read in `[0x41202, 0x42E76]` gates a branch that
sends our boot into the Test-Manager. The decision point is the `0x42E76` USP-bit-27 gate
(`btst #27,D2` where D2=USP at `0x42E7C`); bit 27 = 0 → SCC monitor. A real IIci must
diverge onto the OS path *before* `0x42E76` (so it never reaches that gate), via some
earlier conditional branch whose input is a chip register WE return differently than real HW.

**The plan — division of labor (agreed with the ROM-decode team):**

- **ROM-decode team (owns the MAME diff):** they have the MAME 0.244 debugscript oracle
  (`F:\Prog\Mame_0244`, see memory `reference_mame_maciici_oracle`) and the static ROM
  decode. They capture our `[0x41202, 0x42E76]` branch + chip-read list, run the same window
  in MAME, and **diff to find the one branch that goes OS-path in MAME but Test-Manager in
  ours, and the chip address it reads.** The decisive single question for their script:
  **does MAME ever reach `0x42E76`, and what is USP bit 27 at `0x42E7C`?** If MAME never
  reaches `0x42E76`, the diff over `[0x41202, 0x42E76]` is the entire remaining problem.
- **Emulator side (this seat — owns the chip fix):** the instant they name the divergent
  chip address, (a) read back what our bus returns there vs the value MAME expects, and
  (b) **fix the producing chip** (VIA1/RBV/SCC/ASC/SCSI/SWIM + SystemBus map are all ours).

Do **not** both trace the same 13.4M-instruction window — that just duplicates. They drive
the diff (they have MAME); we supply live values + own the chip repair.

---

## 5. How to reproduce / debug (exact recipe)

### Fast deterministic regression (no DAP, ~3 s)
```powershell
cd E:\Dev\Repos\Ronny\RetroCore
dotnet test src\Machines\Apple\RetroCore.Machines.MacIIci\tests\RetroCore.Machines.MacIIci.Tests.csproj `
  -c Release --filter "Name=RealRom_DiagPOST_CheckpointTrace_ReportsExecutedTests"
```
Prints which DiagPOST checkpoints ran and the terminal marker
(`ROM+0x42AA4 — Test-Manager SCC monitor loop, D7=0x01020104 D6=0x00007FA0`).
**This is the locked end state — any change that advances boot will change this output.**

### Live DAP session (to inspect the divergence window)
```powershell
cd E:\Dev\Repos\Ronny\RetroCore
dotnet run --project src\Apps\RetroCore.Cli -- --mcp --dap --machine macIIci
# DAP on 4711, MCP on 46000.
```
Then via `mcp__dap-debugger__*`:
```
debug_connect(port=4711)
# Break at the gate (live = Ghidra + 0x800000):
#   CLI: break.set 0x40842E76   (DAP setInstructionBreakpoints ACCUMULATES — prefer CLI break.clear/break.set)
debug_continue()
debug_variables(...)   # read D2 (=USP), check bit 27 at 0x42E7C
```

### DAP / tracer gotchas (learned the hard way — re-read before a session)
1. **Tracer ring binds only on the FIRST DAP attach to a freshly-launched host.** It breaks
   on `machine.reset` and on disconnect/reconnect. → relaunch the host fresh, connect once,
   trace from entry **without** reset.
2. **Unfiltered per-instruction tracing floods/kills the DAP socket** on long runs (14.4M).
   → use a `pcFilter`, or CLI break commands + short `debug_continue` hops. Never dump the
   whole ring over DAP for a full boot.
3. **`setInstructionBreakpoints` accumulates** instead of replacing — use CLI
   `break.clear` / `break.set` to manage the BP set.
4. I own the host process lifecycle — start/stop/kill retrocore-cli freely.

---

## 6. Key files & addresses

| Concern | Path / value |
|---|---|
| Machine class + chip wiring | `src\MacIIciMachine.cs` (RTC pin ~`:654`, I/O mirror application, ROM map ~`:596`) |
| Strap config (doc just corrected) | `src\MacIIciMachineConfig.cs` (`Via1PortAStrap = 0xC7`) |
| RTC determinism | `src\Chips\RetroCore.Chips.Apple\src\RTC\MacRTC.cs` (`UseHostClock`, `GetHostSecondsMacEpoch` ~:224) |
| RBV (correctness handoff, NOT boot) | `src\Chips\RetroCore.Chips.Apple\src\Video\RBV.cs` (`ReadPseudoVia` ~:591) |
| Generic mirror infra | `src\Core\RetroCore.SystemBus\src\MirrorDecoder.cs` + `SystemBus.AttachMirroredMemoryDevice` |
| Locked regression test | `tests\MacIIciBootExplorationTests.cs` → `RealRom_DiagPOST_CheckpointTrace_ReportsExecutedTests` |
| Checkpoint map (source of truth) | `DOCS\MacIIci_POST_Checkpoints.md` (root: `E:\Dev\Repos\Ronny\RetroCore\DOCS\MacIIci_POST_Checkpoints.md`) |
| VIA1 Port A/B reference | `E:\Dev\Repos\Ronny\RetroCore\DOCS\MacIIci_VIA1_PortAB.md` |
| ROM-decode briefing (for the ROM team) | `DOCS\ROM_Decode_Briefing.md` |
| MAME branch-trace notes | `DOCS\mame_iici_branch_trace.md` |
| MAME source (USE IT, don't ask) | `E:\Dev\Emulators\mame\src\mame\apple\maciici.cpp`, `rbv.cpp`, `pseudovia.cpp` |
| MAME runnable oracle | `F:\Prog\Mame_0244` (memory `reference_mame_maciici_oracle`) |
| Ghidra ROM (live in MCP) | `368CADFE - Mac IIci.ROM`, base `0x40000000` |

**Anchor addresses (Ghidra / live):**
`0x411B0`/`0x408411B0` monitor-sense btst PA0 · `0x411E0` I-cache enable · `0x411FC` ROM
checksum (passes) · `0x41202` divergence-window start · `0x42AA4`/`0x40842AA4` Test-Manager
poll loop (terminal) · `0x42E76`/`0x40842E76` USP-bit-27 gate (`btst #27,D2` at `0x42E7C`).

---

## 7. Concrete next step (start here next session)

1. **Wait for / prompt the ROM-decode team** for the MAME answer to:
   *"Does MAME reach `0x42E76`? What is USP bit 27 at `0x42E7C`? List every conditional
   branch in `[0x41202, 0x42E76]` and the chip address each reads, for MAME vs ours."*
2. When they name the divergent chip address, in a live DAP session read our value there at
   the same PC, compare to MAME's expected value, and **fix the producing chip** (root cause,
   no masking).
3. Re-run the checkpoint test — the terminal marker MUST move past `0x42AA4`. Document the
   **new** stall, add a forward-only landmark, update `TODO.md` + status fence in the SAME
   commit, run `pwsh src\eng\scripts\sync-port-status.ps1`.

**Hard rules for whoever picks this up:** no boot patches / no fake values / fix the producer
(`feedback_no_rom_bypass_hacks`); never change a passing test to mask a regression
(`feedback_never_change_unit_tests`); USE the MAME reference directly rather than guessing
what "a real Mac" does; commit with explicit pathspec; no Claude/AI attribution in commits.
