# Intel 8086 / x86 Decoder — Performance Research

Research notes on how high-performance x86 emulators structure their instruction decoder + dispatch hot path. Distilled from QEMU TCG, 8086tiny, MartyPC (Rust), Box86/Box64, NASM/YASM (for decode table shape), and reenigne's research notes.

**Purpose:** inform the `src/CPU/RetroCore.CPU.Intelx86/` (renamed from `CPU.Intel8086` in Phase 8, 2026-05-18) decoder so we pick the right shape from the start. Wave 4.5a is laying the framework; Wave 4.5b ports handlers. Get the decoder shape right BEFORE handler bulk-port — otherwise we'll redo handlers.

## What the reference emulators do

### QEMU TCG (Tiny Code Generator)

- **Pre-decode → translation block cache.** TCG decodes a basic block of guest instructions, translates them into a portable IR (TCG ops), then compiles the IR to host machine code and caches it. Re-execution of the same guest PC hits the cache and runs native host code — no per-instruction decode overhead.
- **Too heavy for our v1.** TCG is several thousand lines of just translation infrastructure. The first execution of any block pays a big decode + translate cost; only repeated execution wins. For our use case (interactive interpretation, debugger introspection), TCG-style caching adds complexity without proportional return.
- **What we CAN steal**: the IR notion — a `DecodedInstruction8086` that the disassembler AND execute path both consume (already in our Phase 5 design). One decode, two consumers.

### 8086tiny (single-header C, by Adrian Cable)

- **One giant switch statement** over the opcode byte, with sub-switches for ModR/M `reg` field.
- **Macro-expanded operand fetch** — every handler reads operands via `R_M_OP` / `R_M_DST` etc. macros that expand to inline operand decode. No function-call boundary between decode and execute.
- **Cycle accuracy: none.** Pure functional emulation.
- **Code size: ~4000 lines** — small but the switch fan-out is brutal to maintain.
- **What we CAN steal**: aggressive inlining of operand-fetch helpers. Our `Operand.ReadRm8` / `Operand.WriteRm8` are already `[MethodImpl(AggressiveInlining)]` — confirm the JIT actually inlines them in Release.

### MartyPC (Rust, by daniel balsom)

- **Cycle-accurate Bus Interface Unit (BIU) model.** Decoder and BIU run in parallel — fetch queue, prefetch, T-states tracked per cycle.
- **Per-opcode handler functions** dispatched via an `OpcodeFunction[256]` table — same as our `OpHandler[]` array.
- **Decoded-instruction struct** that carries opcode, ModR/M, displacement, immediate, segment override — same shape as our `DecodedInstruction8086`.
- **What we CAN steal**: the BIU model is overkill for v1 but the decoded-instruction-as-struct pattern is exactly our Phase 5 design. Verified.

### Box86 / Box64 (Linux x86 → ARM dynamic recompiler)

- **Dynamic recompilation, like QEMU TCG.** Massive infrastructure. Out of scope for our v1.
- **What we CAN steal**: pre-decode time amortization — they cache decoded instructions per cache line, not per execution. A "soft cache" of `DecodedInstruction8086` keyed on linear-PC could be added later as a perf optimization without changing the framework. Defer to Phase 7.

### reenigne's research (8088 silicon-correct emulation)

- **Microcode-level emulation** for instructions where 8088 microcode behavior matters (segment-load timing, multi-cycle MUL/DIV, prefix overlap). Reenigne wrote the SingleStepTests dataset.
- **What we CAN steal**: NOT the microcode approach (way too much for the goal). The takeaway is that some 8088 behavior is microcode-driven and matches what SingleStepTests captures — when our SST RCA fails on undocumented-flag behavior, we accept ≤100% rather than chase microcode.

### NASM / YASM decode tables

- **Compact opcode tables** generated from a single source file (`insns.dat` in NASM). Each row has opcode pattern + operand encoding + first-CPU + flags.
- **What we CAN steal**: the IDEA of a single declarative source for opcode metadata. Right now we have:
  - `DispatchTable.Initialize()` — registers handlers manually
  - `Cpu8086Decoder.Decode` — separately decodes opcodes for the disassembler
  - `Intel8086Disassembler` — separately formats them
  - Legacy `InstructionSet.Init.cs` — registers via `AddToDictionary(new Instruction(opcode, mnemonic, handler, type, opr1, opr2, cpuType))` — declarative metadata shape ✓ BUT the backing store is a `Dictionary<byte, Instruction>` which is **NOT hot-path acceptable**.
- **Action:** lift the legacy `InstructionSet.Init.cs` REGISTRATION SHAPE (the declarative-row-per-opcode pattern). ONE place declares opcode→handler+mnemonic+operands+cpuLevel. Decode + dispatch + disassembly all consume the same table.
- **CRITICAL: the backing store is an ARRAY, not a Dictionary.** The legacy uses `Dictionary<byte, Instruction>` — that's a hash lookup per instruction dispatch (one hash + one probe + boxed key conversion + load-factor branching). We MUST store into `Instruction[256]` instead, indexed by the opcode byte directly. The `AddToDictionary` method name from legacy is misleading — keep the declarative call shape, but the body should be `_primary[opcode] = new Instruction(...)`, NOT `_dict.Add(opcode, ...)`. Same for the group tables (`Instruction[8]` per group) and the two-byte 0x0F escape table (`Instruction[256]`).
- This is the same shape Phase 2 already established for `DispatchTable.Primary[256]` + `DispatchTable.Groups[5][8]` — we're just extending it to carry richer per-row metadata (mnemonic, operand kinds, min-CpuLevel) so the disassembler and CpuLevel filter both consume the same array.

## High-impact techniques to apply (in priority order)

### 1. Array-indexed dispatch, NOT Dictionary

Status: ✅ already done in Phase 2 (`OpHandler[256]` + `OpHandler[][]` for groups).

### 2. `delegate*<>` function pointers instead of named delegates

Replace `OpHandler` (a named delegate) with `delegate*<ref CpuState8086, void>` (C# unmanaged function pointer). Eliminates the boxed delegate's indirect call. Requires `unsafe` context for the table.

- **JIT may already devirtualise** sealed `static` methods called through delegates with `AggressiveInlining` — measure first before adding `unsafe`.
- **Implementation cost**: ~20 lines (table type change + `&OpXxx` syntax instead of `OpXxx`). 
- **Expected win**: 5-15% on hot opcodes (per Box64 measurements).

### 3. Two-table dispatch with prefix → table swap at INIT

When 0x66 (operand-size override) is active, the operand interpretation flips 16↔32. Instead of branching on `cpu.OperandSize` inside every handler, maintain TWO dispatch tables:
- `DispatchTable.Primary16` — registered when no 0x66 active
- `DispatchTable.Primary32` — registered when 0x66 active

The prefix loop selects the table; the hot path never branches on operand size.

- **Implementation cost**: significant (every handler needs two variants OR the table swap is logical with handlers branching on a class-level field that's pre-set).
- **Expected win**: significant for 80386+ heavy code; negligible for 8086-heavy code.
- **Recommendation**: do the pre-set approach (one set of handlers; `cpu.OperandSize` set by prefix loop and read by handler). Don't generate two handler sets — too much code. The per-handler branch on operand size IS the cost; it's a single integer compare.

### 4. Pre-decoded "next instruction" hint (soft cache)

After executing instruction at linear PC = X, the decoder hints at "next instruction starts at X+length". For straight-line code (no jumps), the decoder can skip the bus fetch for the opcode byte (it's already in the prefetch queue / cache).

- **Implementation cost**: medium. Need a per-CPU prefetch buffer (`byte[6]` queue) and a "last decoded length" field.
- **Expected win**: 10-20% in tight loops (per MartyPC's BIU model).
- **Recommendation**: defer to Phase 7. The 30 M instr/sec baseline is already healthy.

### 5. Inline ModR/M decode in hot opcodes

For the 5 most frequent opcodes (MOV r,r/m / MOV r/m,r / ADD r,r/m / JCC / RET), inline the ModR/M decode directly in the handler instead of calling `ModRm.Decode`. The general decoder stays for the long tail.

- **Implementation cost**: per-handler-rewrite for 5 opcodes; ugly but constrained.
- **Expected win**: small (the ModR/M decoder is already inlined by the JIT in Release).
- **Recommendation**: skip unless profiling identifies `ModRm.Decode` as a bottleneck.

### 6. Branch-free flag computation (Musashi-style)

Already in scaffold's `FlagCompute.cs` (branch-free Add/Sub/Logical/Shift/Rotate). Wave 4.5b should USE these, not re-implement.

- **Expected win**: 20-30% on arithmetic/logical heavy code (per Musashi 68K port).
- **Action**: when porting handlers from legacy, replace legacy's branch-based flag computation with our existing `FlagCompute.*` helpers. Keep legacy COMMENTS verbatim per user directive, but swap the implementation body.

### 7. Packed `CpuState8086` struct with cache-line alignment

Status: Wave 4.5a is doing this now via `[StructLayout(LayoutKind.Explicit)]` with 16-bit/32-bit aliasing. The 8080 port saw +66% from this pattern.

### 8. Avoid per-instruction allocation

- Use `readonly struct DecodedModRm` etc. (already in Phase 1) — stack-allocated, zero-alloc.
- NO `new` on reference types in handlers.
- NO `string.Format` / `$"..."` in hot path (disassembler is fine — not hot).
- Already enforced by `retrocore-csharp` skill.

## Recommendations for Wave 4.5a / 4.5b

### Wave 4.5a (the agent currently running)

Already covers:
- Array dispatch with prefix-table-swap candidates ✅
- Explicit-layout struct for 16/32-bit aliasing ✅
- Two-byte 0x0F escape (a SECOND dispatch table) ✅
- 32-bit memory access in MemoryAccess.cs ✅

Should ALSO add:
- A single `OpcodeTable` registration shape (mirroring legacy's `AddToDictionary(new Instruction(opcode, mnemonic, handler, ..., cpuType))`) so handler + mnemonic + operand metadata + minimum-CpuLevel live together. The disassembler reads the SAME table.

### Wave 4.5b (per-handler re-port agents)

When re-porting from legacy:
1. **Lift the handler body verbatim** including all comments.
2. **Preserve every `if (cpuType >= ...)` branch** — never drop. The hot-path branch on CpuLevel is one integer compare and the JIT predicts it perfectly for any given CPU instance (it never changes).
3. **Swap legacy's branch-based flag computation** for our `FlagCompute.*` branch-free helpers — keep the legacy comment, change the body. Note this as `// RCA: legacy used branch-based flag computation; replaced with branch-free FlagCompute.* for hot-path perf`.
4. **Use `Operand.ReadRm8/16` etc.** for ModR/M operand access — don't reinvent.
5. **Register the handler** through the unified `OpcodeTable` (per Wave 4.5a's design).

### Phase 7 (post-correctness perf pass)

In order:
1. Convert `OpHandler` delegate to `delegate*<>` (measure first)
2. Add soft pre-decode cache (`DecodedInstruction8086` LRU keyed on linear-PC)
3. Profile-guided opcode table reordering for cache locality

## What NOT to do

- **Don't write a JIT/DBT.** TCG / Box86 are wonderful but out of scope.
- **Don't write microcode-level emulation** for undocumented flag behaviour. Match legacy; accept ≤100% on SST corner cases.
- **Don't generate two complete handler sets** for 16-bit vs 32-bit operand size. One handler, branch on `cpu.OperandSize` once.
- **Don't optimize before measuring.** Phase 7 has the perf-history JSONL; use it.

## Cross-references

- Execution plan: `DOCS/Architecture/intel8086-port-execution-plan.md`
- Fidelity audit: `DOCS/Architecture/intel8086-port-FIDELITY-AUDIT.md`
- TODO: `Nuget/RetroCore.CPU.Intel8086/TODO.md` (perf roadmap items 1-10)
- Skills: `retrocore-csharp` (hot-path rules), `retrocore-cpu-design` (CPU patterns)
- Reference emulators:
  - QEMU TCG: `https://qemu.readthedocs.io/en/latest/devel/tcg.html`
  - 8086tiny: `https://github.com/adriancable/8086tiny`
  - MartyPC: `https://github.com/dbalsom/martypc`
  - Box86 / Box64: `https://github.com/ptitSeb/box86`
  - reenigne SingleStepTests: `https://github.com/SingleStepTests/8088`
