# PC/AT Award 286 BIOS "REFRESH TIMING" POST — diagnosis + fix (2026-07-02)

Full path: `src\docs\architecture\pcat-refresh-timing-diagnosis.md`

## RESOLUTION (fixed 2026-07-02)

Two independent fixes, both moving the PC/AT to the SAME standard the rest of the
ecosystem uses (an earlier `I8259` falling-edge-IRR experiment was tried and then
**reverted** — the standard-pacing fix below made it unnecessary):

1. **Refresh POST — `PcAtMachineBase.Run` now advances the scheduler with the standard
   `DeviceScheduler.ProcessTick()` (one tick per instruction), like every other machine**
   (it was the lone machine using `ProcessTicks(cycles)`). With instruction-paced timing
   the BIOS's counter-0 sync spin lands on a full counter-0 period, so the refresh poll
   loop spans a full window and **DX = 1724** (was 859), inside `1372 < DX <= 2287`. DX is
   a ratio of two PIT-derived intervals, so it is unchanged by the pacing unit. This also
   fixed the "AT runs slow / audio white-noise": the cycle-paced deviation made the host
   over-run the 286 ~16× per frame (stutter + audio-ring overrun).

2. **Fixed-disk POST hang — `I8259` cascade re-trigger.** Setting the CMOS fixed-disk type
   (so FDISK sees C:) made the BIOS run hard-disk POST, which hung waiting for IRQ14. The
   master PIC's IR2 (cascade) is edge-latched: once acknowledged it never re-latched while
   the slave's INT line stayed high (IRQ8 held it high), so a second slave request (IRQ14)
   was stuck. Fix: `I8259.RefreshCascade()` — a master samples its slave's INT output as a
   LEVEL on the cascade IR line, re-latching IR2 whenever the slave has an unmasked,
   not-in-service request. POST now completes with a disk mounted (IRQ14 delivered).

Validation: `I8259Tests`/`I8253Tests` 78/78, PC/XT input 13/13, PCAT unit
(smoke/keyboard/HDD/hardware/refresh) 26/26, Ibm 55/55. Only `PcAtMachineBase` (286/386)
and `PcXtMachine` (XT) construct these chips; the XT has no slave PIC so the
cascade change is inert for it.

## TL;DR (original diagnosis)

The Award 286 `REFRESH TIMING ERROR` is **NOT** an 80286 CPU cycle-model issue
(the classification in the handoff is falsified by measurement). It is a
**counter-0 / IRQ0 / master-PIC synchronisation** issue: a **stale pending IRQ0**
(`IRR=0x01`) fires the instant the BIOS unmasks IRQ0, mid-period, which makes the
refresh-count loop span only **half** the counter-0 window it is designed to span.
DX therefore comes out at ~half the correct value (859 vs the ~1720 the BIOS
requires), and the POST fails.

All numbers below are measured from the real ROM
(`sweep_award286.rom` / 86Box `award286/award.bin`), captured by the
`[Explicit]` test `PcAtRefreshTimingTests.Award_refresh_timing_DX_is_in_the_BIOS_pass_window`.

## The test, decoded straight from the ROM

Refresh-timing setup + measurement (F000 segment):

```
03AF cli
03B0 mov [0x0020],0x03E0          ; IRQ0 vector → first handler at 03E0
03B6 mov al,0xC2 ; out 0x43       ; 8254 read-back: latch counter-0 count+status
03BC in 0x40 ×3 → bl,cl,ch        ; bl=status(OUT in bit7), cx=count
03CE test bl,0x80 ; jne 03B6      ; wait while counter-0 OUT high
03D3 cmp cx,0x0500 ; jb 03B6      ; wait while count < 1280
03D9 mov al,0xFE ; out 0x21       ; unmask IRQ0 only
03DD sti
03DE jmp 03DE                     ; SPIN — wait for IRQ0 #1 (align to a counter-0 edge)
—IRQ0 #1 → 03E0—
03E0 mov [0x0020],0x0400          ; IRQ0 vector → second handler at 0400
03E6 xor dx,dx                    ; DX = refresh-cycle counter
03E8 add sp,6 ; out 0x20 (EOI) ; sti
03F0 in 0x61 ; test al,0x10 ; jne 03F0   ; wait bit4 → 0
03F6 in 0x61 ; test al,0x10 ; je  03F6   ; wait bit4 → 1
03FC inc dx ; jmp 03F0            ; count one refresh cycle, loop until IRQ0 #2
—IRQ0 #2 → 0400—
0400 add sp,6 ; out 0x20 ; out 0x21,0xFF   ; EOI, mask all
040B cmp dx, cs:[E73C] (=0x08EF=2287) ; ja 0419  → error if DX > 2287
0412 cmp dx, cs:[E73E] (=0x055C=1372) ; ja 041F  → PASS if DX > 1372
0419 mov si,0F138 ; call EE70     ; "REFRESH TIMING ERROR"
```

Pass window (thresholds read straight from ROM bytes at cs:[E73C]/[E73E]):
**`1372 < DX <= 2287`**.

The `03DE` spin is a *deliberate synchronisation*: it aligns the start of the
count to a counter-0 IRQ0 edge, so the poll loop then measures refresh cycles over
**exactly one full counter-0 period** (IRQ0 #1 → IRQ0 #2).

## Measurements (floor unchanged, as shipped)

| Quantity | Measured | Expected / note |
|---|---|---|
| Counter-0 period (IRQ0 window) | ≈ 64560–64889 PIT ticks | ≈ 65536 (mode 3, reload 0) — correct |
| Counter-1 period (refresh toggle) | ≈ 18.82 PIT ticks | ≈ 18 (mode 2, reload 18) — correct |
| bit-4 (port 61h) generation | toggles on each counter-1 falling edge → 50 % square, period ≈ 37.64 ticks | correct: a 1-tick OUT1 pulse would be unsamplable, so real AT hardware divides it to a square |
| **Predicted DX if loop spans a FULL window** | **≈ 1716–1724** | **in the pass window** |
| **Actual poll-loop duration** | **≈ 32351 ticks (≈ half the window)** | the bug |
| **Actual DX** | **859** | half of ~1720 → `< 1372` → ERROR |

## The CPU cycle model is NOT the lever (proven)

Sweeping the 80286 prefetch floor (`CycleTables.PrefetchBaseFor`):

| 286 floor | DX |
|---|---|
| 200 (absurdly slow) | 13 |
| 7 (as shipped) | 859 |
| 0 (datasheet/MAME) | 862 |

A 3× cut in per-instruction cost moved DX by **3**. DX **saturates ~862** as CPU
speed → ∞. The poll loop already catches every bit-4 edge — there is no aliasing.
DX is the PIT-derived `window / period` ratio, which is CPU-clock-independent. **No
CPU-timing change can bring DX to 1372.** (The datasheet-aligned `floor = 0` is a
legitimate accuracy improvement in its own right — it matches MAME's no-separate-floor
model — but it does not fix this POST and was reverted to keep the change set honest.)

## Root cause (measured, not inferred)

At the `03D9 out 0x21,0xFE` unmask, the master PIC state is:

```
IRR=0x01  IMR=0xFE  ISR=0x00
```

`IRR bit0 = 1` — a **stale** IRQ0 request, latched from a counter-0 rising edge that
occurred while IRQ0 was masked, and never acknowledged. Consequences:

- unmask → IRQ0 #1 fires **≈ 18 ticks later** (essentially immediately), at counter-0
  phase **≈ 32560 ticks past the last rising edge** (mid-period), NOT at an edge.
- The `03DE` sync spin is defeated: instead of waiting for a real rising edge, the
  loop starts mid-period.
- IRQ0 #2 is the next *real* rising edge, ~32351 ticks later → the loop spans **half**
  a period → DX = 859 = ~half of the correct ~1720.

The `I8259` model is spec-faithful: an edge latched into IRR while masked is held and
fires on unmask (real 8259A behaviour). So the defect is *upstream*: **on real
hardware IRR bit0 is CLEAR at unmask** (the last counter-0 edge before the mask was
serviced/acknowledged, or no edge was pending), so IRQ0 #1 waits for a real rising
edge and the loop spans a full 65536-tick period → DX ≈ 1741 (pass). Our boot leaves
IRR bit0 stale.

Why stale in our emulation but not on real silicon is the open question — most likely
the **per-instruction `DeviceScheduler.ProcessTicks` batching** delivers the counter-0
rising edge on the "wrong side" of the BIOS's IMR write (edge lands inside the masked
window instead of being serviced just before it), leaving an unacknowledged IRR bit.

## Fix options (ranked; all touch the shared I8259/I8253 path — validate against
## PCAT 286+386 and PC/XT XT, plus I8259Tests / I8253Tests)

1. **Interrupt-delivery ordering (most correct, medium risk).** Make the counter-0
   edge → CPU-service ordering match real hardware so no stale IRR accumulates across
   the BIOS's mask/unmask during POST. Likely in how `ProcessTicks` interleaves PIT
   edges with CPU IMR writes / IRQ acknowledge. Highest fidelity, needs care.
2. **Mode-3 counter-0 IRQ modelling (medium).** dosbox-x notes mode-3 "enables and
   disables IRQ all the time (not handled)". Modelling the mode-3 line behaviour so a
   stale masked edge is re-evaluated against the live OUT level at unmask could clear
   the phantom. Changes 8259/PIT semantics — must not regress edge-triggered users.
3. **Do not "fix" by scaling CPU cycles or by a BIOS-specific hack** (explicitly out of
   scope; proven ineffective anyway).

## Regression surface

Only `src\Machines\IbmPc\RetroCore.Machines.PCAT` (286/386) and
`src\Machines\IbmPc\RetroCore.Machines.PCXT` (XT) construct `I8259`/`I8253`.
Any change must keep green: `I8259Tests`, `I8253Tests`, the PCAT `Refresh_*` chip
tests, the PCAT boot/smoke tests, and the PC/XT tests (currently 39/39).

## Artifacts (all `[Explicit]`, ROM-gated)

- `PcAtRefreshTimingTests.cs` — boots the ROM, captures DX at the `0409` verdict,
  measures both PIT intervals, the loop duration, and the PIC state at unmask.
- `AwardRefreshDisasmTests.cs` — static ROM disassembly of the poll loop + setup.
- `PcAtSpeakerToneTests.cs` — the beep regression (separate fix, already landed).
