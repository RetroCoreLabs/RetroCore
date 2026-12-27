# ND-500/5000 Outstanding Fixes — /loop targets (2026-07-30)

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\docs\OUTSTANDING-2026-07-30.md`

State (2026-07-30, after the A1-A3/B1/C1/E/D1 loop): manual coverage **205 pass / 24 fail**;
sweep **21,753 match / 1,636 diverge** (gate green). ENTS false-ISE + the fault-abort bug class are
fixed+committed (both cores). Committed this loop: A1+A2 (ABS/LADDR/RLADDR/BLADDR S-flag, both
repos), C1 (PHYLADR, +72 sweep), E-privileged slice (MacroOracleState.Pia + 15 privileged ops +
freeb + dcc), E-frame/trap/register-block slice (RETK/RETD/IFKRET stand-in + SREGBL decode + RIOM
PIA seed, +71 sweep, +9 green). The remaining **24 reds are all blocked** — see below. Each bullet
is a `/loop` you can paste. Ordered easiest → hardest.

**BLOCKED — needs YOU (Ronny) or another session:**
- A3 (smovn D-type) — PREMISE WAS INVERTED (verified 2026-07-30). It is NOT a functional byte-order
  bug: SMOVN is memory→memory, so a symmetric D codec cancels (regen was byte-identical). The
  functional/golden output is a FAITHFUL copy (CORRECT); the MICROWORD fabricates each D element's
  LOW 32 bits (source `78..7F` → microword low word `2E 2D 2C 2B`, bytes absent from source). Ronny
  adjudicated: fix the MICROWORD D-element low-word write. FIXED + committed (c14878613): the
  micro-controlled ADACT path only latched EA0 on EA_SAVE, so SMOVEDF's low-half word "AA,EAO+MARG(+4)"
  read/wrote a stale EA0 (0x212C) instead of source+4/dest+4. Now EA0 is driven on EVERY ADACT.
  STRING_smovn diverge 160->0; sweep 21789->21949 match, 1636->1476 diverge; no other file changed.
- B1 (commit InstructionHelpers.cs abort guards) — DONE (committed 1eb8d37e6; guards + An:En together).
  The `Read/WriteDoubleValue` string-D helpers now route through big-endian ReadVirtualMemory64/
  WriteVirtualMemory64, consistent with scalar/microword/nd500x.
- D1 (SQRTF native-float codec) — **SQRT FIXED + committed (2914bf43b).** Root cause found by a
  microword-by-microword trace of sqrt(4.0): the non-restoring sqrt RESTORE step (SQRTF_11 @020414 /
  SQRTF_21 @020417 + SQRTD twins) reads A,BMLC=1<<LC one word after the LCDECR word (@020412/@020415)
  and must see the PRE-decrement bit. Per §9.14 line 8555 a decremented LC is clocked at the BEGINNING
  of a later F-cycle, so the mask A-cycle runs before that decrement; the flat model applied LCDECR at
  end-of-word so A,BMLC used 1<<(LC-1) and the root was short by one bit (0xC0700000 vs 0x40800000).
  Fix: A,BMLC compensates for a decrement clocked in the previous word (LcDecrPrevWord), counter stays
  immediate. SqrtF1 green; sweep 21949->21961 / 1476->1464; zero regressions.
- sin/cos/exp (`Transcendental_Value_Manual_OPEN` x3) — ROOT-CAUSED 2026-07-30 (microword trace of
  cos(0.5)), a SEPARATE blocker from sqrt. The argument-reduction step XREDU_F @026106 does
  `AAP2,MUL RF1D*SC7` where RF1D = the reduction constant 2/pi, read from the SRF constant region via
  RFA1 (SINF_CONST @020061: SARG=004200 -> RFA1=0x880, RF1D = Srf[0x880]). In our model Srf[0x880]=0
  (the SRF is all-RAM zero-init; the FPU constant table is never populated), so RF1D=0, the reduced
  argument collapses to 0, the range test @026112 fails and the microprogram bails to BIGARG @026230
  -> IVOZRO @020504 (invalid-op -> zero). cos/sin return 0x00000000, exp saturates.
  CORRECTED FINDING (empirically verified 2026-07-30): the math constants ARE self-contained in the
  microcode - a COLD BOOT (State.Mpc=0 -> IDLE, ~62850 ticks) loads them into the SRF itself: after
  boot 123 cells in SRF 0x800..0x900 are populated (Srf[0x880]=0x3FD17CC2 ~ 1/pi). The single-
  instruction oracle harness (NewCpu jumps to NoopEntry WITHOUT cold-booting) never runs that reset
  init, so the constant region is 0. So step 1 is HARNESS: cold-boot before driving the transcendental
  (no external data, no fabrication - the reset microprogram provides the constants). VERIFIED: after a
  cold boot cos(0.5) no longer bails to IVOZRO - it computes the real reduced argument (aapRes=3F917CC2
  = 1/pi * 0.5 at XREDU_F @026106) and walks the POLLYF coefficient table (srf 0x87D..0x87A). BUT the
  result is still 0: a RESIDUAL bug remains in the POLLYF/AAP polynomial path (an AAP op @~026120
  returns 0 and SC5 collapses to 0 by @026134, ending via SINF_3 @025770 -> FWRITE with SC5=0). So the
  transcendentals need: (1) harness cold-boot to seed constants, (2) the residual AAP bug.
  UPDATE: (1) DONE + committed (f025b5503) - NewBootedCpu cold-boots to IDLE so the SRF constants are
  present, and the reduction + Horner polynomial now actually run. (2) PINNED to the DOUBLE-PRECISION
  AAP: the extended-precision reduction issues XREDU_F5 @026120 "AAP2,MUL TYP,DF RF1D*SC5" (double,
  dataType 5). The AAP model computes only single-precision (dataType==1); the double path is handled
  only for the macro ADDD/SUBD/MULD via a register net-effect, NOT for these microcode-internal TYP,DF
  ops with RF1D/SC operands (feeds two 32-bit operand halves across @026120+@026121). So the TYP,DF
  MUL returns 0 (trace: aapRes 3F917CC4 @026117 -> 0 @026120), SC5 collapses, result 0 (exp -> 0.5).
  Fixing needs the DOUBLE-PRECISION AAP operand-split subsystem (the ALTEN/ORA half-by-half bus the
  CpuND5000UC AAP-block comment flags as "not built yet / not detailed in the listing"). Substantial;
  NOT a quick fix. sin/cos/exp stay RED (honest signal) with the accurate message until the double AAP
  lands.
  UPDATE 2026-07-31 (the double AAP is now BUILT - TWO verified fixes, microword-by-microword trace of
  cos(0.5), no guessing): (A) the internal double-AAP OPERAND FEED. Discriminator VERIFIED: the macro
  ADDD/SUBD/MULD are raw TYP,DR (7) and feed via the InstrRin/OCA ALTEN net-effect in ONE word; the
  transcendental internal doubles are raw TYP,DF (5) and feed the 64-bit A/B operands over TWO words
  through the real A/B operand selects (XREDU_F5 @026120 "AAP2,MUL TYP,DF A,RF1D B,SC5" = HIGH halves,
  @026121 "TYP,DF A,RF1D B,SC14" = LOW halves). CpuND5000UC.cs now branches on word.DataType (raw): DF
  latches the high halves + op on the AAP2 word and computes on the following low-half word via
  Aap.Double* (validated by the macro double oracle); DR keeps the existing net-effect path. Registers.cs
  gained AapDfAHi/AapDfBHi/AapDfOp/AapDfFeedPending. RESULT: the reduction MUL now yields
  40000001CB567E74 ~ 0.5 (= pi x 0.1592), not 0. (B) the double-AAP RESULT READ-OUT into DIRECT dests.
  The macro read-out wrote BOTH result halves into the A/E register pair and delivered the LOW half on
  the F-bus for both AAPSYNC words - correct for D,ALU,REG37 but WRONG for the transcendental read-out
  @026126 "D,SC11" (hi) / @026127 "D,SC12" (lo), which left SC11==SC12==lo and fed AAP2,SUBBA a corrupt
  operand (garbage 4B56...). Now: word.Dest==31 keeps the macro A/E-bank write; any OTHER dest delivers
  HIGH half on phase 0 / LOW on phase 1 and lets the word's own dest routing store it. RESULT: SUBBA
  @026130 now yields BAB2D59F... ~ the reduced argument, not garbage; EXP no longer HANGS (parked CS 103)
  - it retires cleanly. Zero regressions: sweep gate 21853/1572 (green, diverge BELOW ceiling), SqrtF1
  green, no green->red. Committed (feed + read-out) this session.
  STILL RED - the NEXT stage (a THIRD, separate gap): the argument reduction completes correctly
  (cos(0.5) -> reduced arg 0xBAB2D5A0) but the POLYNOMIAL / QUADRANT reconstruction is skipped. Trace:
  after XREDU the flow goes SINF_3 @025765..025770 -> 027113 -> 020530 (result write) and simply stores
  the REDUCED ARGUMENT into the result register; the sin/cos Horner polynomial that should turn the
  reduced arg into cos(x)~0.8776 (native 0x403054A0) never runs, and a single-prec AAP result
  (0x352705EA) is left pending/unconsumed at the exit. So step 3 = trace SINF_3/025765 + the quadrant
  select (which polynomial: sin-poly vs cos-poly) + POLLYF entry to find why the polynomial branch is
  not taken. Measured cos got 0xBAB2D5A0 (want 0x403054A0), sin 0xB9F26D92 (want 0x3FFABBA2), exp
  0x40000000 (want 0x4096FC2A). The two committed fixes are correct+necessary groundwork; this remaining
  reconstruction stage is the last open transcendental blocker.
  UPDATE 2026-07-31 #2 (committed ae43817cd): **SIN 0.5 is now GREEN.** The reduction collapse was a
  fully unimplemented opcode: AAP_CTRL=377 (octal / 0xFF) = AAP2,EXPISO "ISOLATE FLOATING EXPONENT;
  FBUS(8-0) <- F(30-22)" (ND-05.022.1 Microprogram Guide), a post-ALU F-bus transform that was a silent
  no-op (0xFF decodes aapType 7, ignored by the AAP2 block). It gates every exponent-isolate shift-count
  path - INTF/INTRF/INTD/INTRD integer-convert, XREDU_F6 (026124 -> 026125 "027-SC1 -> LC"), ALOGD, and
  the sin/cos/exp reduction. Without it INTRF_U (020343) put the FULL float value in SC1 instead of its
  exponent, so 020344 "0427 - SC1" went negative, COND,SORZ fired at 020345, INTRF returned the argument
  un-rounded and the reduced argument collapsed. Fix = one post-ALU line: word.AapCtrl==0xFF -> result =
  (result >> 22) & 0x1FF. Traced on cos(0.5): SC5 40145F31 -> exponent 0x100. Results: SIN green, sweep
  21853/1572 -> 21881/1568 (EXPISO also recovered float->int conversion vectors), SqrtF1 + all float/
  double/int manual green, zero regressions. STILL RED: COS (returns 0xC0400000 = -1.0, want 0x403054A0)
  and EXP - a cos/exp-specific downstream quadrant/sign gap, SEPARATE from the (now-correct) reduction.
  Next: trace the COSF path (adds pi/2 vs SINF) + the quadrant/sign fixup at 025766/025770 (SC13 XOR).
- Rest-of-E reds (lregbl/lcntxt, Callg/Retb/Retbk/Entd/Entm/Entsn/Entt/Rett, Clte/Sete/Bp/Init) —
  need unreconstructed IMAP operand metadata, DAC-descriptor indirection, heap free-list, real
  pending-call/trap-handler context, or a data-type-7 domain-table memory path (documented per-test).

---

## A. NEEDS A DECISION FROM RONNY FIRST (fastest wins once decided)
Answer these three, then loop the align+regen. Each: surface both states + the microcode/manual
citation, Ronny picks, then align C# `CpuND500` + nd500x + microword + regen the JSON corpus.

- **A1 ABS(INT_MIN) S-flag** — microword S=1 (result bit31) vs manual §10.15 / functional S=0. Test `AbsWord_ManualFlags`.
  `/loop adjudicate ABS(INT_MIN) S-flag (microword S=1 vs manual/functional S=0), then align 3 cores + regen`
- **A2 LADDR/RLADDR/BLADDR S-flag** — microcode ST,SAVA S=addr bit31 vs functional hard-coded S=false.
  `/loop adjudicate LADDR/RLADDR/BLADDR S-flag (microcode addr-bit31 vs functional false), then align 3 cores + regen`
- **A3 STRING smovn D-type direction** — functional writes descending byte order, microword ascending (160 sweep diverges).
  `/loop adjudicate STRING smovn D-type element byte-order (functional descending vs microword ascending) and fix the wrong core + regen`

## B. HOUSEKEEPING (no decision needed)
- **B1** Commit `InstructionHelpers.cs` — my 64-bit abort guards are intermingled with another session's
  uncommitted `Dn = An:En` D-register work; commit them together once that session confirms.
  `/loop commit InstructionHelpers.cs (64-bit abort guards + the An:En D-register hunks) after confirming the An:En work is final`

## C. MICROWORD-ENGINE (an agent can attempt; deep but derivable)
- **C1 Phyladr** (`0xFFF0`) — needs the MMS physical-address translation (or a paging-off identity short-path) modeled;
  currently returns 0. Test `Phyladr_ResolvesPhysicalAddressIntoI1`.
  `/loop implement the ND-5000 MMS physical-address translation so PHYLADR resolves In (or a paging-off identity path)`

## D. BLOCKED ON A RESOURCE (loop only after you supply it)
- **D1 sqrt/transcendental codec (4 tests)** — SQRTF loop builds SC5 from `A,BMLC=1<<LC` (max 0x7FFFFF) but the
  reconstruction @0o20377/0o20400 requires SC5=0x800000 (the root's implicit leading integer bit). The missing
  piece is an unmodeled datapath bit injecting that integer bit (analogous to the divide Q integer-bit).
  **Needs:** the bit-level SQRTF algorithm spec OR a real-HW per-iteration SC5 reference trace. Not derivable from
  the microcode/Fig 48/49 alone. Tests `SqrtF1_Value_Manual_sqrt4_is_2_OPEN` + 3× `Transcendental_Value_Manual_OPEN`.
  `/loop fix the SQRTF native-float codec integer-bit injection using <the SQRTF algorithm spec / SC5 trace I provide>`

## E. BIG HARNESS BUILD (~38 reds; one large effort)
The privileged + frame + trap tests can't be driven by the single-instruction oracle. Needs:
DIT/PCB + PIA seeding (per `SeedDomainInfoTablePia`), a CALL→ENTx two-instruction/pending-call + frame seed,
and trap-handler context. One agent already hit its budget on the PIA/DIT half.
- Privileged SYSTEM: dmon/pmon/dmof/pmof/pctsb/dctsb/cpgu/cwip/rpgu/rwip/zpgu/zwip/rphs/wphs/lregbl/sregbl/lcntxt/scntxt (18)
- CALL frames: ret/retd/retk/retb/retbk/callg/entd/entm/entsn/entt/rett/ifkret
- CONTROL: bp/clte/init/sete ; IO: riom×3 ; general LOOP writeback (LOOPB semantics undetermined)
  `/loop build the oracle DIT/PCB+PIA + frame/pending-call + trap seeding, then drive the privileged/frame/trap tests`

---

### Suggested order
A1–A3 (quick, high-value, but need your calls) → B1 → C1 (Phyladr) → E (the big harness, unblocks ~38) →
D1 last (needs the SQRTF spec). Verify each: target test green + `Sweep_NoRegressionsAgainstBaseline` green +
no green→red in the 13 `*ManualCoverageTests`. Full context: `COVERAGE-GREEN-PLAN-2026-07-30.md`,
`COVERAGE-AUDIT-PLAN-2026-07-29.md`, memory `project_nd5000_coverage_audit`.
