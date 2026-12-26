# RetroCore.CPU.IBM3705

The central control unit of the IBM 3704 and 3705 communications controllers for RetroCore,
written clean-room from IBM's manuals:

- IBM 3704 and 3705 Principles of Operation, GC30-3004-6 (October 1979): the main source
- Assembler, GC30-3003-2: operand formats and syntax
- 3705 Maintenance Library, SY27-0107-6: the entry of level 1, the lagging address register
- SDLC General Information, GA27-3093-2 and -3, and BSC General Information, GA27-3004-2: the CRCs

A page number in a comment is the printed page.

## What is in it

- `Ibm3705Cpu`: the 51 instructions, the five program levels, interrupt requests and masks,
  program checks and CCU checks, storage protection, the interval timer, the cycle utilization
  counter, cycle steal for the adapters, the external registers X'00' to X'7F'.
- `Ibm3705Model` / `Ibm3705ModelProfile`: 3704, 3705-I, 3705-II models E-H and J-L: the storage
  sizes IBM made, 16, 18 or 20 address bits, the cycle time (600, 1,200, 1,000, 900 ns).
- Instruction times of figure 4-1 (page 4-2), the 3704 column and the 3705 column, L and ST one
  cycle longer with Extended Addressing.
- `Ibm3705State` (plain fields) and `Ibm3705Registers` (the same as described registers for the
  debugger, traces and panels).
- `Ibm3705Disassembler`: IBM's assembler syntax; a halfword that is no instruction is `DC X'nnnn'`.
- `Ibm3705Crc`: one data byte through the SDLC or the BSC generator.

`ExecuteOne` runs one instruction (or one idle cycle when no level may run) and returns the machine
cycles it took. Level 1 is entered as the machine does it: the first instruction must be a store with
R=0 and B=0, which saves register 0 (still the address of level 2) before X'0012' is forced into it.

## Seams for the rest of the 3705

- `IIbm3705Adapters` (`Ibm3705Cpu.Adapters`): external registers X'40' to X'6F'. With none attached
  nobody answers: an In/Out check, as with an adapter that is not installed.
- `IIbm3705LevelTwoAdapters`: the same with a scanner, which loads its address register when level 2 is entered.
- `SetAdapterRequests`: the adapters' request words, Input X'76' and X'77'.
- `CycleStealRead` / `CycleStealWrite` / `CycleStealWriteByte`: the adapters' storage accesses, with the protect key of the
  user; the answer goes back to the adapter.
- `PressInterrupt`, `SetPanelSwitches`, `SetFunctionSelect`, `RaiseAddressCompare`: the panel.
- `InstallBootstrap`: the 512 bytes of read-only storage the user supplies. `BeginIpl`: IPL phase 1; phase 2
  then copies them with `ExecuteOne`, a halfword a cycle, and raises the IPL request of phase 3. Without
  them it stops and throws. IBM's images, where they come from and how they were checked: README of
  `RetroCore.Devices.S370.Comm3705`, "The read-only storage file". `DiagnosticControl`: the switch that decides what a CCU check does.
- `IdleCycles` / `SkipIdleCycles`: the cycles with nothing to run, passed at once.
- `NotBuilt`: the loud stop, for adapters too.

`RetroCore.Devices.S370.Comm3705` is the controller on these seams.

## Not built: stops with "not built"

An IPL without read-only storage, the DIAGNOSTIC CONTROL test positions, Output X'78' in test mode, the storage diagnostic mode of Output X'79', the reserved diagnostic bits of
Output X'77', a first instruction of level 1 other than the store, Input and Output X'7A' on a model
without the counter when the manual does not say what happens. What the manuals leave open is in
`BUGS.md`.

## Chosen

- The interval timer runs on machine time, 100 ms ("approximately 100 ms", from the line frequency,
  pages 5-4 and 5-6).
- Power-on values of storage keys and protect keys are "a random bit pattern" (page 5-4): zeros here.
- The cycle utilization counter wraps at 15 bits; the manual gives no overflow rule.

## Tests

One test fixture per instruction group, written from the manual; levels, checks, external registers,
times, disassembler, speed. `Ibm3705ObjectCodeTests` is explicit: it needs IBM's program volume,
which is not in the repository, and fails with its path when it is missing.
