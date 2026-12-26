# Handoff — Apple II + MOS6502 (session ending 2026-06-18)

## Headline
**Apple II now boots real Apple DOS 3.3 to the Applesoft `]` prompt over the Disk II.**
Root cause of the long-standing failure was an **MOS6502 CPU bug**, not GCR/disk.

## What was done (all committed + pushed to master)
| Commit | Summary |
|---|---|
| `a88b05a42` | MOS6502: indexed-read phantom soft-switch read fix + RMW dummy-read parity + store/RMW page-cross cycle split |
| `23cd5c912` | MOS6502: per-cycle bus-trace validation harness + `cycle-fix.md` + README |
| `231be8456` | Apple II: 6-model family + peripherals (slot bus, cassette, Disk II GCR) src |
| `0bf09c8af` | Apple II: tests incl. real DOS 3.3 Disk II boot regression + boot diagnostics |
| `10385d9fe` | Apple II: `testing-guide.md` |

The CPU bug: `LDA $C08C,X` (X=slot*16 → `$C0EC`) did an unconditional dummy read at
the *base* `$C08C` — a Language-Card soft switch — banking the Monitor ROM out, so
boot0's `JSR $FE89` hit `$00`=BRK→`$0000`. Fixed to the silicon/MAME rule
(page-cross-only dummy read at the un-fixed address; unconditional for RMW).

## Test status (verified)
- MOS6502 SingleStep **state**: 256/256 opcodes (~2.56M cases) green.
- MOS6502 **bus-cycle** survey: 96/256 opcodes cycle-exact, 160 diverge (logical
  model, missing internal dummy cycles) — informational, documented in `cycle-fix.md`.
  **Decision: deferred (Option A); revisit ~2028 / only if a cycle-exact machine needs it.**
- Apple II: 93/93 (incl. the DOS-boot regression).
- How to run everything: `testing-guide.md`.

## Peripherals status (master plan: `src\docs\architecture\appleii-peripherals-plan.md`)
- DONE: Phase 1 Game I/O, 2 Cassette (mechanism), 3 Slot bus, 5 Disk II (boots DOS).
- **NOT done — next work:**
  - **Phase 6 Mockingboard** — full plan in `mockingboard-plan.md`. Target =
    Mockingboard C, slot 4, 2× MOS6522 + 2× AY-3-8910 (both chips exist), stereo.
  - **Phase 4 ProDOS/SmartPort** — real ROM sources found (NEVER synthesize):
    Apple II SCSI Card `341-0437-A` rev C (reuses NCR5380) or open-source TJBoldt
    ProDOS ROM Drive. See the plan.
- **Both P4 & P6 are blocked on the same 2 slot-bus gaps:**
  1. Writable `$Cn00`-page card I/O (`AppleIIMemoryMap` drops writes there today).
  2. Card→CPU IRQ aggregation (`IAppleIICard`/`AppleIISlotManager` have no IRQ).

## Architecture debt surfaced (cross-machine)
The NuGet migration **lost the config-driven controller/card attach** (legacy
`MachineConfig.json` tiers 2-3). Only `MachineBase.AddController` survived;
`CreateController` is never called. Three parallel card mechanisms exist, none give a
generic per-slot address-decoded bus. Generic restore plan is in the peripherals
plan ("Slot-bus infrastructure") — promote Apple II slot concepts into a reusable
`IExpansionSlotBus`/`ISlotCard` in `Machines.Base`.

## ⚠️ Concurrency warning for the next session
This session ran in the shared main worktree **while other agents were committing to
`master`** (MacIIci, C64, Dragon, and an Apple II "register a Disk II floppy slot"
commit). HEAD moved ~52 commits past mine mid-session. **Before editing shared Apple
II files (`AppleIIMemoryMap.cs`, `AppleIIMachine.cs`, `AppleIISlotManager.cs`) check
who else is in-flight, or work on a branch/worktree.** The uncommitted
`CpuMOS6502.cs` (RDY hook) + `Cpu6502RdyTests.cs` in the tree are **another agent's
C64 work — do not touch/commit.**

## Recommended next step
Build Phase 6 Mockingboard (user wants it): start with the 2 generic slot-bus gaps
(writable `$Cn00` I/O + card IRQ), then the card (2×6522+2×AY), then audio. Source
the exact 6522-PortB→AY BDIR/BC1 mapping from a reference (clean-room; don't guess).
