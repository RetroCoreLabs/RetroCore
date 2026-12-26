> ⚠️ **PARKED / SUPERSEDED (2026-06-25).** The user chose the *good-enough*
> (MAME table-driven) model to keep hot-path overhead minimal. Cycle-EXACT
> (BIU + prefetch queue + per-cycle `CYCL` matching) is NOT the active plan.
> Authoritative plan: **`cycle-timing-good-enough.md`**. This doc is kept for
> reference only.

# Cycle-accurate Intel x86 core — architecture options

Status: DESIGN / DECISION PENDING (2026-06-25). Nothing implemented yet.
This document captures the architecture choices for adding an opt-in
cycle-accurate execution mode (8088 → 8086 → 80286 → 80386) validated
against the dbalsom/SingleStepTests MOO `CYCL` per-cycle bus traces.

Full path: `src\CPU\RetroCore.CPU.Intelx86\docs\cycle-accurate-design.md`

---

## 1. Why there is no single "cycles per opcode" number

The user's intuition is correct: on the 8088/8086 the retired cycle count for one
instruction is a FUNCTION of several inputs, not a constant. The dimensions:

 - Instruction identity (the EU's base execution clocks — e.g. `ADD r,r` = 3).
 - Addressing mode (the EA-calculation clocks — e.g. `[BX+SI+disp]` = 11,
   `[BX]` = 5, `[disp]` direct = 6; segment-override adds 2).
 - Operand width vs bus width. The 8088 has an 8-bit data bus, so a 16-bit
   memory access is TWO bus cycles; the 8086 does it in ONE when the address
   is even, TWO when odd (the "unaligned word" penalty).
 - Memory vs register operand (register operands skip the bus entirely).
 - Prefetch-queue state at the moment the EU needs the next byte: if the byte
   is already in the queue the EU continues; if not it STALLS until the BIU
   finishes a fetch. This is the emergent, history-dependent part.
 - Control transfers flush the queue, so the next instruction pays the full
   refill latency (the "branch penalty" is really a queue-empty stall).
 - Wait states (READY) — zero in the SST corpora, but the model must support them.

Because the queue interaction is emergent, **a static per-opcode (or even
per-opcode×addressing-mode) table cannot reproduce the captures.** Intel's
published clock counts assume a full queue and are only the EU half of the story.
The cycle count must EMERGE from simulating the BIU and EU sharing one bus.

---

## 2. The seam we already have

`src/MemoryAccess.cs` is the single choke point for ALL memory traffic:

 - Instruction bytes: `FetchInstruction` / `FetchByte` / `FetchWord`.
 - Data: `ReadByte` / `WriteByte` / `ReadWord` / `WriteWord` / `ReadDword` / `WriteDword`.

Every instruction handler (InstructionsArithmetic, ControlFlow, MulDiv, …)
reaches memory ONLY through these static methods. This is the lever: if those
methods, in cycle-accurate mode, route through a BIU (fetch = "pull from queue,
tick until available"; data = "request a bus cycle, tick T1..T4"), the existing
decode + ALU + flag logic is reused unchanged and stays the single source of truth.

---

## 3. Options

### Option A — Full tick-driven microarchitectural co-simulation (MartyPC-style)

The main loop advances ONE CPU clock per tick. Two cooperating state machines
share the bus:

 - **BIU**: owns the prefetch queue (ring buffer, 4 bytes 8088 / 6 bytes 8086)
   and the bus state machine (Ti idle, T1 address+ALE, T2, T3, optional Tw
   wait, T4 data). When the bus is free, the queue has room, and the EU has not
   requested a transfer, the BIU issues a CODE fetch. EU memory/IO requests
   preempt prefetch.
 - **EU**: executes the current instruction as a sequence of micro-steps, each
   with a defined clock cost. When it needs an instruction byte it consumes from
   the queue (stall = tick BIU until a byte arrives). When it needs data it asks
   the BIU for a bus cycle and ticks until T4 completes.

Total cycles emerge from the interleaving. Emits the exact per-cycle pin trace
the `CYCL` chunk records.

 - Pros: only model that can hit per-cycle pin-exactness + IP-from-queue (the
   strong DoD signal). Matches the oracle. Reusable shape across 8088→386.
 - Cons: most work. EU micro-step sequencing must be authored per instruction
   group (though the ALU/flag bodies are reused via the MemoryAccess seam).

### Option B — Intel-table EU cost + bolted-on queue correction (hybrid)

Compute EU clocks from Intel's tables + an EA-calculation table, then run a
lightweight queue model to ADD fetch-stall cycles.

 - Pros: least code; gets total-cycle "in the ballpark" fast.
 - Cons: additive correction cannot reproduce the emergent queue interaction —
   the task explicitly warns this "will NOT match dbalsom." Fails per-cycle and
   likely fails exact total-cycle on queue-sensitive sequences. Dead end for the
   stated DoD.

### Option C — Step-sequence sequencer over a shared bus scheduler

Like A, but instructions are expressed as a typed list of steps
(`FetchModRM`, `ReadEA`, `Alu`, `WriteEA`, `Branch`, …), each carrying its cost,
driven through one shared BIU/bus scheduler. This is essentially A made explicit
and data-driven.

 - Pros: same fidelity as A; the step list is auditable and testable; cleaner
   than ad-hoc tick code; the scheduler is written once.
 - Cons: needs the step vocabulary designed up front; still per-instruction
   authoring of the step lists.

---

## 4. Code-sharing sub-decision (orthogonal to A/B/C)

 1. **Shared core via the MemoryAccess seam (recommended).** Keep the existing
    fast `ExecuteOne` as default. Add a `CycleAccurate` mode flag on `Cpu8086`;
    in that mode the `MemoryAccess` fetch/read/write helpers route through the
    BIU. One copy of decode + ALU + flags; cycle behaviour layered underneath.
 2. **Separate cycle core.** A second execution path duplicating the handlers.
    Maximum freedom, but two sources of truth that WILL drift — rejected.

The fast path and the 717-test gate must not regress; the BIU code is only
touched when the mode flag is set, so the default hot path is untouched.

---

## 5. Recommendation

**Option C (step-sequence sequencer) + sharing model 1 (MemoryAccess seam),
built 8088-first.** It is the only family that reaches the DoD (per-cycle CYCL
match + IP-from-queue) while keeping a single source of truth for instruction
semantics and leaving the fast path untouched. Option A is the same engine with
less structure; C's explicit step lists pay off across four CPU variants and make
the cycle tests debuggable. Option B is rejected as a known dead end.

Build order, each its own milestone with an honest accuracy write-up:
 1. Step 0 — teach the harness to parse `CYCL` (286/386) and the 8088 JSON
    `cycles`+`queue`, and add an `SSTEST_CYCLES=1` comparison path (total cycles
    → T-state sequence → per-cycle bus/addr/data). THIS IS THE MEASUREMENT TOOL.
 2. 8088 BIU+queue+bus, validate to per-cycle match; drive IP from the queue.
 3. 8086 variant (16-bit bus, 6-byte queue, unaligned-word penalty).
 4. 80286 — T-state/bus-cycle accuracy; queue inferred from CODE fetches.
 5. 80386 — best-effort total-cycle + bus sequence; document the limits.

---

## 6. DECISION (2026-06-25, post web-research + Step-0 readout)

**Confirmed: Option C (step-sequence sequencer) + MemoryAccess-seam sharing,
8088-first, targeting per-cycle pin-exactness.** Rationale from the reference
research (all clean-room model-shape, no code copied):

 - MartyPC passes the 8088 V2 suite at **99.9997% cycle accuracy** — per-cycle
   exactness against this exact data is proven achievable, not speculative.
 - Reference model shape (MartyPC `biu.rs`/`queue.rs`/`cycle.rs` +
   "8088 Prefetch Algorithm" blog):
    - **BIU = 3-state machine**: `Idle`, `Prefetch` (code fetch), `Eu` (EU
      read/write). Transition costs: Idle↔Prefetch = 3, Prefetch↔Eu = 2
      ("prefetch abort"), Eu↔Idle = 1.
    - **Prefetch rule**: fetch when there is a 1-byte hole, but the decision is
      evaluated only at **T3 of the last byte** of the current transfer (and
      after FLUSH, and after a byte is read from a full/suspended queue);
      immutable once taken. **PFDLY = 3** extra cycles when queue length == 3 at
      T3 of an active fetch.
    - **Queue** = fixed ring buffer; capacity **4 bytes (8088) / 6 bytes (8086)**.
    - **Bus m-cycle** = T1, T2, T3, optional Tw (wait via READY), T4.
    - **Flush** (branch/jump): SUSPEND clears queue → Idle; FLUSH empties +
      starts Idle→Prefetch (3 cyc) before refetch — the "branch penalty".
 - 286/386 have **no QS0/QS1 pins**; MOO `queue_op` valid for 8088/8086 ONLY.
   For 286/386 validate external bus cycles + T-states; queue micro-state is
   unobservable and intentionally NOT gated (mirrors the IP-exclusion honesty).

### Tick API for the device scheduler (user requirement)

The cycle-accurate path must return ticks so a machine scheduler can advance
devices. Design:
 - `Cpu8086` gains a `CycleAccurate` mode flag (default off).
 - In that mode, the per-instruction execute returns the EXACT total T-state
   count consumed (one instruction-fetch boundary to the next).
 - An optional named-delegate hook (e.g. `OnBusCycle` / `OnTick`) lets a
   scheduler advance devices either coarsely (by the returned tick total) or
   finely (per bus cycle / per T-state). No `Action`/`EventArgs` — a purpose-
   built delegate per the repo standard.

### Step-0 evidence (this commit) — captured 80286 CYCL distributions

The new `MooCycleReadout` fixture reads the parsed `CYCL` traces back out:

 - `00` ADD r/m8,r8 : n=5000 min=12 max=26 mean=17.5 **distinct=15**
 - `01` ADD r/m16,r16: n=5000 min=12 max=55 mean=18.9 **distinct=22**
 - `90` NOP         : n=1000 min=12 max=12 mean=12.0 distinct=1
 - `EA` JMP far     : n=5000 min=24 max=47 mean=25.4 distinct=8

Proves (a) the parser round-trips real silicon data and (b) cycle count is a
function of addressing mode / operand width / queue state, not a per-opcode
constant — so a static table cannot work; the BIU+EU simulation is mandatory.

### Reference URLs (for the implementing agent)

 - MartyPC 8088 core: https://github.com/dbalsom/martypc/tree/main/crates/marty_core/src/cpu_808x
 - 8088 prefetch algorithm: https://martypc.blogspot.com/2023/08/the-8088-prefetch-algorithm.html
 - MOO format spec: https://github.com/dbalsom/moo/blob/main/doc/moo_format_v1.md
 - SingleStepTests/8088 (cycle columns): https://github.com/SingleStepTests/8088
 - reenigne prefetch: https://www.reenigne.org/crtc/prefetch.txt
 - Ken Shirriff prefetch circuitry: http://www.righto.com/2023/01/inside-8086-processors-instruction.html

---

## 7. Remaining open question

 - None blocking. Next concrete step is authoring the 8088 BIU/queue/bus
   scheduler (Idle/Prefetch/Eu + ring queue + T1–T4) and routing the
   MemoryAccess fetch/read/write helpers through it behind the CycleAccurate
   flag, then the `SSTEST_CYCLES=1` per-cycle comparison in the harness.
