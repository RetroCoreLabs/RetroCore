# Changelog — RetroCore.NativeCode

## Unreleased — the package (JIT plan step J3)

- The package is called RetroCore.NativeCode; it was RetroCore.CPU.Jit. The namespace has the same name. It is no
  processor, it is what the processors make their x86-64 code with.
- `X64InstructionNotes`: code that notes the instructions a block runs in a ring of 64-bit records, for the debugger's
  list of the last instructions. `X64Block.UseNotRunCount` stores how many of them did not run after all.
- `X64Assembler` takes memory operands with an index register: `__dword_ptr[rbp + rax * 4 + 64]`,
  scale 1, 2, 4 or 8, any index but rsp (new struct `X64Index`; a scale or index x86 cannot encode
  throws `ArgumentException`). New forms: ADD, OR, AND, SUB, XOR and CMP r32, m32; OR, SUB and XOR
  r32, imm; ADC and SBB r32, r32; ADD r8, imm8; BT r32, imm8; PUSH and POP r64; LAHF, SAHF, SETO; JO, JNO, JS,
  JNS; JMP m64. They are for the SPARC translator, which finds registers and cache lines by an
  index and keeps the guest's condition codes as x86 flags. Every form is checked against Iced for
  every register, the indexed operands for every base, index and scale. Code generated before
  this change has the same bytes.
- `CodeMemory.TryCreate`: asks for the memory for generated code and returns null and one line for the user where the
  computer cannot run it or gives none.
- `X64Block.UseLeaveByte` and the `loop` argument of `Head`: a loop inside a block ends when a byte in the CPU's state
  is not 0.
- Direct jumps between blocks. `X64Block.UseExitSites(siteOffset)` makes every `ChainTo` and
  `ChainToPage` exit a patch site in place of its cache lookup: a 32-bit store of the site's own
  offset in the code pages (filled in by `FillSites` before the code is written), then the exit;
  `JumpTo` gives the 5-byte `jmp rel32` the CPU writes over the site once it has found the target
  block. A `ChainToPage` exit still looks its page up first, every time. Without `UseExitSites`
  the exits are as before. New `ExecutableMemory.NextAddress` (where the next `Write` lands) and
  `Patch` (writes over code already written, through the writable view, flushing the
  instruction cache on Windows), and `X64Assembler.OffsetOf` (where a label landed in the last
  layout). Tests: 67/67 (seven new: the site stores its offset and, once patched, jumps
  straight on; `JumpTo`'s bytes and reach; `OffsetOf`; `NextAddress`; `Patch` in and out of the
  code). Measured 2026-11-02 by sampling billions 9 to 28 of the RISC-V desktop boot: exits fell from
  21.9% to 14.6% of the time in generated code (7.8% to 4.6% of the run), generated code from
  35.8% to 31.2% of the run; the stretch took 117.6 s against 136.1 s, under another machine load,
  so that is not a speed result.
- `JitBlockCache` keeps a set's ways side by side: way w of set s is entry `(s << log2 ways) + w`,
  so a 4-way set is one 256-byte stretch in one memory page. Before, the ways were laid out way
  after way (`w * sets + s`), and a lookup that went past way 0, as every lookup of a start not
  yet hot does, read four entries 4 MiB apart. The ways must now be a power of two; generated
  code finds a set with `SlotShift` (`EntryShift` plus log2 of the ways) in place of
  `EntryShift`. Measured 2026-11-02 by sampling billions 9 to 28 of the RISC-V desktop boot: the
  lookup and its byte compare (`FindJitBlock`, `SequenceEqual`) fell from 20.5% to 17.4% of
  the samples, generated code rose from 32.1% to 36.6%; a wall time could not be taken, another
  test run shared the machine. Tests: 60/60 (one new); RISC-V CPU 2247/2247; the JIT-on/off
  gates (xv6 boot, first 2 billion desktop-boot instructions) pass.
- J7b: `X64Assembler`, our own x86-64 assembler, replaces Iced in the package, which now depends
  on nothing. It writes each instruction's bytes as the translator calls it and lays the jumps
  out at the end, the way `X64Code` did (short where the all-long layout already reaches), so
  there is no instruction object per call and no second encoding pass. Registers, memory
  operands (`__qword_ptr[r10 + 8]` and the other sizes, one base plus a displacement) and labels
  are `X64Reg64`/`X64Reg32`/`X64Reg16`/`X64Reg8`, `X64Memory` and `X64Label` from
  `X64Registers`; the method names are x86's, as Iced's were. Only the forms the translators use
  exist, so a form it lacks is a compile error. Each is the manual's shortest: `add rax, 1` takes
  the 8-bit immediate (Iced wrote a 32-bit one), and `mov r64, imm` is a 5-byte 32-bit move for 0
  to 0xFFFFFFFF, a 7-byte sign-extended one for other 32-bit values and the 10-byte form only
  beyond (Iced always wrote 10 bytes). API changes: `X64Code.Assemble` takes an `X64Assembler`
  and a label by value; `X64Code.FirstArgument`/`SecondArgument`, `X64Block.State`/`Count`/
  `Budget` are `X64Reg64`; `X64Block.Asm` is an `X64Assembler`; the `X64Block` constructor no
  longer checks the assembler is 64-bit, since this one is nothing else (its test is gone with
  the case). Tests: `X64AssemblerTests` writes every form with both assemblers for every
  register, eleven displacements and eighteen immediates, and requires Iced's bytes, or, where
  ours is shorter, the same instruction with the same operands once Iced decodes both; also the
  SIB and displacement bases and the byte registers that need a REX, each against the bytes the
  Intel manual gives. Iced is now a package of the test project only. 59/59.
- `JitBlockCache.CountsLost` and `EntriesLost`: starts with no code whose entry a new start took
  while they were counting towards the threshold, and the entries they had counted (9 million
  starts, 254 million entries over 40 billion desktop-boot instructions). Keeping those counts
  apart from the entries was tried and made the boot slower; the measurement is in `Enter`'s
  remarks. `ExecutableMemory.Start`: the first byte of the code pages, for measurements.
- `JitBlockCache` holds several blocks per set (new `ways` argument, 1 by default) and finds one
  with `Lookup(pc, context, addressSpace, guest)`: a block with code whose guest bytes match is
  taken first, then a block for the PC with no code yet (which keeps counting its entries), else
  a new block is started in the set's least recently used entry with no code, or, when every
  entry has code, in its least recently used entry (a start entered a few times does not push
  code out: over 40 billion desktop-boot instructions this cut blocks with code dropped from
  6,000 to 12,000 per billion to 0 to 2,500, and blocks made by about half). The block found is
  moved to the set's first entry, which is where `Slot`, `SlotAddress` and generated code look,
  so chaining code is unchanged. Blocks for one PC with different guest bytes (two processes with
  different code at one virtual address) now live side by side instead of pushing each other out.
  New counters `Evictions` (blocks with code dropped from a full set) and `Mismatches` (a block
  for the PC passed over for its bytes). Tests: two codes at one PC both kept, the found block
  moved to the front, the least recently used dropped from a full set, and a block with no code
  counted across lookups.

- Linux x86-64: `ExecutableMemory.IsSupported` is true there too. The two views are of a
  `memfd_create` memory file mapped `MAP_SHARED` read-write and read-execute, closed once both
  exist; `MFD_EXEC` is asked for (Linux 6.3 and later, for hosts whose `vm.memfd_noexec` would
  refuse an executable mapping) and dropped when the kernel rejects it as unknown. No
  instruction-cache flush there: x86-64 needs none. New `X64Code.FirstArgument` and
  `SecondArgument`, the registers a block's two arguments arrive in (rcx and rdx on Windows, rdi
  and rsi under the System V ABI); `X64Block.Begin` takes them from there. Generated code still
  changes only rax, rcx, rdx and r8 to r11, which both conventions let a callee change. Tests:
  the protection test reads `/proc/self/maps` on Linux; the code-running tests take their
  arguments from the new registers. Run under WSL2 (Linux 6.18): this package 35/35 and the
  RISC-V JIT tests 229/229; Windows unchanged, 35/35. The fallback for kernels before 6.3 has not
  run on such a kernel.

- J6: `ExecutableMemory` is one pagefile-backed section mapped twice, read-write for `Write` to
  copy code in and execute-read for the addresses it hands out, so writing a block no longer
  changes any page's protection (two `VirtualProtect` calls per block before). No address is
  ever writable and executable at once. The code must be position-independent, which
  `X64Code.Assemble` already makes it. A new constructor
  `X64Block(pcOffset, cache, context, addressSpace, assembler)` writes the block with an
  assembler the caller keeps, emptied first, so the instruction list does not grow from nothing
  for every block. Measured on the first 2 billion RISC-V desktop-boot instructions (one profile
  each): making blocks 518 ms before, 405 ms after; writing them 186 ms, 91 ms; the list growth
  about 70 ms, none. The boot's speed did not change measurably (five rounds each: 446.9 million
  a second before, 438.8 after, single runs 417.7 to 453.4).

- J7: a block can go on into a block in another guest page. `X64Block.UseFetchTable(fetches,
  ramBaseOffset, pageOffset)` gives it a `JitPageTable` of the pages the CPU allows that for;
  `ChainToPage(pc)` is `ChainTo` for a PC in another page, and `ChainIndirect(rax)` the same for a
  PC known only at run time (a jump through a register). Both look the target's page up in the
  fetch table and write its host address as the page being run before jumping to the target's
  chain entry, which compares its guest bytes there; a page not in the table leaves. For the run
  time lookup, `JitBlockCache.Address`, `SlotMask` and `EntryShift` give where an entry is.
- J6: `X64Code.Assemble` no longer uses Iced's block encoder. It encodes every instruction but
  the jumps once with Iced's encoder and lays out the jumps to the assembler's own labels
  itself: short (`EB`, `70+cc`) when the target is in reach with every jump at its long size,
  long (`E9`, `0F 80+cc`) otherwise. A jump to a label that is not placed throws. Translating
  the first 2 billion desktop-boot instructions' blocks took 410-435 ms instead of 870-968 ms.
- J6: one block's code can go on into another's in the same call. `X64Block.ChainTo(pc)` is an
  exit that looks the entry for `pc` up in the cache, checks its PC and both key words against
  the block's own (the new constructor `X64Block(pcOffset, cache, context, addressSpace)`), and
  jumps to its `JitBlock.ChainEntry`; anything else leaves as `ExitTo` does.
  `X64Block.ChainEntry(...)` gives a block that entry: it checks a stop byte in the state, a
  page's host address in the state, and the block's guest bytes in that page (as constants in the
  code), leaves with nothing run when one fails, and counts the jump. `Finish(out int)` returns
  where the chain entry landed (`X64Code.Assemble(assembler, ref label, out offset)`).
  `JitBlockCache` keeps its entries in a pinned array, so `SlotAddress(pc)` stays the same for
  the life of the cache, and publishes `PcOffset`, `ContextOffset`, `AddressSpaceOffset` and
  `ChainEntryOffset`; `Start` clears `ChainEntry`.
- J6: `JitBlock.FirstSegment`, how many instructions a block's first segment charges to the step
  budget, so a CPU can skip calling code that would run nothing with the budget it has left;
  `JitBlockCache.Start` resets it.
- J6: `JitBlock.Instructions`, how many guest instructions a block's code translates (0 for the
  "leave at once" code), so a CPU can skip calling code that runs nothing.
- J5: `JitPageTable`, a table in native memory that generated code looks guest pages up in
  before it reads or writes guest RAM itself: 16-byte entries (the page number plus 1, and the
  page's offset in the RAM array), `Fill`, `TryFind`, `Forget` one page, and `Clear`, which clears
  only the filled slots while there are at most 64 of them.
- J4: `X64Block`, the shared shape of a block: registers r10 (state), r11 (count) and r9
  (budget), segment heads that charge a whole segment to the budget before it runs
  (`Head`), exits to a fixed or a computed guest PC (`ExitTo`, `ExitWith`) that store the PC and
  return the count, and `Finish`, which writes the exit stubs and assembles.
- J4: `JitBlockCache` keeps a copy of the guest bytes each block was made from (`Keep`, in a store
  of 4 MiB by default) and compares it on entry (`Matches`); `JitBlock` gains `FirstByte` and
  `ByteCount`.
- `ExecutableMemory`: pages for generated x86-64 code, written while read-write and made
  execute-read before they run. Windows x64 only; `IsSupported` says whether this host has it.
- `JitBlockCache` and `JitBlock`: blocks found by guest PC and two key words, with an entry count
  for choosing which code is hot enough to translate.
- `X64Code`: Iced assembler output to bytes, and the "leave at once" block that runs nothing
  (since J7b, `X64Assembler` writes the bytes).
