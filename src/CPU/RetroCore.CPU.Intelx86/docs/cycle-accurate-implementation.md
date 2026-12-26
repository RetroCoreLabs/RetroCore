> ⚠️ **PARKED / SUPERSEDED (2026-06-25).** Cycle-EXACT (BIU) is not the active
> plan — see `cycle-timing-good-enough.md`. Kept for reference.

# Cycle-accurate 8088 — concrete implementation design

Companion to `cycle-accurate-design.md` (which holds the options + decision).
This file is the *how*: exact types, fields, the tick loop, the seam wiring,
and a worked cycle-by-cycle example. Grounded in the real existing code
(`Cpu8086.ExecuteOne`, `CpuState8086`, `MemoryAccess`).

Full path: `src\CPU\RetroCore.CPU.Intelx86\docs\cycle-accurate-implementation.md`

---

## 0. The one design insight that keeps this tractable

We do **NOT** rewrite the ~200 instruction handlers as micro-step lists. The
work splits into three pieces:

 1. **A BIU/queue/bus scheduler — written ONCE.** It times every bus transfer
    (T1–T4 + waits) AND runs the prefetch queue in the background on every
    clock. This is where the emergent queue interaction lives.
 2. **Per-opcode EU-clock + EA-clock metadata** — the *internal* (non-bus) EU
    execution cycles. This IS roughly a per-(opcode, addressing-mode) constant
    (Intel's tables), because the variable, history-dependent part is the queue,
    which (1) already handles. This is a small table, NOT a total-cycle table.
 3. **The existing handlers, reused unchanged**, because they already touch
    memory only through the `MemoryAccess` seam — and in cycle-accurate mode the
    seam routes through the BIU, so every bus op is timed automatically. The
    only new thing inside a handler is *where* it spends its EU cycles relative
    to its bus ops (see §6 — needed for per-cycle, not total-cycle, exactness).

Total cycles EMERGE from BIU(bus + prefetch) + EU(internal) + stalls. No static
total-cycle table — the Step-0 readout proved that can't work.

---

## 1. Where the state lives

`MemoryAccess` is `static` and every method takes `ref CpuState8086 s`. So the
BIU must be reachable from `CpuState8086`. We add ONE reference field:

```csharp
// CpuState8086 — new field, default null.
internal Biu8086? Biu;   // non-null only in cycle-accurate mode
```

 - **Fast path unchanged:** `Biu == null`. The seam does one predicted-not-taken
   null compare per access (a plain branch, not a `?.` chain) and falls through
   to today's code verbatim. The perf gate decides if that branch is free; the
   documented fallback if it ever isn't is the `#if CYCLE_ACCURATE` second
   package already noted in TODO item-8/optimisation-8 (a compile-time split,
   zero runtime cost).
 - **Cycle-accurate path:** `Biu` is one object allocated once per CPU when the
   mode is enabled (like `Translator`) — no per-instruction allocation.

`Cpu8086` gains:

```csharp
public bool CycleAccurate { get; }                 // set at construction
public BusCycleHandler? OnBusCycle { get; set; }   // named delegate, scheduler hook
```

`BusCycleHandler` is a purpose-built delegate (no `Action`, no `EventArgs`):

```csharp
/// Fired once per CPU clock in cycle-accurate mode so a machine scheduler can
/// advance devices in lock-step. Carries the cycle's external bus picture.
public delegate void BusCycleHandler(
    uint address, ushort data, MooBusStatusLike status, byte tState, bool ale);
```

---

## 2. The BIU object

```csharp
internal sealed class Biu8086
{
    // ── prefetch queue: fixed ring, capacity 4 (8088) or 6 (8086) ──
    private readonly byte[] _queue;     // length = capacity
    private int _qHead, _qTail, _qLen;
    private readonly int _capacity;

    // ── bus state machine ──
    internal enum BiuState : byte { Idle, Prefetch, Eu }
    private BiuState _state;
    private byte _tState;               // 0 Ti, 1 T1, 2 T2, 3 T3, 4 T4
    private int _transitionDelay;       // countdown for 3/2/1-cycle transitions, PFDLY

    // ── current transfer ──
    private uint _busAddress;
    private ushort _busData;
    private BusOp _busOp;               // CodeFetch / MemRead / MemWrite / IoRead / IoWrite / IntAck / None
    private int _waitStates;            // from READY; 0 in the SST corpora

    // ── EU request mailbox (set by the seam, serviced by the bus machine) ──
    private bool _euRequestPending;
    private BusOp _euOp;
    private uint _euAddress;
    private ushort _euData;
    private bool _euDone;

    // ── accounting ──
    internal long InstructionCycles;    // reset at BeginInstruction
    internal uint PrefetchIp;           // IP the BIU is fetching at (drives logical IP)
    private readonly Cpu8086 _cpu;      // for OnBusCycle + bus reads
}
```

Capacity, the only 8088↔8086 difference, is a constructor arg — mirrors
MartyPC composing variants by swapping the BIU.

### Methods

```csharp
internal void Tick();                          // advance exactly one CPU clock
internal byte FetchOpcodeByte(ref CpuState8086 s);   // EU pulls next code byte
internal byte ReadDataByte(ref CpuState8086 s, uint pa);
internal void WriteDataByte(ref CpuState8086 s, uint pa, byte v);
internal void SpendEu(ref CpuState8086 s, int euClocks);  // EU internal work
internal void Flush(ushort newIp);             // branch taken: empty queue + refill
internal void BeginInstruction(ref CpuState8086 s);
```

---

## 3. `Tick()` — the heart (one CPU clock)

Pseudocode of the 3-state machine (costs from the verified MartyPC model):

```
Tick():
    InstructionCycles++

    if _transitionDelay > 0:        // 3/2/1-cycle state transitions, PFDLY
        _transitionDelay--
        emitBusCycle(Ti/idle)
        return

    switch _state:
      Idle:
        if _euRequestPending:       _state=Eu;  _transitionDelay=1; startEuCycle()
        elif queueHasRoom():        _state=Prefetch; _transitionDelay=3; startFetch()
        else:                       emitBusCycle(Ti)         // truly idle
      Prefetch:
        advance T1->T2->T3->T4 of the code fetch
        at T3-of-last-byte:         // the decision point — immutable once taken
            if _euRequestPending:   schedule Prefetch->Eu (2-cyc abort)
            elif _qLen==capacity-1: nothing (will idle at T4)
            elif _qLen==3:          _transitionDelay += 3   // PFDLY
        at T4:  push fetched byte into queue; pick next state
      Eu:
        advance T1->T2->T3(+Tw)->T4 of the EU transfer
        at T4:  deliver _busData to mailbox; _euDone=true; pick next state
    emitBusCycle(currentPins)       // -> OnBusCycle, and records the CYCL row
```

`emitBusCycle` is what the harness compares against the captured `CYCL` row
(address latch, data bus, bus status, T-state, ALE on T1, queue-op when a byte
moved) and what `OnBusCycle` hands the device scheduler.

---

## 4. The seam wiring (MemoryAccess)

Only the top of each accessor changes; the existing body is the `else`:

```csharp
public static byte FetchInstruction(ref CpuState8086 s)
{
    if (s.Biu != null) return s.Biu.FetchOpcodeByte(ref s);   // NEW: from queue
    /* ...existing flat-bus / translator fetch unchanged... */
}

public static byte ReadByte(ref CpuState8086 s, ushort offset)
{
    if (s.Biu != null)
    {
        uint pa = ResolveLinear(ref s, offset);   // reuse the existing addr calc
        return s.Biu.ReadDataByte(ref s, pa);      // NEW: BIU bus cycle
    }
    /* ...existing unchanged... */
}
```

 - `FetchOpcodeByte` ticks the BIU until the queue has a byte, pops it, marks
   the queue-op (`First` if it's the first byte of this instruction, else
   `Subsequent`), and — crucially — IP advances by consuming from the queue, so
   in cycle-accurate mode IP tracks the captured value (the strong DoD signal).
 - `ReadDataByte`/`WriteDataByte` post an EU request to the mailbox and tick
   until `_euDone`. The prefetch abort / arbitration in `Tick()` gives the
   correct extra cycles automatically.
 - Word/dword helpers already decompose into byte accesses (see `MemoryAccess`
   today) — on the 8088 that *is* two bus cycles for a word, which is exactly
   right. The 8086 override (one cycle for an even-aligned word) is a BIU-level
   detail added in the 8086 step.

---

## 5. `ExecuteOne` in cycle-accurate mode

Minimal change — the dispatch body is identical; we bracket it:

```csharp
public int ExecuteOne()
{
    ref CpuState8086 s = ref _regs.State;
    if (s.Biu == null) return ExecuteOneFast(ref s);   // today's code, verbatim

    s.Biu.BeginInstruction(ref s);          // reset InstructionCycles
    // interrupt servicing (NMI/INTR) — same logic, but INTA goes through the BIU
    // prefix loop + dispatch: UNCHANGED. FetchInstruction now pulls from queue;
    // the handlers' MemoryAccess calls now route through the BIU.
    byte b = /* prefix loop, same as today */;
    s.CurrentOpcode = b;
    s.Biu.SpendEu(ref s, EuBaseClocks(b, eaMode));   // §6: per-opcode EU clocks
    _table.Primary[b](ref s);                          // same handler instances
    s.TotalInstructionsExecuted++;
    int cycles = (int)s.Biu.InstructionCycles;
    AccountInstruction(cycles);
    return cycles;                                     // exact T-state count
}
```

The fast path is split into `ExecuteOneFast` so the cycle-accurate branch is
taken once per instruction, not per memory access.

---

## 6. Where EU cycles go (total-cycle vs per-cycle)

`SpendEu(n)` ticks the BIU `n` times *without* a bus request — i.e. the EU is
doing internal work while the BIU prefetches in the background. Two fidelity
rungs:

 - **Total-cycle first:** one lumped `SpendEu(EuBaseClocks + EaClocks)` per
   instruction (the §5 sketch). Gets the total close because the dominant
   variable (queue stalls) is modelled by the BIU regardless of *where* the EU
   cycles land. This is the fast first signal.
 - **Per-cycle exact:** split the EU spend to the correct points *between* the
   handler's bus ops — e.g. `ADD [mem],reg` = spend EA-calc clocks → read bus
   cycle → spend ALU clocks → write bus cycle. This needs a few `SpendEu` calls
   placed inside the handler groups (reusing the ALU/flag bodies), because the
   background prefetch that happens during those EU cycles must occur at the
   right moment relative to the reads/writes. This is the "step-sequence lite"
   — far less than rewriting handlers, but more than a single lump.

`EuBaseClocks` + `EaClocks` come from Intel's tables to start, then are TUNED
against the `CYCL` oracle per opcode (the readout + `SSTEST_CYCLES=1`
comparison drives this).

---

## 7. Worked example — `ADD [BX], AL`  (opcode 0x00, ModR/M 0x07), queue starts full

8088, 4-byte queue pre-filled with `[00 07 ??] ` from prefetch. EU clocks:
ADD m,r = 16+EA, EA `[BX]` = 5.

```
EU action                         BIU/queue effect                      cyc
--------------------------------- ------------------------------------- ----
FetchOpcodeByte -> 0x00 (First)   pop queue; queue has a hole -> BIU      +1
                                  schedules a code fetch (Idle->PF, 3)
FetchOpcodeByte -> 0x07 (Subseq)  pop queue                               +1
SpendEu(EA=5): compute BX         BIU runs the code fetch T1..T4 in       +5
                                  the background, refilling the queue
ReadDataByte([BX])                EU request -> prefetch abort (2) +      +~6
                                  MemRead T1..T4
SpendEu(ALU=...): AL = AL+[BX]    background prefetch continues           +n
(no write — ADD r,m form writes;  WriteDataByte for the [mem],reg form    +~4
 [mem],reg writes back)           MemWrite T1..T4
--------------------------------- ------------------------------------- ----
InstructionCycles = emergent total; compare to CYCL total, then per-row.
```

The exact numbers fall out of the BIU; we tune `EuBaseClocks`/`EaClocks` and the
`SpendEu` placement until the `CYCL` comparison goes green for opcode 0x00, then
move to the next opcode — one at a time, test-first (repo standard §29).

---

## 8. Build / test wiring

 - New files: `src/CycleAccurate/Biu8086.cs`, `src/CycleAccurate/BusOp.cs`,
   `src/CycleAccurate/EuClockTables.cs` (metadata), `BusCycleHandler` delegate.
 - `CpuState8086`: one `Biu8086? Biu` field.
 - `MemoryAccess`: the `if (s.Biu != null)` guards.
 - `Cpu8086`: `CycleAccurate` ctor flag, `ExecuteOneFast` split, `OnBusCycle`.
 - Harness: `SSTEST_CYCLES=1` builds a cycle-accurate CPU, subscribes a recorder
   to `OnBusCycle`, runs the instruction, and compares the recorded rows to the
   parsed `CYCL` (total -> T-state seq -> per-row addr/data/status). Reported as
   a separate cycle pass/fail count alongside the existing register/mem gate.
 - The existing 717 unit tests + conformance run with `Biu == null` → untouched.

---

## 9. 80286 and 80386 — same seam, different BIU internals

The whole point of the §1–§5 design is that the **seam, the `MemoryAccess`
guards, the `ExecuteOne` bracketing, the `OnBusCycle` hook, and the harness
comparison are CPU-agnostic.** Only the BIU's *internals* (queue size + bus
state machine + EU clock tables) change per silicon level. So 286/386 reuse
everything except a different BIU implementation.

### 9.1 Make the BIU a small polymorphic family

`CpuState8086.Biu` becomes `BiuBase? Biu`, an abstract base with `virtual
Tick / FetchOpcodeByte / ReadDataByte / WriteDataByte / SpendEu / Flush`:

```
BiuBase (abstract)            // shared queue ring + mailbox + OnBusCycle plumbing
 ├─ Biu808x : BiuBase         // 8088 (cap 4) / 8086 (cap 6); T1–T4 machine
 ├─ Biu286  : BiuBase         // cap 6; 2-clock Ts/Tc machine + address pipelining
 └─ Biu386  : BiuBase         // cap 16/12; 2-clock pipelined machine, 16/32-bit data
```

Virtual dispatch on the BIU is acceptable here because the BIU is ONLY on the
opt-in *slow* path — the fast path has `Biu == null` and never makes a virtual
call. (This does NOT violate the "no ISystemBus subclass / no hot-path virtual"
rule: that rule governs the hot path; the cycle-accurate path is explicitly the
slow second path.) `Cpu8086` instantiates the right subclass from its
`CpuLevel` when `CycleAccurate` is enabled.

### 9.2 80286 — what differs, what we validate

 - **Bus cycle:** the 286 uses a **2-clock bus cycle** (an address/status phase
   `Ts` + a data phase `Tc`), with optional **address pipelining** (the next
   address is driven while the current cycle's data phase finishes) and wait
   states — NOT the 8088's 4-state T1–T4. `Biu286.Tick()` implements this Ts/Tc
   machine. The bus-status raw encoding is already mapped to the canonical enum
   in `MooReader.MapBusStatus` (286 case: 5 MEMR, 6 MEMW, 9 IOR, 10 IOW, 13 CODE).
 - **Queue:** 6 bytes (same depth as the 8086), but the prefetch unit's refill
   timing follows the 2-clock bus, not the 8088 rules.
 - **Real mode only** (the corpus + this core's scope).
 - **Honest validation target:** external bus behaviour — the **bus-cycle
   sequence and total T-state count** from `CYCL`. The 286 has **no QS0/QS1
   pins**, so `queue_op`/`queue_byte` are absent and the internal queue
   micro-state is **not observable and NOT gated** — exactly the same honesty as
   the IP/EIP exclusion. We infer the queue from the CODE fetches we see on the
   bus; we do not claim to match un-observable queue state.
 - EU clock tables: 286 real-mode timings (community/UniPCemu tables as a start),
   tuned against `CYCL` total then bus-sequence.

### 9.3 80386 — hardest; document the limits explicitly

 - **Bus cycle:** 2-clock pipelined cycle like the 286 but with a wider data
   path (16/32-bit) and deeper pipelining; `Biu386.Tick()` models it. Bus-status
   mapping already in `MapBusStatus` (386 case: 2 IOR, 3 IOW, 4 CODE, 5 HALT,
   6 MEMR, 7 MEMW).
 - **Queue:** 16-byte prefetch (12 on later steppings) — a bigger ring; the
   pipeline depth makes the queue/EU overlap more complex.
 - **Honest validation target:** **total cycle count + bus-cycle sequence** in
   real mode. **Full per-pin exactness may NOT be reachable** from this data
   because the pipeline/queue micro-state is not externally captured. The TODO
   and the milestone write-up will state precisely what matched (total cycles,
   bus order, T-state counts) and what did not (internal pipeline/queue timing).
   We will NOT describe the 386 as "cycle accurate" beyond what the `CYCL`
   comparison actually proves.

### 9.4 Shared, not re-done, across all three

 - `MooReader` CYCL parsing + per-CPU bus-status/queue-op decode — DONE (Step 0),
   already handles all three encodings.
 - `MooCycleReadout` — works on any corpus (`SSTEST_CYCLE_FOLDER=80286|80386`).
 - The `SSTEST_CYCLES=1` comparison path, `OnBusCycle`, the `Biu == null` fast
   path, the `MemoryAccess` guards, the `ExecuteOne` split — all written once,
   reused by every level.
 - Per-level work = one `BiuBase` subclass + one EU-clock table, validated in
   order 8088 → 8086 → 286 → 386 by decreasing certainty.
```
