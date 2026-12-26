# Intel x86 Protected Mode — Architecture Overview

Full absolute path: `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Intelx86\docs\protected-mode.md`

This document describes the protected-mode subsystem of the
`RetroCore.CPU.Intelx86` NuGet package. It is the
authoritative reference for downstream consumers (machine packages,
porting agents) that need to wire a target machine for protected
mode. Real-mode behaviour is unchanged from the Phase 6/8 baseline
and is not covered here.

Phase C v2 completed 2026-05-19 with **714 tests passing** and
**zero SingleStepTests regressions**. The PE=0 hot path retains a
flat-bus shortcut, so real-mode targets pay no cost for the
protected-mode machinery.

---

## 1. Entry — flipping into protected mode

Protected mode is gated on **CR0.PE** (bit 0). Writing CR0 routes
through `Cpu8086.OnCr0Changed()`, which swaps the active
`IAddressTranslator` between `RealModeSegmenter` (PE=0) and
`ProtectedModeSegmenter` (PE=1). `LMSW` enforces "PE bit cannot
be cleared once set" — once protected mode is entered, only a CPU
reset returns to real mode.

Before flipping PE, the target machine's boot code must:
1. Load `CpuState.GdtrBase` / `GdtrLimit` via `LGDT` (or directly
   in test scaffolding). Limit is "size minus one" in bytes.
2. Optionally load `LdtrBase` / `LdtrLimit` if local descriptors
   are used (most targets use only the GDT).
3. Load `IdtrBase` / `IdtrLimit` via `LIDT` — required before any
   INT or fault can be delivered through the IDT.
4. Set up the initial GDT entries the boot code will need (at
   minimum a code segment for CS and a data segment for DS/SS).

After PE=1 is set, the first `JMP FAR` (or `RETF`) loads the
initial CS shadow from the GDT. Until that JMP, CS still holds
the real-mode shadow seeded at reset.

---

## 2. Segmentation — `Translation/SegmentLoader.cs` + `SegmentDescriptor.cs`

### 2.1 Shadow descriptor cache

Every segment register has a **shadow descriptor** cached on
`CpuState8086` alongside the visible 16-bit selector:

```
public uint   CsBase, DsBase, EsBase, SsBase, FsBase, GsBase;
public uint   CsLimit, ...;        // G-bit-expanded byte limit
public ushort CsAccess, ...;       // low byte = AccessByte, high byte = Flags nibble
```

The hot path (`ProtectedModeSegmenter.Translate`) reads only the
shadow — never the GDT — so address translation is O(1).

### 2.2 `SegmentDescriptor` — the parser

`Translation/SegmentDescriptor.cs` parses the 8-byte descriptor
format from Intel SDM Vol 3A §3.4.5. Public surface:

```csharp
public readonly struct SegmentDescriptor {
    public uint   Base;          // Linear base, full 32 bits
    public uint   Limit;         // G-bit-expanded byte limit
    public byte   AccessByte;    // P | DPL(2) | S | Type(4)
    public byte   Flags;         // G | D/B | L | AVL  (4 bits)

    public bool   Present;       // P bit
    public byte   Dpl;           // DPL bits
    public bool   IsCodeOrData;  // S bit
    public byte   Type;          // 4-bit Type field
    public bool   IsCode;
    public bool   IsData;
    public bool   Readable;
    public bool   Writable;
    public bool   Granular;      // G bit
    public bool   DefaultIs32Bit; // D bit (code) / B bit (stack)
    public bool   IsConforming;  // Phase C-13: code segments with type bit 2

    public static SegmentDescriptor Parse(ReadOnlySpan<byte> raw);
    public ushort PackAccess();      // encode into shadow cache
    public static void UnpackAccess(ushort packed, out byte access, out byte flags);
}
```

The struct is pure data — no CPU state, no allocations. The
parser is `[AggressiveInlining]` because it lives on the segment-
load hot path inside `SegmentLoader`.

### 2.3 `SegmentLoader.Load` — the canonical write path

Every segment-register write in the package goes through:

```csharp
SegmentLoader.Load(ref CpuState8086 cpu, int segIndex, ushort selector);
//                                       0=ES 1=CS 2=SS 3=DS 4=FS 5=GS
```

In real mode it synthesises a `selector<<4 / 0xFFFF / 0x93`
shadow. In protected mode it walks GDT (TI=0) or LDT (TI=1),
parses the 8-byte descriptor, and populates the shadow. The
following call sites are wired:

- `MOV seg, r/m` / `POP seg`
- `LDS / LES / LFS / LGS / LSS`
- Far `CALL` / `JMP` (direct + Group-5 indirect)
- Far `RET` / `IRET`
- INT delivery (real-mode IVT + protected-mode IDT gate target)
- Task switch save/load (Phase C-16)

**Invariant:** the segment property setters on `Intel8086Registers`
(`cpu.Registers.CS = …` etc.) write the selector DIRECTLY, NOT
through `SegmentLoader`. Routing them through the loader broke
test `Op8E_MovSregRm16_LoadsDs` — the SS-write path's interrupt-
inhibit interaction surprised the test. Use the direct setters
only when you have already populated the shadow by hand (test
scaffolding); use `SegmentLoader.Load` for everything else.

### 2.4 `DescriptorReader.TryRead` — read-only probe

`Translation/DescriptorReader.cs` returns a parsed descriptor
without writing any shadow. Used by `LAR / LSL / VERR / VERW /
ARPL / STR` and by the call-gate / task-switch dispatchers when
they need to inspect a target descriptor's DPL or conforming bit.

---

## 3. Address translation — `Translation/ProtectedModeSegmenter.cs`

The segmenter implements `IAddressTranslator`. The pipeline:

1. **Identify shadow.** `Translate(virt, kind, sideChannel=selector, …)`
   scans the six segment registers to find the one currently
   holding `selector`. Most ops hit DS or CS so the branch
   predictor handles this well.
2. **Present check.** `(access & 0x80) == 0` → fault.
3. **Limit check.** `virtualAddr > shadow.Limit` → fault.
4. **Linear address.** `linear = base + virtualAddr`.
5. **Paging.** If CR0.PG=0, linear is physical. If PG=1, walk.

### 3.1 Page walk

32-bit paging per Intel SDM Vol 3A §4.3. The walker handles:

- **4 KB pages** (default). 10-bit dir / 10-bit table / 12-bit
  offset; PDE.A and PTE.A set on every translation; PTE.D set
  on writes.
- **4 MB superpages** (Phase C-15). When `CR4.PSE` (bit 4) and
  `PDE.PS` (bit 7) are both set, the PDE itself supplies the
  4 MB page frame — no PTE walk.
- **Global pages** (Phase C-15). When `CR4.PGE` (bit 7) and the
  entry's G bit (PTE bit 8 / 4MB-PDE bit 9) are both set, the
  cached TLB entry survives `FlushScope.NonGlobal`.

### 3.2 Software TLB

One-entry TLB caches the last linear→physical mapping plus the
`_tlbPageMask`, `_tlbWritable`, `_tlbUserAccess`, and `_tlbGlobal`
flags. Invalidation paths:

| Trigger              | What flushes                              |
|----------------------|-------------------------------------------|
| MOV CR3, r           | All entries (via `Cpu8086.OnCr3Changed`)  |
| INVLPG [m]           | Only matching VA (via `InvalidatePage`)   |
| Task switch          | All entries (CR3 reload)                  |
| `FlushScope.All`     | Everything                                |
| `FlushScope.NonGlobal` | Everything except `_tlbGlobal == true` |

### 3.3 Fault delivery from translation

`MemoryAccess.RaiseDataFault` / `RaiseInstructionFault` bridge
`TranslationFault` values back to vector delivery:

| TranslationFault     | Vector            | Error code |
|----------------------|-------------------|------------|
| `PageFault`          | `#PF` (14)        | P/W-R/U-S/I-D bits per Intel SDM Vol 3A §4.7 |
| `WriteToReadOnly`    | `#PF` (14)        | Bit 0 P=1, bit 1 W=1                          |
| `ProtectionError`    | `#GP` (13)        | 0                                              |

CR2 is set to the faulting linear address before delivery.

---

## 4. Fault and interrupt delivery — `Instructions/InstructionsInterrupts.cs`

### 4.1 Vector constants

```csharp
internal const byte VectorInvalidOpcode     = 6;
internal const byte VectorDoubleFault       = 8;
internal const byte VectorInvalidTss        = 10;
internal const byte VectorSegmentNotPresent = 11;
internal const byte VectorStackFault        = 12;
internal const byte VectorGeneralProtection = 13;
internal const byte VectorPageFault         = 14;
```

### 4.2 `RaiseFault(ref cpu, vec, errorCode, hasErrorCode)`

The single entry point for CPU fault delivery. Behaviour:

- Increments `CpuState.FaultDepth`.
- Depth ≥ 2 → vector replaced with `#DF`, error code 0.
- Depth ≥ 3 → CPU `Halted` (silicon triple-fault → reset).
- If PE=1 and `IdtrLimit == 0` (no IDT wired — test fixtures) →
  log and return without incrementing depth. Production targets
  always wire an IDT.

`IRET` (and task return) decrements `FaultDepth` so back-to-back
fault/handler/fault cycles correctly distinguish "new fault
during handler" from "new fault after handler returned".

### 4.3 `RaiseInterrupt` overloads

```csharp
RaiseInterrupt(ref cpu, byte vector);                                  // INT 3, INT imm8, INTO
RaiseInterrupt(ref cpu, byte vector, ushort errorCode, bool hasEc);    // faults
RaiseSoftwareInterrupt(ref cpu, byte vector);                          // DPL-check variant
```

The PE=1 path resolves to `RaiseProtectedInterruptInternal`, which:

1. Reads the 8-byte gate at `IdtrBase + vec*8`.
2. Validates Present bit + gate type. Supported types:
   - `0x6` 16-bit interrupt gate
   - `0x7` 16-bit trap gate
   - `0xE` 32-bit interrupt gate
   - `0xF` 32-bit trap gate
   - `0x5` task gate (Phase C-16 — dispatches via `TaskSwitch.DispatchIdtTaskGate`)
3. For software INT (`RaiseSoftwareInterrupt`), enforces
   `gateDPL ≥ CPL`; failing this raises `#GP(vec*8 | 2)`.
4. Detects CPL transition by inspecting the target CS descriptor.
   Conforming target with `DPL ≤ CPL` (Phase C-13) → no CPL change.
   Non-conforming target with lower DPL → CPL drop:
   - Reads `SS<n>:SP<n>` from the TSS at `TrBase + 2 + n*4`
     (16-bit TSS form — see §6 for caveat).
   - Switches SS via `SegmentLoader.Load(SS, newSs)`.
   - Pushes old SS:(E)SP on the new stack.
5. Pushes FLAGS / CS / (E)IP. **Push width** is keyed off the
   **gate type bit 3**: 32-bit gates (`0xE` / `0xF`) push dwords;
   16-bit gates (`0x6` / `0x7`) push words. Error code (if
   `hasErrorCode`) follows.
6. Interrupt gates clear IF; trap gates preserve IF. Both clear TF.
7. Loads target CS via `SegmentLoader.Load` (Phase C-13: conforming
   target's loaded CS RPL = caller's CPL).

### 4.4 CPL guards on system instructions

`InstructionsSystem.RaiseGpIfCplNonZero` gates these on `CPL != 0`
in PE mode and raises `#GP(0)`:

- `LGDT` / `LIDT` / `LLDT` / `LTR`
- `CLTS`
- `MOV CR, r` / `MOV r, CR`
- `MOV DR, r` / `MOV r, DR`
- `INVLPG`

---

## 5. IRET — `Instructions/InstructionsControlFlow.cs`

Width and CPL-restore rules per Phase C-11 / C-12 / C-16:

1. **Phase C-16 short-circuit.** If PE=1 AND `EFLAGS.NT == 1`,
   dispatch as a task return via `TaskSwitch.TaskReturn`. The
   pop path is NOT taken — this is the IRET-NT semantic.
2. **Phase C-11 width.** Otherwise, if PE=1 AND CS.D bit is set
   (encoded as bit 2 of `CsAccess` high byte), pop 3 dwords
   (EIP / CS-as-dword / EFLAGS). Else pop 3 words.
3. **Phase C-12 CPL restore.** If the popped CS RPL is numerically
   greater than the current CPL, the handler is returning to a
   less-privileged ring: additionally pop SS:SP (or ESP:SS as
   dwords on 32-bit IRET) and switch SS via `SegmentLoader.Load`.
4. **FaultDepth--.** Always.

---

## 6. Task switching — `Translation/TaskSwitch.cs` (Phase C-16)

### 6.1 Triggers

| Trigger                  | Behaviour                                                                           |
|--------------------------|--------------------------------------------------------------------------------------|
| Far CALL through TSS desc | Set new TSS busy bit, write old TR into new TSS prev-link slot, set `EFLAGS.NT`.    |
| Far JMP through TSS desc  | Clear old TSS busy bit, no back-link, no NT.                                         |
| Far CALL/JMP through task gate (type 0x5) in GDT/LDT | Same as direct TSS, target = gate's selector field.    |
| INT via IDT task gate (type 0x5) | Call-like entry (back-link + NT).                                            |
| IRET when `EFLAGS.NT=1`  | Read prev-link from current TSS+0; clear current task's busy + NT; load linked task. |

`TaskSwitch.TryDispatchFar` returns `false` for non-TSS / non-
task-gate selectors so the regular code-segment load path runs.

### 6.2 Save/load surface

Phase C-16 v1 supports **32-bit TSS only** (descriptor type 0x9
available / 0xB busy). Layout per Intel SDM Vol 3A §7.2.1, 104
bytes. Saved fields:

```
EIP, EFLAGS, EAX/ECX/EDX/EBX/ESP/EBP/ESI/EDI, ES/CS/SS/DS/FS/GS, LDTR
```

CR3 is task-static (not saved by the outgoing task; loaded from
the incoming TSS via `OnCr3Changed` → TLB flush). Segment loads
go through `SegmentLoader.Load` so shadows populate from the
descriptor table. CR0.TS is set on every switch for lazy-FPU.

### 6.3 Faults

- 16-bit TSS (type 0x1 / 0x3) — `#GP(selector)`. Unsupported in v1.
- Non-TSS / non-task-gate descriptor — `TryDispatchFar` returns false.
- Present bit clear — `#NP(selector)`.
- TSS limit < 0x67 — `#TS(selector)`.
- CALL to a TSS that's already busy — `#GP(selector)`.

### 6.4 Inconsistency note — 16-bit vs 32-bit TSS layout

The CPL-transition path in `RaiseProtectedInterruptInternal`
reads `SS0:SP0` at `TrBase + 2/4` (16-bit TSS layout) regardless
of the TSS descriptor's actual type. The C-9 test fixtures
exploit this — they declare type-0x9 (32-bit) TSS descriptors
but seed SS0/SP0 at the 16-bit offsets. Phase C-16's hardware
task switch instead uses the canonical 32-bit layout (ESP0 at
offset 4, SS0 at offset 8). Targets that need the architectural
32-bit layout in the CPL-transition path will need a small
follow-up to align the two readers.

---

## 7. Wiring a machine for protected mode — checklist

1. Construct CPU at `CpuLevel.Intel80286` or higher (80386 for
   paging / 32-bit gates / hardware task switch).
2. Provide an `ISystemBus` with enough physical memory to host
   the GDT/LDT/IDT/TSS structures and page tables.
3. Boot code sets `GdtrBase`/`GdtrLimit`, `IdtrBase`/`IdtrLimit`,
   seeds at least one code descriptor and one data descriptor in
   the GDT, then writes `CR0 |= 1` (or calls `LMSW`) and follows
   with a far JMP to load CS from the GDT.
4. Optionally enable paging: build a page directory + tables,
   load CR3, set `CR0.PG`. Caller-provided CR0.WP enforces
   supervisor read-only.
5. Optionally enable 4 MB superpages (CR4.PSE) and/or global
   pages (CR4.PGE).
6. If the OS uses hardware task switching, load TR via `LTR` so
   the inter-privilege INT path can read the TSS for SS0/SP0.
7. Install the IDT — at minimum, gates for the fault vectors
   (#GP, #PF, #UD, #DF, #NP, #SS, #TS) so faults have somewhere
   to land. Without an IDT, faults log-and-continue (test mode).

---

## 8. Files at a glance

| File                                                                      | Phase  | Role                                                  |
|---------------------------------------------------------------------------|--------|-------------------------------------------------------|
| `src/CpuState.cs`                                                         | C-1    | Storage fields: CR0..CR4, GDTR/IDTR/LDTR/TR, DR0..DR7, 6× segment shadow descriptors, FaultDepth |
| `src/Translation/SegmentDescriptor.cs`                                     | C-3    | 8-byte descriptor parser                              |
| `src/Translation/SegmentLoader.cs`                                         | C-4    | Canonical segment-register-load path                  |
| `src/Translation/ProtectedModeSegmenter.cs`                                | C-5/5b/15 | `IAddressTranslator` impl: segment + paging + TLB  |
| `src/Translation/DescriptorReader.cs`                                      | C-6    | Read-only descriptor probe                            |
| `src/Translation/CallGate.cs`                                              | C-14   | Far CALL through call gate (16-bit + 32-bit)          |
| `src/Translation/TaskSwitch.cs`                                            | C-16   | Hardware task switching (32-bit TSS)                  |
| `src/Instructions/InstructionsInterrupts.cs`                               | C-7..C-16 | Fault + interrupt + task-gate delivery             |
| `src/Instructions/InstructionsControlFlow.cs` (`OpIret_CF`)                | C-11..C-16 | IRET width + CPL restore + NT short-circuit       |
| `src/Instructions/InstructionsSystem.cs`                                   | C-2/6/8 | SGDT/SIDT/LGDT/LIDT/SMSW/LMSW/CLTS/SLDT/LLDT/STR/LTR + CPL guards |
| `src/MemoryAccess.cs`                                                      | C-8    | Translator-fault → fault-vector bridge               |

## 9. Test inventory

| Suite                                                                                  | Phase  | Tests |
|----------------------------------------------------------------------------------------|--------|-------|
| `tests/Smoke/ProtectedModeStorageTests.cs`                                              | C-1    | 6     |
| `tests/Instructions/ProtectedModeStubsTests.cs`                                         | C-2    | 12    |
| `tests/Instructions/SegmentDescriptorTests.cs`                                          | C-3    | 10    |
| `tests/Instructions/SegmentLoaderTests.cs`                                              | C-4    | 8     |
| `tests/Instructions/ProtectedModeSegmenterTests.cs`                                     | C-5    | 8     |
| `tests/Instructions/PageWalkTests.cs`                                                   | C-5b   | 12    |
| `tests/Instructions/DescriptorAccessTests.cs`                                           | C-6    | 13    |
| `tests/Instructions/ProtectedModeInterruptTests.cs`                                     | C-7    | 7     |
| `tests/Instructions/FaultDeliveryTests.cs`                                              | C-8    | 10    |
| `tests/Instructions/CplTransitionTests.cs`                                              | C-9    | 7     |
| `tests/Instructions/Gate32PushTests.cs`                                                 | C-10   | 2     |
| `tests/Instructions/IretProtectedModeTests.cs`                                          | C-11/12 | 5    |
| `tests/Instructions/ConformingSegmentTests.cs`                                          | C-13   | 5     |
| `tests/Instructions/CallGateTests.cs`                                                   | C-14   | 5     |
| `tests/Instructions/PageWalkPsePgeTests.cs`                                             | C-15   | 6     |
| `tests/Instructions/TaskSwitchTests.cs`                                                 | C-16   | 9     |

Grand total: **714** passing (real-mode SST + Phase A/B + Phase C v1 + v2).
