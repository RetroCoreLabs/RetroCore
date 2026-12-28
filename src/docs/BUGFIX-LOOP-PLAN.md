# Bug-fix loop — living plan

**Next:** nothing is blocked on me. Both remaining items need Ronny - the host-slice unit
mismatch (item 2) is a shared-host change, and the C128 SPRDEF report needs his eyes on the
window.

This file holds OUTSTANDING work only. Finished items are deleted, not ticked — the git log is
the record of what landed.

---

## 1. C128 SPRDEF — machine side is proved correct; the UI is not checked (OPEN-BUGS B1)

Closed as far as the emulator goes. SPRDEF switches the VIC to bitmap mode and draws a grid
exactly 24 cells wide and 21 tall with solid right and bottom borders - the real sprite editor.
Locked in by `C128SprdefEditorTests.Sprdef_DrawsTheSpriteEditorGrid`. The legacy VIC was
compared and computes identical addresses, so the chip was never the difference.

What is left is only this: **does the Avalonia window still show something wrong?** If it does,
the fault is host-side like B4 and B5 were. Nothing further can be measured from inside the
emulator, so this needs Ronny to look.

## 2. Host slices are sized in INSTRUCTIONS but device intervals are in CYCLES

Done. The desktop host runs a slice until the scheduler has counted its clocks, and the Atari ST
paces its chips by the clocks of the 68000 since 2026-12-27. The text below is how it was.

This is the real finding, and it is Ronny's call because the fix touches the shared host and so
every machine.

`EmulationEngine` sizes each frame as `CpuClockSpeed / TargetFps` **instructions** - 79 500 for
the PC/XT at 4.77 MHz. That is only the right number if one instruction is one cycle.
Meanwhile `RegisterDeviceByFrequency` turns every device's rated frequency into an interval in
CPU **cycles**. The two halves are in different units, and machines paper over it by ticking the
wheel once per instruction, which silently redefines a "cycle" as "an instruction".

The consequence: the CPU runs at `CpuClockSpeed` INSTRUCTIONS per second rather than cycles, so
an 8088 retires 4.77M instructions a second where a real one manages about 0.33M - roughly 20x
too fast - while the peripherals keep their correct wall-clock rates.

**Do not "fix" this one machine at a time.** Pacing a machine's wheel by cycles under an
instruction-sized budget makes it worse, not better:

  - PC/XT: tried, measured, reverted. The PIT fired **19.48x too often per frame** - a
    racing DOS clock.
  - Atari ST: tried, reverted for the same reason. Currently moot there anyway (see item 3), but
    it would bite the moment that changed.
  - PCAT: reverted this same change earlier, independently, when its speaker overran.

The actual fix is to size the host's slice in CYCLES - run until the CPU has consumed
`CpuClockSpeed / TargetFps` cycles - and then pace every machine's wheel by cycles to match. That
makes both the CPU rate and the device rates correct together. It needs the CPU to report real
cycle counts, which on 68K means item 3 first.

Guarded in both directions by `Xt8086SchedulerPacingTests.PitTicks_AtItsRatedRate_ForOneHostFrame`
and `AtariStSchedulerRateDiagTests`. Both
assert the RATE rather than the pacing, so they stay correct whichever way the muddle is
eventually resolved.

## 2b. TWO SHIPPED MACHINES MEASURABLY RUN FAST ON THE DESKTOP

Done with item 2. The text below is how it was.

Found by sweeping every machine rather than the one that was suspected. Both are cycle-paced
with no cycle throttle of their own, which is the combination that breaks:

  - **Commodore LCD - 3.80x too fast.** 16 666 instructions (one host frame) advanced the wheel
    63 350 ticks where it owes 16 667. **This one is mine, from this session.** It is almost
    certainly why the machine "suddenly felt responsive" after that change: the keyboard scan
    went to roughly 228 Hz against its rated 60.
  - **BBC Micro - 3.40x too fast.** 33 333 instructions advanced the wheel 113 266 ticks where
    it owes 33 333. Pre-existing, not from this session.

**Why the combination matters.** The desktop `RunLoop` runs one frame's worth of INSTRUCTIONS
and then sleeps to the 60 Hz frame period. It does not pace by cycles - that is `TickFrame()`,
the WASM path, which accrues owed cycles from real time and subtracts `Cpu.TotalCycles` actually
consumed. So on the desktop a machine's real-world speed comes from the CPU's own
`DelayClockSpeedTicks` throttle. Machines that have one (C64, C128, Apple II, CoCo, Dragon,
Tiki-100, TDV-2215, Spectrum) set their own pace and are fine cycle-paced. Machines without one
are paced only by the instruction-sized frame budget, so pacing their wheel by cycles runs them
fast by the average cycles-per-instruction.

Note the two host paths disagree: an instruction-paced wheel is right for desktop and wrong for
WASM, and vice versa. That is the same unit mismatch as item 2, seen from the other end.

**Not fixed, deliberately.** The Commodore LCD one is a behaviour change Ronny personally
noticed and liked, so reverting it is his call rather than mine - the honest fix is to put the
machine back at its rated speed AND fix the input responsiveness properly, rather than leaving
the whole machine running fast to mask it. The BBC Micro one is the same one-line question.

Measured by `CommodoreLcdHostFrameRateDiagTests` and `BBCMicroHostFrameRateDiagTests`, both
`[Explicit]` reports. Note the existing `CommodoreLcdSchedulerRateTests` CANNOT see this: it
measures against the CPU's own cycle counter, which is true by construction once the wheel is
cycle-paced.

## 2a. The pacing sweep is COMPLETE - exactly two machines are wrong

Out of date since the 68000 core counts clocks (2026-11-03): from then on the Atari ST was wrong,
and mended 2026-12-27.

Every machine was checked, not just the suspected ones, and the result partitions cleanly. This
is recorded so nobody repeats the sweep:

  - **68K machines** (Atari ST, Sun-2, Sun-3, Mac Classic, Mac IIci): `ExecuteOne` returns 1
    because of `FastMode`, so they are instruction-paced whatever their loop says - including the
    ones written as a per-cycle `for` loop. Correct for the desktop. Moot until item 3.
  - **Self-throttling machines** (C64, C128, Apple II, CoCo, Dragon, Tiki-100, TDV-2215,
    Spectrum): cycle-paced AND call `DelayClockSpeedTicks`, so they set their own real-world
    pace. Correct.
  - **Unthrottled, instruction-paced** (PC/XT, PC/AT): matched to the instruction-sized
    frame budget. Correct on the desktop.
  - **Unthrottled, cycle-paced** (Commodore LCD, BBC Micro): nothing sets their pace but the
    frame budget, and their wheel is in different units from it. **These two, and only these
    two, run fast.** Measured at 3.80x and 3.40x.

There is no machine with the OPPOSITE fault - a self-throttled CPU with an instruction-paced
wheel, which would run its devices slow. C128 and Dragon 64 look like that to a grep because
they call `ProcessTick()` inside a `for` loop over the cycle count; both are cycle-paced and
correct. C128 additionally halves the tick rate in 2 MHz fast mode so its chips keep the same
real-time cadence, which is right.

## 2c. An unidentified flaky test in the BBC Micro suite

Observed once, 2026-09-11: the BBC Micro suite reported 182 passed / 1 FAILED. Re-run with no
code change in between: 183 passed, 0 failed. So it is a flake, not a break.

Which test it was is NOT known - the first run was in quiet mode, which prints the count but not
the name, and the detail is gone. Recorded here so the next occurrence starts with context
instead of from nothing. **Run this suite with `-v n` when chasing it**, so a failure names
itself the first time.

A flake matters beyond the one test: it makes every green run on this suite slightly
untrustworthy. Not hunted further here - catching it again could take many five-minute runs, and
that is a poor use of an unattended loop.

## 3. 68K cycle counting — parked, deliberately

Done for the 68000: the core counts clocks since 2026-11-03. The text below is how it was.

`FastMode=true` in `src/CPU/RetroCore.CPU.MC68K/src/RetroCore.CPU.MC68K.csproj`
compiles cycle counting out, so `ExecuteOne` returns 1 and **no 68K machine can be cycle-paced**
— Atari ST, Sun-2, Sun-3 and every Macintosh. The csproj records that turning it off makes the
Mac IIci stop painting its desktop.

This is emulation work, not a flag flip, and it is NOT on this loop's list. It is written down
so the next person who finds a per-instruction scheduler wheel on a 68K machine does not spend
a session on it. `AtariStSchedulerRateDiagTests` reports the situation and starts checking for
real on its own if the flag ever changes.

Sun-2 and Sun-3 still pass `ProcessTick()` rather than the cycle count. Left alone on purpose:
the change would be inert exactly as the Atari ST one is, and it would mean touching two
machines I have no baseline for (the Sun-3 suite alone runs ~35 minutes) for no behaviour
change. Worth doing only alongside the FastMode work.

## 4. Remaining OPEN-BUGS entries

B2-B6 are marked fixed. B1 is the only one still open. If the list is genuinely exhausted, the
loop's next-best use is the current branch's PR — CI, review threads, and whether the branch has
fallen behind `master`.

---

## Standing limits on this loop

- **No UI automation.** The Avalonia host is not running, and I do not start or drive one
  without being asked. Everything so far is headless tests.
- **Other sessions' files are not mine.** The ND-100/ND-500 and ND5000 work in `git status`
  belongs to another session and is never staged into these commits.
