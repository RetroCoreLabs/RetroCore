# Intel 8086 NuGet Port — Phased Execution Plan (revised 2026-05-17)

> **Forward pointer (2026-05-18, Phase 8 complete):** the target
> package was renamed to `src/CPU/RetroCore.CPU.Intelx86/`.
> All "CPU.Intel8086" references below mean the renamed
> `CPU.Intelx86` package; silicon-specific TYPE names (`Cpu8086`,
> `Intel8086Registers`, `RealModeSegmenter`, ...) are deliberately
> retained per the family-package pattern.

**Authoritative plan for porting the Intel 8086 into `src/CPU/RetroCore.CPU.Intelx86/` (originally scaffolded as `CPU.Intel8086`) aligned with the NuGet CPU pattern used by every other CPU in the ecosystem.**

> **What this is:** a multi-phase port that migrates 8086 semantics from `Emulated.HW/Intel/CPU/IX86/` (validated against SingleStepTests/8088) into the canonical NuGet CPU shape (`CpuBase` / `RegistersBase` / `ISystemBus` / `IAddressTranslator`, mutable packed `CpuState` struct, dual register surface, branch-free flags, shared decode/disassemble).
>
> **What this is NOT:** a textual copy-and-rename. The legacy's `CpuContext` + legacy `CpuBase` + legacy `InstructionsetBase` are explicitly banned by `nuget_cpu_construction_pattern.md`. We use legacy as a **semantic reference** for what each opcode does. The shape is the new NuGet shape.

## Why this revised plan

Six previous agent sessions stalled because the original plan claimed the port was "mechanical text transforms". Empirically: the legacy depends on a deep, intertwined `Emulated.HW.Common.CPU.*` infrastructure (CpuContext / legacy CpuBase / legacy InstructionsetBase / FetchedInstruction class / CodeAnalyzerAttribute / IOPorts / CpuDebugger / etc.) that the new NuGet ecosystem deliberately deleted. Fork-and-rename (carry the legacy island forward) was offered as an alternative but **rejected** — the user has explicitly directed:

> "migrate it to the new fucking architecture to align with all other cpus how they are build."

So: the 8086 looks like the other NuGet CPUs. Same shapes, same patterns, same conventions. Legacy is the semantic source of truth (what does opcode 0x40 do?); the structural shape is freshly written to the NuGet pattern.

## What "the NuGet CPU pattern" means concretely

Read each of these to understand what shape we're targeting. Every section of every phase aligns with these references:

- **`src/CPU/RetroCore.CPU.Intel8080/`** — closest sibling (same vendor, ancestor ISA). Reference for: `CpuStateXxxx` packed mutable struct, `XxxxRegisters` dual surface, instruction-handler shape, dispatch table.
- **`src/CPU/RetroCore.CPU.SPARC/`** — most recent post-Option-E retrofit. Reference for: `MemoryAccess.cs` three-tier dispatch, alt-space side-channel pattern, `IAddressTranslator` plug-in.
- **`src/CPU/RetroCore.CPU.MC68K/`** — most complex CPU on master. Reference for: `[Opcode]`-attribute-driven dispatch table generation, three-layer effective address decoder (decode / execute / disassemble share decode), branch-free flag computation.
- **`src/CPU/RetroCore.CPU.RiscV/`** — most recent CPU port. Reference for: shared decoder pattern (`RiscVInstructionset`: one Mask/Match decode table, built from `[Opcode]` attributes, consumed by execute, disassembler and debugger).
- **`src/Core/RetroCore.CPU.Base/`** — the new CpuBase contract. Read its README, every public surface.

The 8086 must inherit `: CpuBase` (new), have `Intel8086Registers : RegistersBase` (new), wire `IAddressTranslator` Option E from day 1, and look like a sibling of these CPUs to anyone reading the directory.

## Hard constraints (carry into every phase)

1. **The legacy is a semantic reference, not a textual source.** When you need to know "what does ADC do to flags after this edge case?", read the legacy. When you write the handler, write it in the new NuGet shape.
2. **DO NOT REMOVE COMMENTS where you DO lift verbatim.** When porting a flag-table or an opcode-cycle-count table directly, keep the legacy's XML doc + inline comments verbatim. When writing fresh code (handler bodies, decode logic), comment in the same style the other NuGet CPUs use.
3. **DO NOT modify legacy test assertions** when porting tests forward.
4. **No LINQ / `foreach` in hot paths / `dynamic` / closures on hot paths.** Per `retrocore-csharp` skill.
5. **No Claude / AI attribution in commit messages.**
6. **PowerShell on Windows for builds.**
7. **Build clean before each commit.** Tests pass.
8. **NO `git pull --rebase`. NO `git push --force`.** 10 LLMs in parallel. Plain `git push`. If rejected: `git pull --no-rebase` then re-push. Merge conflicts: STOP and report.
9. **Push at each phase milestone.**
10. **Stay in lane** — only `Nuget/RetroCore.CPU.Intel8086/`.

## SingleStepTests as the validation gate

The legacy 8086 was validated against the official SingleStepTests/8088 suite (324 opcode JSON files × 10000 tests = 3.24M test cases). The data lives at `E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\I8088\SingleStepTests\*.json`. The harness was scaffolded at `Nuget/RetroCore.CPU.Intel8086/tests/Functional/SingleStepTests8088Harness.cs` (currently `[Explicit]`).

**Phase 6's pass-rate target:** match or exceed the legacy's pass-rate against the same suite. If legacy achieves N% on a given opcode JSON, the new port must hit at least N% on that file. Per-opcode regressions are tracked and reported per-phase. **Reach the same correctness; new shape is irrelevant to behavioural verification.**

## The phases — sized for single-agent-session completion each

Each phase is scoped to land cleanly in **one agent session**. Multi-phase agents have stalled six times. Single-phase agents will not.

### Phase 1 — Foundation alignment (verify scaffold + add packed CpuState + ModR/M decoder)

**Goal:** the 8086 package has the same foundational shape as 8080 / SPARC / MC68K.

**Deliverables:**
1. **`CpuState8086` mutable struct, packed for cache locality.** Public fields. Includes:
   - 16-bit GPRs: AX/BX/CX/DX/SP/BP/SI/DI
   - Segment registers: CS/DS/ES/SS
   - IP (16-bit; not EIP)
   - FLAGS (16-bit; bits per real-mode 8086)
   - Branch-free flag fields (Musashi-style): `XFlag`, `NFlag`, `NotZFlag`, `VFlag`, `CFlag`, `AFlag`, `PFlag` (8086 also tracks AF + PF)
   - `Cycles`, `TotalInstructionsExecuted`, `stopMode`, `HaltedFlag`, `InterruptEnable`, `TrapFlag`, `InterruptInhibit` (one-instruction post-MOV-SS lockout)
   - Bus reference: `ISystemBus Bus`
   - Translator + PhysicalBus (Option E plug-in surface — already in scaffold)
   - **No** legacy `CurrentInstruction` field — the decode payload lives in the call frame, not the CpuState (per RV32I shared-decoder pattern).

2. **`Intel8086Registers : RegistersBase` dual surface.** Mirrors scaffold; add any architectural register the scaffold is missing. `[Register]`-decorated property wrappers for AX/AH/AL/BX/BH/BL/CX/CH/CL/DX/DH/DL/SP/BP/SI/DI/CS/DS/ES/SS/IP/FLAGS. Hot path goes through the struct field; debugger UI reflects over the properties.

3. **ModR/M decoder** at `src/Decode/ModRm.cs`:
   - `readonly struct DecodedModRm { byte Mod, Reg, Rm; ushort Displacement; SegmentOverride DefaultSegment; bool HasDisplacement; }`
   - Static `DecodedModRm Decode(ref CpuState8086 cpu)` — fetches the ModR/M byte from the bus, computes effective address, advances IP. Pure function modulo the bus read + IP increment.
   - 8 effective-address modes per 8086 spec
   - `[BP]` defaults to SS segment (not DS)
   - Pre-386 — no SIB byte
   - `[MethodImpl(AggressiveInlining)]`

4. **Operand resolution helpers** at `src/Decode/Operand.cs`:
   - `static byte ReadRm8(ref CpuState8086 cpu, in DecodedModRm m)` / `ReadRm16` / `WriteRm8` / `WriteRm16`
   - `static byte ReadReg8(in CpuState8086 cpu, int reg)` / `ReadReg16` / `WriteReg8` / `WriteReg16` (via `Unsafe.Add` for indexed access if the GPRs are contiguous in the struct)
   - These are the ONLY ways instruction handlers touch operands. No GetOperand8(OperandType.Opr1) abstraction — handlers fetch directly per their encoding.

5. **`FlagCompute` branch-free flag helpers** — already in scaffold. Verify it matches the 8086 model (carry into bit 0, sign into bit 7/15, overflow into bit 11, AF for BCD via bit 4, parity table). Extend with `SetFlagsAdd8/16`, `SetFlagsSub8/16`, `SetFlagsLogical8/16`, `SetFlagsShift8/16`, `SetFlagsRotate8/16` — all branch-free.

6. **`MemoryAccess`** — already in scaffold. Verify three-tier dispatch (Translator → PhysicalBus → flat-bus). Verify `FetchByte` / `FetchWord` (instruction fetch via CS:IP) and `ReadByte` / `WriteByte` / `ReadWord` / `WriteWord` (data via segment-override-aware addressing).

7. **`IOAccess`** — already in scaffold. Verify `ReadIO` / `WriteIO` / `ReadIO16` / `WriteIO16` go through `ISystemBus`.

8. **`RealModeSegmenter : IAddressTranslator`** — already in scaffold. Keep as the default Translator.

**Tests for Phase 1:**
- `Tests/Decode/ModRmTests.cs` — 8 EA modes × small inputs. Pure decoder tests, no CPU execution.
- `Tests/Decode/OperandTests.cs` — register access (each of 8 GPRs as byte/word), memory access via each EA mode.
- `Tests/FlagComputeTests.cs` — branch-free helpers vs reference values for arithmetic / logical / shift / rotate edge cases.

**Build state at end of Phase 1:** package compiles clean. Decode + flag-helper unit tests pass. No instruction handlers yet (the scaffold's `OpInvalid` defaults stay).

**Commit:** "CPU.Intel8086: Phase 1 — foundation alignment (CpuState packed, ModR/M decoder, operand helpers, branch-free flags)"

---

### Phase 2 — Dispatch table + first instruction family (MOV)

**Goal:** establish the dispatch table shape and validate it works by porting ONE family of opcodes end-to-end.

**Deliverables:**
1. **Dispatch table** at `src/Dispatch/DispatchTable.cs`:
   - `internal delegate void OpHandler(ref CpuState8086 cpu)` (named, not `Action`)
   - `internal static readonly OpHandler[] Primary = new OpHandler[256]`
   - `internal static readonly OpHandler[][] Groups = new OpHandler[5][]` (8086 groups 0x80/0x81/0x82/0x83 sub-dispatch by ModR/M `reg` field — 5 group tables in legacy)
   - Static ctor or `Initialize()` populates entries. All entries default to `OpInvalid` (raises undefined-opcode exception).

2. **`Cpu8086.ExecuteOne()`** body — already in scaffold, validate:
   - Handle prefix loop (segment override, REP / REPE / REPNE, LOCK, REPNZ, REPZ) — bump IP, track override in CpuState until handler consumes it
   - Fetch opcode byte at CS:IP
   - Dispatch to `DispatchTable.Primary[opcode](ref cpu)`
   - Handler does its own ModR/M decode if needed, fetches its own immediates, advances IP
   - Handle TF (single-step trap), pending IRQ check, halt check at end

3. **MOV family** at `src/Instructions/InstructionsMov.cs` — implement all MOV variants:
   - 0x88-0x8B: MOV r/m, r / MOV r, r/m (byte + word)
   - 0x8C: MOV r/m16, sreg
   - 0x8E: MOV sreg, r/m16
   - 0xA0-0xA3: MOV AL/AX, moffs / MOV moffs, AL/AX
   - 0xB0-0xBF: MOV reg, imm (16 immediate-load handlers)
   - 0xC6/0xC7: MOV r/m, imm
   - All handlers `internal static void` taking `ref CpuState8086`
   - `[MethodImpl(AggressiveInlining)]` on every one
   - Register in `DispatchTable` static ctor
   - Comments on each: cite legacy file:line, briefly describe the variant

4. **Per-instruction tests** at `tests/Instructions/MovTests.cs` — three-step (setup / execute / assert) pattern per `retrocore-cpu-test` skill. ~20-30 test cases covering byte/word, all addressing modes, segment-register variants, immediate variants.

**Build state at end of Phase 2:** package compiles clean. MOV opcodes executable. Phase 1 tests still pass. New MOV tests pass.

**Commit:** "CPU.Intel8086: Phase 2 — dispatch table + MOV family handlers"

---

### Phase 3 — Arithmetic + logical + flag-ops families

**Goal:** the most common opcode families ported, branch-free flag computation exercised at scale.

**Deliverables (per family — separate file each):**

1. **`InstructionsArithmetic.cs`** — ADD, ADC, SUB, SBB, INC, DEC, CMP, NEG variants
   - 0x00-0x05 (ADD), 0x10-0x15 (ADC), 0x28-0x2D (SUB), 0x38-0x3D (CMP)
   - 0x40-0x47 (INC reg), 0x48-0x4F (DEC reg)
   - 0x80/0x81/0x82/0x83 group → ADD/ADC/SUB/SBB/CMP r/m, imm (group dispatch via ModR/M reg field)
   - 0xFE/0xFF group → INC/DEC r/m

2. **`InstructionsLogical.cs`** — AND, OR, XOR, NOT, TEST
   - 0x20-0x25 (AND), 0x08-0x0D (OR), 0x30-0x35 (XOR), 0x84-0x85 (TEST r/m, r)
   - 0xA8-0xA9 (TEST AL/AX, imm)
   - 0xF6/0xF7 group → TEST r/m, imm + NOT + NEG + MUL + IMUL + DIV + IDIV

3. **`InstructionsFlags.cs`** — CLC, STC, CMC, CLI, STI, CLD, STD, LAHF, SAHF, PUSHF, POPF

4. **`InstructionsStack.cs`** — PUSH, POP (register, segment, memory, immediate variants), PUSHA, POPA

5. **Per-family tests.** Each file gets a matching `tests/Instructions/XxxTests.cs`. Cover normal paths + edge cases per `retrocore-cpu-test` skill.

**Build state at end of Phase 3:** package compiles clean. ~80-100 opcodes implemented. All prior tests pass. New per-family tests pass.

**Commit:** "CPU.Intel8086: Phase 3 — arithmetic / logical / flags / stack families"

---

### Phase 4 — Shift + rotate + control flow + string + interrupts

**Goal:** the remaining major opcode families.

**Deliverables:**

1. **`InstructionsShift.cs`** — SHL/SHR/SAR/ROL/ROR/RCL/RCR (0xD0-0xD3 with group dispatch)

2. **`InstructionsControlFlow.cs`** — JMP (short / near / far / r/m), CALL (near / far / r/m), RET (near / far, with optional stack adjustment), Jcc (16 conditional jumps), LOOP / LOOPE / LOOPNE / JCXZ, IRET

3. **`InstructionsString.cs`** — MOVS, CMPS, SCAS, LODS, STOS (byte + word variants) with REP / REPE / REPNE prefix handling. The prefix wrapper is in `Cpu8086.ExecuteOne` — handlers test `cpu.RepPrefix` and loop until CX=0 (and condition for REPE/REPNE).

4. **`InstructionsInterrupts.cs`** — INT imm8, INT 3, INTO, IRET. Hardware INT entry (via 8259-driven `RaiseInterrupt(int vector)` on CpuBase). Divide-by-zero (#0), single-step (#1) via TF, NMI (#2), INTO overflow (#4).

5. **`InstructionsIo.cs`** — IN AL/AX, imm / IN AL/AX, DX / OUT imm, AL/AX / OUT DX, AL/AX / INS / OUTS (with REP wrapper)

6. **`InstructionsMulDiv.cs`** — MUL / IMUL / DIV / IDIV (byte → 16-bit, word → 32-bit). Done via Group 0xF6/0xF7 dispatch (already framed in Phase 3).

7. **`InstructionsBcd.cs`** — AAA / AAS / AAM / AAD / DAA / DAS

8. **`InstructionsMisc.cs`** — XCHG, XLAT, LEA, LDS, LES, NOP (already 0x90), HLT, WAIT (NOP on 8086), ESC (reserved → trap or NOP per legacy), CBW, CWD, CALL/JMP via memory pointer

9. **Per-family tests.** Same pattern as Phase 3.

**Build state at end of Phase 4:** package compiles clean. All ~256 primary opcodes + 5 group tables implemented. All prior tests pass. New tests pass.

**Commit:** "CPU.Intel8086: Phase 4 — shift / rotate / control flow / string / interrupts / I/O / mul-div / BCD / misc"

---

### Phase 5 — Disassembler (shared decode)

**Goal:** disassembler ported in shape that **shares decode logic** with execute (per RV32I pattern + user's earlier ask "maybe have a decoder logic that can be shared for run and disassembly").

**Deliverables:**

1. **`src/Decode/DecodedInstruction.cs`** — `readonly struct` carrying:
   - Opcode byte(s), prefix bytes
   - Mnemonic (string)
   - Operands (typed Operand struct or two slots)
   - ModR/M (if present)
   - Immediate (if present)
   - Length in bytes
   - Cycle info

2. **`src/Decode/Cpu8086Decoder.cs`** — pure decoder:
   - `static DecodedInstruction Decode(ISystemBus bus, uint linearAddress)` — fetches bytes from the bus, no CpuState mutation, returns the structured payload
   - Used by Disassembler directly
   - Optionally used by `ExecuteOne` if the perf overhead is < 1% (measure)

3. **`src/Cpu8086Disassembler.cs`** — body taken from legacy `DisAssembler.cs` semantics; structure follows the SPARC / RV32I disassembler shape. Drops 80286+ formatting paths.

4. **Disassembler tests.** Round-trip: hand-encode an instruction, disassemble, verify mnemonic string.

**Build state at end of Phase 5:** package compiles clean. Disassembler works. Round-trip tests pass.

**Commit:** "CPU.Intel8086: Phase 5 — disassembler with shared decode pattern"

---

### Phase 6 — Test port + SingleStepTests validation + per-failure RCA

**Goal:** every legacy 8086 test ported + SingleStepTests pass-rate validated against the legacy's baseline, with explicit per-failure root-cause analysis loops + frequent commits so progress survives any "massive fuckup".

**User directive (2026-05-17):**

> "after everything is ported we need to make sure the singlesteptests unit tests are ported and run against the code to validate that all instructions work correct. and for every identified fail we need to do root cause analytics which probably means analysing the original emulated namespace implementation against the newly created instructions. and do commits as we move forward to keep work in case of massive fuckup"

This phase is iterative: run → measure → for-each-failing-opcode { diff vs legacy → root-cause → fix → re-run → commit } until pass-rate is acceptable.

**Sub-phase 6a — Port legacy tests + run harness**

1. **Port legacy 8086 tests** from `Emulated.Tests/` — search for fixtures referencing `IX86`, `I8086`, `I8088`, `8086`. Namespace fixes only. Assertions intact (per memory `feedback_never_change_unit_tests.md`).
2. **Run SingleStepTests harness** at `tests/Functional/SingleStepTests8088Harness.cs` (already scaffolded). Discover the 324 JSON files at `Emulated.Tests/I8088/SingleStepTests/*.json`.
3. **Commit + push** before going further. Even if nothing passes — the harness wiring is itself worth preserving. Commit: "CPU.Intel8086: Phase 6a — legacy tests ported + SingleStepTests harness active, initial pass-rate N%".

**Sub-phase 6b — Per-opcode-group pass-rate measurement**

4. **Measure pass rate per opcode group** and write the table into TODO.md + CHANGELOG.md:
   ```
   MOV opcodes:        X/Y files passed (pp.p%)
   Arithmetic:         X/Y files passed (pp.p%)
   Logical:            X/Y files passed (pp.p%)
   Shift/Rotate:       X/Y files passed (pp.p%)
   Control flow:       X/Y files passed (pp.p%)
   String:             X/Y files passed (pp.p%)
   I/O:                X/Y files passed (pp.p%)
   Interrupts:         X/Y files passed (pp.p%)
   Mul/Div:            X/Y files passed (pp.p%)
   BCD:                X/Y files passed (pp.p%)
   Misc:               X/Y files passed (pp.p%)
   Total:              X/324 files passed (oo.o%)
   ```
5. **Commit + push** the initial measurement: "CPU.Intel8086: Phase 6b — per-group SingleStepTests baseline N%".

**Sub-phase 6c — Per-failure root-cause analysis loop (iterative)**

For each opcode JSON file that does NOT pass at the legacy's level:

6. **Identify the failure**: which opcode JSON, which test number within it, what does SingleStepTests expect, what does the new port produce?
7. **Diff against the legacy implementation**:
   - Find the legacy handler in `Emulated.HW/Intel/CPU/IX86/Instructions/<MNEMONIC>.cs`
   - Find the new handler in `Nuget/RetroCore.CPU.Intel8086/src/Instructions/Instructions<Family>.cs`
   - Compare step by step: operand decode, computation, flag side-effects, IP advancement, memory access pattern.
   - **The legacy is the validated reference**; if behaviour diverges, the new code is wrong (rare exceptions where SingleStepTests catches a real legacy bug that legacy got away with — flag those as findings to user).
8. **Write the fix** in the new code. Keep the legacy comments referenced in the XML doc; add a `// RCA 2026-05-17:` inline comment citing what bug was fixed and where the legacy reference lived.
9. **Re-run SingleStepTests for that opcode only** — verify the fix lifts the pass-rate without regressing other opcodes' pass-rate.
10. **Commit + push immediately** per fix or small fix-cluster (≤ 3 related opcodes per commit). Subject: `CPU.Intel8086: Phase 6c — RCA fix for <MNEMONIC> (pass-rate <opcode>: N% → M%)`.

This is the "commits as we move forward" discipline the user asked for — each RCA fix is its own commit so a later mistake never costs more than one opcode's worth of work.

**Sub-phase 6d — Final decision on `[Explicit]`**

11. After all opcodes have been through 6c (or you've explicitly given up on a specific opcode and documented why):
    - If overall pass rate ≥ legacy's known rate, **remove `[Explicit]`** — harness runs in normal CI.
    - If pass rate has regressed, keep `[Explicit]` and list each regressed opcode + one-line explanation + legacy-vs-new file:line citation.
12. **Update TODO.md status fence** to `phase: done (6 / 6) — SingleStepTests pass-rate N%`.
13. **Update CHANGELOG.md** with the full phase history including each RCA fix's commit SHA.
14. **Update `src/PORT-STATUS.md`** — 8086 row to "done" with the pass rate.

**Build state at end of Phase 6:** package compiles clean. All tests pass (or `[Explicit]` honestly carried with per-opcode RCA documented). Per-opcode pass-rate table in TODO + CHANGELOG. **8086 port DONE.**

**Estimated effort:** Highly variable — depends on the legacy's actual pass-rate against SingleStepTests. If legacy is ≥99%, expect 5-15 RCA cycles per opcode group on average; if legacy is lower, the goal becomes "match legacy" not "match SingleStepTests", which is faster. Plan for **8-20 agent-hours** for this phase alone.

**Commit volume:** Many small commits, not one big one. Each RCA fix is a commit. Estimated 30-100 commits across this phase.

---

### Phase 7 — Post-port performance pass (separate session, AFTER correctness)

Triggered only when Phase 6 is green. Items per TODO's existing "Future performance improvements" roadmap, in order:

1. `delegate*<>` function pointers replacing `OpHandler` named delegate (measure first; JIT may already devirtualise)
2. Devirtualise operand-framework switch (if it exists post-Phase 1)
3. Fused decode-and-execute hot path (the shared Decoder from Phase 5 is the option-on-table; verify whether using it in `ExecuteOne` slows the hot path)
4. Cycle-accurate vs Fast-mode split (`.Fast` sibling package, conditional compilation)
5. AggressiveInlining sweep audit
6. Profile-guided opcode ordering in the dispatch table

Baseline to beat: 30.4 M instr/sec from the scaffold's NOP loop. Target post-optimization: 40-50 M instr/sec.

## Per-phase agent prompt template

Each phase is ONE agent invocation with this shape:

```
You are executing Phase N of the Intel 8086 NuGet port.

Read FIRST:
- E:\Dev\Repos\Ronny\RetroCore\DOCS\Architecture\intel8086-port-execution-plan.md
- (the specific phase section)
- Skills: retrocore-csharp, retrocore-cpu-porting, retrocore-cpu-test
- Reference NuGet CPUs: read Nuget/RetroCore.CPU.{Intel8080,SPARC,MC68K,RV32I}/src/ at least one in full

Legacy SEMANTIC REFERENCE (do NOT lift textually):
- Emulated.HW/Intel/CPU/IX86/ — read the files relevant to this phase to learn what each opcode does

Scope:
- (one phase's deliverables verbatim)

Hard rules:
- (the 10 hard constraints verbatim)

When done:
- (the phase's specific report bullets)
```

Each phase is sized to fit comfortably in one agent session. No phase is "do all the work end-to-end."

## Anti-stall rules — for the agents

The agent for each phase MUST NOT stop for:
- "Scope feels large" — each phase is sized to fit one session
- "Two choices that both compile" — pick the one matching the closest sibling NuGet CPU (8080 or SPARC), document choice
- "Want to verify the plan" — the plan is verified
- "Tedious mechanical work" — do it
- "Missing test data" — if `Emulated.Tests/` doesn't have a test for the opcode, write a new one in the new pattern using legacy semantics as reference

The agent MUST stop and report ONLY for:
- A real bug in the legacy that needs user decision (rare — legacy is validated)
- A NuGet base class limitation that legitimately cannot accommodate 8086 semantics (very rare)
- A test regression on a previously-passing test
- A merge conflict on push

## Quality bar per commit

- Build clean (`dotnet build` returns 0)
- Tests pass (`dotnet test` returns 0; OR `[Explicit]` for SingleStepTests if regressed)
- Performance baseline maintained or improved
- All public types XML-documented
- No LINQ / `foreach` in hot paths
- No "Claude" / AI attribution in commit messages
- Push lands successfully (no force, no rebase)

## Estimated effort (revised, honest)

Per the 6th agent's empirical assessment:
- Phase 1: 4-6h
- Phase 2: 3-4h
- Phase 3: 4-6h
- Phase 4: 4-6h
- Phase 5: 2-3h
- Phase 6: 2-4h

**Total: 19-29 agent-hours across 6 sessions.** Approximately one session per phase, possibly two for Phase 3 or 4 if they overflow.

## Wave 4.5 — Fidelity restoration (80186 / 80286 / 80386 / 80486)

Phase 1-4 agents wrote 8086-only code and skipped 80186+ opcodes (see
`intel8086-port-FIDELITY-AUDIT.md`). Wave 4.5 fills the gap.

### Wave 4.5a — Framework expansion (LANDED 2026-05-18)

Six commits delivered the scaffolding needed to support every silicon
variant without touching per-handler files:

- **4.5a.1** — `CpuLevel` enum expanded from `{8086, 8088}` to the full
  6-variant set matching legacy `CpuType` ordering.
- **4.5a.2** — `CpuState8086` extended via `[StructLayout(LayoutKind.Explicit)]`:
  EAX/EBX/ECX/EDX/ESI/EDI/EBP/ESP/EIP/EFLAGS overlap their 16-bit
  counterparts at the same byte offsets (zero-cost aliasing on little-
  endian — the only platforms .NET supports). FS/GS segment registers
  added. OperandSize/AddressSize fields added for the prefix loop.
- **4.5a.3** — `Decode/ModRm.cs` SIB byte + 32-bit addressing-mode
  support, gated by `CpuState8086.AddressSize`. 10 new tests cover
  every interesting SIB case (suppressed index, suppressed base,
  scaled index, EBP / ESP segment defaults).
- **4.5a.4** — 0x66 / 0x67 prefix recognition in both `Cpu8086.ExecuteOne`
  and `Cpu8086Decoder`. Pre-instruction state reset re-applies per-CPU
  default sizes (currently 2 / 2 — Wave 4.5b promotes 80386+ protected
  mode flat code to 4 / 4 via mode tracking).
- **4.5a.5** — `Secondary[256]` dispatch table + `OpTwoByteEscape`
  dispatcher (not yet wired to `Primary[0x0F]` — that's a per-CpuLevel
  refactor Wave 4.5b handles).
- **4.5a.6** — `MemoryAccess.FetchDword` / `ReadDword` / `WriteDword`
  (byte-decomposed so the translator's per-byte contract is honoured).
- **4.5a.7** — Decoder 0x0F escape stub (fetches second byte for
  length-correctness); decoder/disassembler picks up `DecodedModRm.Is32Bit`
  + `Sib` via existing struct extensions.

Tests after Wave 4.5a: **357 / 357 passing** (was 347; +10 new SIB tests).
Perf gate: **46.5 M instr/sec** (well above 1 M floor; no regression).
SST suite: not re-run (Explicit) — Wave 4.5a is structural-only, no
8086 behavioural change expected.

### Wave 4.5b — Per-opcode re-port (NEXT)

1. **Refactor `DispatchTable` to per-Cpu8086 instance tables.** Today it's
   a single shared static; per-CpuLevel population requires per-instance
   `Primary[256]` + `Secondary[256]` + `Groups[5][8]` arrays. One-time
   ~2 KB allocation per CPU instance, no hot-path cost.
2. **Re-port each existing handler from `Emulated.HW/Intel/CPU/IX86/Instructions/*.cs`**
   preserving every `if (cpuType >= CpuType.CPU80286)` branch verbatim per
   `feedback_preserve_comments_on_migration.md`.
3. **New 80186+ handler files** for the 25 lines of legacy
   `InstructionSet.Init.cs` left as `OpInvalid` in the v1 port:
   PUSHA / POPA (0x60 / 0x61), BOUND (0x62), PUSH imm (0x68 / 0x6A),
   three-operand IMUL (0x69 / 0x6B), INSB/INSW/OUTSB/OUTSW
   (0x6C-0x6F), shift-by-imm8 (0xC0 / 0xC1), ENTER (0xC8), LEAVE (0xC9).
   For 80186+ these REPLACE the current 8088 RET aliases at those slots
   (the per-CpuLevel dispatch table makes this clean).
4. **0x0F-escape population**: `Secondary[0x00]` = SLDT/STR/LLDT/LTR/
   VERR/VERW group; `Secondary[0xA2]` = CPUID (80486+);
   `Secondary[0xC8..0xCF]` = BSWAP r32 (80486+).
5. **Disassembler 32-bit formatting**: emit EAX/EBX/.../EIP when
   `OperandSize == 4`; emit `base + index*scale + disp` when
   `AddressSize == 4`.
6. **`DecodedInstruction8086.Imm32`** for 80386+ 32-bit immediates.
7. **`ProtectedModeSegmenter : IAddressTranslator`** for 80286+ protected mode.
8. **Per-CPU cycle counts** — port `CpuX86.CycleInfo.cs`.
9. **CPUID feature bits** — port `CpuX86.CPUID.cs`.

**Resume Phase 6 SST RCA** after Wave 4.5b lands — the 98.12 % 8086
SST pass-rate must not regress.

## Phase 8 — Rename package `CPU.Intel8086` → `CPU.Intelx86` (after Phase 7 lands)

**Goal:** rename the package to reflect its future scope. The 8086 was the initial port target, but the package will grow to host 8086/8088/80186/80188/80286/80386/80486 in a single CPU class selectable via the `CpuLevel` enum at construction time. The `Intel8086` name will be misleading once those variants land — Intel's own naming convention is "x86" for the family.

**User directive (2026-05-18):**

> "the name '.CPU.Intel8086' IS a bad choice, so when we are done, we need to rename it to '.CPU.Intelx86' as we will be building 8086 to 80486 in the same cpu controlled by ctor"

**Why deferred to Phase 8** — rename touches every file's namespace + every csproj reference + every test reference + every TODO/CHANGELOG/PORT-STATUS link + every briefing reference. Doing it mid-port creates churn that hides real porting bugs. Wait until SingleStepTests pass-rate is stable (end of Phase 6) AND any in-flight perf work has landed (Phase 7), then do the rename as a single focused commit.

**Steps:**

1. **Folder rename**: `git mv Nuget/RetroCore.CPU.Intel8086 src/CPU/RetroCore.CPU.Intelx86`. Git tracks this as a rename (not delete + add) so history is preserved.

2. **csproj + package metadata**: in `src/RetroCore.CPU.Intel8086.csproj` → rename file to `RetroCore.CPU.Intelx86.csproj`. Update `<PackageId>`, `<RootNamespace>`, `<AssemblyName>`, `<Description>` fields. Same in the tests csproj.

3. **Namespace sweep** across every .cs file in src/ + tests/: `namespace RetroCore.CPU.Intel8086.*` → `namespace RetroCore.CPU.Intelx86.*`. ~30-50 files at this point.

4. **Type renames inside the package** — these stay aligned with the new naming convention but require careful per-symbol review (not blind regex). Suggested mapping:
   - `Cpu8086` → keep as `Cpu8086` (it IS the 8086 implementation; later 80186/80286/etc. could be `Cpu80186`/`Cpu80286` siblings OR a single `CpuX86` polymorphic class — TBD per per-variant porting decision)
   - `CpuState8086` → keep as `CpuState8086` for now; when 80186+ lands, the state struct probably needs additional fields (e.g., 80286 protected-mode registers, 80386 32-bit GPRs as eax/ebx etc.). At that point a sibling `CpuState80286` may make sense OR a single union-ish `CpuState8086` extended with newer-CPU-only fields gated by CpuLevel. Defer.
   - `Intel8086Registers` → keep
   - `Intel8086Disassembler` → keep
   - `RealModeSegmenter` → keep (it's specifically real-mode; protected-mode 80286+ gets a separate `ProtectedModeSegmenter`)
   - `DecodedInstruction8086` → keep
   - `Cpu8086Decoder` → keep
   - `Mnemonic8086`, `OperandKind8086` → keep
   - `SingleStepTests8088Harness` → keep
   - Method names with `8086` in them — leave alone unless they specifically reference 8086 silicon (rare)

   **Rationale:** the PACKAGE renames to `Intelx86` to reflect the future family scope, but the TYPES inside stay specific to their silicon (Cpu8086 is the 8086, Cpu80286 would be the 80286). This mirrors how `RetroCore.CPU.MC68K` ships `CpuMc68000` and `CpuMc68020` and `Mc68030Pmmu` as related-but-distinct types inside one package.

5. **External references** — every file that mentions `CPU.Intel8086`:
   - `src/PORT-STATUS.md`
   - `src/CPU/RetroCore.CPU.Intelx86/TODO.md` (renamed itself)
   - `src/CPU/RetroCore.CPU.Intelx86/CHANGELOG.md`
   - `src/CPU/RetroCore.CPU.Intelx86/README.md`
   - `DOCS/Architecture/intel8086-cpu-port-briefing.md` — add a forward-pointer noting the package rename
   - `DOCS/Architecture/intel8086-port-execution-plan.md` (this file) — add a forward-pointer
   - Any briefing for a machine that consumes this CPU (Machines.PCXT, future Machines.TDV2000 if 8086-based): update `<ProjectReference>` paths
   - `RetroCore.slnx` solution file — update the project path
   - Memory entries that reference the package — search the Claude Code memory folder for this project (under `%USERPROFILE%/.claude/projects/`, not in the repository) for `CPU.Intel8086` and update
   - Any `using RetroCore.CPU.Intel8086;` directive in any consuming machine package — should currently be NONE, but verify before committing.

6. **Status fence + master index updates**:
   - Update the renamed `TODO.md`'s status fence: `package: RetroCore.CPU.Intelx86`
   - Update `src/PORT-STATUS.md` to point at the new folder

7. **Build clean** — every consuming project must still compile. Run the full `RetroCore.slnx` solution build, not just the renamed package.

8. **Run all tests** — full sweep across all NuGet test projects (not just the renamed package's). Verify nothing else references the old name. Pass-count and pass-rate must match exactly.

9. **Commit + push** as ONE commit (atomic rename): `CPU.Intelx86: rename from CPU.Intel8086 (scope now includes 80186+/80286/80386/80486 via ctor)`.

10. **Update memory**: add a memory entry noting the rename happened so future agents know the package's new home.

**Estimated effort:** 2-3 hours (mostly mechanical, but careful — every external reference must be caught or downstream builds break).

**Do NOT do this during Phases 1-7.** The rename is for AFTER correctness is verified. Doing it mid-port masks real bugs as "test broke after the rename, must be the rename's fault" when really it's a port regression.

## Cross-references

- TODO with port-strategy decision + perf roadmap: `Nuget/RetroCore.CPU.Intel8086/TODO.md` (will become `Intelx86/TODO.md` after Phase 8)
- Briefing (original, partially stale — superseded by this plan): `DOCS/Architecture/intel8086-cpu-port-briefing.md`
- Master port-status index: `src/PORT-STATUS.md`
- Skills: `retrocore-csharp`, `retrocore-cpu-design`, `retrocore-cpu-porting`, `retrocore-cpu-test`, `retrocore-cpu-mmu`
- Memory pointers: `nuget_cpu_construction_pattern.md`, `nuget_dual_surface_registers.md`, `feedback_preserve_comments_on_migration.md`, `feedback_release_jit_inlines_properties.md`
- Reference NuGet CPUs: `Nuget/RetroCore.CPU.{Intel8080,SPARC,MC68K,RV32I,MC6809,Z80,MOS6502,PowerPC}/`
