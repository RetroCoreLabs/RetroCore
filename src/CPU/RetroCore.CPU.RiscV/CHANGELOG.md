# Changelog — RetroCore.CPU.RiscV

## Unreleased

- The constructors take `CpuOptions` as their last parameter, as every CPU does. `CpuOptions.Jit` takes the place of
  `JitEnabled` (automatic means off), and `RunAhead` is the new name of `ExecuteBlock`.
- A computer that cannot run generated code is no error: the hart runs with its own routines, and `RunsAs.Why` has one line
  that says so.
- With the JIT on, a data breakpoint, a trace of the bus or the bus activity window made the hart fail with a
  `NullReferenceException`. Repaired, also for one that is set while the hart runs.
- With the JIT on, a breakpoint, a register watch, a trace, a data breakpoint or a listener on the bus that is set while
  the hart runs takes effect at the end of the block, or at the next turn of a loop in it. Before, a loop ran to the
  end of the instructions the machine had asked for. One that is set while the machine stands still sees the next
  instruction, as before.
- The list of the last instructions has no gaps. With a debugger client connected the JIT goes on: its blocks note their
  instructions for the list themselves. When a client connects or leaves, all blocks are made again.
- The hart's fetches, loads and stores always call the bus, watched or not. A decoded run fetches each of its
  instructions over the bus and compares it with the code it was decoded from, so changed code is seen at once.
  `SetRam` tells the hart where RAM is, so that a run goes on after an access there. `DirectRam` is used by
  generated code only (`JitEnabled`, off by default).
- The debugger can stop at a physical address, and only under one root page table (`root:0x80010000`).

- JIT: a block's exit to a fixed PC (JAL, a branch, the fall-through) is turned into a direct jump
  to the block it goes to. The exit is a patch site (`X64Block.UseExitSites`): it stores where it
  is in `JitExitSite` and leaves; `RunJitBlock` keeps it with the PC it left with, the mode word
  and the count of code clears, and the next lookup that finds code at that PC under that mode,
  with no clear since, writes `jmp rel32` to that block's chain entry over the site
  (`PatchJitExit`, from `ExecuteBlock` and `ChainJitBlocks`). The jump is never undone: code
  pages are emptied only all at once, and the chain entry still checks the guest bytes, the page
  and the stop byte. Exits through a register keep their lookup. New counter `JitExitsPatched`.
  Two tests count one more call into generated code than before (each exit leaves once before
  it is patched) and check both exits are patched; the guest state they compare with single
  steps is unchanged. Gates: xv6 boot and the first 2 billion desktop-boot instructions the same
  with the JIT on as off; 2247/2247. Measured 2026-11-02 by sampling billions 9 to 28 of the RISC-V desktop boot: exits fell from
  21.9% to 14.6% of the time in generated code (7.8% to 4.6% of the run), generated code from
  35.8% to 31.2% of the run; the stretch took 117.6 s against 136.1 s, under another machine load,
  so that is not a speed result.
- JIT: the six CSR instructions on sstatus (CSRRW, CSRRS, CSRRC and their immediate forms) are
  translated in S- and M-mode on a hart with S-mode (`EmitJitStatus`), doing what
  `CsrAccess` and `CSRFile` do: the old value with SD and, on RV64, UXL; only the writable sstatus
  bits written. Generated code reaches mstatus through `JitStatus`: `CSRFile.Mstatus` is now a
  `ref` property over a pinned one-element array, `MstatusAddress` its address. A write that
  turns SIE on, or changes SUM, MXR or FS (part of a block's mode), leaves the block right after
  the instruction with `JitRecheck` set, so `ExecuteBlock` takes a pending interrupt or finds the
  block for the new mode as after the decoded run the instruction ends; `ChainJitBlocks` stops on
  it. `SstatusWritable` and `SstatusView` are internal. Measured 2026-11-02 over 40 billion
  desktop-boot instructions at threshold 1000: lookups of a block that translates nothing fell
  from 68.4 to 33.8 million, blocks starting at a SYSTEM instruction from 45.7 to 11.4 million,
  all lookups from 693 to 649 million. The wall time (136.0 s against 125.4 s) was taken with
  other test runs on the machine, and billions 1 to 8, which the change does not touch, were 25%
  slower too; relative to them, billions 9 to 28 took 16% less. Tests 2247/2247 (22 new: each
  form against the hart, the leave on SUM, no leave on clearing SIE, a pending supervisor
  interrupt taken right after SIE is set, RV32's SD in bit 31); the JIT-on/off gates (xv6 boot,
  first 2 billion desktop-boot instructions) pass.
- The JIT writes its code with `X64Assembler` (RetroCore.CPU.Jit) instead of Iced: the
  translators changed their types (`X64Assembler`, `X64Label`, `X64Reg64`) and nothing else.
  Measured 2026-11-02 over 40 billion desktop-boot instructions: a block costs 14.4 us to make at
  threshold 1000 (64 to 77 us before), and its code is 84 bytes a guest instruction (87), from the
  shorter immediate forms. Tests 2225/2225; the JIT-on/off gates (xv6 boot, first 2 billion
  desktop-boot instructions) pass.
- JIT measurements, for the speed work (no change in what the hart does): `JitMakeTicks`,
  `JitLayoutTicks`, `JitCodeBytesMade`, `JitInstructionsMade`, `JitHostInstructionsMade` (what
  making blocks costs), `JitGuestBytesMade`, `JitLookupsNotHot`, `JitUntranslated` and
  `JitUntranslatedSystem` (where blocks that translate nothing start), `JitCountsLost`,
  `JitReturns` and `JitMemoryExits` (why generated code returned to the hart's loop),
  `JitBlockEntries` and `JitCodePages`. Measured with them 2026-11-02 over 40 billion
  desktop-boot instructions at threshold 1000: 397 of 690 million lookups found code not yet
  hot; a block costs 64 to 77 us to make, two thirds of it encoding. Three changes tried with
  them made no measured gain and are recorded where they would go: running one decoded step after
  a block that translates nothing, and 8192 inline page-table slots (`JitMemoryTables.Slots`).
- Fixed: `SkipIdle` let no idle cycles pass while any debugger was attached, so in the RetroCore
  app (which attaches one to every machine) a hart waiting in WFI was stepped one cycle at a
  time. It now holds back only while the debugger's breakpoint checks are armed
  (`BreakpointChecksArmed`), as the decoded runs and generated code do; a pause still stops it.
  Measured 2026-11-01 over 40 billion instructions of the Debian desktop boot with a debugger
  attached: once the desktop was up, about 990 million of each billion counted were single idle
  steps; afterwards those billions pass in 0.02 to 0.3 s each. Tests: a debugger attached with no
  breakpoint still skips, one with a breakpoint armed passes nothing.
- JIT: the block cache is 65,536 sets of 4 blocks (was 262,144 slots of one), the same 16 MiB.
  With one block per slot Linux processes pushed each other's code out, each having its own code
  at the same virtual addresses: up to 27,000 blocks with code dropped per billion desktop-boot
  instructions, 20,000 to 30,000 blocks made per billion, and from 17 to 25 billion instructions
  the JIT ran slower than no JIT. The code pages are 256 MiB (were 64) and the guest byte store
  16 MiB (was 4): 64 MiB filled about once per billion instructions from 7 billion on, each time
  dropping every block. `CpuRiscVJitTranslateTests.OtherCode_AtOneVirtualPc_InAnotherAddressSpace_RunsAsItsOwn`
  now expects the first address space's block to be kept when it runs again (2 blocks made, was
  3: the old count pinned the defect); its checks that each address space runs its own code are
  unchanged. Measured 2026-11-01, the same 40 billion instructions with a debugger attached: 177.5
  s with the JIT on (362 to 472 s before these two changes and the idle fix), 364 s with it off
  (526 to 650 s before the idle fix).
- New counters for measuring the JIT and the decoded runs: `JitCodeClears`, `JitSlotTakeovers`,
  `JitBytesChanged`, `JitLookups`, `BlockStepsForMode` and `BlockStepsForCode` (why
  `ExecuteBlock` took a single step).

- JIT: Zbb on an RV32 hart runs in generated code, with RV32's own encodings (ZEXT.H on OP, RORI
  with a 5-bit shift amount, REV8 as 0x698) in a second table (`s_jitZbb32Mask`); before, every
  Zbb instruction ended an RV32 block. CLZ, CTZ and CPOP count in the low word, ROL, ROR and RORI
  rotate it and sign-extend, REV8 swaps its bytes and sign-extends, and ORC.B has a 32-bit form:
  the 64-bit code would give a word such as 0x01000000 a zero upper half, where the RV32 result
  0xFF000000 sign-extends to ones. ANDN, ORN, XNOR, MIN, MAX, MINU, MAXU, SEXT.B, SEXT.H and
  ZEXT.H use the 64-bit code on the sign-extended words as they are. RV64's REV8 encoding on an
  RV32 hart is still not translated and traps as illegal. Tests: each instruction at the 32-bit
  edges against the spec values (`CpuRiscVJitRv32Tests`, which replaces the test that asserted
  the old limit, `AnRv32ZbbInstruction_EndsTheBlock_AndTheHartGivesTheRv32Result`), and the
  official `rv32uzbb` programs with the JIT on.

- JIT: RV32 harts are translated. Before, every block on an RV32 hart left at once and the whole
  run was the hart's own. Every result is the 32-bit one, sign-extended into its 64-bit slot as
  the hart keeps registers: ADD, SUB, the shifts (by the low 5 bits) and ADDI on 32-bit host
  registers, then `movsxd`; MUL, MULH, MULHSU and MULHU from the 64-bit product of the
  sign- or zero-extended words; DIV and REM through the word forms. AUIPC, the branch, JAL and
  JALR targets and every load, store and AMO address are cut to 32 bits, and the links are the
  sign-extended words. RV32 has no W forms, no LD, LWU or SD, and no doubleword AMOs: those
  encodings are not translated and trap as illegal in the hart. Zbb still ends the block (the
  translator's Zbb code gives 64-bit results). Tests: `CpuRiscVJitRv32Tests` (each R-type and
  I-type result at the 32-bit edges, LUI and AUIPC, a JAL above 0x80000000, JALR, a branch, a
  load and store and an AMO whose 64-bit address would differ from the 32-bit one, a Zbb CLZ
  giving 31), and the official arch tests again with the JIT on (`MediaRootWithTheJit`, 649
  cases: every one runs some of its code as generated code, and all 281 RV32 cases pass). The
  test `AnRv32Hart_IsNotTranslated_AndRunsAsBefore` asserted the old limit; it is replaced by
  `AnRv32Hart_IsTranslated_AndRunsItsLoopAsGeneratedCode` on the same program.

- JIT: every block is written with one Iced assembler the hart keeps while the JIT is on
  (`X64Block`'s new constructor), instead of a new one per block whose instruction list grew
  from nothing each time. See the RetroCore.CPU.Jit changelog for the measurement.

- JIT: LR, SC and the AMOs (word and doubleword) run in generated code, straight in the RAM
  array, as `Instructions/Atomic.cs` makes them: LR through the load table, SC and the AMOs
  through the store table (a page that takes stores is readable too: neither a PTE nor this
  hart's PMP gives W without R). A misaligned address leaves the block, so the hart raises
  address-misaligned itself. The reservation is kept by physical address, as the hart keeps it,
  through the new `CpuStateRiscV.JitRamStart`. The hart's own LR, SC and AMOs now put their page
  in the JIT's tables as its plain loads and stores do (`MemoryAccess.TranslateAtomic`); without
  that a word only atomics touch, such as a lock, never got in. Measured first, over the first 8
  billion desktop-boot instructions: of 36.4 million calls to generated code, 4.1 million ended
  at an atomic and 4.0 million at an sstatus write that turns interrupts on or off. After: 32.2
  to 34.6 million calls instead of 36.2 to 37.4; the speed did not change measurably, four rounds
  each alternating: 287.2, 271.7, 312.5 and 305.2 million instructions a second before, 254.1,
  302.7, 279.9 and 307.7 after (the host was busy, about ±10%). Tests: every AMO in both widths
  against the spec values; LR then SC; SC with no reservation and SC outside it; an LR in
  generated code whose reservation the hart's SC finds; a misaligned AMO traps as without the JIT;
  a page touched only by atomics runs in generated code the second time (fails without the
  hart's noting); a reserved atomic encoding (funct5 11111, AMOCAS, LR with rs2 not 0) is not
  translated and traps as illegal. That last one was found by the arch tests
  (`Ssstrict_*_IllegalInstr-05`): the decoder's illegal entry has mask 0, so the walk's check
  lets every word through, and the translator must turn away encodings it does not know itself.
- Fixed: after `Reset` with the JIT on, the JIT's page tables were no longer emptied by
  SFENCE.VMA or a PMP write, and the hart no longer noted its loads and
  stores in them. `ResetRegs` clears the whole state (`State = default`) and so makes a new CSR
  file, with a new translation cache that the tables were not hooked onto, and it cleared
  `CpuStateRiscV.JitMemory`. `Reset` now hooks the tables onto the new cache, gives the hart its
  link to them again, and empties them. Any machine that turns the JIT on and then resets the hart
  had it: loading an ELF does, and so does the app when the JIT is set in the machine's
  configuration. Found by the arch tests on the build with fetch tables: in
  `Sv_sv39_spage_mstatus_sum_set_Smode-00`, a JALR into a 1 GiB page whose PTE had just lost X,
  after a full SFENCE.VMA, went on in generated code instead of taking an instruction page fault
  (5 of 918 failed). The boot speed tests turn the JIT on after the last reset, so their numbers
  are not affected. Test: after a reset, a jump into a page whose PTE lost X and was fenced takes
  the page fault (fails without the fix).
- JIT plan steps J6 and J7: the JIT's load and store tables are kept per mode (privilege, SUM,
  MXR, MPRV, MPP) instead of one pair emptied at every mode change, and each mode also has a fetch
  table, filled where the hart enters generated code (`JitMemoryTables.NoteFetch`). Through it a
  block goes on in the same call into a block in another page, after a branch or JAL to it and
  after a JALR. Measured before, over the first 8 billion desktop-boot instructions: of 191.5
  million calls to generated code, 118 million ended at a JALR, 34.8 million at a load or store
  whose page had been emptied (the one table pair was emptied 1.12 million times, all but 1,057
  for a mode change), 18.1 million at a branch or JAL to another page. After, two rounds each:
  284.4 and 284.9 million instructions a second before, 340.7 and 343.5 after, 37 to 39 million
  calls; on the first 2 billion, 425.5-426.0 before, 434.1-456.6 after. Tests: a page known in
  one mode is still known after another mode ran (fails with the old emptying); a U-mode load
  does not use S-mode's entry and takes its page fault (fails with the privilege left out of the
  table choice); a JALR goes on in the same call; a jump into a page PMP no longer lets run traps
  as without the JIT (fails when PMP does not empty the fetch tables); a jump into another page
  goes on once the hart has entered a block there.
- JIT plan step J6: a block is found by its virtual PC and mode only, no longer by SATP as well,
  so every address space shares the block for a PC whose bytes are the same; the bytes are still
  compared with the RAM the PC translates to on every entry. Linux gives every process its own
  SATP, and with it in the key the kernel's own code lost its blocks at each process switch:
  on the first 8 billion desktop-boot instructions, 5.3 million starts over and 14,934 blocks
  of code dropped. The block table has 262,144 slots instead of 65,536 and the code pages 64 MiB
  instead of 16. On the same 8 billion instructions: 228.4 million instructions a second before,
  263.2-275.5 after (one run each; the host was busy with other work, ±8%). Later, with the host
  quieter, this build ran 289.3-292.8 on the 8 billion (four runs). On the first 2 billion,
  three runs each alternating: 406.6, 412.2 and 429.7 before, 426.3, 446.1 and 446.9 after.
  Tests: the same code at one virtual PC in two address spaces is one block; other code at that
  PC in another address space runs as its own (the first test fails with SATP put back in the key).
- JIT plan step J6: a block's code goes on into the next block in the same call, with no return
  to C#, when it leaves by a branch, a JAL or the end of its walk for a PC in the same 4 KiB page
  and the block there has code made under the same mode and SATP. The block jumped into first
  checks its guest bytes in the page, as `FindJitBlock` does before a call, and the debugger's
  stop (`CpuStateRiscV.JitStop`, kept by `EnterStopMode`, `ClearStopMode` and `Reset`), and
  leaves with nothing run when either fails. The rest of the checks the hart makes between blocks
  answer the same anywhere in a page that generated code is running in (see `JitLeave`).
  `RunJitBlock` gives the code the page's host address (`CpuStateRiscV.JitPage`, 0 when the page
  is not wholly in the RAM array); `JitChains` counts the jumps. Measured before, on the first 2
  billion desktop-boot instructions with the JIT on: 68.6 million of the 72.2 million calls came
  from the hart's loop going on from one block to the next, 42.3 million of them in the same
  page. After: 36.1 million calls. Three runs each, alternating: 348.5, 354.6 and 361.4 million
  instructions per second before, 378.1, 362.6 and 364.0 after (about 4%; the calls saved cost
  little, most of the time is in the generated code itself). Tests: two blocks in one page run in
  one call with the exact count of jumps; blocks in two pages do not jump; every budget from 2 to
  39 ends where single steps do; a block changed after it was made is caught by the block that
  jumps into it (the test fails with the byte check taken out); no jump while the debugger has
  the hart stopped.
- JIT plan step J6: the translator writes code for FENCE (any fields, so FENCE.TSO and PAUSE
  too; it does nothing in this hart, so it is an instruction that does nothing and is counted)
  and for the RV64 Zbb instructions ANDN, ORN, XNOR, CLZ, CTZ, CPOP, CLZW, CTZW, CPOPW, MAX,
  MAXU, MIN, MINU, SEXT.B, SEXT.H, ZEXT.H, ROL, ROR, RORI, ROLW, RORW, RORIW, ORC.B and REV8
  (`CpuRiscV.JitBitmanip.cs`). A Zbb word is translated only when the hart decoded it with that
  instruction's own entry, so a hart without Zbb never gets one; CPOP and CPOPW need the host's
  POPCNT. FENCE.I still ends the block. Measured before, on the first 2 billion desktop-boot
  instructions: 2.07 million decoded runs started at a FENCE and 1.5 million at ORC.B, CLZ, CTZ
  or REV8. Calls to generated code 76.5 million before, 72.2 million after; three runs each
  alternating: 343.6, 352.2 and 347.0 million instructions per second before, 356.9, 351.4 and
  353.8 after. Tests: a spec value for each instruction (`ZbbTwoSources_GivesTheSpecValue`,
  `ZbbOneSource_GivesTheSpecValue`), `Fence_RunsInTheBlock_AndChangesNothing`,
  `FenceI_IsNotTranslated`, `AZbbWord_OnAHartWithoutZbb_IsNotTranslated_AndTraps`; the
  translator tests' harts have Zbb.
- JIT plan step J6: when the hart notes a load or store it made straight in RAM, the JIT's page
  table is first checked for the page with the same RAM offset, and nothing more is done when it
  is there (80.0 million of 80.6 million notes in the first 2 billion desktop-boot instructions).
  Nothing is written then, and every block entry still brings the tables up to date before
  generated code reads them. Three runs each alternating, JIT on: 326.9, 331.8 and 312.0 million
  instructions per second before, 351.7, 349.1 and 332.0 after. With the JIT off the hart makes
  no notes. Tried and not kept: 4,096 slots per table instead of 1,024 (345-351 against 343-348,
  no measurable difference).
- A misaligned store writes each byte as a byte store does: straight in the RAM array when the
  byte lies there (and the JIT's store table may take its page), else through the bus. Before,
  every byte went through the bus, so a page written only by misaligned stores never entered the
  JIT's store table, and each such store also ended the decoded run. Every byte is still
  translated and PMP-checked before any is written. First 2 billion desktop-boot instructions:
  calls to generated code that ran nothing 4.4 million before, 0.67 million after (3.7 million
  of them had been stores to two pages the kernel's copy loop fills). Three runs each
  alternating, JIT on: 318.0, 320.3 and 304.2 million instructions per second before, 346.1,
  333.9 and 344.8 after; JIT off, two runs: 131.5 and 132.7 before, 135.0 and 134.2 after. Test:
  `APageWrittenOnlyByMisalignedStores_EntersTheStoreTable_AndTheNextPassRunsInTheBlock`.
- JIT plan step J6: a block whose first segment holds more instructions than the step budget
  left is not called (it would return 0 having done nothing); the decoded run runs the steps at
  once. Each block keeps its first segment's length (`JitBlock.FirstSegment`). Calls to generated
  code in the first 2 billion desktop-boot instructions: 84.7 million before, 81.0 million after.
  Speed, six runs each alternating: 287.5-298.8 million instructions per second before (mean
  296), 292.1-308.8 after (mean 301), within the machine's noise. Test:
  `ABlockWhoseFirstSegmentDoesNotFitTheBudget_IsNotCalled_AndTheHartRunsTheSteps`.
- JIT plan step J6: generated code makes a misaligned load or store itself when the access lies
  inside one 4 KiB page that is in its table; only an access that runs into the next page
  leaves the block. The hart makes a misaligned access one byte at a time, each byte translated
  and PMP-checked, and a table entry means every access of its kind in the page goes straight to
  the RAM array with no other check, so the bytes are the same. Measured on the first 2 billion
  desktop-boot instructions: 8.1 million calls to generated code ran nothing; 3.7 million of
  them had a step budget smaller than the block, 1.2 million were the kernel's copy loop
  leaving at its misaligned doubleword loads and stores, and only about 0.6 million were pages
  not in the tables (8,500 table clears, 240,000 entries pushed out by another page). Three runs
  each alternating, JIT on: 292.4, 291.6 and 290.4 million instructions per second before,
  307.3, 306.9 and 309.9 after. Tests: `AMisalignedLoadInsideItsPage_RunsInTheBlock_...`,
  `AMisalignedStoreInsideItsPage_RunsInTheBlock_...`, `AnAccessThatRunsIntoTheNextPage_LeavesTheBlock_...`
  (replacing the test that a misaligned load leaves the block); the memory-loop program's load
  that leaves in the middle of a segment on every pass now runs into the next page.
- JIT plan step J6: after a block of generated code returns with budget left, `ExecuteBlock`
  calls the code for the PC it left at, and the next, while each has code that runs something
  (`ChainJitBlocks`), instead of going back to the machine's run loop for each block. Each block is
  entered after the same fetch, PMP and RAM checks; the interrupt, stop and deadline checks cannot
  change in between, since generated code changes no CSR, privilege or device (mip and mie are
  compared all the same). `RiscVBootSpeedTests`, JIT on, three runs each alternating: 263.6, 279.5
  and 283.4 million instructions per second before, 293.2, 290.7 and 293.3 after.
- JIT plan step J6, first part, from measuring where the JIT-on boot spends its time:
  - `ExecuteBlock` keeps the fetch page itself on a jump into another page: when the page's
    translation is already in the translation cache and PMP lets the whole page run, it sets the
    fetch page as the next fetch would (`PageTranslation.CachedFetchPage`, the cache-hit path of
    a fetch translation with nothing else done). Before, the first instruction after every such
    jump took the single-step path: 31.6 million of the 135 million calls to `ExecuteBlock` in
    the first 2 billion desktop-boot instructions, now 0.44 million.
  - The JIT's block cache has 65,536 slots (was 16,384). With more block starts, hot blocks 32
    KiB apart kept pushing each other out and each needed `JitThreshold` entries to get code
    back: 9,500 blocks made and 132-138 million instructions per second at 16,384 slots, 5,800
    and 247-257 at 65,536.
  - Generated code is looked for before the decoded run, and the decoded run is looked up (and
    its bytes compared) only when there is no code for the PC or the code ran nothing. Code that
    translates nothing ("leave at once", every block of an RV32 hart) is no longer called, so
    `JitBlockCalls` no longer counts it.
  - `RiscVBootSpeedTests`, first 2 billion desktop-boot instructions, JIT on, Release, three runs
    each alternating on the same machine: 206.1, 213.0 and 216.4 million instructions per second
    before, 246.8, 257.1 and 252.0 after. With the JIT off, two runs each: 124.1 and 124.3
    before, 125.3 and 125.1 after (no change).
- JIT plan step J5: integer loads and stores (LB, LH, LW, LD, LBU, LHU, LWU, SB, SH, SW, SD and
  their C forms) run in generated code, straight in the RAM array, through two inline page
  tables (`JitMemoryTables`, one for loads and one for stores, 1024 pages each). The load and
  store paths fill them after an access made straight in the array, and only for a page PMP gives
  one answer as a whole and that lies wholly in the RAM window. They are emptied when the
  privilege, mstatus.SUM, MXR, MPRV or MPP, satp, the armed load or store triggers, or the RAM
  window change, when the translation cache is flushed, and on a PMP write; SFENCE.VMA with an
  address drops only that page. A misaligned access, or a page not in the table, leaves the block
  before the instruction, with the segment's count taken back. `RiscVBootSpeedTests`, first 2
  billion desktop-boot instructions, Release, two runs each: 109.2 and 118.4 million instructions
  per second with the JIT off, 237.3 and 209.3 with it on; 95% of the instructions ran in
  generated code. 16 new tests in `CpuRiscVJitTranslateTests` (every load and store width,
  misaligned, outside the RAM window, a change of the load privilege, every budget of a loop of
  loads and stores, RAM compared with a hart stepping one instruction at a time).
- JIT plan step J4: the first translated code (`CpuRiscV.JitTranslate.cs`). A block holds RV64I
  and M, their C forms, and the branches and jumps, running through direct branches inside its
  4 KiB page for up to 512 instructions; JALR ends it, and so does any other instruction, which
  `ExecuteBlock` then runs as before. Every segment head charges its whole segment to the step
  budget first, so a block never runs more than it is given; what it ran is added to minstret,
  mcycle, both instruction totals and `TotalCycles`, and counted in the new `JitSteps`. A block
  that reports a count outside 0 to its budget throws. Each block keeps a copy of its guest bytes
  and is made again when they change. DIV, DIVU, REM and REMU (and the W forms) follow the spec
  for a zero divisor and for the most negative number divided by -1. Guest registers stay in the
  state struct; an RV32 hart is not translated yet (every block leaves at once). 70 tests in
  `CpuRiscVJitTranslateTests`, with results from the spec, every budget from 2 to 59 across a
  mixed program, changed code and the counters.
- JIT plan step J3: `CpuRiscV.JitEnabled` (off by default; Windows x64 only, otherwise
  `PlatformNotSupportedException`) and `JitThreshold` (entries before a block is made, 1000 by
  default, 0 refused). With it on, `ExecuteBlock` finds or starts a block for the PC under the
  hart's mode bits and `satp`, makes its code once the start was entered `JitThreshold` times, and
  calls it. Every block in J3 is the empty one that runs nothing, so the hart then runs exactly as
  with the JIT off; a block that reports running anything throws. Never entered while breakpoint
  checks are armed. `JitBlocksMade` and `JitBlockCalls` count both. Depends on the new
  `RetroCore.CPU.Jit` package.
- `CpuRiscV.GetHottestDecodedRuns` lists the most entered runs the decoded-run cache holds
  (`DecodedRunInfo`: physical address, entries, instructions, bytes), for measurements.
- `ExecuteBlock` calls `ExecuteOne` and `Decode` out of line. They were copied into it, which made
  it 18,126 bytes with a 1,104-byte stack frame zeroed on every run entry; now 2,198 bytes and 120.
  Same behaviour; boot speed unchanged (measured with hardware counters, see riscv-jit-history.md).
- `CpuRiscVNativeCodeTests.BlockExit_ReturnToCSharp_AgainstLookupInGeneratedCode` (`[Explicit]`)
  measures what leaving a generated block at a JALR costs, going back to C# or looking the target
  up inside the generated code, for predictable and unpredictable jumps.

## 0.19.0 — decoded-run counts

- `CpuRiscV.GetDecodedRunStatistics(hotEntries)` returns `DecodedRunStatistics`: refills, runs
  decoded, runs entered, steps taken inside runs, and of the runs held now how many were entered
  at least `hotEntries` times and how often. Counting costs one add per run entry, not per step.
- `CpuRiscVJitCostTests` (`[Explicit]`) measures what a compiled block would cost to make and to
  run, for the JIT plan.

## 0.18.0 — decoded runs

- `CpuRiscV.ExecuteBlock(maxSteps)` runs up to that many instructions from a run decoded
  earlier: a straight line of instructions in one 4 KiB page of RAM, ending after a branch, a
  jump, a SYSTEM or MISC-MEM instruction, an illegal one, or 32 instructions. Each instruction
  runs its own handler with the same PC update, x0 reset, counters and trap entry as
  `ExecuteOne`; the fetch, the C expansion and the decode lookup are what is saved.
- A run is kept by physical address with a copy of its bytes and used only while RAM still holds
  those bytes, so stores by the hart, DMA into the RAM array, the debugger and loaders need not
  tell it anything. A store into the run that is executing is seen the next time it starts,
  which Zifencei allows; FENCE.I ends a run.
- A run ends early after a trap, a counter write, any access through the bus rather than the RAM
  array (`CpuStateRiscV.LeftRam`), a change of `mip & mie`, or a debugger stop. Interrupts are
  taken before a run. With no run to use (WFI, a tracer or execute trigger armed, the fetch page
  unknown, PMP not letting the whole page run, code outside the RAM window, a 32-bit instruction
  across a page end) it takes one `ExecuteOne` step.
- `DecodedRunRefills` counts how often the cache (512 K instructions) was emptied for being full.
- SFENCE.VMA with rs1 naming an address forgets only that page's translation, or the whole cache
  when the address lies in a superpage the cache holds (`TranslationCache.FlushPage`). Linux names
  an address in 91,286 of 91,315 fences in the first 2 billion instructions of the Debian desktop
  boot.
- `RiscVBootSpeedTests`, same machine load: 57.7 million instructions per second before the runs,
  87.2 after.
- 12 tests (`CpuRiscVDecodedRunTests`).

## 0.17.0 — Sstc

- `IsaExtensions.Sstc` is implemented (needs S; Sstc without S throws ArgumentException).
  `stimecmp` (and `stimecmph` on RV32) and `menvcfg.STCE` (bit 63; bit 31 of `menvcfgh` on
  RV32), the only writable menvcfg field. While STCE is set, STIP is pending whenever `time`
  is at or past `stimecmp` (unsigned) and M-mode software can no longer write it. Below
  M-mode, `stimecmp` needs STCE and `mcounteren.TM`, or the access is illegal.
- `CSRFile.UpdateSupervisorTimer()` sets STIP from the compare; every write of `stimecmp` or
  `menvcfg` calls it. `CSRFile.SupervisorTimerDeadline()` gives the `time` at which the
  platform must call it next (`ulong.MaxValue` while STCE is clear or STIP already pending).
- `medeleg` bit 18 stays read-only zero (software-check exceptions are not raised); a test
  pins the writable mask 0xB3FF.
- 16 tests.

## 0.16.0 — idle skip

- `CpuRiscV.SkipIdle(maxCycles)`: while the hart waits in WFI with nothing pending and
  enabled, lets that many cycles pass in one step. Each idle step only adds to
  `TotalCycles`, so this is the same as stepping, provided the caller knows nothing raises an
  interrupt in between. Nothing is skipped with a debugger attached.
- 4 tests.

## 0.15.0 — F and D

All rv32uf, rv64uf, rv32ud and rv64ud riscv-tests pass, bare (`-p-`) and paged (`-v-`): 88
runs.

- `IsaExtensions.F` and `IsaExtensions.D` are implemented. D without F throws
  (ArgumentException): the D chapter says D depends on F. The `RV32GC` and `RV64GC` presets
  now build.
- `f0`-`f31` (64 bits), `fflags`, `frm` and `fcsr`; mstatus.FS (Off makes every F/D
  instruction and the three CSRs illegal; a write to an f register or to fflags/frm/fcsr, and
  a flag raised by an instruction, sets it Dirty) and SD.
- Loads and stores (`flw`, `fld`, `fsw`, `fsd` and the compressed forms), sign injection,
  moves, classify, add, subtract, multiply, divide, square root, min/max, the four fused
  multiply-add forms, compares and every conversion, single and double. NaN-boxing: a single
  read from a register whose upper half is not all ones is the canonical NaN.
- The arithmetic runs in the new `Common.SoftFloat` package (Berkeley SoftFloat-3e with the
  RISC-V specialization) on raw bit patterns. No host float or double.
- A reserved rounding mode (rm 5 or 6, or DYN with frm 5 to 7) is an illegal instruction,
  also on the conversions that are always exact.
- Disassembly of every F and D instruction, with the rounding mode shown when it is not DYN.
- New `CpuRiscVFloatTests` (15 tests, 18 cases). Tests that expected F, D, RV32GC and RV64GC to throw
  now expect them to build, and misa to carry F and D.

## 0.14.0 — PMP count, performance counters and triggers set per hart

Three hart settings, each kept across reset, so a machine can describe the hart it models.

- `CpuRiscV.PmpEntries`: 0, 16 or 64 PMP entries (default 64). Entries the hart does not
  have read zero and ignore writes. Fix: with 0 entries every S and U access was refused; it
  is now allowed, as Vol II says when no PMP entry exists.
- `CpuRiscV.HpmCounters`: how many of mhpmcounter3-31 exist (0 to 29, default 0). They hold
  what software writes, through the low and (RV32) high CSRs and the Zihpm shadows, and their
  mcountinhibit bits become writable. mhpmevent3-31 still read zero: no event can be
  selected, so they never count.
- `CpuRiscV.Triggers`: 1 to 8 Sdtrig triggers (default 1). tselect now holds the number of
  any trigger that exists; each trigger has its own tdata1 and tdata2. When several match one
  access the lowest-numbered fires and only its hit bit is set. `CSRFile.Tdata1` / `Tdata2`
  are now the selected trigger's values; the per-trigger arrays are `TriggerTdata1` /
  `TriggerTdata2`.
- Tests: PMP with 0 and 16 entries, the counters on RV32, reset and range checks, two
  triggers (enumeration, separate state, which one fires).


## 0.13.0 — S-mode, Sv32 and Sv39

All rv32si/rv64si riscv-tests pass, and the ui, um, ua and uc "v" tests (148 runs), which
run each test in U-mode under a small S-mode kernel with paging on.

- New `IsaExtensions.S` (misa bit S). With it the hart has supervisor mode: sstatus, sie,
  stvec, scounteren, senvcfg (reads 0), sscratch, sepc, scause, stval, sip, satp, and
  medeleg / mideleg. mstatus gains SIE, SPIE, SPP, SUM, MXR, TVM and TSR; on RV64 it shows
  SXL.
- Traps: an exception or interrupt that happens in S or U and is delegated goes to S-mode
  (`TrapHandling.EnterTrap`); a trap never goes to a lower privilege. SRET is illegal in U
  and with TSR. MPP is WARL: 10 reads back 11, and 01 reads back 00 without S.
- Interrupts for M come before those for S; within each the order is MEI, MSI, MTI, SEI,
  SSI, STI. A delegated interrupt is never taken in M. mip.SEIP reads as the software bit
  ORed with the platform line (`CSRFile.SetSupervisorExternalLine`); CSRRS and CSRRC change
  only the software bit (`CSRFile.ReadModifyWriteBase`).
- WFI in U-mode is illegal when the hart has S. SFENCE.VMA is illegal in U and with TVM;
  TVM also makes satp illegal in S. A U-mode counter read needs scounteren as well as
  mcounteren. The trigger's `s` bit now matches in S-mode.
- New `PageTranslation`: one walker for Sv32 (RV32) and Sv39 (RV64), with SUM and MXR.
  A and D are set by the hardware when a leaf lacks them. PTE reads and writes are
  PMP-checked as S-mode accesses. Page faults for reserved bits, for D, A or U set in a
  pointer PTE, and for a misaligned superpage. satp keeps Bare plus Sv32 or Sv39; a write
  of another mode is ignored. ASIDLEN is 0.
- A 256-slot direct-mapped translation cache (`TranslationCache`). Permissions are checked
  again on every hit; SFENCE.VMA and every satp write empty it.
- Paging is built into `MemoryAccess`, not an `IAddressTranslator`: that interface carries
  32-bit addresses, and Sv39 virtual addresses are 39 bits. A translator, when set, still
  runs after paging.
- PMP faults now report the virtual address in mtval / stval.
- `RiscVRegisters` shows the S CSRs, medeleg and mideleg in a new "Supervisor" group. On a
  hart without S they read 0 and a write changes nothing.
- New `CpuRiscVSupervisorTests` (42 tests). `RiscVOfficialTests` runs the si suites and
  the ui/um/ua/uc "v" suites; a "v" test also has to end with satp in a paging mode. Its
  RAM is now at least 1 MiB, because the "v" kernel takes user pages from past its own
  image.
- `build-guests.sh` builds the "v" tests with the bare-metal GCC and picolibc's headers.
  uzba/uzbb/uzbs are left out of the "v" build: that GCC (10.2) does not know Zba, Zbb or
  Zbs.
- Perf (Release): ADDI loop 32.9M instr/s, mix 28.6M (the rows in `perf-history.jsonl`), measured while another session ran
  a long test suite on the same box. An A/B under the same load, with and without the
  paging check in `MemoryAccess.ToPhysical`, alternated three times, showed no measurable
  difference (with: 32.1M to 33.4M ADDI, 28.9M to 29.2M mix; without: 31.5M to 33.4M,
  28.2M to 28.9M). The gap to 0.12.0's 35.0M / 31.5M is the box, not this change.

## 0.12.0 — A (atomics)

All 29 rv32ua/rv64ua riscv-tests pass (on IMC plus A).

- `IsaExtensions.A` is implemented: LR.W/SC.W and the nine word AMOs; RV64 also LR.D,
  SC.D and the doubleword AMOs. The W forms sign-extend the old word into rd on RV64.
- LR registers a reservation on the physical bytes it read
  (`CpuStateRiscV.ReservationAddress` / `ReservationSize`). SC stores only when the
  reservation covers every byte it writes, and drops the reservation either way.
- Traps: a misaligned LR is a load address-misaligned exception; a misaligned SC or AMO
  is a store/AMO address-misaligned one (the spec also allows an access fault here). LR
  faults as a load; SC and the AMOs fault as a store, including the read half of an AMO.
  An AMO needs read and write permission. A trigger matches an AMO as a load or a store.
  A failed SC is still checked like a store, which the spec allows.
- aq and rl change nothing: one hart, every access in order.
- Presets `RV32IMA`, `RV32IMAC` and `RV64IMAC` now build; `RV32GC` and `RV64GC` still
  throw (F and D).
- New `OpcodeFormat.LoadReserved` and `OpcodeFormat.Atomic`; the disassembler prints the
  `.aq`, `.rl` and `.aqrl` suffixes.
- New `CpuRiscVAtomicTests` (17 tests). `RiscVOfficialTests` runs the ua suites. Old tests
  that listed A as not implemented now test that the A presets build, and the misa test
  expects the A bit.
- Perf (Release): ADDI loop 33.6M to 35.0M instr/s, mix 30.6M to 31.5M, same as 0.10.0.

## 0.11.0 — time CSR

- New `CSRFile.Time` (`TimeSource` delegate): the platform's mtime. `time` and, on RV32,
  `timeh` exist when Zicntr is on and a source is set, read it, and are read-only; U-mode
  needs `mcounteren.TM`. Without a source they do not exist (illegal instruction), as
  before. The RISC-V virt machines set it to their CLINT.
- New `CpuRiscVTimeCsrTests` (6 tests).

## 0.10.0 — Zba, Zbb, Zbs

All 69 rv32/rv64 uzba, uzbb and uzbs riscv-tests pass (on IMC plus the extension).

- `IsaExtensions.Zba`, `Zbb` and `Zbs` are implemented, each on its own flag.
- Zba: sh1add, sh2add, sh3add; RV64 also add.uw, sh1add.uw, sh2add.uw,
  sh3add.uw and slli.uw.
- Zbb: andn, orn, xnor, clz, ctz, cpop, max, maxu, min, minu, sext.b, sext.h,
  zext.h, rol, ror, rori, orc.b, rev8; RV64 also clzw, ctzw, cpopw, rolw, rorw,
  roriw.
- Zbs: bclr, bclri, bext, bexti, binv, binvi, bset, bseti.
- Zbc (clmul, clmulh, clmulr) is not part of this step; its flag still throws.
- Decode table: a second-level index first tries the bits every instruction in the
  slot fixes, as before. When those cannot tell the instructions apart it indexes
  every bit where two of them disagree. OP-IMM funct3 001 needs this: clz, ctz,
  cpop, sext.b and sext.h differ only in bits 24:20, which SLLI uses for its shift
  amount. Every other slot keeps its old index.
- New `OpcodeFormat.Unary` (`clz rd, rs1`).
- `RiscVOfficialTests` runs the uzba/uzbb/uzbs suites; its extra parameter is now
  the set of extensions on top of IM. New `CpuRiscVBitmanipTests` (47 tests):
  results at the edges (zero input, bit 31 on RV32, the word forms), gating per
  flag, and every SLLI/SRLI/SRAI shift amount still decoding.

## 0.9.0 — C (compressed instructions)

rv32uc and rv64uc pass, and every rv32/rv64 ui, um and mi test passes twice: on
IM and on IMC (310 official runs).

- `IsaExtensions.C` is implemented. `misa.C` follows the flag.
- Each 16-bit instruction has one expander in `Instructions/Compressed.cs`,
  tagged `[Compressed(Mask, Match, Mnemonic, Xlen)]`, that returns the 32-bit
  instruction it stands for, or 0 for a reserved code. The decode table runs
  every expander over all 65536 codes once when it is built and checks that each
  result decodes in the 32-bit table. While instructions run a 16-bit code costs
  one array read, then the normal 32-bit handler runs.
- Patterns may overlap only when one fixes every bit of the other and more; the
  more specific one wins (C.EBREAK inside C.JALR inside C.ADD, C.ADDI16SP inside
  C.LUI). Anything else throws when the table is built.
- Reserved codes are illegal, with the 16 instruction bits in `mtval`: all zeros,
  C.ADDI4SPN/C.ADDI16SP/C.LUI with a zero immediate, C.LWSP/C.LDSP and C.JR with
  register 0, C.ADDIW with rd 0, and on RV32 a shift amount with bit 5 set.
- The floating-point forms (C.FLD, C.FSD, C.FLW, C.FSW and the SP forms) are
  illegal until F and D exist.
- With C, PC advances by 2 for a 16-bit instruction, so C.JAL and C.JALR link
  pc+2. Branch and jump targets need only be 2-byte aligned, and `mepc` keeps
  bit 1. Without C nothing changes: targets must be 4-byte aligned and `mepc`
  clears bits 1:0.
- With C the fetch reads 16-bit parcels and reads the second only for a 32-bit
  instruction. A 32-bit instruction can now cross a page or PMP boundary; a fault
  on its second half reports pc+2 in `mtval` with `mepc` on the instruction. The
  execute trigger checks each parcel.
- New `CpuStateRiscV.InstrPc`: the address of the running instruction. Branches,
  JAL and AUIPC use it instead of `PC - 4`. New `CSRFile.IalignMask`.
- New public `MemoryAccess.FetchCompressed` and
  `RiscVInstructionset.DecodeCompressed`.
- Disassembler: a 16-bit instruction prints its own name with the operands of
  its expansion (`c.li a0, zero, 1`), and a range steps 2 or 4 bytes.
- Tracer: the trace event length is 2 or 4.
- `RiscVOfficialTests` runs the uc suites on IMC and the ui/um/mi suites on both
  IM and IMC. New `CpuRiscVCompressedTests` (65 tests): expansions worked out by
  hand from the spec's bit layouts, reserved codes, PC and link behaviour, the
  alignment rules, the second-parcel fault, disassembly.
- Perf, RV32I without C, Release, i7-12700, HEAD and this code run alternately.
  With optimised code (`DOTNET_TieredCompilation=0`, 5 rounds, medians): mix
  11.30 ns/insn before, 10.96 after; ADDI loop 10.01 before, 9.70 after. No
  slowdown. The perf tests as they run by default report about 3x slower (mix
  about 30 before, 32 after) because their 1M-instruction window, about 30 ms,
  runs before the runtime has produced optimised code: a JIT dump of the run holds
  only Tier0 code for `ExecuteOne`. The extra C lines cost about 7% there, in
  unoptimised code only. That is a fault of the harness.

## 0.8.0 — RV64I and RV64M

All 84 rv64ui/um/mi riscv-tests pass, all 70 rv32ui/um/mi still pass, and all
532 package tests.

- New presets `RV64I` and `RV64IM`, and a constructor
  `CpuRiscV(bus, Xlen, IsaExtensions)`. `RV64IMAC` and `RV64GC` throw until A, C,
  F and D exist. `CpuRiscV.Xlen` says which width runs.
- The decode table is built per (width, extension set). `[Opcode]` takes
  `Xlen = Rv32 | Rv64` and may be repeated: SLLI/SRLI/SRAI have one row per width
  (RV64 has a 6-bit shift amount).
- RV64I: LWU, LD, SD, ADDIW, SLLIW, SRLIW, SRAIW, ADDW, SUBW, SLLW, SRLW, SRAW.
  RV64M: MULW, DIVW, DIVUW, REMW, REMUW, and 64-bit MULH/MULHSU/MULHU.
- Addresses are 64 bits in the CPU. The bus is still 32 bits, so an RV64 access
  above 4 GiB raises the access fault of its kind (fetch 1, load 5, store 7), as
  for an address with nothing behind it. A doubleword is two 32-bit transfers,
  low word first; misaligned loads and stores handle 8 bytes.
- CSRs are 64 bits on RV64: `misa.MXL` = 2 in bits 63:62, `mstatus.UXL` reads 2,
  the `mcause` interrupt bit is bit 63, `mcontrol` type sits in bits 63:60,
  `mcycle`/`minstret` are read and written whole, an even `pmpcfg` holds 8
  entries and `pmpaddr` 54 bits. `mstatush`, `menvcfgh`, the `*h` counters and
  the odd `pmpcfg` do not exist on RV64.
- `CSRFile.Read`/`TryRead`/`Write` and the CSR fields are `ulong`.
- Register view: x registers, PC and the XLEN-wide CSRs are `ulong` properties,
  shown as 32 bits on RV32 and 64 on RV64. The `[Register("PC")]` view is the new
  `ProgramCounter`; `PC` stays the 32-bit base-class property. The odd `pmpcfg`
  are left out on RV64.
- Tracer: XLEN values print 16 hex digits on RV64.
- Shared CPU.Base: `RegisterDetail.registerValue` is `ulong` with a 64-bit
  constructor (approved 2026-10-28), and `DisassemblyTracer` gained a `ulong`
  `AppendHex`; `AppendRegister` takes `ulong`.
- 8 older test lines changed `uint` to `ulong`, types only, no assertion touched
  (approved 2026-10-28): RV32M 245 and 256, Privilege 303, 422, 482 and 495, Pmp
  317, RegisterView 52. Two lines in `CpuRiscVExtensionTests` (115, 148), new in
  0.7.0, had the same change.
- `RiscVOfficialTests` also runs the rv64 suites on `RV64IM`; an rv64 ELF must be
  ELF64, an rv32 ELF must still be ELF32.
- Release perf, RV32I, i7-12700, while another session ran Sun tests (box 40-50%
  busy): ADDI loop 36-39 ns/insn, mix 38-40 ns/insn. Against the 0.7.0 code built
  the same way and run alternately under the same load: ADDI loop the same
  (29.2-30.0 against 29.3-29.6 in the quietest round), mix 1-2 ns slower
  (32.0-33.1 against 30.7-31.3), inside the run-to-run spread. The higher
  absolute numbers are the load, not the code.

## 0.7.0 — One flag per extension

- `IsaExtensions` is a `ulong` with one bit per extension: M, A, C, F, D,
  Zifencei, Zicntr, Zihpm, Zba, Zbb, Zbc, Zbs, Zicond, Zicbom, Zicboz, Sstc,
  Svinval, Zfh, V, H. I and Zicsr have no flag; they are always there.
  `Implemented` = M, Zifencei, Zicntr, Zihpm.
- New constructor `CpuRiscV(bus, IsaExtensions)`. A flag outside `Implemented`
  throws `NotSupportedException` naming it. `Level` is null for a CPU built from
  flags.
- `RV32IMA`, `RV32IMAC` and `RV32GC` now map to their real flags and so throw.
  Before, they were quietly reduced to RV32IM.
- Each preset now includes Zifencei, Zicntr and Zihpm.
- Zifencei: `fence.i` is illegal without it.
- Zicntr: `cycle`, `instret` and their `*h` halves exist only with it.
- Zihpm: `hpmcounter3-31` and their `*h` halves exist only with it.
- The machine counters exist either way.
- `misa` also shows V and H when set.
- `Tables_AreSharedPerExtensionSet` now compares against the CPU's own flags,
  because the base preset is no longer `None` (approved 2026-10-28).
- Release perf on the i7-12700 (box about 10% busy): ADDI loop 29-31 ns/insn,
  mix 30-32 ns/insn on repeat runs. The first run straight after a build
  measured 44-45 and 39 ns, both times; the hot path did not change here.

## 0.6.0 — Misaligned access, PMP, one Sdtrig trigger

All 70 rv32ui/um/mi riscv-tests pass, and all 349 package tests.

- 9 older tests pinned the replaced behaviour and were rewritten (approved
  2026-10-28): the U-mode tests now grant a PMP region first, as boot firmware
  does (`EnterUMode`); `PmpCsrs_ExistAndReadZero` became `PmpCsrs_KeepWhatIsWritten`;
  `Lw/Sw_MisalignedRaisesException` became `Lw_Misaligned_LoadsInHardware` and
  `Sw_Misaligned_StoresInHardware`.

- Misaligned halfword and word loads and stores are done in hardware, one byte
  at a time, little-endian. A fault on any byte traps with that byte's address
  in `mtval`; a misaligned store checks every byte before writing any, so a
  fault writes nothing. The aligned path costs one test.
- PMP: 64 entries, four-byte grain (G = 0). `pmpcfg0-15` and `pmpaddr0-63` with
  OFF, TOR, NA4 and NAPOT matching, the L bit (locks the entry and the
  `pmpaddr` below a locked TOR, and applies it to M-mode), the lowest-numbered
  matching entry decides and must cover every byte, and a U-mode access that
  matches nothing fails. Checked on the physical address after translation; a
  refusal is the access fault of that kind. M-mode with no locked entry skips
  the check after one compare. R=0 W=1 is made legal by clearing W.
- Sdtrig: one trigger, an mcontrol (type 2) address match on execute, load or
  store, in M and/or U mode, match equal, greater-or-equal or less-than. It
  raises a breakpoint exception before the instruction or access, with the
  matched address in `mtval`, and sets `hit`. It does not fire in M-mode while
  `mstatus.MIE` = 0. `tselect`, `tdata1`, `tdata2` and `tinfo` (version 1)
  exist; `tdata3`, `tcontrol` and Debug Mode do not.
- `ExecuteOne` now calls `CheckBreakpointAndHaltIfHit`, like every other CPU,
  so RetroCore debugger breakpoints pause the hart; `ExecuteMany` stops on the
  pause. Measured cost: about 2 ns per instruction in the ADDI loop.
- Register view: a `PMP` group (`pmpcfg0-15`, `pmpaddr0-63`) and a `Trigger`
  group (`tdata1`, `tdata2`).
- Release on the i7-12700, with other work holding the CPU about 37% busy: ADDI
  loop 31-35 ns/insn, mix 34-43 ns/insn. Under the same load, without the
  debugger check: ADDI 28-30, mix 30-32. Before the trigger and the debugger
  check, on a quieter box: ADDI 25-27, mix 26-28.

## 0.5.0 — Official tests, instruction trace, perf mix

- `RiscVOfficialTests` runs the riscv-tests `rv32ui`, `rv32um` and `rv32mi` "p"
  ELFs (commit 3df703cd52d5): load at 0x80000000, run to the `tohost` write, pass
  on 1. Four ELFs are committed in `tests/assets/riscv-tests` (with the
  riscv-tests licence); the full set comes from the RiscV media root, and a
  missing media root is a failing test, not a skip. 67 of 70 pass. Red: `rv32mi-p-pmpaddr` (no PMP entries), `rv32mi-p-breakpoint`
  (no Sdtrig triggers), `rv32ui-p-ma_data` (misaligned accesses trap).
- `RiscVTracer` (from `CreateDisassemblyTracer`): one line per instruction with
  PC, instruction word, disassembly, the registers it changed, any trap it took
  and a privilege change. An interrupt starts the next line. `TrapCount` on the
  state counts trap entries; it is touched on the trap path only.
- Perf gate: a load/store/branch/jump mix next to the ADDI loop. Release on the
  i7-12700: mix 35.15 ns/insn, ADDI loop 43.35 ns/insn.
- Register view: the CSR group adds `priv`, `mcounteren`, `mcountinhibit`,
  `mcycle`, `minstret` (64-bit), `mvendorid`, `marchid`, `mimpid`. `misa` and
  `mip` are shown read-only, as they are to software. A debugger edit of a
  counter sets it without taking the next instruction's count.

## 0.4.0 — CSR rules, precise traps, counters, WFI

Spec: RISC-V ISA Manual release 20260120. Defect numbers are the RISC-V plan's.

- Traps are recorded by the handler and entered once by `ExecuteOne`, so
  `mepc` is the trapping instruction for every exception (B1), a faulting
  fetch runs nothing (B2) and a faulting load leaves `rd` unchanged (B3).
  ECALL/EBREAK no longer step PC back by hand.
- `CSRFile` rewritten: one case per CSR that exists; any other address raises
  illegal instruction, as do a privilege below address bits 9:8 and a write to
  a read-only CSR. CSRRS/CSRRC with `rs1 = x0` (or `uimm = 0`) do not write, so
  they may read read-only CSRs (B5, B10).
- WARL fields: `MPP` holds U or M only, `mepc[1:0]` read 0, `mtvec` MODE is
  Direct or Vectored, `mip` machine bits are read-only to software, `mie` and
  `mstatus` keep only fields that exist, `misa` is read-only (B6).
  `SetInterruptPending` / `ClearInterruptPending` are the platform's way to
  drive MEIP/MTIP/MSIP.
- `mcycle`, `minstret` and the `cycle`/`instret` shadows count, including the
  `*h` halves. An instruction that traps does not retire; a CSR write to a
  counter replaces that instruction's count; `mcountinhibit` CY/IR stop them;
  U-mode reads need the `mcounteren` bit (B7). `time` does not exist until a
  platform timer is attached.
- Interrupts are taken below M-mode whatever `mstatus.MIE` says (B8).
- `misa` reports U-mode (B9). `mret` below M-mode is illegal; it clears `MPRV`
  when returning below M. Loads and stores use the `MPP` privilege when `MPRV`
  is set.
- WFI waits in `StopMode.WAIT` until an interrupt is pending and enabled in
  `mie`; the hart still uses up cycles so devices run. U-mode WFI with
  `mstatus.TW = 1` is illegal.
- PMP CSRs exist with zero entries (read 0); `mhpmcounter3-31`, `mhpmevent3-31`
  read 0. `medeleg`/`mideleg`, `satp` and the debug CSRs do not exist (no S-mode,
  no debug mode).
- Fault log lines are only built when CPU logging is on.
- Perf gate (ADDI loop, Release, alternating old/new builds four times on a busy
  machine): 22.1 M instr/sec against 23.6 M for 0.3.0 measured the same way; the
  spread within each build (18-27 M) is wider than the gap.

## 0.3.0 — one decode table, 64-bit register state

- Package renamed from `CPU.RV32I` to `CPU.RiscV`.
- New decoder: each handler carries `[Opcode(Mask, Match, Mnemonic, Ext, Format)]`
  copied from the spec's opcode listing. `RiscVInstructionset` builds the table
  once per extension set (level 1 on `ir[6:2]` + funct3, a second level on the
  bits that tell a slot's instructions apart), checks every leaf's full
  pattern, and throws at construction on an overlapping or malformed pattern.
  No reflection while instructions run.
- Execution, the disassembler and the debugger read the same table.
  `RV32Decoder`, `DecodedRV32Instruction`, `OpKind`, `RV32MInstructions` and the
  hand-written switch dispatcher are gone.
- Reserved encodings now raise illegal instruction (funct7 on OP and the
  immediate shifts, JALR funct3, bits 1:0 not `11`). Before, they ran as the
  nearest instruction. Defect B4 in the RISC-V plan.
- Registers are `ulong X0..X31` read with `Unsafe.Add`; in RV32 each value is
  kept sign-extended. Width-dependent handlers are generic over `IXlen`
  (`Rv32` today), so the width costs no branch. `PC` is `ulong`.
- x0: writes land in the slot and `ExecuteOne` zeroes it after every
  instruction, so no handler tests `rd != 0`.
- Perf gate (ADDI loop, Release, i7-12700): 39-42 M instr/sec, was 31-35 M.

## 0.2.0 — shared decoder + RV32M

- New shared decoder surface — `RV32Decoder.Decode(uint instr, IsaExtensions)`
  returns a structured `DecodedRV32Instruction` (Kind, Format, Rd/Rs1/Rs2,
  Funct3/Funct7, sign-extended Imm, Raw, IsCompressed reserved for RV32C).
  The disassembler consumes this directly so encode-recognition lives in
  exactly one place; the execute hot path retains its tight two-level
  opcode + funct3/funct7 switch (preserves 30M instr/sec).
- New `IsaExtensions` `[Flags]` enum — `None | M | A | C | F | D | All`
  selects which optional standard extensions the CPU recognises. Disabled
  extensions fold to Illegal Instruction; future agents add A / C / F / D
  by flipping their bit and adding cases under the corresponding opcode.
- `CpuLevel` extended with `RV32IM` + `CpuLevelExtensions.ToExtensions()`
  helper that maps published variant levels onto the `IsaExtensions`
  bit-mask. Future levels (IMA / IMAC / GC) currently downgrade to M.
- RV32M extension implemented per spec §7 — MUL, MULH, MULHSU, MULHU,
  DIV, DIVU, REM, REMU. Semantics ported verbatim (incl. divide-by-zero
  and signed-overflow behaviour) from `Emulated.HW/RISC/CPU/RISC-V/
  Instructions.RV32M.cs` with comments preserved.
- `misa` CSR now reflects the active extensions — M bit set on RV32IM.

## 0.1.0 — initial v1 port

- RV32I base integer instruction set (40 instructions): ADD, SUB, AND, OR,
  XOR, SLL, SRL, SRA, SLT, SLTU + I-type variants (ADDI, ANDI, ORI, XORI,
  SLLI, SRLI, SRAI, SLTI, SLTIU) + loads (LB, LH, LW, LBU, LHU) + stores
  (SB, SH, SW) + branches (BEQ, BNE, BLT, BGE, BLTU, BGEU) + jumps (JAL,
  JALR) + upper-immediates (LUI, AUIPC) + system (ECALL, EBREAK, FENCE).
- Zicsr CSR access (CSRRW, CSRRS, CSRRC + immediate variants).
- Zifencei FENCE.I.
- Machine-mode privileged: MRET, WFI, mstatus / mtvec / mepc / mcause /
  mtval / mie / mip / mhartid / misa / mscratch.
- Option E address-translator plug-in surface wired into MemoryAccess
  from the first commit; PrivMode used as side-channel.
- Disassembler with ABI register names (zero, ra, sp, gp, tp, t0..t6,
  s0..s11, a0..a7) and symbolic CSR names.
- 1M-instruction perf gate via `PerfHarness.RunAndRecord`.
