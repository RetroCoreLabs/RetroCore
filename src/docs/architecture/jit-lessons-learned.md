# What the RISC-V JIT taught us, for the SPARC and PowerPC JITs

Written 2026-11-02, at the end of the RISC-V JIT work (steps J1 to J7b in
[riscv-jit-history.md](riscv-jit-history.md), once part of the plan). That record is the
step-by-step account with every number in context; the open work is in
[riscv-jit-plan.md](riscv-jit-plan.md); this document is the lessons pulled out of it, so the next JIT (SPARC, then PowerPC)
does not have to learn them again.

Every number here was measured on this project's own code, on one development machine (Intel Core
i7-12700, Windows x64, Release builds), mostly on the Debian RISC-V desktop boot. Where something
is a reading of a manual or of code and not a measurement, it says so.

---

## 1. The short version

1. **Measure before building, and build only what the measurement asks for.** Three of the ideas
   that looked obvious (IL blocks, guest registers in host registers, a lower hotness threshold)
   gave nothing or made it slower. The things that paid were found by counting and sampling.
2. **Write x86-64 directly, not IL.** IL blocks through the .NET compiler were slower than the
   interpreter on the real boot.
3. **Make blocks long.** A block per basic block (6.5 instructions) is too short; running on
   through direct branches inside one 4 KiB page gives 55 instructions on average.
4. **Never trap inside generated code.** Anything that can trap leaves the block first, at its own
   PC, and the interpreter runs it. That one rule keeps every trap exact for free.
5. **Keep the counters exact with a step budget.** The block is given "steps until the next device
   deadline" and leaves with the exact count. Device timing is the same with the JIT on or off.
6. **Find changed code by comparing the guest bytes on entry.** No write path has to be hooked;
   DMA, the debugger and loaders are covered by construction. It costs about 8% of the run, and
   that is accepted (the faster alternative fails silently when a write path forgets to report).
7. **Once blocks are fast, the cost moves to everything around them**: the block lookup, the
   return to C#, the exits, the chain entry checks. Most of the later gains came from there.
8. **The pacing clock can hide all of it.** The RISC-V machines declared a 10 MHz core, and the
   host paced them to that, so in the app they ran at 10 million instructions a second however
   fast the JIT was. Check what the machine declares before measuring in the app.
9. **Measurement on a shared machine lies.** Other test runs on the same box moved single runs by
   2x. Use counts (which do not depend on load) and sampled shares (which depend less) for
   decisions; take wall times only on a quiet machine, in alternating rounds.

## 2. Where we ended up (RISC-V)

| | Speed |
|---|---|
| Interpreter, one instruction at a time | 57.7 million instructions a second (first 2 billion boot instructions) |
| Decoded runs (straight lines decoded once, still one handler call each) | 95-135 million |
| JIT, first working version (J5-J6) | 334-346 million |
| JIT with chaining, fetch tables, own assembler (J7, J7b) | 418-456 million on the first 2 billion; 340 million on the first 8 billion |
| Desktop boot to the serial login prompt | JIT on 82-99 s, JIT off 191-214 s, the other emulator 49.2 s on the same images |

The gap to the other emulator is not closed. Part of it is a choice: **we keep `cycle`, `instret`
and the device timers exact at every instruction**, the other emulator by default reads the host's
clock for them. What is left of the gap is in section 7.

## 3. The shape that works

This is what was built and kept. A new CPU should start from this shape, not from a blank page.

### 3.1 The shared package (`RetroCore.CPU.Jit`)

Nothing in here knows RISC-V; it is what SPARC and PowerPC use as they are.

- **`ExecutableMemory`**: one memory section mapped twice, once read-write (where code is
  written) and once read-execute (where it runs). Windows: a pagefile-backed section. Linux: a
  `memfd_create` file mapped `MAP_SHARED` twice (`MFD_EXEC` asked for on kernels that need it).
  Code is only ever appended (`Write`), and emptied all at once (`Clear`). It never changes a
  page's protection, so there is no `VirtualProtect` per block. `NextAddress` says where the next
  write lands, `Patch` overwrites bytes already written (used for direct jumps, 3.6).
  Before the double mapping, two `VirtualProtect` calls per block were 3.5% of a sampled run.
- **`X64Assembler`**: our own x86-64 writer. It replaced Iced (MIT, 1.9 MB) in the shipped
  package; Iced is kept in the test projects to check every form our writer emits. Making a block
  went from 64-77 µs to 10-14 µs. Lessons:
  - Iced's block encoder cost about 200 ns per x86 instruction; most of a block's making time.
  - Reuse one assembler per CPU. A new one per block spent 2.8% of the run growing its lists.
  - Lay out jumps yourself: everything long first, then shorten what reaches.
  - Emit the manual's shortest forms; code size is time (3.8).
- **`X64Block`**: the frame every block is built in: entry (`Begin`), the chain entry other blocks
  jump to (`Head`/`ChainEntry`), exits that store PC and step count (`ExitTo`), same-page chaining
  (`ChainTo`), other-page chaining through the fetch table (`ChainToPage`), register-target
  chaining (`ChainIndirect`), and `Finish`.
- **`JitBlockCache`**: 65,536 sets of 4 ways, 64-byte entries, a set's 4 ways side by side in one
  pinned array (generated code reads it). Key: guest PC plus a mode word. Each entry keeps its
  hotness count, its code address and its chain entry address.
- **`JitPageTable`**: the inline page tables generated code uses for fetch, load and store.

Host registers by convention: the state pointer in r10, the step count in r11, the budget in r9;
rax, rcx, rdx, r8 scratch. Guest registers live in the state in memory (3.9 says why).

### 3.2 What a block is

- A region of **one 4 KiB guest page**. It starts where the hart entered and runs on through
  every direct branch and jump whose target is in the same page.
- It ends at: an indirect jump or return, a SYSTEM instruction (except the ones translated), a
  fence that must leave, a direct jump out of the page, the page end, and any instruction the
  translator has no code for.
- Measured over the first 2 billion boot instructions, by cutting the real instruction stream
  under different rules:

  | Rule | Mean block length | Instructions in blocks of 16+ |
  |---|---|---|
  | End at every branch and jump | 6.5 | 38.2% |
  | Run past branches not taken | 9.1 | 44.5% |
  | Run past direct branches and jumps inside the page | 55.3 | 94.0% |
  | As above, and follow direct jumps to other pages | 57.5 | 94.3% |
  | Inside the page, integer instructions only (no loads/stores) | 2.8 | 9.3% |
  | Inside the page, integer plus loads and stores | 49.0 | 92.8% |

  **Lesson:** the page rule is what makes blocks long. Following jumps across pages adds almost
  nothing. **Loads and stores must be in the first version**: integer code alone gives blocks of
  2.8 instructions, which cost more to enter than they save.

### 3.3 Exactness rules (the ones that cannot be bent)

These are the interpreter's guarantees, and the JIT keeps every one. Any new CPU starts by
writing its own list.

1. **Counters exact at every instruction.** Device time is the hart's cycle count.
2. **A block stops at the next device deadline.** C# passes the distance as a step budget; the
   block checks it at its start and at every backward branch, and leaves with the exact count.
3. **Interrupts taken at the same instruction.** No interrupt can become pending inside a block on
   a one-thread machine: a line only changes at a device deadline (the budget ends the block) or
   by a CSR write (which ends it or rechecks). So generated code does not poll an interrupt flag;
   C# checks before each call.
4. **Traps exact.** No trap is raised inside generated code. A load or store that misses the page
   table, a misaligned access across a page, every untranslated instruction: the block leaves
   *before* it with its PC, and the interpreter runs that one instruction and traps exactly.
5. **x0 is never written.**
6. **Any device access ends the block.** Device addresses are never in the inline page tables,
   so they always miss and leave.
7. **Changed code is seen**, by the hart, DMA, the debugger and loaders (3.5).
8. **The debugger is exact**: breakpoints, single step, watches, the tracer. The chain entry
   checks a stop byte, so a breakpoint set while code runs is seen at the next block.
9. **The JIT is optional.** Browser (WASM) and ARM64 hosts run the decoded runs. On/off is a
   command-line flag, an ini key and a help line.
10. **The handlers stay the semantics.** Every translated instruction has its own tests from the
    spec (riscv-tests, the arch tests), and the arch suite runs again with the JIT on at threshold
    1 so every test runs as generated code. Agreeing with the interpreter is a regression net,
    not proof.

### 3.4 Loads and stores through inline page tables

- One table per kind: fetch, load, store. Tag = virtual page plus the low address bits that must
  be zero; value = offset to the host RAM array.
- Filled by C# on a miss only: the page walk, the PMP check, the A and D bits as the walk sets
  them (a store entry only after a walk for writing, so D is set), and only for RAM.
- **One set of tables per privilege mode** (and per SUM/MXR/MPRV/MPP). With one shared set the
  tables were emptied 1.12 million times in 8 billion instructions, once for every system call:
  calls of generated code fell from 191 to 167 million when each mode got its own.
- Emptied on SATP writes, SFENCE.VMA, PMP writes, and when the RAM window closes.
- **Misaligned accesses inside one page are done in generated code.** The kernel's copy loop
  does them all the time; leaving for each one cost 1.2 million wasted calls in 2 billion.
- **Note a page in the table only when it is not already there.** 80.0 of 80.6 million notes were
  rewriting the same entry; checking first gave 312-332 → 332-352 million a second.
- **A hart reset must hook the tables to the new translation cache again.** The arch tests found
  that after a reset SFENCE.VMA no longer emptied them.

### 3.5 Changed code: byte compare on entry

Each block keeps a copy of the guest bytes it was made from, and compares them on entry (8 bytes
at a time, as imm64 compares in the chain entry). No writer has to tell the JIT anything.

- A sampled run put the chain entry checks (stop byte, page, guest bytes) at about 8% of the run.
- The alternative, a write counter per page that every write path bumps, would save at most
  that. Not built (decided 2026-11-02): a write path that forgot to count would run stale code
  with no error, and there are many write paths (stores, VirtIO DMA straight into the RAM array,
  the debugger, loaders).
- **SFENCE.VMA needs no block emptying**: a block is inside one page, and the compare is against
  whatever the PC translates to now.

### 3.6 Going from block to block

The order this was done in, and what each step gave:

| Step | Result |
|---|---|
| Every exit back to C# | 16 ns of C# per call; measured exit cost 3-4 ns predictable, 17-20 ns unpredictable |
| Same-page targets looked up in generated code | calls 72.2 → 36.1 million (2 billion), 348-361 → 363-378 million a second |
| Fetch table per mode, so other-page branches and JALR go on in generated code | calls 191 → 37-39 million (8 billion); 284 → 341-344 million a second |
| Direct jumps: a fixed-target exit is patched to `jmp rel32` to the target's chain entry | exits 21.9% → 14.6% of the time in generated code (7.8% → 4.6% of the run) |

Direct jumps, how and why it is safe:

- A fixed-target exit is written as a patch site: it stores its own address in the state and
  leaves with the target PC.
- The next lookup that finds code at that PC, under the same mode word and with no code clear in
  between, overwrites the site with a 5-byte `jmp` to the target's chain entry.
- **It never has to be undone**, because code pages are only appended to and emptied all at once,
  and the chain entry checks the guest bytes every time. A jump into a block whose bytes changed
  just leaves at its chain entry. Without "append only, clear all", every block dropped would
  have to find and undo the jumps into it.
- Keep the site from the exit until the next lookup **in every loop that does lookups** (here both
  `ExecuteBlock` and `ChainJitBlocks`): a call that spends its whole budget returns to the outer
  loop, and patching only in the inner one meant some sites were never patched (a test caught it).
- A code clear can happen *inside* the lookup that would patch (it makes a block, the pages are
  full). Compare the clear count from the exit with the clear count after the lookup.
- Exits through a register (JALR) keep their lookup.

### 3.7 Hotness and the cache

- A block is made after its start has been entered 1,000 times (a runtime option).
- **A lower threshold did not help**, measured three times on different days: at 300, 100, 50 and
  10 the run was the same or slower, even though not-hot lookups fell from 397 to 50 million. The
  extra blocks cost more to make and run than they save. Why exactly is not measured yet.
- **SATP is not in the key.** With it, every Linux process made its own copy of the kernel's
  blocks: 5.3 million restarts in 8 billion instructions. The byte compare and the run-time page
  tables already make a block independent of the address space.
- **Set layout matters.** With the 4 ways of a set 4 MiB apart in memory, the lookup and its
  byte compare were 20.5% of the samples; side by side, 17.4%, and generated code rose from 32.1%
  to 36.6%.
- **Code memory must be large enough to fill rarely.** 16 MiB filled 8 times in 8 billion
  instructions at about 3 KiB a block; it is 256 MiB now.

### 3.8 Code size is time

A block is about 3,800 bytes, about 84 bytes per guest instruction. About a third of the making
time and of the host instructions sit in the exits and the chain entry, not in the guest work.
Shortest instruction forms took it from 87 to 84 bytes. This is open (section 7).

### 3.9 Things the CPU's own C# must do for the JIT

- **Keep state the generated code reads as pinned bytes at fixed offsets.** The hart state holds
  references (the CSR file, the bus); generated code must never touch those fields.
- **Translate the system instructions that run often**, with an exit when they change the mode.
  The sstatus CSR ops (interrupts on and off) were 68.4 million of the lookups of blocks that
  translate nothing in 40 billion instructions; translated, with the block leaving through a
  recheck flag when SIE rises or SUM/MXR/FS change, that fell to 33.8 million.
- **Do misaligned stores into RAM straight in the RAM array**, not through the bus, or those pages
  never enter the store table (3.7 million wasted calls in 2 billion).

## 4. Tried and dropped (with the numbers, so nobody tries them blind again)

| Tried | Measured | Why dropped |
|---|---|---|
| IL per block through the .NET compiler, handlers called by name (J2) | 32.6 million a second against 88.6; compiling took 5.6 ms a block on real code, not the 0.1-0.4 ms a toy block took | Slower to make **and** to run |
| Chaining decoded runs in the interpreter | 88.0-94.8 against 98.7 | No gain |
| Counters once per run, no byte compare, last-page reuse for loads (three "ceilings": remove a cost on purpose, correct or not, to see the most it could give) | 90.0, 98.9, 93.1 against 98.7 | None of those costs was worth a design |
| Shrinking the interpreter's 18 KB inlined method to 2 KB | 97.5-102.3 against 98.7 | Kept for tidiness; at 4.4 host instructions per cycle the chain of dependent work was the limit, not the code |
| Guest registers in host registers (up to 8, rbx/rsi/rdi/rbp/r12-r15) | 2,975-3,032 million dependent ADDs a second against 2,890-3,055 | This host's store-to-load forwarding hides the memory round trip. **A different host could differ**: measure again on ARM64 |
| Two ways per set (131,072 × 2) | 6,800 fewer blocks in 8 billion, speed within noise | The set layout later went to 4 ways for other reasons |
| Larger cache, 262,144 sets (64 MiB) | lookups 652.6 → 613.1 million in 40 billion, about 1 s of 150 s | Under 1%, for 48 MiB more |
| Sorting a set so blocks with code come first | lookups 649.1 → 644.6 million | Too small for the code |
| 4,096-slot inline page tables instead of 1,024 | 345-351 against 343-348 | Within noise |
| Lower thresholds (300, 100, 50, 10) | Same or slower each time | See 3.7 |
| A per-page write counter instead of the byte compare | Not built | Saves at most ~8%; a missed write path runs stale code silently |
| Taking the per-call C# cost as the main target | Halving the calls saved 0.2 s (about 6 ns per return to C#) | The inference was wrong; measure before acting on a split |

## 5. How to measure (and the traps we hit)

### 5.1 The tools that worked

- **Counters in a throwaway build.** Count every exit by its reason, every lookup by its
  outcome, every table miss by its cause. Counts do not change with machine load, so they are the
  best basis for a decision when the machine is busy. Most real gains came from a count
  ("62% of calls end at JALR, 82% of those to code in another page").
- **Cutting the real instruction stream under several block rules** (3.2) before writing a
  translator. A tracer of the test's own, two minutes, and it decided the block shape.
- **A sampling profiler of our own** (`RiscVJitSamplingTests`): suspends the hart's thread at
  intervals, reads its instruction pointer, and sorts samples into C# methods and, inside the
  code pages, into block bodies, chain entry checks and exits (decoded with Iced).
- **Hardware counters** (xperf PMC sampling): host instructions and cycles per guest
  instruction. That told us the interpreter was at the core's limit (4.4 instructions per cycle)
  and no small change inside it could pay.
- **Ceilings** (section 4): remove one cost on purpose to see the most that removing it could
  give, before designing anything to remove it properly. Throwaway, never committed.
- **Micro-tests on small isolated cases** to get a cost per thing: the call into generated
  code (2.2 ns), an exit (3-4 ns predictable, 17-20 unpredictable), C# per call (16 ns), a
  decoded run entry (12 ns) and per instruction (3.2 ns).

### 5.2 Traps

- **.NET's sampling profiler cannot see generated code** called with `SuppressGCTransition`: it
  stops the thread only at the next safe point, so 85% of samples landed on the GC poll after
  the call. A throwaway build that calls *with* the GC transition gives a usable profile; or use
  our own sampler.
- **A code clear inside the sampling window** makes earlier samples decode as other code (the
  pages are written again from the start). Read the clear count while the thread is suspended,
  and drop the samples taken before the last clear.
- **A sample lands on the instruction after the slow one.** The most sampled instruction was
  the chain entry's first compare; the slow one was the jump into it through a register.
- **Micro-benchmarks lie about real code.** IL blocks were 0.7 ns per instruction on a toy loop
  and slower than the interpreter on the boot. The best-loop prototype was 19-28x; the first 2 billion boot
  instructions gained 3.4x (135 to 456 million a second) and the desktop boot to its login prompt
  about 2.2x (191-214 s to 82-99 s). Always confirm on the real workload.
- **The first 2 billion instructions are not the whole boot.** Over the first 2 billion a call
  ran about 50 guest instructions; over 8 billion, 37, and JALR to other pages dominated. Code
  space filled 8 times in the long run and never in the short one. Measure long runs too.
- **Machine load.** The same code ran the 3rd billion at 89.7 and 197.9 million a second under
  different loads. Single runs are worth nothing on a shared machine; alternate A/B rounds, and
  prefer counts and sampled shares.
- **Pacing.** The machine's declared clock caps the app (section 1, point 8). Headless tests ran
  unpaced and did not show it.
- **Build traps in a shared checkout**: two builds at once collide on shared `obj` files (build
  alone, then test with `--no-build`); test filters need the parentheses escaped
  (`JitThreshold\(1000\)`).

## 6. Correctness: what caught our bugs

- **Lockstep**: run the same guest with the JIT on and off, compare the whole CPU state after
  every block, over the first 2 billion boot instructions.
- **The arch tests with the threshold at 1**, so every test runs as generated code. They found
  the reset-unhooks-the-tables bug.
- **Small, exact unit tests of the shared pieces**: every assembler form against Iced; the
  executable memory (alignment, full, clear, patch out of range, protection read back from the
  OS); chaining tests that assert exact call, chain and patch counts.
- **Boot gates**: xv6 with `usertests`, Linux to its login prompt, with the JIT on and off.

Bugs we hit, each a class to watch for in the next JIT:

- A stale "last block made" reference used by the next patch (it pointed at a block that was
  never written). Clear such state on every early return.
- A patch point in only one of two loops (3.6).
- Tables not rehooked after reset (3.4).
- A code clear in the middle of an operation that held addresses into the code pages.

## 7. What is still open on RISC-V

Measured by sampling billions 9 to 28 of the desktop boot, after direct jumps:

- **Block lookup in C#** (`FindJitBlock`): about 15% of the run. Most lookups (365-398 million
  of 650 million in 40 billion instructions) find a start not yet hot; neither a bigger cache nor
  ordering the sets fixed that cheaply.
- **The hart's loop around the calls** (`ExecuteBlock`): about 14.5%.
- **Chain entry checks**: about 7.7%.
- **Block code size**: 3,800 bytes a block.
- **Why a lower threshold does not help.**
- **A quiet-machine timing** of the desktop boot to the login prompt against the other
  emulator's 49.2 s has not been taken since the last changes.

## 8. Carrying it to SPARC

Read from our SPARC CPU code (`RetroCore.CPU.SPARC`) and the SPARC V8 manual; **not
measured yet**. The J8 section of [riscv-jit-plan.md](riscv-jit-plan.md) has the step list.

What carries over unchanged: `ExecutableMemory`, `X64Assembler`, the block cache, the inline page
tables, the byte compare, the step-budget idea, direct jumps, the lockstep and arch-at-threshold-1
gates, all of section 5.

What is new, and what RISC-V teaches about each:

- **There are no decoded runs yet.** The RISC-V JIT stood on a decoded-run layer (`ExecuteBlock`)
  that already had the block shape, the byte copy and the step accounting. Build that layer first
  and measure it, as RISC-V did (95 → 135 million a second before any generated code).
- **The budget is cycles, not instructions.** Each instruction costs what the chip's timing
  model says (`SparcTiming.cs`), with a load-use interlock. Inside a block the static costs and
  load-use pairs are known when it is made, so the block can add a constant per segment. Find out
  first whether any cost depends on run-time values (multiply or divide by operand, cache);
  if one does, that instruction must add its cost at run time or end the block.
- **Delay slots and annul.** A block ends *after* the delay slot, and writes back both PC and
  nPC. The exit format in `X64Block` assumes one PC; it needs PC plus nPC. Annulled slots are
  charged one cycle. A branch whose delay slot is in the next page is a case to decide (end the
  block before the branch, or let the slot cross).
- **Register windows.** A windowed register is `RegFile[WindowBase + r - 8]`. WindowBase changes
  only at SAVE, RESTORE, traps, RETT and PSR writes, so a block reads it once at entry. End the
  block at each of those first; translate SAVE/RESTORE (with the overflow and underflow checks,
  which trap and so must leave first, rule 4) only if counts show they matter. Guest registers in
  memory (3.9) makes windows easy: it is one base register.
- **Condition codes.** RISC-V had none. SPARC sets icc on `...cc` instructions only. Keep them in
  the state; write them only where an instruction sets them. Later, a block can skip writing
  codes that are overwritten before any read, but that needs its own tests against the manual.
- **The MMU is behind an interface** (`ISparcMemoryPath`: Sun-4c MMU and the SRMMU) with an ASI on
  every access. The inline tables need a key that includes what changes a translation (context
  register, supervisor bit, ASI class), filled by the memory path on its own successful
  translations, emptied on every MMU change. One set of tables per mode, from the start (3.4).
- **Big endian.** Guest loads in generated code need a `bswap` (or `movbe`) on this host. The
  byte compare on entry compares raw bytes, so it is not affected.
- **Pacing.** Check the Sun machines' declared clock before timing in the app (section 1, point 8).

## 9. Carrying it to PowerPC

Read from our PowerPC CPU code (`RetroCore.CPU.PowerPC`, as committed on
2026-11-02) and the PowerPC architecture; **not measured**.

- **No MMU in our CPU yet.** `MemoryAccess` goes straight to the bus, although SDR1 and the BATs
  exist as registers. A JIT built now would have no page translation to cache. When the MMU is
  written, design it with the inline page tables in mind (a translate call that can fill a
  table entry on success), as section 3.4 describes.
- **The run loop is the simple one.** `ExecuteOne` checks a special-flags word (external
  interrupt, decrementer) before each instruction; `ExecuteMany` loops it on a cycle target. As
  with SPARC, build decoded runs first.
- **Fixed 4-byte instructions, no delay slots.** The RISC-V block shape (one page, run on through
  direct branches) fits as it is.
- **Branches through LR and CTR.** `blr` (return) and `bcctr` are the indirect jumps; RISC-V
  measured that indirect jumps and returns end 95% of page-shaped blocks, so `ChainIndirect` with
  the fetch table is needed early, not late. `bdnz` decrements CTR and branches: a direct branch
  with a side effect, translatable inside the block.
- **Condition register.** Eight 4-bit fields, set by compares and by `.` forms, and XER (SO, OV,
  CA). As with SPARC, keep them in the state and write only what each instruction sets.
- **The time base and decrementer** run from the CPU's count. They are device deadlines in our
  sense (rule 2): the decrementer reaching zero must end a block at the same instruction as the
  interpreter. Reading the time base (`mftb`) inside a block needs the exact count at that
  instruction, so either end the block at `mftb` or give the generated code the step count to
  add (RISC-V ends the block at every CSR read except the few translated).
- **Big endian** (and a little-endian mode bit on some models): loads in generated code need a
  byte swap; if the little-endian mode is supported, it belongs in the mode word of the block key.
- **`lwarx`/`stwcx.`** are the reservation pair, like RISC-V's `lr`/`sc`; RISC-V translated its
  atomics once counts showed 4.1 million exits for them in 8 billion.

## 10. A checklist for starting the next JIT

1. Check the machine's declared clock and how the host paces it.
2. Measure the interpreter: instructions a second on the real workload, a sampled profile, and
   host instructions per guest instruction.
3. Build decoded runs if the CPU has none, with the byte copy and exact step accounting. Measure.
4. Cut the real instruction stream under several block rules before writing a translator.
5. Write the CPU's exactness rules (section 3.3) down first.
6. Translate integer code **and** loads/stores together, with one set of inline tables per mode.
7. Gates for every step: the CPU's suite, the arch tests at threshold 1, lockstep on the boot,
   the boot gates with the JIT on and off.
8. Count exits by reason; take the biggest; repeat. Same-page chaining, then fetch tables and
   indirect chaining, then direct jumps.
9. Sample to see the split inside generated code once the counts flatten.
10. Write every try into the plan, kept or dropped, with its numbers.
