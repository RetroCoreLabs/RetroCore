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
| the old set-up file commands (step 6a, second half) | built on `nd100-move`, tested through the command dispatcher (the ND-100 is not in the host programs yet): `cpu config`, `config`, `device add`, `tcp start`, `tcp console`, `attach`, `boot`, `show config`, `bpun`, the five `console` words, `DEBUGTRACE`, `SetLogID`, `loadsym`. In the shared commands: `DapStart <port>`, `DapStop`, `DapStat`, `trace on <n>`, `trace <n>`, `Run <address>`, `BP <address> CLEAR`, `DapMonitor`, `trace file <name> [append]`, `CHARSET`, `device types`, `device remove`, `rtc status`, `rtc reset`, and two faults in the script reader's `IF` line (no `THEN`; `<>`). Not built: `Nd500 attach`, `Nd5000 attach`, `ND500`, `pseg` (ND-500 part), `ND <name>` (host programs) | ND-100 project 1129 / 5 / 10; script reader 42 / 0; shared commands 330 / 0; debugger-server commands 26 / 0; debugger server 489 / 0; debugger protocol 349 / 0; debugger client 73 / 0; debugger parity 13 / 0; command-line integration 255 / 0. Each new test shown to fail by deliberate faults |

### The ND-100 in the host programs, and the merge with GitHub (2026-12-28)

| What | Result | Seen how |
|---|---|---|
| `retrocore-cli` | the ND-100 is in the machine list. `machine.create nd100`, `device.add`, `device.attach`, `device.boot BD0`: SINTRAN III version L starts, SYSTEM logs in, WHO-IS-ON answers | done in the real program with a scratch copy of `D:\BIGDISK0-L.IMG`; also with one command line and a script, 29 seconds at full speed |
| Desktop program | the ND-100 is in its machine list. The program with the ND-100 in it was not started by hand | the tests that check every machine: 127 passed, 1 failed (Sun-2/50, not about the ND-100) |
| Web page | not in it (question 57) | - |
| Console commands for every machine | `console.wait`, `console.tail`, `console.log`, and the tool `console_wait` for programs that drive RetroCore; `console.queue` now also types ESC (`\e`) | 10 new tests; in the real `retrocore-cli` SINTRAN was started, logged in and logged to a file with these alone, 22 seconds |
| Stops on registers, and one stop switched off (decision 52) | `watch.reg.set`, `.list`, `.clear`, `break.off`, `break.on`, `watch.off`, `watch.on`, `--if` and `--hits` on `break.set` and `watch.set`: for every machine. A stop that is sent again unchanged keeps its number, count and switch. **A fault found on the way: `watch.set` took every stop on a register and every condition away without a word; mended** | 34 new ND-100 tests and 6 more in the debugger server, shown to fail with the code broken |
| The ND-100's drives in the shared list | `machine.slots`, `machine.mount` and `machine.unmount` reach the same drives as `device.attach`; `machine.slots` has a new last column with the drive's name (`BD0`) | 16 new tests |
| Network card menu (decision 53) | `device.add ETH 0 --net=select` lists the network cards of the PC and asks which one; `--net=select:192.168.1` starts on the card on that network. Works in a set-up file too | 7 new tests, 4 of them shown to fail with the code broken on purpose; tried by hand in the real `retrocore-cli` |
| Symbols (decision 56) | the shared symbol table keeps a kind for each symbol and several names at one address; `symbol.add --kind`, and `symbol.load --kernel` for the old `LOADKSYM`. A disassembly line shows all the names, a stack frame shows one, as before | 9 new or changed tests, each group shown to fail with the code broken on purpose |
| A word too many is an error (decision 54) | for every command of every machine; `echo` shows the whole line | tests shown to fail with the code broken on purpose |
| Numbers in three bases (decision 47) | in the debugger, for every machine: `0x`, a `B` at the end, a `D` in front, a zero in front on machines that count in eights; the shown base can be switched | same |
| Join, leave, restart, end (decision 49) | the debugger follows Microsoft's standard | same |
| Old commands | `cpu.step 5`, `cpu.reset --run`, `watch.clear --addr`, `cpu.regs` says what each register is, `cpu.disasm --file`, `machine.controllers <name>`; 20 of 70 rows of the old table left | same |
| The clock while the machine stands still | time at a break, a break point or after a step is no longer counted as clock pulses owed | the two red tests are green |
| The debugger and the page tables | at the top of the address space the debugger now reads and writes the page tables, as the CPU does | the red test is green, 1 new |
| Ethernet II card (Norsk Data's own test program on the TPE floppy, tests 1 to 28 in one run) | 17 of 19 tests end without an error (2026-12-29, after the 68000 was mended for question 64: test 26 too). New: the card's processor can reset the card's timer chip and network chip, the card's protect table stops a program that touches protected memory, and the card finds parity errors in its memory. Two still fail, 12 and 22: the card's processor runs too slowly, own job after the move (on the real machine 12 prints the same error, with the right speed) | 14 new tests; Norsk Data's tests 24 and 25 went from red to green; the program's own printout read |
| Memory commands for every machine | `mem.dump` and `mem.write` have `--physical` and `--words`; `mem.dump --as write` prints lines that put the memory back. **A fault found on the way: on the ND-100 every line of `mem.dump` after the first showed the wrong address (it counted bytes, an ND-100 address is a word); mended** | 13 new tests |
| ND disks in the shared disk commands | `disk.dir` and `disk.get` read SINTRAN disks (they cannot change them) | 10 new tests, one with the TPE floppy |
| Disk commands and the virus scanner | a disk file that was just written is tried again for up to 2 seconds before the command says it is in use; without that a test failed now and then | 1 new test |
| ND-500 machine | `machine.create nd500` makes it in `retrocore-cli` and the desktop program; `nd500.shell.serve` gives its SINTRAN command line, on the console or on a TCP port | tried by hand in the real `retrocore-cli`: login, LIST-FILES, HELP, EXIT; 5 tests |
| ND-500 and ND-5000 commands | 31 commands (`nd500.*`) in place of the 28 old ones, for the processors behind an ND-100 and for the stand-alone ND-500 | ND-500 processor tests 2615 passed, 0 failed, 10 skipped (2559 / 0 / 10 before); 19 of 49 tests seen red with eleven faults put in on purpose |
| One SINTRAN user per ND-500 processor | the logged-in user was one for the whole program: a login on one machine changed the file area of every other. Now it belongs to one processor | 2 new tests, red before the change; ND-500 processor tests 2623 / 0 / 10 |
| Faults found on the way, also in the old code | capabilities of domains 8 and up read at the wrong place on the ND-500; a program that ended on a trap took the whole host program down; a debugger look at memory added memory to the program; the guest's open files stayed open on the PC after the machine was let go | each with a test |
| Console and terminals on a TCP port (decision 75) | each terminal line, the console too, can be given the port others connect to: at the start, while it runs, in the settings window and in a set-up file; it is saved | committed (`2a0d3100`); ND-100 set 1203 passed, 0 failed, 10 skipped, cards 708 / 0 / 4 |
| The console as text or as a TDV 2200 terminal (decision 74) | `console.terminal tdv2200` puts a real TDV 2200, with its own ROM and keyboard, on the ND-100's console line; `console.terminal text` is the text screen. `retrocore-cli` and the desktop program | in the real `retrocore-cli` SINTRAN's whole start came up on the TDV 2200 screen; in the desktop window keys typed on it reached the ND-100. 19 new tests; ND-100 set 1206 passed, 1 failed, 10 skipped; that one was a wrong terminal name taken without a word, now refused, and its test passes. The graphics window of `retrocore-cli` was not looked at by hand |
| ND-100 with 0 to 4 ND-500 processors in an ND-5000 set-up (decision 76) | works from `retrocore-cli` with your ND-5000 set-up, converted to the new commands; the set-up folder with the script is `F:\RC\RonnyTest\ND-5000-retrocore-cli` | committed (`eb0f4ba9`); done in the real program |
| Network settings for each card (decision 73) | on the PC/XT and PC/AT the settings window asks each network card, and no other card, what its network is; it is saved with the card (`--isa3.net=nat`). Older saved settings go to the cards by themselves. **A fault found on the way: a card moved to another slot lost its network; mended before it was given out** | 5 new tests, shown to fail with the code broken on purpose; ISA bus 69 / 0, PC/AT 409 / 0, PC/XT 54 / 0, machine base 510 / 0, commands 372 / 0, settings window tests 193 / 0 |
| Ctrl-E on the console's TCP line (decision 35) | stops the machine; what is typed on that line then is run as the program's commands, until `cont` or `machine.run`. Both programs. **Found in the real program and mended: a stopped machine was reported as paused again and again, and `machine.run` said "Running" while it stood still** | the two old tests are in the build again and green, 4 new; ND-100 set 1213 passed, 0 failed, 10 skipped, cards 708 / 0 / 4; tried over Telnet in the real `retrocore-cli` |
| SMD disk card | when the disk gives no data for a sector, the card now sets "disk fault" (status bit 7) and "abnormal end" (bit 12), as its manual ND-11.020.01 says for missing read clocks; before, only "not ready" showed | 6 new tests, 3 of them red before the change |
| code analysis (`analysis.*`) | the ND-100 commands now find jumps, calls, returns, skips and data references, say where an indirect jump went in a run and how often, and count the instructions that really ran. Before, a program came out as one block with no jumps and 0 percent run | 39 new tests, six old ones had the empty result written in as expected and now have the right one. The text search finds texts now, ended by a quote or a zero |
| HDLC card, receive list | the list can be longer than 128 blocks, the card stays at a block that is not free instead of stepping past it, and a list that starts with a pointer to another list is followed (manual ND-12.018.01, page A-42) | 4 new tests, 3 of them red before |
| HDLC card, no free receive block | the card now switches its receive DMA off, as its manual says, until SINTRAN starts the receiver again. Before, a second frame already in the card could go into a block SINTRAN was not looking at yet, and was lost | 3 new tests, 2 of them red before |
| Ethernet card, memory error seen by the ND-100 | a byte with wrong parity that the ND-100 reads from the card now gives the ND-100 its memory parity interrupt, with the status and address the drawings give (ND-324534 print G sheet 2, 3202D sheet 13). The error status now also says when the word was fetched as an instruction. A debugger looking at memory, from either processor, no longer causes the error. Not looked up: whether the memory dump command of the operator console sets the fetch mark, and what a card gets that transfers to memory that is not there | 12 new tests; of the 11 in the ND-100 set, 9 were red before. TPE INSTRUCTION passes and SINTRAN starts and logs in after the change |
| Six red tests with the TPE floppy (Octobus 4, Ethernet II 2) | cause found: each test read the console text left by the test before it and typed before its own machine had started. Each passed alone and failed in a run of its class. Now each test has its own console text; the same change is in the Ethernet link test, which was not run (it needs a second program on the line) | both classes run whole: 5 of 5 and 4 of 4. PAGING 11 of 11 |
| The debugger joins and leaves a running ND-100 | the machine runs on when a client joins, sends "continue" and leaves. In the old program joining stopped it | 1 new test |
| HDLC card, tests | ten kilobytes in forty frames arrive byte for byte, over all three kinds of line; the old large test waits for its transfer instead of a number of ticks | 3 new tests, shown to fail with one wrong byte |
| Ethernet II card, Norsk Data's test 33 (memory and DMA) | ends without an error, run again 2026-12-29 (14 minutes) | the program's own test |
| Telnet line of the old code (nothing on the ND-100 uses it, only tests) | the server now closes the connection of a caller it is done with, and the line keeps the order of the bytes when its send queue is full | 4 new tests, all red before the change |
| Settings window, Suns and RISC-V | a network link typed on the command line (`--net=tcp:HOST:PORT`) was changed to the first entry of the list when the settings window was opened and saved; it is kept now | 1 new test, shown to fail without the change |
| Break points in `retrocore-cli`, every machine | **A fault found in the real program and mended:** a machine that stopped at a break point was run again and again on the same spot and reported "paused" each time (28 186 lines in a few seconds). It is now reported once, and `machine.run` and the desktop's Continue button go on from the break point. `break.list`, `watch.list` and `cpu.disasm` show addresses in the number base set with `radix` | 8 new tests, shown to fail with the code broken on purpose for the stop; debugger server 521 / 0, command tests 377 / 0, engine 162 / 0; tried again in the real program |
| Start from the floppy as the real card does (`device.boot FD0`) | the floppy card hands the start-up program to the CPU byte by byte, in the steps and times of the program in the card's ROM (the ROM itself is not run); before, it was copied into memory. SINTRAN, INSTRUCTION, PAGING and the Ethernet program start that way | TPE floppy: SINTRAN 3 of 3 CPU types, PAGING 11 of 11, INSTRUCTION passed |
| The ND-100's double commands (your answer to question 59) | sixteen commands that every machine has now are taken out of the ND-100. `src/docs/OLD-TO-NEW-COMMANDS.md` has a table that turns each line of an old set-up file into the new line. Found on the way: the old program never used the name after `ND` (`ND ND-100-HDLC` was the same as `ND`) | ND-100 tests 1153 / 0 / 10 (95 tests of the old commands gone, 3 new; 2 more on the shared disk commands); every new line run in the real `retrocore-cli` |
| The network belongs to the card (your answer to question 67) | each network card of every machine has its own connection. `net.nat`, `net.link` and the others take `--card=1` or the card's name; with one card nothing is named. They now reach the ND-100's Ethernet cards too. Found and fixed on the way: a network port stayed taken after `machine.stop` until the program was closed | ND-100 tests 1155 / 0 / 10, cards 707 / 0 / 4, machine base 510 / 0, commands 372 / 0, engine 160 / 0, PC/AT 407 / 0, PC/XT 54 / 0, network tests of Sun-3, Sun-4c, Sun-4m and RISC-V 0 failed; DOS pings through the NE1000 and NE2000; every command run in the real `retrocore-cli` |
| The timer chip that the Ethernet II card does not have (question 70, decision 77) | it is out, about 530 lines with their comments; EF0100 to EF01FF is now the second copy of EF0000 to EF00FF, as on the drawing. Before, the mode bits and the first registers read wrong in the second copy, and three ordinary writes interrupted the card's processor. The question was wrong on one point: the network chip did answer in the second copy | 9 new tests, 6 of them red before the change; Norsk Data's Ethernet program gives the same as before, only 12 and 22 red; SINTRAN starts XMSG and the Ethernet server |
| Restart from a debugger, every machine (question 44, decision 78) | the break points stay; a step under way ends | 1 changed test, red before the change; debugger server 521 / 0 |
| ND-5000 and ND-500 (decision 76) | the ND-5000 set-up of the old program, copied and turned into a new set-up file, starts SINTRAN and logs in by itself. The program `CPU-STAT` runs with 1, 2 and 4 ND-5000 processors, on the ND-500, and on the ND-500 with its real microcode. With 0 processors SINTRAN says that there is no CPU. The ND-5000 with its real microcode stops with "ADDRESS OUTSIDE DATA SEGMENT", at the same address as in the old program. The set-up with the real control processor card starts and reaches the ND-500 monitor; no program was run on it | the real `retrocore-cli`, once for each; `ND100SintranNd5000Tests` 5 / 0 |
| Speed and boot (your answers to questions 55 and 56) | the ND-100 runs at full speed from the start and boots from unit 0 of a card. SINTRAN is up after 8.6 seconds in the Release build, 16.8 in the Debug build | timed in the real `retrocore-cli` |
| Ports | `machine.stop` lets go of all TCP ports of the ND-100; a port that another program has is reported | new tests; done in the real program |
| 68000 memory fault (your answer to question 64) | the plain 68000 saves the address that Motorola's manual gives | 68000 tests 1595 / 0 |
| Numbers typed at the prompt (your answer to question 60) | they follow `radix` on every machine; a zero in front is always eight-based | command tests 371 / 0, debugger server 521 / 0 |
| Numbers that must be octal | card addresses, monitor call numbers and the operator console no longer change with the number base the program is set to | 30 new tests, shown to fail with the old code |
| `--console-log <file>` | a start option of both programs: the machine's console goes to a file from its first line | in the real `retrocore-cli`: the whole SINTRAN start is in the file |
| Two silent failures | a set-up line that cannot run (a card command with no ND-100) is now reported; `console.attach` with a file that is not there is an error, it said "Open" before | 3 new or changed tests |
| Merge with the 101 commits from GitHub | committed locally, not pushed. ND-100 tests on the merged code: 1143 / 4 / 10, bus cards 682 / 0 / 4, the same as before it. Two new ND-100 tests after that: 2 / 0 | each run's last line read |
| All other test projects on the merged code (134) | red tests with a cause in the code or in the test are mended: 68901 memory use, the debugger's refusal text, Atari ST (7) and CoCo (5) disk files still in the drive, the Sun-2 SunOS keyboard test (measured in instructions, not in time), a README check. Still red, each named in `src/BUGS.md`: 62 Commodore drive tests (files not on this PC, question 58), Sun-2/50 (no disk controller), two Sun4m tests (ROM files `QEMU,cgthree.bin` and `classic.bin` missing) | the full run read, then each mended test run again |

### Test numbers: old repository against this one

Old numbers measured 2026-12-27, Debug build, .NET 10, in the old repository.

| Test set | Old: passed / failed / skipped (total) | Here |
|---|---|---|
| Card tests, own project (old: `Emulated.Tests.ND100`) | 703 / 0 / 4 (707) | **708 / 0 / 4 (712)**, 27 of them new tests. 63 of the 64 files compile; the one left tested the old debugger's address reader, and its checks are now in the shared debugger's test project (21 tests there, all pass) |
| ND-100 CPU and boot tests, cards, Telnet, the Ethernet ROM file - the whole first test project (old folders `Emulated.Tests/ND100`, `ND110`, `NDBusDevices`, `Telnet`, one file of `Ethernet`) | ND100 folder 569 / 0 / 10 (579); the others in the rows below | **1185 / 0 / 10 (1195)** (1143 / 4 / 10 at the merge) (854 / 1 / 10 before the 95 tests of the device manager file came into the build), 145 of them new tests for rebuilt parts. The one red test is new, not copied: `ND100StepOverTests.AJplInTheLastWord_ComesBackToAddressZero` - the debugger reads RAM where the CPU sees the page tables (row in `E:\Dev\RCL\RetroCore\src\BUGS.md`). 91 of the 101 files compile |
| Card tests (old: `Emulated.Tests/NDBusDevices`) | 197 / 0 / 0 (197) | **197 / 0 / 0 - the same** (after hand edit 052; 194 / 3 before it) |
| Ethernet card ROM test (old: `Emulated.Tests/Ethernet`) | 42 / 0 / 0 (42) for the whole old folder; the one Norsk Data file of it, `LancePROMInitTests.cs`, alone: 4 / 0 / 0 | **4 / 0 / 0 - the same** |
| Telnet line tests (old: `Emulated.Tests/Telnet`) | without the speed measuring file: 29 / 0 / 0 | **29 / 0 / 0 - the same.** The speed measuring file is not in the build (it needs a package that is not here, question 38) |
| ND-110 instruction check against a second program (old: `Emulated.Tests/ND110`) | not measured: it needs that second program running | 8 / 0 from the one file that compiles; 5 files stay out of the build (Ronny, 2026-12-27) |
| Boot tests that run only on request: the TPE test floppy with the INSTRUCTION program as ND-110CX and ND-120CX (`Nd110InstructionVerifyHarnessTests`) | 3 / 0 | **3 / 0 - the moved ND-100 boots the floppy and passes the instruction check on both CPU types** |
| Boot tests that run only on request: SINTRAN III from the BIGDISK0-L disk image as ND-100CX, ND-110CX and ND-120CX (`Nd110CxSintranBootHarnessTests`) | not run in the old repository tonight | **3 / 0 - SINTRAN III boots on the moved ND-100 on all three CPU types** (run from a scratch copy of the image; `D:\BIGDISK0-L.IMG` was not touched) |
| Boot tests that run only on request: paging and memory diagnostics from the TPE floppy (`Nd100PagingTpeBootHarnessTests`) | 8 / 0 | **8 / 0 - the same** |
| Boot test that runs only on request: the HDLC card's maintenance loop from the TPE floppy (`HdlcTpeBootHarnessTests`) | 1 / 0 | **1 / 0 - the same** |
| Boot tests that run only on request: SINTRAN III with XMSG on the Ethernet II card, three tests of `Nd100SintranEthernetIIBootHarnessTests` | `Boot_Login_ModeTcpBoot_MustNotHalt` fails the same way in the old repository with the same image (the other two not run there tonight) | 2 passed; `Boot_Login_ModeTcpBoot_MustNotHalt` fails: SINTRAN answers `NO SUCH FILE NAME` to `mode tcp-boot:mode` - the command file is not on `D:\BIGDISK0-L.IMG` as it is today. **The same as the old repository** |
| Boot tests that run only on request: the Octobus, Ethernet II and sync modem test programs from the TPE floppy (`OctobusTpeBootHarnessTests`, `EthernetIITpeBootHarnessTests`, `SyncModemTpeBootHarnessTests`; 10 tests) | 3 passed, 7 failed | **9 passed, 1 failed** (2026-12-29; at first 3 / 7 as in the old repository, cause found in the tests; the red one is the sync modem, section 2) |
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

### Shared parts changed for the move (each with tests; all on branch `nd100-move`, not pushed)

| Shared part | What was added | Its tests after the change |
|---|---|---|
| SCSI bus package (`src/Buses/RetroCore.Buses.SCSI`) | early end of a data phase; a call to the target on bus reset; the trace switch | 153 passed, 0 failed (after the merge; SCSI device package before it: 190 passed, 0 failed) |
| 68000 CPU (`src/CPU/RetroCore.CPU.MC68K`) | a call that asks the hardware for the interrupt vector when the interrupt is taken | 1 478 passed, 0 failed (after the merge) |
| Machine base (`src/Core/RetroCore.Machines.Base`) | a machine may replace its bus and CPU; the debug bus list can replace a bus | 500 passed, 0 failed (after the merge) |
| Debugger session (`src/Debugger/RetroCore.Debugger.Dap.Server`) | follows a machine to its new CPU; shows views a machine hands in; reads a machine's console and types at it; hands memory read, write and disassembly to a machine with several address spaces, and refuses an address space or level for any other machine; break points on memory by the machine's own address unit, address space and program level, and on a change of level; one stop message per stop; step out for every machine whose CPU reports its calls; a condition and a hit count on an instruction break point and on a memory break point; the written word in the stop message and in conditions; "evaluate" for whole expressions; a log message instead of a stop; a client's wishes at joining and leaving (question 44); one-time stops of step over and step out that end with the step; break points on an I/O port (`io:PORT`), on the ND-100 through the bus's 16-bit word ports; a launch hands a program file to the machine; one break point off and on with count and last time; the "Memory" view; the five old request spellings; the last 100 requests with the time each took, an activity log and counts per TCP client; two requests and two command-line commands (`dap.history`, `dap.stats`) that show them, with the size of each of the last 20 messages (2026-12-28) | 469 passed, 0 failed on 2026-12-28 (protocol package 345, client package 73, command line 296, same day). The debugger tests of the 8080, 6809, 68000, 8051, 6502, S/370, Z80, C128, RISC-V and Dragon 32 and the parity tests were run after the change: all passed |
| Bus (`src/Core/RetroCore.SystemBus`), earlier | two small widenings (hand edits 029 and 038) | 153 passed, 0 failed |
| Bus (`src/Core/RetroCore.SystemBus`), 2026-12-28 | tells about each 16-bit word I/O access that reaches a card, so the debugger can stop on an ND-100 I/O port | 178 passed, 0 failed |

**Merge of 2026-12-27.** 49 commits were pushed to GitHub from another machine while this work ran. They are merged: one merge commit on local `main` (which also held two commits never pushed: the microcode rename and the documentation site), and local `main` merged into `nd100-move`. Three files were joined by hand: `src/BUGS.md`, the SCSI package's list of friend assemblies, and the machine base class. Nothing is pushed; local `main` is three commits ahead of GitHub. The ND compiler error count is the same before and after (77).

Not run after these changes: the tests of the machines that use these parts (PC, Sun, Mac,
Atari, Amiga and the others). The additions do nothing unless a machine calls them, but that is
reasoning, not a test run.

## 2. What is red, and why

The Norsk Data package compiles: 0 errors. **A normal run of the three test projects is green (2026-12-29): ND-100 1286 / 0 / 10, cards 722 / 0 / 4, ND-500 processor 2623 / 0 / 10 (old: 2576 / 0 / 16; the difference is in plan 7.12).** Of the tests that run only on request, two of the TPE floppy are red: CONFIGURATION (one error, on the HDLC card, left out by decision 72) and the Ethernet program (its tests 12 and 22). Its MEMORY program is not run unless Ronny asks: five of six parts end without an error, the sixth had not ended after 30 minutes. Each is named in `src/BUGS.md`.

Red only among the tests that run on request, and **red the same way in the old repository** (run there the same day). So these are not faults of the move; the move did not make them. All are named in `src/BUGS.md`:

- **Sync modem test program, 1 test**: the floppy's program reports an unexpected internal interrupt at the instruction that asks which card interrupts on level 12, then `wrong ident code`.
- **ND-5000 start with a capture, 1 test**: nine kinds of console line are not in its list of known lines. The start itself passes.
- **SINTRAN with a TCP/IP start file, 1 test**: SINTRAN answers `NO SUCH FILE NAME` - the command file `TCP-BOOT:MODE` is not on `D:\BIGDISK0-L.IMG` as it is today.
- **SINTRAN with an ND-500, 7 tests** of the start-up file that came into the build on 2026-12-29: a program is not found, not placed, or does not get to its first line. The cause is not known.

**Not in the build:** 10 of the first project's 101 copied test files and 1 of the card project's 64. Each is named in its project file and in `src/BUGS.md`; what each misses is in plan 7.12. Eight are out by Ronny's decisions (the five of the remote ND-110 check, the autostart file, the Telnet speed file, the old address reader's file), two are ND-500 boot harnesses (later work), two wait for the start-up script runner (plan step 6a).

Found and fixed at the cause on the way:

- **A card plugged in after the machine was made got no time and no interrupt line** (the floppy, terminals and disks of every set-up). A fault of the rebuilt timing, found by the first boot test: the TPE floppy never reached its prompt. Hand edits 066 and 067, four new tests.
- **The shared bus said "Unmapped" for every address in fast RAM or ROM** when asked what is there, and the builder had no way to give RAM the machine's memory type. Fixed in the shared bus package with four new tests (hand edit 064).
- Three Ethernet card tests failed because the card's own 68000 ran about ten times slower than in the old code (hand edit 052; question 37).
- **In the shared debugger, for every machine: the hidden one-time stop that "step over" and "step out" put down was never taken away after it was reached.** The code looked for it at the address of the last CPU fault, which a break point stop never sets. It stayed as a break point nobody could see until the client next sent its break point list (which wiped everything, also a step still under way). Found by the first whole step over on the ND-100 (2026-12-28). Now: a one-time stop lies beside a break point of the user instead of replacing it, sending the list keeps a step under way, and every stop of the CPU ends the step.

Media: the ND-5000 microcode image and the TPE test floppy are in `E:\Dev\RCL\retrocore-media` (local commit there, not pushed) and on this PC in `E:\Dev\RCL\RetroCore-TestData\Nd5000Microcode` and `E:\Dev\RCL\RetroCore-TestData\NdFloppies`, copied there by hand: the installer was not run, because a trial run showed it would also copy 35 other files that are not yet on this PC.

## 3. What was not started

- **The old debugger's whole command table (decision 35).** Read on 2026-12-28: 236 commands. 52 are for other machines. Of the other 184, 23 have a command here that does the same; 9 ND-100 commands had none; seven are built since (`PROG`, `DIR`, `DUMP` on 2026-12-28). The last two, `ETH_II` and `ND3201`, only start two card machines that are not in this repository; they come with the host programs, 49 commands for any machine had none (38 of them are built since, the last on 2026-12-28: the memory dumps, the controller commands, the code analysis commands, the stops on a register and the S-record loader; 10 are left, nine of them waiting for question 52 and one for question 51), 70 have a command that does part of the job, 27 belong to the ND-500 part, 6 to the remote ND-110 check that stays out. The lists are in the plan, section 8.2. Only seven rows are checked by hand so far; the rest is a helper's reading.
- The two console break tests (`Nd100TcpConsoleBreakTests.cs`): built 2026-12-29. Ctrl-E on the operator console's TCP line stops the machine, and what is typed there then is run as the program's own commands until `cont` or `machine.run`. The same in `retrocore-cli` and the desktop program.
- ND-500 instruction tests, the two ND-500 boot harness files, the microcode CPU tests (later work by the order of the job).
- The ND-500 microcode and swapper files into the media repository (rest of plan step 5a).
- Steps 5 to 8 of the plan.

---

## 4. Questions

**Open: none.** Questions 42 to 53 were answered by Ronny on 2026-12-28; the answers are decisions 47 to 58 in section 9 of the plan (`E:\Dev\RCL\RetroCore\src\docs\ND-LEGACY-TO-NUGET-PORT-PLAN.md`). In short: 42 three ways to write a number and switchable output; 43 source line break points come with the program loaders; 44 follow Microsoft's debug protocol standard; 45 one shared set of program loaders for all machines (ND BPUN, PROG, a.out with debug info, DOM for the ND-500, S-record and Intel HEX), researched first; 46 refuse, as built; 47 a break point keeps its count and off switch; 48 the network card menu is built, the boot command is analysed and asked again; 49 a word too many is an error and old scripts are brought up to date; 50 the SINTRAN name with a colon and no dot; 51 symbols get a kind and several names per address; 52 the commands are looked at one by one after the move, the GNU debugger server goes; 53 real READ and WRITE stops are wanted, with no slowing of the CPU when none is set.

**Open: questions 71 and 72** (nine lines on SINTRAN's console that a person must judge; a switched-off trial with ND-500 page faults), at the end of this file.

**Open: question 55** (booting from a SCSI disk or a second drive, at the end of this file). Question 54 (how `boot` should work) was answered on 2026-12-28: plan section 9, decisions 59 to 61.

Answered by Ronny on 2026-12-27 and moved into the plan (section 9, decisions 8 to 11): the old
helper parts with no twin are written new; the memory, level and I/O break points go this
repository's way; the ND-500 files are fitted far enough to compile together with the ND-100
ones; and the four small choices in the ND-100 CPU class are as Claude proposed. The numbers of
the questions below are kept as they were.

**Answered by Ronny on 2026-12-27, second round (plan section 9, decisions 13 to 20):**
question 10 - everything the ND-100 debugger had is added to the shared debugger; question 12 -
the four lines are taken out; question 23 - the debugger uses the call stack helper for
stepping, so what it knows is kept; question 25 - the four SCSI things are added to the shared
SCSI package; question 29 - the machine base class may swap bus and CPU; question 30 - a call
in the shared 68000 that asks for the vector (not what hand edit 040 built); question 35 - the
test machine is left out of the move; and the stand-alone ND-500 machine class is fitted now,
to compile. The texts of these questions below are kept as they were written.

### Question 3 - two build settings are switched off for the ND package

**ANSWERED 2026-12-27: own job after the ND-500 part. Plan decision 29.**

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

**ANSWERED 2026-12-27: the branch comes into main when Ronny says. Plan decision 45.**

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

**ANSWERED 2026-12-27: stays for now; a rework of the ND special parts comes later. Plan decision 33.**

| What | Where it went | Why |
|---|---|---|
| The one ND package | `src/Machines/NorskData/RetroCore.Machines.ND100/src` holds the project file; the code lies in its final folders (`src/CPU/RetroCore.CPU.ND100/src`, `src/CPU/RetroCore.CPU.ND500/src`, `src/Buses/RetroCore.Buses.NDBus/src`, `src/Machines/NorskData/RetroCore.Machines.ND500/src`) | plan 7.2 |
| Old TCP line, Telnet, serial, I/O, card settings, network server | `src/Buses/RetroCore.Buses.NDBus/src/Telnet`, `/Serial`, `/IO`, `/Configuration`, `/Network` | the cards are what use them |
| The two old chips (COM2601, NCR5386) | `src/Buses/RetroCore.Buses.NDBus/src/Chips/...` | used only by the cards. The LANCE Ethernet chip is the shared one (`src/Chips/RetroCore.Chips.Amd`, plan decision 43) |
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

**ANSWERED 2026-12-27: no test data in the code repository; the documents are decided later. Plan decisions 31 and 32.**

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

**ANSWERED 2026-12-27: the five files stay out of the build.** Plan section 9, decision 25.

The old test set `Emulated.Tests/ND110` compares the emulator with a second program, the "ND110
remote debugger", over a connection. With that program not running, the test run sat idle (5
seconds of CPU time in 8 minutes) and Claude stopped it. No old numbers exist for this set.

**The choices.**
1. **Ronny says how that program is started; Claude then measures the old numbers** (Recommended).
2. Leave the ND-110 set out of the move until later.

### Question 9 - known open faults in the old line code came along unchanged

**ANSWERED 2026-12-27: one row each in `src/BUGS.md`, fixed later. Plan decision 30.**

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

**Added with hand edit 032 (the CPU's half is in).** The ND-100 CPU asks "is there a break
point here" on every virtual memory read, fetch and write and on every change of interrupt
level. In the old code the answer came from a list in the old CPU base class. Here the CPU
asks whoever is attached to it and pauses on a yes
(`src/CPU/RetroCore.CPU.ND100/src/CpuND100.DataBreakpoints.cs`). Nobody is attached yet: that
is part of the new debugger link of this question. Until it is written, break points on ND-100
memory and on interrupt level cannot be set. (`src/BUGS.md` already says that in the old
program every memory watch point was accepted and never fired.) The debugger of this
repository has watch points on virtual addresses, but no CPU reports to them yet and it has no
break point on interrupt level; how the ND-100 joins them is to be designed with the link.

**Added 2026-12-27, after reading this repository's debugger.** It shows two views for every
machine - the registers and the memory spaces - and has no way for a machine to add views of
its own (`src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`, the method that
lists the views, about line 1540). So choice 1 is more than a rewrite of the ND-100 file: the
shared debugger first needs a small, new way for a machine to hand in extra views (interrupt
levels, terminals, HDLC lines). That is a change in a part every machine uses, so Claude has
not started it. Wanted from Ronny: yes or no to adding that to the shared debugger.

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

**ANSWERED 2026-12-27: keep for now; rework later. Plan decision 33.**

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

**ANSWERED 2026-12-27: add when the branch is brought into main. Plan decision 34.**

`src/RetroCore.slnx` is shared with the other session's work, so Claude did not add the ND
package to it. It is built by naming its project file.

**The choices.** 1. **Add it when the package compiles** (Recommended). 2. Add it now (the whole
solution then fails to build until the package compiles).

### Question 16 - things outside this repository that still use the old microcode CPU names

**ANSWERED 2026-12-27: Claude updates the skill text. Plan decision 46.**

Not changed, only listed: the Claude skill `nd5000-microcode` (it names `CpuND5000` and the old
folder), and the old repository's file `Nuget/MOVED-TO-RETROCORE.json`.

**The choices.** 1. **Claude updates the skill text; the old repository stays untouched**
(Recommended). 2. Leave both.

### Question 19 - the ND tests build the old memory class themselves

**ANSWERED 2026-12-27**, in Ronny's words: "tests are of courser refactred to fit the new apis. dont be stupid!! be an architect!! anlayse , fixe". Plan section 9, decision 21. In work.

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

**This now blocks the plan's first test set (2026-12-27).** The memory class was built the way of choice 1 (it holds a standard bus). What is not done is the rule for the tests: 12 ND-100 instruction test files are held back by this one set-up line alone (19 places in 16 files), and four tests in `ZZRtcPoll` fail on a second form of the same thing (`((ISystemBus)m.mem)`, the memory object taken as a bus; with choice 1 a second rule turns it into `m.mem.Bus`). Claude has not applied either rule, because they change test files.

**A third form of the same thing (found with the card test project):** the tests read and write the CPU's stop state through the registers (`cpu.regs.stopMode`, 37 places in 10 test files). In this repository the stop state is on the CPU, and the source was fitted by hand to that. For the tests it needs either a rule that rewrites those places, or the old member put back on the ND registers classes. 7 Octobus card test files wait for this together with the set-up line.

### Question 20 - break points on a virtual address, and on a change of interrupt level

**ANSWERED 2026-12-27: implement ALL functionality of the old ND-100 debugger. Plan decision 35.**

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

### Question 21 - the old I/O port object on the ND-100 CPU

**ANSWERED 2026-12-27: leave unchanged for now. Plan decision 36.**

**What it is about.** The old CPU has an object for I/O ports that raises events ("somebody
reads port N", "somebody writes port N"). Read in the code on 2026-12-27:

- The I/O instructions themselves (IOX, IOXT) do NOT use it. They already go through the bus,
  the way this repository does I/O.
- The operator's communication (the built-in monitor: its boot loaders for disc and floppy, its
  port examine command, and its console when no console handler is set) DOES use it.
- Nothing in the machine or the cards listens to those events. Only two tests do
  (`ND100CX_Tests.cs` and `ND100_PIC_IRQ.cs`), to play the part of a device.

So in the copied code, I/O from the operator's communication reaches no card. Claude has not
checked whether the old machine had a listener in a file that was not copied.

**Where.** `src/CPU/RetroCore.CPU.ND100/src/OldFramework/CPU/IOPorts.cs` (the object);
`src/CPU/RetroCore.CPU.ND100/src/OpCom.cs`, lines 1439 to 1511, 1744 to 1750, 2065 to 2072 and
2480 to 2512 (the users).

**Choices.**

1. **Leave it as it is tonight (Claude's recommendation, and what is done).** The object stays,
   the two tests can hook it, nothing changes in behaviour. Ronny says later whether the
   operator's communication should do its I/O through the bus.
2. **The operator's communication does its I/O through the bus.** Its boot loaders would then
   reach the real cards. That is a change in behaviour that no old test covers, and the two
   tests that hook the object would need a device on the bus instead (test code changes).

### Question 22 - the lock for "test and set" on shared memory

**ANSWERED 2026-12-27: keep in the shared RAM class. Plan decision 37.**

**What it is about.** The ND-100 instructions TSET and TSETP, the ND-500 CPU's test-and-set and
the ND-5000 stations all take ONE lock for the whole process, so that a read-then-write of a
lock cell cannot be cut in two by another thread (measured 12 October 2026 with four ND-5000
CPUs, per the comment in the code). In the old repository that lock was a member of the common
RAM class. The RAM class of this repository does not have it.

**Where.** `src/CPU/RetroCore.CPU.ND100/src/Instructions.ByteInstruction.cs` line 763 and
`Instructions.ND110Specific.cs` line 1175 (ND-100); `src/Buses/RetroCore.Buses.NDBus/src/MpmWindow.cs`
line 232; `src/CPU/RetroCore.CPU.ND500/src/CpuND500.Memory.cs` lines 659 and 662.

**Choices.**

1. **A small lock class owned by the Norsk Data code (Claude's recommendation).** One static
   lock object in the ND package; the copy tool's rule table points the five places at it. The
   shared RAM class is not touched. Cost: the lock no longer "belongs to the memory", as the
   old comment says it should; it belongs to the ND code.
2. **Add the lock to this repository's RAM class.** Same shape as before. Cost: a thread lock
   in a core class that every machine uses, for the sake of one machine family.

**Looked at again, and choice 2 built (hand edit 029; yes or no wanted).** Choice 1 does not
hold. The lock is only half of it: the code also needs a call on the RAM object that stores a
byte and hands back the old one in one step. The tracing RAM (the RAM that records every access
to the memory shared with the ND-500) replaces that call with its own, and five lines of the
old ND-500 tests call it and the lock on a plain RAM object. With choice 1 those tests would
have to be changed, or the trace would lose the test-and-set stores. So Claude added the two
members to this repository's RAM class, word for word from the old one, with four tests of
their own; the 153 tests of the shared bus pass. Cost as written under choice 2. No machine
takes the lock unless it runs a test-and-set. If Ronny says no, the 41 lines come out again
and the ND code needs its own RAM class.

### Question 23 - the ND-100 call stack helper that nothing uses

**What it is about.** `CpuND100CallStackTracker` is a class that works out "this instruction
is a call" (JPL) and "this is a return" (a jump to the address in the L register) for the
debugger's call stack. It is built on an old base class that does not exist here, and nothing
in the copied code makes one. In this repository a CPU tells the debugger about calls and
returns from inside the instruction ("call from here to there, return address this").

**Where.** `src/CPU/RetroCore.CPU.ND100/src/CpuND100CallStackTracker.cs` (110 lines, 10 of the
errors). The instructions are in `Instructions.SequencingInstructions.cs` (JMP, JPL).

**Choices.**

1. **Move its two rules into the JPL and JMP instructions and take the file out (Claude's
   recommendation).** JPL reports a call; a JMP whose target equals the L register reports a
   return. The file's comments go with the rules. Cost: a 110-line file is removed (that is why
   Claude asks first); two short additions in the instruction code.
2. **Take the file out and add nothing.** No call stack for the ND-100 in the debugger until
   later. Cost: a missing debugger feature, noted in `src/BUGS.md`.
3. **Keep the file and give it a base class.** That base would be a copy of the old tracker,
   a second way of doing call stacks beside the one this repository has. Cost: two ways for
   one job.

### Question 24 - the clock card waits on the PC's own clock

**ANSWERED 2026-12-27: both ways of timing stay. Plan decision 38.**

**What it is about.** The ND-100's real-time clock card gives a pulse every 20 ms. The old card
has two ways to time it. One counts emulated ticks (10 150 ticks = 20 ms); the old tests use
it. The other, the default outside tests, looks at the PC's stopwatch and gives the pulse when
20 ms of real time have passed, with counters for late and lost pulses and a report. A rule of
this repository says nothing inside a machine reads the PC's clock: the program that shows the
machine keeps it at real speed, from the scheduler's clock.

**Where.** `src/Buses/RetroCore.Buses.NDBus/src/NDBusRTC.cs`: the stopwatch at line 184, the
switch `WallClockPacing` at line 346 (default: on), the wait in `Clock()` from line 458, the
report at line 301.

**Choices.**

1. **The machine here always uses tick counting; the stopwatch code stays in the file, switched
   off (Claude's recommendation for now).** Nothing is removed, the card behaves as in the old
   tests, and real speed comes from the host program. Cost: dead code in the card until Ronny
   decides; SINTRAN's clock then follows emulated time, so it runs fast when the machine runs
   faster than a real ND-100.
2. **Take the stopwatch way out of the card.** Clean, but it removes about 150 lines and a
   report Ronny may use. Claude does not do this without a yes.
3. **Keep the stopwatch way as the default.** SINTRAN's clock follows the wall clock at any
   emulation speed, as today. Cost: it breaks the rule above, and a run is not repeatable.

### Question 25 - the ND SCSI card was written against a newer SCSI base than this repository has

**What it is about.** The ND-100's SCSI disc card and its Tandberg tape drive use the SCSI
device classes of the old repository's main code. This repository's SCSI package came from an
older copy of those classes and has since been changed here. The two have drifted apart in both
directions. Measured 2026-12-27, lines that differ between the old file and the file here:
`SCSIDevice` 205, `SCSIFullDevice` 358, `SCSIHDD` 798, `SCSIHDDMicropolis` 269, `SCSIBus` 239.
The old side last changed on 1 November 2026 (the Tandberg streamer on a SIMH tape image).

The ND code needs four things the package here does not have (9 of the 474 errors):
a switch for a SCSI trace (`ScsiTrace`), a way for a drive to end a data phase early
(`scsi_end_data_phase`, used by the tape when it hits a file mark), a call a drive gets when
the SCSI bus is reset (`scsi_bus_reset`), and `Dispose` on the Micropolis disc.

**Where.** ND side: `src/Buses/RetroCore.Buses.NDBus/src/NDBusDiscControllerSCSI.cs` lines 213,
214, 818; `src/Buses/RetroCore.Buses.NDBus/src/SCSI/SCSITapeTandbergTDC3600.cs` lines 695, 758,
769, 804, 820, 1915. Package side: `src/Buses/RetroCore.Buses.SCSI/src/` and
`src/Devices/RetroCore.Devices.SCSI/src/`. Old: `Emulated.HW/Common/SCSI/`.

**Choices.**

1. **Bring the four missing things from the old code into the SCSI package here, each with its
   old comments and a test (Claude's recommendation).** Small, additive, and every other machine
   that uses the package keeps what it has. Cost: a change in a shared package that the PC, Sun
   and Mac machines also use; its tests must stay green. Claude has not yet checked whether the
   four fit the changed state machine here without more changes.
2. **Compare the two SCSI code lines in full and merge them.** Finds everything that drifted,
   not only the four. Cost: a job of its own, about 1 900 differing lines to read.
3. **Leave the SCSI card and the tape red tonight.** Entry in `src/BUGS.md`; the machine can be
   built without them. Cost: no SCSI disc on the ND-100 here until it is done.

### Question 26 - how a card's own memory sits on the bus

**ANSWERED 2026-12-27: keep as built. Plan decision 39.**

**What it is about.** Three kinds of card carry memory that the ND-100 sees as part of its own
physical memory: the Ethernet II card (512 KB), the ND-500 interface and the octobus card (the
memory shared with the ND-500 / ND-5000). In the old code the memory class asked these cards
first and main RAM last, so a card's memory covers main RAM where the two overlap. The shipped
Ethernet set-ups do overlap (4 MB RAM, card window at 2 MB). In this repository's bus, RAM is
asked first.

**Where.** Old: `src/Machines/NorskData/RetroCore.Machines.ND100/src/ND100Memory.cs`, method
`FindMemoryBank` (line 357) and the two access methods (lines 478 and 559).

**Choices.**

1. **The ND-100 memory class keeps its list of card windows and is the bus's intercept - the
   hook the bus asks before RAM (built as hand edit 019, recommended).** The intercept only
   covers reading and writing. The CPU's two other questions (is there memory here, what kind
   is it) therefore go to the memory class through a small interface of the CPU package, not
   to the bus. Same order as the old code,
   main RAM untouched, nothing new in the shared bus, and the code that runs on every access to
   the octobus window stays where it is, unchanged. Cost: while a card with a window is plugged in,
   every memory access first asks that object (as in the old code); machines without such a
   card pay one test.
2. **Cut a hole in main RAM where a card's window lies and put the card there as an ordinary
   memory device.** RAM stays on the bus's fastest path. Cost: RAM has to be split and copied
   when a card is plugged in, and the bytes under the window are gone, which the old code did
   not do.
3. **Give the shared bus a new word: a memory device that is asked before RAM, also for "is
   there memory" and "what kind".** Cleanest to read, and the CPU could then ask the bus for
   everything. Cost: a change in the bus every machine uses, with tests of its own.

### Question 27 - how the cards' interrupt bits reach the CPU now that the scheduler calls the cards

**ANSWERED 2026-12-27: keep as built. Plan decision 40.**

**What it is about.** Ronny's point of 2026-12-27: the old ND-100 loop called every card after
each instruction and got back the OR of all cards' interrupt bits, which it gave to the CPU.
The scheduler's call returns nothing, so the bits need another way in. The full analysis is in
the plan, section 7.9, "The cards' interrupt lines into the CPU".

**Where.** `src/Buses/RetroCore.Buses.NDBus/src/NDBusInterruptLines.cs` (new),
`src/Buses/RetroCore.Buses.NDBus/src/NDBusDeviceBase.cs` (the `InterruptBits` property),
`src/CPU/RetroCore.CPU.ND100/src/CpuND100.InterruptLines.cs` (new).

**Choices.**

1. **The cards say when a bit changes; one ND-bus object keeps the OR; the CPU takes the lines
   into its pending-interrupt register at the start of every instruction (built, Claude's
   recommendation).** Same behaviour as before on the three points that matter: a card holds
   its line until IDENT, a raised line is seen by the next instruction, and the level check is
   forced on every instruction. No loop over the cards per instruction. Cost: the card base
   class's bits property now raises an event; not proven until the card and boot tests run.
2. **A small scheduled device, registered last, loops over all cards every tick and calls the
   CPU.** The old loop, moved. Cost: must always be last in the tick (a card plugged in later
   breaks that unless it is registered again), and it walks all cards on every instruction.
3. **Something else Ronny has in mind.** Say what, and Claude reworks it; the change is three
   small files.

### Question 28 - old-framework code that came along and has no real user

**ANSWERED 2026-12-27: nothing taken out during the move; decided in the later rework. Plan decision 41.**

**What it is about.** Ronny, 2026-12-27: much of what sits in the old-framework folder is not
in use, do not port it. The folder holds code from the old repository's shared framework that
the copied Norsk Data code names: 19 files, about 3 600 lines. Measured the same day by
switching eleven of the files off in a trial compile (and on again) and reading which names
the compiler then asked for, and from where.

**Where.** `src/CPU/RetroCore.CPU.ND100/src/OldFramework/`.

| File (lines) | Who needs it | Claude's proposal |
|---|---|---|
| `CPU/BasicBlock.cs` (168) | nobody outside the folder | take out |
| `CPU/AnalysisResult.cs` (418) | one list of number bases, used only by the two decoders below; the other 12 types by nobody | take out with the decoders |
| `CPU/IInstructionDecoder.cs` (131), `CPU/ArchitectureMetadataAttribute.cs` (215) | only `ND100InstructionDecoder.cs` (103 lines, ND-100 CPU folder) and `ND500InstructionDecoder.cs`. These two fed the old debugger's code analyser, which is not copied. The ND-100 one has no user at all; the ND-500 one is used by one test (`TestNC_AnalyzeExecution.cs`, two places) | take out together with the two decoders; that one ND-500 test then has nothing to test and goes too - Ronny's call |
| `CPU/DisassembleInfo.cs` (95) | one method of the ND-100 CPU (`CpuND100.Disassemble`, line 679) | keep until the disassembler part is fitted, then decide |
| `Chips/ChipMetadata.cs` (280), `Chips/IDebugChip.cs` (176) | only the Ethernet chip (`Am2990Lance.cs`): 31 attribute lines and one interface | decide with the Ethernet card (question 11) |
| `Chips/ChipsAttributes.cs` (78) | one attribute line on the ND-500 CPU and one on the Ethernet chip | replace by this repository's own chip description when those two are fitted |
| `Machine/MemoryType.cs` (50) - **added by Claude in hand edit 019** | only the first argument of three `LoadRom` methods (ND-100 memory class, two Ethernet memory classes). Nothing calls any of the three | take out the list and the three uncalled methods. Claude should not have added a 50-line list for this; it stays only until Ronny says yes, because taking out the methods is removing copied code |
| `Machine/MachineEnvironment.cs` (36) - added by Claude in hand edit 019 | 12 places in ND code, 138 in ND tests | keep |
| `UShortExtensions.cs` (63) | 29 places | keep |
| `Machine/ConsoleBreakLine.cs` (292), `Machine/ConnectionManager.cs` (1 247), `Machine/IStreamDevice.cs`, `Machine/ICharacterDevice.cs` | the terminal lines and the machine (plan 7.4: comes along unchanged) | keep |
| `CPU/IOPorts.cs` (120) | question 21 | as question 21 |
| `CPU/SymbolType.cs` (73), `CPU/DataMemoryWidth.cs` (27) | ND-500 loader and a test; 7 places | keep |

**Choices.**

1. **Take out what has no user: the two decoders and the four files that only they need
   (about 1 035 lines), and the uncalled `LoadRom` methods with their list (Claude's
   recommendation).** Cost: one ND-500 test class about the old code analyser goes with it.
2. **Take out only what nothing at all uses** (`BasicBlock.cs`, the ND-100 decoder, the uncalled
   methods and their list). Keeps the ND-500 decoder and its test. Cost: about 760 lines of the
   old analyser framework stay for one test.
3. **Leave everything.** Cost: dead code in a new package.

Until Ronny answers, nothing is taken out, and **no further old-framework type is copied
unless the compiler shows a real user for it**; each one is named here with its users.

### Question 29 - changing CPU type or memory size after the machine is made

**What it is about.** The old ND-100 machine could be told "be an ND-110 with 4 MB" after it
was made: it threw away its memory object, all cards and its CPU, and made new ones. The copied
tests do this in 26 places (and set a value first in 102 places). In this repository a machine
gets its bus and its CPU when it is made and keeps them for life (read in
`src/Core/RetroCore.Machines.Base/src/MachineBase.cs`: both are set once in the constructor).
Also read: the standard bus has no way to take a 16-bit I/O card off again
(`src/Core/RetroCore.SystemBus/src/IOPortMapper16.cs` has install and find, no remove).

**Where.** `src/Machines/NorskData/RetroCore.Machines.ND100/src/ND100Machine.cs`, the method
that applies a changed CPU set-up (line 2600).

**Choices.**

1. **Rebuild in place (Claude's recommendation).** The bus and the CPU object stay. The bus
   gets one new word, "take all 16-bit I/O cards off", with a test. The memory class takes its
   cards off, puts new main memory in and plugs new cards. The CPU gets a method "become this
   type" that holds what its constructor does today. Cost: anything the CPU remembers from
   before the change must be cleared by that method, or it stays; this needs its own tests.
   No test is edited.
2. **Let the machine base swap bus and CPU.** Cost: a change to the base class every machine
   in the repository uses.
3. **CPU type and memory size only when the machine is made.** Cost: the 26 test places that
   change them afterwards no longer fit, and tests may not be edited.

**Looked at again the same day, before building.** The ND-100 CPU class has at least 40 fields
of its own (counted in its 11 files), on top of what the shared CPU base class keeps (break
points, counters, stop mode). The old code got all of them fresh by making a new CPU. A "become
this type" method must bring every one back to its start value; one missed field is a silent
difference that no test is aimed at. So choice 1 is less safe than it first read, and choice 2
is the only one that does exactly what the old machine did. Choice 2 changes the shared base
class, which is not Claude's to change without Ronny.

**Claude builds neither until Ronny answers.** Until then the method that applies a changed
CPU set-up does not compile (6 errors), and Claude works on the other parts.

### Question 30 - who names the interrupt vector for the Ethernet card's 68000

**What it is about.** The Ethernet II card has a 68000 CPU of its own. When a 68000 takes an
interrupt it asks the hardware "who is it?" (the interrupt acknowledge cycle), and the hardware
answers at that moment: a vector number from the timer chip (MFP 68901), "use the standard
vector for this level", or "nobody" (spurious). The old 68000 emulator called the card at that
moment, and the card answers in seven small methods
(`src/Buses/RetroCore.Buses.NDBus/src/NDBusEthernetII.cs`, lines 746 to 960).

This repository's 68000 emulator works the other way round (read in
`src/CPU/RetroCore.CPU.MC68K/src/MC68KCpu.cs`, lines 390 to 472): the hardware writes the level
and the vector into the CPU **before** the interrupt is taken, and is only told afterwards that
it was taken. The Atari ST machine here does it that way: it asks its timer chip for the vector
in advance. There is no "nobody answered" case.

This replaces what question 11 said ("the new emulator does have the same things"): for the
interrupt acknowledge it does not.

**Choices.**

1. **Give this repository's 68000 a call at the moment of acknowledge (Claude's
   recommendation).** One new, optional hook on the 68000 emulator, with tests; machines that
   do not use it run as today. The card's seven methods stay as they are. Cost: a change in the
   68000 package that every 68000 machine shares.
2. **Do it the way the Atari ST machine here does:** the card works out the vector in advance,
   each time a request changes. Cost: the vector is fixed when the request is made, not when it
   is taken; if a more urgent timer-chip source turns up in between, the real chip would answer
   with that one. The seven methods are rewritten, and the "nobody" answer goes.

3. **Found 2026-12-27, and now Claude's recommendation: the card asks itself at the right
   moment.** The card decides when its 68000 runs the next instruction. Just before that, the
   card's own priority logic sees that an interrupt is due, asks its seven methods "who is
   it?" - the same moment as in the old code - and hands level and vector to the 68000, which
   takes the interrupt in that same step. The seven methods stay as they are, "nobody" still
   works, and nothing in the shared 68000 changes. Cost: none found; the priority logic that
   the old 68000 emulator had inside it now lives with the card (plan 7.10). **Built as hand
   edit 040; yes or no wanted.** It compiles; no test has run.

Choices 1 and 2 are not built.

### Finding (no decision needed) - the ND-500 time call always gave 0 in the old code

The SINTRAN time call for ND-500 programs (monitor call 11) works out the time from the CPU's
count of executed instructions (`src/CPU/RetroCore.CPU.ND500/src/Sintran/MON_11_TIME.cs`, line 54).
In the old repository nothing ever added to that count for the ND-500 (searched the whole old
hardware tree for a write to it: the ARM, PDP-11 and 8080 CPUs write it, the ND-500 does not).
So the call returned 0 there. The line is moved as it is and now reads the count on the CPU
class. The ND-500 instruction loop is now fitted (hand edit 027) and still does not count
executed instructions, so the call still returns 0 here: nothing is changed on the way. Making
it count is one line (the loop would report an executed instruction instead of a clock cycle);
it then gives a rising time, which is what the code was written to do. That is Ronny's to say.

### Question 31 - the ND-500 trace lines (built; yes or no wanted)

**ANSWERED 2026-12-27: keep the old ND-500 trace lines. Plan decision 42.**

**What it is about.** The old ND-500 CPU wrote its own trace: for every instruction one line
with address, bytes, instruction and the registers I1 to I4, flags, B, L and R, further lines
for the rest of a long instruction's bytes, and a line with the registers the instruction
changed. It wrote these to the log itself and put a shortened text into the old trace ring
(the list of the last instructions that the debugger shows). In this repository a CPU hands
out a "tracer" object; the base class calls it before and after each instruction and stores
the one text it writes in the log, the trace file and the ring. The standard tracer here
writes one line with the registers a CPU has marked for tracing; the ND CPUs mark none.

**Where.** `src/CPU/RetroCore.CPU.ND500/src/CpuND500.Trace.cs` (the old code, kept) and
`src/CPU/RetroCore.CPU.ND500/src/CpuND500.Tracer.cs` (new, 60 lines).

**What Claude built (hand edit 028).** A tracer for the ND-500 that calls the old trace code,
so the lines look as before. Two things differ from the old repository:

- the text in the ring and the trace file now also holds the lines with the further
  instruction bytes (before: log only);
- a trace is made only when a tracer is attached and switched on (the debugger does that).
  Before, switching the log to the instruction level was enough. The ND-100 is the same since
  hand edit 009.

**Choices.**

1. **Keep it as built (Claude's recommendation).** The ND-500 trace reads as people and
   scripts know it.
2. **Use the standard tracer.** The ND-500 registers get marked for tracing and the old trace
   code (about 250 lines in `CpuND500.Trace.cs`) goes out. One line per instruction, same look
   as every other CPU here, no "what changed" line. Claude does not take those lines out
   without Ronny saying so.

### Question 32 - ND-500 program symbols and the debugger

**What it is about.** When the ND-500 loads a program it keeps the program's names (labels)
in a list: address, name, what kind of name (code, data, ...) and a mark for names the program
uses but does not define ("unresolved"). The ND-500 disassembler prints these in its listing.
In the old repository that list was part of the CPU base class. The CPU base class here has a
"symbol provider" instead - the one place the debugger, the trace and the listing ask for
names - and it has neither that kind of name nor the "unresolved" mark.

**Where.** `src/CPU/RetroCore.CPU.ND500/src/CpuND500.Symbols.cs` (new; the old list, word for
word), filled from `CpuND500.Loader.cs` line 1383, read in `DisAssembler.cs` lines 189 and 198.

**What Claude built (hand edit 030).** The old list, kept inside the ND-500 CPU, so the ND-500
listing reads as before. The debugger of this repository does not see these names.

**Choices.**

1. **Leave it so until the ND-500 is fitted (Claude's recommendation for now).** The ND-500 is
   only made to compile in this round.
2. **Also hand every loaded name to the symbol provider.** The debugger then shows ND-500
   names in the call stack and at break points. Cost: one name per address there, so two
   names on one address and the "unresolved" mark stay in the ND-500's own list; and the
   ND-500 can have two programs at the same address in different domains, which the symbol
   provider cannot tell apart. To be designed when the ND-500 is fitted.

### Question 33 - what the ND-100's operator console sends to the host (built; yes or no wanted)

**ANSWERED 2026-12-27: keep it as built (letters as UTF-8).** Plan section 9, decision 26.

**What it is about.** In the old program the machine owned a text screen of its own and wrote
the operator console's characters onto it. Before a character reached that screen the machine
took off the parity bit and changed the seven-bit national positions into the real letter
(with the Norwegian set, the code for `{` becomes `ae` as one letter, and so on). This
repository has no screen inside a machine. A machine hands out a "console port" - a stream of
bytes in each direction - and the host program puts a terminal window, a terminal program or
a network line on it.

**Where.** `src/Machines/NorskData/RetroCore.Machines.ND100/src/Console/Nd100OperatorConsole.cs`
(new) and `src/Machines/NorskData/RetroCore.Machines.ND100/src/ND100Machine.cs`, method
`ConsoleOutput` (about line 2761), where the character is prepared.

**What Claude built (hand edit 033).** The port sends what the old screen got: no parity bit,
national letters already changed, each character as UTF-8 (one byte, except the national
letters, which are two). Keys go the other way through the method the old window keyboard
used, so they get the parity bit SINTRAN wants.

**Choices.**

1. **Keep it as built (Claude's recommendation).** The setting for the national character set
   keeps working as before. Cost: a terminal window on the port must read UTF-8; Claude has
   not checked that the terminal windows of this repository do.
2. **Send the raw seven-bit characters, as a real terminal cable carries them.** The terminal
   on the port (RetroTerm, a Tandberg terminal emulation) then picks the national set itself,
   as a real terminal did. Cost: the machine's own national-set setting no longer does
   anything for the console, and a plain terminal shows `{` where the letter should be.

### Question 34 - two models of the LANCE Ethernet chip and of its neighbours on the card

**ANSWERED 2026-12-27: one chip model with all functionality, defaults that work for the Sun machines. Plan decision 43. DONE: the card runs on the shared chip, the copied model is gone.**

**What it is about.** The Ethernet II card uses three chips: its own 68000, a timer chip
(68901) and the LANCE Ethernet chip (Am7990). This repository already has all three. For the
68000 and the timer chip the card now uses this repository's (the timer chip turned out to
be the same model under other method names). For the LANCE it does not: the old program had
its own LANCE model, which came along in the copy
(`src/Buses/RetroCore.Buses.NDBus/src/Chips/Am7990/Am2990Lance.cs`, 1 967 lines), and this
repository has another one (`src/Chips/RetroCore.Chips.Amd/src/Am7990Lance.cs`, 1 850
lines). The two are not the same code: the copied one has a switch for the 68000's byte
order and reports received frames to the card, which the card uses; this repository's has
neither under those names.

**Choices.**

1. **Keep the copied LANCE model for the Ethernet II card (as it is now; Claude's
   recommendation for the move).** The card's own tests were written against it. Cost: two
   models of one chip in the repository until somebody joins them.
2. **Move the card to this repository's LANCE model and drop the copied one.** One model.
   Cost: the card's use of the chip is rewritten, the missing parts are added to the shared
   chip (with tests), and the card's tests have to be shown green again on the other model.

**A finding on the way (no choice).** The card sets the timer chip's clock to 3.125 MHz with a
call whose comment says this fixed timers that ran 18 % fast. In the old code the method that
call reaches (`SetTimerClock`) had an empty body, so the call changed nothing: the timers
count one step each time the card clocks the chip. The call is gone in the move (hand edit
036), the comment is kept. Whether the timers run at the right rate is to be measured once
the card's tests run.

### Question 35 - the Ethernet card's stand-alone test machine

**What it is about.** The old program had a small machine of its own for trying the Ethernet
II card alone: a 68000, 512 KB of memory and the card's chips, with a window of its own. It
came along in the copy: `src/Buses/RetroCore.Buses.NDBus/src/EthernetII/Machine/NDEthernetMachine.cs`
(86 lines) and `NDEthernetMemory.cs` beside it (167 lines). In the old repository the only
thing that names it is the old debugger's list of machines. Nothing in the moved code or its
tests uses it. It is written against the old machine base class and does not compile (24 of
the errors).

**Choices.**

1. **Leave these two files out of the move; they stay in the old repository (Claude's
   recommendation).** Cost: no stand-alone machine for the card here. The card itself and its
   tests are not touched.
2. **Rebuild it as a machine of this repository** (machine builder, scheduler, console port).
   Cost: a new small machine written and tested for something nothing uses today.

Claude has not removed the files; they stay as copied until Ronny answers.

### Question 36 - a condition and a hit count on a break point on memory

**ANSWERED 2026-12-27: answered by decision 35 (all functionality of the old ND-100 debugger): built in the shared debugger.**

**What it is about.** A break point on memory stops the machine when a program reads or writes one
address. In the old repository such a break point could also carry a condition ("stop only if ...")
and a hit count ("stop the fifth time"). The shared debugger of this repository takes both fields
in the request for a break point on memory, and does nothing with them: it stops on every access.
This is so for every machine, not only the ND-100. For break points on an instruction
address the shared debugger does pass both on (read in the code, lines 955 and 1275; not run).

**Where.** `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs`,
the method that sets break points on memory (`HandleSetDataBreakpoints`). The old code:
`E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\CPU\BreakpointManager.cs`, line 728 and on.

**Choices.**

1. **Claude adds condition and hit count to break points on memory in the shared debugger
   (recommended).** All machines get them. Cost: the condition language of the shared debugger has
   to be read first, and tests written; about half a day. Until then the ND-100 has less than it
   had.
2. **Leave it.** A break point on memory stops on every access. Cost: on a busy address (a SINTRAN
   table) the machine stops thousands of times and the condition has to be checked by eye.
3. **Refuse them loudly.** The debugger answers "not verified: a condition on a memory break point
   is not built" instead of quietly ignoring it. Small. Can be done together with 1 or 2.

**Recommendation.** 1, and 3 at once until 1 is done. Nothing was changed here yet: today the
fields are ignored without a word, as before the move.

### Question 37 - the clock of the Ethernet card's own 68000

**ANSWERED 2026-12-27: real clock as its own job after the move. Plan decision 44.**

**What it is about.** The Ethernet II card has its own 68000 processor that runs the card's firmware. In the old code this processor ran one whole instruction each time the ND-100 side clocked the card: the old 68000 emulator had a clock count on one instruction only (NOP: 4 clocks) and none on any other. A real 68000 needs 4 to over 100 clocks per instruction, and this repository's 68000 counts them. The card's tests are written against the old behaviour: they give the firmware 2 million clock calls to start, and with real counts its memory size loop alone needs about 2.9 million.

**Where.** `E:\Dev\RCL\RetroCore\src\Buses\RetroCore.Buses.NDBus\src\EthernetII\Cpu68K.cs`, method `ExecuteOneClockCycle` (line 75 and on). Old: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Motorola\CPU\MC68K\Cpu68K.cs` lines 757 to 767 and `Instructionset.cs` line 342 (the one count).

**What Claude did.** Put the old counts back (hand edit 052), because the job says nothing is improved on the way and each test set must reach its old numbers. The card tests are at 197 of 197 again.

**Choices.**

1. **Leave it as the old code had it until the move is done, then give the card's 68000 its real clock as its own job (Claude's recommendation).** That job needs: the crystal and divider from the card's schematic, the card registered in the scheduler at that rate, and the clock budgets in the card tests changed (how many tests is not counted). Cost now: none. Cost of leaving it: the firmware runs faster against the ND-100 than on the real card (how much is not measured, because the rate the ND-100 side clocks the card at has not been compared with a real clock).
2. Do it now. Cost: test files are changed (budgets), which the job forbids without Ronny's word, and the schematic has to be read first.

### Question 38 - data files and one package that the copied tests need

**ANSWERED 2026-12-27: choice 1.** Plan section 9, decision 22. In work.

**What it is about.** The old test project copied data files beside its tests. The move tool copies code files only, so four tests fail on a missing file, and one test file is not in the build because it needs a measuring package (BenchmarkDotNet) that this repository does not use.

| File (old repository, under `Emulated.Tests`) | Size | Used by |
|---|---|---|
| `ND100\console-lines.tsv` - a table of console lines and what kind each is | 14 KB | 1 red test |
| `ND100\TestData\km-test-loopback-host-frames.pcap` - captured network frames | 42 KB | 1 red test |
| `ND110\Vectors\*.vec` - 29 files of instruction test vectors | 564 KB | the ND-110 files that are not in the build yet |
| `ND100\TestData\Nd-210523I01-XX-01D.img` - a floppy image | 1.2 MB | boot tests |
| the ND-5000 microcode image and its label file (`MICRO-5800-B30.DATA`, `.LABE`) | not measured | 2 red tests |

**Choices.**

1. **The three kinds of small test data (table, captured frames, vectors) are copied into the test folder by the move tool; the floppy image and the microcode image come from the media repository, as Ronny decided for programs, disks and microcode (plan section 9, points 4 and 5); the measuring file stays out of the build and is listed in `src/BUGS.md` (Claude's recommendation).** Cost: about 620 KB of test data in this repository; the two microcode tests and the boot tests stay red until the media files are wired.
2. Everything from the media repository. Cost: five red tests until that is wired; small text tables live far from the tests that check them.
3. Everything copied into the test folder. Cost: a floppy image and a microcode image in this repository, against the earlier decision.

### Question 39 - ANSWERED 2026-12-27 ("analyse, do the right thing"): done, plan section 9, decision 23

### Question 40 - three copied test files that need a small choice each

**ANSWERED 2026-12-27: all three as proposed.** Plan section 9, decision 24. In work.

Found by putting each file into the build and reading the compiler's messages (2026-12-27). None is changed.

**a) The card manager tests want the list of card names as an array.** `E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\tests\ND100\ND100_DeviceManagerTests.cs`, lines 727, 747, 767, 787, 1410 and more (14 places): `string[] ids = machine.GetControllerIds();` and then `ids.Length`. In the old repository the machine base gave an array. This repository's machine base (`E:\Dev\RCL\RetroCore\src\Core\RetroCore.Machines.Base\src\MachineBase.cs`, line 2044) gives a read-only list, and every other machine here uses that.

1. **A rule in the move tool for this one file: the variable becomes a read-only list and `.Length` becomes `.Count` (Claude's recommendation).** Cost: the tool changes a test file; the test still checks the same thing.
2. Change the shared machine base to give an array. Cost: a change for every machine in the repository, for one test file.

**b) The floppy start test needs RetroIO's Norsk Data file system package.** `E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\tests\ND100\Nd100FlomonAutostartTests.cs`, lines 32, 33, 80-114. The test builds its floppy with the package `RetroIO.Storage.Ndfs`. The old test project took it from RetroIO's local package folder (version `0.1.0-local.*`). This repository names no RetroIO package and no such package folder today.

1. **Leave the file out until RetroIO's packages are published where this repository's build can fetch them (Claude's recommendation).** Cost: one test file (floppy start of the ND-100) stays out.
2. Add RetroIO's local package folder to this repository's package sources. Cost: the build then works only on a machine that has that folder.

**c) The console parity test looks into the old console window.** `E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\tests\ND100\Nd100ConsoleParityTests.cs`, lines 48-82. It calls the old machine's own terminal window (`InitiateTerminalGUI`, `consoleDisplay`) and reads the window's character buffer (`consoleBuffer`, `consoleWidth`, `consoleHeight`). The rebuilt ND-100 has no window of its own: its console is a port the host attaches a terminal to (question 33).

1. **Decide together with question 33 (Claude's recommendation):** when the console port's shape is settled, the test is rewritten once to read what the port sent. Cost: the file stays out until then.
2. Bring the old terminal window members back on the machine for this test. Cost: old window code in the new machine, against decision 12.

### Question 41 - how the debugger reads an address a client types, where the old ND debugger and the shared debugger differ

**ANSWERED 2026-12-27: choice 1, the shared debugger stays as it is.** Plan section 9, decision 27. Done.

**What it is about.** A debugger client names a memory address as text: an optional space name, the number, an optional `@` and a program level, for example `phys:0x40` or `dspace:0xBA60@3`. The old repository had its own reader for this text with a test file of 23 checks; that reader was not copied, because the shared debugger here has its own. The shared debugger's reader has no tests of its own, and the three readers do not agree. Read in the code on 2026-12-27:

| Text typed | Old ND debugger (old: `Emulated.DAP`, tested) | The C library the other emulators use (`libdap`, `libdap/src/dap_server_cmds.c` line 213) | Shared debugger here |
|---|---|---|---|
| `1484` (no `0x`) | hexadecimal: 0x1484 | decimal 1484 | decimal 1484 |
| `0100` (leading zero) | hexadecimal: 0x100 | octal: 64 | decimal 100 |
| `PHYS:0x40` (space name in capitals) | taken as physical | refused | refused |
| `0x40@16` (a level that does not exist) | refused | taken, level ignored | refused |

The old test file says in its heading that the text "must agree exactly" with the C library, but two of its own checks (the first and the third row) ask for something the C library does not do.

**Where.** Shared debugger: `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs`, method `TryParseMemoryReference` (line 2807). The copied test file, not in the build: `E:\Dev\RCL\RetroCore\src\Buses\RetroCore.Buses.NDBus\tests\Dap\TestDapMemoryReference.cs`.

**Choices.**

1. **The shared debugger stays as it is (a number without `0x` is decimal, space names in small letters only), and Claude moves the old checks that agree with it into the shared debugger's own test project, 19 of the 23 (counted by reading both, not yet run); the four that ask for hexadecimal without `0x`, for capitals, and for the text form of the old reader are left out and named in `src/BUGS.md` (Claude's recommendation).** Cost: somebody used to typing `1484` for 0x1484 in the old ND debugger gets address 1484 decimal here, with no warning.
2. The shared debugger is changed to read a number without `0x` as hexadecimal and to take capitals, as the old ND debugger did. Cost: every other machine's debugger changes with it, and it then disagrees with the C library that the same client program also talks to.
3. As choice 1, and also: a leading zero means octal, as in the C library. Cost: a change for every machine; `0100` then means 64.

### Findings from fitting the ND-500 machine (hand edit 050) - for Ronny to read, each with what Claude suggests

The stand-alone ND-500 machine was fitted to compile (decision 20). It has no test here yet. These are the places where it now behaves differently from the old code, or carries an unchecked number:

1. **Under the ND-500 command shell the machine's terminal lines get no clock.** The shell steps the CPU itself; in the old code an event on every CPU cycle clocked the lines. Suggested: the shell goes through the machine's run method. Not done (it is a change inside a copied file larger than a few lines).
2. **The start-up text the machine prints while it is being made is lost**, because nothing is attached to its console yet at that moment. Suggested: the console keeps what was printed before somebody attaches.
3. **The old run method cleared a halt or crash state every time it was entered.** Here a halted machine stays halted until reset, as for every machine in this repository. Loading a program clears it.
4. **The old wait signal between the machine and its host program is gone** (a monitor call waiting for a key told the host thread to sleep). Here the machine returns from its run method and is called again on the next frame.
5. **40 000 000 ticks a second with one tick per CPU step is the old code's number.** It has not been checked against a manual. ASSUMPTION, marked as one in the code.
6. **A cold reset now forgets the loaded program.** The old code had no cold reset for this machine.
7. The window title at run time is "ND-500"; the description on the class says "ND-500 Emulator". Left as found.
8. The ND-500 machine uses the operator console class that is named after the ND-100. To be renamed by the tool when the packages are cut.

### Note for questions 11 and 30 - what the card's join to the 68000 is made of (read 2026-12-27)

Question 11 said the 68000 join was a matter of names. It is more than that. The card uses
eight things of the old 68000 emulator; this repository's has other ways for most of them:

| The card does | Old 68000 emulator | This repository's 68000 |
|---|---|---|
| runs the 68000 one clock at a time, in step with the ND-100 | a call for one clock; the instruction runs when the last one's clocks are used up | a call for one whole instruction that returns its clocks; the card has to count them down itself |
| holds the 68000 while the ND-100 keeps it in reset or halt | a halt switch | none; the card simply does not run it |
| sets and clears interrupt levels 1 to 7, several at once | a small priority part inside the emulator | one level and one vector, written by the hardware; the priority part has to live in the card |
| answers "who is it?" when an interrupt is taken | a call into the card | question 30 |
| raises a bus error for an address with nothing behind it | a call on the emulator | to be read (the 68000 machines here do it from the bus) |
| reads the function code for its trace | a register | to be read |
| resets the 68000 | a flag | `Reset()` |
| switches the priority part on and off | a call | goes with the priority part |

Claude builds these in the card, up to the interrupt acknowledge, and lists each in the plan.

### Question 42 - a number without `0x` in the debugger: sixteen-based as before, or ten-based

**What it is about.** In the old ND-100 debugger an address typed without `0x` in front (for a
break point, a memory read, an expression) was read as a sixteen-based (hexadecimal) number, and
the address-space words in front (`phys:`, `ispace:`, `dspace:`) could be written in capital or
small letters. The shared debugger here reads a bare number as ten-based (decimal) and wants the
words in small letters, exactly as the C debugger library used by nd100x and nd500x does.

**Where.** `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs`,
lines 2781 to 2835 (the two number readers and the prefix reader). Old:
`E:\Dev\Repos\Ronny\RetroCore\Emulated.DAP\DapMemoryReference.cs`.

**Choices.**

1. **Keep the shared debugger as it is: ten-based, small letters (Claude's recommendation).** All
   machines here and the two C emulators then read an address the same way. Cost: a script
   written for the old ND-100 debugger that sends `1000` meaning 0x1000 gets another address;
   it must send `0x1000`.
2. **Read a bare number as sixteen-based, for every machine.** Old ND-100 scripts work unchanged.
   Cost: the shared debugger then differs from the C debugger library, and clients written for
   the other machines here get other addresses.
3. **Accept capital letters in the address-space words, keep ten-based numbers.** Small and
   harmless; it only makes the reader more forgiving.

Until answered: unchanged (choice 1).

### Question 43 - break points on a source line

**What it is about.** The old debugger accepted a break point on "file and line", but it had no
list that says which line is which address: it made the address up as 0x1000 plus the line
number, so it never worked. The shared debugger answers such a request with an empty list. To
make it real, a list from source line to address is needed, and that comes from an assembler or
compiler listing (for example the ND-100 assembler's listing file, or a symbol file).

**Where.** Old: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\CPU\BreakpointManager.cs`, lines 651
to 714 and 929 to 935. Here: `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs`,
line 1182.

**Choices.**

1. **Leave it out of this job; its own job when there is a line-to-address list to read
   (Claude's recommendation).** Nothing that worked is lost. Cost: decision 35 ("all
   functionality") then has this one open row, named in the plan (7.11a, B9).
2. **Build it now, reading the listing file of the ND-100 assembler.** Cost: Claude does not
   know yet which listing formats exist and which tools write them; that must be found first.

Until answered: left out (choice 1), every other row of 7.11a is built.

### Question 44 - what the debugger does to a running machine when a client joins or leaves

**What it is about.** The old ND-100 debugger served one client. When the client joined
("attach") the machine was paused unless the client said not to. When the client left
("disconnect") its break points were removed, and the machine was started again only if it was
the debugger that had paused it. After a restart the machine stood paused with its break points
kept. The shared debugger here serves several clients on the same machine at once, and it was
built to behave like the C debugger library of nd100x: joining never pauses, leaving always
starts the machine and removes nothing, a restart does not pause and drops the instruction
break points.

**Where.** `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs`:
attach at line 810, disconnect at line 997, restart at line 1031, terminate at line 650.

**Choices.**

1. **The client decides, and without a wish the shared debugger behaves as today (Claude's
   recommendation).** Claude builds what the old one had as things the client can ask for:
   "pause when I join", "end the machine or leave it running when I go", and a real "terminate"
   (stop and stay paused). Break points are removed when the LAST client leaves; a pause made
   by a person in the program is left alone. Cost: an old ND-100 script that counted on being
   paused at joining must now ask for it.
2. **The old way for every machine: joining pauses unless told not to.** Old ND-100 scripts
   work unchanged. Cost: a second client joining a running Sun or C64 stops it for everybody,
   and tools written for this repository's debugger change behaviour.
3. **The old way for the ND-100 only.** Cost: the same debugger behaves in two ways depending
   on the machine, which is what the later rework of the ND special parts is meant to remove.

Until answered: Claude builds choice 1, which changes nothing that works today.

**Built 2026-12-28 (the parts that only act on a client's wish):** a client can ask to have the
machine paused when it joins, to have it stopped at entry when it launches, and to have it left
stopped when it goes. Without the wish, everything is as before. 13 tests, shown to fail.

**Not built, and why it needs Ronny's answer first:**

- **A real "terminate".** The debugger tells clients that it supports "terminate"
  (`E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\src\DapSessionOptions.cs`,
  line 34), and today it answers yes and does nothing. A client that is told so may send
  "terminate" when the person presses its stop button (Claude has NOT checked what Visual Studio
  Code sends; this is how the protocol describes it). If "terminate" is made real, pressing stop
  in such a client leaves the machine paused, where today it keeps running. That is a change for
  every machine, so it is not built on Claude's own word.
- **Break points removed when the last client goes, and the tidy-up when a connection drops.**
  The session does not know its clients: a request arrives without saying who sent it, a closed
  connection tells the session nothing, and the break point list is one list for everybody. So
  "the last client" cannot be told today. Building it means the connection code tells the
  session who joins and who goes - a change in the shared connection classes.
- **Restart: paused after the reset, break points kept.** Today a restart drops the instruction
  break points and does not pause. The protocol has no field for either wish, so this cannot be
  done as "only when asked".

For the three, the choices are the same as above: (1) leave as today; (2) the old ND-100 way for
every machine; (3) the old way for the ND-100 only. Claude's recommendation: build the second
and third points for every machine (they are tidy-ups nobody is hurt by: break points of clients
that are all gone stop nothing any more; a restart that keeps break points is what a person
expects), and make "terminate" real for every machine too, because a stop button that does
nothing is a fault - but only on Ronny's word.

### Question 45 - which file types the ND-100 should know when a debugger client launches with a program file

**What it is about.** A debugger client can name a file when it starts a session ("launch" with
a program). The old debugger looked at the file's ending. For a few endings it put the file
into a drive and started from it; a file with any other ending was copied straight into memory
from address 0, and the program counter set to 0. But the list of endings was Commodore's
(.d64, .d71, .d81 as floppy; .tap, .t64 as tape; .crt; .prg), and on the ND-100 the endings
.img, .dsk, .rom and .bin were refused, because the ND-100 has no drive called "disk" or "rom".
So for an ND-100 the only thing that really worked was "any other file goes into memory from
address 0".

**Built now (2026-12-28).** The debugger hands the file to the machine. The ND-100 copies every
file into memory from address 0 and sets the program counter to 0 - the one old path that
worked on it. The Commodore list was not brought along.

**Where.** Old: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\Machine\MachineBaseDAP.cs`, lines 1034
to 1125. Here: `E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\src\ND100Machine.ProgramLoad.cs`
and `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.SessionLife.cs`
(`TryLoadLaunchProgram`).

**Choices.**

1. **ND file types (Claude's recommendation).** A file in the ND program format (BPUN, the
   format of the files in `D:\ND\BPUN`) is loaded by the machine's own loader for that format,
   which takes the load address and the start address from the file. A floppy image is put
   into floppy unit 0 and the machine starts from it. Any other file goes into memory from
   address 0 as now. Cost: Claude must first find out how to tell a BPUN file and a floppy
   image from other files (by ending or by content), and it is more than the old debugger did.
2. **As built: every file into memory from address 0.** Cost: a floppy image or a BPUN file
   named in a launch ends up as raw bytes in memory, which is of no use.
3. **The old list as it was, Commodore endings included.** Cost: endings that mean nothing on
   an ND-100 come into the ND-100 machine, and .img is refused as before.

Until answered: choice 2 stands as built.

### Question 46 - a launch that names a program file on a machine that cannot load one

**What it is about.** This is about the shared debugger, so it reaches every machine, not only
the ND-100. Until now a file named in a launch was ignored by all machines. Now the file is
handed to the machine. Some machines can take a program file (C64, C128, RISC-V, S/370, and
now the ND-100); the others cannot. For those the launch is now **refused** with "This machine
cannot load a program file". The old ND debugger also refused a launch whose file it could not
load. A client that always sends a file name (Visual Studio Code setups often do) would get a
refusal on such a machine where it got a yes before. Claude did not check what any client
outside this repository sends.

**Where.** `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs`
(`HandleLaunch`), test `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\tests\Handlers\LaunchProgramTests.cs`.

**Choices.**

1. **Refuse, as built (Claude's recommendation).** The client is told the truth: nothing was
   loaded. Cost: a client that sends a file name out of habit must stop doing so for those
   machines.
2. **Say yes and load nothing, with a line of text to the client that the file was not
   loaded.** Cost: a client program that only looks at yes or no believes the file is loaded.

Until answered: choice 1 stands as built.

### Question 47 - does a break point keep its count and its off switch when the list is sent again

**Answered (decision 52: choice 1) and built 2026-12-28.**

**What it is about.** The shared debugger now lets one break point be switched off and on by
its number, and counts how many times the machine came to each break point. A debugger client
never adds one break point: each time it sends the **whole list again**, and the server makes
all break points new. So after any change to the list every count is back at zero and every
break point that was switched off is on again. The old ND debugger did the same when a client
sent a list (read in `Emulated.HW/Common/CPU/BreakpointManager.cs`, `SetDapInstructionBreakpoints`),
but its own command line added break points one at a time, so there the counts were kept.
The command line here also sends the whole list for each `break.set`, so today: switch break
point 1 off, add a second break point, and break point 1 is on again.

**Where.** `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\src\Breakpoints\DapBreakpointTable.cs`
(`Add`), `E:\Dev\RCL\RetroCore\src\Commands\RetroCore.Commands.BuiltIn\src\Modules\DebugCommandModule.cs`
(`BreakSet`), test `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Dap.Server\tests\Breakpoints\DapBreakpointUseTests.cs`
(`SettingTheListAnew_MakesNewBreakPoints_OnAndNotReached`).

**Choices.**

1. **A break point that is in the new list at the same address with the same condition keeps
   its count and its off switch (Claude's recommendation).** A break point that is new, or
   whose condition changed, starts at zero and on. Cost: a change of behaviour against the old
   debugger for clients that send lists; one test changes what it checks, with this answer as
   the reason. The "stop on the Nth time" counter of a break point would be kept the same way,
   so the two counts never disagree.
2. **As built: every list makes all break points new.** Cost: the off switch and the counts
   are lost on every change to the list, so the command-line commands to switch a break point
   off are of little use until the command line stops sending whole lists.

Until answered: choice 2 stands as built, and the command-line commands for switching a break
point off and on (plan row A16) wait for the answer.

### Question 48 - three places where the new ND-100 set-up commands differ from the old ones

**What it is about.** The lines of the old set-up files (`cpu config ...`, `device add ...`,
`tcp start ...`, `tcp console ...`, `attach ...`, `boot ...`, `config ...`, `show config`) now
run in this repository as they stand: the ND-100 machine brings its own commands, which call
the same methods of the machine as the old commands did. Each also has a name of its own with
the machine's name in front (`nd100.attach`, `nd100.device-add` ...). Three things are not as
before:

1. **`device add ETH 0 --net=select`.** The old program stopped in the middle of the set-up
   file, showed a list of the PC's network cards and waited for a number. Built here: the line
   is **refused** with a text that says to name the network in the file instead (for example
   `--net=pcap:Ethernet`). A set-up file with `select` in it therefore stops at that line.
2. **`boot HD0` typed by hand.** In a set-up file the old command loaded the boot program,
   set the start address and left the starting to the program. Typed by hand it also ran the
   machine at once. Built here: it never runs the machine itself; the machine is started by
   the usual command (`machine.run`) or by the program after the set-up file. One old test
   (`StartupScript_CommandParser_StartupMode_Default_False`) read the switch between the two
   ways; it is red until this point is answered. With "keep as built" the test has nothing
   left to check and Ronny is asked whether it goes.
3. **`config <name> <value>` with a name the machine does not know.** The old command put it
   in a general list of settings and said nothing. That list is not in this repository. Built
   here: an **error** that says the ND-100 has no such setting.

**Where.** `E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\src\ND100CommandModule.cs`
(`DeviceAdd`, `Boot`, `Config`), tests in
`E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\tests\Rebuilt\ND100CommandModuleTests.cs`.

**Choices.**

1. **Keep all three as built (Claude's recommendation).** A set-up file then never waits for
   a person and never hides a misspelt setting. Cost: the old set-up files that use
   `--net=select` must name their network card, and a `boot` typed by hand needs `machine.run`
   after it.
2. **Build the network card menu too.** Cost: it needs a way for a command to ask the person
   at the keyboard a question; the command set here has none for that today, and the same
   set-up file then cannot run unattended.
3. **Make `boot` typed by hand start the machine as before.** Cost: the command must know
   whether it was typed or read from a file, and the two cases behave differently again.

**Answered by Ronny (decisions 53 and 59): the menu is wanted, and `device.boot` starts the machine as the real one starts.**
Both are built. Point 3 stays an error: nothing on the old ND-100 read the general list, so such a
line did nothing there.

### Question 49 - what a command should do with words it does not take

**What it is about.** Every command here is given its words in order. Words beyond what the
command takes are thrown away, and nothing is said. Claude found it because five lines of the
older debugger did the wrong thing here without any message:

| Line | Meant | Did here |
|---|---|---|
| `DapStart 5566` | open the debugger server on port 5566 | unknown command; `dap start 5566` opened port 4711 |
| `trace on d100` | keep the last 100 instructions | kept 1024 |
| `trace 20` | list the last 20 | listed all |
| `Run 1000` | start at address 1000 | went on from where the CPU stood |
| `BP 1000 CLEAR` | take the break point away | SET a break point |

These five are built now and tested. The rule behind them is unchanged: any other command
still drops a word it does not take, so a misspelt or misplaced word is not noticed.

**Where.** `E:\Dev\RCL\RetroCore\src\Commands\RetroCore.Commands\src\Binding\CommandBinder.cs`,
method `Bind`, the loop headed "Positional arguments" (about line 75). It is shared by every
machine and every host program.

**Choices.**

1. **Make it an error (Claude's recommendation):** "this command takes N words; 'x' is one too
   many", and the command does not run. Cost: a set-up file or a habit that passes a stray word
   today stops at that line, for every machine, not only the ND-100. Claude would run every
   test set first and list each line that starts to fail; each one is a word that is being
   dropped today.
2. **A warning line, and the command runs as today.** Cost: in a long set-up file the warning
   scrolls past, and the wrong thing still happens.
3. **Leave it.** Cost: the next line of this kind is again found only by reading code.

Until answered: left as it is. Nothing else in the move depends on the answer.

### Question 50 - the file name in the last line of `dump`

**What it is about.** The old ND-100 debugger command `dump FILE` turns a file into text that
can be typed into SINTRAN: the words of the file for LOOK-AT MEMORY, and as the last line the
SINTRAN command that saves the memory as a file, `@DUMP "NAME:TYPE" 0 1`. The command is built
here now with the old text, byte for byte.

For a file called `FIVE.BIN` the old code writes `@DUMP "FIVE:.BIN" 0 1` - with a dot after
the colon. A SINTRAN file name is `FIVE:BIN`. The dot comes from how the old code takes the
ending of the file name (it keeps the dot). Claude has not run that line on a SINTRAN to see
whether SINTRAN takes it.

**Where.** `E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\src\ND100CommandModule.Files.cs`,
method `Dump`, the line `if (!string.IsNullOrEmpty(ext)) ndname += ":" + ext;`. Old code:
`E:\Dev\Repos\Ronny\RetroCore\Emulated.Debugger\DebugCommands.ND.cs`, method `DumpOct`, line 101.

**Choices.**

1. **Take the dot out (Claude's recommendation):** the line becomes `@DUMP "FIVE:BIN" 0 1`.
   Cost: one line and one test line; the text is then not the old text any more.
2. **Keep the dot, as the old command.** Cost: if SINTRAN refuses the name, the last line has
   to be fixed by hand each time the text is used.

Until answered: the dot is kept, as the old command writes it. Nothing else depends on it.

### Question 51 - symbols: several names at one address, and the mark "code" or "data"

**What it is about.** The old debugger kept its own list of symbols (names for addresses). The
commands `ADDSYM`, `CLEARSYM` and `LISTSYM` are built here now, on the symbol table this
repository's CPUs already have (the one the disassembler and the debugger read names from).
That table differs from the old list in two ways:

- **One name per address.** In the old list a second name at the same address was added to the
  first ("START, BEGIN"). Here the second name replaces the first.
- **No mark for code or data.** The old list marked each symbol as code or data, and `LISTSYM`
  showed it in its Type column. Here every symbol added by hand or from a file is a "label",
  so the Type column says LABEL.

The old command `LOADKSYM` (reads a Linux kernel symbol file: address, a letter for code or
data, name) is NOT built: the only thing it does that `LOADSYM` does not is set that mark.

**Where.** New commands: `E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\src\ND100CommandModule.Symbols.cs`.
The symbol table: `E:\Dev\RCL\RetroCore\src\Debugger\RetroCore.Debugger.Symbols\src\MutableSymbolProvider.cs`
(method `Add`, and `MakeEntry` at the end, which always says "label"). Old list:
`E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\CPU\CpuBase.cs`, method `AddSymbol`, line 2538.

**Choices.**

1. **Give the shared symbol table a kind per symbol, keep one name per address (Claude's
   recommendation):** adding a symbol can say "function" or "variable"; `LISTSYM` shows it;
   `LOADKSYM` is then built. Cost: a small change to a class all machines share, with tests;
   a second name at an address still replaces the first.
2. **Also keep several names at one address.** Cost: a larger change to the shared class and to
   everything that asks it "what is the name at this address" (disassembler, debugger).
3. **Leave the table as it is.** Cost: `LOADKSYM` is never built and the Type column always
   says LABEL.

**Answered by Ronny (decision 56): a kind for each symbol AND several names at one address.** Built
2026-12-28: `symbol.add --kind`, and `symbol.load --kernel` for the old `LOADKSYM`.

### Question 52 - nine old commands that are not about the ND-100: build them now, later, or not

**What it is about.** The old debugger was one program for every machine, so its command list
holds commands that have nothing to do with an ND-100. Nine of them have no command in this
repository. Ronny said "implement ALL functionality that is in the old nd-100 debugger"
(decision 35); these nine are in the old debugger but are not ND-100 functions, so Claude has
not built them inside the ND-100 package and asks instead.

| Old command | What it did (read in the old code) |
|---|---|
| `scsi config` | Showed or changed the settings of one SCSI drive (maker name, cylinders and so on). Only Sun and Macintosh disk controllers take these settings; no ND card does, so on an ND-100 it always answered "is not a SCSI host adapter". |
| `scsi presets` | Listed the ready-made SCSI drive models. The list itself is in this repository; no command prints it. |
| `GDB` | Started a server for the GNU debugger on port 1234 and then never gave the prompt back (the code has a note that stopping it was never written). The server code is not among the files copied here. |
| `GRAPHICS` | Chose, before a machine was made, whether the next machine opens a window. |
| `HISTORY` | Showed, searched and cleared the list of commands typed at the prompt. |
| `LABELS` | Listed the jump marks of the set-up script that is running. |
| `A`, `ASM`, `ASM!` (added 2026-12-28) | Assembled one line, or a source file, into machine code. Only the 6502 processor of the old program had an assembler. The ND-100 processor had none, so on an ND-100 the three commands could only answer "A failed!!!" and "Assembly FAILED!!". |

**Where.** Old: `E:\Dev\Repos\Ronny\RetroCore\Emulated.Debugger\DebugCommands.cs`, lines 129 (GDB),
563 (GRAPHICS), 632 (HISTORY), 893 (scsi config), 907 (scsi presets), 1387 (LABELS). `A`, `ASM`, `ASM!`: lines 205, 212, 218; the empty assembler of the old CPU base class: `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\CPU\CpuBase.cs`, lines 2481-2494. The commands
every machine shares in this repository live in
`E:\Dev\RCL\RetroCore\src\Commands\RetroCore.Commands.BuiltIn\src\Modules`.

**Choices.**

1. **Own job after the ND move, in the command set all machines share (Claude's
   recommendation).** The nine rows stay in the plan, marked as waiting. Cost: they are missing
   until that job is done; nothing about the ND-100 depends on them.
2. **Claude builds them now, in the shared command set.** Cost: changes in files that another
   session has open changes in today, and the shared command package must learn about the SCSI
   package; `GDB` needs its server copied over first.
3. **Leave some of them out for good.** Ronny names which. Cost: those old commands are gone.

---

### Question 53 - stops on a register: what "read" and "write" should mean (built; yes or no wanted)

**What it is about.** The old debugger had commands that say "stop the machine when this CPU
register ...": `WR` (long name `WatchRegister`), and the older names `RBP`, `REGBP` and
`RemoveRegisterBreakpoint`. They took eight kinds of condition: the register changes, equals a
value, is greater, is less, has certain bits set, has certain bits clear, is READ, is WRITTEN.

**What Claude found in the old code.** The old program kept these stops in a list, and that was
all. The list was only looked at when the debugger's own register display read or set a
register, and the answer of that look was used by nothing. So in the old program a register stop
never stopped a running machine - not for a change, not for a value, not for a read or a write.

**What Claude built.** This repository's shared CPU code already has a real register stop: it
looks at the register's value before each instruction and pauses the machine when the value has
changed, or has just come to meet a condition. The old commands are built on that, with the old
words on the screen. Checked on a small program: each condition stops the machine at the right
instruction (50 tests). Because the value is looked at between instructions, two of the old
conditions cannot be done as named:

- **READ.** Nothing can tell that an instruction read a register. The commands refuse it with an
  error line that says so.
- **WRITE.** Is taken as "the value changed". An instruction that writes the value the register
  already holds is not seen.

Two smaller things: the list does not show how often a stop was hit (the shared code keeps no
count), and `RemoveRegisterBreakpoint A WRITE` removes every stop on A (the word after the
register is not used, since there is only one kind left).

**Where.** New: `E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\src\ND100CommandModule.RegisterWatch.cs`.
The shared register stop: `E:\Dev\RCL\RetroCore\src\Core\RetroCore.CPU.Base\src\CpuBase.cs`, line 666
(`ArmRegisterWatch`). Old: `E:\Dev\Repos\Ronny\RetroCore\Emulated.Debugger\DebugCommands.AdvancedBreakpoints.cs`,
lines 39-460, and `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Common\CPU\BreakpointManager.cs`, lines 1069-1118
(the check whose answer nobody used).

**Choices.**

1. **Keep as built (Claude's recommendation).** READ is refused, WRITE means "changed". Cost:
   a program that writes the same value again cannot be caught this way; a memory watch or a
   break point on the instruction does that job.
2. **Real READ and WRITE stops.** Every ND-100 instruction would have to report which registers
   it reads and writes, to the shared CPU code. Cost: a change in every instruction of the
   ND-100 CPU and in the shared CPU code, and it slows the CPU while a stop is set. Claude would
   plan it as its own job after the move.
3. **Take READ and WRITE out of the help texts as well.** As choice 1, but the old usage lines
   that still name READ are reworded. Cost: the usage lines no longer match the old program.

---

### Question 54 - how `boot` should work, and how the machine knows what it boots from (asked for by Ronny, 2026-12-28)

**What it is about.** Ronny, on question 48: "analyse how the boot should be, in script we need
to tell which device to boot from, i assume the machine must also know this - so analyse and ask
again".

**What Claude read in the code (2026-12-28).**

- **The old `boot DEVICE`** (`E:\Dev\Repos\Ronny\RetroCore\Emulated.Debugger\DebugCommands.Devices.cs`,
  line 377). It asks the machine to read the boot program straight out of the image file that is
  attached to the drive and to copy it into memory. In a set-up file it then sets the program
  counter, takes the halt off and stops there; the program starts the machine afterwards. Typed
  by hand it started the machine at once and held the prompt until the machine stopped - unless a
  third word (any word) was typed, which meant "do not start".
- **The `boot DEVICE` here** does the set-up-file half only, also when typed. `machine.run`
  starts the machine.
- **Neither tells the machine which drive it was.** The machine does not remember it. After a
  reset nothing boots again by itself.
- **The machine already has the real ND-100 way.** The CPU card's load switch (16 positions:
  floppy, Winchester disk, SMD disk, paper tape reader, HDLC line; each as "load and run" or
  "load and stay stopped"), the LOAD button, and the operator console command `&` (as in
  `1560&`). They are in `E:\Dev\RCL\RetroCore\src\CPU\RetroCore.CPU.ND100\src\OpCom.cs`
  (the switch table at line 98, `PressLoad` at line 401, the load itself at line 1381). That
  load talks to the disk card through its I/O ports, as the real machine's microcode does.
  The SINTRAN floppy boot test in this repository boots that way in its comment ("the way the
  operator's 1560& does").
- **Not checked yet:** whether the load-switch way works for every card here (SCSI disk, the big
  disks Ronny's set-up files call `BD0`), and whether a command sets the switch today.
  Ronny's set-up files use `Attach BD0 file` and then `BOOT BD0`
  (`F:\RC\RonnyTest\retrocore.ini`, lines 7 and 12).

**Choices.**

1. **`boot DEVICE` sets the load switch and presses LOAD (Claude's recommendation, after the
   check above).** The line in the set-up file stays as it is. The machine then knows its boot
   device the way the real one does: a reset followed by LOAD boots the same drive again, and
   the host programs can show and change it. The load goes through the card, not around it.
   Typed or read from a file, the command does the same; whether the machine runs after the load
   is the switch's own "load and run" or "load and stay stopped". Cost: every card's load must
   work through its ports; where one does not, that is a fault to find, and Claude has not
   measured how many there are. A drive with no switch position needs its address given as on
   the operator console.
2. **Keep the direct copy from the image file, and add that the machine remembers the drive.**
   `boot DEVICE` works as built; a new machine setting holds the drive name, and a restart in a
   host program boots from it again. Cost: the boot program still goes around the card, so a
   fault in a card's load path is never seen at boot; and the remembered drive is a second
   thing beside the real load switch.
3. **As choice 2, and typed by hand it starts the machine at once, as the old command.** Cost:
   the command behaves in two ways depending on where it was typed.

**Answered 2026-12-28: choice 1**, and boot starts the machine, in the new command structure (plan, decisions 59 and 60).

Built the same day as `device.boot`. SINTRAN III boots from `BIGDISK0-L.IMG` that way, with a login
and three commands after it.

### Question 55 - ANSWERED 2026-12-29: booting from a SCSI disk or from a second drive; plan section 9, decision 66

### Question 56 - ANSWERED 2026-12-29: how fast the ND-100 runs in the host programs; plan section 9, decision 67

### Question 57 - ANSWERED 2026-12-29: the ND-100 on the web page; plan section 9, decision 68

### Question 58 - ANSWERED 2026-12-29: the Commodore drive files on this PC; plan section 9, decision 69

### Question 59 - ANSWERED 2026-12-29: taken out, with a translation document for old set-up files; plan section 9, decision 63

### Question 60 - ANSWERED 2026-12-29: a bare number follows `radix`, a zero in front is eight-based on every machine; plan section 9, decision 65

### Question 61 - ANSWERED 2026-12-29: which base the debugger shows numbers in for an ND-100; plan section 9, decision 70

### Question 62 - ANSWERED 2026-12-29: should the word `radix` typed at the prompt also change what a joined debugger shows; plan section 9, decision 70

### Question 63 - ANSWERED 2026-12-29: the two keyboard documents are committed; plan section 9, decision 62.

### Question 64 - ANSWERED 2026-12-29: the shared 68000 processor returns to the wrong place after a memory fault; plan section 9, decision 71

### Question 65 - ANSWERED 2026-12-29: shall the HDLC card (the synchronous line card) send single bytes again?; plan section 9, decision 72

### Question 66 - may the floppy card's old way of loading go?

**What it is about.** Until now the emulated floppy card did not send the start program to the ND-100. It
asked the machine to copy the whole program into memory. The card now sends it byte by byte, as the real
one does, and `device.boot FD0` uses that. The old way is still in the code, but no ND-100 machine uses it.
Only six old tests of the card alone still do. One of them checks that the card's error program lands at
address 0; the real card's own program puts it at 6001 octal.

**Where.** `E:\Dev\RCL\RetroCore\src\Buses\RetroCore.Buses.NDBus\src\NDBusFloppyDMA.cs`, method
`ExecuteAutoload` and the callback `OnAutoloadRequest`. The tests:
`E:\Dev\RCL\RetroCore\src\Buses\RetroCore.Buses.NDBus\tests\ControllerFloppyDMA\TestNDBusFloppyDMA.cs`,
from line 245.

**Ronny asked, 2026-12-29:** "why would you want to send byte by byte instead ofa "dma/copy" direct to
memory ?" **Answer:** because the real floppy card does it so for this one job. When the machine starts from the floppy, the ND-100 has no
program yet that could tell the card where in memory to put anything. So the card's own program (ROM addresses
1AE8 to 1C04 hexadecimal) puts one byte at a time in its data register, and the ND-100's microcode reads them
and stores them. Everything after that, all normal reading and writing on the floppy, is copied straight to
memory (DMA) and stays so. The disk cards use DMA for the start too. The start program is short, so the byte way
costs no time that can be noticed.

**Choices.**

1. **Take the old way out, and let the six tests check the new way (Claude's recommendation).** One way of
   loading, the real one. Cost: the six tests are rewritten, and the one about address 0 gets the real address.
2. **Leave both.** Nothing to do. Cost: code that nothing but tests uses, and it does something the real card
   does not do.

### Question 67 - ANSWERED 2026-12-29: the connection always belongs to the card, on every machine; plan section 9, decision 64

### Question 68 - SETTLED 2026-12-29: another session on this PC committed the line and merged GitHub's commits (`90d93337`)

### Question 69 - ANSWERED 2026-12-29: a machine with two network cards on two different networks, saved from the settings window; plan section 9, decision 73

### Question 70 - ANSWERED 2026-12-29: the timer chip the Ethernet card does not have goes out; plan section 9, decision 77

### Question 71 - nine lines on SINTRAN's console that nobody has judged yet

**What it is.** One start-up test of SINTRAN with an ND-5000 reads every line on the console and looks it up in
a table where a person has written "normal" or "a fault" with a reason. A line that is not in the table makes the
test red, on purpose: nobody may skip a line unread. Nine lines are not in the table, so the test is red, here and
in the old repository. The start itself works. Claude did not fill in the table, because its rule is that a
person does it.

**Where.** The table: `E:\Dev\RCL\RetroCore-TestData\Nd100\console-lines.tsv`, and the same file in
`E:\Dev\RCL\retrocore-media\NorskData\test-data\nd100-test-files\console-lines.tsv`. The test:
`E:\Dev\RCL\RetroCore\src\Machines\NorskData\RetroCore.Machines.ND100\tests\ND100\Nd100SintranNd5000OctobusBootHarnessTests.cs`,
line 8092, `ClassifyConsoleAndReport`.

**The lines, and what they were held against.** Eight come from Norsk Data's program CPU-STAT, which prints what
the monitor call GetSystemInfo (262B) answers; the values are in the manual ND-860228-2 EN, page 286.

| Line on the console | Held against | Fits |
|---|---|---|
| `CPU type : 2 (ND-100 48-bit floating)` | manual: 2 = ND-100 with 48-bit floating point; the test's machine is an ND-100/CX with 48-bit floating point | yes |
| `Instruction set : 2 (/CX with 4 pits)` | manual: 2 = ND-100/CX with 4 page tables | yes |
| `Micro prog vers. : 0` | manual: this field is the microprogram version of an ND-110 or ND-120; this is an ND-100 | yes |
| `System type : 110` | SINTRAN's own start text: `CPU TYPE: 110` (chosen when the system was made) | yes |
| `Operating system : 5 (Sintran III VSX-500)` | manual: 5 = VSX-500; start text: `SINTRAN III - VSX/500 L` | yes |
| `Version : L` | start text: `VSX/500 L` | yes |
| `Revision : 0b` | start text: `REVISION (PATCH FILE NO.): 0B` | yes |
| `Generated : 16 December 1988 9:34` | start text: `GENERATED: 09.34.00 16 DECEMBER 1988` | yes |
| `03.19.36 29 DECEMBER 1998` | the date line at the start. The table has it for September only, the month it was written; it goes red again every new month | yes |

The table also has a fault, B1, "CPU type : with nothing after it". That no longer happens: all fields are printed.

**Choices.**

1. **Claude writes all nine as normal with these reasons, and the date line for all twelve months (Claude's
   recommendation).** The test goes green if nothing else is wrong. Cost: Ronny takes Claude's reading of the manual.
2. **Ronny writes them.** Cost: Ronny's time; the test is red until then.

### Question 72 - an old experiment with ND-500 page faults that is switched off

**What it is.** When an ND-500 program touches a page that is not in memory, it stops, SINTRAN fetches the page,
and the program goes on. In September 2026 a program went on before its page had arrived. As a trial, code was
added that holds the program back until the page is there, and lets it go after a number of tries if the page never comes.
The real machine has no such hold. It is off unless the environment setting `RETROCORE_ND500_PAGEIN_COUPLE` is
set; no test and no set-up file here sets it. For this trial the ND-100 processor calls the ND-500 code once
every 512 instructions, also when it is off. It is the only line that ties the two processors together.

**Where.** `E:\Dev\RCL\RetroCore\src\CPU\RetroCore.CPU.ND500\src\Servicer\Nd500CpuProcessBridge.cs`, from line 1309;
the call: `E:\Dev\RCL\RetroCore\src\CPU\RetroCore.CPU.ND100\src\CpuND100.cs`, line 1863.

**Choices.**

1. **Take the trial out (Claude's recommendation).** The two processors no longer know each other, and nothing changes in
   a normal run. Cost: if the old fault comes back, the trial cannot be switched on again; it stays in the old repository.
2. **Keep it, called another way.** The ND-500 interface card makes the call, from the shared clock, only when
   the trial is on. Cost: about 250 lines of code that nobody uses stay.

Until there is an answer Claude does choice 2: nothing is removed.
