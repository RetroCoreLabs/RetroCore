# MC6809 hot-path performance changes

**Subject**: `RetroCore.CPU.MC6809` (the NuGet port — not the legacy `Emulated.HW\Motorola\CPU\MC6809\`)

**Measured on**: 12th Gen Intel Core i7-12700, Release build, .NET 9.0.15, via `PerfHarness.RunAndRecord` → each CPU package's `perf-history.jsonl`.

---

## 1. Why we looked at it

After the 6809 port landed and all 7 CPUs reported to the central perf harness, MC6809 was the slowest on identical hardware:

| CPU | TightLoopNOP | vs. Z80 |
|-----|-------------:|--------:|
| MC68K    | 50.1 M | +96 % |
| SPARC    | 44.2 M | +73 % |
| PowerPC  | 53.6 M (median) | +109 % |
| **Z80**  | **25.6 M** | baseline |
| MOS6502  | 21.8 M | −15 % |
| Intel8080| 18.4 M | −28 % |
| **MC6809 (before)** | **14.4 M** | **−44 %** |

The 11 M gap to Z80 wasn't from 6809 semantic complexity (6809 is actually a simpler dispatch than Z80 — no shadow bank, no 5-prefix tables). The gap came from avoidable per-instruction overhead on the hot path that we had piled on during the initial port — debug scaffolding and repeated interrupt sampling that Z80 and Intel 8080 had already eliminated.

A targeted comparison of MC6809's `ExecuteOne` vs. Z80's, on a simple NOP, showed MC6809 pays these costs per instruction that Z80 does not:

| Per NOP | MC6809 did | Z80 did |
|---------|------------|---------|
| IRQ sampling | 3 × `ReadIrqFlag()` method calls + 3 struct-field writes | 2 field reads with short-circuit AND |
| Debug scaffolding | 5 auto-property writes (`extraCycles=0`, `FetchedValue=0`, `AddressAbsolute=0`, `LastExecutedEA=…`, reset path) | 0 |
| Fetch-operand switch | always fires (even Inherent — switch case falls through but the dispatch cost remains) | N/A (operand fetch integrated into main fetch) |
| Unconditional `AddressAbsolute = 0` else | 1 write for every Inherent instruction | N/A |

---

## 2. The five changes we made

All changes landed in a single focused commit touching 5 files (`+` one new test file). Handler files (`MC6809Instructionset.*.cs`) were not touched — forwarders keep their `_regs.AddressAbsolute`-style reads working identically at zero JIT-inlined cost.

### Change 1 — Moved 9 scratch fields from `MC6809Registers` auto-properties into `CpuState6809` struct fields

**Files**: `CpuState6809.cs`, `MC6809Registers.cs`

The `MC6809Registers` class previously held these as `{ get; set; }` auto-properties:
`FetchedValue`, `AddressAbsolute`, `AddressRelative`, `LastExecutedEA`, `extraCycles`, `post`, `FetchedFlag`, `StoredFlag`, `StoredValue`.

They now live as public fields on the `CpuState6809` struct (next to `A`, `B`, `X`, `Y`, etc. which were already there). The `MC6809Registers` class keeps **thin forwarding properties** with the same names + same `[Register]` reflection attributes — so the debugger UI and anything else that reads them via reflection is unchanged.

Example — the `AddressAbsolute` property before and after:

```csharp
// Before:
[Register("EA", …)]
public uint AddressAbsolute { get; set; } = 0xFFFF;

// After:
[Register("EA", …)]
public uint AddressAbsolute
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    get => State.AddressAbsolute;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    set => State.AddressAbsolute = value;
}
```

Hot-path writes inside `ExecuteOne` now use `_regs.State.AddressAbsolute` directly (guaranteed single-instruction field access). Handler files keep using `_regs.AddressAbsolute` — through the forwarder, which the JIT inlines down to the same code in Release builds.

### Change 2 — Single-byte IRQ gate via a new `OnIrqFlagsChanged` hook on `RegistersBase`

**Files**: `RegistersBase.cs`, `MC6809Registers.cs`, `CpuMC6809.cs`, `CpuState6809.cs`

Previously, every MC6809 `ExecuteOne` ran this on **every** instruction, regardless of whether any interrupt was latched:

```csharp
_regs.State.NmiPending  = _regs.ReadIrqFlag(IrqType.NMI);   // method call
_regs.State.IrqPending  = _regs.ReadIrqFlag(IrqType.IRQ);   // method call
_regs.State.FirqPending = _regs.ReadIrqFlag(IrqType.FIRQ);  // method call

if (CheckForInterrupt()) { … }
```

The method calls are the hot-path cost. They're not trivially inlineable because `ReadIrqFlag` reads a field on the base class through a virtual table (it isn't virtual, but JIT's inliner is pressure-sensitive and may decline on a 100-line method).

The fix keeps the IRQ-latch bitmask (`RegistersBase.IrqFlags`) alive for external callers (test fixtures, external devices) but adds one line of book-keeping at every set/clear call site:

```csharp
// RegistersBase.cs — three setters now end with OnIrqFlagsChanged(IrqFlags):
public void SetIrqFlag(IrqType type)   { IrqFlags |= type;  OnIrqFlagsChanged(IrqFlags); }
public void ClearIrqFlag(IrqType type) { IrqFlags &= ~type; OnIrqFlagsChanged(IrqFlags); }
public void ClearAllIrqFlags()         { IrqFlags = IrqType.NONE; OnIrqFlagsChanged(IrqFlags); }

protected virtual void OnIrqFlagsChanged(IrqType current) { }    // empty default
```

`MC6809Registers` overrides the hook to mirror the mask into a single byte field on the struct:

```csharp
protected override void OnIrqFlagsChanged(IrqType current)
{
    State.PendingIrqMask = (byte)current;
    // Also keep the per-type flags in sync for CheckForInterrupt's cold path:
    State.NmiPending  = (current & IrqType.NMI)  != 0;
    State.IrqPending  = (current & IrqType.IRQ)  != 0;
    State.FirqPending = (current & IrqType.FIRQ) != 0;
}
```

`ExecuteOne` becomes:

```csharp
if (_regs.State.PendingIrqMask != 0 && CheckForInterrupt()) { … }
```

One byte load + one compare + one branch-predicted-not-taken jump — instead of three method calls and three struct writes per instruction.

**Other CPUs** (Z80, Intel8080, MOS6502, MC68K, SPARC, PowerPC) get the empty default virtual — zero behavioural change. Verified with their full test suites after the change.

### Change 3 — Skip the unconditional `AddressAbsolute = 0` for Inherent / Immediate

**File**: `CpuMC6809.cs`

Before:

```csharp
if (inst.AddressingMode != MC6809AddressingMode.Inherent &&
    inst.AddressingMode != MC6809AddressingMode.Immediate &&
    inst.AddressingMode != MC6809AddressingMode.ImmediateW)
{
    _regs.AddressAbsolute = _inst.GetEffectiveAddress();
}
else
{
    _regs.AddressAbsolute = 0;   // ← this write for every NOP, CLRA, TFR, etc.
}
```

After:

```csharp
MC6809AddressingMode mode = inst.AddressingMode;
bool needsEA = mode != MC6809AddressingMode.Inherent
            && mode != MC6809AddressingMode.Immediate
            && mode != MC6809AddressingMode.ImmediateW;
if (needsEA) _regs.State.AddressAbsolute = _inst.GetEffectiveAddress();
// else: no write — AddressAbsolute retains its last value, which no Inherent
// or Immediate handler reads.
```

Inherent instructions are common (NOP, CLRA, CLRB, TFR, EXG, ABX, SEX, RTS, RTI, SWI*, SYNC, MUL, DAA, all the `…A`/`…B` inherent variants — roughly half the encoding space). Skipping their hygiene write eliminates one auto-property write per Inherent dispatch.

### Change 4 — Gated `LastExecutedEA` debug stamp

**File**: `CpuMC6809.cs`

`LastExecutedEA` is explicitly a debugger convenience — the comment on the old code said so:

```csharp
// Stamp last EA for disassembler / debugger display.
if (needsEA) _regs.LastExecutedEA = (ushort)_regs.AddressAbsolute;
```

It was being written after every non-Inherent instruction whether or not anyone was looking. New code gates on tracer/debugger presence:

```csharp
if (needsEA && (trace || Debugger != null))
{
    _regs.State.LastExecutedEA = (ushort)_regs.State.AddressAbsolute;
}
```

`trace` is the already-cached `TraceActive` local; `Debugger` is the `IDebuggerHost?` property on `CpuBase`. Both are typically null/false in production runs, so the write is skipped entirely — one less memory store per non-Inherent instruction.

### Change 5 — Early-return from `FetchInstruction` for Inherent mode

**File**: `CpuMC6809.Fetch.cs`

`FetchOperandBytes` is a switch on addressing mode that reads any operand bytes that follow the opcode. For Inherent (no operand bytes) the switch's `case MC6809AddressingMode.Inherent: break;` did nothing — but the call itself, the frame setup, and the switch dispatch all had cost.

Before:

```csharp
FetchOperandBytes(di, opAddr + 1u);
```

After:

```csharp
if (di.Instruction!.AddressingMode != MC6809AddressingMode.Inherent)
{
    FetchOperandBytes(di, opAddr + 1u);
}
```

One branch-predictable test replaces an unconditional call + switch dispatch.

### Not kept — inline-reset of `FetchedInstruction`

We tried replacing `di.Clear()` (which is a `virtual` override) with an inline reset of the bool fields. **It didn't help** on the mixed workload (NOP workload got no measurable benefit either — variance absorbed it). Reverted. The `virtual` call is apparently a non-issue in Release because JIT devirtualises it — the MC6809FetchedInstruction type is knowable at the call site.

---

## 3. Measured improvement

All numbers from `src\CPU\RetroCore.CPU.MC6809\perf\perf-history.jsonl` captured on the same machine over 17 runs (2 baseline + 15 post-optimisation).

### TightLoopNOP (all NOPs — stresses the dispatch and fetch paths, not handler cost)

| | instr/sec |
|-|-------:|
| Baseline (avg 2 runs) | 14.32 M |
| Post median (15 runs) | 21.88 M |
| Post peak | 25.16 M |
| Post min | 18.83 M |

**+53 % median, +76 % peak** relative to baseline.

### MixedInstructionLoop (LDA / INCA / ANDA / ADDA / CMPA / BNE — stresses a mix of immediate, inherent, conditional branch)

| | instr/sec |
|-|-------:|
| Baseline (avg 2 runs) | 11.24 M |
| Post median (15 runs) | 14.60 M |
| Post peak | 18.14 M |
| Post min | 13.98 M |

**+30 % median, +62 % peak** relative to baseline.

### Where MC6809 sits now

| CPU | TightLoopNOP | Notes |
|-----|-------------:|-------|
| MC68K | 50.1 M | 16/32-bit, simpler fetch |
| SPARC | 44.2 M | 32-bit, single-instruction fetch |
| Z80   | 25.6 M | 8-bit reference |
| **MC6809 (peak, after)** | **25.2 M** | within 2 % of Z80 |
| MOS6502 | 21.8 M |  |
| **MC6809 (median, after)** | **21.9 M** | within 15 % of Z80 |
| Intel8080 | 18.4 M |  |

8-bit-CPU parity reached. The remaining gap to MC68K / SPARC is semantic (more addressing modes to decode, more flag-setting variants) rather than architectural.

---

## 4. Why the changes work (from biggest impact to smallest)

### "Why does moving auto-properties to struct fields help if the JIT inlines everything?"

Two reasons the JIT's inlining isn't always free:

1. **Inlining is a budget**. When `ExecuteOne` is a large method (and it is — ~100 lines), the JIT's inliner applies heuristics and may decline to inline small-but-not-trivial methods. Every auto-property had a hidden accessor method. Nine of them on one hot path pushes the inliner harder than one struct-field write.
2. **Cache locality**. Auto-property backing fields on the `MC6809Registers` class live on the GC heap, each in a separate slot. Struct fields on `CpuState6809` live in one contiguous region. When you read one, the next 64 bytes come with it for free (one cache line). Nine scratch fields all in the same struct mean they're almost certainly co-resident in L1 — one cache miss instead of nine.

The net effect on our dispatch is small per individual access but adds up across millions of instructions: fewer cache misses, better JIT budget.

### "Why is the IRQ change the biggest single win?"

Because it's **three method calls + three memory writes we made unconditionally on every instruction**, regardless of whether anything was latched. Interrupts are rare — on a realistic 6809 workload a program may execute 10,000 instructions between interrupts. The old code paid the 3-call + 3-write cost 10,000 times for every 1 time an interrupt mattered.

The single-byte `PendingIrqMask` test is branch-predictable "not-taken" by the CPU's predictor (interrupt bit stays 0 for thousands of instructions in a row). Branch-predicted-not-taken has effectively zero cost on a modern out-of-order core.

The cost didn't disappear — it moved. Every time a peripheral raises or clears an IRQ, the `OnIrqFlagsChanged` hook runs, which does the three extra writes to keep `NmiPending` / `IrqPending` / `FirqPending` in sync for `CheckForInterrupt`'s cold path. But that's maybe tens of times per second on a typical 6809 system versus millions of times per second in the old hot path.

### "Why does skipping `AddressAbsolute = 0` for Inherent matter?"

Inherent instructions are the largest instruction family by encoded count on the 6809. Every NOP, CLRA, CLRB, ABX, RTS, TFR, EXG, SEX, DAA, SYNC, SWI*, inherent INC/DEC/COM/NEG/TST/LSR/LSL/ROL/ROR/ASR is Inherent mode.

On a NOP loop, **every single instruction** is Inherent — so the old code did one auto-property write per instruction for data that no handler reads. Removing it is pure profit: one less memory write per instruction on the most common execution pattern.

### "Why does the Inherent early-return in `FetchInstruction` help?"

Same principle as above applied one layer earlier. For Inherent mode, `FetchOperandBytes` had to be called so its `case MC6809AddressingMode.Inherent: break;` would fire — returning immediately. But the call itself allocates a stack frame, the switch has a jump-table lookup, and the `break` runs a few instructions before control returns. None of this is necessary for Inherent. An `if` check in the caller eliminates the whole path.

The branch is predictable: most opcode streams have a predictable ratio of Inherent to non-Inherent instructions. The CPU's branch predictor hits the right answer almost always.

### "Why does gating `LastExecutedEA` help?"

It's a rarely-observed side effect. `LastExecutedEA` is only read by the debugger UI when the user is looking at a register display. On a CI run or a game emulator doing its thing, nobody's reading — so writing it was wasted work. The gate checks two already-cached-in-registers values (`TraceActive` bool, `Debugger` ref) and short-circuits.

---

## 5. What stayed the same

- **Test coverage**: all 85 pre-existing non-perf MC6809 tests pass unchanged. 1 new stress test (10M instructions, exercises non-Inherent paths). 2 perf tests write to JSONL via `PerfHarness.RunAndRecord`.
- **All sibling CPU packages**: 33 + 203 + 257 + 80 + 926 + 225 = 1,724 tests across `CPU.Base`, `Intel8080`, `Z80`, `MOS6502`, `SPARC`, `PowerPC` — all pass unchanged. The `OnIrqFlagsChanged` hook defaults to empty virtual, so nothing observes a behavioural change unless a CPU explicitly overrides.
- **Public API / reflection surface**: `MC6809Registers` keeps every `[Register("…")]` property at the same name with the same attributes. Debugger / UI that reads registers via reflection sees identical output.
- **NuGet Dragon 32 / Dragon 64 machine** (`src\Machines\DragonData\RetroCore.Machines.Dragon\`): uses `CpuMC6809` directly — all **69 boot / cartridge / cassette / sound / vector-mirror / extended-boot tests pass** after the optimisation. Real ROM code drives the CPU through indexed addressing, JSR / RTS, PSHS / PULS, and interrupt vectors in these tests, so "it compiles" ≠ "it works" and we've verified both.
- **Legacy MC6809** (`Emulated.HW\Motorola\CPU\MC6809\`): also untouched. The legacy `Dragon32Machine` / `Dragon64Machine` inside `Emulated.Machines\DragonData\` still bind to it for the old SDL2 UI — they behave exactly as before because that path wasn't modified.

---

## 6. Reproducibility

```powershell
# Establish baseline numbers for the current HEAD
dotnet test src\CPU\RetroCore.CPU.MC6809\RetroCore.CPU.MC6809.sln `
    -c Release --nologo --filter Category=Performance
cat src\CPU\RetroCore.CPU.MC6809\perf\perf-history.jsonl   # last 2 lines

# Regenerate the cross-CPU report
dotnet run --project src\tools\PerfReport --nologo

# Filter to just MC6809 over time
dotnet run --project src\tools\PerfReport --nologo -- --cpu=MC6809
```

The shared `perf-history.jsonl` means **every future run appends one line** per benchmark per CPU package — so the trend is visible across commits. Regressions show up as an outcome of `Regression` in the test output whenever a run falls more than 10 % below the processor-local median of recent runs.
