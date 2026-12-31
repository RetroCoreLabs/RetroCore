# The history of RetroCore

This repository starts on 26 December 2026, but RetroCore is much older. The first commit was made on
6 February 2021, in an earlier repository that is not public. This page tells what was built there, and when. It ends where the code
moved to GitHub. What came after is in [RetroCore on GitHub](HISTORY-GITHUB.md).

[![The history of RetroCore as a tree that grows from 2021 to 2026](images/retrocore-history.svg)](images/retrocore-history.svg)

Select the picture to see it in full size. The same dates are in [the tree as text](#the-tree-as-text).

## Built twice

Most machines have two start dates, because RetroCore was written two times:

- **The first version**, from February 2021: one large program that held every processor, chip and machine.
- **The rebuilt version**, from 13 February 2026: every processor, chip, bus and machine is a package of its
  own. These packages are what the GitHub repository started with.

The VIC-20, the PDP-11 and the ARM1 exist only in the first version. The Tandy Color Computer, the PC/AT and
the System/370 were only ever built the new way.

## Year by year

| Year | Commits | What happened |
|---|---:|---|
| 2021 | 840 | It began with a 6502, and the Commodore 64 and 128 around it. The BBC Micro and VIC-20 followed, then the Z80 with CP/M, the Tiki-100 and the ZX Spectrum, and the 6809 with the Dragon. The PDP-11 was started between Christmas and New Year. |
| 2022 | 1,130 | The year of the minicomputers. The PDP-11 booted Ultrix and BSD. The Norsk Data ND-100 was started in January and could boot SINTRAN III by September. |
| 2023 | 495 | The 8080 and 8085, the Tandberg TDV terminal, a first RISC-V, and the real start of the 68000. In December a page fault bug in the ND-100 was found after nine months. |
| 2024 | 560 | The 68000 was finished far enough for the first Macintosh, Sun-2 and Sun-3. The ND-100 got SCSI and HDLC. |
| 2025 | 1,016 | The 8086 grew towards the 80486, the ND-500 was started, and the processors were run against large sets of tests. |
| 2026 | 5,529 | The rebuild. Nearly every machine was made again as packages, and SPARC, the PC/AT, a new RISC-V, the ND-5000 and the System/370 were added. |

There are 9,570 commits in all. Part of the spring of 2021 is in it twice,
so the number for 2021 is too high.

## The tree as text

How to read it:

- A date is the date of the commit.
- **started** is the first commit of that part. It can be a small skeleton.
- **partly** means that some of it worked.
- **works** is the commit that first says so: it boots, passes its tests, or is listed as done. It does not
  mean that nothing was left to do. The README of each machine tells what works today.

```text
RetroCore
│
├─ 6502
│  ├─ 6502 processor
│  │  ├─ First version
│  │  │  ├─ 2021-02-06  started  First commit: the framework for a 6502
│  │  │  ├─ 2021-03-15  works    Passes the 6502 functional test
│  │  │  └─ 2021-04-12  works    All undocumented opcodes pass their tests
│  │  └─ Rebuilt
│  │     ├─ 2026-05-02  started  6502 and 65C02
│  │     └─ 2026-06-25  works    65C02 test suites complete
│  ├─ Commodore 64
│  │  ├─ First version
│  │  │  ├─ 2021-02-08  started  First working version of the code
│  │  │  ├─ 2021-03-01  works    VIC-II video chip draws the picture
│  │  │  ├─ 2021-03-03  works    Boots
│  │  │  ├─ 2021-04-02  works    SID sound works
│  │  │  └─ 2021-10-15  works    Data moves between the C64 and its floppy drive
│  │  └─ Rebuilt
│  │     └─ 2026-06-14  works    Boots to BASIC
│  ├─ Commodore 128
│  │  ├─ First version
│  │  │  ├─ 2021-02-17  started  First version of the machine
│  │  │  ├─ 2021-03-31  partly   Boots, with the serial bus bypassed
│  │  │  └─ 2021-05-09  works    Boots without the bypass
│  │  └─ Rebuilt
│  │     ├─ 2026-06-18  works    Boots BASIC 7.0, and C64 mode
│  │     └─ 2026-06-26  works    CP/M Plus boots
│  ├─ BBC Micro
│  │  ├─ First version
│  │  │  └─ 2021-04-22  started  Model B
│  │  └─ Rebuilt
│  │     └─ 2026-06-16  works    Boots to BASIC, reads floppies
│  ├─ VIC-20
│  │  └─ First version
│  │     └─ 2021-04-27  started  Machine and VIC chip (first version only)
│  ├─ Apple II
│  │  ├─ First version
│  │  │  ├─ 2021-05-22  started  Template
│  │  │  └─ 2025-10-01  partly   Video, sound and keyboard parts
│  │  └─ Rebuilt
│  │     ├─ 2026-04-17  started  Moved to the new machine base
│  │     └─ 2026-05-17  works    Listed as done
│  ├─ Commodore LCD
│  │  ├─ First version
│  │  │  └─ 2022-06-14  started  Skeleton
│  │  └─ Rebuilt
│  │     └─ 2026-06-25  works    Boots and runs its built-in programs
│  └─ Apple I
│     ├─ First version
│     │  └─ 2022-11-12  started  Skeleton
│     └─ Rebuilt
│        ├─ 2026-04-19  started  Joins the new machines
│        └─ 2026-05-18  works    Listed as done
│
├─ Z80 / 8080
│  ├─ Z80 processor
│  │  ├─ First version
│  │  │  ├─ 2021-05-22  started  Skeleton
│  │  │  └─ 2025-10-28  works    All 1604 opcodes pass, cycle by cycle
│  │  └─ Rebuilt
│  │     └─ 2026-04-16  started  Own package
│  ├─ CP/M on Z80
│  │  ├─ First version
│  │  │  ├─ 2021-05-26  started  Single-board computer
│  │  │  └─ 2021-05-27  works    CP/M boots and runs
│  │  └─ Rebuilt
│  │     └─ 2026-04-16  started  Machine on the new base
│  ├─ Tiki-100
│  │  ├─ First version
│  │  │  ├─ 2021-05-22  started  Template
│  │  │  ├─ 2021-06-01  works    Boots
│  │  │  └─ 2021-06-08  works    Works with a hard disk
│  │  └─ Rebuilt
│  │     ├─ 2026-04-16  started  Machine on the new base
│  │     └─ 2026-05-17  works    Listed as done
│  ├─ ZX Spectrum
│  │  ├─ First version
│  │  │  ├─ 2021-06-10  started  Emulator started
│  │  │  └─ 2021-06-11  works    Loads and runs saved Z80 programs
│  │  └─ Rebuilt
│  │     ├─ 2026-06-15  works    48K boots
│  │     └─ 2026-06-18  works    128 boots to its menu
│  ├─ 8080 / 8085 processor
│  │  ├─ First version
│  │  │  ├─ 2022-06-19  started  Skeleton
│  │  │  ├─ 2023-01-03  started  Real work begins
│  │  │  └─ 2023-01-08  works    Test program runs without faults
│  │  └─ Rebuilt
│  │     └─ 2026-04-16  started  Own package
│  └─ CP/M on 8080
│     └─ Rebuilt
│        └─ 2026-04-16  works    Runs CP/M 2.2 programs, Zork among them
│
├─ 6809
│  ├─ 6809 processor
│  │  ├─ First version
│  │  │  ├─ 2021-05-22  started  Skeleton
│  │  │  └─ 2021-11-09  works    All opcodes in place
│  │  └─ Rebuilt
│  │     └─ 2026-04-19  started  Own package
│  ├─ Dragon 32 / 64
│  │  ├─ First version
│  │  │  ├─ 2021-05-22  started  Template
│  │  │  └─ 2021-11-15  works    Screen and keyboard work
│  │  └─ Rebuilt
│  │     └─ 2026-04-19  works    Boots to BASIC
│  └─ Tandy Color Computer
│     └─ Rebuilt
│        ├─ 2026-06-15  works    CoCo 1, 2 and 3; boots BASIC and NitrOS-9
│        └─ 2026-06-18  works    CoCo 3 shows the MultiVue desktop
│
├─ PDP-11
│  └─ PDP-11
│     └─ First version
│        ├─ 2021-12-26  started  Processor and machine (first version only)
│        ├─ 2022-02-01  partly   RSTS/E boots, with unexpected traps
│        ├─ 2022-05-13  works    Ultrix boots
│        └─ 2022-05-24  works    BSD 2.9 boots
│
├─ Norsk Data
│  ├─ ND-100 / ND-110
│  │  └─ First version
│  │     ├─ 2022-01-12  started  Empty shell of processor and machine
│  │     ├─ 2022-07-20  works    Boots the instruction test program
│  │     ├─ 2022-09-27  works    SINTRAN III version H boots by this date
│  │     ├─ 2023-09-28  works    SINTRAN III version L boots from both disk types
│  │     ├─ 2023-12-08  works    Page fault bug found after nine months
│  │     ├─ 2024-03-21  works    SCSI controller works
│  │     ├─ 2025-08-30  works    HDLC network link starts and stays connected
│  │     └─ 2026-07-20  works    SINTRAN boots on the ND-120/CX too
│  ├─ TDV terminals
│  │  ├─ First version
│  │  │  ├─ 2023-01-16  started  Tandberg terminal on an 8085
│  │  │  └─ 2025-06-08  works    TDV 2215 works, almost completely
│  │  └─ Rebuilt
│  │     ├─ 2026-09-02  works    TDV 2215 runs its own firmware
│  │     └─ 2026-12-05  works    TDV 2200/9 S runs its own firmware
│  └─ ND-500 / ND-5000
│     ├─ First version
│     │  ├─ 2025-10-11  started  First skeleton
│     │  └─ 2025-12-01  works    20,902 generated instruction tests pass
│     └─ Rebuilt
│        ├─ 2026-07-20  started  ND-5000 that runs its real microcode
│        ├─ 2026-07-28  works    ACCP, the access processor, reaches its prompt
│        ├─ 2026-08-11  started  ND-500 that runs its real microcode (in progress)
│        └─ 2026-08-27  works    Set-up that runs ND-500 programs under SINTRAN
│
├─ Intel x86
│  ├─ 8086 to 80486
│  │  ├─ First version
│  │  │  ├─ 2022-06-19  started  8086 registers and first framework
│  │  │  └─ 2025-08-17  started  Grows from 8086 to the whole x86 line
│  │  └─ Rebuilt
│  │     ├─ 2026-05-17  started  Own package
│  │     └─ 2026-05-18  works    80486 instruction set complete
│  ├─ PC/XT
│  │  ├─ First version
│  │  │  ├─ 2022-06-19  started  Generic 8086 machine
│  │  │  └─ 2025-11-21  partly   BIOS gets through its start-up hang
│  │  └─ Rebuilt
│  │     └─ 2026-06-24  works    Boots PC-DOS
│  └─ PC/AT
│     └─ Rebuilt
│        ├─ 2026-06-26  works    286 BIOS runs its full power-on test
│        ├─ 2026-11-02  works    MINIX 2.0.4 boots
│        ├─ 2026-11-06  works    Slackware Linux 3.3 installs and boots
│        ├─ 2026-11-09  works    MS-DOS 6.22 installs and boots
│        ├─ 2026-11-10  works    Windows 95 installs and shows its desktop
│        └─ 2026-11-11  works    OS/2 Warp 3 shows its desktop
│
├─ RISC-V
│  └─ RISC-V
│     ├─ First version
│     │  ├─ 2022-11-12  started  Framework, ready to be filled in
│     │  └─ 2023-10-21  partly   First RV32I processor
│     └─ Rebuilt
│        ├─ 2026-10-25  started  New processor and machines, 32 and 64 bit
│        ├─ 2026-10-28  works    FreeRTOS boots
│        ├─ 2026-10-29  works    Linux shell, then Debian 13 with its XFCE desktop
│        ├─ 2026-10-30  works    Passes the official architecture test, 918 of 918
│        └─ 2026-10-31  started  JIT: code is translated to x86-64 while it runs
│
├─ 68000
│  ├─ 68000 processor
│  │  ├─ First version
│  │  │  ├─ 2021-11-12  started  Skeleton
│  │  │  ├─ 2023-10-25  started  Real work begins
│  │  │  └─ 2024-08-03  works    68010 added, for the Sun-2
│  │  └─ Rebuilt
│  │     ├─ 2026-02-13  started  The first package of the rebuild
│  │     └─ 2026-03-25  works    68020, 68030, 68040 and 68060
│  ├─ Macintosh 128K to SE
│  │  ├─ First version
│  │  │  └─ 2024-07-17  started  Mac 128K
│  │  └─ Rebuilt
│  │     ├─ 2026-05-16  started  128K, 512K, Plus and SE
│  │     └─ 2026-06-15  works    Mac Plus boots to the Finder desktop
│  ├─ Sun-2
│  │  ├─ First version
│  │  │  ├─ 2024-07-27  started  Framework for the machine
│  │  │  └─ 2024-08-24  works    Sun-2/120 boots its 1.0F PROM
│  │  └─ Rebuilt
│  │     ├─ 2026-05-17  started  Machine on the new base
│  │     └─ 2026-10-23  works    SunOS 4.0.3 boots to login
│  ├─ Sun-3
│  │  ├─ First version
│  │  │  ├─ 2024-07-30  started  First files
│  │  │  └─ 2026-03-28  works    SunOS 4.1.1 boots from disk
│  │  └─ Rebuilt
│  │     ├─ 2026-05-17  started  Machine on the new base
│  │     └─ 2026-05-22  works    SunOS 4.1.1 boots to login
│  ├─ Atari ST
│  │  ├─ First version
│  │  │  └─ 2025-10-02  started  First files
│  │  └─ Rebuilt
│  │     ├─ 2026-05-15  started  Machine on the new base
│  │     └─ 2026-06-12  works    Boots to the GEM desktop
│  └─ Macintosh IIci
│     ├─ First version
│     │  └─ 2026-03-25  started  Machine and its memory map
│     └─ Rebuilt
│        ├─ 2026-05-17  started  Machine on the new base
│        └─ 2026-06-14  works    System 7 boots to the Finder desktop
│
├─ SPARC
│  ├─ SPARC processor
│  │  └─ First version
│  │     └─ 2026-03-25  started  Processor and its first tests
│  ├─ Sun-4c
│  │  ├─ First version
│  │  │  └─ 2026-03-25  started  First SPARCstation
│  │  └─ Rebuilt
│  │     └─ 2026-05-16  started  Machine on the new base
│  └─ Sun-4m
│     ├─ First version
│     │  └─ 2026-03-29  started  SPARCstation 5, 10, 20, LX and Classic
│     └─ Rebuilt
│        ├─ 2026-05-17  started  Machine on the new base
│        └─ 2026-11-01  works    SPARCstation LX boots SunOS 4.1.4 to login
│
├─ Other CPUs
│  ├─ ARM1
│  │  └─ First version
│  │     └─ 2025-12-01  started  Processor only (first version only)
│  ├─ PowerPC
│  │  └─ Rebuilt
│  │     └─ 2026-03-25  started  Processor only, no machine uses it
│  ├─ PIC16C5x
│  │  └─ Rebuilt
│  │     └─ 2026-06-11  started  Small controller chip
│  └─ 8051 (MCS-51)
│     └─ Rebuilt
│        ├─ 2026-11-15  started  Controller chip
│        └─ 2026-11-16  works    Runs the program of a Sound Blaster 2.0
│
├─ IBM mainframe
│  └─ System/360 and System/370
│     └─ Rebuilt
│        ├─ 2026-12-01  started  Processor and generic machines
│        └─ 2026-12-04  works    MVS 3.8J (TK5) boots; log on through a 3705
│
└─ Programs
   ├─ Windows on the PC
   │  ├─ First version
   │  │  ├─ 2021-02-28  started  First window that shows the machine's picture
   │  │  ├─ 2021-03-12  started  SDL2 window
   │  │  └─ 2025-09-18  started  First Avalonia prototype
   │  └─ Rebuilt
   │     └─ 2026-06-14  started  Today's desktop program
   ├─ In the browser
   │  └─ First version
   │     └─ 2021-04-06  works    C64 runs in a web page, slowly
   └─ Tools
      ├─ First version
      │  ├─ 2023-10-11  started  RetroCommander, a file manager for disk images
      │  └─ 2025-10-01  started  Debug Adapter Protocol, for outside debuggers
      └─ Rebuilt
         └─ 2026-04-17  started  Command line with scripts
```
