# Changelog

## Unreleased

- Fixed: at a data breakpoint the CPU timer and the interval timer lost the time of the instruction the stop came in. On
  machine time (`S370MachineTimeSource`), which stands still at the stop by itself, they are no longer frozen there.

- The constructor takes `CpuOptions` as its last parameter, as every CPU does. Every instruction counts one clock (`Fast`), and there is
  no JIT.
- Every instruction halfword, operand and moved block goes over the bus, watched or not. The array of real storage the
  CPU read and wrote itself is gone, so an overlay, a chip or a listener on the bus is always seen.
- The debugger can stop at an absolute address, and only under one segment table (`segtable:0x2000`).

- Interval timer updated late in the wait state (GA22-7000-4 page 49): the next timer event of a
  waiting CPU is the period that makes the count negative, not the next update, so an idle MVS
  wakes the host about 3 times in 300 ms instead of 90. Location 80 is brought up to date before
  the CPU steps and before a channel reads or stores it (`IntervalTimerWordUse`); the
  interruption comes at the same machine time as before. Tests: `S370SleepTests`.

- Fixed: TRANSLATE AND TEST (and TRTR) took an access exception for a first-operand byte the scan never
  reaches (GA22-7000-4 page 81, point 2); MVS's VTAM then ended with abend 0C4 when a scanned text lay
  within 256 bytes of a page it may not read. TRANSLATE, EDIT and EDIT AND MARK stored bytes before a
  page fault on a later second-operand byte, so the instruction ran again on a changed first operand
  (page 82). Tests: `S370OperandAccessTests`.
- Faster, no result changed: a translation-lookaside buffer (cleared by PTLB, SET PREFIX, a CPU reset
  and `ConfigureStorage`; tagged by control registers 0 and 1), instruction fetch from the block last
  fetched from, main storage read straight while the bus has no watcher, storage keys checked per
  block, one test for everything that can come between two instructions. New: `ExecuteBatch`,
  `NoteTick`, `IS370InterruptionSignal` (channels that raise a flag are asked only while it is up),
  `S370HotPathPerfTests`.
- Faster, nothing else changed: an external request the program keeps masked no longer sends every
  instruction the long way (MVS runs with one pending all the time), and an instruction in another
  block than the last one is fetched through the translation buffer. What each instruction that
  takes a whole operand at once does about access exceptions, overlap, program events and
  interruption points is in the README, the tests are `S370OperandAccessTests`.

- Faster, nothing else changed: a word or halfword inside one 2K block takes one table walk, the
  timers read the machine time only when they may be due (`S370MachineTimeSource` with a tick reader,
  `S370Cpu.TickRateChanged`), and `TakeIdleWait` / `NanosecondsToTimerEvent` let a machine skip an
  idle wait.

- No "not modeled yet" stop is left that a program can reach: DIAGNOSE codes that are not built are
  a specification exception, READ DIRECT with nothing cabled stores zeros, and with no
  time-of-day clock attached the clock instructions act as for a clock that is not operational.

- Binary floating-point group: the 100 rows that stopped the CPU now run (SA22-7832-13
  chapter 19, and the FPC and BFP/HFP conversion instructions of chapter 9). New
  `S370BinaryFloat`: exact integer IEEE arithmetic for short, long and extended, all rounding
  methods, traps with scaled results. 12 extra floating-point registers (F1, F3, F5, F7-F15)
  exist when the group is on; the base and hex-extension floating-point instructions accept
  them then. Tests: hand-worked and manual-figure cases (`S370BinaryFloatTests`) and a
  random comparison against an exact rational-number model (`S370BinaryFloatOracleTests`).

- BSM, BASSM, TAM, SAM24, SAM31, EPSW, CRT, CLRT, CIT, CLFIT and CSST function code 1 run
  (behaviour of the reference implementation in System/370 mode; write-up in
  `s370-tk5-extra-instructions.md`). Hidden 64-bit register high halves for CSST, zeroed by
  LLILF/LLILH/LLILL. Data-exception code is stored at 144 in EC mode only.
- Emulator-only extras OFF by default: host TCP/IP instruction 75 (`S370HostTcpIp`) and
  DIAGNOSE 8 host commands with an allowed-command list (`IS370HostCommands`);
  `S370Cpu.ConfigureOptionalFacilities` switches the optional groups and extras.

- Hex floating-point extension group: the 56 rows that stopped the CPU now run
  (SA22-7832-13 chapter 18, and LPDFR/LNDFR/LCDFR/CPSDR/LZER/LZDR/LZXR from chapter 9).
  `S370HexFloat` gains MultiplyAdd (exact sum, normalized, truncated), MultiplyUnnormalized,
  MultiplyAddUnnormalized (28 aligned digits, shifted-out digits take part), SquareRoot
  (digit-by-digit root, guard digit rounded), LoadInteger, ConvertFromFixed, ConvertToFixed
  (M3 rounding methods, CC 3 out of range) and PackExtendedParts. New program-interruption
  code `SquareRoot` (001D). Registers other than 0, 2, 4, 6 are a data exception, DXC 1.

- Instruction extensions as OFF-by-default facility settings (`InstructionExtension`,
  `HexFloatExtension`, `BinaryFloatingPoint`, `TurnkeyInstructionExtensions`) and
  `S370ModelProfile.With`. 134 general instructions from SA22-7832-13 run; 197 more rows stop
  loudly. Group dispatch tables for 01, A5, A7, B3, B9, C0, C2, C4, C6, C8, E3, E5, EB, EC, ED.
  With the general group on, 84/85 are BRXH/BRXLE (WRD/RDD gone). Disassembler writes the
  later formats. Relative addresses under EXECUTE follow SA22-7832-13 pages 5-11 and 5-12.

- New package. Models System/360 and System/370, register state, PSW packing, power-on
  reset values from GA22-7000-4 page 37, big-endian main storage.
