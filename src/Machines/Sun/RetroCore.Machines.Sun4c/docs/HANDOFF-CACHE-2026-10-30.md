# Sun-4c handoff, 2026-10-30: the cache works, the SS2 POST stops at a cache data compare

Work paused here so the week's effort goes to the Sun-4m. The living plan is `../TODO.md`;
this file says where things stand and what to do first when the work picks up again.

## Where it stands

- **SS1** (OpenBoot 2.9) draws its banner and Sun logo on a TurboGX+ in slot 1. Screenshot test
  green, PNG in `../screenshots/`.
- **SS1+** (ROM Rev. 1.3) passes POST, prints its banner on ttya and tries to boot from
  `le(0,0,0)vmunix`. `Sun4cSS1PlusBootTests` runs again (post_main_init is 0xFFE819A8).
- **SS2** (OpenBoot 2.9) now passes the level 14, async error data, parity, MER, TOD, cache tag,
  cache fill (0xFFE8B8F8) and parity-during-fill (0xFFE8BA34) tests, then prints

      FAILURE: Incorrect Cache Data Compare, CDATA (90000000) Exp = 00040000, Obs = fedcba98

  and goes on to "Probing /sbus@1,f8000000 at 0,0  dma esp sd st le". The test
  `OpenBoot29_Ss2_PassesTheLevel14InterruptTest` is red because "Starting real time clock"
  does not appear within 100 million instructions.
- **IPX** not rerun since the cache landed.
- No OS boots on any model.

## What was built in this stretch

- `Chips.Sun/src/Sun4cCacheArrays.cs`: the cache itself. Line size 16 or 32, the S4-Cache hit,
  fill and write rules, line states unknown / invalid / known, byte-level "known" flags for the
  data RAM. Its class remarks list every rule, where it comes from, and which ones are inferred.
- `CPU.SPARC/src/ISparcMemoryPath.cs` plus `CpuState.MemoryPath`: a machine can take every
  fetch, load and store before translation. Sun-4m does not use it (null, old path).
- `Machines.Sun4c/src/Sun4cMachine.cs`: `MemoryRead`, `MemoryWrite`, `FillLine` (section "The
  CPU's memory path"). LDA/STA with ASI 8-B go the same way.
- `Chips.Sun/src/Sun4cMMU.cs`: `LastPte`.
- `Sun4cMachineConfig.CacheLineBytes`.
- CY7C601 cycle table (`SparcTimingModel.CY7C601`) on the SS2.

## First thing to do next

1. Find the PROM code that prints "Incorrect Cache Data Compare". Search `ss2-29.rom` for the
   string, find what references it, and decode the test from its start, one instruction at a
   time (RULE #0b: read the bytes in order, do not grep for what you expect).
2. Work out what the test stores and expects. 0xFEDCBA98 is likely a pattern it stored itself;
   0x00040000 is what it wants back from data word 0x90000000. Which cache rule produces the
   wrong value (fill order, a write-hit byte lane, a write miss that should have invalidated, a
   store double, a flush, the line size) follows from the decode.
3. Fix that rule from the document, add a test that fails without the fix, and rerun the SS2.

## Open items found in this stretch (also in `../TODO.md` step 4)

- The IPX PROM declares `mmu-nctx` 0x08 (file offset 0x3C8FE); the config uses 16 contexts.
  The SS2 PROM declares 0x10. Settle before rerunning the IPX.
- The SS1, SS1+ and IPC PROM files contain no `vac-linesize` string; 16-byte lines are the
  SPARCstation 1 document's value, assumed for the SS1+ and IPC.
- These throw because no source gives them: a DVMA write to memory a valid line may hold; a bus
  timeout during a line fill; a CPU write the MMU faults (line becomes unknown); a byte or
  halfword tag access.
- The new cache tests were not proved red yet (break a rule, watch them fail).
- LDSTUB and SWAP need a writable page on their read half (S4-MMU page 2, ctl(1)); the read half
  is still translated as a plain read.

## Not committed with this work

The chip-browser hunks of the SUN3 session (Sun4cAuxIO, Sun4cCounterTimer,
Sun4cInterruptRegister, SunBwTwo, SunCgThree, Mostek48TxxRegisters and their Peek tests) were
left uncommitted for that session. Two files with its peek hunks woven into this work
(Sun4cParityRegister.cs and Mostek48T02.cs, and the parity register tests) were committed whole.
