OWNER: this repo's LLM (Ronny decides section 9)
STATUS: open - the Norsk Data package is on `main` and in the solution (108 copied files hand-edited, checker 0 errors); GitHub's commits up to `8344ce07` are merged. ND-100 tests 1286 passed / 0 failed / 10 skipped, bus card tests 722 / 0 / 4, ND-500 processor tests 2623 / 0 / 10 (2026-12-29). SINTRAN III boots from an SMD image in `retrocore-cli`, on three CPU types in the tests, and runs a program on an ND-5000 with 1, 2 or 4 processors on the Octobus and on an ND-500. 9 copied test files of these two projects are not in the build, by decision

# Norsk Data code: move from the old repository into this one

**Next:** the package cuts of section 7.13, the ND-100 CPU first; then the red rows of the ND-100 with an ND-500 (decision 79). After that the open rows of `src/BUGS.md` about the ND-100. Question 66 (the floppy card's old way of loading) has no answer yet; nothing of it is removed. Own jobs after the move: the classes split up and the ND code fitted to this repository's architecture, then the speed of the Ethernet card's 68000 and why its test 6 breaks (80), the shared program loaders with source line break points (50, 48), real register READ and WRITE stops (58), the look at the eight commands not about the ND-100 (57), the rest of step 5a. Out of scope: the microcode processors (decision 79). Fetch from GitHub again before the next change to a shared file. (The year 1998 on the console in 2026 is on purpose, from the old code: the operator panel's clock is set 28 years back because SINTRAN without patches does not take years from 2000 on; `src/CPU/RetroCore.CPU.ND100/src/ControlPanel.cs`, `UpdateMachineTime`. 28 years back keeps the weekdays right.)

Rewritten 2026-12-27. It replaces the plan of 2026-09-09, which was written before this repository
existed in its present form. Every number here was measured on 2026-12-27 on the old repository
(Azure DevOps `RetroCore`, branch `master`, commit `9dc734270`) and on this repository at
`8a62a66`. Counts are of files git tracks. The old test numbers (section 2) and the compiler's
list (section 7.6) were measured in the night run of 2026-12-27; the state and the open questions
of that run are in `ND-MOVE-QUESTIONS.md` beside this file.

This is phase 7 of the workspace move plan (`RETROCORE-MOVE-PLAN.md` in the workspace `Migration`
folder).

---

## 1. The rules for this job

Ronny, 2026-12-27: leave the old code unchanged; rename and refit the namespaces and base classes;
change the code as little as possible; do not touch the code or its comments; no AI work file by
file - use refactor tools.

1. **The old repository is only read.** Nothing is written, committed or deleted there.
2. **A copied file is changed by a tool.** Every change a tool makes comes from a rule in a table
   (old name -> new name). The table is the plan; the tool only carries it out.
3. **Comments, blank lines, regions, line endings and byte-order marks stay as they are** - in
   every file, the hand-edited ones included.
4. **Hand edits are allowed only in the files on the hand-edit list** (section 7.1). The list is
   made from the compiler's errors in step 2 and written into this plan BEFORE the first hand
   edit. Every other copied file stays tool-only. New code that is not a change to an existing
   line goes into a new file.
5. **A checker proves rules 2-4 on every run**, in two parts:
   - for a tool-only file: it compares the file with its original and fails if any line differs
     in a way the rule table does not explain (the proof the rest of this repository's move used,
     `check-names-only.py`);
   - for a file on the hand-edit list: it fails if any comment of the original is missing or
     changed (every `//`, `///` and `/* */` comment, word for word, in the same order), and it
     writes every removed or changed code line in full into a report Ronny can read.
   The promise is kept by the checker, not by anybody's word.
6. **No test is edited to pass.** A test that cannot build against the new machine class gets a
   helper in a new file; its asserts stay.
7. **Nothing is improved on the way.** No speed rework, no clean-up, no renames beyond the table.
   The 12-step CPU rewrite recipe used for other CPUs in this repository is NOT used here.
8. Before any of it: the HDLC and TCP line fixes listed in `CPU/RetroCore.CPU.ND100/BUGS.md` come
   over with their tests.

---

## 2. What is to move

| Part | Old folder | C# files | Lines |
|---|---|---:|---:|
| ND-100 CPU (with 15 SINTRAN call files) | `Emulated.HW/ND/CPU/ND100` | 52 | 25 769 |
| ND-500 CPU, the one written instruction by instruction | `Emulated.HW/ND/CPU/ND500` | 585 | 119 970 |
| - of which the ND-100 side helper for ND-500/5000 | `.../ND500/Servicer` | 11 | 12 050 |
| - of which SINTRAN calls and file system | `.../ND500/Sintran` | 256 | 24 071 |
| ND-100 bus cards | `Emulated.HW/ND/CPU/NDBUS` | 62 | 47 235 |
| Shared memory between ND-100 and ND-500 | `Emulated.HW/ND/CPU/SharedMemory` | 3 | 709 |
| ND-100 machine (10 of the files are Norsk Data programs and a disk as byte tables, about 35 000 lines) | `Emulated.Machines/ND/ND100` | 17 | 40 767 |
| ND-500 machine and its shell | `Emulated.Machines/ND/ND500` | 13 | 3 181 |
| **Code, total** | | **732** | **237 631** |

Tests:

The last column is the reference for step 4: passed / failed / skipped (total), measured in the
old repository on 2026-12-27 (Debug build, .NET 10).

| Test set | Old folder | C# files | Lines | Old numbers |
|---|---|---:|---:|---|
| ND-100 CPU and boot tests | `Emulated.Tests/ND100` | 61 | 47 995 | 569 / 0 / 10 (579) |
| ND-110 instruction check | `Emulated.Tests/ND110` | 6 | 9 181 | not measured: needs a second program running to compare against (question 8) |
| Card tests | `Emulated.Tests/NDBusDevices` | 21 | 9 521 | 197 / 0 / 0 (197) |
| Ethernet card ROM test | `Emulated.Tests/Ethernet` - only `LancePROMInitTests.cs` is Norsk Data code and is copied; the folder's other files test the general network code | 1 | - | the whole old folder: 42 / 0 / 0 (42) |
| Telnet line tests | `Emulated.Tests/Telnet` | - | - | 25 / 0 / 0 (25) |
| Card tests, own project | `Emulated.Tests.ND100` | 64 | 21 929 | 703 / 0 / 4 (707) |
| ND-500 instruction tests (+ 272 data files) | `Emulated.Tests.ND500` | 241 | 107 238 | 2 576 / 0 / 16 (2 592) |
| ND-500 assembler the tests need | `Emulated.Assembler.ND500` | 15 | 5 026 | - |
| ND-5000 microcode CPU tests | old `Nuget/...CPU.ND5000/tests` | 158 | 39 719 | 2 210 / 1 / 4 (2 215) |
| ND-500 microcode CPU tests | old `Nuget/...CPU.ND500UC/tests` | 103 | 29 365 | 457 / 5 / 0 (462) |

The six tests that fail in the old repository are named in `ND-MOVE-QUESTIONS.md`, section 1.
The old test projects build with 0 errors. The old solution as a whole does not build on this PC
(a web workload for .NET 10 is missing); only the five ND test projects were built.

Old helper code outside the ND folders that the ND code imports:

| Helper | Old folder | Files | Lines | In this repository today |
|---|---|---:|---:|---|
| Small library | `Emulated.Lib` | 10 | 2 226 | `Logger` and `Numeric` are in `RetroCore.Common`; the other 8 (FPP, Parity, DateHelper, Parsing, CrcCalculation, CircularBuffer, DoubleParser, NatsLogger) are not |
| TCP line and Telnet classes | `Emulated.HW/Common/Telnet` | 14 | 4 024 | different code (`Transports.Tcp`) |
| Serial line | `Emulated.HW/Common/Serial` | 2 | 663 | - |
| I/O device, timer, keyboard | `Emulated.HW/Common/IO` | 4 | 996 | - |
| Card settings | `Emulated.HW/Common/Configuration` | 2 | 235 | - |
| Network server, HDLC frame | `Emulated.HW/Common/Network` | 4 | 2 359 | different code (`Network`) |
| Chips: COM2601/COM5025, NCR5386, LANCE | `Emulated.HW/SMC`, `/NCR`, `/AMD` | 23 | 13 935 | NCR5380 and a different LANCE only |
| ND file loader and file system | `Emulated.Utilities/ND` | 15 | 6 895 | - |
| Old debugger link | `Emulated.DAP` | 14 | 4 846 | different code (`Debugger.Dap.Server`) |
| 68000 CPU the Ethernet card runs its firmware on | `Emulated.HW/Motorola/CPU/MC68KM` | 8 | 1 543 | different code (`CPU.MC68K`) |
| The Ethernet card's own small computer | `Emulated.Machines/ND/ETHII` | 2 | - | - (found by the copy; copied) |
| Trace of the memory shared by ND-100 and ND-500 | `Emulated.HW/Memory/MpmAccessTrace.cs` | 1 | - | - (found by the copy; copied) |
| Tandberg tape drive and its tape file reader | `Emulated.HW/Common/SCSI` (2 files of it) | 2 | - | a general SCSI tape only (found by the copy; copied) |
| Small types of the old framework with no twin here | `Emulated.HW/Common/CPU`, `/Chips`, `/Machine` (12 files of them), `Emulated.HW/UShortExtensions.cs` | 13 | - | - (found by the compiler; copied into `OldFramework`) |

---

## 3. What is already here

| Package | State |
|---|---|
| `CPU/RetroCore.CPU.Microcode.ND5000UC` (ND-5000 microcode CPU; renamed in step R) | source here, same 28 source files as the old repository. Its 158 test files are copied on the branch, not built yet. |
| `CPU/RetroCore.CPU.Microcode.ND500UC` (ND-500 microcode CPU; renamed in step R) | source here, same 18 source files. Its 103 test files are copied on the branch, not built yet. |
| `CPU/RetroCore.CPU.ND500.Common` | here, with its test |
| `Machines/NorskData/RetroCore.Machines.Accp` (the ND-5000 control processor) | here, with tests |
| `Chips/RetroCore.Chips.NorskData` | here |
| TDV 2200, TDV 2215 terminals | here |
| `CPU.ND100`, `CPU.ND500`, `Buses.NDBus`, `Machines.ND100`, `Machines.ND500` | on the branch `nd100-move`: the copied code, as one package (`Machines/NorskData/RetroCore.Machines.ND100/src/RetroCore.Machines.ND100.csproj`); does not compile yet |

So no test in this repository runs either microcode CPU today (BUGS.md has the row).

What the left-behind microcode tests need from the old code:

| Test project | Files | Files that import old code | What they import |
|---|---:|---:|---|
| ND-500 microcode CPU | 103 | 3 | only `GenericMachineMemory`, an old plain-memory class (9 uses) |
| ND-5000 microcode CPU | 158 | 24 | the ND-500 CPU (21 files), its ND-100 side helper (7), old memory and bus classes (5) |

Both test projects also hold microcode and system files (`MICRO-5800-A30/B30`, `CONT-STORE-10611`,
`SWAPPER-K01`) and read the ND-500 test vectors from `Emulated.Tests.ND500/TestData`.

To run an ND-5000 or ND-500 microcode CPU as a whole machine, the ND-100 machine, the octobus card,
the ND-500 interface card and the ND-100 side helper are needed. Those are all in the old code.

---

## 4. How well the old code fits the new base classes

Counted in the text with comments and strings removed. A text count is a guide; the compiler gives
the real list (step 1).

| Old base class | New twin | Old members the ND code uses that have NO member of the same name in the new class |
|---|---|---|
| `InstructionBase`, `FetchedInstructionBase` | same names | almost none: same member names; the delegate type `VoidDelegate` is `InstructionExecute` now |
| `RegistersBase` | same name | about 8 (`stopMode`, `Cycles`, `BlockingState`, `fetchedInstructionRef` ...), about 80 uses - several moved from the registers class to the CPU class |
| `CpuBase`, ND-100 CPU | same name | about 23 members, about 95 uses (`IOPort` 18, `SystemBus` 17, `IsBreakpoint` 10, `disassembler` 7, trace 12, `SetIrqFlag` 4 ...) |
| `CpuBase`, ND-500 CPU | same name | about 21 members, about 85 uses (`SystemBus` 42, `ctx` 12 ...) |
| `ISystemBus` | same name | 33 members used have the same name (948 uses); `ReadMemory32`, `WriteMemory` and the rest match |
| `DeviceControllerBase` (under all 22 cards, through `NDBusDeviceBase`) | same name | 2 (`BlockReadDelegate`, `BlockWriteDelegate`); 10 members match |
| `MachineBase` + `MachineWithConfig`, ND-100 machine | `MachineBase` | 47 members, about 175 uses (`cpu` 33, `ConnectionManager` 18, `systemBus` 17, `SerialDataOutput` 10, the debugger hooks, the CPU settings ...) |
| `MachineBase`, ND-500 machine | `MachineBase` | 22 members, about 48 uses |
| `MachineMemory` (the ND-100 memory class is an old-style bus) | none | this repository builds a bus with `MachineBuilder`; there is no class to inherit |

What this says:

- **Instruction files, registers, cards:** nearly a pure rename. That is over 90 % of the lines.
- **The two CPU classes:** a short list of renamed or moved members.
- **The two machine classes and the ND-100 memory class:** the real difference. Terminals over TCP,
  storage, the debugger link and the memory map are done differently here.

---

## 5. Findings that change the September plan

1. **The old code moved on:** 221 commits and about 21 300 added lines in the ND folders since
   September. The September file list is out of date (section 2 has today's numbers).
2. **The ND-500 CPU is 585 files, not the "one instruction file" the plan counted.** 433 of its
   files import nothing but `Emulated.Lib`.
3. **The planned packages refer to each other in loops** (seen in the text): the ND-100 CPU calls
   the ND-500 helper (`CpuND100.cs`), 4 cards import the ND-500 code, 2 ND-500 files import the
   cards and the shared memory, 11 card files use the ND-100 CPU, and 4 ND-100 CPU files name card
   classes. In the old repository all of it is ONE project, so it never mattered. As separate
   packages it does not build without changing code.
4. **Norsk Data programs stored inside the code** (files opened and read 2026-12-27). The folder
   `Emulated.Machines/ND/ND100/ROMChips` holds 10 C# files that are byte tables, about 800 000
   bytes of content together: eight programs in boot format (`BPUN_FILSYS_INV`, `BPUN_FloppyMon`,
   `BPUN_Paging`, `BPUN_TPE`, `BPUN_four_check`, `BPUN_one-check`, `BPUN_instructions`,
   `BPUN_macm`), the editor `PROG_ped` (262 656 bytes) and `SintranIIIBootDisk1` (315 392 bytes).
   What each one is has been taken from its name, not decoded. An eleventh file, `ND100Rom.cs`,
   holds one zero byte. **Only one table is used by any code:** `BPUN_FILSYS_INV`, loaded at
   `ND100Machine.cs` line 230, and only when the machine runs in the web build. No C# file in the
   old repository names the other nine.
   The two microcode test folders hold `MICRO-5800-A30.DATA` and `MICRO-5800-B30.DATA` (262 144
   bytes each) with their label files, `CONT-STORE-10611.DATA` (147 456 bytes) and the
   `SWAPPER-K01` segment files. None of these is in this repository. This repository holds no ROM
   content, and the ACCP card's ROM was taken out of the code before the first push.
5. **The HDLC card dropped the COM5025 chip model** (old commit `cf575c0be`); it now needs
   `HdlcSignals`. The new sync modem card needs COM2601. The September list has neither right.
6. **The first-wave / second-wave split was there because another session was editing the ND-500
   files.** The old repository is frozen now, so that reason is gone.
7. **The September plan put the hand work inside the copied files** (the CPU class, the paging
   file, the machine class) with nothing to prove that comments and details survived. Rules 4 and
   5 add that proof.
8. **Most of the left-behind microcode tests import nothing old** (section 3). They do not have to
   wait for the rest.

---

## 6. The tools

| Tool | What it does | State |
|---|---|---|
| The rule table (`nd-move-map.json` in the workspace `Migration/tools/retrocore` folder) | old folder -> new folder, namespace and `using` rules, whole-name rules, the hand-edit list | written; it is the one place a rule lives |
| The copy tool (`nd-copy.py`, same folder) | `--dry-run` lists what would be copied and what is left behind, with the reason per file; `--apply` copies and rewrites by the table, keeping bytes, line endings and byte-order marks; never writes into the old repository. Written new for this job, because the old move tool maps project to project and the ND code is one old project split by folder | written; copied 1 474 files |
| The checker (`nd-copy.py --check`) | tool-only file: must be byte for byte what the table gives, plus the logged member renames. Hand-edited file: every comment of the original must be there word for word and in order; every code line taken out or changed is written into a report | written; clean on all 1 474 files |
| The compiler tool (`nd-compiler`, same folder; uses the C# compiler inside the installed .NET SDK, nothing downloaded) | `list`: every error of the package, method bodies included (a normal build stops after the first layer). `rename-member`: puts a new member name where the compiler itself says the old name is used as a member of a given base class and no longer resolves; comments and other words with the same spelling are not touched; every replacement goes into a log the checker reads | written |
| `dotnet format` | not used. It has removed banner comments before. | - |

What no tool can do: places where the old and new way are not the same thing under another name
(the run loop, terminals over TCP, the debugger link, the memory map). Those need written code. By
rule 4 that code goes into new files.

---

## 7. How it is done (decided by Ronny, 2026-12-27)

### 7.1 Fit to the new base classes: by hand at the joins, under a guard

Ronny: "we need to do 3, but i want you to make sure you are not removing comments and other
details".

- A tool copies every file and renames namespaces. That covers all files.
- Where an old base-class member is the same thing under another name, the compiler's own rename
  changes it (one rule per member in the rule table). Not by hand.
- Where the old and new way differ (the two CPU classes, the ND-100 paging, the ND-100 memory
  class, the two machine classes, the card base class), the code is edited by hand - only in files
  on the hand-edit list.
- **The guard on every hand-edited file:**
  1. the file is on the list in this plan before it is touched;
  2. no comment is removed or reworded - the checker fails the run if one is (rule 5);
  3. code that must go is not deleted quietly: the report shows every removed line, and removing
     more than a few lines in one place is asked of Ronny first, with the lines shown;
  4. one purpose per commit, so each change can be read on its own;
  5. the tests of that part are at the old numbers before the next file is opened.
- The other two ways that were weighed (keep the old member names for good through in-between
  classes; or fit rule by rule with in-between classes first) were not chosen.

**Hand-edit list** (made from the compiler's list of 2026-12-27, section 7.6, before any hand
edit). These 56 files, and no others, may be edited by hand. The number is the errors the
compiler shows in the file today. A file leaves the list's "to do" when it compiles; a file not
on the list that turns out to need an edit is added here first.

| Folder | Files | Errors | The files |
|---|---:|---:|---|
| `src/CPU/RetroCore.CPU.ND100/src` | 17 | 123 | `CpuND100.Interrupt.cs` (3), `CpuND100.MMS.cs` (21), `CpuND100.PageTableViewer.cs` (5), `CpuND100.cs` (41), `CpuND100CallStackTracker.cs` (10), `DisAssembler.cs` (7), `Instructions.ByteInstruction.cs` (1), `Instructions.ND110Specific.cs` (1), `Instructions.RegisterOperations.cs` (3), `Instructions.SequencingInstructions.cs` (2), `Instructions.SystemControlInstructions.cs` (1), `Instructions.cs` (1), `OldFramework/CPU/AnalysisResult.cs` (2), `OldFramework/CPU/IOPorts.cs` (3), `OpCom.cs` (19), `Registers.cs` (2), `Sintran/SintranLayer.cs` (1) |
| `src/Buses/RetroCore.Buses.NDBus/src` | 11 | 121 | `Chips/Am7990/Am2990Lance.cs` (11), `EthernetII/EthIIMailboxLoggingRam.cs` (2), `EthernetII/Machine/NDEthernetMachine.cs` (22), `EthernetII/Machine/NDEthernetMemory.cs` (7), `Memory/MpmAccessTrace.cs` (2), `MpmWindow.cs` (1), `NDBusDiscControllerSCSI.cs` (3), `NDBusEthernetII.cs` (60), `NDBusND500IF.cs` (6), `OctobusND5000Station.cs` (1), `SCSI/SCSITapeTandbergTDC3600.cs` (6) |
| `src/Machines/NorskData/RetroCore.Machines.ND100/src` | 7 | 201 | `ND100Machine.Dap.cs` (41), `ND100Machine.ND500.cs` (3), `ND100Machine.ND5000.cs` (5), `ND100Machine.ScsiDioc.cs` (3), `ND100Machine.cs` (111), `ND100Memory.cs` (23), `Utilities/FileLoader/AOUT500.cs` (15) |
| `src/CPU/RetroCore.CPU.ND500/src` | 19 | 157 | `CpuND500.Domain.cs` (4), `CpuND500.Execute.cs` (6), `CpuND500.GrowableSegments.cs` (2), `CpuND500.IndirectSegments.cs` (6), `CpuND500.Loader.cs` (28), `CpuND500.MMU.cs` (3), `CpuND500.Memory.cs` (18), `CpuND500.NestedRun.cs` (2), `CpuND500.ProcessControl.cs` (11), `CpuND500.Trace.cs` (8), `CpuND500.Trap.cs` (5), `CpuND500.cs` (14), `DisAssembler.cs` (12), `Instructionset.cs` (2), `Registers.cs` (3), `Servicer/Nd500CpuProcessBridge.cs` (22), `Sintran/MON_11_TIME.cs` (1), `Sintran/MON_503_DVINST.cs` (5), `Sintran/SintranEmulation.cs` (5) |
| `src/Machines/NorskData/RetroCore.Machines.ND500/src` | 2 | 41 | `ND500Machine.cs` (36), `Shell/Nd500MachineShell.cs` (5) |

Worth knowing: the card base class and nearly all card files compile as copied. In the card
folder the errors are in the Ethernet card and its own small computer, the LANCE chip, the
Tandberg tape drive, the SCSI disc card (3), the ND-500 interface card (6), the shared-memory
window and trace (3) and the octobus station (1). The joins are in the CPU classes, the machine
classes, the memory class and the Ethernet card.

All ND code is one package, so the ND-500 files must compile before any ND-100 test can run
(decision 10 of section 9).

### 7.2 Packages: one package first, split later

All ND code goes into one package with its final namespaces (`RetroCore.CPU.ND100`,
`RetroCore.CPU.ND500`, `RetroCore.Buses.NDBus`, `RetroCore.Machines.ND100` ...). It builds the way
it builds today. Splitting into packages comes after the tests are at the old numbers, one cut at
a time, each cut showing exactly which lines must change to break a loop. For that time the folder
is not "one package per folder" as the package standard says.

### 7.3 Order: ND-100 first

1. the ND-100 CPU and its instruction tests;
2. the cards and their tests;
3. the ND-100 machine and the boot tests - SINTRAN III at the `@` prompt;
4. the ND-500 CPU with its 241 test files and the assembler;
5. the microcode CPU tests (21 of the 24 waiting ND-5000 test files need step 4);
6. the ND-500 machine and shell, and the ND-500/ND-5000 connection.

All code is copied at once (7.2); this is the order in which the parts are fitted and their test
sets brought to the old numbers.

### 7.4 Old helper code that has a different twin here

Decided by rule 7 (nothing improved on the way): the old TCP line and Telnet classes, serial line,
I/O device classes, card settings, network server, the three chips and the ND file loader come
along unchanged, by the same tool. The HDLC and TCP fixes of 2026-12-23 live in exactly these
files. Moving the ND code onto this repository's own line and network code is a later job, with
its own plan row. The old debugger link (`Emulated.DAP`) is the exception - see section 10.

### 7.6 The compiler's list: what does not fit (measured 2026-12-27)

Made by the compiler tool on the copied code, method bodies included: **643 errors in 56 files;
the other 1 418 copied files compile as the tool wrote them.** Grouped by the part of the old
framework behind each error:

| Behind the error | Errors | Files | What the copied code asks for | What this repository has |
|---|---:|---:|---|---|
| Old CPU base class | 127 | 25 | the bus under the name `SystemBus` (57 places); the I/O port object `IOPort` (16); `IsBreakpoint` (9); the context object handed to the instruction, disassembler and SINTRAN classes; the clock step `ExecuteOneClockCycleImpl`, `ExecuteClockOut`, the idle fast-forward hook; `TraceExecution`; `SetIrqFlag`, `DumpOpCodes`, `Disassemble` as overrides | `Bus` (same thing, other name - a rename); no I/O port object; only "stop at this program address?"; no context object; no clock step in the base (each CPU has its own `ExecuteOne`, the machine drives it); `TraceInstruction` with another argument; `RaiseInterrupt` |
| Old registers base class | 87 | 17 | `stopMode` (58 places), `Cycles`, `fetchedInstructionRef`, `TotalInstructionsExecuted`, `BlockingState`, `BlockingDescription` on the registers object | the stop mode, the instruction count and the blocking state are on the CPU class and are set through `EnterStopMode` / `EnterBlockingState`; no `Cycles` and no fetched-instruction slot in the base |
| Old disassembler base and call stack tracker | 59 | 11 | a disassembler base with three steps to fill in; a call stack tracker to inherit from; a symbol list on the CPU with a symbol kind (`SymbolType`, 27 places) | a disassembler base with three other methods; a finished call stack tracker that cannot be inherited; a symbol provider without that kind |
| Old machine base class | 144 | 10 | `cpu`, `systemBus`, the TCP line manager, the storage manager, `AddController` / `HasController`, the console, machine description attributes, the machine environment | a machine base built around a builder; storage and terminals are done differently |
| Old debugger link | 59 | 6 | its variable, scope, memory-reference and response types; the flag `hitBreakpoint` | another debugger link with other types (question 10) |
| Old memory-map base class | 50 | 12 | a class to inherit that owns RAM, ROM and device registers; "memory not there" answers; the test-and-set lock and the exchange call of the old RAM class | no such class; the RAM class here lacks those members (decision 8) |
| Old chip base class with direct memory access | 27 | 6 | a base class for the LANCE chip and the Ethernet card's register block; a bus adapter | another chip base class (decision 8) |
| Old 68000 CPU class | 21 | 2 | its class name and its interrupt-acknowledge call | another 68000 emulator; same things, other shape (question 11) |
| SCSI base class | 9 | 2 | three members the SCSI base class here does not have (`scsi_end_data_phase`, a trace switch, removing a device from the bus) | to be read against the SCSI package |
| Other | 60 | 17 | single members, each to be read | - |

The first compile showed 267 errors and stopped there; three rounds of table rules (old small
types with no twin brought along, imports, two delegate types that only changed place) and two
one-line additions to this repository's SCSI and terminal packages (so the ND package may see
their inner members) took the full list from 817 to 643.

After that, two name rules (the trace stage type, by the rule table; the CPU base class's bus
member `SystemBus` -> `Bus`, 57 places found by the compiler tool): **581 errors**. The hand-edit
list of 7.1 still names the same 56 files.

### 7.8 Hand edits made so far (each one an edit file, a checker run and a commit)

Every hand edit is written down as an edit file in the tool folder (`nd-hand-edits/NNN-*.json`:
the old text, the new text, per file) and made by `nd-hand-edit.py`, which also puts the file on
the hand-edit list. After each: the checker (no comment lost; removed lines listed) and the
compiler's count.

| # | What | Files | Errors after |
|---|---|---|---:|
| 001 | constructor: one-argument base, registers set by the CPU class, bus mask 25 bits and CPU mask 16 bits, the two old debugger values kept on the CPU class | `CpuND100.cs`; new `CpuND100.OldBaseMembers.cs`, `OldFramework/CPU/DataMemoryWidth.cs` | 575 |
| 002 | the I/O port object held by the ND-100 CPU class | `CpuND100.OldBaseMembers.cs` | - |
| 003 | the instruction class and the SINTRAN layer take the CPU, the registers and the bus instead of the old context object | `Instructions.cs`, `Sintran/SintranLayer.cs`, `CpuND100.cs` | 555 |
| 004 | the disassembler: its three listing steps as ordinary methods, the break point mark asked of the debugger, the bare instruction name (new file), the CPU hands it out; the old listing-info class as a file of its own | `DisAssembler.cs`, `CpuND100.cs`; new `DisAssembler.MnemonicOnly.cs`, `OldFramework/CPU/DisassembleInfo.cs` | 537 |
| 005 | the cycle counter and the fetched-instruction reference held by the ND-100 registers class | `Registers.cs`; new `Registers.OldBaseMembers.cs` | 524 |
| 006 | stop mode set and cleared through the CPU class (the hook on the registers is redone in part 2) | `CpuND100.cs`, `Registers.cs`, `Registers.OldBaseMembers.cs` | - |
| 007 | instruction count on the CPU class | `CpuND100.cs` | - |
| 008 | the interrupt flag method is `RaiseInterrupt` here | `CpuND100.cs` | - |
| 009 | trace through the base class here | `CpuND100.cs` | 516 |
| 010, 011 | clock event put on the CPU, then taken off again (Ronny: no clock-out) | `CpuND100.cs`, `CpuND100.OldBaseMembers.cs` | 510 |
| 012 | `ExecuteOne()`, the run method of the CPUs here | `CpuND100.cs`, `CpuND100.OldBaseMembers.cs` | 510 |
| 013 | paging: the mapping moves to the new `Nd100Mmu` (plug-in paging part); the CPU calls it and raises the interrupt | `CpuND100.MMS.cs`, `CpuND100.cs`, new `Nd100Mmu.cs`, new `CpuND100.Paging.cs` | 510 |
| 014 | the three break point checks on physical memory go out; the bus tells the debugger | `CpuND100.MMS.cs` | 503 |
| 015 | 006 redone: no hook from the registers to the CPU's stop mode; registers in a typed field without a cast | `CpuND100.cs`, `Registers.cs`, `Registers.OldBaseMembers.cs` | 503 |
| 017 | the card base class takes the device scheduler's call | `NDBusDeviceBase.cs` | 474 |
| 019 | the memory class is no longer a bus: it builds the standard bus with the builder, is the bus's intercept for cards with memory, and answers the CPU's two questions about physical memory. Out: the old base class, about 60 lines that only passed the old bus interface on, the class's own I/O port table. In: the builder chain, the two intercept methods, the unmapped-access handler, the word read and write and three byte-order helpers the old base class gave. Both access methods and the card-window search are untouched. Two old lists copied word for word because ND code and tests name them: `MachineEnvironment`, `MemoryType` | `ND100Memory.cs`, `CpuND100.MMS.cs`; new `INd100PhysicalMemory.cs`, `OldFramework/Machine/MachineEnvironment.cs`, `OldFramework/Machine/MemoryType.cs` | 445 |
| 020 | the ND-100 machine class sits on this repository's machine base. In: bus and CPU made before the base constructor (three constructor steps), the scheduler started at 507 500 ticks a second, one scheduled clock for the connection manager and one per card in the old order, the interrupt lines object connected to every card, the run loop of the machine guide (`Run(int)`), power-on reset that zeroes the scheduler, and six members under their old names because the copied tests call them (`systemBus`, `cpu`, `Environment`, `ConnectionManager`, `WindowTitle`, `LastAttachError`). Out: the old base class name; the per-tick method `Cpu_OnClockOut` (14 lines, its three comments moved to `ND100Machine.Scheduling.cs`); the loop header of the card loop and its three lines that gathered interrupt bits; the field that held the gathered bits; the line that set the old keyboard kind; the line that set the old frame batch size. Kept: the per-card fault catch with all its comments, now for one card per call. Not proven by any test yet | 445 to 403 |
| 021 | ND-100 machine, second step. The twelve methods that overrode a virtual of the old machine base are plain methods with the same names (attach a disk file, load the boot program, the CPU set-up calls, the hardware list, console key and serial output). Controller ids taken as the read-only list this repository gives. The hardware device record (six fields) copied word for word into the machine's own file; 4 uses in code, 12 in tests. One loss, written at the place: this repository's storage manager keeps the reason for a failed mount only when another writer has the image, so "not found" and "access denied" are in its log line and no longer in the machine's last attach error text | 403 to 370 |
| 022 | ND-100 machine, third step. The old run method with six arguments (44 test calls), `StopCpu` (3), `RunTicks` (2) and the user break (1 place), in the machine's own file `ND100Machine.OldRun.cs`, built on the CPU's one-instruction call, the scheduler and the CPU's stop mode. Not carried over, because the thing does not exist here: the old debugger's break point flags, the screen refresh flag, the local keyboard poll, the wait-for-I/O resume (no ND-100 code turned it on), the stop flag of the old command console. Not proven by any test yet | 370 to 367 |
| 023 | ND-100 machine, fourth step. The machine and media-folder description lines under this repository's attribute names; two word rules in the rule table do the same in the two tool-only machine files. The picture scale (2 by 2) moved from two lines in the constructor into the description. A program file by name is read from the machine's declared program folder (the old media service did the same look-up). | 367 to 348 |
| 024 | ND-500 files, to compile only. The stop mode is on the CPU class here, not in the register set: 55 places in 13 files. Reads go to the CPU. The 25 writes go through one new method on the ND-500 CPU (`SetStopMode`, own file `CpuND500.StopModeOnCpu.cs`), which keeps the reason text as the old field writes did. The nested run saved and restored the stop mode as part of the registers; it now keeps it beside them. The Octobus station knows the CPU through an interface only and parks it when it is a CPU of this repository's base class. | 348 to 290 |
| 025 | ND-500 files, to compile only. "What the CPU is blocked on" (4 places) and the count of executed instructions (1 place) are read and written on the CPU class. The fetched-instruction reference is held by the ND-500 registers class itself (own file `Registers.OldBaseMembers.cs`, as for the ND-100). Found on the way: in the old code nothing ever added to the ND-500's instruction count, so the SINTRAN time call that divides it (MON 11) always gave 0 there; written into the questions file as a finding, not changed. | 290 to 279 |
| 026 | ND-500 files, to compile only. The CPU constructor (registers, address masks), the instruction set and the disassembler fitted to the base classes here, the same way as for the ND-100 in edits 001, 003, 004 and 008. Two own files: `CpuND500.OldBaseMembers.cs` (three old base members, each with its users) and `DisAssembler.MnemonicOnly.cs`. The run method, the trace call and the symbol look-ups are not in this edit. | 279 to 258 |
| 027 | ND-500 files, to compile only. The ND-500 CPU gets the run method of this repository's CPUs (`ExecuteOne`: one step per call, one tick returned, break point check first) in place of the old per-cycle method, as for the ND-100 in edit 012. Its two own run loops call it. The old per-cycle event that clocked the ND-500 machine's devices is not raised any more; the machine's scheduler takes that over when the ND-500 machine class is fitted. The step is counted as a clock cycle, not as an instruction, because the old code did not count instructions either. | 258 to 254 |
| 028 | ND-500 files, to compile only. The ND-500's own trace lines (address, bytes, instruction, registers, and a line with what changed) are handed to this repository's trace system through a tracer object (own file `CpuND500.Tracer.cs`). The old trace code is kept; it writes into the text the base class stores instead of writing to the log and the old ring itself. **Went out:** the 16 lines that built a record for the old ring, and the "is any trace on" test (the base class tests that). **Differences, written into question 31:** the stored text also holds the lines with the further instruction bytes; a trace is made only when a tracer is attached, not when only the instruction log level is on. | 254 to 248 |
| 029 | The test-and-set on shared memory. **The shared RAM class of this repository got two things the old RAM class had** (`src/Core/RetroCore.SystemBus/src/Memory/RAM.cs`, 41 lines added, nothing changed): a call that stores a byte and hands back the old one in one step, and the one lock every test-and-set takes. Users counted in the copied code: the ND-100 instructions TSET and TSETP, the ND-500 test-and-set, the octobus window, the tracing RAM, and five lines of the ND-500 tests. Tests: `RamExchangeTests` (4, pass); all 153 tests of the shared bus pass. Left out: the old RAM's write-watch call inside the exchange (no user in the copied code). Also two name rules for the old access-type name, and the tracing RAM names its base class in full. Question 22 says why choice 2 was built. | 248 to 230 |
| 030 | ND-500 files, to compile only. The symbol list of the old CPU base class (address, name, symbol type, "unresolved" mark) as an own file of the ND-500 CPU (`CpuND500.Symbols.cs`), word for word with its comments. Members taken along, with their users counted in the copied code: set the symbol domain (2), add a symbol (3), look up a label (1), look up an unresolved name (1). Not taken along (no user): clear, read the domain, list all. The a.out loader's unused method names the ND-500 CPU as its CPU type (one word). The debugger of this repository does not see these symbols: question 32. | 230 to 223 |
| 031 | ND-100 machine. The small bus of its own (64 KB of RAM, nothing else) that the machine gives an attached ND-500 or ND-5000 CPU when the caller brings none is made with the bus builder of this repository. **Went out:** the old bus adapter around the old plain memory class (one line in each of two files). | 223 to 219 |
| 032 | ND-100 CPU. The break point checks on every virtual memory read, fetch and write (4 places) and on a change of interrupt level (1 place) ask an attached checker (own file `CpuND100.DataBreakpoints.cs`: one field and the old method name `IsBreakpoint`) and pause the CPU on a hit. **Went out:** the call into the old base class's break point list and the flag on the old debugger object that the old machine loop read (5 lines changed, log lines kept). **Not there yet:** nothing attaches a checker; that is the debugger link of the ND-100 machine (question 10). Until then these break points cannot be set. | 219 to 208 |
| 033 | ND-100 machine. The operator console is a console port of this repository (new `Console/Nd100OperatorConsole.cs` and `ND100Machine.OperatorConsole.cs`): the host attaches a screen or a line to it; typed bytes wait in a ring and enter the machine on the machine thread through the old window-keyboard method (which adds the parity bit). **Went out:** the three calls into the old machine base class's own text screen (`base.` taken off four lines; the two method names are kept on the machine). Output goes out as UTF-8 after the national-letter change, as the old screen got it: question 33. No test yet. | 208 to 203 |
| 034, 035 | ND-100 CPU, paging. The physical memory read and write ask whether memory is there before they touch the bus (`IsPhysicalMemoryThere` in the own file `CpuND100.Paging.cs`: the card crate answers when the machine has plugged one in, a plain bus answers for itself, any other bus counts as present). **Went out:** the `try` around each access and its `catch (Exception)` that took any exception as missing memory (8 lines in two places). An exception from a card now comes out instead of becoming a memory-out-of-range interrupt. **Cost:** one more look-up in the card crate on every physical access; not measured. No test yet. | 203 (unchanged) |
| 036, 037 | Ethernet II card. The old chip base class with direct memory access (763 lines) is written new with only what its two users call (own file `Memory/IOMemoryBase.cs`, on this repository's memory base class): the address window, the clock call the card gives, the two DMA events the card hooks, and the read without side effects as this repository's `PeekByte`. **Not taken, no callers:** the methods that raised the DMA events, file attach, interrupt acknowledge, the debug view built from attributes. The LANCE model no longer names the old debug-view interface (nothing calls it). The card calls this repository's timer chip (68901) by its names (`Tick`, `ReadByte`, `WriteByte`). **Went out:** the one call to the old chip's `SetTimerClock`, whose body was empty in the old code. No test yet. | 203 to 169 |
| 038, 039 | Ethernet II card. Its own memory map (`NDEthernetMemory`, in `NDBusEthernetII.cs`) no longer derives from the old machine memory base class: the card's 68000 gets a bus from the machine builder and the memory map is that bus's intercept, answering every address (own file `NDEthernetMemory.Bus.cs`; same way as the ND-100's memory class, question 26). The decode itself is untouched. **Changed in the copied file (21 lines):** the class line, `override` off seven methods, the bank look-up returns this repository's memory device type, and the RAM / chip calls behind it use that type's names. **Went out:** the two lines that wrapped the memory map in the old bus adapter. **Shared file changed:** `src/Core/RetroCore.SystemBus/src/Memory/MemoryBase.cs`, one word - the address filter can be called by subclasses (the card's two RAM classes do); the bus tests stay 153 / 0 / 0. No ND test yet. | 169 to 151 |
| 040, 041 | Ethernet II card. Its 68000 is this repository's, held by a new class with the old name (`EthernetII/Cpu68K.cs`, own file) that carries the board logic the old emulator had inside it: the clock count-down, the halt line, the priority part for interrupt levels 1 to 7, the interrupt acknowledge and the reset - taken word for word from the old emulator, see 7.10 - plus the register names the card and its tests use and the old acknowledge class. **In the copied card file: one line** (the 68000 type given to the constructor). The acknowledge is the third choice of question 30. No test yet; the three known differences are in 7.10. | 151 to 130 |
| 042 | Decisions 15 and 18. The Ethernet card's stand-alone test machine is left out by a rule in the rule table (two files, 253 lines, not copied any more); the import line of its namespace is taken out by the tool in 81 tool-only files and by hand in the 8 hand-edited ones. In the ND-100 machine the four lines that loaded a program from a byte table in the web build are out, and the import line of the byte tables is emptied. | 130 to 104 |
| 043 | Decision 16. The ND-100 call stack helper is kept and now used: its old base class is off (seven methods from `protected override` to `internal`), and JPL and JMP ask its rules and report the call or the return to the call stack attached to the CPU, which the debugger here uses for its stack view and for step out. A JPL in the one addressing mode that saves no link reports nothing. New own file `CpuND100CallStackTracker.Report.cs`. Read first: in the old repository nothing ever made an object of this helper; the old CPU base used a general tracker that knew JPL by its name. No test yet. | 104 to 94 |
| 044 | Decision 17. Into the shared SCSI package, each with its old comments: the early end of a data phase, the call a target gets on a bus reset, the trace switch (with the start value it had: on). Five new tests; the reset test was shown to fail without the new call. SCSI bus tests 148 passed, SCSI device tests 190 passed. **Not brought: the clean-up call on the disc** - in the old code it let go of the disc's own file object, the disc here has none; the one call in the card is out, with a comment. | 94 to 85 |
| 045 | Decision 19. The shared 68000 has a new call, `InterruptVectorRequest`: asked once per interrupt taken, at the moment it is taken; an answer of 0 leaves the vector as it was. Three new tests, one shown to fail with the answer ignored; 68000 tests 1443 passed. The card's 68000 class answers through it: at the instruction boundary only the level goes onto the interrupt lines, and the acknowledge part of hand edit 040 moved unchanged into the answering method. | 85 |
| 046 | Decision 14. **Shared machine base:** new `ReplaceBusAndCpu` (protected) and the event `BusAndCpuReplaced`; an attached debugger is taken off the old CPU and bus and put on the new ones; the memory bus keeps its name and place in the debug bus list (new `BusDebugRegistry.Replace`); refused while the machine runs. The debugger session follows the machine to the new CPU (instruction tracing that was on is switched off, its tracer belonged to the old CPU object). Seven new tests, one shown to fail without the hook; machine base tests 469 passed, debugger session tests 166 passed. **ND-100 machine:** the method that applies a changed CPU set-up makes memory, cards and CPU new as before and hands bus and CPU to the base; the two lines that hooked the old clock event are out and the device scheduler is started again for the new cards (its time starts at zero again). No ND test yet. | 85 to 77 |
| (shared) | Decision 13, part 1 of section 7.11. **Shared debugger:** a machine may hand in views of its own. New interface `IMachineDebugViews` in the debugger's shared package (a view has a name and a number; a line has name, value, kind, and may open further lines); the session lists a machine's views after its own and asks the machine for their lines. Numbers below 10000 belong to the debugger, and a view that uses one is left out and named in the log. Six new tests, three shown to fail with the machine not asked; debugger session tests 172 passed. The ND-100 debugger file is not moved onto it yet. | 77 (no change) |
| (merge) | 2026-12-27: 49 commits had been pushed to GitHub from another machine. Local `main` had two commits that were never pushed (microcode rename, documentation site), so it was a real merge: one merge commit on local `main` (`src/BUGS.md` joined by hand), then local `main` merged into `nd100-move`. Seven shared files were changed on both sides; two needed joining by hand (the SCSI package's list of friend assemblies, the machine base class). Two things were made equal to what the incoming code does for a fresh bus and CPU: a replaced bus gets its second recorder numbered (no test of its own), and a CPU put in later gets the trace clock (new test, shown to fail without it). After the merge: machine base tests 500 passed, debugger session 172, SCSI bus 153, 68000 CPU 1478; copy checker clean. Nothing pushed. | 77 (no change) |
| 047 | Decision 13, parts 1 and 2 of section 7.11. **Shared debugger:** it now answers `consoleEnable`, `consoleRead` and `consoleWrite` for every machine through the machine's console port (the newest 8192 bytes of output are kept; typed text may carry `hex:1B0D`, the hex flag, or backslash forms). Fourteen new tests, thirteen shown to fail with the handlers off; protocol tests 329 passed, client tests 73, session tests 186. **ND-100 debugger file** (`ND100Machine.Dap.cs`): the machine hands its four views to the shared debugger; the code that fills them is untouched (two name aliases at the top instead of edits in 21 places). The two console methods, 103 lines, are out of the file: their work and their comments are in the shared debugger (`ConsoleIo/ConsoleCapture.cs`, `ConsoleIo/ConsoleInputDecoder.cs`). One comment line holds a real Escape byte, which may not stand in an XML comment; it is kept word for word in a part of the file the compiler does not read. Finding: the two older console tests in the debugger's test project assert nothing and passed while the server answered "not supported"; left as they are. | 77 to 40 |
| 048 | Decision 13, part 3 of section 7.11. **Shared debugger:** memory read, write and disassembly are handed to a machine that has the new interface `IMachineDebugMemory` (shared debugger package, with the address space list and the decoded address from the old debugger code, comments carried over). The address may carry `phys:`, `ispace:`, `dspace:` or `virt:` and a level as `@N`, or the level in the request's own field (which wins). The answer to a read gives the address back in full and the count of unreadable bytes; the answer to a write says how many bytes the machine took. A machine without the interface now refuses a prefix or a level (before: the session refused the whole text as unparseable). 20 new tests, 16 shown to fail with the hand-over and the refusal off; debugger session tests 206 passed, 0 failed. **ND-100 machine class:** has the interface; its three methods and their comments are untouched, three short methods pass the calls on. The old base's flag `SupportsDapAddressSpaces` is kept as a plain property (nobody reads it now). | `ND100Machine.cs`, `ND100Machine.Dap.cs`; shared: `DapDebugSession.cs`, new `IMachineDebugMemory.cs`, 2 new test files | 24 |
| 049 | Decision 13, part 4 of section 7.11. **Shared debugger:** a machine may say what to watch for a break point address (interface `IMachineDataBreakpoints`: address unit, address spaces, the current program level, break points on a change of level); a break point may be bound to a program level; a data break point with the id `level:N` goes to the machine; a CPU that asks before an access by virtual address is answered by the session (`IVirtualAccessCheck`), without a value in the stop text because none is known yet; one stop is told once, also when a 16-bit access comes from the bus as two bytes (before: two stop messages). 11 new tests, 9 shown to fail on the session as it was; debugger session tests 217 passed, 0 failed. **ND-100:** the CPU's question before each read, fetch and write by virtual address now also carries the page table (4 call sites, one argument added each); the machine passes it to the attached debugger with the current level, keeps the level break points as 16 bits, and maps a break point address: physical word N is the bus bytes 2N and 2N+1, `ispace:` is the standard page table, `dspace:` the alternative one, a bare address both. **Not tested on the ND-100 side** (no ND test project yet). **Differences from the old code:** the old list had a condition and a hit count on a memory break point; the session's watch points have neither (question 36). A level break point could only be set from the old command line; now from the debugger. | `CpuND100.MMS.cs`, `CpuND100.DataBreakpoints.cs`, new `ND100Machine.DataBreakpoints.cs`; shared: `DapDebugSession.cs`, new `IMachineDataBreakpoints.cs`, 1 new test file | 24 |
| 050 | Decision 20: the stand-alone ND-500 machine class on this repository's machine base. Memory by the bus builder (16 MB RAM), the CPU made before the base constructor, the device scheduler at 40 000 000 ticks a second with one tick per CPU step (the old code's number, not checked against a manual), a run method with the stop checks of this repository, a console port, cold reset. Each old base-class call with no home here is replaced by a comment that says what it was. The shell steps the CPU with this repository's call. Compiler errors 24 to 0; the package builds for the first time. Not tested (the ND-500 tests are later work). What changed in behaviour is in the questions file, "Findings from fitting the ND-500 machine". | `ND500Machine.cs`, `Nd500MachineShell.cs`; new `ND500Machine.MachineBase.cs`; own files `Nd100OperatorConsole.cs`, `ND100Machine.OperatorConsole.cs` | 0 |
| 051 | The old registers base class had a helper that runs the decoded instruction (`ExecuteFetchedInstruction`). The copied instruction tests call it (170 calls in 8 files), so the ND-100 registers class gets it back as it was. | own file `Registers.OldBaseMembers.cs` | 0 |
| 052 | The Ethernet II card's 68000 ran about ten times slower than in the old code, and three card tests that count clock calls failed. Read in the old 68000 emulator: its instruction table has a clock count on NOP only (4); every other instruction has none, and entering an interrupt cost none, so one clock call ran one whole instruction. The rebuilt join (edits 038 to 045) had taken this repository's real clock counts instead. The old counts are put back, and the first instruction of an interrupt handler runs in the clock that enters the interrupt, as before. Card tests after it: 197 passed, 0 failed (old: 197 / 0). The real clock of the card's 68000 is question 37. | own file `EthernetII/Cpu68K.cs` | 0 |
| 053 | `Buses/RetroCore.Buses.NDBus/src/EthernetII/Cpu68K.cs` | Two copied test files run a firmware routine on the Ethernet card's 68000 by hand and use eleven old register members the rebuilt register view did not have: read and write of address and data registers by number, A5, A6, A7, the supervisor bit, the stop state, the status register write. Each is back with the old meaning (read in the old emulator: the write of the status register keeps only the bits a 68000 has and moves no stack pointer; the same holds for this repository's). The stop state takes only the one value a test writes ("run") and refuses any other with an error. Nothing removed. After it the two files compile; first test project 440 / 8 / 10. |
| 054 | `Machines/NorskData/RetroCore.Machines.ND100/tests/Rebuilt/ND100MachineRunLoopTests.cs` (new file, not copied) | First tests for a rebuilt part, the ND-100 machine's run method and scheduler: 1 000 instructions give 1 000 scheduler ticks; a halted CPU runs nothing and the scheduler's time stands still; the clock card's pulse comes with instruction 10 150 after its counter was cleared and not with 10 149 (the number is written in the test, not taken from the machine). 3 passed. Shown to fail: with one tick too many fed per instruction two of the three go red. |
| 055 | `Machines/NorskData/RetroCore.Machines.ND100/tests/Rebuilt/ND100MachineDebugMemoryTests.cs` (new file, not copied) | Tests for the join between the ND-100 machine and the shared debugger's memory calls: a physical write is read back high byte first and seen by the CPU; with paging off every address space reads the same word; a physical address does not wrap at 64K words; an odd byte count reports the half word as unreadable; disassembly gives one line per word. 5 passed. Shown to fail: with the two bytes of a word swapped on purpose three of the five go red. Paging on and other program levels are not tested here. |
| 056 | `Machines/NorskData/RetroCore.Machines.ND100/tests/Rebuilt/ND100MachineDataBreakpointTests.cs` (new file, not copied) | Tests for the machine's side of break points on memory and on a change of program level: a physical word address becomes its two bus bytes; a virtual one is one word address in the space its prefix names; addresses outside 16 and 24 bits and levels outside 0 to 15 are refused with a reason; an attached debugger is asked about a load as a read and about a store as a write, with the CPU's level; after detach nobody is asked. 8 passed. Shown to fail: with two lines broken on purpose two of the eight go red. Not tested: a real stop on a change of level (it needs an interrupt), and the alternative page table as the space of an access. |
| 057 | `Machines/NorskData/RetroCore.Machines.ND100/tests/Rebuilt/Nd100OperatorConsoleTests.cs` (new file, not copied) | Tests for the operator console as a console port: with nothing attached the port says so; a plain character goes out as one byte and a national letter as its UTF-8 bytes; typed bytes wait until the machine asks and then arrive in order; the machine hands out one port and its two old text calls go through it. 5 passed. Shown to fail: with two lines broken on purpose two of the five go red. Not tested: the parity bit and the national character set, which are in the copied machine code. |
| 058 | `Machines/NorskData/RetroCore.Machines.ND100/tests/Rebuilt/ND100MachineLevelBreakpointTests.cs` (new file, not copied) | Tests for a break point on a change of program level, end to end (level 5 raised through the pending and enable registers): without a break point the level changes and the run goes on; a break point on the level entered or on the level left pauses the CPU and the run method stops as paused; one on another level does not; after clearing nothing stops. 5 passed. Shown to fail: with the machine's answer forced to "no" two of the five go red. |
| 059 | `Machines/NorskData/RetroCore.Machines.ND100/tests/Rebuilt/ND100MachineDebugMemoryPagingTests.cs` (new file, not copied) | Tests for the debugger's memory calls with paging on (16 page tables, extended mode; one virtual page mapped to three physical pages by three page tables): the prefix picks the page table; the level picks whose paging control register is used and the CPU stays on its level; a page with no entry is reported as unreadable and a write to it is refused; a write by virtual address lands in the physical page of that space; reading and writing leave no mark in the page table entry. 5 passed. Shown to fail: with the data side made to use the wrong table two of the five go red. |
| 060 | `Buses/RetroCore.Buses.NDBus/src/NDBusOctobus.cs` (put on the hand-edit list for this; decision 23) and new test file `Buses/RetroCore.Buses.NDBus/tests/Rebuilt/OctobusCardMemoryTests.cs` | The card's 2 x 128 MB shared memory object is made the first time its property is read, not in the constructor. Three lines changed, the comment kept and a note added; the property and its type are as before. 2 new tests: a new card takes its own 8 MB and less than 32 MB (measured before the edit: 278 941 456 bytes, so that test was red); the property still gives the full-size object, the same one each time. |
| 061 | `Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/ND100_MachineTests.cs` (decision 21) | The I/O instruction test uses port 020 instead of 010: the clock card every ND-100 has answers at 010 to 013 before the test's own catch-all device (first installed card wins on this bus; the old bus wrapper kept a port table of its own). Old comment kept, reason added. |
| 062 | `.../tests/ND100/ND100_SystemBusTests.cs` (decision 21) | Four checks that named the memory object as the bus name the bus the memory object holds. Old comments kept with a note. |
| 063 | `.../tests/ND100/ND110_MMS2_TestLDA.cs`, `.../ND110_VersnIdentityTests.cs` (decision 21) | One instruction is run with `ExecuteOne()` (the old one-clock call ran exactly one ND-100 instruction). A hand edit, not a folder rule: the same text in the Ethernet firmware test means the card's 68000. |
| 064 | `Machines/NorskData/RetroCore.Machines.ND100/src/ND100Memory.cs` | The bus it builds carries the ND-100's memory type code for main memory (0x08, local RAM) and refuses byte-wide I/O with the old class's error, as the old memory-as-bus class did. Needed two changes in the shared bus package, each with tests shown to fail first (`Core/RetroCore.SystemBus/tests/FastMemoryNameAndTypeTests.cs`, 4 tests): the bus now gives the name of fast RAM and ROM when asked what is at an address (it said "Unmapped"), and the builder's RAM word can take a memory type. |
| 065 | `Buses/RetroCore.Buses.NDBus/tests/ControllerOctobus/OctobusMailboxO1Tests.cs` (decision 21) | Two tests make their ND-500 CPU's small local bus with the bus builder, as the machine does; one line sets the stop state with the CPU's `SetStopMode`. |
| 066 | new test file `Machines/NorskData/RetroCore.Machines.ND100/tests/Rebuilt/ND100MachineLateCardTests.cs` | Four tests: a card plugged in after the machine was made gets its clock and its interrupt lines; plugging one in gives the other cards no second clock. Three were red before edit 067. |
| 067 | `Machines/NorskData/RetroCore.Machines.ND100/src/ND100Machine.cs` (`RefreshDeviceCache`) and own file `ND100Machine.Scheduling.cs` | FAULT of the rebuilt timing, found by the first boot test: the cards' scheduler clocks and interrupt line connections were given out once, in the constructor, so the floppy, terminals and disks a set-up adds stood still and the TPE floppy never booted. Every card added later now gets both. |
| 068 | `Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100ConsoleParityTests.cs` | Decision 26: the test looked into the old machine's own text screen. It listens on the machine's console port and checks the same two things there: A and the Norwegian letter for `[` are shown, the parity byte never is. 2 of 2 pass. |
| 069 | `Buses/RetroCore.Buses.NDBus/src/NDBusEthernetII.cs`, `EthernetII/NDBusEthernetIIHle.cs`, `Network/LanceHostLink.cs`; the ND project file (reference to `RetroCore.Chips.Amd`) | Decision 43: the Ethernet II card, its high-level twin and the host link use the shared LANCE chip. Three kinds of line change: the byte order switch is followed by the new option "sent frame without FCS"; the old clock call `Clock(ii)` is `Tick()`; two subscriptions to DMA events of the old chip base class, which the LANCE never raised, are gone (kept as a comment). The copied chip folder `Chips/Am7990` (2 files) is no longer copied; two tool rules turn the tests' `Lance.Clock(null!)` into `Lance.Tick()`. |
| 070 | Decision 35, step out on the ND-100. A register operation of the add and copy family that puts the L register into P (EXIT = COPY SL DP, the usual return from a subroutine) reports the return to the debugger's call stack, as JMP does for a jump to L (4 lines added in `doROP`). Before, the call stack never lost a frame on EXIT. The report method is in the own file `CpuND100CallStackTracker.Report.cs`. Tests: `tests/Rebuilt/ND100CallStackReportTests.cs` (4, new file); the EXIT test fails with the report switched off | `Instructions.RegisterOperations.cs` | 0 |
| 071 | Decision 35, the whole word in the stop message. The write by virtual address asks its break point question with the value and the write mode (`IsWriteBreakpoint`, in the own file `CpuND100.DataBreakpoints.cs`) instead of without (1 call changed in `WriteVirtualMemory`). For a write of half a word the other half is read the way the debugger reads memory and the two are put together as the write itself does it. Tests in `tests/Rebuilt/ND100DebuggerSessionTests.cs`; they fail with the halves swapped and with the word not passed on | `CpuND100.MMS.cs` | 0 |
| 072 | A fault of the move, found 2026-12-28: the cards read their I/O port numbers from octal text with the number base the program shows numbers in at that moment, and the terminal card reads its table once, the first time one is made. The old machine set the base to octal in the first line of its constructor and built its memory after it; here the memory is made in the constructor chain, before that line, so in a program that had not built an ND-100 before and showed numbers in hex the console stood on port 0x300 instead of 300 octal for the rest of the run. The first memory is now made by `BuildFirstMemory` (own file `ND100Machine.FirstMemory.cs`), which sets octal first (1 call changed). Test `tests/Rebuilt/ND100MachineCardAddressTests.cs`: failed when run alone before the change; in the whole test run another test has built a machine first, so there it passes either way | `ND100Machine.cs` | 0 |
| 073 | Step 6a, second half. The seven tests of the old debugger's start-up script handling in `ND100/ND100_DeviceManagerTests.cs` run on this repository's script reader and the ND-100's own commands, through a small test helper written new (`tests/Rebuilt/SetUpScriptRunner.cs`: the machine's commands in a dispatcher, the script reader, and a stand-in for the person who answers a menu). Six check what they checked. The seventh read the default of the old start-up mode switch, which is not built here: it is red and named in `src/BUGS.md` (question 48, point 2). The test project now also references the script reader and the host package that says where a machine's start-up script is. Seen while breaking things on purpose: the old boot test (`StartupScript_BootInStartupMode_SetsPCNotRun`) expects start address 0 and no halt, which is also how a new machine stands, so it passes without the boot having run; it is left as it was (nothing is improved on the way) |
| 074 | Decision 39. `RegisterIODevice_Sets_DMABus_Reference` checked a card's link for direct memory access against the memory object, which was the system bus itself in the old code. Here the memory class holds the bus and the card gets that bus; the test checks against it (1 line) |
| 075, 076, 077 | Section 8.2. (077: one test added to the file, new with the move - pulses dropped after a stall are counted as lost in the last line; breaking that on purpose was caught by no old test.) The old folder `Emulated.Tests/Debugger` (five test files of old debugger commands) is in the folder table of the move tool and copied; four wait out of the build for their commands. `RtcStatusCommandTests.cs` runs `rtc status` and `rtc reset` of the ND-100 machine through the script reader where it went through the old command reader; the old "step 1" and "cont" are a run of the machine for one instruction and a run on a thread; the old pair "set the break flag, stop the CPU" is the machine's one call for a user break. What the tests check stays, line for line |
| 078 | Section 8.2. `ConsoleLogCommandTests.cs` runs `console log` of the ND-100 machine through the script reader. Its test of two machines gives each machine its own reader, where the old one made a second machine in one command reader. The test of the start flag stops by name before its checks: nothing here takes the path |
| 091 | The clock card's stopwatch stands still while the ND-100 does (`ND100Machine.ClockHold.cs`, new; `MachineBase.OnDebuggerStepDone`, new, called by the shared debugger). `RtcStatusCommandTests.cs`: the old "step 1" is the shared debugger's step now, where it was a run of one instruction; what it checks stays |
| 092 | `CpuND100.PageTableViewer.cs`: the debugger's virtual read and write go to the page tables where the CPU's do, and the question is asked with the paging register of the level looked at |
| 093 | `NDBusEthernetII.cs`: the 68000's RESET line resets the 68901 and the LANCE; the protect table stops a user program with a bus error and the write violation interrupt. Source: the card's drawing ND-324534 print G, sheets 1, 3 and 5 |
| 094 | `NDBusEthernetII.cs`: parity bits, the memory error interrupt, MERRSTAT, EAREN and MODCR, also at their mirror addresses. Source: the card's drawing ND-324534 print G, sheets 2 and 4 |
| 095 | `NDBusFloppyDMA.cs`, `ND100Machine.cs`: the DMA floppy card sends the bootstrap byte by byte at `device.boot FD0` (new own file `NDBusFloppyDMA.Load.cs`). Source: the card's ROM 34300G, 1AE8H to 1C04H, and its drawing 324012 print B |
| 096 | `OpCom.cs`: the binary load's start address is the number right in front of a CR, and the action code is read with 8 bits. Source: `ND-110-RASK.uc`, SEEK, ASS8 and EXFOU |
| 097 | `NDBusFloppyDMA.cs`: every control word drops "ready", and the block load (load code 21560). Source: the card's ROM, 030CH and 1C05H |
| 098 | `ND100_DeviceManagerTests.cs`: the start-up script test runs the floppy's start before it looks at the start address |
| 099 | `ND100_DeviceManagerTests.cs`: the made-up test floppy has a start address the card accepts |
| 100 | the ND bus cards (SMD, Winchester, floppy, tape, ND-500 interface, Octobus, terminals): addresses and ident codes are read as octal, whatever number base the program is set to. The tape cards get ident codes 3 and 7 (they had "8", which is no octal number). Source: ND-06.015.02, the magtape switch table |
| 101 | `OpCom.cs`, `SintranLayer.cs`: register numbers at the operator console and monitor call numbers are read as octal, whatever number base the program is set to |
| 102 | `ConsoleLogCommandTests.cs`: the test of the start flag `--console-log` starts this repository's host program with the flag; what it checks is unchanged |
| 104, 105 | the Ethernet card's name for its network connection, and its place in the machine's list of cards |
| 106 | `OpCom.cs`: the operator console takes a register by its number, as the microcode does |
| 107 | `NetworkServer.cs`, `ConnectionManager.cs`, `ND100Machine.cs`: the machine lets go of its TCP ports when it is stopped, and a port that is taken is reported |
| 108, 111 | `TelnetModem.cs`, `HDLCTestMachine.cs`: the HDLC line closes its thread and its port, also when it is closed before the thread has begun |
| 109 | `BPUN.cs`: the boot file is closed after reading |
| 110 | `ND100Machine.cs`: full speed from the start (decision 67) |
| 112 | `Nd100SintranNd5000OctobusBootHarnessTests.cs`: fitted and taken into the build; its write watch lies in the card's memory (`tests/Rebuilt/WriteWatchRam.cs`) |
| 113 | `ConnectionManager.cs`, `ND100Machine.cs`: a terminal's TCP port is opened when it is asked for, can be changed and taken away, and is closed with its last terminal; a CPU that is built again drops the lines of the cards that are gone (before, a caller could reach a card no longer in the machine) |
| 103 | `OpCom.cs`, `PrintOctal`: the operator console prints a value as the microcode does, six octal digits, whatever number base the program is set to (with hex it printed `0x35` for 055065) |
| 114 | `ConsoleBreakLine.cs`, `ND100Machine.cs`, `RetroCore.Machines.ND100.Tests.csproj`, `Nd100TcpConsoleBreakTests.cs`: Ctrl-E on the operator console's TCP line gives the host's commands there: the line can be asked for a command without waiting, the machine tells the host, and the two old tests run in the host of this repository |
| 115 | `RetroCore.Machines.ND100.Tests.csproj`, `Nd100TcpConsoleBreakTests.cs`: The Ctrl-E tests run with the debugger commands of the host programs |
| 116 | `Nd100TcpConsoleBreakTests.cs`: A comment of the original Ctrl-E test is back |
| 117 | `TelnetModemV2.cs`, `TelnetServerV2.cs`: Telnet V2: the server closes its client's connection, the modem keeps the order when its queue is full |
| 118 | `NDBusDiscControllerSMD.cs`: SMD controller: a sector the disk gives no data for sets status b7 and b12 (manual ND-11.020.01) |
| 119 | `HDLCTests.cs`: HDLC transfer test over TCP: waits for the transfer on the host's clock, not on a number of ticks |
| 120 | `HDLCTests.cs`: HDLC: a test that ten kilobytes arrive byte for byte |
| 121 | `IInstructionDecoder.cs`, `ND100InstructionDecoder.cs`, `CodeAnalyzer.cs`, `MemoryStreamAnalyzer.cs`, `BasicBlock.cs`, `ControlledExecutionAnalyzer.cs`: Code analysis: jumps, calls, skips and data references of the ND-100, and what really ran |
| 122 | `IInstructionDecoder.cs`, `ND500InstructionDecoder.cs`: Code analysis: the ND-500 decoder gives marks and jump targets as before |
| 123 | `CodeAnalyzer.cs`: Code analysis: a conditional branch goes on to the next instruction too |
| 124 | `CodeAnalyzer.cs`: Code analysis: reachable code is counted inside the analysed range only |
| 125 | `CodeAnalyzer.cs`, `BasicBlock.cs`: Code analysis: no label and no block successor for a plain step to the next instruction |
| 126 | `CodeAnalyzer.cs`, `MemoryStreamAnalyzer.cs`, `ControlledExecutionAnalyzer.cs`: Code analysis: the original comments and the cycle estimate are back |
| 127 | `DMAControlBlocks.cs`: HDLC receive list: no limit of 128 entries, and the pointer stays at an entry that is not free |
| 128 | `DMAControlBlocks.cs`: HDLC receive list: the old comments kept as history |
| 129 | `IInstructionDecoder.cs`, `ND100InstructionDecoder.cs`, `ND500InstructionDecoder.cs`, `CodeAnalyzer.cs`: Code analysis: text strings are found, read as words on the ND-100 |
| 130 | `HDLC/DMAReceiver.cs`: with no free receive block the card turns receive DMA off |
| 131 | memory parity from the Ethernet card reaches the CPU; the fetch mark in the error status (`CpuND100.MMS.cs`, `OpCom.cs`, `Instructions.SystemControlInstructions.cs`, `NDBusEthernetII.cs`, `ND100Machine.cs`) |
| 132 | `NDBusDeviceBase.cs`: a DMA read is marked as one, like a DMA write; `NDBusEthernetII.cs`, `CpuND100.PageTableViewer.cs`: a debugger look checks no parity |
| 133 | `ND100Memory.cs`: the debugger looks at a card's memory without reading it |
| 134 | `OctobusTpeBootHarnessTests.cs`, `EthernetIITpeBootHarnessTests.cs`, `Nd100EthernetIILinkPeerTests.cs`: one object per test, so each test sees only its own console text |
| 135 | `NDBusEthernetII.cs`: the timer chip the card does not have is out (decision 77); EF0100 to EF01FF is the second copy of EF0000 to EF00FF. The checker now knows removals by decision: `nd-removed-comments.json` |
| 136 | ND-500 processor tests: recorded cases come from the test data folder; the kernel tests take a line apart with `KernelDisassembler.cs` |
| 137 | `TestMON_RealProgramRun.cs`: says which SINTRAN user it runs as, so a login in another test does not change its result |
| 138 | `TestND500_Table13Constants.cs`: the run through all recorded cases in four parts, every fourth file each; all cases still run |
| 139 | `MpmAccessTrace.cs`, `Nd100SintranNd5000OctobusBootHarnessTests.cs`: the watch on written memory works on the shared memory of the ND-500 too |
| 140 | `CpuND500.MMU.cs`: a capability on the second page of the process segment is read at the width of the processor's own table entry (2 bytes on the ND-500). A fault, also in the old code: domains 8 and up got wrong capabilities |
| 141 | `ND500Machine.cs`, `Nd500TelnetShellHost.cs`: the stand-alone ND-500 is made by name; a telnet session can use a terminal that listens already |
| 142 | `ND500Machine.cs`: a reset ends the SINTRAN command line |
| 143 | `Nd500MachineShell.cs`: a program that ends on a trap nobody handles gives the PROGRAM STOPPED line and the next program can run. Before, also in the old code, the trap went on up and ended the whole program |
| 144 | `CpuND500.MMU.cs`: a look from the debugger adds no page and no segment |
| 145 | `TestND500_DemandSegments.cs`, `Nd500GenerationContractTests.cs`: memory added on first touch is tested with the program's own access, not with a look |
| 146 | `CommandTableBuildsTests.cs`: the test builds the command registry of a host program with every module in it; the test is in the build again |
| 147 | `CpuND500.ProcessControl.cs`, `Nd500CpuProcessBridge.cs`: a process that is started or resumed runs only when all of its state is in place. A fault, also in the old code: see 148 |
| 148 | `CpuND500.ProcessControl.cs`, `.IndirectSegments.cs`, `.Trap.cs`, `Nd500MicrocodeServicer.cs`, `Nd500CpuProcessBridge.cs`: SINTRAN's next message waits until the instruction that stopped has ended. 147 and 148 are two gaps between the ND-100's thread and the ND-500's thread: one process's registers and faults could end up with another process |
| 149 | `SintranPath.cs`, `OpenFileTable.cs`, `SintranEmulation.cs`, `MON_221_CRALF.cs`, `MON_256_DEABF.cs`, `MON_54_MDLFI.cs`, `Nd500Shell.cs`, `Nd500MachineShell.cs`, five test files: the current SINTRAN user belongs to one processor's file table. It was one value for the whole program, so a login on one machine changed the file area of every other |
| 150 | four test files: a note at the comments that say the user is shared |
| 151 | the test that places a program ten times in one start of SINTRAN checks its result; it passed also when no program ran |
| 152 | `NDBusEthernetII.cs`, `EthernetII/NDBusEthernetIIHle.cs`: the network chip gets its own 10 MHz clock (own file `Network/LanceClock.cs`), because the shared chip now receives at the speed of the cable |
| 153 | `NDBusEthernetIIHleTests.cs`, `Nd100EthernetIIRuntPaddingTests.cs`: a frame gets the time it takes on the cable before the next one is sent |
| 079 | Section 8.2. The three copied code analysis files that did not compile as copied (all in `src/CPU/RetroCore.CPU.ND100/src/OldFramework/CPU`). `CodeAnalyzer.cs`: the disassembler type of this repository, and the ND-100 machine where the old machine base class stood. `MemoryStreamAnalyzer.cs`: one using line. `ControlledExecutionAnalyzer.cs`: the ND-100 machine; the cycle total of the CPU base here; the memory recorder taken from the bus; and the analysis' own stop addresses kept in a small debugger host of its own, which sits in front of the debugger attached before and is taken away again after the run (the old code put temporary entries into the break point manager, which is not in this repository). No comment removed (checker: 0 errors). |
| (no hand edit) | Section 8.2. `PROG`, `DUMP` and `DIR` are written new in `ND100CommandModule.Files.cs` with the old lines; 15 tests in `tests/Rebuilt/ND100FileCommandTests.cs` (the two-bank test turns paging on with two different page tables; `DIR` runs against the TPE test floppy of the test data folder). Where they differ from the old commands, on purpose: `PROG` stops with an error when the file ends inside the second bank (the old one wrote 177777 for each missing word); `DUMP` without a file to write prints the text (the old one always failed there, it read a word that was not given) and a file it writes holds the new text only; `DIR` takes the file to write a copy to (the old one wrote into one fixed folder of one PC) and opens the image for reading only. Question 50 asks about one old oddity kept in `DUMP` |
| 018 | the cards' interrupt lines into the CPU without the old per-tick loop | `NDBusDeviceBase.cs`; new `NDBusInterruptLines.cs`, `CpuND100.InterruptLines.cs` | 474 |
| 016 | symbol names from the symbol provider (3 log lines); the old symbol type list as its own file; two do-nothing break point checks out of the old I/O port object | `Instructions.SequencingInstructions.cs`, `Instructions.RegisterOperations.cs`, `OldFramework/CPU/IOPorts.cs`, new `OldFramework/CPU/SymbolType.cs` | 474 |

Read for the next edits, not yet done:

- **Cycle count.** The host program's run loop here measures progress by the CPU's cycle total
  (`TotalCycles`, read in `Hosting/RetroCore.Hosting/src/EmulationEngine.cs`). The old ND-100 code
  kept no cycle total. The ND-100 is ticked once per clock cycle, so the clock method must add
  one cycle per tick (`AccountCycles(1)`) and count the instruction where the old code did
  `regs.TotalInstructionsExecuted++`.
- **The registers' "clear halt" method** (`Registers.cs` line 1323) sets the stop mode and the
  run state. The stop mode is on the CPU here and the registers class does not know its CPU.
  Nothing in this repository calls the method yet. To be solved with the stop mode edit.

### 7.9 The port onto this repository's way, part by part (decision 12)

Read first, in full: `docs/PACKAGE-STANDARD.md`; `Core/RetroCore.CPU.Base/src/CpuBase.cs`; the
machine guide and the paging guide (Ronny's skills `retrocore-machine` and `retrocore-cpu-mmu`);
the Z80 CPU's `ExecuteOne` as the pattern. What the rules ask of a machine here, in short: the
CPU has `ExecuteOne()` (not virtual, returns the ticks, checks break points itself); the machine's
`Run` gives those ticks to the device scheduler with `ProcessTicks`; only the scheduler calls a
chip; a CPU never steps other chips; paging is a sealed `IAddressTranslator` plugged into the
CPU and it never throws; nobody subclasses the bus; the machine is one fluent `MachineBuilder`
chain with `.Clocks(...)`, `.Interrupts()` and `ConnectBoard()`; nothing reads the host's clock;
every rate has a source written beside it.

| Part | State | What was found (read in the code, 2026-12-27) |
|---|---|---|
| 1. CPU run method | **done** (edits 011, 012; errors 510) | The old loop waits for the registers' cycle counter to reach zero, but no ND-100 code ever sets it. So each old clock tick ran one instruction and the cards were clocked once per instruction. `ExecuteOne()` returns 1 tick per instruction (0 at a break point or halt). |
| 2. Paging | **mapping done** (edits 013, 014; errors 503). Open: virtual break points (question 20), memory through the machine's physical bus (with part 4). 006 is redone (edit 015). 002 is NOT redone: the instructions already do their I/O through the bus; the old I/O port object is used only by the operator's communication and by two tests (question 21) | **Went out of `CpuND100.MMS.cs`:** the body of `mapVirtualToPhysical` (223 lines), `checkPageProtection` (100 lines), the body of `IsAddressShadowMemory` (29 lines), three break point checks (7 lines each). **Came in:** `Nd100Mmu.cs` (the same mapping, sealed, `IAddressTranslator`, never throws, with a cold call that changes nothing); in the CPU a short `mapVirtualToPhysical` that calls it, and two methods that set the status register and raise the interrupt with the old lines. Checker: 72 comments of the old file are now in `Nd100Mmu.cs` word for word, none lost. The copy tool's checker learned two things for this: a comment may move to a named companion file (`comment_homes` in the rule table), and comment lists are lined up as a whole. |
| 3. Cards | **the scheduler's call is in** (edit 017; errors 474). Open: the clock card's host-clock wait (question 24) | Read 2026-12-27: of the 19 `Clock` methods, 11 are the card base class (`NDBusDeviceBase`) and ten cards on it; the base class now takes the device scheduler's call and does one tick of work, the same method the old loop called. The others are not cards: two helpers called by their own card (`IOTimer`, `LanceHostLink`), one chip inside the SCSI card, the unused old bus master class (marked obsolete in the old code), and four that belong to the Ethernet card's own 68000 machine (question 11). The old memory class has one more, an empty method (part 4). The cards count their delays in ticks themselves, so each is registered at the scheduler's own tick rate. The tests call a card's `Clock()` directly 148 times; that method stays. |
| 4. Machine | not started. Read for it 2026-12-27: | `ND100Machine : MachineWithConfig` (old base), no builder, no scheduler, clock event hooked in two places. **What the old machine did after every instruction, in this order:** the memory's clock (an empty method); the connection manager's clock (polls the TCP lines); every card's clock, each inside a catch that records a card that throws and carries on with the others; then the OR of all cards' interrupt bits (levels 10 to 13) into the CPU's interrupt register, with a forced check for a level change - every tick, also when no bit is set. **How it is built here:** `EnableDeviceScheduler(507 500)`; the run loop feeds one tick per instruction (`ExecuteOne` returns 1); the connection manager, then every card, are registered at that rate in the old order; the cards' interrupt lines reach the CPU through the ND bus's lines object (see "The cards' interrupt lines into the CPU" below), not through a scheduled loop. Where the per-card catch goes is still to be settled when the part is written. **The tick unit and its source:** 507 500 ticks in one emulated second = `NDBusRTC.TicksPer20Ms` (10 150) times 50. The figure is the old code's own calibration (its comment: the value from the old build without host-clock pacing, checked with the clock test program RTC.BPUN), not a number from a manual. **Not in this checkout:** the builder words for clocks and interrupt lines and the one-call board connection that the machine guide describes (`.Clocks`, `.Interrupts`, `ConnectBoard`) - searched 2026-12-27, no such code on `main`. The machine therefore registers its devices with `RegisterDeviceByFrequency`, as the Tiki-100 does. |

**Part 2, paging - what the old code does and how it is moved** (read in full, 2026-12-27:
`CpuND100.MMS.cs`, 1 281 lines):

- `mapVirtualToPhysical` turns a 16-bit address into a physical one: picks the page table from
  the level's control register (4 tables, or 16 on the second paging type), checks the permit
  bits and the ring, lowers the ring when ring 3 runs lower-ring code, checks that memory exists
  there, marks the page used / written. On a fault it sets the paging status register and
  raises the internal interrupt by throwing, from inside the mapping.
- Ring 3 (or paging off) sees the page tables themselves at the top addresses ("shadow
  memory"); they are kept in the registers object, not in memory on the bus.
- The physical read and write catch any exception from the bus and treat it as "no memory
  there".
- **Moved to:** a sealed class `Nd100Mmu : IAddressTranslator` in the CPU package holding the
  mapping. It never throws: it returns the fault and keeps which table, which page and which
  interrupt it was. The CPU's own `mapVirtualToPhysical` stays as the caller: on a fault it
  sets the status register and raises the interrupt exactly as before. The cold calls (for the
  debugger) change nothing: no used / written marks, no ring lowering, no status register.
  "Is memory there" is asked of the bus (`IsAddressMapped`) instead of catching an exception.
  The side value says which page table (standard or alternative) and whether it is an indirect
  read; the context override is the interrupt level. One physical space (0): both page tables
  of the ND-100 lead to the same memory. (The sketch in the paging guide - one table per level,
  an instruction space and a data space - is not how the machine works: the level's control
  register picks among 4 or 16 tables.)
- The 13 old break point checks in these methods go out; the translator's access event and the
  bus's access event take their place (decision 9).

**Part 4, the memory class - what it does and where each thing goes** (`ND100Memory.cs` read in
full, 2026-12-27). The old class is the bus, the card cage and the console switch in one:

| What the old class does | Where it goes in this repository |
|---|---|
| Main RAM, with the memory type code 0x08 that the error-correction check asks for | `.Ram(...)` in the builder chain |
| The clock card and the console terminal that every ND-100 has; on an ND-10 five more fixed cards | made by the board class, put on the bus as 16-bit I/O devices |
| Cards plugged in later (from a set-up script or a console command) | the board class attaches them to the bus and registers them with the scheduler, the way the PC machines here take a card |
| A card's own memory window over main RAM (Ethernet card 512 KB, ND-500 interface, octobus card), found first, before RAM | the memory class keeps its list of card windows and its two access methods, and is given to the bus as its intercept (the bus's hook that is asked before RAM); see the findings below and question 26 |
| Things done on every access to the octobus window: the read that the ND-5000 station answers in place of the memory, the note when a word is written to zero, traces and probes | stays where it is, in the memory class's two access methods, byte and word branch alike; the intercept calls them for an address a card window claims |
| The log of ND-100 accesses to a live Ethernet card's memory | into the Ethernet card's window device |
| "No memory here": throws, and the CPU turns the catch into the memory-out-of-range interrupt | the bus's own handler for an unmapped access (it exists: the 68000 machines use it for their bus error); the CPU's physical read and write ask `IsAddressMapped` first instead of catching |
| 16-bit I/O (IOX) by a port table | the bus has it (`ReadIOWord`, `WriteIOWord`, `AttachIODevice16`) |
| Which console terminal the keyboard goes to (F1 to F5), key presses | stays with the board or the machine; it is not bus work |
| Everything else of the bus interface answered with "not supported" | gone: the standard bus answers |

**The cards' interrupt lines into the CPU** (Ronny's point of 2026-12-27; analysed in the code the
same day, built as hand edit 018, compiles, **not yet proven by a test**).

*How the old code did it.* After every instruction the machine called each card, ORed the
cards' interrupt bits (one bit per level, 10 to 13) into one 16-bit value and gave it to the
CPU. The CPU then did two things, every time, also when the value was 0: it ORed the bits into
PID (the register of pending interrupts), and it set the flag that makes the next instruction
start with a check for a level change. Three things follow and must be kept:

1. *A card holds its line.* The bit stays set in the card until the IDENT instruction or the
   card itself clears it. Because the OR was repeated after every instruction, a level the
   program had cleared in PID came back one instruction later while the card still asked.
2. *One instruction of delay.* A line raised while instruction N runs (by a write to the
   card) or in the cards' tick after it is seen when instruction N+1 starts.
3. *The check is forced on every instruction* once a machine is around the CPU. The check
   also looks at the internal interrupts (level 14). A CPU with no machine (the instruction
   tests) never got that forced check.

*Why the old way cannot stay.* The scheduler now calls the cards, one by one, and its call
carries no return value; this repository has no shared bag for interrupts on purpose (a chip
tells the CPU itself). The CPU base class's own interrupt call has one flag per kind of
interrupt, not four levels with a card behind each, so it does not fit the ND-100.

*What is built.*

| Part | What it does |
|---|---|
| Card base class (`NDBusDeviceBase.InterruptBits`) | raises an event when its bits change. Nothing else in the cards changed |
| `NDBusInterruptLines` (new, in the ND bus package) | holds the plugged-in cards; when a card's bits change it ORs all cards again and hands the 16-bit value to the CPU. `Bits` shows the lines (what the old machine showed as its gathered bits) |
| CPU (`CpuND100.SetExternalInterruptLines`, new file `CpuND100.InterruptLines.cs`) | keeps the lines as last set. At the start of every instruction (`ExecuteOne`, after the break point check) it calls the old, unchanged `ExternalInterruptUpdate` with them: OR into PID, force the check. Only when lines are connected, so a bare CPU behaves as before |

Points 1 to 3 hold: the OR into PID is repeated before every instruction; the run loop runs
the scheduler between two instructions, so the lines the CPU takes before N+1 are the cards'
state after their tick for N; the forced check comes with the connection. There is no loop
over the cards per instruction any more, only when a bit changes.

*Considered and not chosen:* a small scheduled device, registered last, that loops over all
cards every tick and calls the CPU (the old loop moved into the scheduler). It works, but it
depends on being last in the tick - a card plugged in while the machine runs would come after
it - and it walks every card on every instruction for a value that seldom changes.

*Still to do for this:* the machine creates the lines object and connects every card it plugs
in (part 4); the search the IDENT instruction does (first card, in plug order, that asks on
the level) is in the old machine class today and moves next to the lines; tests: a card
raising and dropping a line, two cards on one level, the one-instruction delay, a cleared PID
bit coming back, a bare CPU left alone.

**Findings that decide how the memory is built** (read in the code 2026-12-27):

1. **The ND-100 uses the bus's plain memory calls, not its numbered address spaces.** The ND-100
   has one physical memory. The CPU does its own paging first (`Nd100Mmu`) and then reads the
   physical word with the bus's ordinary 16-bit read. The cards do their DMA with the same calls.
   The debugger's watch points hang on these calls too. The bus's other set of calls (for machines
   with several physical buses, such as the Sun) has no intercept and does not tell the debugger.
2. **A card's window must win over main RAM, and the shipped set-ups rely on it.** The Ethernet
   set-ups give the machine 4 MB of RAM; the Ethernet card's 512 KB window starts at 2 MB
   (bank 16). In the old code the cards were asked first. In this repository's bus fast RAM is
   asked first and devices last, so a card put on the bus as an ordinary memory device would
   never be reached there. The bus has one hook that is asked before RAM (`IMemoryIntercept`,
   made for memory expansions that must override base RAM). That is what the windows use.
3. **Every ND-100 memory access by the CPU and the cards was byte by byte in the old code.** The
   old 16-bit read is two byte reads (`MachineMemory.ReadMemoryW`), and each lands in the byte
   branch of the old memory class. The bus here also hands a 16-bit access to the intercept as
   two bytes, so the CPU and the cards reach the same branch as before. The word branch has
   one caller: the ND-5000 octobus boot test reads whole words from the memory class directly
   (`Nd100SintranNd5000OctobusBootHarnessTests.cs`). So both access methods stay on the memory
   class unchanged, and the tests keep calling them.
4. **"Is there memory at this address" and "what kind of memory is it"** are asked by the CPU:
   the first on every mapped access, the second by the error-correction check, which depends
   on a card's memory being found before main memory (comment at `CpuND100.MMS.cs` line 379).
   The bus's own answers do not know the intercept. So the CPU asks the memory class, through
   a small interface in the CPU package (`INd100PhysicalMemory`), and the memory class answers
   with its unchanged card-first search. A bare CPU on a plain bus asks the bus, as before.

Open points found while reading; each goes to the questions file when its part is opened:

- **The tick unit.** One tick per instruction means the scheduler is given "instructions per
  emulated second" (as the S/370 machine here does). The number needs a source (an ND-100
  manual's instruction times). Not looked up yet.
- **Idle fast-forward.** The CPU holds a hook to the clock card that fires its next pulse when
  SINTRAN idles on level 0. Here that is the machine's job: jump the scheduler to the next due
  tick. The hook leaves the CPU when the machine part is done.
- **Stepping.** The old per-tick method took a flag that forced the run state while the old
  debugger stepped. `ExecuteOne()` has no flag; how a step is asked for here is read with part 4.
- **Tests.** Four test files call the old per-tick method by name
  (`ExecuteOneClockCycle(false)`). They are not edited by hand; the name change goes into the
  rule table when the test projects are made.
- **Test set-up.** The tests build the old memory class and the old bus wrapper themselves
  (18 files, 100 files). Question 19 in the questions file.

### 7.10 The Ethernet II card's own 68000: how it is joined (read 2026-12-27; built as hand edits 038 to 045 and 052; the card's 197 tests pass)

Read in the old 68000 emulator (old repository, `Emulated.HW/Motorola/CPU/MC68K`, files
`Cpu68K.cs`, `Cpu68K.Interrupts.cs`, `Cpu68K.Fetch.cs`) and in this repository's
(`src/CPU/RetroCore.CPU.MC68K/src/MC68KCpu.cs`). The card and its tests use these old members;
each gets a home in ONE new class of the card package, named as before (`Cpu68K`), which holds
this repository's 68000 and the board logic that the old emulator had inside it:

| Old member (users) | Old behaviour | Here |
|---|---|---|
| `ExecuteOneClockCycle` (card) | one clock; at "no clocks left": look for an interrupt, run one instruction, take its clock count; then count one down. The old table has a count on NOP only (4), so in practice one instruction per clock | the same, with the old counts (hand edit 052). This repository's 68000 counts real clocks per instruction; they are not used for the card (question 37) |
| `SetHalt` (card) | a halt bit; a halted CPU runs no instruction and takes no interrupt | a flag in the new class |
| `pending_irq`, `InterruptControllerSetInterrupt`, `EnableInterrupts` (card, tests) | one bit per level 1 to 7, highest above the CPU's mask wins; level 7 is queued when the mask is 7; an on/off switch | word for word in the new class |
| `OnInterruptAck` with `InterruptAck` (card, 7 methods; tests) | at the instruction boundary: clear the level's bit, ask the card, enter the interrupt with the answered vector | the new class does the same at the same moment, then writes level and vector into this repository's 68000, whose next step enters the interrupt at once. No change to the shared 68000. Third choice of question 30 |
| `RaiseTrapBusError` (card) | throws inside the memory access | throws this repository's `BusErrorException`, which `ExecuteOneSafe` turns into the bus error entry |
| `SetIrqFlag(RESET)`, `OnReset` (card, tests) | switch the priority part on, tell the card, clear the CPU, read stack pointer and start address; a start address of 0 keeps the CPU stopped | `Reset()` of this repository's 68000, the rest in the new class |
| `regs.PC`, `regs.IPL`, `regs.A0..A3`, `regs.D0`, `regs.D1`, `regs.StatusRegister`, `regs.FunctionCode` (card, tests) | registers | a small view onto this repository's registers |

Difference that stays: the old "runaway guard" (halt after many traps in a row with no instruction finished) protected the host program and is not carried over. Measured when the card's tests ran (2026-12-27): with this repository's real clock counts the firmware's memory size loop alone needs about 2.9 million clocks (131 072 rounds of a 12-clock and a 10-clock instruction) where the old emulator used 262 144, and the tests allow 2 million; with the old counts the firmware reaches its first result at clock 267 000 and its second at 268 000, the same as in the old repository.

### 7.11 What the old ND-100 debugger file has, and where each part goes (decision 13)

Read 2026-12-27: `src/Machines/NorskData/RetroCore.Machines.ND100/src/ND100Machine.Dap.cs` (438
lines, 37 errors) and the debugger part of `ND100Machine.cs` (lines 1356 to 1589, 16 errors),
against this repository's debugger session
(`src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`).

| # | Old part | What it gives the person debugging | State here | Work |
|---|---|---|---|---|
| 1 (done, hand edit 047) | Four views of the machine: "Interrupt levels" (current level, previous level, the 16 levels, each opening into that level's registers with its paging register decoded), "Status flags", "Terminals" (receiver and transmitter state of every terminal), "HDLC" (state of every HDLC card) | answers "which level is this, what is the other level doing, why does typing not arrive" | the session shows two fixed views (registers, memory spaces) and a machine cannot add any | a small interface in the shared debugger package that a machine implements to hand in views and their values; the session lists and serves them; the ND-100 code that fills the views stays as it is |
| 2 (done, hand edit 047) | Console: what the ND-100 console prints is kept for the debugger to read; text sent from the debugger is typed at the console, with `hex:1B0D` and backslash forms for control characters | drive SINTRAN unattended (log in, wake the terminal with ESC) | the protocol package has the `consoleWrite` request; the session does not answer it | the session answers it for every machine through the machine's console port, with the decoding of `hex:` and backslash forms in the session (the old comment says: decoding is the server's job) |
| 3 (done, hand edit 048) | Memory read, write and disassembly in the ND-100's address spaces: physical, instruction side, data side, each at a chosen interrupt level | read another level's memory without switching to it | read 2026-12-27: the session parsed the prefixes and `@level` only for break points; read, write and disassembly took a bare number and went through the CPU's own debugger read | the interface `IMachineDebugMemory`: a machine that has it does its own read, write and disassembly; any other machine refuses a prefix or a level |
| 4 (done, hand edit 049; ND-100 side not tested yet) | Break points on memory by address space and level, and a break point on a change of interrupt level | stop when SINTRAN touches an address at level 12 | read 2026-12-27: the old debugger request made a list entry with address and kind (virtual or physical, read or write), a condition and a hit count, and no level filter; a level break point came from the old command line only. The ND-100 CPU asked an attached checker and nobody was attached. The paging part's access event is never raised (its raising method has no caller) and is left as it is. | the CPU's own question is answered: the machine passes it to the session (address, page table, level). The unit is settled in one place, the machine: a break point address is a word address like in a memory read; the machine turns a physical one into the two bus bytes. |

Order: 1, 2, 3, 4. Each shared addition gets tests in the shared package and is shown to fail first.

### 7.11a What the old debugger could do that the shared debugger cannot yet (decision 35)

Read 2026-12-27, function by function: the old machine debugger file
(`Emulated.HW/Common/Machine/MachineBaseDAP.cs`, 2334 lines), the old break point code
(`Emulated.HW/Common/CPU/BreakpointManager.cs`, `AdvancedBreakpoint.cs`, `BreakpointConditions.cs`),
the old server (`Emulated.DAP`), against the shared debugger session
(`Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`). The read was done by a helper;
Claude checked four of its findings in the code (launch and attach here do nothing more than
answer; the old "is this a call" always says no; the old memory checks are compiled in). **Every
other row is checked in the code again before it is built.** The parts of 7.11 (views, console,
memory by address space and level, memory and level break points) were found to be there.

Worked in the old debugger, missing here:

| # | Old function | Here today |
|---|---|---|
| A1 | Launch with a program file, the part "a known file type is attached as a device and booted" | not built: the old list of file endings was Commodore's and refused .img on the ND-100. Own job after the move (decision 50) |

In the old debugger's interface but never worked there, and missing here (built properly here,
not copied):

| # | Old function | Why it did nothing in the old code |
|---|---|---|
| B9 | Break point on a source line | the address was made up (`0x1000 + line`); needs a line-to-address list; own job after the move (decision 48) |

Seen on the way, to fix with the rows above: a physical memory break point's stop message shows a
byte address and one byte, not the 16-bit word (the bus reports bytes; the whole word is shown
for a write by virtual address only); a read by virtual address is asked about before it
happens, so its stop message has no value; a stop on a change of interrupt level is reported to
the client as "pause".

Built 2026-12-28 and taken off the list above: step over a call and step out (shown as whole
runs through a debugger session on the ND-100 machine), a condition and a hit count on an
instruction break point, and the same two on a break point on memory (two accesses inside one
instruction count as one, because a 16-bit access reaches the debugger as two byte accesses; so
a block move over a watched range inside one instruction also counts once). "Evaluate" works
out the same language, so `[0xE780]` shows a memory cell and `A + 1` a sum. A write by virtual
address on the ND-100 tells the debugger the 16-bit word it leaves (also for a write of half a
word), so the stop message shows it, and a condition on a memory break point can name it:
`VALUE`, and `ADDRESS` for where. "Stop when the value changes" is the condition
`VALUE != [ADDRESS]` on a write break point (shown on the ND-100; on a machine whose bus reports
a write after it happened the two are equal, not checked for any other machine). The machine
stands after the instruction that wrote, as with the old ND-100 debugger. A client can ask for
the machine to be paused when it joins (`attach` with `stop` or `stopOnEntry`), to be stopped at
entry (`launch` with `stopOnEntry`; told as "stopped at entry"), and to be left stopped when it
goes (`disconnect` with `terminateDebuggee` or `suspendDebuggee`); without the wish nothing
changes. A break point on an instruction, a function or memory can carry a log message
(`logMessage`): it writes a line to the client instead of stopping, when its condition and hit
count say so; parts in curly brackets are worked out in the condition language (`{PC}`, `{A + 1}`,
`{[0x700]}`, and on memory `{ADDRESS}` and `{VALUE}`). The condition language is the one of the
nd100x debugger: registers by name, numbers (`123`, `0777` eight-based, `0xFF`), `[address]` for
memory (on the ND-100 the 16-bit word), comparisons, `and` / `or` / `not`, arithmetic and bit
operators. A text that cannot be read, or a register the CPU does not have, is refused when the
break point is set; a condition that cannot be worked out when reached (memory with no page
behind it, division by zero) stops the machine and says why. Hit count: `5` or `>=5` from the
fifth time on, `==5`, `>5`, `<5`, `<=5`, `%5` every fifth.

Break point on an I/O port (B6), built 2026-12-28: a data break point whose id is `io:` and the
port number (`io:0xC5`, `io:197`), on a read, a write or both, with condition, hit count and log
message as the others (`ADDRESS` is the port, `VALUE` what is written or was read). The session
listens to the bus's I/O side only while it holds such a break point. The ND-100's IOX and IOXT
use the shared bus's 16-bit word ports, which told nobody; the bus now reports each word access
that reaches a card (`IWordIoAccessSource.IOWordAccessed`: a read after it with the word, a write
just before the card takes it). Shown on the ND-100: an IOX that writes the console's output port
stops the machine after that instruction with "I/O port 0xC5: write 0x0041". Not covered: I/O the
operator monitor does through the old port object (decision 36) is not seen by the debugger, and
an access to a port no card answers is not reported.

Launch with a program file (A1), built 2026-12-28: the session hands the file to the machine
through the interface the host already uses for a file dropped on the window
(`IProgramLoadable`), asks for the program to be started unless the client wants to stand at
entry, and lets a paused machine run on after a load. A machine that cannot take a program file,
or says no to this one, makes the launch fail with the reason (question 46: before, every
machine ignored the file). The ND-100 copies the file into memory from address 0 and sets the
program counter to 0, the one old path that worked on it (own file
`ND100Machine.ProgramLoad.cs`); it names no file ending, so the host does not take a dropped
file for an ND-100 program.

One break point off and on, count and last time (A8), built 2026-12-28: the request
`setBreakpointEnabled` (`kind` "instruction" or "data", `breakpointId`, `enabled`) switches one
break point off or on; switched off it stays in its list, is not counted and never stops. The
two lists (`listInstructionBreakpoints`, `listDataBreakpoints`) show for each break point
`enabled`, `hitCount` (the times the machine came to it while it was on, whether it stopped or
not - as the old code counted) and `lastHitTime` (UTC). Break points on instructions and on data
are numbered apart, which is why the request names the list. Shown as a whole run on the ND-100
(a break point in a loop: 4 arrivals to the stop, none while off, 5 more after). Limits: a break
point on a register or on a change of level is kept by the CPU or the machine and cannot be
switched off, only taken out of the list (the request says so); count and on/off start again
when a client sets its list anew, because that makes new break points - the old code did the
same; there is no command for it in the command line yet (the old one had it in its window only).

The "Memory" view (A9), built 2026-12-28 for every machine: one line, "Memory" = "Size: N bytes",
where N is the highest address with memory on the bus plus one (the old rule). Read in the old
code: the old ND-100 never set its size, so its view always said 65536 bytes whatever memory the
machine had. Measured here on the ND-100: "Size: 2097152 bytes" (the 2 MB it starts with). Memory
inside a named memory space (machines with an MMU) is not counted; "Memory Spaces" shows that.

The old request spellings (A12), built 2026-12-28: `$console/enable`, `$console/read`,
`$console/write`, `$symbols/list` and `stepOver` do the same as `consoleEnable`, `consoleRead`,
`consoleWrite`, `symbolList` and `next`, and the answer carries the name that was sent.

History, activity log and server counts (A13 to A15), built 2026-12-28 in the shared debugger's
server, read from the session object: `History` (the last 100 requests, answers and events; each
answer with the time its request took; sums and mean answer time), `ActivityLog` (the last 500
lines of the same plus "client.connected" / "client.disconnected", with a notice for each new
line and the old one-row text form), `Statistics` (the TCP port and when it was opened; for each
client connection its address, port, time of coming and going, requests, answers, events and
bytes each way). Requests are noted whichever way they come in; connections and bytes are counted
for TCP only, as in the old server. Bytes are those of the message bodies, as the old server
counted. The TCP server now tells when a client comes and goes - the hook that A4 to A7 need.
Fault found on the way and fixed: the TCP server hooked a connection's "closed" notice after its
reading had started, so a client that left at once could stay in the server's list.

Reading them from outside, and the size of each message (the rest of A16, and A17), built
2026-12-28. Two new requests: `getServerHistory` (optional `maxEntries` for the newest lines and
`filter` on name or error message, capital and small letters the same; answers the lines, how
many passed the filter, and the sums) and `getServerStatistics` (TCP port, when it was opened,
every client connection with its counts, and the last 20 messages over TCP with direction, kind,
name, size in bytes and whether an answer went well - the old server's list). The two requests
are not noted in the history or the activity log themselves, so a window that asks every second
does not fill the lists with its own questions. Two command-line commands: `dap.history
[--count N] [--filter TEXT]` (old name `daplist`; 20 lines unless told otherwise, with the old
header of sums) and `dap.stats`. A message is now counted just before it is written to the
client, not after, so a client that has the answer in hand finds it counted.

Known limits, not built:

- The call stack is one list for all 16 interrupt levels, so a call on one level and a return on
  another are mixed, and a step out can then wait at the wrong address.
- `[address]` in a condition reads what a memory reference without a prefix reads (the normal
  page table of the running level). Which table nd100x uses for it was not checked.
- A stop at a one-time stop of step over or step out is reported to the client as "breakpoint",
  not as "step".

Each part gets tests in the shared debugger's test project, shown to fail first.

### 7.12 The copied tests: what runs, what is left (measured 2026-12-27)

**How the tests were fitted (decision 21).** By rules in the move tool's rule table, per test folder: the tests take the bus from the ND-100 memory object (`mem.Bus`) and tell the CPU which object knows the memory layout, the same way the machine does; the ND-500 CPU's small local bus is made with the bus builder; the stop state and its reason text are read from the CPU; six import lines of old namespaces are emptied. Five hand edits where a rule would have hit other files too (061, 062, 063, 065) or the cause was in the code (064). What a test checks was not changed, with one exception that is written in the file: the I/O instruction test's port number (061).

**Test data (decisions 28 and 31).** No test data lies in the code repository. The tests read it from the test data folder with the shared helper `TestDataFiles` (rules in the move tool): the ND-5000 microcode image (`TestData/Nd5000Microcode`), the TPE test floppy (`TestData/NdFloppies`), the console line table and the captured network frames (`TestData/Nd100`), the 29 ND-110 vector files (`TestData/Nd110Vectors`). The files are in the media repository with a README each and lines in its `install-map.json`. The move tool's `data_files` list holds one file, the ND-500 assembler's own instruction table. The checker's last line: `copied files: 1470; tool-only and byte for byte by rule: 1422; hand-edited and checked: 48; data files byte for byte: 1; errors: 0`.

**The ND-500 assembler** (`CPU/RetroCore.CPU.ND500.Assembler/src`) uses nothing but the .NET library, so it has a project file of its own (not published as a package) and both test projects refer to it. 0 errors, 86 warnings.

| Test project | Here: passed / failed / skipped | Old |
|---|---|---|
| First: `Machines/NorskData/RetroCore.Machines.ND100/tests/RetroCore.Machines.ND100.Tests.csproj` (old folders ND100, ND110, NDBusDevices, Ethernet, Telnet; all files but 8) | **1286 / 0 / 10 (1296)** (2026-12-29), many of them new tests for rebuilt parts | old folders together: 569 / 0 / 10 for ND100, 197 for NDBusDevices, 25 for Telnet |
| Second: `Buses/RetroCore.Buses.NDBus/tests/RetroCore.Buses.NDBus.Tests.csproj` (old card test project; 64 files, 63 compile) | **721 / 0 / 4 (725)** (2026-12-29) | 703 / 0 / 4 (707) |
| Third: `CPU/RetroCore.CPU.ND500/tests/RetroCore.CPU.ND500.Tests.csproj` (old ND-500 test project; all files but the six for the microcode processors) | **2623 / 0 / 10 (2633)** (2026-12-29) | 2576 / 0 / 16 (2592), 26 of them for the microcode processors. Here 3 more: the run through all 38,822 recorded cases is four tests, so they can run side by side |

**Red tests in a normal run: none.** The two tests that were red for the missing ND-5000 microcode image pass since the tests take that image, and the TPE test floppy, from the test data folder (decision 28).

**Boot tests that run only on request**, all run here by name on 2026-12-27, the same sets run in the old repository the same day. The same here and there: the ND-110 instruction check from the TPE floppy as ND-110CX and ND-120CX, 3 of 3; paging and memory diagnostics, 8 of 8; the HDLC card's maintenance loop, 1 of 1; three more that boot the floppy to its prompt and list its programs. SINTRAN III from the BIGDISK0-L disk image as ND-100CX, ND-110CX and ND-120CX, 3 of 3 here (run from a scratch copy; not run in the old repository). SINTRAN with XMSG on the Ethernet II card: 2 pass; `Boot_Login_ModeTcpBoot_MustNotHalt` fails here and in the old repository with SINTRAN's answer `NO SUCH FILE NAME` - the command file is not on the disk image. The Octobus (5) and Ethernet II (4) programs pass since 2026-12-29 (hand edit 134; before that six failed in both repositories, because the tests shared one console text). **One fails here and fails the same way in the old repository** (in `src/BUGS.md`): `SyncModemTpeBootHarnessTests.SyncModem_MaintenanceMode_AllFourTestsPass` (the floppy's program reports an unexpected internal interrupt at IDENT PL12 and `wrong ident code`). The SINTRAN floppy boot test skips itself here and there: its floppy image is not found.

**The 9 files not in the build, by what they miss** (the compiler's messages, read 2026-12-27):

| File | Misses | Way forward |
|---|---|---|
| `ND110/MicrocodeGenerator/OpcodeMicrocodeGenerator.cs`, `ND110/ND110_CompareOpcodes.cs`, `ND110/ND110_CompareProgOpcodes.cs`, `ND110/ND110_FloatingPoint32.cs`, `ND110/ND110_GroupVectorTests.cs` | the old ND-110 test helper and its client for the remote ND-110 check (old folder `Emulated.Debugger`, not copied) | stays out (decision 25); named in `src/BUGS.md` |
| `ND100/Nd100FlomonAutostartTests.cs` | the ND file system package of RetroIO | stays out (decision 24); named in `src/BUGS.md` |
| `Telnet/TelnetPerformanceTests.cs` | the measuring package BenchmarkDotNet | stays out (decision 22); named in `src/BUGS.md` |
| second project: `Dap/TestDapMemoryReference.cs` | tests the old debugger's own address parser, which was not copied | stays out (decision 27): its checks are in the shared debugger's test project; named in `src/BUGS.md` |

### 7.13 The package cuts (step 7): what ties the folders together (measured 2026-12-29)

Read out of the built library: every use of a type in one folder by code in another (base types,
fields, parameters, method bodies). Constants the compiler writes in are not seen this way. "Old
helpers" is `CPU/RetroCore.CPU.ND100/src/OldFramework`.

| From | To | Uses | What it is |
|---|---|---:|---|
| ND-100 CPU | cards | 0 | only empty import lines |
| ND-100 CPU | ND-500 CPU | 1 | `CpuND100.cs`: every 512 instructions it calls the ND-500 side to look at pages it waits for |
| ND-100 CPU | old helpers | 14 | I/O port object, listing line, data width, decoder interface |
| ND-500 CPU | cards | 106 | the trace of the shared memory and its RAM (23), the reader of old environment settings (7); `CpuND500UCAdapter` (55) and `SimulatedND500` (21), which are card-side code in the wrong folder |
| ND-500 CPU | ND-100 CPU | 5 | the ND date helper (4), the ND-100's instruction count for a log line (1) |
| ND-500 CPU | old helpers | 11 | symbol kind, data width, decoder interface |
| cards | ND-100 CPU | 37 | interrupt lines, the two ND-500 interfaces, the names of the XMSG functions |
| cards | ND-500 CPU | 247 | the two ND-500 interfaces |
| cards | old helpers | 47 | line, character and I/O event types, memory type |
| old helpers | cards | 57 | the TCP line manager uses the modem, Telnet and network classes |
| old helpers | ND-100 machine | 7 | the two code analysis classes that run the machine |
| ND-500 machine | ND-100 machine | 17 | the a.out loader, the operator's console and keyboard |
| ND-100 machine | ND-500 machine | 1 | the interface that lists the ND-500 processors |

No loop is left when these are cut. The order, and what each cut moves:

1. **ND-100 CPU** (`RetroCore.CPU.ND100`): the call every 512 instructions becomes a scheduled call of the card
   that owns the ND-500; the TCP line manager with its line types goes to the cards folder, the code analysis
   classes to the ND-100 machine; the other old helpers stay with the CPU.
2. **ND-500 CPU** (`RetroCore.CPU.ND500`): the shared memory trace and the settings reader move in; the two
   card-side classes move out to the cards folder. It then refers to the ND-100 CPU package for the date helper
   and three small types.
3. **Cards** (`RetroCore.Buses.NDBus`): refers to both CPUs.
4. **The two machines**: the ND-100 machine refers to the ND-500 machine; the a.out loader goes to the ND-500
   CPU, the operator's console to the cards folder.

### 7.7 The joins of the ND-100 CPU class, member by member (read 2026-12-27, nothing edited)

What the copied ND-100 CPU files ask of the old CPU base class, what the old member did (read in
the old `CpuBase.cs` and `RegistersBase.cs`), and what this repository has (read in
`Core/RetroCore.CPU.Base/src/CpuBase.cs`, `Core/RetroCore.Machines.Base/src/MachineBase.cs` and
`Debugger/RetroCore.Debugger.Abstractions/src`). "Fit" is the edit Claude would make; none is made.

| The copied code uses | What the old one did | What is here | Fit | Waits for |
|---|---|---|---|---|
| base constructor `(registers, bus)` | kept both; built the register layout; read endian, address bits and number base from the CPU's description attribute; set up the break point manager and the call stack | base constructor `(bus)`; reads the description attribute and sets the bus endian; the registers are set by the CPU class | call the one-argument base, set the registers on the next line | - |
| `DataMemoryWidth`, `MemoryAddressBits`, `gdbArchitecture` set in the constructor | `MemoryAddressBits = 25` also set the bus's address mask (the comment in `CpuND100.cs` says why 25 and not 24); the other two were not followed to their readers | `AddressMask` on the CPU; `SetAddressBusMask` on the bus; no member with the other two names | address bits: set the mask on the CPU and on the bus. The other two: find who reads them first | - |
| the context object given to the instruction, disassembler and SINTRAN classes (`ctx`, `CpuContext`) | one object holding the CPU, its registers and the bus | not here; the CPU classes here hand those three over as they are | the three constructors take the CPU, the registers and the bus | - |
| `IOPort` (16 places; the IOX instruction and the operator's panel code) | an object on the CPU that raises a read, write and identify event per I/O address; it also asks the break point manager about I/O break points | not here. The class itself was copied (`OldFramework/CPU/IOPorts.cs`) | declare it on the ND-100 CPU class | decision 9 for its two break point lines |
| `ExecuteOneClockCycleImpl`, `base.ExecuteClockOut()`, `OnClockOut`, `OnIdleFastForward` | the old base called the CPU once per clock tick, checked execution break points, held the speed down, and raised a clock event that the cards and the machine hooked | here the machine owns the run loop (`MachineBase.Run`), calls the CPU, and clocks the devices itself; the base class has an execution break point check (`CheckBreakpointAndHaltIfHit`) and a speed hold (`DelayClockSpeedTicks`) | the clock method stays on the ND-100 CPU as an ordinary method; the clock event and the idle hook are declared on the ND-100 CPU class; the ND-100 machine's run loop calls them | decision 8 |
| `regs.stopMode` (ND-100: 2 places; ND-500 side: 54) | a plain value on the registers object, set and cleared bit by bit from anywhere | `StopMode` on the CPU, set only through `EnterStopMode(mode, reason)` and `ClearStopMode()`, which also tell the host program | each place calls the CPU's method with the old value plus or minus the bit | - |
| `regs.Cycles`, `regs.fetchedInstructionRef`, `regs.TotalInstructionsExecuted` | values on the old registers base | the count is on the CPU base (`TotalInstructionsExecuted`, raised by `AccountInstruction`); the registers base here has neither of the other two | declare the two on the ND-100 registers class; count through `AccountInstruction` | - |
| `TraceExecution(stage)` | built one trace line (address, bytes, text, registers) and sent it to the ring, the file and the log | `TraceInstruction(event, stage)` with a tracer object that builds the line from the registers marked for tracing | call the new one; mark the ND-100 registers for tracing. Whether the line then looks like the old one is not checked | - |
| `IsBreakpoint(address, kind)` with the kinds virtual read, virtual write, memory read, memory write, level change (9 places) and `Debugger.hitBreakpoint` (8) | asked the old break point manager; set a flag the old run loop read | execution break points on the CPU; memory watch points in the debugger, fed by a bus event and by an event before address translation that no CPU here raises yet. The interface text names the ND-100 as a coming user | decision 9 | - |
| `GetSymbols(address)` and the symbol kind (`SymbolType`, 27 places) | a symbol table on the CPU with a kind per symbol | `SymbolProvider` on the CPU; `AddSymbol(address, name)` without a kind | to be read against `RetroCore.Debugger.Symbols` | decision 8 |
| a call stack tracker to inherit from, with a calling-convention value | a class with steps to fill in per CPU | a closed class `CallStackTracker` and the interface `ICallStackTracker` | to be read: whether the ND-100 tracker can implement the interface with its own steps | decision 8 |
| a disassembler base with three steps to fill in, `Disassemble(address)` giving a `DisassembleInfo`, `DumpOpCodes` on the CPU | the base built the listing lines from the three steps | a base with `Disassemble`, `DisassembleSingleInstruction`, `GetMnemonicOnly`; the CPU hands it out as `DebuggerDisassembler` | the ND-100 disassembler keeps its three methods as ordinary methods and gains `GetMnemonicOnly`; the CPU hands it out | - |
| `SetIrqFlag` as an override | abstract on the old base; the ND-100 one, on RESET, also resets the registers and goes to the operator's panel state | `RaiseInterrupt(kind)`, which can be overridden, sets the flag on the registers | the ND-100 method becomes the override of `RaiseInterrupt`; its callers named by the compiler | - |

Rows with "-" in the last column do not wait for a big answer, but each still holds a small
judgement, and none can be tested before the whole package compiles (7.1, last paragraph). One
example, read in the code: the old "address bits = 25" set two things at once, the CPU's own mask
and the bus mask. Here the CPU's mask also decides how many digits an address gets in a trace
line, and the ND-100's program counter is 16 bits wide while its bus addresses are 25. So the two
masks must be set apart, and which value the CPU's own mask gets is a choice. Claude made none of
these edits in the night run; Ronny has since decided them (section 9, decision 11).

### 7.5 Names: microcode CPU against macrocode CPU (decided by Ronny, 2026-12-27)

There are three ND-500-family CPU emulators. They must never be mixed up.

| What it is | Package and namespace | Class |
|---|---|---|
| Macrocode CPU: runs instruction by instruction; acts as ND-500 or ND-5000 by setting | `RetroCore.CPU.ND500` | `CpuND500` |
| ND-5000 microcode CPU: runs the real microcode | `RetroCore.CPU.Microcode.ND5000UC` | `CpuND5000UC` |
| ND-500 microcode CPU: runs the real control store | `RetroCore.CPU.Microcode.ND500UC` | `CpuND500UC` |

- `UC` stands for microcode. `MC` is not used: it reads as macrocode just as well.
- The bare name (`ND500`, `CpuND500`) always means the macrocode CPU.
- Both microcode packages stay in the `CPU` folder; the layer is still `CPU`.
- The rename was step R, done 2026-12-27 by a rule tool (`rename-microcode-cpu.py`) in one commit:
  110 file paths and the text of 98 files. The tool's own check on the commit: every path, mode
  and byte of the new tree is what the rules give from the tree before it, and no old name is
  left. Build after it: 0 errors, 16 warnings (the same 16 as before). The ND-5000 control
  processor tests: 164 passed, 0 failed, 0 skipped, before and after.
- The same rules are in the copy's rule table: the old files that came over name these classes.
- Not checked: whether any tool or script outside this repository finds these two packages by
  their old names (question 16 names two places that do).

---


### The ND-100 machine class - what was read before building it (2026-12-27)

All of this was read in the code or counted, none of it is taken from memory.

1. **The copied tests drive the machine through the old machine base.** Counted in the copied
   ND tests: old run method `Run(address, maxTicks, ...)` 51 calls, `SerialDataOutput(char)` 79,
   `ConnectionManager` 38, `mem` 30, `cpu` 24, `LastAttachError` 22, `AttachDeviceFile` 22,
   `LoadBootStrapperFromDevice` 25, `systemBus` 13, `StorageManager` 12, `GetHardwareDevices` 12,
   `StopCpu` 3, `RunTicks` 2. Tests may not be edited, so the machine class must offer these
   members with the old shapes, built on this repository's base. Each one is added only with
   its counted users.
2. **Two run methods.** This repository's base wants `Run(int maxInstructions)` (the loop of
   the machine guide). The tests call the old one with six arguments: start address, tick
   limit, stop address, single step. Both step the machine the same way: one instruction, then
   the scheduler gets that instruction's ticks.
3. **Bus and CPU are fixed for the machine's life here**; the old machine made new ones when
   the CPU set-up changed. Question 29.
4. **The second constructor argument** (`"ND-110-1"`, 8 test places) did nothing in the old
   code: it was stored only by a method (`InitializeMachineConfig`) the ND-100 machine never
   calls. It stays as an argument so the tests compile, and is not used.
5. **What this repository's base already has** under the same names: controller list
   (`AddController`, `HasController`, `GetController`, `RemoveController`, `GetControllerIds`),
   `StorageManager` with `Mount`, `MountFromData`, `IsMounted`, `ReadBlock`. Not here: the
   last attach error text, the hardware device list, the old terminal text window, the old
   key handling, the old debugger link (question 3 and on).
6. **Terminal lines.** The old connection manager (plan 7.4, copied unchanged) was an object
   the old base owned. Here the ND-100 machine owns it. Showing the ND console in this
   repository's desktop program needs this repository's console interface on the machine;
   that is not started.

## 8. Order of work, with what must be true after each step

| # | Step | Must be true |
|---|---|---|
| 3 | Name rules by the compiler tool (`rename-member`); then the hand edits of 7.1, file by file, in the order of 7.3. The services with no twin are written new (decision 8). | builds with no warning switched off (question 3); checker clean; the report of removed lines read |
| 4 | Tests, in the order of 7.3, each set to the old numbers. Every difference fixed at its cause or written into BUGS.md by name. | same pass counts as step 0 |
| 5 | The microcode CPU test projects into the build. | BUGS.md row removed; both CPUs run tests here |
| 5a | Microcode and swapper files into `retrocore-media` with a README; the installer program extended to put them in the ND-5000 and ND-500 machine folders. | the installer puts each file where the tests and machines read it; checked on a clean folder |
| 6 | The machine in both host programs: SINTRAN III to the `@` prompt from a ready-made hard disk file, OPCOM on the console. | a test locks the boot in; `PORT-STATUS.md` says so |
| 6a | The `.ini` files of the 17 set-up folders are read and their commands listed (section 8.1); eight commands are built. Left: the commands named at the end of 8.1. | every command in the old `.ini` files has its twin, by the list in 8.1 |
| 7 | Package cuts (7.2), one at a time. | after each: build, tests at the old numbers, checker clean |
| 8 | The new set-up folders (decision 7): boot disks, `retrocore-cli.exe`, an `.ini` loaded automatically. Run every one. | each set-up reaches the same point its old twin reaches |

### 8.1 Step 6a, first half: what the old set-up files use (read 2026-12-27)

Read in full: the `.ini` files of the 17 set-up folders in Ronny's test folder (26 files). Two
of the 17 have no old-program script: one holds only disc files, one holds the C emulator
nd100x's own settings file. "Used in" counts folders out of the 17, counted with a search over
the files. The terminal emulator's own files (`TDV.ini`: `graphics`, `terminal`, `SET HOST`, `SET PORT`, `RUN`)
start the old terminal program, not an ND machine; they are not in the table.

"What it does" is taken from the command's name and from the comments in the `.ini` files; the
old program's own code for these commands is not read yet. "Nearest here" is the command of this repository's command set with the nearest name and
description (read from the `[Command]` lines and the script reader). **It is not checked that
any of them does the same thing** - that check is the second half of step 6a. "none" means no
command or script word of that kind was found.

Where a row says an old word "runs as it stands": that is no longer so for the commands named in `ND100-COMMAND-STRUCTURE.md`; only the new name runs (decision 60).

| Old line | What it does in the old program | Used in | Nearest here |
|---|---|---|---|
| `ND` / `ND <name>` (`ND-100`, `ND-100-L`, `ND-100-HDLC`, `ND-100-SCSI`, `ND-100-J`, `nd-100-eth`, `ND-500-TEST`) | picks the ND-100 machine, bare or as a named ready-made set-up | 15 | `machine.start <id>` with `--setup="NAME"`. Read 2026-12-29: the old command does not use the name (the machine base takes it and drops it; the set-up files add their own cards) and takes `--charset=`. Waits for the ND-100 in the host programs (decision 34) |
| `ND500` + `pseg <file> <file>` | the stand-alone ND-500 with a program and data segment file | 1 (SCSI) | `machine.create nd500` and `nd500.segments.load` |
| `cpu config --cpu=.. --mms=.. --fpp=.. --memory=..` | CPU type (ND100CX, ND120CX), paging type, floating point type, memory size | 10 | **built 2026-12-28:** `cpu config` runs as it stands (own name `nd100.config.set`) |
| `Config sintran K`, `Config sysno 100`, `Config` (commented out: `Config system_type`, `Config legal_users`) | the CPU's identity values that SINTRAN reads | 5 (the HDLC folders) | **built 2026-12-28:** `config` runs as it stands (own name `nd100.config.set` / `nd100.config.show`); a name the machine does not know is an error (question 48) |
| `device add FX|SMD|HD|SCSI|TERM|HDLC|ETH|ND500|ND5000 <n>` with `--port=`, `--listen=`, `--connect=`, `--serial=COMx`, `--net=tcp:..|udp|listen:..|pcap:..|select:..` | puts a card in the machine: floppy, the two disc kinds, SCSI, terminal lines (on a TCP port), HDLC lines (TCP listen, TCP dial, serial port), Ethernet (TCP, UDP, a real network card), the ND-500 and ND-5000 interface | 10 | **built 2026-12-28:** `device add` runs as it stands (own name `nd100.device-add`), all options but `--net=select`, which is refused (question 48). Not checked yet: `ND500` and `ND5000` as card types |
| `Nd500 attach`, `Nd5000 attach`, with `--microword <file>` and `--accp` | joins the ND-500 or ND-5000 CPU to the ND-100, as the instruction-by-instruction CPU, the microcode CPU, or the microcode CPU with the real control processor | 2 (ND-500, ND-5000) | `nd500.status` exists; no attach found |
| `tcp start <port>`, `tcp console <port>` | starts a TCP server for terminal lines; puts the console on a port | 10 | **built 2026-12-28:** `tcp start` and `tcp console` run as they stand (own names `connection.serve`, `console.serve`) |
| `console log <file>`, `console autologin SYSTEM` | console text to a file; logs in when SINTRAN asks | 2 (HDLC1, ND-500) | **built 2026-12-28:** `console log`, `console autologin`, and the three other old console words `console send`, `console wait`, `console tail`, run as they stand (own names `nd100.console-log` and so on). `console wait` is refused on the machine's own thread. The login is tested against a console that answers as SINTRAN does, not against a booted SINTRAN |
| `attach BD0|HD0|WD0|FD0|SI0|SMD0 <file>` | puts a disc or floppy file in a drive | 15 | **built 2026-12-28:** `attach` runs as it stands (own name `nd100.attach`). Tested with the floppy; the other drive names go through the same method of the machine and are not tested one by one |
| `boot BD0|HD0|WD0|FD0|SMD0|SI0` | boots from that drive | 15 | `device.boot <drive>` (decisions 59 and 60) |
| `BPUN <file>` | loads a program in ND boot format from a file and sets the program counter to its start | 3 (SINTRAN-K, SINTRAN-M, SCSI) | **built 2026-12-28:** `bpun` runs as it stands (own name `nd100.bpun`): the binary part into memory, the program counter to the start address of the text part, a wrong checksum told. Read 2026-12-28 (`LoadBPUN` in the old `DebugCommands.ND.cs`): the old command takes a file name only; there is no form that reads from a floppy file, and it does not start the program |
| `CHARSET [off\|no\|se\|de]` | shows or selects the national letters of the ND-100's local console (Norwegian, Swedish, German, or none), with the table of the signs that become letters | 0 (typed by hand; found 2026-12-28, it was not in this list) | **built 2026-12-28:** `charset` runs as it stands (own name `nd100.console.charset`), same lines as the old command |
| `RUN` | starts the machine | 1 (SCSI) | `run` (one of the names of `cpu.continue`; `machine.run` is the host's own). Compared 2026-12-28: all 86 lines in the set-up files are the bare word, which works. The old `Run <address>` (start at an address) dropped its address here; built: the program counter is moved there first, then the CPU goes on |
| `DAPSTART <port>` | starts the debugger server on a port | 9 | `dap.start`. Compared 2026-12-28: the one-word name was unknown here and the port as a plain word was dropped (the usual port 4711 opened instead). Built: `dapstart` is the same command and takes the port as a plain word; `dapstop` and `dapstat` answer too |
| `SetLogID <n>` | a number in the log (what it is used for was not read) | 9 | **built 2026-12-28:** `SetLogID` runs as it stands (own name `log.id`): the text, in capitals, stands in front of every log line as `[ID:n]` |
| `show config` | prints the machine's cards and settings | 10 | **built 2026-12-28:** `show config` runs as it stands (own name `nd100.config.show --all`): CPU settings, TCP servers, cards, controllers. The list of files in the drives is not in it yet |
| `DEBUGTRACE <a> <b>` | sets what the log shows (the two numbers were not read) | 3 (SINTRAN-K, SINTRAN-M, SCSI) | **built 2026-12-28:** `DEBUGTRACE` runs as it stands (own name `nd100.debug-trace`). First number: log level 0 to 9. Second: where the log goes, by the old numbers (0 nowhere, 1 console, 2 trace, 3 event, 4 file, 5 NATS), translated to this logger's own; left out, trace. A number outside its list is an error (the old program took any number) |
| `trace on <name>` | CPU trace on | 1 (SCSI) | `trace.on`. Read 2026-12-28: the word after `on` is the size of the trace ring (`d100` = 100 instructions), not a name. It was dropped here (ring of 1024). Built: the size as a plain word; also `trace <n>` for the last n lines. All three lines in the set-up files stand after an `EOF`, so they never ran |
| `bp <address>` | break point | 1 (SCSI) | `break.set` (also `b`, `bp`). Compared 2026-12-28: the address is read by the same number reader as before. The old `BP <address> CLEAR` SET a break point here (the word was dropped); built: it takes the break point away. A second word that is not CLEAR was a description; the debugger server keeps none, and the command says so |
| `loadsym <file>` | loads a SINTRAN symbol list | 1 (SCSI) | **built 2026-12-28:** `loadsym` runs as it stands (own name `symbol.load`): lines `NAME=address` into the CPU's symbol list, which the shared debugger reads. Lines whose address cannot be read, or is 0, are counted and told (the old command counted them as added) |
| `NDConnect`, `SYNC` | joins the machine to a real ND-110 for side-by-side running (taken from the names; not read in the old program) | 1 (SCSI) | none found (question 8) |
| `load <file> <address>`, `m`, `.`, `d` | old debugger commands: load bytes, show memory, set address, disassemble | 1 (SCSI, the 68000 parts) | `mem.dump`, `cpu.disasm`, `machine.load` |
| `GOTO`, `GOSUB`, `RETURN`, `<LABEL>:`, `EOF`, `#` comment | script flow | 4 use `GOTO` or `GOSUB` (ND-5000, SCSI, SINTRAN-K, SINTRAN-M) | the script reader has all of these. Compared 2026-12-28 by reading both: same words (`VAR`, `UNSET`, `SHOWMENU`, `MENUVAR`, `IF`, `@text` too), a failing command line is told and the script goes on in both. Two faults found in the `IF` line here and fixed with tests: `IF a = b SKIP` without `THEN` (the form of the old files; `IF %TRACE% = NONE SKIP` is in one) did nothing, and `<>` (not equal) was read as "less than" |
| `MENUSTART title;default;seconds`, `MENUCHOICE key;label;text`, `MENUEND` | a start menu with a default and a time-out | 2 (ND-5000, SCSI) | the script reader has the three words and `MENUVAR`. Read 2026-12-28: both cut the line at `;` the same way (title; default; seconds, with an optional name first). Not run against a real menu file |
| `% text` | prints the text | 3 (SINTRAN-L, SINTRAN-M, SCSI) | read 2026-12-28: `%` is no command of the old program; in the ND set-up files such a line gave `UNKNOWN COMMAND [%]` and the script went on (the word belongs to the terminal program's own files). Here too the line is an unknown command and the script goes on. Nothing to build |
| `sun2`, `mac plus`, `68k`, `68000`, `ETH_II`, `ND3201`, `RISCV`, `graphics`, `terminal`, `tdv` | other machines and the old window mode, in the big collection file of the SCSI folder | 1 (SCSI) | not ND-100 work |

**Second half, first part (2026-12-28).** The handlers of the old program were read for
`cpu config`, `Config`, `device add`, `tcp start`, `tcp console`, `attach`, `boot`, `show config`,
`DapStart`, `SetLogID` and `DebugTrace`. The first eight are built as the ND-100 machine's own
command set (`ND100CommandModule` in the machine's project, found by the hosts in the machine's
assembly the way the S/370 machine's commands are): each calls the same method of the machine as
the old command and also answers to the old words, so a line of an old set-up file runs as it
stands; `bpun`, the five `console` words, `DEBUGTRACE`, `SetLogID` and `loadsym` came the same day (16 more tests, 22 more faults of which 21 caught; the one not caught cannot be typed). Before those: 49 tests (27 on the commands, 11 on the console recorder and the console login, the rest as before), each shown to fail: 79 deliberate faults, 78 caught; the one not caught changes nothing that can be seen (it takes the console listener off and puts it straight back). The BPUN test reads the clock test program `RTCLOCK-TEST.BPUN` from the test data folder (`TestData/NdBpun`; in the media repository under `NorskData/software/nd-bpun-programs` with a line in `install-map.json`; copied to the test data folder by hand as that line says, the installer program was not run). The ND-100 is not in the
host programs yet (decision 34), so the commands are tested through the command dispatcher, not
in a running host. Still to build: `Nd500 attach` /
`Nd5000 attach` and `ND500` + `pseg` (with the ND-500 part), `ND` / `ND <name>` (with the host
programs). The words with a twin here (`DAPSTART`, `RUN`, `bp`, `trace on`, the script words, the
menu words) are compared, see their rows. Found on the way and built the same day: the old
`DapMonitor` as `dap.monitor [on|off]` (each request, answer and event of the debugger server as it
happens, and the first register group when the CPU stops; old name `dapmonitor`), and the old
`trace file <name> [append]` / `trace file off` as `trace.file` over a new debugger request
`setCpuTraceFile` (a request of its own, because the trace request clears the address filter
whenever the filter is left out). Question 49 asks what a command should do with words it does
not take.

Paths in the old files are a mix of names beside the `.ini` and full paths on Ronny's PC; the new
set-up folders of step 8 hold everything beside the `.ini`.

The microcode tests that import nothing old (100 of 103 and 134 of 158 files) could come over
before the rest, if they build without the 27 files that do. Not tried.

---

### 8.2 The whole old command table against the commands here (read 2026-12-28)

Section 8.1 only compared the words the old set-up files use. Decision 35 asks for everything the old ND-100 debugger could do, so the whole table of the old program was read: 236 command names (`AddCommand` lines in the old `Emulated.Debugger/DebugCommands*.cs`). 52 start or serve machines that are not Norsk Data and are outside this job. Of the other 184, 23 have a command here that does the same job; those are not listed.

**How far this is checked.** The table was read by a helper, each row from the old handler and from the command here. Checked again by hand so far: the seven ND-100 names marked "checked" below (no command of that name or job in the Norsk Data, command, host and debugger packages). Every other row is the helper's reading and is checked against the code before it is built or struck.

**ND-100 commands with no command here - to build (decision 35):**

| Old command | What it does | Old place |
|---|---|---|
| `ETH_II` | Starts the ND Ethernet II card (68000) as a machine of its own. Read 2026-12-28: the old command only makes the old machine class `NDEthernetMachine`; no such machine class is in this repository. A machine here is started by its name in the host programs, so this is "bring that machine over and give it a name", not a command to write. With the host programs (decision 34) | `DebugCommands.cs:1324`, `Initialize68000_ND_ETHII` |
| `ND3201` | Starts the ND 3201 SCSI controller card (Z80) as a machine of its own. Read 2026-12-28: as `ETH_II` - the old machine class `ND3201Machine` is not in this repository. With the host programs (decision 34) | `DebugCommands.cs:1340`, `InitializeZ80_ND3201` |

Built and out of this list: `CHARSET`, `device types`, `device remove`, `rtc status`, `rtc reset`, `PROG`, `DIR`, `DUMP` (own names `nd100.console.charset`, `nd100.device-types`, `nd100.device-remove`, `nd100.rtc.status`, `nd100.rtc.reset`, `nd100.prog`, `nd100.dir`, `nd100.file.lookat`; the old words run as they stand, with the old lines).

**An old test folder the move did not know (found 2026-12-28):** `Emulated.Tests/Debugger` in the old repository, five files, 789 lines, not copied and in no list of this plan until now. They test old debugger commands through the old command reader, so they come over together with the command they test, refitted to the commands here (what they check stays):

| Old test file | Lines | Tests | Comes over with |
|---|---|---|---|
| `RtcStatusCommandTests.cs` | 361 | in the build since 2026-12-28 (hand edits 075, 076): all 9 pass (one test is new with the move) | done |
| `ConsoleLogCommandTests.cs` | 170 | in the build since 2026-12-28 (hand edit 078): 3 of 4 pass against `console log`, which was built already. The fourth tests the start flag `--console-log`, built 2026-12-29 in the shared host programs (hand edit 102) | done |
| `DebugTraceFileCloseTests.cs` | 88 | in the build since 2026-12-28, as copied, 2 of 2 pass. It tests the shared logger, not a command: when the log is moved away from its file, the file is closed. The logger here did not do that; it does now (three calls that switch the file destination off), with four tests of its own in `RetroCore.Common/tests/LoggerFileTests.cs` | done |
| `CommandTableBuildsTests.cs` | 78 | read: two tests of the old command table - it builds without two commands of one name, and the ND-500 machine command and the ND-500 attach command are two commands. The second names ND-500 commands | with the ND-500 part |
| `Nd5000AttachMicrowordCommandTests.cs` | 92 | not read yet | `Nd5000` attach, with the ND-500 part |

**The remote ND-110 check - stays out (decision 25):** `NDConnect`, `RR`, `WRM`, `S!`, `S#`, `SYNC`.

**Commands for any machine with no command here (14 left of 49, six of them moved here from the table below: all are looked at after the move, decision 57), the helper's reading.** Built since and out of the list: `connection list`, `connection drop`, `connection trace` and their short names `conn ...` (2026-12-28, own names `connection.list`, `connection.drop`, `connection.trace`; with them `connection servers` / `conn servers` as a command of its own, `nd100.connection-servers`, with the old lines). They are commands of the ND-100: the terminal lines they show are kept by the ND-100's own connection keeper. 11 tests in `tests/Rebuilt/ND100ConnectionCommandTests.cs`, 17 faults put in on purpose all caught. The live trace lines go to the debugger output of the log, as in the old program. Also built: `ADDSYM`, `CLEARSYM`, `LISTSYM` (2026-12-28, own names `symbol.add`, `symbol.clear`, `symbol.list`), on the CPU's symbol table of this repository; 12 tests in `tests/Rebuilt/ND100SymbolCommandTests.cs`, 15 faults put in on purpose all caught. Two differences from the old table are question 51 (one name per address; no code/data mark, so the Type column says LABEL). Also built (2026-12-28): `DepositOut` and `LOAD` (own names `nd100.deposit-out`, `nd100.load`), with `Deposit` beside them; 13 tests in `tests/Rebuilt/ND100MemoryCommandTests.cs`, 20 faults put in on purpose all caught. Differences from the old commands: `Deposit` typed with no number is an error (the old one wrote a 0 to the last address); `LOAD` of a file ending in .ASM is an error (the old one said "Loading source code file" and did nothing). Also built (2026-12-28): `M!`, `MP` and `Opcodes` (own names `nd100.mem-physical`, `nd100.mem-program`, `cpu.opcodes`) and the ND-100 word dump `nd100.mem`; 11 tests in `tests/Rebuilt/ND100MemoryDumpCommandTests.cs`, 16 faults put in on purpose all caught. Differences: a number that cannot be read is an error (the old dumps took their usual value instead); the first `M!` with no address starts at the bytes of the word the program counter points at (the old one took the program counter itself as a byte address). Also built (2026-12-28): `controller add` and `controller remove` (`nd100.controller-add`, `nd100.controller-remove`); 9 tests in `tests/Rebuilt/ND100ControllerCommandTests.cs`, 10 faults put in on purpose all caught. As in the old program `controller add` only puts a controller in the list that images are mounted on (types `smd` and `floppy`); it does not put a card on the I/O bus. Difference found: the old machine took the images out itself when a controller was removed, the machine base here does not, so the command does it. The old `ADDSYM` read the address from the third word and the name from the fourth, one further on than its usage line; the new one follows the usage line. Also built (2026-12-28): the code analysis commands `ANALYZE` / `AZ`, `ANALYZEH` / `AH`, `CFG`, `XREF`, `SYMBOLS` / `SYM`, `COVERAGE`, `HOTSPOTS`, `INDIRECT`, `DEADCODE`, `STRINGS`, `BLOCKS` and `AOPTS` (own names `analysis.run`, `analysis.run --execute`, `analysis.cfg`, `-xref`, `-symbols`, `-coverage`, `-hotspots`, `-indirect`, `-deadcode`, `-strings`, `-blocks`, `-options`), in `ND100CommandModule.CodeAnalysis.cs` with the old lines. The analysis itself is the old code: five files copied by the move tool (`CodeAnalyzer.cs`, `ICodeAnalyzer.cs`, `RuntimeAnalysisResult.cs`, `MemoryStreamAnalyzer.cs`, `ControlledExecutionAnalyzer.cs`), three of them fitted by hand edit 079. 16 tests in `tests/Rebuilt/ND100CodeAnalysisCommandTests.cs`, 17 faults put in on purpose all caught. Differences from the old commands: a number that cannot be read is an error; the last result is kept per machine by the command module (the old machine class kept it). What the analysis gives on an ND-100 is thin, as in the old program, for three causes read in the code and written into `src/BUGS.md`. `DELSYM` is out of the list: it was never compiled into the old program. Also built (2026-12-28): the register stop commands `WatchRegister` / `WR`, `RegisterBreakpoint` / `RBP`, `REGBP` and `RemoveRegisterBreakpoint` (own names `nd100.watch-register`, `nd100.register-breakpoint`, `nd100.regbp`, `nd100.remove-register-breakpoint`), in `ND100CommandModule.RegisterWatch.cs` with the old lines, on the register watches the CPU base class of this repository already has: the register is looked at before each instruction and the machine pauses when it has changed or has come to meet the condition (change, value, greater, less, not equal, bits set, bits clear). 50 tests in `tests/Rebuilt/ND100RegisterStopCommandTests.cs` (each condition is run on a small program and the place of the stop checked), 21 faults put in on purpose all caught. Read in the old source: an old register stop was only checked when the debugger's own register view read or set a register, and the result of that check was used by nothing, so it never stopped a running machine. Here it does. Differences, question 53: a stop on a register being READ is refused with an error; WRITE means a change of value; the list has no hit count; the type words of the old remove command are not used (all stops of the register go). Also built (2026-12-28): `LOADS` (own name `nd100.load-srecord`), in `ND100CommandModule.SRecord.cs`; the reader of the file format is the old one, copied by the move tool (`src/Machines/NorskData/RetroCore.Machines.ND100/src/Utilities/FileFormat/SRecordLoader.cs`, a new folder rule in the rule table). 7 tests in `tests/Rebuilt/ND100SRecordCommandTests.cs`, 18 faults put in on purpose all caught. Differences from the old command: no file name, a missing file and a line that is no record are error lines (the old command ended with an exception); a record with a wrong checksum is said on the prompt as well as in the log. Checked for `A`, `ASM` and `ASM!`: only the 6502 CPU of the old program could assemble; the ND-100 CPU had no assembler, so on an ND-100 the three commands could only answer "A failed!!!" and "Assembly FAILED!!". They are not ND-100 functions and are added to question 52.

| Old command | What it does | Old place |
|---|---|---|
| `A` | Assembles one statement and prints the bytes. NOT ABOUT THE ND-100: waits for question 52. Checked in the old code: only the 6502 CPU had an assembler; on an ND-100 the command answered "A failed!!!". | `DebugCommands.cs:205` |
| `ASM` | Assembles a source file and loads the result into memory. NOT ABOUT THE ND-100: waits for question 52. Checked: on an ND-100 it answered "Assembly FAILED!!". | `DebugCommands.cs:212` |
| `ASM!` | Assembles a source file to check it, without loading. NOT ABOUT THE ND-100: waits for question 52. Checked: on an ND-100 it answered "Assembly FAILED!!". | `DebugCommands.cs:218` |
| `GRAPHICS` | Turns graphics ON or OFF for machines started after it. NOT ABOUT THE ND-100: waits for question 52: about the window of the program, before a machine exists. | `DebugCommands.cs:565` |
| `HISTORY` | Shows the typed commands; can clear, delete one, search and save them. NOT ABOUT THE ND-100: waits for question 52: the list of typed commands of the prompt. | `DebugCommands.cs:634` |
| `LABELS` | Lists the labels of the active script. NOT ABOUT THE ND-100: waits for question 52: lists the jump marks of the set-up script that is running. | `DebugCommands.cs:1387` |
| `scsi config` | Shows or sets key=value settings of a SCSI unit. NOT ABOUT THE ND-100: waits for question 52. Checked in the old code: only Sun and Macintosh controllers take these settings, no ND card does, so on an ND-100 the old command always answered "is not a SCSI host adapter". | `DebugCommands.cs:893` |
| `scsi presets` | Lists the named drive models. NOT ABOUT THE ND-100: waits for question 52; the list of drive models is in this repository (`SCSIDevicePresets`), no command shows it. | `DebugCommands.cs:907` |
| `scsi create`, `scsi remove` | Puts a drive with no disk in it on a SCSI unit, and takes a drive away. NOT ABOUT THE ND-100: read in the old code, only Sun and Macintosh controllers take them. Here `machine.mount --type --model` makes the drive together with its image. | `DebugCommands.Devices.cs:2061`, `:2126` |
| `MAP` | The memory map, also I/O ports, banks and one address. NOT ABOUT THE ND-100 alone. `chip.list` shows the chips with their address window. | `DebugCommands.cs:190` |
| `mouse` | Sets the mouse speed. NOT ABOUT THE ND-100: it has no mouse. | `DebugCommands.cs:1084` |
| `EMU` | A numbered pick list of machines at the prompt. NOT ABOUT THE ND-100. `machine.list` shows the names that `machine.start` takes. | `DebugCommands.cs` |
| `Config`, `cpu config`, `cpu info`, `show config` for the Sun machines | Show and change the memory size, model, ROM and screen of the machine that runs. For the ND-100 they are built (`nd100.config.set`, `nd100.config.show`). Read in the old code: besides the ND-100 only Sun-2, Sun-3 and Sun-4 had such settings. NOT ABOUT THE ND-100. Here these are start options and setups (`machine.setup.*`); no command changes them on a running Sun. | `DebugCommands.Devices.cs:1435`, `DebugCommands.Machines.cs:160` |

**Commands with a command here that does part of the job (1 left of 70), the helper's reading.** Built since and out of the list (2026-12-28): `device list` and `tcp status` as commands of their own with the old lines (`nd100.device-list`, `nd100.tcp-status`, in `ND100CommandModule.Devices.cs`); 4 tests in `tests/Rebuilt/ND100DeviceListCommandTests.cs`, 7 faults put in on purpose all caught. `show config` now prints the old output whole (ruler lines, the lines count of each TCP server, the mounted files with size and write state, the count of mounted files per controller); 6 tests more in the same file, 10 faults all caught.

Checked and struck (2026-12-29): `TDV`, `TDV2215` (the old commands took no start options), `tcp start` (read in the old code: only the ND-100 ever put anything on that Telnet server, and `connection.serve` is built for it), `Config`, `cpu config`, `cpu info`, `show config` (built for the ND-100; what they did for Sun machines is a row in the list above), `Launch` (it hands a program file to the machine's loader and stops at its first instruction; that is the job of the shared program loaders, decisions 48 and 50).

Checked against the old handler and the command here, and struck (2026-12-28): `ND`, `ND100`, `.`, `?`, `@`, `Boot`, `BPS`, `Breakpoints`, `CLEAR`, `console`, `controller show`, `D`, `DapList`, `DebugLog`, `GOSUB`, `GOTO`, `H`, `HELP`, `MENU`, `mount`, `mount show`, `PC`, `Regs`, `RemoveBreakpoint`, `Run`, `Run400`, `scsi preset`, `SHOWMENU`, `Trace`, `VAR`, `Watchpoints`, `WPS`. They do the same job under another word. Built for it: `cpu.regs` shows what each register is, `cpu.disasm --file` writes to a file, `machine.controllers <name>` shows one controller. Two things of the old commands did nothing: the set-up word after `ND100` (the machine never read it) and, without a graphics window, the program name after `Run`.

| Old command | Command here | What is missing or different |
|---|---|---|
| `net` | `net.status` | Split into net.devices, net.pcap, net.nat, net.link, net.off, net.status, net.forward. The new net commands work on the machine's shared Ethernet manager; the ND-100 Ethernet II card keeps its own link and is tied to the host with --net on nd100.device-add when the card is made. Checked 2026-12-29: `net.*` does not reach that card (question 67). No twin for net dump (last frames). |

Order: the ND-100 list first; then the two lists for any machine, row by row (check, then build or write down why not); the ND-500 list with the ND-500 part.

## 9. Decisions (all answered by Ronny, 2026-12-27)

1. Fit method: by hand at the joins, under the guard (7.1).
2. Packages: one first, split later (7.2).
3. Order: ND-100 first (7.3).
3a. Names of the microcode CPUs: `RetroCore.CPU.Microcode.ND5000UC` / `CpuND5000UC` and
   `RetroCore.CPU.Microcode.ND500UC` / `CpuND500UC`; the macrocode CPU keeps the bare name; the
   rename is its own step before the copy (7.5).
4. **The ten byte tables are not copied.** They stay in the old repository. The folder `ROMChips`
   does not come over; the line that loads `BPUN_FILSYS_INV` in the web build is on the hand-edit
   list, and what it becomes is shown to Ronny before it is changed (guard point 3).
5. **Programs and disks come from files, when needed.** Test programs in boot format are in
   Ronny's ND archive folder `nd/bpun` (49 entries), floppies in `nd/s` (69 entries), both outside
   any repository. What a test or a set-up needs is copied from there into the private
   `retrocore-media` repository, so it can be installed automatically. SINTRAN is booted from the
   ready-made hard disk files (SMD, Winchester and SCSI); those are tested against later.
6. **The microcode and swapper files go into `retrocore-media` first**, in the right folder with a
   README. Then the installer program (`tools/RomInstaller`) is extended so it copies them to the
   right folders for the ND-5000 and ND-500 machines. The tests read them from there.
7. **How ND machines will be run, and the last check.** ND-100 machines will mostly run in
   `retrocore-cli` with set-up scripts, one per kind of machine. The model is Ronny's test folder
   `RC/RonnyTest` (outside any repository): 17 set-up folders (SINTRAN K, L and M, HDLC, TCP, SCSI,
   ND-500, ND-5000 ...) and their `.ini` files. This repository's scripting must support the same
   logical commands. At the end a new set of folders is made, each with its boot disks,
   `retrocore-cli.exe` and an `.ini` file that is loaded automatically, and every one is run to
   validate the whole move.

8. **Old helper parts with no twin here are written new**, in new files, on this repository's
   base classes: the machine base join, the memory map, the chip base with direct memory access,
   the clock loop, the symbol table with kinds. Measured before the choice: brought along as whole
   files they pull in 1 182 other old files (400 855 lines).
9. **Memory, level and I/O break points go this repository's way.** The ND-100 paging code
   reports each access to the debugger; an ND-100 watch point part is written new, which also
   knows interrupt levels and I/O addresses. At each of the 13 places the old check goes out and
   the report comes in; the lines are shown to Ronny before the edit (guard point 3).
10. **The ND-500 files are fitted far enough to compile together with the ND-100 ones.** Measured:
   the ND-100 CPU needs every other file of the package. The ND-500 tests still come in the
   order of 7.3.
11. **Four small choices in the ND-100 CPU class:** the bus mask is 25 bits and the CPU's own
   address mask 16 bits; the two values only the old debugger read (data width, GDB architecture)
   stay as values on the ND-100 CPU; the places that set or clear a bit of the stop state call
   `EnterStopMode` with the old value plus or minus the bit and an empty reason; trace lines are
   built by the tracer here and may look different from the old ones.

12. **The ND-100 is ported properly onto this repository's way of building a machine** (Ronny,
   2026-12-27: "dont use clockout", "use the scheduler", "make sure to actually understand the
   new architecture on base classes"; then chosen in the selection box). Read before the choice:
   `docs/PACKAGE-STANDARD.md`, `Core/RetroCore.CPU.Base/src/CpuBase.cs` in full, and Ronny's
   machine and paging guides. The copied code is built the old way in four places, and those
   four framework-facing parts are rebuilt; the instruction code, the paging rules, each card's
   register logic and every comment stay:
   - **CPU run method.** Old: one clock tick per call, then a clock event that drives the cards.
     Here: `ExecuteOne()` on the CPU class, not virtual, one instruction per call, returns the
     cycles, checks break points itself. No clock event.
   - **Paging.** Old: inside the CPU class, with memory as an own bus class
     (`ND100Memory : MachineMemory, ISystemBus`). Here: a sealed part that implements
     `IAddressTranslator`, plugged into the CPU; the bus is the standard one from the builder;
     the debugger reads through the cold translate call.
   - **Cards.** Old: 19 `Clock(...)` methods called by the machine, interrupt bits handed back
     in a shared bag. Here: only the device scheduler calls a card, at a rate with a source
     written beside it, and a card raises its interrupt itself.
   - **Machine.** Old: put together line by line on the old machine base. Here: one fluent
     chain (memory map, clocks, interrupts), `ConnectBoard()`, the run loop of the machine guide.
   The guard "never delete more than a few lines" is lifted for these four parts only. Each
   rebuilt part is listed in the questions file with what went out and what came in. Hand edits
   002 (I/O port object on the CPU), 006 (stop-state hook on the registers) and 010 (per-tick
   method) are redone this way. Decision 8 is narrowed by this: "written new" means on these
   rules, not old helper classes carried into the ND package.

13. **The ND-100's debugger views go into the shared debugger** (Ronny, 2026-12-27, in his own
    words: "there is maybe a lot of improvements in the debugger that needs to be added to the
    shared debugger, and yes ... add all that the nd100 debugger has"). Everything the old
    ND-100 debugger file showed or did (interrupt levels, terminals, HDLC lines, memory in the
    ND-100's address spaces, break points on memory and on interrupt level) is added to this
    repository's debugger in a way any machine can use, with tests. Questions 10 and 20.
14. **The machine base class may swap bus and CPU** (question 29, choice 2). The ND-100 machine
    makes everything fresh when its CPU type or memory size is changed, as the old one did.
15. **The Ethernet card's stand-alone test machine is left out of the move** (question 35):
    the two files stay in the old repository only.
16. **The ND-100 call stack helper: the debugger uses it for stepping** (Ronny's words, question
    23). So what it knows (JPL is a call, a jump to the address in the L register is a return)
    must reach this repository's debugger; how is read in the code first, nothing is dropped.
17. **The four missing SCSI things are added to the shared SCSI package** (question 25, choice
    1), each with its old comments and a test.
18. **The web build's four lines that load a program from a byte table are taken out**
    (question 12, choice 2).
19. **The shared 68000 gets a call that asks for the interrupt vector at the moment it takes the
    interrupt** (question 30, choice 1). What hand edit 040 built in the card for this (level
    and vector handed over in advance) is replaced by it.
20. **The stand-alone ND-500 machine class and its shell are fitted now, to compile** on this
    repository's machine base; their tests are not fitted yet.

21. **The copied tests are refitted to this repository's APIs** (Ronny, 2026-12-27, question 19,
    in his own words: "tests are of courser refactred to fit the new apis. dont be stupid!! be
    an architect!! anlayse , fixe"). This replaces the night rule "never edit a test to make it
    pass" for set-up and API use: where a test builds or reaches something through an old API,
    the test is changed to the API that is here. What a test checks is not changed; a check that
    fails after that is a fault to find, or a row in `src/BUGS.md`.

22. **Small test data is copied, images come from the media repository** (question 38, choice
    1): the move tool copies the console line table, the captured network frames and the 29
    vector files into the test folders; the floppy image and the ND-5000 microcode file come
    from `retrocore-media`. The measuring file (BenchmarkDotNet) stays out of the build.

23. **The Octobus card's 256 MB object** (question 39; Ronny: "analyse, do the right thing").
    Read in the old repository's history: the object came with the card's first version
    (commit `1dd5ce7c7`, 2026-01-30), taken over from the ND-500 interface card, which hands
    its own to a simulated ND-500. On the Octobus card nothing reads it, in the old repository
    or here; the card's real shared memory is its 8 MB MPM-5. Done (hand edit 060): the object
    and its property stay and it is made on first use. Nothing was removed.

24. **Three test files** (question 40, as proposed): the device manager test file gets a tool
    rule for the list of card names; the autostart test file stays out of the build (it needs
    a package from RetroIO's local feed) and is named in `src/BUGS.md`; the console window
    test file waits for the answer about the operator console (question 33).

---
25. **The remote ND-110 check stays out** (question 8, Ronny 2026-12-27): its five test files
    stay copied and out of the build, named in `src/BUGS.md`. The ND-110 is checked by the
    instruction program on the TPE floppy.
26. **The operator console sends letters as UTF-8, as built** (question 33): the machine takes
    off the parity bit and turns the national codes into letters before the console port. The
    console parity test file is in the build (hand edit 068).
27. **The shared debugger's way of reading a typed address stays** (question 41): a number
    without `0x` is decimal, space names are taken as written. The old checks that agree are in
    the shared debugger's test project (`Debugger/RetroCore.Debugger.Dap.Server/tests/Handlers/MemoryReferenceTextTests.cs`,
    21 tests); the old test file stays out of the build and is named in `src/BUGS.md`.
28. **Media files first**: the ND-5000 microcode image and the TPE test floppy are in the media
    repository (`NorskData/test-data/nd5000-microcode`, `NorskData/software/nd-test-floppies`,
    two lines in its `install-map.json`); the tests take them from the test data folder
    (`TestData/Nd5000Microcode`, `TestData/NdFloppies`) through the shared test data helper,
    by four rules in the move tool.
29. **Warnings are their own job, after the ND-500 part** (question 3): "a warning is an error"
    and the automatic imports stay off for the ND package until the ND-500 and microcode tests
    are at their old numbers.
30. **The five known faults of the old line code get one row each in `src/BUGS.md` and are
    fixed later** (question 9), each with a test. The five rows are in `src/BUGS.md`.
31. **No test data in the code repository** (question 7 and Ronny's words, 2026-12-27: "in the
    data folders like we do for test code for 68000 and x86 and make the unit test point to
    this folder"). This replaces the first half of decision 22: the 31 small files the move
    tool copied beside the tests (console line table, captured network frames, 29 ND-110
    vector files) go to the media repository and the test data folder, and the tests read
    them there. Done: `TestData/Nd100` and `TestData/Nd110Vectors`; the first test project
    gives 745 / 0 / 10 after it.
32. **The ND documents of the old repository: not now** (Ronny: "in the end we have to look at
    it and validate" - here, stay, to NDInsight or something else).
33. **Where the non-ND code lies stays as it is for now** (question 5), and the ND package
    stays on the inner-parts lists of the SCSI and terminal packages (question 13). Ronny:
    "we need to re-architect all of the nd specialities to common reusable structure when we
    have validated that unit tests pass and we safely can start refactoring". That rework is
    a later job of its own; nothing of it is done during the move.
34. **The three ND projects go into the solution file when the branch is brought into main**
    (question 15).
35. **ALL functionality of the old ND-100 debugger is implemented** (question 20; Ronny:
    "implement ALL functionality that is in the old nd-100 debugger"; with decision 13). That
    includes a stop on a virtual address with the whole word shown, and a stop on a change of
    interrupt level. The list of what is missing is section 7.11a. NOT DONE YET: building
    the rows of that list, with tests.
36. **The operator monitor's I/O stays on the old port object for now** (question 21).
37. **The test-and-set lock and the store-and-give-back call stay in the shared RAM class**
    (question 22).
38. **The clock card keeps both ways of timing** (question 24; Ronny: "both stays"): counting
    emulated time and following the PC's stopwatch, as in the old card.
    Checked 2026-12-27: the card file is copied by the tool with no hand edit, the machine's
    switch between the two ways (`ApplyRtcPacing`) is the old code, and the card's tests for
    both ways are in the card test project that passes.
39. **A card's own memory stays as built** (question 26): the ND-100 memory object keeps its
    list of card windows and the bus asks it before RAM.
40. **The cards' interrupt lines into the CPU stay as built** (question 27).
41. **Unused old-framework code is not taken out during the move** (question 28); each file is
    decided in the later rework (decision 33).
42. **The ND-500 keeps its own trace lines** (question 31).
43. **One LANCE Ethernet chip model with all functionality** (question 34; Ronny: "do the
    right thing: one chip with all functionality - use defaults that work for the sun
    machines"). Done. The shared chip (`Chips/RetroCore.Chips.Amd/src/Am7990Lance.cs`) got
    what only the copied model had: the byte order switch for a big-endian host, the receive
    event, the station address report, four receive counters, the line report when a reset
    drops the interrupt line, the transmit demand bit cleared by the poll also on a stopped
    chip (Am79C90 data sheet, CSR0 bit 03), and an option for the form of a sent frame (with
    the FCS, the default and what the Sun machines get today; without it for the ND card).
    Ten new tests in `Chips/RetroCore.Chips.Amd/tests/Am7990LanceHostWiringTests.cs`; eight
    fail with the functions switched off, the other two hold the defaults. What the shared
    chip already did better stays for the ND card too: an init block at address 0 is read
    (the copied model refused it), a looped-back frame's byte count is not 4 too high, the
    FCS bytes are stored in the receive buffer, and the transmit ring is polled every
    16 000 clock calls without a demand. The card clocks the chip once per card clock call
    as before; its real 10 MHz clock comes with the card's own clock job (decision 44).
    The copied model (`Buses/RetroCore.Buses.NDBus/src/Chips/Am7990`, 2 files) is gone.
    Found on the way, in `src/BUGS.md`: the Sun machines hand a sent frame to the network
    with its FCS, against the network contract ("no FCS").
44. **The Ethernet II card's own 68000 gets its real clock as a job after the move**
    (question 37).
45. **The branch `nd100-move` comes into main when Ronny says** (question 4).
46. **The skill text `nd5000-microcode` names the new class and folder** (question 16). Done.

Decision 35 also answers question 36: a condition and a hit count on a break point on memory
are part of what the old ND-100 debugger had, so they are built in the shared debugger.
Not asked, left as they are: the emptied import lines (question 6), CodeQL not used
(question 14), ND-500 program names in the debugger (question 32, with the ND-500 work).

47. **A bare number in the debugger: three ways of writing it, and the output can be switched**
   (question 42, 2026-12-28). Ronny: "0x indicates HEX, no indication is maybe decimal and maybe
   0 in front is octal but only if its "octal machines" like ND and DEC PDP - octal can also be a
   number with B in the end like 1234B and decimal can be forced with D124 - we must support all
   3 radix, and we must be able to switch radix for output". Built 2026-12-28 in the shared
   debugger (`NumberText.cs`, `DapDebugSession.NumberBase.cs`), for every machine: `0x`
   = sixteen-based; a `B` at the end = eight-based; a `D` in front = ten-based; a leading `0` =
   eight-based (on every machine since decision 65); and a setting for how numbers
   are shown. Left: the `radix` command of the prompt does not switch the debugger yet (question 62),
   and the base an ND starts with waits for question 61.
48. **Break points on a source line come with the program loaders** (question 43): the list
   from line to address is read from the debug info in the program file. See decision 50.
49. **What the debugger does when a client joins, leaves, restarts or terminates follows the
   Debug Adapter Protocol standard from Microsoft** (question 44). Claude reads the standard
   text for attach, disconnect (its "terminate the program" and "leave it stopped" wishes),
   restart and terminate, writes what it says beside what the code does, and builds the
   difference for every machine. Built 2026-12-28 (`DapDebugSession.SessionLife.cs`): leaving a
   machine the client started stops it, leaving one it joined lets it run on, unless the client
   says otherwise; "terminate" stops the machine and says so; "restart" stops at the start when the
   client asks for it. The standard says nothing about break points at a
   restart; they stay (decision 78).
50. **Program files: one shared set of loaders for all machines** (question 45). Ronny: "all
   file types must be known and can be reused for DAP debugger attaching and want to load binary
   files with or without debug info. learn from nd100x in wsl ~/repos/nd100x - and add support
   for ND BPUN, PROG and raw binary a.out with debug info. for 500/5000 we must support DOM
   files. And for other machines we should support binary and standard 80's HEX values in a file
   ... motorola hex ? or intel hex ? the loaders can be a part of the debugger but maybe with
   metadata that shows what cpu/machines support this format ... research and make sure this is
   cross machine working". Own job: research first (nd100x's loaders and debug info; the a.out
   kinds of ND-100, Sun-3 and Sun-4; what RISC-V uses; Motorola S-record and Intel HEX), a
   written design with the formats per machine, then the build. The S-record reader copied for
   `LOADS` is the first piece.
51. **A launch that names a program file on a machine that cannot load one is refused, as
   built** (question 46).
53. **Set-up commands** (question 48): the network card menu (`--net=select`) is wanted; built
   2026-12-28. Boot became decision 59. An unknown setting name is an error: the old program put
   it in a general list that nothing on the ND-100 reads, so the line did nothing. **Main rule from Ronny: everything the old ND machine supported
   is supported, except what is "stupid or old or debug shit".**
54. **A word a command does not take is an error; old scripts and tests are brought up to
   today's command layout** (question 49). Ronny: "logically we need all functionality, but if
   old scripts use "old scripy layout" the teste needs to be modernized. so "BP 1000 CLEAR" i
   assume is having a new syntax so that is an error". Claude's reading: the shared command
   reader refuses a word too many, for every machine; Claude runs every test set first and
   lists each line that starts to fail. Built 2026-12-28. Two lines in tests failed because of
   it: `mem.dump <address> 8` (now `--count 8`) and `echo hello there` (`echo` now shows the whole
   line). Of the five old lines, `BP 1000 CLEAR` is an error now (`break.clear --addr 1000`); in the
   other four the word is a real part of the new command.
55. **`dump` writes the SINTRAN name with a colon and no dot** (question 50): `FIVE.BIN` on the
   PC is `FIVE:BIN` in SINTRAN. Ronny: "we dont have : in names on windows, linux or mac file
   sysems - thay are always with . - inside sintran filesystems : is allowed".
56. **The shared symbol table gets a kind per symbol AND several names at one address**
   (question 51). Built 2026-12-28, with `symbol.load --kernel` for the old `LOADKSYM`. Where one
   name is shown, it is the last function added at the address, or with no function the last name
   added; a disassembly line shows them all.
57. **The old commands that are not about the ND-100 are looked at one by one after the move,
   to keep or not** (question 52): `scsi config`, `scsi presets`, `GRAPHICS`, `HISTORY`,
   `LABELS`, `A`, `ASM`, `ASM!`. **`GDB` goes**: "Like GNU debugger, that can go, we use DAP
   for debugging".
58. **Real READ and WRITE stops on a register are wanted** (question 53), with the condition
   that the CPU's normal run is not slowed when no debugger is joined or no such stop is set.
   Own job after the move, with a speed measurement before and after. Until then: as built
   (READ refused, WRITE = the value changed).

59. **`device.boot` starts the machine as the real one starts** (question 54, 2026-12-28): it gives the ND-100 the load code of the drive, and the card does the reading. Built 2026-12-28 (`ND100Machine.Boot.cs`). The load in `OpCom.cs` was dead, here and in the old repository (it used a CPU event no card listens to, read the status bits the wrong way round and gave the card no time); it now follows the ND-110 microcode source (`ND-110-RASK.uc` in the ND110Compile repository, labels `MASS`, `MAS1`, `MAS2`): activate the card, read the status while bit 2 (active) is set, start again on bit 4 (error). SMD and Winchester drive 0 go this way; a floppy does not yet (`src/BUGS.md`); SCSI disks and the other drives cannot, how they boot is question 55.
60. **The old commands are moved into the new command structure** (2026-12-28): "boot bd0 is the old way of typinh ocmmand, the new cli commands are different structured. we need to follow the new structure for the "old commands" . ie they miust be refactored and migrated into tht new style. and "boot <device>" only works after a controller has been set up and a device file has been attached to the device. we can have ,multiple devices and miltile files attached but boot command selects whuch device to boot from. and it onkly works when the machine is not started. boot will load and start the machine like the old nd100 did". So boot: refuses when the machine is started, when the controller is not there and when no file is attached; picks one of several drives; loads and starts. Claude's reading, not Ronny's words: in a set-up file the start comes when the file is finished, as the old program did.
    **It holds for every command** (2026-12-28): "all commands that we have ported (or will port) from the old nd-100 need to be structured like the new cli structure is". So the commands already here are restructured too, and no command still to come from the list of old commands is ported in the old form. His guidance for the drives: "so load coule be "device.boot" or after "device.init" and "device.attach" (this is not exxcaclty like the commands are, this is just for guidance)". The proposal, command by command: `src/docs/ND100-COMMAND-STRUCTURE.md`.
61. **Branch `nd100-move` comes into local main, and the ND-100 into `retrocore-cli`, when boot is settled** (2026-12-28): "After boot is settled (Recommended)". That is after decisions 59 and 60 for boot are built and all ND-100 and bus card tests are run again. No push.
62. **The two on-screen keyboard documents are committed as they are** (question 63, 2026-12-29), so
   that GitHub's newer commits can be merged. Done; the merge itself is commit `90d93337`.
63. **The ND-100's own commands that every machine has now go out** (question 59, 2026-12-29): "yes, and
   keep a mapping document so its easy to translate old ini files to new". The document is
   `OLD-TO-NEW-COMMANDS.md`, section "Moving an old ND-100 set-up file". Built 2026-12-29: sixteen
   commands out, every new line of the table run in the real `retrocore-cli`.
64. **The network connection belongs to the card, on every machine** (question 67, 2026-12-29): "its
   should ALWAYS be the [...] card. even sun machines i assume can have multiple network cards". The
   network commands name the card; with one card no name is needed. Built 2026-12-29: each card has an
   `EthernetConnection`; `--card=` on the `net.*` commands; the start option `net-card` on the PCs, the
   only other machines that can have several cards today (`architecture/host-networking-design.md`).
65. **Numbers with no mark, and a zero in front** (question 60, 2026-12-29; changes decision 47):
   "follow radix, and always be octal when a leading 0 - not only for special mahcines. i change my
   mind from what i said earlier". Built 2026-12-29: `NumberText.TryParseTyped` for the prompt and the
   MMU window, `NumberText.TryParse` for the debugger.

Answers of 2026-12-29, second round:

66. **Boot always starts from device 0 of a card** (question 55): "there is ALWAYS device 0 that boots".
67. **The ND-100 runs at full speed from the start** (question 56): "Full speed".
68. **The ND-100 on the web page comes after the package is split** (question 57).
69. **The four Commodore drive files are copied into the RetroCore data folder** (question 58). Done.
70. **The debugger follows the DAP standard for number bases** (questions 61 and 62): "DAP uses a defined
   radix. it doesnt change as far as i knw. follow DAP standard". It is so already: a request that asks
   for hex gets hex, and `radix` typed at the prompt does not change what a joined debugger gets.
71. **The plain 68000 follows Motorola's manual after a memory fault** (question 64): "do #1 and add
   description and link to manual". The four older tests are changed to match.
72. **The HDLC card stays without single-byte sending** (question 65): "hdlc we simplify -only send dma no
   io single byte. sintran doesnt do single byte [...] so for now it stays pout, if need arise we may put
   it back in".
73. **Each network card has its own network settings in the settings window** (question 69): "do #2, but
   only ask about network for network controllers". Built 2026-12-29 for the machines with a card list
   (PC/XT, PC/AT): on the Ports page each network card in a slot is asked what its network is, the
   adapter only for pcap, the port forwards only for the built-in NAT; a machine without a network card
   is not asked. Saved with the card (`--isa3.net=nat`). Older saved settings go to the cards by themselves.
74. **The ND-100's console works as text and as a TDV 2200** (2026-12-29): "nd-100 must work from
   retrocore-cli also, as console TEXT not graphics. bit also as console graphics aka TDV 2200 both in
   retrocore-cli and full retrocore". Built 2026-12-29: `console.terminal tdv2200` (or `tdv2215`) and the
   machine setting `console-terminal`. The terminal is the TDV 2200 machine itself with its real firmware,
   on a thread of its own, with a cable to the console port; the text screen and the TCP port keep working
   beside it. Checked in the real `retrocore-cli`: the whole SINTRAN start is on the terminal's screen, the
   same text as on the text console. Checked in the desktop window by a test: keys typed in the window go
   through the terminal to the ND-100, and its answer is on the terminal's screen. The window of
   `retrocore-cli` was not tried by hand.
75. **The TCP port of the console and of every terminal can be set** (2026-12-29): "and console and
   terminals must be configurable for what TCP port they are connected to". Built 2026-12-29:
   `console.serve`, `connection.port`, and the machine settings `console-port` and `terminal`. Checked in
   the real `retrocore-cli` with Telnet callers: SINTRAN answered on both terminals, before and after their
   ports were changed while it ran.
76. **An ND-100 with 0 to 4 high-level ND-500 processors on the Octobus works, as an ND-5000** (2026-12-29):
   "nd-100 with 0 to 4 ND-500 jhigh level CPU's in a 5000 machine config with Octobus must work". Built
   2026-12-29: `--cpus`, `--microcode` and `--accp` on `device.add`. Checked in the real `retrocore-cli`
   with a copy of the old ND-5000 set-up and its `.ini` file turned into a new set-up file: SINTRAN starts
   and logs in by itself; `CPU-STAT` runs with 1, 2 and 4 processors, on the ND-500, and on the ND-500
   with its real microcode; with 0 SINTRAN says that there is no CPU. SINTRAN used processor 1 only: a
   program running on processors 2 to 4 has not been seen. Red: the ND-5000 with its real microcode
   (`src/BUGS.md`, the same in the old program).
77. **The timer chip that the Ethernet II card does not have goes out** (question 70, 2026-12-29): "Take it out
   (Recommended)". Hand edit 135. The question said that a program using the second copy of the network chip's
   address reaches the timer. That was wrong: measured before the change, the network chip answers there. What the
   timer did break: the mode bits and the first registers read wrong in the second copy, and three ordinary writes
   started an interrupt of the card's processor.
78. **Break points stay through a debugger's restart** (question 44, 2026-12-29): "Keep them (Recommended)", for
   every machine. A step that was under way ends, and its hidden stop with it.
79. **The microcode processors of the ND-500 and ND-5000 are out of scope, "maybe later"** (2026-12-29): "we are
   focusing here on nd-100 and its nd500/nd5000 macro cpu and the bus interfaces and octobus and the stuff to get
   all this to work together". So the ND-500 and ND-5000 tests with the macro processor are work for now, not later.
80. **The speed of the Ethernet II card's 68000 comes after the clean-up of the ND code** (2026-12-29): "up the cpu
   speed on the controller and then root cause why test 6 breajs. but this is somethgn we do after we brak up the
   clasdes and make the nd emulatoron code perfvcetly aligned with the new architecture". Order: (1) split up the
   classes and fit the ND code to this repository's architecture; (2) the 68000 at its real clock through the
   scheduler (decision 44); (3) find why test 6 fails when the 68000 is faster; (4) the second cause of test 12.
   Not a fault of the move: the old program's printout of 2026-10-10 has the same errors in tests 12 and 22, with
   the same figures (2,092,952 Hz; address 59C8H, expected 2D1DH, found 1076H).


## 10. Not known yet

- **ND-500 tests and the JSON library.** Nine copied ND-500 test files read JSON with the
  Newtonsoft library (`JObject` and its relatives). This repository's package list does not have
  that library, so the rule table takes the `using Newtonsoft.Json.Linq;` line out. The files do
  not compile until they are fitted to the JSON reader this repository uses; that belongs to the
  ND-500 test work.

- The old numbers of the ND-110 instruction check (question 8).
- What the compiler shows once the 643 errors are gone. A file that compiles is not yet a file
  that behaves the same; the tests say that, and they cannot run before the whole package
  compiles (7.1, last paragraph).
- Whether the microcode tests that import nothing old build without the 27 files that do.
- How the 259 test data files (about 150 MB) are laid out in the outside test-data folder
  (question 7).
- How many warnings the copied code gives with this repository's two build settings switched
  back on (question 3).
- What the `.ini` files of the old set-up folders contain. Not read yet (step 6a).
- Which test programs and floppies the tests need from Ronny's archive folders. Known only when
  the tests build.
