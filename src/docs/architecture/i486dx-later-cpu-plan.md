# Plan: a later 486 DX as a second 486 CPU type

**Next:** the board setting that picks which 486 is fitted (phase 1, last item), then phase 5.

## Where it stands (checked 2026-12-26)

- Two 486 types exist: `CpuLevel.Intel80486 = 5`, the early 486 (SX, or DX with
  `Cpu8086.FitMathUnit`), and `CpuLevel.Intel80486DX = 6`, the later 486 DX with CPUID (an
  SL Enhanced Intel486 DX). There is no DX2.
- The later 486 DX has: CPUID at `0F A2`, the ID flag (POPFD and IRETD can change it), its
  signature 0415h in EDX after reset, CR4, and the math unit always fitted. It takes the
  486's clock counts. Tests: `Later486DxTests`; `X486Tests` runs on both 486 types.
- Sources: CPUID, the ID flag and the reset signature are from Intel's "SL Enhanced Intel486
  Microprocessor Family" data sheet addendum (241696-002, November 1993, sections 5.4 and
  5.4.1). NOT from Intel, and in `BUGS.md` by name: the stepping digit of the signature, and
  CR4 (taken from the DOSBox-X and MAME sources at the owner's word, 2026-12-26).
- The plain 486 model (`PcAt486Machine`, Bochs BIOS) is on the later 486 DX and boots again:
  `Boot_486_runs_bochs_bios_and_records_post_progress`, `Boot_486_from_pcdos_floppy` and
  `Boot_486_from_ide_harddisk` are green. The AMI CS4031 board keeps the early 486.
- Open: one board cannot yet be switched between the two 486 types. The processor type is
  fixed when the processor object is built, and the PC/AT builds it once; today the choice
  is made by picking the model.

## Why this plan exists

On 2026-11-10 the owner decided:

- the 486 the emulator has now (`CpuLevel.Intel80486`) is an **early 486 SX**, which is the
  processor the i486 Programmer's Reference Manual (1992) describes. It has no CPUID
  instruction, no ID flag in EFLAGS, no CR4 and no math unit. A program tells it from a 386
  by the AC flag (486prm.txt lines 5225-5227).
- a **later 486 DX**, which has CPUID, the ID flag, CR4 and a math unit, is added as a
  **separate CPU type**, step by step. The early 486 SX stays as it is, so both can be picked.

What the early 486 SX change did (tests in `Early486Tests`):

- `0F A2` (CPUID) is an invalid instruction on the 486; the CPUID handler is kept in
  `InstructionsX486.cs` for this plan, and its answers stay pinned in `X486Tests`.
- POPFD and IRET can no longer change EFLAGS bit 21 (ID) on any CPU.
- MOV to or from a control register other than CR0, CR2 and CR3 is an invalid instruction.
  OUR READING: the 1992 manual names no fault for this; Intel's later manuals give #UD.
- the math unit was already absent: ESC instructions with EM clear are skipped. What a real
  486 SX does then is not written in the 1992 manual (see `Nuget/BUGS.md`).

## Phase 1 — the new CPU type (in since 2026-12-26, except the board setting)

- Add a new value to `CpuLevel`, after `Intel80486` (for example `Intel80486DX = 6`). Every
  `cpu.Level >= Intel80486` test then covers both 486 types without change.
- Cycle counts: the `[Cycles]` attributes are keyed by CPU level. Decide, from the manual,
  whether the DX uses the 486 counts as they are (the 1992 tables are for the DX) and make
  the cycle-label test cover the new level.
- A PC/AT board option that picks which 486 is fitted, as a machine setting (command line,
  ini key and help line, per the runtime-options rule). The default stays the early SX.
- Tests: the new level builds a dispatch table; every 486 instruction test runs on both.

## Phase 2 — CPUID, the ID flag and CR4 (in since 2026-12-26)

What was found: Intel's addendum gives family 4 and model 1 and sends the reader to Intel for
the stepping; no Intel document found gives this part a CR4 (`BUGS.md` has both).

- Install `OpCpuid_0FA2` at `0F A2` for the DX level only.
- Let POPFD and IRET change the ID flag on the DX level only.
- Give the DX level CR4 (MOV to and from CR4). Find from Intel's documents which CR4 bits a
  486 DX with CPUID has (for example VME and PSE on later steppings) and which are reserved;
  write the source next to each bit.
- Pick the CPUID answer (family, model, stepping, feature bits) from a named real part and
  cite where the numbers come from. The present handler answers family 4, model 0,
  stepping 0, math unit only; check that against a real part before keeping it.

## Phase 3 — the math unit (in since 2026-11-18)

Built in `CPU.Intelx86/src/MathUnit/` on the 80-bit SoftFloat format
(`Common.SoftFloat`, `ExtF80`, translated from Berkeley SoftFloat 3e with its 8086
specialization), never through a host `double`. Fitted with `Cpu8086.FitMathUnit(true)`
(80486 only; the 80287 and 80387 coprocessors are not modelled). Tests: `X87MathUnitTests`.

- 3a-3c done: registers, tag/status/control words, FINIT and the reset state (data sheet 6.5),
  every load and store format (real, extended, integer, BCD), add, subtract, multiply, divide,
  compare, square root, FPREM/FPREM1, FSCALE, FXTRACT, FRNDINT, constants, the four rounding
  modes and precision control, the six exceptions, stack faults, FSTENV/FLDENV/FSAVE/FRSTOR in
  the 16- and 32-bit layouts, the CR0 NE / EM / MP / TS rules, and the 486 clocks of each
  instruction (`X87Clocks`, i486 PRM Table 10.3).
- 3d done in part: the transcendental instructions follow every documented part (ranges,
  special values, condition codes, the 66-bit pi reduction), but Intel does not publish the
  algorithm itself, so the last bit can differ from a real chip (`Nuget/BUGS.md`, "Intel x87,
  the transcendental instructions do not run Intel's algorithm").
- 3e: the CPU side is done (#MF with CR0.NE; without it, FERR# at the time the data sheet
  section 7.2.14 gives, and the CPU waits for IGNNE#). The PC/AT side (FERR# to IRQ 13, port
  F0h, the board setting) is in the PC/AT package.
- Open: an unmasked overflow or underflow to a register fails loudly, and four details the 486
  documents do not settle (`Nuget/BUGS.md`, the two "Intel x87" rows).

## Phase 4 — use it (the plain 486 model is on it since 2026-12-26)

- Boot the PC/AT boards that need a DX (a BIOS or OS that runs CPUID, or uses the math unit)
  with the DX type selected, and lock each with a boot test.
- Put the plain 486 model (`PcAt486Machine`) on the DX, so the Bochs BIOS finds CPUID and the
  three red boot tests above go green.

## Phase 5 — the 486 DX2

The DX2 is a 486 DX whose core runs at twice the bus clock (for example 66 MHz inside a
33 MHz board). Not started; it needs the DX first.

- Find from Intel's documents what differs from the DX besides the clock: the CPUID answer
  (family, model, stepping of a named real DX2 part), and anything else the data sheet lists.
  Write the source next to each difference.
- The doubled clock: the core's cycles run at twice the rate of the board's bus, memory and
  I/O cycles. Model it as the real split (core clock and bus clock), not as a faster CPU
  clock on the same bus.
- A board setting to fit it (command line, ini key and help line), and a boot test on a board
  that takes it.
