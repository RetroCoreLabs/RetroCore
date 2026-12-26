# S/360 and S/370 CPU: assemblers and test programs

Checked on 2026-12-01. Every file named "downloaded" is in the S370 media folder
(Machines\S370\Downloads under the RetroCore documents folder), one folder per item,
each with a SOURCE.txt (URL, date, licence, md5). Nothing was run or installed.

Clean-room rule: this page lists other projects only as sources of TEST material
(what a test covers, its format, what it needs, its licence). It says nothing about how
any other emulator is built, and no one working on this CPU should read their CPU code.

The authority for every expected value is IBM's Principles of Operation
(A22-6821 for S/360, GA22-7000 for S/370; copies are in the bitsavers folder of the
media folder). A test from another project is a cross-check. If it disagrees with the
manual, the manual wins and the case goes into BUGS.md by name.

## Links from the earlier research notes - still working?

| Link | Result on 2026-12-01 |
|---|---|
| github.com/s390guy/SATK | works |
| github.com/SDL-Hercules-390/hyperion/tree/master/tests | works |
| github.com/rcornwell/S370 (cpu_test.go) | works (raw file downloaded; the web page gave a passing 503 once) |
| github.com/rcornwell/microsim360/tree/HEAD/test_progs | works |
| pkg.go.dev/github.com/rcornwell/S370/... | works |
| jaymoseley.com GCCMVS page | works |
| fossies.org copy of the Hercules test README | refuses automated fetch (401) - not checked; the same README is on GitHub and was downloaded |
| gccmvs.sourceforge.net | refuses automated fetch (403) - not checked |

## Table 1 - assemblers

| Name | What it is | Licence | URL | Runs on Windows | Bare program to flat binary + listing | Restricts to S/360-only? |
|---|---|---|---|---|---|---|
| SATK ASMA | Cross-assembler in Python 3 (3.3 or later), HLASM-like language, made for bare-metal programs | GPL-3.0 (docs GFDL-1.3). We only run it; its code never goes in our repo | https://github.com/s390guy/SATK | Yes, with Python 3. Install = unpack the zip, nothing else | `py -3 -I <SATK>\tools\asma.py -t s360 -i prog.bin -l prog.lst prog.asm` (`-i` = binary image, `-l` = listing; also `-o` object deck, `-r` Hercules script). Options read from asma.py in the downloaded zip. Not run by me | Yes: `-t` takes s360, s370, s380, s370xa, e370, e390, s390, s390x (and 24/31/64). Which instructions each target allows is in its own table, doc/asma/Instruction_Status.pdf. The earlier notes say it rejected nothing in a small S/360 test; I have not tested that it REJECTS a S/370-only instruction under s360 |
| z390 | Java assembler + linker + run-time for HLASM-compatible programs (mostly for application programs) | GPL-2.0 (other parts have own licences, see LICENSE in the zip) | https://github.com/z390development/z390 | Yes, needs Java (a JDK 25 is on this machine). Unpack the release zip | `bat\ASM.BAT prog` makes a relocatable object deck and a listing (.PRN). I did not find an option that writes a flat binary; a small tool would have to load the object deck. Not verified further | Has OPTABLE / MACHINE options; the release has tables named 370, XA, ESA, DOS, 360-20, UNI and z levels. I found no plain "360" table. Not verified which one fits S/360 best |
| IFOX00 / IEUASM (IBM assemblers of MVS 3.8j / OS/360) | The real IBM assemblers | IBM, treated as public domain by the hobby community (not checked by me) | inside MVS 3.8j turnkey systems | Only inside MVS running on a mainframe emulator | Object deck via JCL, not a flat binary | IFOX00 is S/370 era; not checked |
| SYSPROG-JLS/S370BALAsm | Small S/370 assembler found on GitHub | GPL-3.0 | https://github.com/SYSPROG-JLS/S370BALAsm | Not checked | Not checked | Not checked |
| GNU as (binutils, s390) | GNU assembler for s390 | GPL | - | Not checked | Not checked | I have not verified whether it can be limited to S/370 instructions |

Recommendation: SATK ASMA. It is the only one that runs on Windows, writes a flat binary
directly and takes a target of s360 or s370. Hercules' own test programs are written for it.

## Table 2 - test programs

"I/O or interrupts" = what the test needs from the CPU beyond plain instructions.
Hercules tests always stop by loading a disabled-wait PSW (LPSW), so they need LPSW at least.

| Name | What it is | Licence (may we copy the DATA into the MIT repo?) | URL | Needs interrupts / I/O | Instructions covered | How we would use it | Downloaded |
|---|---|---|---|---|---|---|---|
| Cornwell S370 cpu_test.go | Go unit tests: puts instruction words and data at fixed addresses, sets registers, runs ONE instruction, checks memory words, registers and condition code. 116 test functions, about 331 single-instruction runs, some with random values | MIT (copyright 2024 Richard Cornwell, "original test cases by Ken Shirriff"). Data may be copied with the MIT notice kept | https://github.com/rcornwell/S370/blob/main/emu/cpu/cpu_test.go | Mostly no. LPSW, SVC, SSK, ISK, SSM, SPM, protection and TS cases touch the PSW, keys or interrupts | L/LR/LTR/LCR/LPR/LNR, A/AH/AL/S/SH/SL, C/CL/CH, M/MH, D, ST/STH/LH/LA/STC/IC, EX, BAL/BALR/BCT/BCTR/BC/BCR/BXH/BXLE, N/O/X, all shifts, LM/STM, TM, CVB/CVD, MVI/NI/CLI/OI/XI, MVN/MVC/MVZ/MVO/MVCIN, PACK/UNPK, NC/CLC/OC/XC, TR/TRT, ED/EDMK, CLM/ICM/STCM, CLCL, AP/ZAP/CP/SP/MP/DP, HFP short and long (LD/STD/LE/STE, AD/SD/MD/DD/CD/HD, AE/SE/ME/DE/CE/HE, AW/SW/AU/SU, LCDR/LPDR/LNDR) | Turn each case into one of our unit tests (start memory, start registers, instruction bytes, expected end state). Check every expected value against the Principles of Operation first. The random HFP cases compare against a host 64-bit float, which has fewer mantissa bits than an HFP long - those are NOT an authority | yes |
| Cornwell S370 io_test.go | Go tests that run channel programs (SIO, TIO, sense, chaining, length errors and more) - 33 test functions | MIT | https://github.com/rcornwell/S370/blob/main/emu/cpu/io_test.go | Yes, I/O and interrupts | SIO/TIO/HIO/TCH, CCW chaining | Phase 2/3: same idea with our channel | yes |
| Cornwell S370 disassemble_test.go, assembler_test.go | Text in / text out tests for a disassembler and a small assembler (14 and 13 functions) | MIT | https://github.com/rcornwell/S370/tree/main/emu | No (host side) | instruction formats | Cross-check our disassembler; mnemonic spelling may differ | yes |
| Hercules float (.asm/.core/.list/.tst/.pdf) | Guest program: HFP tests built from the examples in Appendix A of the Principles of Operation. Runs in BC mode under archlvl 370 | QPL 1.0 (Hercules). Not MIT, file has no public-domain line. Do NOT copy into the repo; load it from the media folder at test time | https://github.com/SDL-Hercules-390/hyperion/blob/master/tests/float.asm | Only LPSW to stop (a disabled wait PSW tells pass/fail) | AE, AU, DER, HDR, MDR, CDR, LD/LE/STD/STE, plus BC/BCT/CLC/CLI/MVI | Phase 1: load float.core at 0, run until the disabled-wait PSW, check the PSW address and the result fields named in float.list | yes |
| Hercules bc-ilc | Checks the instruction length code stored on program interrupts in BC mode, archlvl 370 | QPL 1.0, do not copy | .../tests/bc-ilc.asm | Yes - expects specification, addressing and data program checks | CL, CLC, CLCL, CP, MVC, STCM with bad operands | Phase 2 (interrupts) | yes |
| Hercules skey370 | Storage key instructions, "pure System/370 only" | QPL 1.0, do not copy | .../tests/skey370.asm | Yes - privileged, program checks; LCTL | SSK, ISK, RRB, TPROT, SSM, STIDP, ICM/CLM | Phase 2 | yes |
| Hercules CLCL | CLCL with unaligned buffers | QPL 1.0, do not copy | .../tests/CLCL.asm | Only stop by PSW, but it is built for archlvl 390 (ESA PSW) | CLCL, MVCL | Later; needs re-assembling for S/370 | yes |
| Hercules CLCL-et-al | CLCL, MVCIN, TRT | QPL 1.0, do not copy | .../tests/CLCL-et-al.asm | Uses I/O setup macros and STCK; built for archlvl 390 | CLCL, MVCIN, TRT, ED, AP/MP/ZAP, CVD, EX | Later | yes |
| Hercules channel-370.txt | Console script that stores annotated machine code: PSWs + a channel program to a 3420 tape | QPL 1.0, do not copy | .../tests/channel-370.txt | Yes, I/O + interrupts | SIO, CCWs | Phase 3 channel bring-up | yes |
| Hercules 1403.tst, 3211, tape | Printer and tape guest programs | QPL 1.0, do not copy | .../tests/ | Yes, I/O (tape and 3211 run under z/Arch) | channel I/O | Phase 3 (1403.tst is S/370) | yes |
| Hercules other tests (about 300 files) | Mostly ESA/390 and z/Architecture tests (BFP, vector, crypto, string instructions) | QPL 1.0 | .../tests/ | varies | not S/370 | Not useful for S/360/370; archlvl 370 also in GH615 (needs disks), fix-page (MVS assist), BEAR, brc (BRC is not an S/370 instruction), mvcle, mainsize, cr, the tape/printer scripts | no |
| MicroSim360 test_progs (hello.deck, echo.deck, crd2consl.deck/.ipl, diag1.tap, test30/50 configs) | Card decks and a tape image meant to be IPLed on a Model 30/50 | Repo MIT. The decks and tape may hold IBM content; origin is not stated. Do not copy | https://github.com/rcornwell/microsim360/tree/master/test_progs | Yes, IPL from card reader or tape | whole machine | Phase 3: IPL tests. diag1.tap is the same file in the S370 repo (same md5). What diagnostics are on it I could not read without running something | yes |
| Shirriff 360/50 simulator instructions.html | 289 browser (QUnit) tests of single instructions, many HFP | NO licence = all rights reserved. Read only, never copy | https://github.com/shirriff/ibm-system-360-50-simulator/blob/main/js/tests/instructions.html | No for most | integer, decimal, HFP | Second opinion when a case is in doubt (the Cornwell cases name this author as their origin) | yes (read only) |
| SIMH IBM360 (Cornwell, rcornwell/sims) | Emulator | - | https://github.com/rcornwell/sims | - | - | Has no test folder (checked the file list). Nothing to take | no |
| wfjm/s370-perf | Instruction timing benchmark that runs under an OS | GPL-3.0 | https://github.com/wfjm/s370-perf | Yes (OS) | many | Not a pass/fail test | no |

## Not found

- No JSON or similar instruction test vectors for S/360/370, HFP or packed decimal.
- No IBM instruction-test diagnostic decks I could confirm online: bitsavers refuses
  automated fetches (403), so its diagnostics folders were not checked.
- Hercules has no "hfp" test folder; `float` is its only HFP test for S/370. Its "ieee" tests
  are binary floating point (bfp-*), which S/370 does not have.

## Phase 1 (no interrupts, no I/O): use first

1. Our own small programs, assembled with SATK ASMA (`-t s360` or `-t s370`), expected
   values taken from the Principles of Operation. Copyright is ours.
2. Cornwell cpu_test.go cases (MIT), converted to our unit tests, each checked against the
   manual. Skip the PSW/key/SVC cases and the random host-float cases.
3. Hercules float.core, loaded from the media folder (QPL, not copied), run until the
   disabled-wait PSW. Needs LPSW only.
4. Shirriff instructions.html, read only, to settle a case where 1 and 2 disagree.
5. Hercules CLCL, once re-assembled for S/370 with ASMA.

Later phases: bc-ilc and skey370 (program interrupts, keys), then Cornwell io_test.go,
channel-370.txt, 1403.tst and the MicroSim360 decks and tape (channel I/O, IPL).
