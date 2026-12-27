OWNER: this repo's LLM (Ronny answers the questions)
STATUS: open - written during the night run of 2026-12-27

# Norsk Data move: where it stands, and the questions for Ronny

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

- **The copied Norsk Data package does not compile: 581 errors in 56 files** (643 before the two name rules). Not one of them is
  a mistake in the copy. Every one is a place where the old code uses something of the old
  framework (the old CPU base class, the old machine base class, the old memory-map class ...)
  that this repository does not have, or has in another shape. The plan called these "the joins"
  and expected them; the size is now measured (plan section 7.6).
- **No Norsk Data test has run in this repository.** All the code is one package (plan 7.2), so
  no test can run before all 56 files compile.

## 3. What was not started

- **Hand edits. Not one copied file has been edited by hand.** Claude read every join of the
  ND-100 CPU class against the base class here (plan 7.7). Each one either waits for question 1
  or 17, or holds a small judgement of its own (question 18), and none can be tested before the
  whole package compiles. So Claude stopped at the table instead of editing on its own choices.
- So also: the ND-100 instruction tests, the card tests and the boot tests. None has run here.
- The two test projects for the copied tests (the test files are copied; no project file yet).
- The second half of step 6a (checking that each nearest command here does what the old one
  did) and steps 5 to 8 of the plan.

---

## 4. Questions

### Question 1 - the old framework services that have no twin here (the big one)

**What it is about.** The plan says: where the old and the new base class differ, edit by hand at
the join. That works where the new base class has the same thing in another shape. The compiler's
list shows that in several places this repository has NOTHING that does the same job. Then there
is no join to edit; something has to be written, or brought along.

The services with no twin, and who needs them:

| Service of the old framework | Size in the old repository | Needed by |
|---|---|---|
| Breakpoints of other kinds than "stop at this program address": stop on a memory read or write, on an address before paging, on an interrupt level change, on an I/O port | old: `Emulated.HW/Common/CPU/BreakpointManager.cs` and three more files, 2 174 lines | the ND-100 CPU asks in 12 places (`CpuND100.MMS.cs`, `CpuND100.Interrupt.cs`), the I/O port object, the old memory-map class. The CPU base class here only asks the debugger "stop at this program address?" |
| The memory-map base class (a machine's memory as one class that owns RAM, ROM and device registers) | old: `Emulated.HW/Common/Memory/MachineMemory.cs`, 608 lines | the ND-100 memory class (`ND100Memory.cs`), the small computer inside the Ethernet card, the plain memory the ND-500 tests use. Here a machine's memory is put together by a builder; there is no class to inherit |
| The base class for a chip with registers and direct memory access | old: `Emulated.HW/Memory/IOMemoryBase.cs`, 763 lines | the LANCE Ethernet chip, the Ethernet card |
| The old run loop of a CPU (one clock step, clock-out signal, idle fast-forward), its I/O port object, its trace, its symbol list | inside old: `Emulated.HW/Common/CPU/CpuBase.cs`, 3 273 lines | both CPU classes |
| The old machine base class: terminals over TCP, the storage manager, adding cards, the console, the debugger hooks | old: `Emulated.HW/Common/Machine/MachineBase.cs`, 2 725 lines, and four more files | the ND-100 machine (112 errors in `ND100Machine.cs`), the ND-500 machine, the Ethernet card's own machine |
| Extra members of the old RAM class added for Norsk Data: a lock for the test-and-set instructions, an exchange call, a write watch | old: `Emulated.HW/Memory/RAM.cs` | the ND-100 byte instructions, the memory shared by ND-100 and ND-500 |

**Measured during the night, two things.**

- Claude tried bringing the old memory-map class and the old chip base class along with the
  copy tool (4 files). The error count went UP, by 69: each old class pulls in the next (the old
  memory-map class needs the old breakpoint manager and the old CPU base class). The trial was
  undone.
- Claude then let the compiler follow, in the old repository, everything the ND code uses to the
  files that declare it, and on from those files, until nothing new turned up. Taken as whole
  files, the ND code leans on **1 182 other files with 400 855 lines** - the other machines and
  CPUs included (Commodore, Sun, Intel, Zilog ...). The old framework cannot be brought along as
  "a few base classes"; as whole files it is most of the old repository.

**The choices.**

1. **Write the missing services new, in new files, on top of this repository's base classes**
   (Recommended). The copied ND files are then edited by hand only where they call them. Cost:
   this is the largest piece of the whole move - 56 files to edit and about five new service
   files to write (Claude's estimate: several days), and no test runs until it all compiles.
   What it gives: the ND machines sit on the same base classes as every other machine here, so
   `retrocore-cli`, the debugger and the set-up scripts work for them (plan decision 7).
2. **Bring the old framework along, cut down by hand to what the ND code really uses.** Cost:
   cutting 400 000 lines down is hand work in files that are not Norsk Data code, with nothing to
   check it against; and the ND machines then run on a second framework here. Claude does not
   recommend it.
3. **Drop the services with no twin for the first round** (typed breakpoints, the debugger
   views) and write them later. Cost: code that calls them must be taken out or left not
   compiling - that breaks the rule "never delete more than a few lines", so Claude will not do
   this without Ronny saying so, with the lines shown.

Claude recommends choice 1: it is what the plan already decided (section 7.1), and the
measurement shows there is no cheap way around it.

**One consequence Ronny should know.** The plan's guard says "the tests of that part are at the
old numbers before the next file is opened". With all code in one package that cannot be kept:
nothing can be tested until all 56 files compile. What can be kept for every hand-edited file:
the checker (no comment lost, every removed line reported) and the compiler's error count going
down. The tests come after the last file, and every difference is then fixed at its cause.

### Question 2 - the ND-500 CPU must be fitted far enough to compile, also for the ND-100 job

**What it is about.** The night's order said: fit the ND-100 only, copy the ND-500 but do not
fit it. Measured in the copied code with the compiler: the ND-100 CPU folder needs, directly or
through other files, **every one of the other 721 files of the package** - the cards, the
machine and the whole ND-500 CPU. So no ND-100 test can run until the ND-500 files compile too:
157 errors in 19 ND-500 CPU files and 41 in the ND-500 machine.

**The choices.**
1. **Fit the ND-500 files' compile errors together with the ND-100 ones** (Recommended) - they
   are the same edits against the same base classes. The ND-500 TESTS still come later.
2. Cut the ND-500 code out into its own package now. Cost: the ties between the parts must be
   broken first, which means changing code the plan wanted left alone until step 7; and the
   measurement says the ties go everywhere.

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

### Question 17 - where the memory, level and I/O break points go

**What it is about.** The old ND-100 CPU can stop the machine on more than "the program reached
this address": on a read or write of a memory address (before or after paging), on a change of
interrupt level, and on an I/O address. In the copied code that is nine `IsBreakpoint(address,
kind)` calls, eight lines that set a "hit" flag, and two calls in the I/O port class.

**Where.** `src/CPU/RetroCore.CPU.ND100/src/CpuND100.MMS.cs` lines 789-908, 1043, 1094, 1193;
`src/CPU/RetroCore.CPU.ND100/src/CpuND100.Interrupt.cs` lines 179-184;
`src/CPU/RetroCore.CPU.ND100/src/OldFramework/CPU/IOPorts.cs` lines 55 and 82.

**What is here.** The CPU base class knows only "stop at this program address". Memory watch
points live in the debugger: it is told about every memory access by the bus, and has a second
entry for accesses before paging that no CPU here feeds yet. The text of that interface
(`src/Debugger/RetroCore.Debugger.Abstractions/src/IWatchpointManager.cs`) names the ND-100 as a
coming user, with a watch point manager of its own that can also filter on interrupt level. That
manager does not exist yet.

**Worth knowing.** `src/BUGS.md` already has three rows, written by another session, that say the
old debugger's memory watch points, register break points and break point conditions do not work
in the old program either. Claude has not checked those rows.

**The choices.**
1. **Do it this repository's way** (Recommended): the ND-100 paging code tells the debugger about
   each access before paging, the bus already tells it about each access after paging, and an
   ND-100 watch point manager is written new (in new files) that also knows interrupt levels and
   I/O addresses. Cost: the nine checks in the copied paging and interrupt code are replaced by a
   call that reports the access - about four lines out and one in at each place, shown to Ronny
   before it is done; and the new manager is real work (Claude's estimate: a day with its tests).
2. Bring the old break point manager along with the copy tool (old: `Emulated.HW/Common/CPU`,
   about 2 200 lines in the break point files). Cost: it leans on the old CPU base class, so it
   needs hand fitting too, and the debugger here would not know about its break points.
3. Switch the checks off for now and do choice 1 later. Seven of the nine checks (all those in the
   paging file) are already under a switch written on line 12 of that file
   (`#define ENABLE_BREAKPOINTS`); taking that one line out switches them off. Cost: until choice 1
   is done the ND-100 has only "stop at this program address"; and the level check and the two
   I/O checks are not under the switch, so they still need an edit. Claude does not recommend it:
   it is a "for now".

### Question 18 - small judgements in the ND-100 CPU class

The plan's table 7.7 lists what Claude would do at each join. Four of them hold a choice that is
Ronny's. All in `src/CPU/RetroCore.CPU.ND100/src/CpuND100.cs`.

1. **Address width (line 603).** The old code says "address bits = 25", which set the CPU's own
   address mask and the bus's mask together. Here they are two values, and the CPU's own mask also
   decides how many digits an address has in a trace line. The ND-100's program counter is 16 bits;
   its bus addresses are 25 bits. Claude would set the bus mask to 25 bits and the CPU's own mask
   to 16 bits. The other way (both 25) keeps the old numbers but prints seven-digit addresses.
2. **Two values nobody here reads (lines 591 and 605).** "Data width = 16 bits" and "GDB
   architecture = nd100" were read by the old debugger and the old GDB server, which are not
   copied. Keep them as two values on the ND-100 CPU class (nothing lost, nothing reads them), or
   take the two lines out (two lines of code gone, comments kept).
3. **The stop mode (58 places, 2 of them in the ND-100 CPU).** Old code sets and clears single
   bits of the stop mode on the registers object, silently. Here the stop mode is on the CPU and
   is changed through a method that takes a reason text and tells the host program. Claude would
   call that method with the old value plus or minus the bit and an empty reason. The other way:
   give each place a reason text - better for the user, but 58 new texts that are not in the old
   code.
4. **The trace line (lines 2102-2156).** The old base class built the trace line; here a tracer
   object builds it from the registers marked for tracing. Claude has not checked that the line
   comes out the same. If the old layout matters (scripts or eyes used to it), say so, and the
   old line builder is kept as ND-100 code instead.
