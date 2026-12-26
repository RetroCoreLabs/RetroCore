# Mac IIci BIOS POST Walkthrough — Reverse-Engineering Plan

**Status:** PLAN. Approved scope = boot-path-only, single canonical doc,
one composite landmark test.

**Goal:** produce a comprehensive walkthrough document
(`BIOS_POST_Walkthrough.md`, alongside this plan) that describes what
the Mac IIci ROM (checksum `0x368CADFE`) does from the reset vector
through to the point where boot either continues to Happy Mac or
diverts into the fault-recovery serial monitor. Along the way:

- Rename every reachable `FUN_*` / `DAT_*` in Ghidra to a meaningful
  symbol.
- Add plate / EOL comments at every meaningful PC.
- Identify every chip register read + write the BIOS does, and what
  value it expects.
- Surface every "landmark" PC (one per phase boundary) and bake the
  full set into a single composite NUnit test that asserts the boot
  reaches each landmark in order.

The plan covers ONLY the cold-boot path. Toolbox traps, system-folder
loading, Finder bring-up, and the Apple Hardware Reference Manual's
"System Software" services are out of scope for this effort.

---

## Deliverables

1. **`BIOS_POST_Walkthrough.md`** — the canonical doc. Sections per
   phase, mermaid diagrams for control flow, tables for chip register
   probes, landmark-PC table at the end.
2. **Ghidra database (`368CADFE - Mac IIci.ROM`)** — every function
   reachable on the boot path renamed; every interesting address
   commented. Persists across sessions because Ghidra writes to disk.
3. **`MacIIciBootLandmarkTest.cs`** — single test that walks boot
   for a generous instruction budget, asserts each landmark PC is
   reached in order, and reports which landmark first fails on
   regression. Auto-skips when the ROM isn't present.
4. **Memory update** — `project_maciici_scc_post_probe_hypothesis.md`
   gets a pointer to the doc once Phase 2 identifies the failing test.

---

## Phases (each = one session-ish chunk)

```mermaid
flowchart TD
    P0[Phase 0: Plan + scaffold] --> P1
    P1[Phase 1: Reset + early POST<br/>0x4000008C .. 0x40002E26] --> P2
    P2[Phase 2: POST_DispatchTests<br/>0x40802F18 + descriptor table<br/>★ identifies failing test ★] --> P3
    P3[Phase 3: POST_RouteResult<br/>0x400008E0 + jump tables] --> P4
    P4[Phase 4: POST_NormalBootEntry chain<br/>0x40041118 -> downstream init<br/>RBV, SCC, ADB, VIA, RTC, SCSI] --> P5
    P5[Phase 5: SCC fault-monitor block<br/>0x400429AC chain<br/>already mostly annotated]
    P5 --> P6[Phase 6: Composite landmark test<br/>+ doc index + cross-refs]
```

### Phase 0 — plan + scaffold *(this commit)*

- This plan doc.
- Empty `BIOS_POST_Walkthrough.md` skeleton with chapter headers and
  the landmark table empty stub.
- No Ghidra changes yet.
- **Exit criterion:** plan approved + skeleton committed.

### Phase 1 — reset + early POST  ✅ partially done already

**Region:** ROM+`0x0008C`..`0x02E26` (reset vector through the JMP into
POST_Main's dispatcher).

**Work:**

- Document the reset vector (already commented in Ghidra).
- Document cache control init at `0x40000092`.
- Document MMU TC load at `0x400000A8` (the `pmove.l (A0), TC`).
- Document the LEA+JMP convention (`LEA (6,PC), A6` + `JMP target`)
  used throughout for "call subroutine, return here".
- POST_Main entry stub (already annotated). Document VBR walk + setup.
- Cross-reference Apple's Mac IIci Developer Note for the documented
  POST sequence so the chapter has a clear authority anchor.

**Landmarks:** 4
- `0x4080008C` Reset vector
- `0x40802E00` POST_Main entry
- `0x40802E1C` VBR set
- `0x40802E26` JMP into POST_DispatchTests

### Phase 2 — POST_DispatchTests ★ **the critical phase** ★

**Region:** ROM+`0x02F18`..`0x03150` (the dispatcher) + the descriptor
table it walks.

**Work:**

- Disassemble the dispatcher's descriptor-walk loop (we partially have
  this in `RealRom_DisassembleHotLoop_AtRomOffset_2F50_to_3150`).
- Identify the descriptor table location and walk every entry.
- For each descriptor `(key, handler_offset)`:
  - Document its `key` (which value of `D2.b` selects it).
  - Document its `handler_offset` (the routine that runs).
  - Disassemble + name + comment the handler.
  - Record what chip register the handler reads + what it expects.
- **Find the descriptor whose handler is at `0x400429AC`** — that's
  the fault-monitor entry. The descriptor's `key` is the failing-test
  result code we've been hunting.
- Trace backwards through every test in the dispatch chain to find
  which test writes that key into D2.

**Exit criterion:** the failing chip-presence test is named, the
chip register it reads is identified, and the expected value is
documented. Next session can then fix the chip emulation.

**Landmarks:** ~10-15 (one per major descriptor handler entry).

### Phase 3 — POST_RouteResult  ✅ already done

**Region:** ROM+`0x008E0`..`0x00904`.

**Work:**

- Roll up existing Ghidra annotations (`POST_RouteResult`,
  `DIAG_ROUTING_MASK`) into the doc.
- Show the JMP-target math:
  - normal path: `0x400008FA + 0x4081E = 0x40041118`
  - diagnostic path: `0x400008F0 + 0x42BF4 = 0x40042AE4`
- Note that `DIAG_ROUTING_MASK = 0x3900` = phases producing D2.high
  in {5, 8, 9, 10} → diagnostic.

**Landmarks:** 2
- `0x408008E0` POST_RouteResult entry
- `0x40841118` POST_NormalBootEntry (the JMP target for D2=0)

### Phase 4 — POST_NormalBootEntry chain

**Region:** ROM+`0x41118` onwards into the downstream init chain.

**Work:**

- Disassemble `POST_NormalBootEntry` body + every subroutine it calls.
- Document the chip-init sequence: clears D7/D6, sets VBR, calls
  setup routines, then re-enters POST_DispatchTests for more phases.
- Walk into each Phase-N init (per the existing landmark list:
  Phase 7 SCC, 8 SCC TX, 9 VIA Timer, 10 ADB Init, 11 Config Store,
  12 Config Tables, 13 VIA/RBV Init, 14 SCC Ch B, 19 Exception
  Vectors).
- Each phase entry becomes a landmark.

**Landmarks:** ~15 (the existing Phase-N entries + any subroutine
boundaries worth tracking).

### Phase 5 — SCC fault-monitor block  ✅ already done

**Region:** ROM+`0x429AC`..`0x43002`.

**Work:**

- Roll up existing Ghidra annotations:
  - `SCC_MonitorBlock_Entry`
  - `SCC_LoadChipPointers_FromUSP`
  - `SCC_Init_FromRegisterPairTable`
  - `SCC_Poll_ChA_RR0_RxByte`
  - `VIA1_T2_DelayTickAndDecrement`
  - `SCC_SerialMonitor_StateMachine`
- Document the D7 state-machine bits (16=got byte, 17=SCC-init,
  19=got '*' prefix, 22=timeout-enable).
- Document the `*`-command interpreter at `0x400429C0` onward.

**Landmarks:** 6 (one per renamed function above).

### Phase 6 — composite landmark test + doc index

**Region:** none (test + doc).

**Work:**

- Write `MacIIciBootLandmarkTest.cs` (or extend the existing
  exploration test file) with one composite NUnit test
  `RealRom_Boot_VisitsAllLandmarks_InOrder`. The test:
  - Loads the real ROM (auto-skip if absent).
  - Walks boot for 200 M instructions.
  - For each landmark PC, records the FIRST instruction index at
    which the CPU's PC equals the landmark.
  - Asserts every landmark was reached.
  - Asserts the landmarks were reached in DECLARED ORDER (no skip-ahead,
    no out-of-order).
  - On failure, reports exactly which landmark was missed and what the
    last-seen landmark was.
- Write `BIOS_POST_Walkthrough.md` table of contents + landmark index.
- Update `README.md` with a link to the walkthrough.
- Update memory `project_maciici_scc_post_probe_hypothesis.md` with
  pointer to the doc.

---

## Doc structure (`BIOS_POST_Walkthrough.md`)

```
# Mac IIci BIOS POST — Walkthrough

## TL;DR — boot flow at a glance       (mermaid sequence)
## Conventions                          (LEA/JMP, register usage,
                                         mirror addressing)
## Phase 1: Reset + early POST          (Phase-1 chapter)
## Phase 2: POST_DispatchTests          (Phase-2 chapter — the big one)
   ### Dispatcher state machine
   ### Descriptor table
   ### Per-descriptor handlers
   ### Failing-test analysis            (the key insight)
## Phase 3: POST_RouteResult            (routing-decision chapter)
## Phase 4: Normal-boot chain           (Phase-4 chapter)
   ### POST_NormalBootEntry
   ### Phase 7: SCC Init
   ### Phase 8: SCC TX Test
   ### ... (one section per Phase-N landmark)
## Phase 5: SCC fault monitor           (existing-annotation rollup)
   ### Why we end up here
   ### State machine
   ### `*`-command interpreter
## Landmark table                       (master list of PCs)
## Memory map cheat sheet               (chip addresses for fast lookup)
## Cross-references                     (NetBSD, MAME, Adrian videos)
```

Each chapter format:

- **What:** one-paragraph plain-English summary.
- **Where:** ROM address range.
- **Mermaid:** flow chart of the routine's control flow.
- **Register conventions:** A0-A6 / D0-D7 usage at entry / exit.
- **Disassembly:** the actual code, formatted as a fenced block.
- **Chip access table:** every register the routine reads / writes
  + expected value (when known).
- **Side effects on chip state.**
- **Landmarks defined in this chapter.**

---

## Tooling

- **Ghidra MCP** for disassembly, renames, and persistent comments.
  The user's memory `feedback_ghidra_annotate_renames` mandates that
  every `FUN_*` / `DAT_*` we touch gets renamed and commented.
- **Emulator tests** for ground-truth — the boot trace tests
  already in the suite (e.g.
  `RealRom_PostRoute_To_Stall_DistinctPcPath`) give us live PC
  sequences when Ghidra's static analysis is ambiguous (computed JMPs,
  table dispatch).
- **NetBSD mac68k driver code** (`E:\Dev\Emulators\os\netbsd`) as
  ground truth for chip register conventions.
- **MAME `apple/maciici.cpp`** for the expected chip graph.

---

## Out of scope

- Toolbox / Trap dispatch internals (Line-A handlers beyond what POST
  itself needs).
- File-system / Disk Driver bring-up (these only run AFTER POST
  finishes successfully).
- System-software loading / boot-blocks.
- 32-bit / 24-bit mode switching beyond what BP1/BP2 already do.
- HFS / Mac filesystem.
- ResEdit / desktop / Finder.

These can become a separate "Mac IIci Boot Continuation Walkthrough"
doc later if you want.

---

## Risks + open questions

- **Computed JMPs through tables**: the dispatcher uses
  `JMP (offset, PC, Xn.L)` patterns that Ghidra can't statically
  resolve. The emulator-trace tests cover this gap, but each
  newly-discovered JMP target needs a manual `mcp__ghidra__disassemble`
  call.
- **Self-modifying-code in ROM**: unlikely but worth checking. If
  the BIOS uses RAM-resident copies of its own code (e.g. as part
  of the warm-boot path) Ghidra's static view will diverge from
  live behaviour.
- **Phase numbering inconsistency**: the existing landmark list
  uses "Phase 1..19" terminology from the POST_Sequence doc, but
  POST_RouteResult uses a 1-of-N bit index. The doc should pick
  one terminology and use it consistently — we'll go with the
  Phase-N convention because it matches the existing tests.
- **Doc length**: a comprehensive Phase 2 chapter could easily run
  ~2000 lines. If it gets unwieldy we may need to break Phase 2
  out into its own file even though the user's preference is "one
  doc".

---

## Estimated effort

- Phase 0: this commit (≈ 30 min, written).
- Phase 1: ≈ 1 hr (mostly already annotated).
- Phase 2: ≈ 2-3 hrs (the dispatcher + ~10-15 handlers).
- Phase 3: ≈ 30 min (rollup of existing annotations).
- Phase 4: ≈ 2 hrs (Phase 7..19 entries, each ~5-10 minutes).
- Phase 5: ≈ 30 min (rollup).
- Phase 6: ≈ 30 min (test + index).

**Total ≈ 7-8 hours of focused work, realistic over 3-5 sessions.**

Each phase produces a committable artifact (a chapter + Ghidra
diffs + maybe new landmarks). Sessions can stop and resume at
phase boundaries cleanly.

---

## Approval to proceed

This plan is in `BIOS_POST_Walkthrough_PLAN.md`. To start Phase 1,
ack the plan and a session (this one or a follow-on) will execute
phase-by-phase, committing at each phase boundary.

If you want to change scope (e.g. add a Phase 4.5 for the
Apple Hardware Reference Manual cross-reference, or drop Phase 5
because it's already done), edit this plan and re-approve.
