# ND-5000 microcode CPU — where we are and what's next (2026-07-21)

Plain-English status. This replaces the old letter/number task codes (A1, C3, G1, O2…) with
tasks named for what they actually do. The older `PLAN-PHASES` / `ORACLE-VALIDATION-PLAN` /
`LOAD-AND-RUN-PLAN` docs still hold the detail; this is the human-readable overview.

---

## What this is

A software copy of the ND-5000 (SAMSON) processor that runs the **real** microcode from the
machine (the `MICRO-5800-B30` image), one micro-step at a time. It is the "ground truth" version:
whatever the real chip's microcode does, this does too, because it runs the same microcode.

There is also a **second, simpler** ND-500/5000 CPU in the project (`CpuND500`) that interprets
instructions directly (no microcode). It is believed to work well. The big idea (below) is to use
these two to check each other.

---

## What works today

- **Boots and runs.** Cold start through to the idle state, running the real microcode.
- **Talks to the ND-100 over the octobus.** It receives mailbox messages, copies memory blocks in
  both directions, answers correctly, and rings the doorbell — the whole copy family works and is
  byte-for-byte correct.
- **Loads and runs a program.** A "start" message loads a program's context and the CPU executes
  the loaded program. We even chained it: load the program *through* a real octobus copy, then run
  it.
- **Individual instructions work.** Add, subtract, multiply, divide, AND/OR/XOR, negate/clear,
  increment/decrement, compare/test, the branch/jump forms, moves and stores — all tested against
  the real microcode.
- **Just added:** the "load address" instruction step (works out an operand's address without
  reading its data).
- **Groundwork for the cross-check (below):** a way to snapshot the CPU's visible registers/flags,
  and a way to run exactly one instruction at a time.

## What another person is building right now (don't touch)

Another session is wiring up the **mailbox cross-check**: run the same octobus message through both
the real microcode and the simpler hand-written mailbox code, and compare. That's their work in the
shared code; their in-progress tests currently show the expected mismatches (their hand-written side
isn't finished). Our job is to stay out of their files.

---

## The big goal: make the two CPUs check each other

1. **Now:** use the simpler, trusted CPU (`CpuND500`) as an "answer key" to check the microcode CPU
   we are still building — run each instruction on both, compare every register and flag, and
   investigate any difference.
2. **Later:** once the microcode CPU is trusted, flip it around — use *it* as the answer key to
   check the simpler CPU, and to check real machine behaviour, and to back an external service that
   lets other tools validate their own ND-5000 instructions against it.

### How far we got on this

- **Done:** the shared "register + flag snapshot" and the "run one instruction" button — both on the
  microcode side, both tested.
- **Blocked:** the part that reads/writes the *simpler* CPU's registers and lines its status flags up
  with ours. It needs a project that can see both CPUs at once, and that link is tangled in the other
  person's unfinished work. We agreed to **wait for them to finish** before wiring it.

---

## Next possible tasks (pick one)

**A. Wait for the mailbox work to land, then build the cross-check.**
Once the other session commits, connect the two CPUs, line up the status flags, and start running
instructions through both to catch differences. This is the payoff task.

**B. Keep polishing individual instructions (no cross-check needed).**
Some microcode features still aren't built because the manual doesn't fully explain them (a bit-mask
feature and a string-operand feature). Honestly, these are exactly the kind of "looks right but might
be subtly wrong" features that the cross-check in task A is built to catch — so they're better done
*after* A, not before. Guessing them now would risk silently-wrong results.

**C. Small clean-ups we can do safely anytime.**
Tighten existing tests. One example surfaced today: a note claimed the **divide remainder** ends up
in a register called SC1 — I checked, and it does **not** (63 ÷ 8 should leave remainder 7, but that
register held 3). So the remainder lives somewhere else, or isn't kept. Finding where it really goes
is a self-contained tracing job worth doing.

---

## A fact we learned today (traced and confirmed, so nobody re-assumes it)

The integer **DIVIDE** instruction produces only the **quotient** (correct, well tested). It does
**not** keep a remainder at all — an old note claiming "remainder in SC1" was simply wrong. Proof:
dividing 1000 by 7 (quotient 142, remainder 6), the value 6 appears in **no** register; SC1 ends up
holding an intermediate (0x7FFFFFFF), not the remainder. (The 63÷8 case fooled an earlier check
because its quotient and remainder are both 7.)

Where a remainder actually comes from: the separate **MODULO** instruction (`IMODW` in the
microcode, entry 002550), which is a different opcode. So "check the divide remainder" was the wrong
task — the right follow-up, if we want it, is to run the MODULO instruction and confirm/lock the
remainder it produces. Nothing on the DIVIDE path needs a remainder assertion.
