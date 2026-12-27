# ND-5000 Microcode CPU — Phased Plan (refreshed 2026-07-21)

Status baseline: **101/101 NUnit tests green** against the real B30 image. Boot, macro
dispatch, instruction families, MUL, integer DIV, traps, the ACCP component, and the MMS
translation-walk unit are all in. This plan lists only what is **not yet done**, grouped by
phase with concrete steps. Evidence grades: **[V]** verified, **[M]** manual, **[D]** derived,
**[OPEN]** unknown.

Legend for effort: S = small (hours), M = medium (a day), L = large (multi-day).

---

## DONE (baseline — do not redo)

- Cold boot CS 0 → IDLE; startup stages documented (`BOOT-STARTUP.md`).
- Macro dispatch map (1075 opcodes) from chapter-12 anchors + nd500x JSON.
- Instruction families: loads/stores, MOVE, ADD/SUB(+2-op), MUL (AAP IMUL), AND/OR/XOR,
  NEG/INV/CLR, INCR/DECR/STZ, TEST/COMP, IF-branches, GO widths.
- **Integer divide** (Q,Q*DIV): non-restoring, shift-then-subtract recurrence, split
  condition AQSLZ, M31 latch — validated 11 signed/unsigned cases.
- Traps: bypass trio, THM escalation, trap-shaped mailbox stop.
- ACCP component: request/reply protocol, SOMB/EOMB framing, doorbell.
- MMS walk **unit** (`MmsUnit`): capability→PST→PTE, AZI/ASI/ADI, 12 tests — **built but not
  yet wired into the tick**.
- Architecture map (`MICROCODE-ARCHITECTURE.md`), measured implementation-status matrix.

---

## Phase A — Wire the MMS into the tick  (unblocks real virtual addressing)

Goal: make virtual `READ`(15)/`WRITE`(7) actually translate, using the existing `MmsUnit`.

- **A1** [M/OPEN, M] Pin the root-pointer semantics: what `MM,PSTP` (=2) and `MM,PUWP` (=3)
  actually address (PSN index vs page-frame vs byte base). Needs a real virtual-translation
  event or the hardware doc; until then keep `MmsUnit` default-off.
- **A2** [S] Map `MM,PSTP`/`MM,PUWP` latch writes → `MmsUnit.PstBase`/`PcbBase`; set
  `Enabled` when a PST root is configured.
- **A3** [M] Route `CpuND5000UC` memory phase: virtual `READ`/`WRITE` → `MmsUnit.Translate`;
  on fault call `RaiseTrap(PGF 0o46 / PV 0o44)`. Leave `POF`/`PHYS`/`DOM` as today.
- **A4** [S] Correct `RD,POF`/`WR,POF` to "physical **with MMS**" (doc already corrected) —
  decide the emulation once translation exists (RIOM + 5MPM seam depends on it).
- **A5** [S] Test: boot stays green with MMS off; a hand-built PST makes a virtual load land
  at the translated physical.

## Phase B — Tier-2 correctness (silent-wrong features that decode fine)

Goal: replace identity/no-op fakes with real semantics. These do **not** throw, so they are
the dangerous ones.

- **B1** [M] MMS DMM/IMM: use `MmsUnit` for the data/instruction banks (depends on Phase A).
- **B2** [M] AAP floating point: the `AAP_CTRL` values beyond IMUL (17 used). Requires the FP
  format + the AAP op table.
- **B3** [S] IDU stack limits (HL/LL/LIMC): implement the limit check + trap.
- **B4** [S] Caches (OC/AC/IC/DCADAT/MIB/CC/CLDCA/CLICA) and TSB (WTSB/CTSB): model state or
  document as intentionally-ignored with a citation (they are no-op sinks today).
- **B5** [S] Trace module (STRACE/ITRACE/…): same — model or document as ignored.

## Phase C — Tier-3 completeness (features that currently throw)

Goal: close the 357 words (2.2%) that hit a `throw`. Ranked by word count.

**UPDATE 2026-07-21 — the octobus mailbox copy family is DONE.** All eight physical-window copy
handlers (DMEMRD/WR 0o10/11, RESIRD/WR 0o13/14, PHYSRD/WR 0o30/31, IMEMRD/WR 0o34/35) now tick
clean AND move real memory, validated byte-exact (RESIWR block copy; IMEMWR→IMEMRD round-trip).
Two fixes landed: (1) one-word-delayed DPA latch (`_dpaForEa`) so the block-copy source/dest
pointers stop collapsing; (2) real instruction-memory access — `A,IMM,MEM` read + `IRL` latch,
`A,SPEC,IRL`, and the `D,SPEC,MIB` write-commit (not `D,IMM,MEM`, which is only an arming strobe).
Tests: `MailboxCopyTests`, 101→115 green. Param geometry pinned [V]: msg+14=addrA→SC3,
msg+18=addrB→SC7, msg+22=count-in-BYTES→SC4. See memory `nd5000-mailbox-copy-engine.md`.

- **C1** [M] `ST,SAVF` (STATUS 6, 60 words) — save status from a floating operation
  (pairs with B2).
- **C2** [OPEN, confirmed unfindable] `TESTOBJ 38` — this is `TESTOBJ=46` **octal** (=38 decimal)
  at MSG_CONMC_0 (015720), a genuinely undocumented condition in the AAP/BCD floating-status
  region (documented neighbors 0o45=MFS.. 0o44=MBO). NOT a decode bug. Blocks CONMC (0o24).
  Do not guess — needs a manual page or a real AAP trace.
- **C3** [DONE 2026-07-21] `LADDR` (MEMORY 1) — "load address": resolve+return a general
  operand's effective address WITHOUT reading its data (the OCR "LADDER" = "load address",
  ND-05.020.01:6472 [V]). Data-phase no-op; the EA is produced by the existing ADACT/EA_SAVE
  machinery. Test `AdactMemoryTests.Laddr_ResolvesAndSavesAddress_WithoutReadingData`. ALT-prefix
  →IOS not modelled (ALT-prefix/ORCON ALTEN still unimplemented). Commit a25de1bc7.

### The end-to-end prize (new major milestone) — load-and-run over octobus

Now that the copy family can LOAD a macro program (RESIWR/IMEMWR write real memory), the crown
demo is: load a tiny program, then `MSG_START` (0o23) it and watch it execute. Blocker: `MSG_START`
→ `NEWCNTXT` (014660) → `EXECUTE` (014636) needs a real PROCESS CONTEXT — `NEWCNTXT` reads SRF11 as
the context/domain base and pulls PCB/domain/PC. Today START throws "opcode 0 at P=0" only because
no context is configured. This is Phase A/B territory (PCB geometry, domain regs, context-load
semantics) + macro-exec of loaded code. Project-sized; plan separately.
- **C4** [S] `A,PXBM` (27 words) — post-index bit mask.
- **C5** [S] `G,OPSTRD` (23 words) — second operand specifier for string instructions.
- **C6** [S] `ST,ACCA`/`ST,ACCF`/`ST,ACCM` (status accumulate), `RD,DOM`/`RD,PX` (memory
  modes), `G,DIR1`/`G,DIR2` (immediate operands), remaining SPEC/MIC/IDU register selects.

## Phase D — Two-byte opcode pages

- **D1** [M] The `0xFF`-prefixed second-byte pages (0xFC/0xFE families). Extend the dispatch
  reconstruction and add family tests, same method as the single-byte space.

## Phase E — ND-100 seam (RIOM / mailbox / octobus transport)

- **E1** [S] RIOM: raise **IOS** (trap 34) for a REGISTER/CONSTANT buffer operand (both
  emulators). Currently documented `[OPEN]`, executors don't raise it.
- **E2** [M/OPEN] Resolve `_private`/ADRZERO: where a physical ND-100 word address lands.
  NDIX witness says SINTRAN **publishes** `private` at FE_INIT (`(phys+private)/2`); confirm
  our path publishes it (it is policy, not a constant).
- **E3** [L] Octobus transport integration (P4b): subscribe `OnFrameReceived` / call
  `SendDoorbell` from the OctobusFabric; the ACCP component is transport-agnostic already.

## Phase F — Math packages (never executed; ~1/3 of live microcode)

Large and low-priority unless a workload needs them.

- **F1** [L] Decimal/BCD package (020400-023777).
- **F2** [L] Transcendentals (026000-027377: SIN/COS/ATAN/ALOG…).
- **F3** [L] AP vector/FFT package (027650-032240).

## Phase G — Validation hardening

- **G1** [S] Divide remainder path: assert `SC1` post-loop remainder (currently only quotient
  is asserted).
- **G2** [S] Signed/edge divide via a wider operand encoding (negative and >255 divisors —
  the current single-byte test harness can't express them).
- **G3** [M] Cross-check selected instructions against the nd500x C emulator where both run.
- **G4** [S] Keep the decode→re-encode bit-exact invariant green as fields are added.

---

## Recommended order

1. **Phase A** (MMS wiring) — highest architectural leverage, but gated on **A1** [OPEN].
   If A1 stays blocked, start with **Phase C** (throwing features, self-contained).
2. **Phase C** then **B** — completeness before correctness-of-fakes, since throwing features
   are visible and testable.
3. **Phase E** (ND-100 seam) — needed for any real SINTRAN/ND-100 co-execution.
4. **Phase D** (two-byte opcodes) — mechanical, do when a workload hits them.
5. **Phase F** (math) — only on demand.
6. **Phase G** runs continuously alongside all of the above.

**Blocked-on-evidence items** (do not guess): A1 (`MM,PSTP`/`PUWP` semantics), C2 (`TESTOBJ 38`
definition), E2 (`_private` publication). Each needs a manual page or a real trace.
