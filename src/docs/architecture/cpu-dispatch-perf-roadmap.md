# CPU Dispatch Performance Roadmap

**Created**: 2026-05-18
**Status**: Research complete. No implementation work scheduled. Pick up when CPU performance becomes a priority.
**Owner**: (unassigned)

---

## Executive summary

A 256-entry head-to-head benchmark on **.NET 9 / RyuJIT Release** shows that replacing managed-delegate dispatch (`OpHandler[]`) with raw function-pointer dispatch (`delegate*<ref State, void>[]`) saves **~20 % per dispatch** in C#.

Concretely, three runs on i7-12700, 200 M iterations each, calling a static `void Handler(ref State)` that does `s.Counter++`:

| Pattern                                       | Best of 3 (200 M iter)   | ns/call | Slowdown vs direct |
|-----------------------------------------------|--------------------------|---------|--------------------|
| Direct call (JIT-inlined)                     | ~50 ms                   | 0.25    | 1.0× (baseline)    |
| Named delegate array (`OpHandler[i](ref s)`)  | ~432–457 ms              | 2.16–2.29 | 8.5–9.1×           |
| Function pointer array (`fp[i](ref s)`)       | ~344–354 ms              | 1.72–1.77 | 6.8–7.0×           |

**Function pointer vs delegate**: +18.5 %, +21.3 %, +22.5 % across three runs.

The 20 % win is the JIT removing the delegate's hidden `this`-slot plumbing (`Delegate.Invoke` loads the method pointer AND a `this`-pointer slot even when the underlying method is static; function pointers carry only the method pointer).

**This is dispatch-microbenchmark cost only.** Real CPUs spend much of `ExecuteOne` on memory fetch, ModR/M decode, IP/PC arithmetic, flag computation, write-back, etc. The 20 % microbenchmark win amortises down to whatever fraction of total cycles the dispatch indirection occupies. Empirically: expect ~5-15 % on tight benchmarks (NOP loops), ~3-5 % on mixed instruction loops.

## The benchmark

Source: `src\CPU\RetroCore.CPU.Intelx86\tests\Perf\DispatchPatternBenchmark.cs`
Project: `src\CPU\RetroCore.CPU.Intelx86\tests\RetroCore.CPU.Intelx86.Tests.csproj` (has `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` because function pointers require `unsafe`)

Re-run:

```powershell
dotnet test src/CPU/RetroCore.CPU.Intelx86/tests/RetroCore.CPU.Intelx86.Tests.csproj `
  -c Release --filter "FullyQualifiedName~DispatchPatternBenchmark" --logger "console;verbosity=normal"
```

The benchmark prints raw timings + a verdict line. Re-run on the target hardware before deciding — the JIT-vs-CPU mix may shift the conclusion on AMD vs Intel vs ARM.

## Per-CPU refactor potential

| Package                 | Dispatch shape today                      | Refactor potential | Notes                                                                                                       |
|-------------------------|-------------------------------------------|--------------------|-------------------------------------------------------------------------------------------------------------|
| `CPU.MC68K`             | `OpHandler[65536]` flat                   | **High**           | Pattern B, largest table, single lookup per instr. Identical refactor shape to Cpu8086.                     |
| `CPU.Intelx86` (8086)   | `DispatchTable.Primary[256]` + groups + secondary | **High**     | Active package. Has the new low-noise perf harness. Best proof case to start with.                          |
| `CPU.SPARC`             | `OpHandler[]` two-level                   | **High**           | Pattern B. Two-level table = two indirections to refactor.                                                  |
| `CPU.RiscV`             | `OpHandler[]`                             | **High**           | Pattern B. Smaller table than the others.                                                                   |
| `CPU.PowerPC`           | `OpHandler[]` two-level (primary + ext31) | **High**           | Pattern B. Same two-level shape as SPARC.                                                                   |
| `CPU.MC6809`            | `Instruction[].Execute` (Action wrapped in class) | **Medium**  | Pattern A. Must restructure away from `Instruction` class first, then fp array — bigger surface change.    |
| `CPU.MOS6502`           | Same as MC6809                            | **Medium**         | Pattern A. Same restructure cost.                                                                            |
| `CPU.Intel8080`         | `Dictionary<byte, Instruction>`           | **Medium-High**    | Dictionary → flat array is the BIG win (~3-5× on dispatch alone). fp is incremental on top.                 |
| `CPU.Z80`               | Multiple `Dictionary<byte, Instruction>` per prefix table | **Medium-High** | Same — Dictionary→array first, fp second.                                                          |

Pattern B CPUs (top group) are the cheap, high-yield targets. Pattern A CPUs need a bigger restructure but have more total headroom.

## Cross-cutting cost per CPU refactor

1. Change `DispatchTable.Primary` (and `Secondary`, `Groups`, etc.) from `OpHandler[]` to `delegate*<ref CpuStateXxx, void>[]`.
2. Add `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` to the package's src csproj.
3. Update population code: `table[i] = OpADD;` keeps working (C# auto-promotes static method group to a function pointer). `table[i] = SomeInstance.Method;` does NOT — but every handler is already static, so this is rarely an issue.
4. Update tests that assert delegate identity: typically a few dozen sites per CPU doing `Assert.That(table[opcode], Is.EqualTo((OpHandler)OpADD))`. The behavioural intent (slot N maps to OpADD) is preserved; the syntax changes to compare function pointers (or, cleaner: introduce a helper that reverse-looks-up the handler name from the table for assertions).
5. Run the package's full per-instruction unit test suite to prove no functional regression.
6. Run the package's conformance suite where one exists (SST/8088 for 8086, Z80zex for Z80, MAME-derived test ROMs for MC68K).
7. Re-baseline the package's `perf-history.jsonl` to capture the new median.
8. Commit as one focused commit per CPU.

Estimated effort per Pattern B CPU: **1-2 hours**. Per Pattern A CPU: **3-5 hours** (because of the Instruction-class teardown).

## Caveats — read before starting

1. **Microbenchmark vs production**: the 20 % microbenchmark win is upper bound. Real CPU ExecuteOne does much more than dispatch. Set expectations at 5-15 % on tight benchmarks, less on mixed.
2. **Handler body dominates on complex instructions**: an MC68K `MOVE.L (d8,An,Xn),(d16,An)` spends most of its cycles in EA decode + memory access, not in dispatch. The fp refactor won't help that path.
3. **JIT tiering matters**: ensure the perf harness uses ≥100 K warmup iterations so tier-1 JIT has promoted everything before the measurement window. The fixed Cpu8086 perf harness (commit `2b335e10a`) is the template — copy that warmup count when adding perf tests to other CPUs.
4. **Test-rule discipline**: the project rule "NEVER modify existing unit tests to match code changes" exists to prevent silently weakening assertions. Updating a delegate equality assertion to a function-pointer equality assertion preserves the assertion's intent — that is type-adaptation, not weakening. If in doubt, ask before bulk-updating.
5. **Cross-CPU consistency**: if you do refactor multiple CPUs, do them as separate commits per CPU. Bundling makes regressions hard to bisect.
6. **NOT a hot-path optimisation for all CPUs**: if a CPU's measured throughput already exceeds whatever pacing requirement its target machines need (e.g., Z80 at 4 MHz target × ~10× margin = 40 MHz emulated capability needed; current Z80 throughput probably already meets this), the refactor is correct but not load-bearing. Prioritise CPUs that are perf-constrained in real use (currently: none, AFAIK).

## Per-CPU TODOs (copy-pasteable into a future agent prompt)

### TODO: CPU.Intelx86 (Cpu8086 — Pattern B, proof case)

```
Refactor Cpu8086 DispatchTable.Primary/Secondary/Groups arrays from
OpHandler[] to delegate*<ref CpuState8086, void>[]:

1. Add <AllowUnsafeBlocks>true</AllowUnsafeBlocks> to src/CPU/RetroCore.CPU.Intelx86/src/RetroCore.CPU.Intelx86.csproj
2. Change src/CPU/RetroCore.CPU.Intelx86/src/DispatchTable.cs:
   - Primary, Secondary, Groups arrays from OpHandler[] → delegate*<ref CpuState8086, void>[]
   - Population code keeps working (static method group auto-promotes)
3. Change Cpu8086.cs ExecuteOne dispatch site to call through the fp array
4. Update src/CPU/RetroCore.CPU.Intelx86/tests/DispatchTablePerCpuLevelTests.cs:
   - ~40 sites doing `Is.EqualTo((OpHandler)DispatchTable.OpXXX)` need to compare function pointers
   - Recommended: introduce a static `Handler.NameFor(delegate*<...>)` lookup helper for cleaner assertions
5. Run full SST/8088 conformance suite — MUST pass with same green count as before
6. Run Cpu8086PerfTests 3× — record new TightLoopNOP / MixedMovAddJmp medians
7. Commit as one focused commit: "CPU.Intelx86: function-pointer dispatch table (+X.Y% on TightLoopNOP)"
```

### TODO: CPU.MC68K

```
Same shape as Intelx86 refactor, applied to the MC68K 65536-entry table:

1. AllowUnsafeBlocks in src/CPU/RetroCore.CPU.MC68K/src/RetroCore.CPU.MC68K.csproj
2. GeneratedDispatch.Table from OpHandler[65536] → delegate*<ref CpuState, void>[65536]
3. Update DispatchTableBuilder.cs (reflection-based population — verify static method group still auto-promotes)
4. Update CpuMC68000.ExecuteOne dispatch site
5. Update any test sites asserting delegate identity (grep `OpHandler` in tests)
6. Run the full MC68K test suite + any MAME-derived conformance ROM
7. Run MC68K perf test 3× — record new medians
8. Commit
```

### TODO: CPU.SPARC

```
Two-level table — refactor both levels:

1. AllowUnsafeBlocks in src/CPU/RetroCore.CPU.SPARC/src/RetroCore.CPU.SPARC.csproj
2. Convert both primary and extended-opcode tables to delegate*<ref CpuState, void>[]
3. Update ExecuteOne dispatch sites (both levels)
4. Update tests
5. Run full SPARC test suite (397 tests per memory `sparc_sun4_status.md`)
6. Run SPARC perf test 3×
7. Commit
```

### TODO: CPU.RiscV

```
1. AllowUnsafeBlocks
2. Convert dispatch table to delegate*<>
3. Update ExecuteOne
4. Update tests
5. Run full RV32I test suite
6. Run perf test 3×
7. Commit
```

### TODO: CPU.PowerPC

```
Two-level (primary + ext31). Same as SPARC.
1. AllowUnsafeBlocks
2. Convert both tables to delegate*<>
3. Update ExecuteOne dispatch sites
4. Update tests
5. Run full PowerPC test suite
6. Run perf test 3×
7. Commit
```

### TODO: CPU.MC6809 / CPU.MOS6502 (Pattern A)

```
Bigger restructure — Instruction class wraps the delegate, so dispatch
today does `instructionArray[opcode].Execute()` which is TWO indirections
(class field load + delegate invoke).

1. Decide: keep Instruction class for metadata (mnemonic, cycles, ...) but
   move Execute out into a parallel `delegate*<>[]` array indexed by opcode.
   - InstructionArray[opcode] still resolves to the Instruction metadata
   - ExecuteArray[opcode] is the new fp array, used only by ExecuteOne
2. AllowUnsafeBlocks
3. Update ExecuteOne dispatch site
4. Update tests — usually fewer test sites than Pattern B CPUs because
   tests typically inspect Instruction metadata, not Execute delegate identity
5. Run full test suite (Z80zex for Z80 only)
6. Run perf test 3×
7. Commit

ALTERNATIVE: skip these CPUs unless they become perf-constrained. Most
Pattern A CPUs already exceed their target machine's clock by 10×+ in
emulated throughput; the win isn't load-bearing.
```

### TODO: CPU.Intel8080 / CPU.Z80 (Dictionary → flat array, THEN fp)

```
Step 1 (the bigger win): replace Dictionary<byte, Instruction> with
Instruction[256] (and per-prefix Instruction[256] for Z80's CB/DD/ED/FD).
This alone is expected to be 3-5× on dispatch — Dictionary<byte, V> is a
hash lookup, not an indexed array.

Step 2: same fp refactor as MC6809 / MOS6502.

Each step is a separate commit. Run Z80zex after step 1 to prove no regression.
```

## Decision (2026-05-18)

**Deferred.** No CPU is currently perf-constrained in real machine use. The Cpu8086 mixed-loop throughput (76-91 M instr/sec) is already well above any 8086-era machine's clock × emulation overhead headroom. Coming back to this is reasonable when:

- A specific machine surfaces a perf-related stutter or frame-drop traced to its CPU package.
- A new CPU port lands and the team wants a clean fp-from-day-one template (do Cpu8086 first as the reference).
- An idle window between machine ports presents itself.

Until then, this document is the snapshot. The benchmark file is committed; re-run it on any candidate machine before deciding.

## See also

- `DOCS\Architecture\intel8086-decoder-performance-research.md` — original 8086-specific perf research (QEMU TCG, 8086tiny, MartyPC, Box86/Box64, reenigne)
- `src\Core\RetroCore.CPU.Base\src\Perf\PerfHarness.cs` — shared harness with the new generic struct-runner overload
- `src\CPU\RetroCore.CPU.Intelx86\tests\Perf\Cpu8086PerfTests.cs` — fixed (low-noise) perf test template; copy this shape when adding perf tests to other CPUs
- `src\CPU\RetroCore.CPU.Intelx86\tests\Perf\DispatchPatternBenchmark.cs` — the head-to-head benchmark this doc reports
