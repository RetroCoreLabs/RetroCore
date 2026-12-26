# Intel x86 CPU (`RetroCore.CPU.Intelx86`) — master remaining-work plan

**Last updated:** 2026-06-26
**Audience:** the next LLM/engineer.

This is the **single consolidated backlog and how-to** for this package. It folds
in the two prior standalone handoffs (386 conformance + cycle accuracy) and the
286/386/486 mode-handling fix plan — those docs have been removed; everything
actionable from them is here. The living status remains **`TODO.md`** (BUG C
section + headline numbers).

Durable reference docs that are NOT handoffs and are kept:
- `docs\protected-mode.md` — authoritative protected-mode architecture reference.
- `docs\80286-80386-mode-handling-analysis.md` — the dosbox-x-validated WHY behind
  the mode/privilege model (evidence; cite, don't re-derive).
- `docs\cycle-timing-good-enough.md` — the authoritative cycle-model decision.
- `docs\cycle-accurate-design.md` / `cycle-accurate-implementation.md` — the
  PARKED full BIU/prefetch-queue design (reference for true cycle-exactness only).
- `docs\instruction-set-audit-2026-05-18.md`, `docs\cycle-accuracy-286-report.md`.

The conformance and cycle workstreams are independent but share
`CpuState8086.cs` / `Cpu8086.cs`, so coordinate edits to those files (the
field-offset-collision class of bug — see §X-1).

---

## Current verified status (full corpora, 2026-06-26)

| Corpus | Pass | Fail | Rate |
| --- | --- | --- | --- |
| 80286 conformance | 1,475,609 | 2,391 | **99.84%** (locked — must not regress) |
| 80386 conformance | 1,657,015 | 101,685 | **94.21%** |
| 80286 cycle exact | — | — | 18.80% exact / mean \|Δ\| 5.29 |
| 80386 cycle exact | — | — | 2.36% exact / mean \|Δ\| 14.73 |

Unit gate: **832 NUnit tests green** (2026-09-06: 821 + 11 Phase 2 fault-escalation tests) (non-`[Explicit]`). Release build clean
(`TreatWarningsAsErrors`, no `<NoWarn>`/`#pragma`). IP/EIP are excluded from the
SST pass/fail gate (no prefetch-BIU model).

**Owner decisions in force (2026-06-26):** (1) conformance is the priority over
cycle accuracy; (2) the spec-undefined-EFLAGS bucket is ABANDONED (not
reference-alignable); (3) cycle accuracy targets the "good-enough average", BIU
parked.

---

## A. Conformance — 80386 (94.21% → higher)

The ~101.7k remaining 386 fails, by bucket:

### A-1. Spec-undefined EFLAGS — ABANDONED (the large majority, ~80k+)
BSF/BSR (`0F BC/BD`), two-operand IMUL AF (`0F AF`), the whole BT family
(`0F A3/AB/B3/BB`, `0F BA /4-7`), residual SHLD/SHRD AF (`0F A4/A5/AC/AD`).
The result register is correct; only spec-undefined flag bits diverge. Verified at
source that dosbox-x / MAME / MartyPC all leave these bits unchanged, so matching
the corpus here is silicon reverse-engineering, not reference alignment. Evidence:
`DIMULW`/`DIMULD` → `FillFlagsNoCFOF()` returns early for a freshly-loaded
single-instruction state (`lflags.type==t_UNKNOWN`), leaving SF/ZF/AF/PF =
INPUT and setting only CF/OF; BSF/BSR set only ZF; MAME identical. **Do not chase
unless the owner explicitly reverses the decision and budgets it as research**
(use `SSTEST_FAIL_SAMPLES` + pattern analysis; the IMUL high-word SF/ZF/PF model
already implemented is proof *some* "undefined" bits are derivable, but BSF/BSR
showed no clean closed form in 12 samples).

### A-2. Restart-state partial-commit — the largest PRINCIPLED bucket (HARD)
On a mid-instruction fault the captured restart register state is
instruction-specific (which index/SP/counter was already committed). Shows up as
`exc=#12`/`exc=#13` residuals on:
 - REP string ops faulting mid-loop (ECX/SI/DI must stop at the faulting
   iteration, not run to completion — e.g. `a32 rep insd`, the `676D`/`67666D`
   residuals).
 - Stack ops straddling the segment limit (POP r/m at ESP=0xFFFF, ENTER/LEAVE,
   PUSHAD/POPAD, far RET/IRET — the `66C9`/`67668F` residuals).
The corpus is inconsistent per-instruction (MOVSW commits SI not DI on a
dest-write fault; STOSW commits DI even though its write faulted; ENTER/LEAVE
fully roll back). Needs 286/386 microcode-level commit ordering the corpus alone
can't fully pin down. Same class as the 286 residual (§B). **Highest principled
ROI but the hardest** — scope deliberately before starting. dosbox-x is a valid
reference for the *defined* parts.

### A-3. Descriptor-cache base modeling (deferred, medium)
`6766C4/C5` (LES/LDS), `67660FB2/B4/B5` (LSS/LFS/LGS) etc. show `got=0` because
the test places the pointer at a linear address `seg<<4 + truncated-EA` can't
reach — the test set a non-`seg<<4` segment base via the descriptor cache. Needs
descriptor-cache base modeling.

Phase 1b (2026-09-06) landed the CPU half: 80386+ real mode now addresses through
the cached base / limit (`CpuState8086.RealModeBase` / `RealModeLimit`, §X.9).
The corpus rows did NOT move (still 38/40/40 fails) because the HARNESS half is
missing: `tests/Functional/Moo/MooReader.cs` skips the MOO "EA32 (386
descriptor info)" chunk (lines ~196 / ~249), so the test's hidden bases are
never seeded into the shadows. Parse that chunk, store the bases through the
shadow fields AND their `*ShadowSelector` tags, and these should pass.

### A-4. addr32 EA edges (small, scattered, clean)
 - `676687` XCHG with a SIB base = ESP (mod=01, SIB A4) — addr32 SIB+ESP-base EA
   computes wrong for one combo (~18/file). Clean bug.
 - Decode32 SIB edge (~26/file on `678D`/`67668D`) — wrong 32-bit EA for one
   base/index/scale combo.
 - NOTE: most other `67…` POP/INS/OUTS residuals are A-2 restart-state, NOT addr32
   width bugs (verified 2026-06-26 — don't be misled by the file names).

### A-5. Smaller leftovers
 - 16-bit SHLD/SHRD with undefined count > 16 (we zero the result; fragile, low
   value).
 - BT memory-form large bit index (register form done; memory form still fails on
   A-1 undefined flags → no value until A-1 is solved).
 - LEAVE/ENTER/IRET op32 residuals are mostly A-2 restart-state.

### A-6. Mode-state-machine residuals (from the now-complete 286/386/486 fix)
The 286/386/486 mode/privilege work (real ↔ 286 PM ↔ 386 PM ↔ V86, IOPL/NT/AC
FLAGS, descriptor validation, D/B + SS.B size, CR0.WP, `#AC`) is **DONE** and
regression-locked (`VirtualV86Tests` etc.). Remaining deferred items:
 - **Full user/supervisor page protection** (user-write-to-read-only page when
   `CR0.WP==0`) is deferred — only supervisor WP gating is confirmed
   (`ProtectedModeSegmenter.cs`).
 - **486 opcode wiring:** `Op486Placeholder`/`Op186Placeholder` stubs remain in
   `DispatchTable.cs` for the genuinely-optional 486/186 ops not yet needed; wire
   them when a 486 target appears (XADD/CMPXCHG/BSWAP/CPUID-extensions etc.).
 - **VME (virtual-interrupt) behaviour** is intentionally NOT implemented — the
   VIF/VIP/ID bits are stored and round-trip through PUSHFD/POPFD, but neither
   MAME nor dosbox-x model the VME *behaviour*, so there is nothing to port.

### Completed this session (don't redo) — see TODO.md for the full list
op32/addr32 completeness: segment PUSH/POP (06/07/0E/16/17/1E/1F + 0F A0/A1/A8/A9
FS/GS), CWDE/CDQ (98/99), IN/OUT EAX (E5/E7/ED/EF), INSD/OUTSD element width
(6D/6F), XCHG r/m32 (87) + XCHG EAX,r32 (91-97), POP r/m32 (8F), MOV r32,Sreg
(8C), and the addr32 moffs offset + FS/GS override for the A0-A3 MOV accumulator
family. +22,278 pass (92.95% → 94.21%), 286 untouched.

---

## B. Conformance — 80286 (99.84%, locked)
The ~2,391 remaining are almost entirely A-2 restart-state (string/stack straddle)
plus a handful of genuinely-undefined edges (IDIV-byte sign ~4, AAM-0 flags ~9,
two C6/C7 straddle cases). **Do not regress this number.** Any change gated on a
CpuLevel / operand-size / address-size latch only set on 80386+ is automatically
286-safe; verify with a full 286 run after risky edits.

---

## C. Cycle accuracy (PARKED — good-enough target, not cycle-exact)
Target the **good-enough average** (mean |Δ|, within-±N%); keep the
BIU/prefetch-queue model parked (`docs\cycle-accurate-*.md`). What already exists
(extend, don't rebuild): per-level base tables (`CycleTables.For`), EA tables,
the prefetch "floor" (`PrefetchBaseFor`/`PrefetchPerByteFor`), the central
opcode→slot map + level overlay + group sub-maps, the 386-corpus-derived `0F`
`SecondaryEuFor` table, `Timing.Add/AddMem/AddRaw`, and the `MooCycleAccuracy286`
/ `386` measurement fixtures. Priority levers when resumed:

1. **REP string per-iteration cost** — #1 |Δ| outlier both levels; slots exist
   (`RepMovs16Count` etc.), the `AddRaw(perIter × iters)` is not applied.
2. **ENTER per-nesting-level** (`C8`) — single worst opcode; slots exist.
3. Audit deferred in-handler deltas: shift-by-CL/imm per-bit, Jcc/LOOP/JCXZ
   taken-branch delta, far/near taken penalties.
4. Tune `PrefetchBaseFor`/`PrefetchPerByteFor` per level against the corpus.
5. Group sub-map refinements (Group 1 8-bit/sign-ext `80/82/83`; Group 3 `F7`).
6. **Real 386 base table** — `I80386` is currently `I80286`-seeded (→ 2.36%
   exact); the published 386 model is structured differently (not a positional
   slot array) = real work. Plus 32-bit-operand deltas and the `0x67` effect.
7. Data-dependent ops (MUL/IMUL/DIV/IDIV, BSF/BSR, variable shifts) — mean-tuned
   mid-estimate (current) vs operand-dependent term; document the choice.
8. INT/INTO exception-entry cycles (intentionally unmapped).

**Honest ceiling:** the MOO captures start each instruction with an EMPTY prefetch
queue, so a flat per-instruction "floor" is a believable AVERAGE, not the emergent
overlap a real BIU produces. High exact-% needs a real BIU/prefetch-queue +
bus-cycle state machine. Score by mean |Δ| / within-±N%, not exact-%.

---

## X. Gotchas that cost real time (read before editing)
1. **Field-offset collisions in `CpuState8086`** (`[StructLayout(Explicit)]`). A
   prior cycle-timing field silently overlapped a latch gate (0x8E/0x8F) and
   regressed `8E mov cs`. Confirm an offset is unused before adding a
   `[FieldOffset(...)]`. The 16-bit regs intentionally alias the low half of their
   32-bit twins at the SAME offset (SP@0x1C aliases ESP@0x1C) — load-bearing
   (POPAD ESP-high-word quirk, ENTER/LEAVE). Mode gates live in the shadow-
   descriptor gaps and are set in BOTH the ctor AND `Reset()` from `CpuLevel`.
2. **LOCK-#UD is 386+, not 286** (gating at 286 regresses it ~29k).
3. **Stack arithmetic width.** Real-mode stack is 16-bit: ENTER/LEAVE/PUSHAD/POPAD
   do frame arithmetic on SP and let ESP/EBP's upper half ride along via the
   alias. The 32-bit "big" stack path (`StackBig`, SS.B-bit) is implemented for
   the PUSH/POP primitives.
4. **The 16-bit register dump is misaligned for the 386 corpus** — always read the
   32-bit `EAX/ECX/EBP/ESP/ESI/EDI/EFL` fields in firstFail/SAMPLE lines (the
   pass/fail comparison itself uses the correct 32-bit indices; only the 16-bit
   printout is wrong). `keep=` is the compared-flags mask
   (`ModeledFlagsMask 0x0FD7` AND the per-test defined mask).
5. **Direct `MemoryAccess.*` reads bypass `GuardEa32`** — any new instruction that
   reads memory directly (not via the Operand helpers) must replicate the guard
   (the addr32 segment-limit `#GP`/`#SS`).
6. **Always check whether a firstFail is a REGISTER/ESP-delta diff or an EFLAGS
   diff** — many "result" failures near the top were op-size width bugs, not flag
   bugs; an EFLAGS-only diff on an A-1 opcode is the abandoned bucket.
7. **Test ONLY the families you change** via `SSTEST_OPCODE_FILTER`; run the full
   unit suite / full corpus only at checkpoints (user rule, non-negotiable).
8. **32-bit EIP (2026-09-06).** Code fetch uses the full `EIP`; every advance and
   relative branch wraps with `EipMask16 | EipMaskHigh` (`EipMaskHigh` @0x138 is
   0 for a 16-bit CS, 0xFFFF0000 for a 32-bit CS; stored as the HIGH half so a
   hand-built `CpuState8086` in a test defaults to 16-bit). `InstructionStartIp`
   moved to 0x134 as the low-half alias of `InstructionStartEip` (0xFE is free).
   Relative branches mask by OperandSize (SDM: op16 clears the upper EIP half),
   the fetch advance masks by the CS D bit. A code-fetch fault in protected mode
   now THROWS `Cpu8086FaultException` (the prefix loop sits inside the same try
   as the dispatch) — inline delivery used to keep decoding at the handler's EIP.
9. **Real mode goes through the cached base on 386+ (Phase 1b, 2026-09-06).**
   `MemoryAccess.RealLinear` and `RealModeSegmenter.Translate` (when the CPU is
   386+) compute `RealModeBase(selector) + offset`; pre-386 stays `selector<<4`.
   The shadow is trusted ONLY when its selector tag (`CsShadowSelector` ... @
   0x13C..0x147) equals the selector being addressed — a `State.CS = x` poke
   (corpus harnesses, ~134 test sites, the debugger register setters) leaves the
   tag stale and falls back to `selector<<4` / limit 0xFFFF. So: if a test in
   real mode wants a non-`seg<<4` base honoured it MUST load the segment through
   `SegmentLoader` (or set the tag too). `OnCr0Changed` never touches shadows
   (silicon / dosbox-x `CPU_SET_CRX` / MAME). A 386+ real-mode segment load keeps
   the cached LIMIT (unreal mode; dosbox-x `CPU_SetSegGeneral`, MAME
   `i386_load_segment_descriptor`) — `Reset()` therefore sets the six limits to
   0xFFFF explicitly before priming. V86 and pre-386 still force 0xFFFF. An
   addr32 operand above 0xFFFF that passes `GuardEa32` (cached limit) now uses
   the `*32` accessors in `Operand.cs` instead of truncating to 16 bits — this
   also fixes 32-bit protected-mode operands above 64 KB.

10. **Faults the IDT cannot deliver (2026-09-06, Phase 2 of the pcat386 plan).**
   The IDT walk no longer "logs and returns" on a gate past IDTR.Limit / wrong
   type (→ #GP) or not present (→ #NP), error code `(vector << 3) | 2` (| 1 for
   NMI/IRQ, the EXT bit). The old "PE=1 and IdtrLimit==0: log only" fallback in
   `RaiseFault` is GONE — a hand-built protected-mode test fixture that faults
   with no usable IDT now ends in CPU shutdown (`CpuState8086.Shutdown` @0x133),
   not a silently re-executed instruction. Escalation follows SDM Vol 3A §6.15
   Table 6-5 through the per-instruction latch `DeliveringFaultClass` @0x132
   (cleared at the top of every ExecuteOne): contributory-while-contributory or
   (contributory|page)-while-page → #DF; anything while #DF → shutdown →
   `Cpu8086.OnShutdown` (the PC/AT board pulses CPU reset). The Phase C-8
   `FaultDepth` handler-nesting rule (fault at depth 1 → #DF, at depth 2 →
   shutdown) is KEPT alongside — three older tests pin it. Real mode on 286+:
   a vector whose IVT entry is past IDTR.Limit is #GP (SDM Vol 2A "INT n"
   real-address-mode exceptions; neither dosbox-x nor MAME check this, measured
   cpu.cpp:1285-1298 / i286.cpp:905-917); the IVT is read through IdtrBase.
   Gotcha: a #GP/#NP for a bad gate during INT n / INT 3 / INTO rewinds EIP to
   the INT (`RewindForGateFault`, software-INT only) — a fault raised inside a
   task switch must NOT rewind (it belongs to the new task; `IretNt_ReturnsTo
   LinkedTask_ClearsNtAndBusy` caught that).
---

## How to run / measure
```powershell
$proj="E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Intelx86\tests\RetroCore.CPU.Intelx86.Tests.csproj"
dotnet build $proj -c Debug -v minimal

# Focused conformance iteration (regex on the file stem = prefixes + opcode):
#   stems: 66=op32, 67=addr32, 6766=both; then the opcode; then .N for a Group /reg sub-op.
$env:SSTEST_OPCODE_FILTER="^6606$|^660E$"; $env:SSTEST_FIRST_FAIL_DETAIL="1"
dotnet test $proj -c Debug --filter "FullyQualifiedName~SingleStepTests80386Harness" --no-build --logger "console;verbosity=detailed"

# Full headline (checkpoint only): SingleStepTests80386Harness / 80286Harness.
# Cycle accuracy ([Explicit]): MooCycleAccuracy286 / MooCycleAccuracy386,
#   knobs SSTEST_REPORT_FILE (markdown per-opcode report, worst-|Δ| first),
#   SSTEST_OPCODE_FILTER, SSTEST_MAX_CASES.
# Unit gate (must stay green): dotnet test $proj -c Debug --no-build
```
Harness env vars: `SSTEST_OPCODE_FILTER` (regex on stem), `SSTEST_FIRST_FAIL_DETAIL=1`
(decoded first fail: name/bytes/exp/got/init+final regs), `SSTEST_FAIL_SAMPLES=N`
(dump first N fails for pattern analysis). Corpora are kept outside the repository and downloaded on
demand into `TestData\Moo80286` and `TestData\Moo80386` in the RetroCore data folder (`*.MOO[.gz]`) — the corpora ARE the
oracle; iterate against them.

Reference data (clean-room — cite as DATA, never copy code): dosbox-x
`E:\Dev\Emulators\x86\dosbox-x\src\cpu\` (mode/privilege), MAME
`E:\Dev\Emulators\mame\src\devices\cpu\{i86,i286,i386}` (timing + behaviour),
MartyPC (cycle-exact 8088 BIU design), Intel SDM + datasheets in `E:\Dev\RetroDocs`.

## Standards / do-not-regress
NO LINQ, NO `foreach`, named delegates only, KEEP comments, `csharp-xml-comments`
for docs (no `<list>/<item>/<description>`). Timing stays out of the per-handler
hot path. Build clean (no `<NoWarn>`/`#pragma`). The 832 unit tests (821 + 11 Phase 2) and the 286
99.84% must NOT regress; the 386 architectural pass rate must not regress (cycle
slots are additive). Commit to master, no branches, never mention AI in commits.
`PORT-STATUS.md` sync does NOT apply (this is a CPU package, not `Machines.*`).
