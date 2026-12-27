OWNER: this repo's LLM (Ronny answers the questions)
STATUS: open - written during the night run of 2026-12-27

# Norsk Data move: where it stands, and the questions for Ronny

> **Change of method, 2026-12-27 (Ronny, in the selection box): the ND-100 is ported properly
> onto this repository's way of building a machine** - no clock event on the CPU, the device
> scheduler gives the cards their time, paging as a plug-in part, the machine declared with the
> fluent builder. See plan section 9, decision 12. The eleven small hand edits made before this
> are listed in plan 7.8; three of them (I/O port object, stop-state hook, per-tick method) are
> redone.

Paths are from the repository root. "Old:" means a path in the old repository (Azure DevOps
`RetroCore`, branch `master`, commit `9dc734270`). The plan is `src/docs/ND-LEGACY-TO-NUGET-PORT-PLAN.md`.

---

## 1. What is done

| Step | Result | Seen how |
|---|---|---|
| R - rename the two microcode CPU emulators | done - one local commit `f42a387` on `main`, not pushed | the rename tool's check on the commit: 110 paths moved by rule, 98 files changed by rule, 0 paths or files not explained by the rules, 0 old names left. Full build after it: 0 errors, 16 warnings (the same 16 as before). Control processor tests after it: 164 passed, 0 failed, 0 skipped |
| 0 - old test numbers | measured, table below | each test run's last line read |
| 1 - folder map, copy tool, checker | done; the trial run wrote nothing and the checker was clean | checker output read |
| 2 - the copy, one package, final namespaces | 1 474 code files copied by the tool; the checker says every one is byte for byte what the rule table gives | checker: `copied files: 1474; tool-only and byte for byte by rule: 1474; errors: 0` |
| 2 - the compiler's real list | 643 errors in 56 files at first, 581 after the two name rules of step 3; the other 1 418 files compile as copied. Grouped by old base class in the plan, section 7.6 | list made by the compiler itself, method bodies included |
| 2 - hand-edit list | written into the plan (section 7.1) and into the rule table before any hand edit | - |
| 3 - first name rule by the compiler | started - 1 rename done (the CPU base class calls its bus `Bus` where the old one said `SystemBus`: 57 places in 9 files, found by the compiler and written by the tool), commit `cd6ece3` on `nd100-move` | copy check after it: 1474 files, 0 errors. Compiler errors: 637 before, 581 after |

| the copy is committed | branch `nd100-move`, local commits on top of the rename: `81c8ff7` (the copy, 1 475 files), `56278c6` (two one-line additions, question 13), `cd6ece3` (the bus name), then the plan, this file and one row in `src/BUGS.md` | `git log` read. Nothing is pushed. The checkout is still on `main` (question 4) |
| the checker can fail | in a trial, one comment was reworded and one code line taken out of a copied file: the checker stopped with `errors: 1`, named the comment and listed the line. The trial was put back; checker clean again | checker output read |
| the ND-100 CPU's joins, member by member | read in the old and the new base class and written into the plan, section 7.7 | - |
| the old set-up files (step 6a, first half) | the `.ini` files of the 17 set-up folders read; every command listed in the plan, section 8.1, with the nearest command here | counted with a search over the files |

### Test numbers: old repository against this one

Old numbers measured 2026-12-27, Debug build, .NET 10, in the old repository.

| Test set | Old: passed / failed / skipped (total) | Here |
|---|---|---|
| Card tests, own project (old: `Emulated.Tests.ND100`) | 703 / 0 / 4 (707) | not run: the package does not compile yet |
| ND-100 CPU and boot tests (old: `Emulated.Tests/ND100`) | 569 / 0 / 10 (579) | not run: same reason |
| Card tests (old: `Emulated.Tests/NDBusDevices`) | 197 / 0 / 0 (197) | not run: same reason |
| Ethernet card ROM test (old: `Emulated.Tests/Ethernet`) | 42 / 0 / 0 (42) - the whole old folder; only `LancePROMInitTests.cs` of it is Norsk Data code | not run: same reason |
| Telnet line tests (old: `Emulated.Tests/Telnet`) | 25 / 0 / 0 (25) | not run: same reason |
| ND-110 instruction check (old: `Emulated.Tests/ND110`) | NOT MEASURED - see question 8 | - |
| ND-500 instruction tests (old: `Emulated.Tests.ND500`) | 2 576 / 0 / 16 (2 592) | later (not tonight's job) |
| ND-500 microcode CPU tests | 457 / 5 / 0 (462) - five tests fail in the old repository too | later |
| ND-5000 microcode CPU tests | 2 210 / 1 / 4 (2 215) - one test fails in the old repository too | later |
| ND-5000 control processor tests (already here, `RetroCore.Machines.Accp.Tests`) | before the rename: 164 / 0 / 0 (164) | after the rename: 164 / 0 / 0 (164) - the same |

The six tests that fail in the old repository, by name:
`Init_StoDisabled_BuildsFrameAnyway_KnownFunctionalCpuDiscrepancy_Probe`,
`DLoopd_ConstantLimit_KnownFunctionalCpuDiscrepancy_Probe`, `Sweep_GoldenVectors_ReportAndGate`,
`GenuineOverflow_TwoToThe254_PlusItself_LandsOnTheHatchSignature`,
`Smovn_By_SourceBaseAboveDest_EndAlignsTheDestination_FINDING` (ND-500 microcode CPU) and
`Sweep_EveryGoldenVector_MatchesTheFunctionalCpu` (ND-5000 microcode CPU).

## 2. What is red, and why

- **The copied Norsk Data package does not compile: 503 errors** (643 at first; 581 after the two name rules; 503 after fourteen hand edits). Not one of them is
  a mistake in the copy. Every one is a place where the old code uses something of the old
  framework (the old CPU base class, the old machine base class, the old memory-map class ...)
  that this repository does not have, or has in another shape. The plan called these "the joins"
  and expected them; the size is now measured (plan section 7.6).
- **No Norsk Data test has run in this repository.** All the code is one package (plan 7.2), so
  no test can run before all 56 files compile.

## 3. What was not started

- **Most of the hand edits.** Five are made (plan 7.8), all in the ND-100 CPU files; the
  compiler's count went from 581 to 524. Each was made from a written edit file, checked (no
  comment lost) and committed on its own.
- So also: the ND-100 instruction tests, the card tests and the boot tests. None has run here.
- The two test projects for the copied tests (the test files are copied; no project file yet).
- The second half of step 6a (checking that each nearest command here does what the old one
  did) and steps 5 to 8 of the plan.

---

## 4. Questions

Answered by Ronny on 2026-12-27 and moved into the plan (section 9, decisions 8 to 11): the old
helper parts with no twin are written new; the memory, level and I/O break points go this
repository's way; the ND-500 files are fitted far enough to compile together with the ND-100
ones; and the four small choices in the ND-100 CPU class are as Claude proposed. The numbers of
the questions below are kept as they were.

### Question 3 - two build settings are switched off for the ND package

**Where:** `src/Machines/NorskData/RetroCore.Machines.ND100/src/RetroCore.Machines.ND100.csproj`.

**What it is about.** Every package here builds with "a warning is an error" and with a set of
automatic imports. The old code built with neither. Claude switched both OFF for this one
package, in the project file, so that the copied files stay untouched. With them off the build
still prints 635 warnings; how many more there are with them on was not measured. The plan says "builds with no warning switched off" (step 3).

**The choices.**
1. **Leave them off until the tests are at the old numbers, then deal with the warnings as their
   own job** (Recommended). Cost: the plan's step 3 sentence is not met until then.
2. Turn them on now. Cost: edits in copied files for every warning (the number is not measured),
   before anything runs.

### Question 4 - how the commits were made, and why the branch is not checked out

**What it is about.** Another session is working in this same folder on branch `main`, with about
150 changed files of its own, and it runs tests. Switching the folder to the branch `nd100-move`
would have put that session's next commit on the wrong branch. So Claude did not switch. The
commits were written straight onto the branch `nd100-move` from the files in the folder, and the
folder itself stays on `main`. Effect Ronny will see: `git status` on `main` lists the copied
folders as new files, because `main` does not have them. Nothing is pushed.

**The choices.**
1. **Leave it so until the other session is done, then check the branch out** (Recommended).
2. Ronny says when the folder may be switched.

### Question 5 - where Claude put things that the plan did not place

| What | Where it went | Why |
|---|---|---|
| The one ND package | `src/Machines/NorskData/RetroCore.Machines.ND100/src` holds the project file; the code lies in its final folders (`src/CPU/RetroCore.CPU.ND100/src`, `src/CPU/RetroCore.CPU.ND500/src`, `src/Buses/RetroCore.Buses.NDBus/src`, `src/Machines/NorskData/RetroCore.Machines.ND500/src`) | plan 7.2 |
| Old TCP line, Telnet, serial, I/O, card settings, network server | `src/Buses/RetroCore.Buses.NDBus/src/Telnet`, `/Serial`, `/IO`, `/Configuration`, `/Network` | the cards are what use them |
| The three old chips (COM2601, NCR5386, LANCE) | `src/Buses/RetroCore.Buses.NDBus/src/Chips/...` | used only by the cards |
| The Tandberg tape drive and its tape file reader | `src/Buses/RetroCore.Buses.NDBus/src/SCSI` | used only by the ND SCSI card |
| Five small library files (ring buffer, date helper, floating point, parity, parsing) | `src/CPU/RetroCore.CPU.ND100/src/Lib` | this repository's common library has only the logger and the number helpers |
| Small types of the old framework that have no twin here (15 files: the line contracts, the TCP line manager, the console break line, chip description attributes, the I/O port object, code-analysis contracts, bit helpers) | `src/CPU/RetroCore.CPU.ND100/src/OldFramework` | the ND code names them; they are not Norsk Data code |
| ND file loader and file system | `src/Machines/NorskData/RetroCore.Machines.ND100/src/Utilities` | - |
| The ND-500 assembler the tests need | `src/CPU/RetroCore.CPU.ND500.Assembler/src` | - |
| Bit helpers for 16-bit words | namespace `RetroCore` (the top one) | the old code found them without an import because they lay in the namespace above it; this keeps that true without touching the files that use them |

**The choices.** 1. **Keep as placed** (Recommended) - all of it is in the rule table and can be
moved by changing one line each. 2. Ronny names other places.

### Question 6 - import lines that the tool emptied

Five kinds of import line at the top of copied files named things that do not exist here and
that the file does not use: a Commodore chip, the PDP-11 CPU, the IEC bus, an Intel timer chip,
and the NATS message client. The tool leaves the line in place but empty, so line numbers stay
the same. The compiler confirms nothing in those files needed them (no error points at them).

**The choices.** 1. **Keep** (Recommended). 2. Bring those five things along (not Norsk Data code).

### Question 7 - 380 files that were NOT copied

The tool copies code files only. Left in the old repository: 259 test data files (about
150 MB), documents, test vector files, the microcode and swapper files, disk and network capture
files, the 11 files of the byte-table folder (decision 4), and 7 small library files nothing in
the ND code uses. The full list with the reason per file is made by the tool's trial run.

The documents are the open part: some of them hold machine paths and the old brand name, which
this repository's document check refuses.

**The choices.**
1. **Test data to the outside test-data folder, microcode files to `retrocore-media` (decisions
   5 and 6), documents as their own job with the path and name fixes** (Recommended).
2. Leave the documents in the old repository for good.

### Question 8 - the ND-110 instruction check cannot run unattended

The old test set `Emulated.Tests/ND110` compares the emulator with a second program, the "ND110
remote debugger", over a connection. With that program not running, the test run sat idle (5
seconds of CPU time in 8 minutes) and Claude stopped it. No old numbers exist for this set.

**The choices.**
1. **Ronny says how that program is started; Claude then measures the old numbers** (Recommended).
2. Leave the ND-110 set out of the move until later.

### Question 9 - known open faults in the old line code came along unchanged

`src/CPU/RetroCore.CPU.ND100/BUGS.md` lists five faults under "still open in the legacy code - do
not copy these as they are" (a send that starts a new task per byte, a server that never closes
the client connection, a test machine that is not shut down, two tests on the same port number, a
tick budget). Plan 7.4 says the old line code comes along unchanged, and so it did: the five
faults are in the copied files.

**The choices.**
1. **Keep them unchanged now, with one row each in `src/BUGS.md`, and fix them after the tests
   are at the old numbers** (Recommended) - fixing them during the move would change behaviour in
   the middle of it.
2. Fix them first.

### Question 10 - the old debugger link in the ND-100 machine

`ND100Machine.Dap.cs` (438 lines) and about 15 places in `ND100Machine.cs` are written against
the old debugger link, which this repository replaced with a new one. They show the ND-100's
interrupt levels, its terminals and its HDLC lines in the debugger, and read and write memory in
the ND-100's address spaces. 59 of the 737 errors.

**The choices.**
1. **Rewrite those parts against this repository's debugger link, in a new file, and leave the
   old file out of the build with a row in `src/BUGS.md` until then** (Recommended). Cost: until
   it is done the debugger shows an ND-100 without its own extra views.
2. Bring the old debugger link along (old: `Emulated.DAP`, 14 files, 4 846 lines). Cost: two
   debugger links in one repository.

### Question 11 - the Ethernet card runs its firmware on a 68000 CPU

The old code uses the old 68000 emulator class. This repository has a different 68000 emulator
with other member names; the interrupt-acknowledge call in particular has another shape. 21
errors in `NDBusEthernetII.cs`. This is a join that can be edited by hand (the new emulator does
have the same things); it is listed here because it is the one place where a card depends on
another CPU package.

No choice needed - it is on the hand-edit list. Said here so it is not a surprise.

### Question 12 - the one line that loads a program from a byte table

`src/Machines/NorskData/RetroCore.Machines.ND100/src/ND100Machine.cs`, lines 28 and 228-231:

```
using RetroCore.Machines.ND100.ROMChips;
...
            if (Environment == MachineEnvironment.Web)
            {
                LoadBPUN(BPUN_FILSYS_INV.filesys_inv_q04);
            }
```

The byte tables are not copied (decision 4), so these lines do not compile. In the web build the
old machine started with the program "file system investigator" already loaded.

**The choices.**
1. **Load the same program from a file in the machine's program folder when the machine runs in
   the web build; the file comes from `retrocore-media`** (Recommended; decision 5). The `using`
   line is emptied the way the tool empties the others.
2. Take the four lines out. Cost: the web build starts with an empty machine.

### Question 13 - the SCSI package and the terminal package now let the ND package see inside

The old code lay in the same project as the SCSI base class and used its inner members; here
they are in another package (`RetroCore.Buses.SCSI`) that shows them only to named packages.
Claude added the ND package to that list, and to the same list of the terminal package (one type
needed): one line each, nothing removed, in
`src/Buses/RetroCore.Buses.SCSI/src/AssemblyInfo.cs` and
`src/Chips/RetroCore.Chips.Terminal/src/AssemblyInfo.cs`. Measured: 94 errors went away. Both
packages build with 0 warnings and 0 errors after it.

**The choices.**
1. **Keep the two lines** (Recommended).
2. Take them out and make those members public instead.

### Question 14 - CodeQL

CodeQL 2.27.7 is installed. What Claude found: it has the C# reader but no C# question packs on
this PC (they would have to be downloaded); its documentation lists .NET up to 10, not 11; and a
trial on a three-file .NET 11 project ran for more than 10 minutes without finishing and was
stopped. It was not used tonight.

**The choices.**
1. **Do not use it for this move** (Recommended) - the compiler tool written tonight gives the
   lists this job needs.
2. Download the C# packs and try again on a .NET 10 build of the old repository.

### Question 15 - the solution file does not list the new project

`src/RetroCore.slnx` is shared with the other session's work, so Claude did not add the ND
package to it. It is built by naming its project file.

**The choices.** 1. **Add it when the package compiles** (Recommended). 2. Add it now (the whole
solution then fails to build until the package compiles).

### Question 16 - things outside this repository that still use the old microcode CPU names

Not changed, only listed: the Claude skill `nd5000-microcode` (it names `CpuND5000` and the old
folder), and the old repository's file `Nuget/MOVED-TO-RETROCORE.json`.

**The choices.** 1. **Claude updates the skill text; the old repository stays untouched**
(Recommended). 2. Leave both.

### Question 19 - the ND tests build the old memory class themselves

**What it is about.** Under decision 12 the ND-100's memory is no longer its own bus class. But
the copied tests make that class in their set-up, in two lines:

```
mem = new ND100Memory(8 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test);
var systemBus = new SystemBusAdapter(mem);
```

`ND100Memory` is the old ND-100 memory class (it IS the bus, which the rules here forbid).
`SystemBusAdapter` is the old wrapper that made an old bus look like a new one (this repository
has a document about retiring it). Counted in the copied code: 18 files make an `ND100Memory`,
100 files name `SystemBusAdapter`. The tests then use the memory object for: writing and reading
memory (52 places), listing and adding I/O cards (25), I/O events (8), "is this address mapped"
(3), the console terminal (2).

**Where.** For example
`src/Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/ND100_ByteInstructionTests.cs`,
lines 62 to 68. The class is `src/Machines/NorskData/RetroCore.Machines.ND100/src/ND100Memory.cs`.

**The rule it meets.** "Never edit a test to make it pass." The set-up lines are not checks,
but they are test code.

**Choices.**

1. **Keep the name, change what it is (Claude's recommendation).** `ND100Memory` stays as a
   class with the same constructor and the same methods the tests call, but it is no longer a
   bus: it builds the standard bus with the fluent builder and holds it (the ND-100's memory
   board, like the C64's memory map class here). One rule in the rule table then changes
   `new SystemBusAdapter(mem)` to `mem.Bus` in every test. No test is edited by hand and no
   check changes. Cost: one class keeps an old name with a new meaning.
2. **A new test helper, set-up lines rewritten by rule.** A new class builds the bus; the rule
   table rewrites both set-up lines and every `mem.` call in the tests. Cost: about 100 test
   lines change by rule, and the rules need care for each call form.
3. **Ronny reviews the set-up change per test file.** Claude shows the changed lines of each
   file before committing. Cost: 18 files to look at.

Nothing is blocked by this yet: the paging part and the cards can be built first.

### Question 20 - break points on a virtual address, and on a change of interrupt level

**What it is about.** The old ND-100 CPU asked the old break point manager in four places
whether a break point sits on the virtual address it is about to read, fetch or write, and in
one place whether one sits on a change of interrupt level. This repository has no such manager.
What it has: the paging part can tell the debugger about an access by virtual address (an event
called `VirtualMemoryAccessed`), but no machine here uses it yet, and it carries ONE BYTE of
value and is raised BEFORE the address is mapped. The ND-100 reads and writes 16-bit words, and
before a read the value is not known. There is nothing here for "stop when the interrupt level
changes".

**Where.** `src/CPU/RetroCore.CPU.ND100/src/CpuND100.MMS.cs`, the four blocks that start with
`#if ENABLE_BREAKPOINTS` in `ReadVirtualMemory`, `ReadIndirectVirtualMemory`,
`FetchVirtualMemory` and `WriteVirtualMemory`; and
`src/CPU/RetroCore.CPU.ND100/src/CpuND100.Interrupt.cs`, lines 179 to 184. These five places do
not compile today (10 of the 503 errors). The three checks on a PHYSICAL address are already
gone: the bus does that itself here.

**Choices.**

1. **Raise the event once per word, value = the word's low byte on a write and 0 on a read;
   level-change break points wait (Claude's recommendation).** The debugger stops at the right
   access; its message shows only half the value on a write and no value on a read. The level
   check goes out, with an entry in `src/BUGS.md` that names it as missing. Cost: a thinner stop
   message; no level break point until somebody builds one for all CPUs.
2. **Widen the event to carry a 16-bit (or 32-bit) value.** Right for word machines, but it
   changes a shared part every CPU and the debugger use. Cost: a change outside the ND move,
   with its own tests.
3. **Take all five places out and note it in `src/BUGS.md`.** No virtual break points on the
   ND-100 until later. Cost: a debugger feature the old ND-100 had is missing.
