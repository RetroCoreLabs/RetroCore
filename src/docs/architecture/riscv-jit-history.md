# RISC-V JIT: the record of steps J1 to J7b

What was measured, built, tried and dropped while the RISC-V JIT was made (2026-10-31 to
2026-11-02), moved here word for word from [riscv-jit-plan.md](riscv-jit-plan.md) when that plan
was cut down to outstanding work on 2026-11-04. Dates and "now" in the text are as they were
written. The lessons drawn from it are in [jit-lessons-learned.md](jit-lessons-learned.md).

---


## 1. Where we are (2026-10-31)

- The hart runs **decoded runs**: `CpuRiscV.ExecuteBlock` with `DecodedBlockCache`. A run is a
  straight line of instructions in one 4 KiB page, decoded once and kept by physical address with
  a copy of its bytes. Each instruction still calls its own handler.
- `RiscVBootSpeedTests` (first 2 billion instructions of the Debian desktop boot, Release, same
  machine load): 57.7 million instructions per second before the runs, 95.4 after; 91.8 with a
  debugger session attached, as the app runs.
- QEMU reaches xfdesktop in 59.6 s with one hart (measured 2026-10-30, not repeated). The app's
  desktop test shows its first full frame at 5 m 15 s, about 5.3 times that.

### Measured for the JIT (J1, 2026-10-31, Release)

- **Making a block** (`CpuRiscVJitCostTests`, 300 blocks each): building the IL and the first
  call, which compiles it, takes a median of 91 µs for 5 instructions, 263 µs for 20 and 418 µs
  for 32: about 13 µs per instruction.
- **Running a block** (same test, 20 integer instructions a million times, after a warm-up long
  enough for the runtime to finish optimising): the decoded run takes 4.6 to 5.2 ns per
  instruction; an IL block calling the handlers through their function pointers 2.1 ns; an IL
  block calling them by name, which lets the runtime inline them, 0.7 ns. The IL blocks did not
  count instructions yet, which favours them slightly.
- **How hot the runs are** (`RiscVBootSpeedTests`, first 2 billion instructions): 98.4% of all
  steps are taken inside decoded runs, 330 million run entries, about 6 steps each. Of the 22,107
  runs held after the cache's last refill, 842 were entered at least 1,000 times and took 95% of
  the entries; 156 took 84%; 41 took 59%. Compiling the 842 would cost about 0.13 s.
- **The whole boot averages about 10.5 ns per instruction**, against 5 ns for integer code: the
  loads and stores, through translation and PMP, are much of the rest. J4 is what reaches them.
- The cache decoded 426,000 runs and was emptied 5 times for being full; decodes are 0.13% of
  entries, so the refills cost little. Why so many runs are decoded again is not known yet.

### Measured on the boot itself (2026-10-31, Release, one run each, noise about ±5%)

Baseline: `DesktopBoot_FirstTwoBillionInstructions_Speed`, **98.7** million instructions per second.

| Tried | Result | Kept |
|---|---|---|
| J2: IL block per hot run, handlers called by name (compiled after 1,000 entries; 7,896 runs) | **32.6** against 88.6 the same day. Compiling took 44.6 s (5.6 ms per run, not the 0.1-0.4 ms J1 measured on small blocks), and running was slower as well: 33.8 s against 22.6 s | No. Not committed; the patch was not kept |
| Chaining: one call runs several runs in a row (4.53 per call, Run called 72.9 M times instead of 330 M) | 88.0, 94.8, 93.3 | No |
| Ceiling 1: counters and exit checks once per run, not per instruction | 90.0 | Throwaway |
| Ceiling 2: no byte compare on run entry | 98.9 | Throwaway |
| Ceiling 3: loads and stores reuse the last data page straight in the RAM array (no page walk, PMP or window check) | 93.1 | Throwaway |

A ceiling is a change that removes one cost on purpose, correct or not, to see the most that
removing it could give. All three gave nothing measurable, so none of those costs is worth a
design. The J1 micro-measurement (IL by name 0.7 ns against 4.6-5.2 ns per instruction) did not
carry over to the boot: on real code the compiled runs were slower.

The profile (dotnet-trace, sampled thread time) puts 50.4% of the time in `ExecuteBlock`, 18.6%
in `RiscVVirt.Run`, 4.8% in the byte compare and about 22% in the load and store handlers. The
runtime inlines the handlers into `ExecuteBlock`, so the profile cannot say which part of that 50%
costs what; chaining showed the 18.6% in `Run` was inlined work counted there, not the call.
### Hardware counters (2026-10-31, xperf PMC sampling plus the runtime's method-load events)

Per guest instruction over the 2 billion: **225 machine instructions, 51 cycles** (4.4 per cycle,
near this core's limit), 0.10 branch mispredicts (about 4% of the time), 0.03 last-level cache
misses. The hart is not waiting on anything; it does a long chain of dependent work per
instruction. Machine instructions by method: `ExecuteBlock` 45%, `PageTranslation.Translate` 7%,
`RiscVVirt.Run` 6%, the load and store handlers about 15%, `AccountInstruction` 3.5%, the byte
compare 2.7%.

A quarter of `ExecuteBlock`'s instructions were its prologue zeroing a 1,104-byte stack frame on
every run entry, because `ExecuteOne` (AggressiveInlining) was copied into it three times. Moving
those calls and `Decode` out of line cut the method from 18,126 to 2,198 bytes and the frame to
120 bytes; the speed did not change (97.5, 102.3, 98.7 against 98.7), as 4.4 instructions per
cycle predicts. Kept, because it is the same behaviour in less code.

Every cost removable inside the interpreter has now been measured without a gain. What is left is
the dependent chain itself: load the decoded op, call the handler, read and write the hart state
in memory, next op. Only generated code that keeps guest registers in host registers shortens it.

### Generated x86-64 code (2026-10-31, `CpuRiscVNativeCodeTests`, Release)

Hand-written x86-64 for the J1 test run (ADDI, ADD, SLLI, XOR, 20 instructions and a jump back),
written with Iced (MIT, NuGet `Iced` 1.21.0, test project only) into pages made execute-read,
called through an unmanaged function pointer. The four guest registers stay in host registers for
the block. Each result is checked against the decoded run.

| Measured | Result |
|---|---|
| One call into generated code | 2.21 ns (2.53 with the GC transition), against 1.69 ns for the managed function-pointer call a decoded run makes per handler |
| The run, per instruction | decoded 4.36 ns; generated, one call per pass 0.12 ns (36x); every pass in one call 0.09 ns (48x) |
| Writing one block | Iced assembles the 21 instructions in a median of 37.5 us (J2: 5.6 ms through the .NET compiler); a new executable page 11.1 us |

This is the best case: integer instructions only, no loads or stores, no traps, no interrupt or
deadline checks. It shows the call into generated code and the cost of writing it are no obstacle.
It does not show the gain on the boot, where about half the time is loads and stores that generated
code would have to check against the translation cache inline. The hart state holds references
(the CSR file, the bus), so generated code reaches it as pinned bytes and must never touch those
fields. The call, the executable pages and the code writer do not depend on the guest CPU; only
the translator would be per CPU (SPARC, ARM, 68K the same way).

**The boot's hottest loop** (`BootLoop_DecodedRun_AgainstGeneratedCode`): the two hottest decoded
runs of the first 2 billion boot instructions (listed by `RiscVBootSpeedTests` through
`CpuRiscV.GetHottestDecodedRuns`) are one loop, a multi-word multiply with carries at physical
0x806AB45E: 23 instructions with two loads. The test runs the same 23 words in S-mode with Sv39 and
PMP on. The generated code keeps 11 guest registers in host registers, checks each load inline
against a 256-entry table of page to host offset (a miss or a misaligned address leaves with the
exact PC and step count; the C# side fills the entry and single-steps to the loop head), checks a
step budget every iteration and is called with 500, as the machine hands out about 526 per run.
Registers and step counts are the same both ways.

| Run | Decoded runs | Generated code | Gain |
|---|---|---|---|
| 1 | 13.23 ns per instruction | 0.69 | 19.3x |
| 2 | 12.56 | 0.66 | 19.0x |
| 3 | 9.20 | 0.33 | 28.0x |

27,080 table misses per 46 million instructions. What this does not cover yet:

- It is the best loop of the boot: long, in one page, no stores. Many hot runs are one or a few
  instructions between branches (four of the eight hottest), where a block only pays if it
  reaches across branches.
- Stores need the D bit set before the table may hold the page for writing, and a store into a
  page holding generated code must drop that code. The decoded runs' byte compare on entry would
  cost the same per entry as it does now.
- The table here is filled knowing every page maps to itself; a real fill is a page walk plus the
  PMP check, on a miss only.
- How much of the whole boot is in long blocks is measured below.

### Block lengths over the whole boot (2026-10-31, `RiscVBlockCoverageTests`, Release)

A tracer of the test's own sees every one of the first 2 billion boot instructions (decoded runs
are off while a tracer is attached) and cuts the stream into blocks under four rules. All four end
at an indirect jump, a SYSTEM instruction (CSR access, ECALL, xRET, WFI, SFENCE.VMA), FENCE.I, a
trap and an interrupt; A, B and C also end where code runs off its 4 KiB page. The step budget is
not modelled. The tracer saw 1,999,999,052 of the 2,000,000,000; the rest are interrupt entries
and WFI waits, which the CPU counts without a trace call. 1 min 53 s.

| Rule | Blocks | Mean length | In blocks of 16+ | 64+ | 256+ | 1024+ |
|---|---|---|---|---|---|---|
| A: ends at every branch and jump | 309.2 M | 6.5 | 38.2% | 15.6% | 7.2% | 0.1% |
| B: runs past a branch not taken | 220.1 M | 9.1 | 44.5% | 17.9% | 7.3% | 0.1% |
| C: runs past direct branches and jumps inside the page | 36.1 M | 55.3 | 94.0% | 77.8% | 32.7% | 19.7% |
| D: as C, and chains direct jumps to other pages | 34.8 M | 57.5 | 94.3% | 78.4% | 33.6% | 20.1% |

What ends the blocks under rule C: indirect jumps 47.7%, returns (`jalr x0, 0(ra)`) 47.2%, SYSTEM
instructions 1.4%, direct jumps to another page 3.1%, running off the page 0.6%; traps and
interrupts almost never (877 and 469). Instruction mix: 263.8 M conditional branches, 10.4 M
direct jumps, 17.2 M indirect jumps, 17.0 M returns, 0.5 M SYSTEM instructions.

What this says:

- A block per basic block (rule A, which is about what the decoded runs are) is too short: 6.5
  instructions, so the cost of entering and leaving would eat most of the gain.
- A block that keeps going through direct branches inside its page (rule C) holds 94% of all
  instructions in blocks of 16 or more and 78% in blocks of 64 or more. Chaining to other pages
  (rule D) adds almost nothing.
- 95% of the 36 million exits under rule C are indirect jumps and returns. How those are handled
  (back to the C# side each time, or a lookup of the target inside the generated code) decides the
  exit count, and it is the next thing to design and measure.
- An estimate, not a measurement: at the 0.33 to 0.69 ns per instruction measured on the hot loop
  and an exit cost not yet measured (call it 10 to 20 ns, from the 2.2 ns call plus a block
  lookup), the 2 billion instructions would take about 1.4 s plus 0.4 to 0.7 s for exits, against
  about 21 s now. That leaves out loads and stores that miss the inline table, stores at all, the
  SYSTEM instructions run by the interpreter, and the cost of writing the blocks. The exit cost is
  now measured, below.

### What leaving a block costs (2026-10-31, `BlockExit_ReturnToCSharp_AgainstLookupInGeneratedCode`, Release)

64 blocks of real RISC-V code, each W instructions of ALU work, a counter, and six instructions
that pick the next block and JALR to it, run 500,000 blocks three ways: the decoded runs; one
generated function per block that goes back to C# at every JALR (C# checks mip & mie, looks the
target up in an 8192-entry table of guest PC to host address and calls the next block); and
generated blocks that keep the guest registers in host registers from block to block, read the
hart's trap-pending byte at each block start, and look the JALR target up in the same table
themselves, going back to C# only when the 500-step budget runs out. S-mode, Sv39 and PMP on.
Registers, PC and step count are the same all three ways. The next block is either the following
one in a fixed cycle (the host predicts the jump) or picked from the top bits of an LCG (it
cannot). From blocks of 16 and of 56 instructions the time splits into a cost per instruction and a
cost per exit. Three runs:

| ns per block exit | Predictable jump | Unpredictable jump |
|---|---|---|
| Back to C# at every JALR | 3.4 / 4.3 / 3.2 | 19.9 / 17.7 / 17.3 |
| Target looked up in generated code | -0.1 / 0.4 / 0.2 (no measurable cost) | 13.7 / 9.3 / 8.5 |

Per block of 56 instructions, predictable: decoded runs 231 to 291 ns, back to C# 9.1 to 11.8,
looked up in generated code 6.1 to 7.8. The work itself runs at 0.06 to 0.21 ns per instruction in
generated code against 3.8 to 4.9 in the decoded runs. In the third run the decoded runs' short
block came out slower than the long one (296 against 231 ns, the first case the test measures);
its split is left out.

What this says:

- Most of an exit is the host mispredicting the jump, whichever way it is made: 3 to 4 ns
  predictable against 17 to 20 unpredictable going back to C#. Looking the target up in the
  generated code saves about 3 to 4 ns predictable and 6 to 9 ns unpredictable.
- With 36 million exits over the 2 billion boot instructions, exits cost between 0.1 s (all
  predictable, looked up in the code) and 0.7 s (all unpredictable, back to C#), against about
  21 s for the whole run now. How predictable the boot's returns and indirect jumps are on the
  host is not measured.
- Going back to C# at every exit is good enough for a first JIT; the lookup in the generated code
  is a later step, worth about 0.1 to 0.3 s per 2 billion instructions.

### How far integer code alone reaches (2026-10-31, `RiscVBlockCoverageTests`, Release)

Two more rules on the same 2 billion boot instructions, both as rule C but also ending before any
instruction a step does not translate: E before everything except RV64I, M, their C forms,
branches and jumps (what J4 translates); F lets integer loads and stores through as well (what J5
adds). Loads are 20.5% of all instructions and stores 13.8%.

| Rule | Mean length | In blocks of 16+ |
|---|---|---|
| E: integer code, branches and jumps (J4) | 2.80 | 9.3% |
| F: as E, plus integer loads and stores (J5) | 48.95 | 92.8% |

So J4 alone cannot make the boot faster: a block of 2.8 instructions costs more to enter and leave
than it saves. J5 follows straight away, and the boot is measured after J5, not after J4.

## 2. How QEMU does it

Read in the QEMU 11.1 source as a description of the approach, not as code to copy (it is GPL).

- **Blocks.** Guest code is cut into blocks that end at every branch and jump, every CSR
  instruction (reads too), MRET, SRET, FENCE.I, WFI, ECALL, EBREAK, the page end, or 512
  instructions. SFENCE.VMA does not end a block. Only a block's first instruction may cross a page.
- **Lookup.** A small per-hart table by virtual PC, then a global table by physical PC plus a
  flags word: privilege, which address translation applies (U, S, S with SUM, M), FP state, XLEN,
  misa. A satp write never drops a block; it only empties the virtual-PC table and the TLB.
- **Changed code.** Pages that hold compiled code are marked by physical address; a store to such
  a page takes the slow path and drops the blocks on it. FENCE.I only ends the block. A store into
  the block that is running does not stop it.
- **Memory access.** Inline TLB compare in the generated code; any flag sends it to a helper.
  A fault leaves the block, and the exact guest PC is found again from a per-block table that maps
  host code positions to guest instructions. A device access is only allowed as the last
  instruction of a block; otherwise that instruction is run again in a block of its own.
- **Interrupts** are checked only at block entry, through one flag word.
- **Counters.** Without `-icount`, `cycle` and `instret` read the host's time stamp counter, not
  instruction counts. QEMU's speed comes partly from not keeping them exact. **We keep them exact**:
  the machine's devices take their time from the hart's cycle count.
- **Chaining.** A block jumps straight to the next one only inside the same page.

## 3. Rules every step keeps

These are what the decoded runs already do, and the JIT must not lose any of them.

1. **Counters exact at every instruction**: mcycle, minstret, TotalCycles. Device time is the
   cycle count, so a timer read inside a block must see the same value as one step at a time.
2. **A block stops at the next device deadline**, so every deadline is seen after the same
   instruction as with single steps.
3. **Interrupts are taken at the same instruction as now**: before a block, and a block ends when
   `mip & mie` changes or after any instruction that can change what is takeable (CSR, xRET, WFI,
   traps).
4. **Traps exact**: mepc, mtval and minstret as with one step; the trapping instruction does not
   retire.
5. **x0 is reset after every instruction.**
6. **Any device access ends the block** (a device may raise a line, reset the machine or power it
   off). RAM reached through the inline page table (J5) is not a device access.
7. **Changed code is seen**: by the hart, by VirtIO DMA (which writes the RAM array directly), by
   the debugger and by loaders. xv6 has no FENCE.I in its kernel, so FENCE.I alone is not enough.
8. **The debugger is exact**: breakpoints, stepping (`Run(1)`), register watches, the tracer and
   Sdtrig execute triggers.
9. **The JIT is optional.** The browser build is WASM AOT and has no JIT; the decoded runs work
   there. The switch is a runtime option, so it gets a command-line flag, an ini key and a help line.
10. **The handlers stay the semantics** until a step below says otherwise: no instruction is written
    a second time without its own spec-derived tests (riscv-tests, arch-test), not only a
    comparison with the interpreter.

## 4. The design

Built from the measurements in section 1. Built so far (J3 to J5): the block cache with its byte
copy, code pages on Windows x64, exact step counting, translated integer code, branches and
jumps with guest registers in memory, and integer loads and stores through the inline page tables
described below (`JitMemoryTables`, on the shared `JitPageTable`). The lockstep harness is `RiscVJitLockstepTests` in the
machine's tests; it is not in the shared package yet.

### What a block is

- **A region of one 4 KiB page.** It starts at the PC where the hart entered it, and runs on
  through every direct branch and jump whose target is in the same page (rule C of the block
  lengths: 55 instructions on average over the boot, 94% of instructions in blocks of 16 or
  more). It ends at an indirect jump or return, a SYSTEM instruction, FENCE.I, a direct jump out
  of the page, the page end, and any instruction the translator has no code for. Rule D
  (chaining to other pages) added almost nothing, so it is not planned.
- **Exits in the same page go on in the generated code** (built 2026-11-01): a branch, JAL or
  the end of the walk to a PC in the same page looks the block there up in the cache's pinned
  slot array and jumps to its chain entry, which compares its guest bytes in the page and checks
  the debugger's stop first. Every other exit goes back to C#, which checks for an interrupt,
  finds the next block and calls it (3 to 4 ns predictable, 17 to 20 ns not).
- **Found by virtual PC plus a context key**: privilege, the mstatus bits that change
  translation (SUM, MXR, MPRV and MPP), FS, XLEN. SATP was in the key at first and was taken out
  on 2026-11-01 (see "Long runs" under J6): the byte compare on entry and the run-time page tables
  already make a block independent of the address space, and every address space now shares it.
- **Changed code is caught as the decoded runs catch it**: each block keeps a copy of the guest
  bytes it was made from, compared with RAM on entry (decided 2026-10-31, section 7). A block of
  55 instructions compares about 200 bytes per entry against about 24 for a decoded run; whether
  that is still free is measured in J4, and if it is not, the alternative becomes a written plan
  item, not a shortcut.
- **Only hot code is translated**: a page region is made after its start PC has been entered a set
  number of times (first guess 1,000, a runtime option). Writing one costs about 37.5 µs per 21
  instructions with Iced plus 11 µs per new code page; the 842 hottest decoded runs of the boot
  would cost about 0.1 s.

### What the generated code does

- **Guest registers in host registers** for the whole block, loaded on entry and written back at
  every exit. x0 is never written.
- **Exact steps**: the C# side passes the distance to the next device deadline as the step budget,
  as `ExecuteBlock` gets it now. The block checks it at its start and at every backward branch,
  and leaves with the exact PC and the exact number of instructions run. C# adds them to minstret,
  mcycle and TotalCycles, so every counter is exact at every exit; no CSR can be read inside a
  block, because a CSR instruction ends it.
- **No trap is raised inside generated code.** Anything that can trap leaves the block before
  that instruction runs, with its PC, and C# runs it through `ExecuteOne`, which traps exactly as
  now (mepc, mtval, minstret). In practice: a load or store that misses the page table, a
  misaligned access, and every instruction the translator has no code for.
- **No interrupt can become pending inside a block.** The machine is one thread; a line changes only
  in a device (at a deadline, where the budget ends the block) or through a CSR write (which ends
  it). So the generated code does not check an interrupt flag; C# checks mip and mie before each
  call. The exit-cost prototype read the trap-pending byte per block; this design drops that.
- **Loads and stores through an inline page table** (J5): one table for reads and one for writes,
  tag = virtual page plus the low address bits that must be zero, value = host address offset.
  Filled by C# on a miss: the page walk, the PMP check, the A and D bits as the walk sets them
  (a write entry only after a walk for writing, so D is set), and only for RAM in the open RAM
  window. Emptied on a SATP write, SFENCE.VMA, a privilege change, a change of SUM, MXR or MPRV, a
  PMP write, and when the RAM window closes (the debugger closes it while it watches memory). A
  device address is never in the table, so a device access always misses and leaves the block.

### What is shared between CPUs, and what is not

Shared, in one package that every CPU with a JIT uses:

- code memory: read-write pages made execute-read before the first call, with
  FlushInstructionCache on Windows and mmap and mprotect on Linux;
- the x86-64 back end through Iced: the call into a block, saving and restoring host registers,
  guest-register load and write-back, exit stubs that store PC and the step count, the
  step-budget check, and the inline page-table load and store;
- the block cache: the key, the hotness count, the byte copy and its compare, emptying;
- the C# loop: call, add the counters, run the instruction that left, check interrupts;
- a lockstep test harness: run the same guest with the JIT on and off and compare the whole CPU
  state after every block.

Per CPU: decoding guest instructions and writing their x86-64 through the shared pieces, the
context key, which instructions end a block, and the page-table fill (the CPU's own MMU and
protection). What each CPU brings that the shared part must allow for, from their manuals:

- **SPARC**: register windows (SAVE and RESTORE change which registers the names mean; they can
  end the block at first), condition codes, branch delay slots and annulled branches.
- **68K**: instructions of 2 to 22 bytes, the X N Z V C flags, 24-bit addressing on the 68000,
  the 68030 MMU.
- **ARM**: a condition on nearly every instruction, the flags, Thumb.

No shared intermediate form between the decoder and the back end at first: each translator writes
x86-64 through the shared pieces, as the prototypes did. Whether a shared form pays is decided when
the second CPU is started, with both in front of us.

## 5. Steps

Each step ends with: the CPU suite, the 918 arch tests (and again with the JIT on and the
threshold at 1, so every test runs as generated code), xv6 boot and `usertests`, the Linux gates,
the Debian desktop test in the app, `RiscVBootSpeedTests` before and after, and the lockstep test
over the first 2 billion boot instructions. Lockstep agreement is the regression net, not proof:
every instruction the translator writes code for gets its own tests from the spec (riscv-tests,
arch-test), and nothing is called finished because it matches the interpreter.

### J6 — Where the time goes now, then the next instructions by measured share

Now (2026-11-01, `RiscVBootSpeedTests`, JIT on, Release, three runs): 346.1, 333.9 and 344.8
million instructions per second, about 5.9 s for the first 2 billion boot instructions, in 76.5
million block calls (about 24 instructions a call). With the JIT off, 134 to 135 million a second
the same hour. The Linux image boots to its login prompt in 9.3 s with the JIT on, 19.5 to 19.8 s
off (measured before the three changes below).

**`JitThreshold` stays at 1,000** (measured 2026-11-01, two runs each): 300 gave 298 and 253
million a second, 100 gave 264 and 270, 1,000 gave 304; the Linux boot to its prompt took 9.5,
10.4 and 11.7 s at 1,000, 300 and 100. A lower threshold pays only once making a block costs less
(about 115 µs a block now, mostly in the assembler).

**Calls to generated code that run nothing** (2026-11-01, throwaway counters, first 2 billion
desktop-boot instructions; 8.1 million of the 84 million calls):

- 3.7 million had a step budget smaller than the block, so its first segment did not fit (1.5
  million of them with 4 steps or fewer left). Such a block is no longer called
  (`JitBlock.FirstSegment`): 81.0 million calls instead of 84.7, within the noise in speed.
- 1.2 million were the kernel's copy loop at its misaligned doubleword loads and stores; generated
  code now makes a misaligned access inside one page itself (307-310 million a second, from
  290-292).
- 3.7 million were stores to two pages the same copy loop fills with misaligned doublewords: the
  hart wrote a misaligned store's bytes through the bus, so those pages never entered the store
  table. It now writes them straight in the RAM array and notes the page (334-346 million a
  second, from 304-320).
- What is left, 0.67 million: 443,000 loads and 225,000 stores whose page is not in the table,
  and 5,500 accesses that run into the next page. The tables were emptied 8,534 times
  (privilege 5,868, MPP 3,086, SUM 2,648, satp 6; more than one at once is counted in each), and
  240,000 entries were pushed out by another page in the same slot. The pages that miss most
  (76,000 and 68,000 times) are not split by cause yet. Split by what happened to the page:
  335,500 pushed out by another page in the same slot, 188,600 emptied by a clear, 146,500
  never noted (mostly the first touch of 43,700 pages; 35,000 on page 0xFFFFFFC60001D and 6,400
  on the page at virtual address 0x10000000, which is the UART's address on this machine; an
  access there that reaches the UART goes through the bus, so leaving the block is right). 4,096 slots per table
  instead of 1,024 made no measurable difference (345-351 million a second against 343-348).
- Of 80.6 million table notes by the hart, 80.0 million wrote back a page that was already
  there. A note now looks the page up first and returns when it is there with the same RAM
  offset: 312-332 million a second before, 332-352 after.

**What the time is, measured 2026-11-01** (throwaway timestamps around each part, about 18 ns per
reading taken off; before the fetch-page and cache-size changes, 9.2 s in all):

- the generated code itself: about 1.0 to 1.4 s for 1.77 billion instructions, under 1 ns each;
- the block lookup in C# (slot, key, byte compare): about 1.5 s;
- making blocks: 0.7 s; the page-table check (`JitMemoryTables.Current`): close to 0;
- the rest, about 6 s, is outside `EnterJitBlock`: `RiscVVirt.Run` with its deadline sums and
  checks once per call, `ExecuteBlock`'s checks, and the decoded runs and single steps.

The sampled-thread-time profile cannot split this: the call into generated code skips the GC
switch, so the sampler can stop the thread only at the safe point after the call returns, and
85% of all samples land on `PollGC` under `EnterJitBlock` whatever ran before it.

That split pointed at the per-call cost in C# as the larger target; halving the calls (below)
saved only about 0.2 s, so it was not. In this order:

- **What the decoded runs still run with the JIT on** (2026-11-01, first 2 billion desktop-boot
  instructions): 159 million instructions (8%) in 21.3 million decoded-run entries, against 1.84
  billion in generated code; 0.5 million single steps. FENCE (2.07 million run starts) and the
  RV64 Zbb instructions (orc.b 0.83, clz 0.42, ctz 0.12, rev8 0.11 million) are translated now:
  72.2 million calls instead of 76.5, 351-357 million a second against 343-352. Left among the
  run starts: lr.d and sc.d (0.29 million together), and many starts that are plain
  instructions, most of them where a block had too little budget for its first segment or is not
  hot yet.
- **The 0.67 million calls left that run nothing** are about 1% of the calls; a larger table did
  not help, and separate tables per privilege would keep at most the 188,600 emptied by clears.
  Worth doing only after the larger costs below.

- **Fewer returns to C#, the rest.** Measured 2026-11-01 (throwaway counters, first 2 billion
  desktop-boot instructions): 68.6 million of the 72.2 million calls came from the hart's loop
  going on from one block to the next (`ChainJitBlocks`), 42.3 million to the same page and 26.4
  million to another; that loop stopped 2.4 million times at a start with no code yet, 1.8
  million at a block that ran nothing, 0.3 million at the end of the budget. The same-page ones
  now go on in the generated code: 36.1 million calls, and 362.6-378.1 million a second against
  348.5-361.4. Halving the calls saved about 0.2 s, so one return to C# and back costs about
  6 ns. (That the rest of the time was in the generated code was an inference; the timers below
  show it is not.) Left:
  - **To another page** (26.4 million): the next page's place in RAM is not known in the
    generated code. It needs a fetch table like the load and store tables (filled where
    `CodeAddress` succeeds, emptied with them), and the chain entry then checks the bytes there.
  - **JALR** (J7): the target is known only at run time; same-page targets could take the same
    lookup with the slot computed from the target.
- **Making blocks costs less.** Measured 2026-11-01 (throwaway timers, first 2 billion
  desktop-boot instructions, about 5,900 blocks): translating took 870-968 ms, 679 ms of it in
  Iced's block encoder (3.4 million x86 instructions, about 200 ns each); writing the code took
  31 ms. `X64Code` now encodes each instruction once with Iced's plain encoder and lays the jumps
  out itself (short where the target is in reach with every jump long, else long): translating
  410-435 ms, and 368.4-383.9 million a second against 334.5-337.0 for the build before, three
  rounds each. Left: the code is 73 bytes per guest instruction (about 14 x86 instructions), and
  107 million instructions still run as decoded runs at starts with no code yet. A lower
  threshold does not win them back (same day, three rounds each): 1,000 entries 369.5-384.6
  million a second (5,900 blocks), 300 entries 366.0-378.6 (13,200 blocks), 100 entries
  334.9-341.6 (28,900 blocks). The threshold stays at 1,000.
  Later the same day a sampled profile of an 8-billion run put 3.5% of the time in writing
  the code (two `VirtualProtect` calls per block) and 2.8% in copying, mostly Iced's
  instruction list growing from nothing in a new assembler for every block. The code pages are
  now one section mapped twice (written read-write, run execute-read) and the hart keeps one
  assembler: on the first 2 billion, making blocks 518 ms before, 405 ms after (one profile
  each), and no speed change the A/B could show (446.9 million a second before, 438.8 after,
  five rounds each, single runs 417.7 to 453.4).
- **Where the time goes** (measured 2026-11-01, first 2 billion desktop-boot instructions, about
  5.2 s): throwaway timers around the call into generated code (15.6 ns per timestamp taken off)
  put about 1.3 s in generated code for 1.85 billion instructions; making blocks 0.45 s; outside
  `ExecuteBlock` about 0.3 s; the other 3.1 s in the hart's C# between and around the calls and
  in the decoded runs (150 million instructions in 17.8 million runs). In isolation (a guest
  loop of two blocks in two pages, every jump back to C#): 16 ns of C# per call to generated
  code, a decoded run 12 ns to enter and 3.2 ns per instruction, which accounts for about 1.3 of
  the 3.1 s. A profile that places the generated code right needs the call made with the GC
  transition (`delegate* unmanaged` without `SuppressGCTransition`, a throwaway build): the
  sampler stops a thread in cooperative mode only at its next safe point, the poll after the next
  call. With it, from 4 s into an 8-billion run: 53% in `RunJitBlock` (the generated code), 16%
  in `ExecuteBlock`'s own loop and about 9% in the handlers it calls, 5% in `FindJitBlock`, 8%
  making blocks (of which writing the code, copying and zeroing are more than the layout).
- **Long runs are not the first 2 billion.** Over the first 8 billion desktop-boot instructions
  (228.4 million a second) the cache made 47,500 blocks and was emptied 8 times (the 16 MiB of
  code pages filled), and 1.48 billion instructions ran outside generated code. A block was
  keyed by SATP as well as by PC and mode, against the lookup above, and Linux gives every process
  its own SATP: 5.3 million starts over for another address space, 14,934 of them dropping a
  block's code. With SATP out of the key (nothing in a block depends on it; see `FindJitBlock`),
  262,144 slots and 64 MiB of code: 263.2-275.5 million a second, 38,000-39,000 blocks, one
  emptying, 7.15 billion instructions in generated code. Left: 1.5 million starts over for
  another PC in the slot (direct-mapped, every 512 KiB); 1,048,576 slots halve that and ran
  279.1 for 64 MiB of table, so a set-associative cache was tried next (below). The code space
  fills once in 8 billion instructions because a block is about 3 KiB.
- **Two ways per set: fewer blocks, no gain.** Tried 2026-11-01: the same 262,144 entries as
  131,072 sets of two, the way not used last replaced (one bit per set, also set by the chain
  exits, which check both ways). On the first 8 billion desktop-boot instructions it made 31,900
  blocks instead of 38,700, and ran 290.9, 294.5 and 292.5 million a second against 289.3, 292.4,
  292.1 and 292.8 with one slot per PC (a fifth two-way run, 235.3, was slowed by another
  program). On the first 2 billion: 418.3-436.0 against 426.3-446.9. At the measured cost of
  making a block (0.45 s for 5,900) the 6,800 blocks saved are about 0.5 s of 27 s, about 2%;
  that did not show, and what the second compare on every lookup and chain exit costs was not
  measured on its own. Not committed, and the patch was not kept. Making blocks
  is not where the long run loses most of its time.
- **Why a call to generated code ends, over the first 8 billion** (measured 2026-11-01, throwaway
  build in which every exit writes its kind to the state; 191.5 million calls, 7.16 billion
  instructions in generated code, 0.77 billion in decoded runs):
  - JALR: 118.0 million (62%). Of 118.4 million counted by target in a second run: 96.8 million
    to a block in another page that has code, 13.9 million to one in the same page that has code,
    7.7 million to a start with no code yet; 88.4 million in the kernel's addresses.
  - A load or store whose page was not in the table: 34.8 million (18%). The one pair of tables
    was emptied 1.12 million times, 487,000 for a privilege change, 647,000 for SUM, MXR, MPRV or
    MPP, 1,057 for satp: every system call and every user-memory access window of the kernel. Each
    mode now has tables of its own (`JitMemoryTables`), so a mode change empties nothing.
  - A branch or JAL to another page: 18.1 million (10.3 and 7.9); to a block in the same page
    without code: 3.7 million.
  - The walk ended before an instruction the translator does not take: 10.7 million, mostly the A
    extension (4.1 million) and SYSTEM (CSR, ECALL, SRET, WFI: 3.7 million), then OP (1.6
    million, not yet split).
  - The step budget: 6.3 million.

  The first 2 billion hid most of this: there a call runs about 50 instructions in generated
  code (1.85 billion in 37 million calls), here 37.

  Done the same day: one table set per mode, then a fetch table per mode (filled where the hart
  enters generated code, emptied with the load and store tables), through which a branch or JAL
  to another page and a JALR go on into the target's block in the same call (J7 below). On the
  first 8 billion, two rounds each, alternating: 284.4 and 284.9 million a second before (191
  million calls), 313.5 and 308.9 with the tables per mode (167 million), 340.7 and 343.5 with the
  fetch table as well (37 to 39 million calls). On the first 2 billion, three rounds: 425.5-426.0
  before, 434.1-456.6 after, 36.9 million calls down to 5.0 million.
- **Guest registers in host registers: no gain on this host.** Tried 2026-11-01 (up to eight
  guest registers per block kept in rbx, rsi, rdi, rbp, r12-r15, saved on entry and written back
  at every exit): a loop of 16 dependent ADDs ran 2,890-3,055 million a second as before and
  2,975-3,032 kept, about one host cycle per instruction either way, so the Intel Core i7-12700
  hides the store-to-load forwarding; the desktop boot showed no difference outside its noise.
  Not committed; a CPU without that forwarding would need it measured again.
- **The byte compare on entry** (part of the 1.5 s): if it costs too much, the alternative
  (knowing when code pages are written) becomes a written plan item, not a shortcut.
- **A pushed-out block starts its count again.** The cache is direct-mapped: two hot starts 512
  KiB apart share a slot and each must be entered 1,000 times again to get code back (see "Long
  runs" above). Two ways per set fixed most of that and gained nothing measurable (above).
- **The next instructions** by their measured share. Measured 2026-11-01 over the first 8
  billion desktop-boot instructions: of 36.4 million calls to generated code, 4.1 million ended
  at an atomic and 4.0 million at an sstatus write turning interrupts off or on (`csrrci
  sstatus, 2` 1.77 million, `csrrs sstatus, reg` 1.95 million, `csrrsi` 0.25 million); the
  rest that ended at an instruction (stvec and M-mode mstatus writes, ecall, sfence.vma,
  fence.i) must leave anyway. F and D did not show. The atomics are done (RISC-V CHANGELOG):
  calls 36-37 million down to 32-35 million, no speed change that four rounds against the
  noise could show. At about 250 instructions a call, returning to C# no longer costs much, so
  the sstatus writes (which need the CSR file from generated code, and must leave when one
  turns interrupts on with one pending) are not worth doing on this count alone.

Left over:

- **A store into the running block's own code** is seen only the next time the block is entered,
  not after the store's next branch as a decoded run would. Both are allowed (the hart need not see
  its own stores to instruction memory before FENCE.I, which ends a block), but the lockstep test
  could then show a difference that is not a defect. None has been seen.
- **The page tables can keep a translation the hart's own cache has dropped for room.** Allowed
  until SFENCE.VMA, and the guests fence after changing a page table; a guest that does not would
  see the old page longer with the JIT on.

SFENCE.VMA needs no emptying of the blocks: a block lies inside one 4 KiB page, and on every entry
its byte copy is compared with the RAM the PC translates to now, so changed page tables that point
the PC at other bytes make the block again.

### J7 — Indirect jumps and returns looked up in the generated code

The measured saving was 0.1 to 0.3 s per 2 billion boot instructions, from the start of the boot.
Over the first 8 billion, JALR ends 62% of all calls to generated code, 82% of those for a block
in another page that has code (J6, "Why a call to generated code ends"), so it matters now. It
needs what a branch to another page needs too: a fetch table, virtual page to its place in the
RAM array, filled only where `CodeAddress` would answer yes for the whole page and emptied with the
load and store tables, so the chain entry of a block in another page has a page to compare its
bytes against. Then a JALR looks its target up in the block cache in the generated code.

Done 2026-11-01 (`X64Block.UseFetchTable`, `ChainToPage`, `ChainIndirect`; `JitMemoryTables.NoteFetch`);
the measurements are under J6. On the way the arch tests found that a hart reset after the JIT
was switched on left the JIT's tables unhooked from the new translation cache, so SFENCE.VMA no
longer emptied them; `Reset` now hooks them on again (RISC-V CHANGELOG). Left: a return-address stack or a per-JALR cache of the last
target would skip the two table lookups, worth measuring only if the lookups show up.

### J7b — Our own x86 writer, then a lower threshold (decided 2026-11-02)

The writer is in (2026-11-02): `X64Assembler` in RetroCore.CPU.Jit, Iced in the test projects
only, every form checked against Iced (`X64AssemblerTests`). Making a block costs 14.4 µs at
threshold 1000, 11.2 at 50, 10.3 at 10 (64-77 µs before); the forms are the manual's shortest,
so code is 84 bytes a guest instruction (87 before).

The sstatus CSR instructions are in (2026-11-02, `EmitJitStatus`): over 40 billion desktop-boot
instructions, lookups of a block that translates nothing fell from 68.4 to 33.8 million. The
largest starts left are CSRRW sscratch (3.0 million), rdtime (1.4 million), sfence.vma and sret
(1.3 and 1.2 million). The speed gain could not be measured: other test runs shared the machine.

The block cache keeps a set's ways side by side (2026-11-02; they were 4 MiB apart): in a
sample of billions 9 to 28 the lookup and its byte compare fell from 20.5% to 17.4% of the time,
generated code rose from 32.1% to 36.6%. What a lookup of a start not yet hot still costs is
the JIT cache's set and then the decoded run's own lookup and byte compare, for the same PC
(392 million of 649 million lookups over 40 billion instructions).

Where generated code spends its time (`RiscVJitSamplingTests` now splits it, and keeps only the
samples after the last code clear: a clear writes the code pages again from their start, and
the one at the 19th billion had made a third of the earlier samples read as other code): block
bodies 54.9%, chain entry checks (stop byte, page, guest bytes) 23.2%, exits 21.9%. Generated
code is 35.8% of all samples, so the checks are about 8.3% of the run and the exits about 7.8%.
The most sampled instruction is the chain entry's first, the stop-byte compare (9.0% of
generated code); a sample shows on the instruction after a slow one, here the jump into the
entry through a register. Replacing the guest-byte compare with a per-page write count would
make every write path (stores, device transfers) report its writes; patching a chain exit to
jump straight to its target would remove the lookup and the jump through a register, but every
block dropped would first have to undo the jumps into it. Ronny, 2026-11-02: the per-page write
count not now (at most about 8%, and a write path that forgot to count would run stale code with
no error); the direct jumps yes, built next.

Direct jumps, the design (2026-11-02). Code pages are only appended to and are emptied all at
once (`ExecutableMemory.Write`, `Clear`, with the cache cleared in the same step), so a block's
code stays valid after its cache entry is taken: its code depends only on its PC, its guest
bytes and its mode word, and its chain entry checks the bytes on every entry. A jump written
straight to a block's chain entry therefore never has to be undone. A fixed-PC exit
(`ChainTo`, `ChainToPage`) no longer looks its target up in the cache: after the page part (for
another page, still run every time, since the page's mapping can change) comes a patch site
that stores its own host address in the state and leaves with PC at the target. The CPU then
finds the block there as it does for any return; when it has a chain entry, the mode word the
leaving block ran under is unchanged (no JitRecheck) and the site is in the code pages, it
writes a 5-byte `jmp rel32` to that chain entry over the site's start, through the writable
view, and goes on. Exits through a register (`ChainIndirect`) keep their lookup. Also smaller
blocks: the lookup was 50 to 60 bytes per exit.

In (2026-11-02). The site is kept from the call it left until the next lookup, from
`ExecuteBlock` as well as `ChainJitBlocks` (a call that spends its whole budget returns to
neither loop's patch point otherwise), and patched only when PC, the mode word and the count of
code clears are still what they were when the code left; a clear can happen inside that very
lookup, when it makes a block. Measured 2026-11-02 by sampling billions 9 to 28 of the RISC-V desktop boot: exits fell from
21.9% to 14.6% of the time in generated code (7.8% to 4.6% of the run), generated code from
35.8% to 31.2% of the run; the stretch took 117.6 s against 136.1 s, under another machine load,
so that is not a speed result. Over 40 billion instructions calls of generated
code were 173.8 million against 174.9 million: a direct jump to a block whose code has since
changed (it then leaves at its chain entry each time) does not show.

Tried and dropped (2026-11-02): 262,144 sets of 4 (64 MiB) in place of 65,536 (16 MiB). Over
40 billion instructions: starts losing their count 4.1 against 9.3 million, lookups 613.1
against 652.6 million (finding a start not hot yet 364.8 against 397.7), blocks made 279,208
against 247,768. About 40 million lookups fewer is about 1 s of a run near 150 s, under 1%, for
48 MiB more; the wall times could not tell (another load, the 3rd billion at 89.7 and 197.9
million a second on the same code).

Tried and dropped (2026-11-02): keeping a set's blocks without code behind its blocks with code,
so a start not yet hot never takes the first entry, the only one generated code looks in. Over
40 billion instructions lookups went from 649.1 to 644.6 million and calls of generated code
from 174.9 to 168.6 million: a start not yet hot seldom pushes code out of the front, so the
extra code is not worth it.
