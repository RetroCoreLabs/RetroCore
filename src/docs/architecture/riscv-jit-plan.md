# CPU JIT plan: RISC-V leftovers, then SPARC

**Next:** J8, the SPARC JIT, step 1: measure where the Sun-4m and Sun-4c boots spend their time.
The RISC-V JIT is finished as a step (2026-11-02); what is left on it is listed in section 1.

This plan holds outstanding work only. What was built, tried and measured for the RISC-V JIT
(steps J1 to J7b) is in [riscv-jit-history.md](riscv-jit-history.md), every number as it was
written; the lessons drawn from it, for the SPARC and PowerPC JITs, are in
[jit-lessons-learned.md](jit-lessons-learned.md). This plan is the JIT part of Phase 7 ("Faster
desktop boot") in [riscv-cpu-and-machines-plan.md](riscv-cpu-and-machines-plan.md).

Every step ends with the gates in [riscv-jit-history.md](riscv-jit-history.md), section 5 (the
CPU suite, the arch tests also with the JIT on at threshold 1, the boot gates with the JIT on and
off, lockstep against the interpreter), and the rules every step keeps are in its section 3.

---

## 1. RISC-V: left

Measured where the time goes after the last change (sampling billions 9 to 28 of the desktop
boot, 2026-11-02): the block lookup in C# about 15%, the hart's loop around the calls about
14.5%, the chain entry checks about 7.7%. The desktop boot to the serial login prompt took 82-99 s
with the JIT on against 49.2 s for the other emulator on the same images, before the last two
changes (set layout, direct jumps).

- A quiet-machine timing of `DesktopBoot_ToTheSerialLoginPrompt_Speed` (JIT on) against the
  other emulator's 49.2 s, not taken since the set layout and the direct jumps: the machine was
  at 96-100% from other test runs on 2026-11-02.
- The block's code size: 3,800 bytes a block, about a third of the making time and of the host
  instructions in its exits and chain entry.
- Code not yet hot is no longer the cost it was at a low threshold (106 million not-hot lookups
  at 50, 50 million at 10, against 397 million at 1000), yet the run is not faster: what the
  extra blocks cost to run and to make has to be measured before the threshold moves.
- A return-address stack or a per-JALR cache of the last target would skip the two table lookups
  of a return; worth measuring only if those lookups show up.

Behaviour to keep an eye on, both allowed by the spec, neither a defect:

- **A store into the running block's own code** is seen only the next time the block is entered,
  not after the store's next branch as a decoded run would (the hart need not see its own stores
  to instruction memory before FENCE.I, which ends a block). The lockstep test could then show a
  difference that is not a defect. None has been seen.
- **The page tables can keep a translation the hart's own cache has dropped for room.** Allowed
  until SFENCE.VMA; a guest that changes a page table without fencing would see the old page
  longer with the JIT on.

## 2. J8 — A second CPU on the shared package

SPARC (decided 2026-11-01). Decides whether a shared intermediate form pays.

**No longer blocked** (checked 2026-11-04): the other session's SPARC CPU work was committed on
2026-11-02 and 2026-11-03; only the package's speed log is uncommitted now. What follows was read
from the code on 2026-11-01, before those commits, so read `SPARCCpu.cs`, `CpuState.cs` and
`SparcTiming.cs` again before step 1. Nothing in it is measured yet. What the RISC-V JIT taught,
and what it means for SPARC, is in [jit-lessons-learned.md](jit-lessons-learned.md), section 8.

What the SPARC CPU is today, and what that means for the JIT:

- **One instruction at a time.** `SPARCCpu.ExecuteOne` fetches, dispatches through
  `DispatchTable.Primary`, advances PC/nPC and charges cycles; `ExecuteMany(targetCycles)` loops
  it. There are no decoded runs and no `ExecuteBlock`, the layer the RISC-V JIT stood on. How
  the Sun machines drive the CPU (one `ExecuteOne` per scheduler step, or `ExecuteMany`) is not
  checked yet.
- **The budget is cycles, not instructions.** Each instruction is charged by the timing model
  of the chip the machine has (`SparcTiming.cs`: L64801, CY7C601, microSPARC), including a
  load-use interlock (`LoadUseReg`). A block must charge exactly what `ExecuteOne` would, after
  every instruction, or device deadlines move. Inside a block the static costs are known when it
  is made and so is each load-use pair, since the next instruction is known; the open question
  is whether any cost depends on run-time values (a multiply or divide by operand, a cache miss).
- **Delay slots and annul.** A branch sets nPC; the next instruction runs (or is annulled) before
  the target. A block ends after the delay slot, with both PC and nPC written back. An annulled
  slot is charged one cycle (`ExecuteOne`).
- **Register windows.** A windowed register is `RegFile[WindowBase + r - 8]` (`RegisterAccess`).
  WindowBase changes only at SAVE, RESTORE, a trap, RETT and a PSR write, so a block can read it
  once at entry and end at each of those (or translate SAVE and RESTORE with the window
  overflow and underflow checks, which trap).
- **Memory through an MMU interface.** Fetches, loads and stores go through
  `CpuState.MemoryPath` (`ISparcMemoryPath`, the Sun-4c MMU and the SRMMU) with an ASI. Generated
  loads and stores need inline page tables as RISC-V's, filled by the memory path on its own
  successful translations and emptied on every MMU change (context register, a TLB flush, a page
  table write the MMU caches).

Steps, each measured before the next:

1. **Measure** the Sun-4m and Sun-4c boots: instructions a second, the share of time in fetch,
   dispatch, the MMU path and the timing model, so the first target is the real one.
2. **Decoded runs** (`ExecuteBlock`) for SPARC, as RISC-V had before its JIT: a straight run in
   one page decoded once, ended at every control transfer after its delay slot, charged with the
   timing model per instruction. Lockstep against `ExecuteOne` on the boots.
3. **Generated code** for the integer instructions, branches with their delay slots, and the
   cycle charge, on `RetroCore.CPU.Jit` (block cache, `X64Block`, `ExecutableMemory`). What
   `X64Block` assumes about RISC-V (a 64-bit PC at one offset, an instruction budget) is
   generalised here: a budget in cycles, and PC plus nPC.
4. **Loads and stores** through inline page tables fed by the memory path.
5. **Chaining** across blocks and pages, as J7.

## 3. Risks known now

- **Host support**: the back end is x86-64 only. Windows x64 and Linux x64 get the JIT; an ARM64
  host (Apple Silicon, ARM Linux) and the browser run the decoded runs.
- **Generated code cannot be stepped** in a .NET debugger, and a crash in it shows as an anonymous
  frame. Each block needs a dump of its guest instructions and its x86-64 behind an option (the
  test projects have Iced, whose formatter can print it).
- **Timing must not change with the JIT on or off**: the block shape may differ, but every device
  deadline and interrupt must land after the same instruction. The lockstep test checks this.
- **Prototypes are best cases.** On RISC-V the boot's best loop ran 19 to 28 times faster as
  generated code; the first 2 billion boot instructions 3.4 times, the desktop boot to its login
  prompt about 2.2 times. Each SPARC step measures the real boot before
  going further.

## 4. Decided

- **Changed code** (2026-10-31): each run keeps a copy of its bytes and is compared with RAM on
  entry. No writer has to be hooked, and DMA, the debugger and loaders are covered by construction.
  Ceiling 2 showed the compare costs nothing measurable on the boot, so it stays.
- **Generated x86-64, not IL** (2026-10-31, from the measurements): IL blocks were slower than the
  decoded runs on the boot (J2), and IL goes through the full optimising compiler; hand-made x86-64
  through Iced ran the hottest boot loop 19 to 28 times faster.
- **The shared package is `RetroCore.CPU.Jit`** (Ronny, 2026-10-31), as NAMING.md names new
  packages, although the packages beside it are still `RetroCore.*` until the rename.
- **Iced was a dependency of the shipped package** (Ronny, 2026-10-31): MIT, a 1.9 MB DLL in every
  app that ships the JIT. Replaced by our own writer, `X64Assembler` (Ronny, 2026-11-02, J7b);
  Iced is now in the test projects only.
- **x86-64 hosts only for now** (Ronny, 2026-10-31): Windows x64 and Linux x64 get the JIT; ARM64
  hosts and the browser keep the decoded runs.
- **J8 is SPARC** (Ronny, 2026-11-01): fixed 4-byte instructions like RISC-V, so most of the
  machinery carries over; the register windows are the new part. 68K is not next.
- **RISC-V generated-code speed before J8** (Ronny, 2026-11-02, replacing "after J8" of
  2026-11-01), measured against the other emulator on the same images. Done as far as section 1
  says; what is left there waits.
- **No per-page write counter** in place of the guest-byte compare (Ronny, 2026-11-02, not now):
  it saves at most about 8%, and a write path that forgot to count would run stale code with no
  error.
- **Direct jumps between blocks** (Ronny, 2026-11-02): built and committed.
- **The desktop with the JIT on is tried by Ronny in the app** (2026-11-01); the headless gates
  cover Linux to its login prompt and xv6.
