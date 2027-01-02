# Changelog

All notable changes to `RetroCore.CPU.MC68K`.

## Unreleased — CALLM and RTM, and more clocks of the 68040 and 68060

- CALLM and RTM do their work on the 68020, with its clocks, and are an illegal instruction on every other CPU, the
  68030 included. Type $01 modules, which need access control hardware, give a format error.
- 68040: a MOVE16 right behind another takes eight clocks more.
- 68060: an operand that is not aligned takes one clock more to read and two to write, in cached pages.

## Unreleased — one build, and it counts clocks

- `FastMode`, the package `RetroCore.CPU.MC68K.Fast` and `MC68KCpu.CountsCycles` are gone. Every instruction returns its
  clocks, and a normal test run includes all tests of the clocks.

## Unreleased — options in the constructor

- The constructor takes `CpuOptions` as its last parameter, as every CPU does. The timings are `Normal` and, up to the
  68030, `Accurate`; `RunsAs.Timing` is `Accurate` while an access clock is attached. `Replace` keeps the options.

## Unreleased — Musashi credited

- The README, the licence and the source files say that this package is based on a port of Karl Stenerud's
  Musashi. `THIRD-PARTY-NOTICES.txt` holds its licence and MAME's, and is in the package and in the DLL.
- New page: `src/docs/CSharp-Templates.md`, how the C# templates work and how they differ from Musashi's.

## Unreleased — faster, with the same clocks and accesses

- **`RoutineTable`**: an instruction is called through the address of its routine, not through a delegate, and all
  CPUs of one level share the table (512 KB). Test `RoutineTableTests`.
- **`SavedRegisters`**: the registers a bus or address error puts back are kept as one block. Test
  `SavedRegistersTests`.
## Unreleased — break points on physical addresses

### Added
- The debugger can stop at a physical address, and only under one root pointer of the 68030 (`root:0x10000`) or in one
  context of a Sun MMU (`context:3`).

## Unreleased — reset turns the 68030 MMU off

### Changed
- **The core counts cycles by default** (`FastMode` now defaults to false; pass `-p:FastMode=true` for
  the old build). Every 68000-family machine passes either way. The compact Macs now see real time,
  so the ROM's forty-frame start-up beep lasts 0.70 s as on the machine (was 0.36 s), 2026-11-03.
  The timings are 68000 tables only; the 68030 has none yet.

- **`Reset` clears the E bit of TC and `MmuEnabled`** before it fetches the reset vectors, as
  the MC68030 User's Manual says a reset does (section 9, translation control register). A
  warm reset of a Macintosh IIci whose ROM had enabled the MMU fetched the reset vector through
  the previous run's page tables and took a bus error at address 0 (2026-11-02). Test
  `MmuTests.Reset_TurnsTranslationOff_AndFetchesTheVectorsUntranslated`.

## Unreleased — 68881 FMOVEM direction and register-list order, operand sizes

- **FMOVEM of the data registers ran backwards.** Bit 13 of the extension word is
  the direction (0 = memory to registers, 1 = registers to memory; 68030/68881
  reference, FMOVEM data registers, p. 489), and the dispatcher had the two
  swapped. The Macintosh IIci ROM's SANE pushes one register with `F227 E001`;
  that ran as a load through the 4-byte address step, A7 moved by 4 instead of
  12, the routine returned through a stack 8 bytes off and System 7's Installer
  bombed with "bad F-Line instruction". Fixed; the IIci now runs the Installer.
- **Register-list mask order** (same page, p. 490): predecrement mode bit 7 =
  FP0 ... bit 0 = FP7, every other mode bit 7 = FP7 ... bit 0 = FP0, and memory
  always holds FP0..FP7 upward. Both forms were reversed.
- **12-byte and 8-byte operands step -(An)/(An)+ by their own size**: FMOVE.X,
  FMOVE.P and FMOVEM (12 bytes) and FMOVE.D (8 bytes) went through the generic
  byte/word/long address helper as 4 bytes. Also the multi-register FMOVEM of the
  control registers (4 bytes each).
- The FPU tests that encoded the swapped direction and reversed masks were
  corrected against the reference; new tests pin the ROM's push and the operand
  steps.

## Unreleased — 68030 instruction cache

- **68030/68020 on-chip instruction cache** — previously `CACR` was stored but
  the cache was never implemented, so instruction fetches always re-read RAM.
  That diverged from real silicon (and MAME): a tight loop whose backing RAM is
  overwritten under it (self-modifying code, or a data write that aliases the
  same physical via a different logical address) keeps executing the cached
  instructions until an explicit flush. Now implemented as a 256-byte / 128
  word-entry direct-mapped, **logical-address-tagged** (addr 31..8 + FC2) cache
  in `CpuState` (`ICacheTag`/`ICacheWord`/`ICacheEnabled`), consulted by
  `MemoryAccess.FetchWord`/`FetchLong`. **EI-gated**: completely inert when
  `CACR` bit 0 (EI) is clear, so the cache is a no-op for every existing test and
  every machine that doesn't enable it. `MOVEC` to `CACR` gates the cache (EI) and
  flushes it (CI/C, bit 3); the cache does not snoop data writes (no coherency),
  matching the 68030. Fixed the Mac IIci boot crash where the built-in-video
  RAM-test loop self-overwrites its own RAM. Full suite 1573/0.

## Unreleased — canonical pattern completion

The 8-point CPU completion checklist from PACKAGE-STANDARD.md §9 is now
green for MC68K. The hot path (dispatch loop, instruction handlers, EA
resolution, flag computation) is unchanged — every new surface is
additive.

- **MC68KRegisters : RegistersBase** — full `[Register]`-decorated
  reflection surface covering D0..D7, A0..A6, USP/SSP/MSP, PC/PPC/IR/VBR,
  SR (synthesised on demand via `SRHelpers.GetSR`), CCR, individual
  X/N/Z/V/C flags, mode flags (S/M/T0/T1/IPL/Stop/Halted), SFC/DFC,
  CACR/CAAR, the 68030 / 68040 MMU register set, FP0..FP7 (IEEE-754 bit
  pattern), FPCR/FPSR/FPIAR, the 68060 PCR, function-code pins, and the
  per-instruction / total cycle counters. Every property forwards
  through to the corresponding `CpuState` field; handler code keeps
  reading the struct directly.
- **`MC68KCpu.Registers`** — strongly-typed accessor; `CpuRegisters`
  (base) is the same instance via implicit upcast. `CpuBase.AddressMask`
  is now populated from the constructor.
- **ICpuTracer wiring** — canonical `TraceActive`-gated Before/After
  `TraceInstruction` calls in `MC68KCpu.ExecuteOne`. No inline
  `Logger.IsLogEnabled(Opcodes)` checks were added (none existed; the
  canonical pattern was added cleanly).
- **CpuBaseInheritanceTests** — proves base inheritance, bus identity,
  endian = BigEndian, address mask per CpuLevel, Reset semantics,
  register layout / group order / monotonic DisplayOrder.
- **TraceTests** — smoke test confirming Before/After ordering, PC
  matching, and zero invocation when `TracingEnabled` is false.
- **Perf gate** — `MC68KPerfTests` (pre-existing) continues to record
  into `perf/perf-history.jsonl` against the machine-local median. No
  absolute `perf-baseline.json` file.
