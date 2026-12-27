# CARVER REQUEST — Implement macro CALL / ENTER / RET stack-frame machinery (microword CpuND5000UC)

**Date:** 2026-07-23
**Lane:** microword-CPU session (CpuND5000UC). NOT octobus/transport.
**Driver:** swapper bring-up (`RealSwapper_Start23B_Diagnostic`).
**Status of prior "off-by-one":** RETRACTED — it was a stale symptom from a pre-`f9c4a74b6` code
state. Verified by agent trace against HEAD (commits `f9c4a74b6` split-B fix + `22828176a` EA0
staleness fix are already in). See below.

## Verified current state (agent trace, HEAD)
- `RealSwapper_Start23B_Diagnostic` runs **46 macro instrs / 673 microticks**, then throws
  `IndexOutOfRangeException`.
- Actual stop: macro `P=0x08000199 opcode=0xB8 (0o270 = ENTS)`, microword `Mpc=0o4257`
  (ENT_PARAM, `A,SPEC,DACR … LADDR`). Stack: `ArrayMicroMemory.Read` (IMicroMemory.cs:82) ←
  `EnsureOcaDecoded` (CpuND5000UC.cs:1273) ← `Tick` (CpuND5000UC.cs:151). `REGS@throw: B=0x00000000`.
- **Both swapper CALLs FALL THROUGH:** `#15 P=0x08000052 op=0xC3(CALL) → #16 P=0x08000058`;
  `#17 P=0x08000059 op=0xC3(CALL) → #18 P=0x0800005F`. No routine body, no RET, `0x0800005E`
  never appears. B is 0 by #46 because no CALL frame was ever built.

## Root cause (verified)
`0xC3` (CALL) dispatches to CS `0o644` (`DispatchMapB30.g.cs:211`). Its control-transfer word is
`0o646`:
`… COND,CONOP ABR,NEXTL TBC,SUBR G,COOPS READ ADACT … ORCON=04` (MICRO-5800-B30.md:443).
The transfer is carried by **TBC,SUBR** (`Tbc==1`, `MicroMnemonics.g.cs:800-809`).

`RouteBranch` (CpuND5000UC.cs:474-502) redirects `Regs.P` **only** for `word.Tbc == 3` (TBC,NPCREL,
line 478). `TBC,SUBR (1)`, `TBC,L (2)`, `TBC,PREL (4)` are all unhandled → P falls through → the
called routine never runs → no frame → ENTER/RET machinery never engages.

## The feature to implement (COUPLED — all three parts, grounded in oracle + microcode)
Functional-oracle ground truth (the answer key; microcode is authoritative where they differ):

1. **CALL** (`Emulated.HW\…\Instructions\CALL\Call.cs`):
   - `returnAddress = fi.StartAddress + fi.TotalLength` (byte after CALL + ALL its operands).
   - `regs.L = returnAddress`.
   - `regs.P = resolvedAddress` (operand[0] value = subroutine entry; must be an ENT* opcode).
   - Also stores arg EAs for the entry instr (`PendingCallArgAddresses`, `PendingCallArgCount`).
   - CALL microcode: `0o644 A,DAC,B D,SC13` (save caller B→SC13), `0o645 … D,SC6 CSAVE G,OPS`,
     `0o646 D,LC … TBC,SUBR G,COOPS READ ADACT` (target from operand[0] ADACT read).

2. **ENTER** (ENTS `0o662`, ENTM `0o656`, ENTF `0o665`, ENTSN, ENTFN, ENTB, ENTT — MICRO-5800-B30.md
   449-478): builds the stack frame at B — `B.0=PREVB(old B)`, `B.4=RETA(=L)`, new B, arg slots.
   (Frame layout documented in `Ret.cs` header: PREVB@0, RETA@4, SP@8, AUX@12, N@16, args@20+.)

3. **RET / RETK** (`0o701/0o702` → RET_1 `0o4406`, RET_2 `0o4407`; Ret.cs):
   - `prevB = [B+0]; retAddr = [B+4]; P = L = retAddr; B = prevB`. Clears K.
   - Domain-boundary case (PREVB==0 or RETA==0 with CAD!=CED!=0) → `PerformDomainReturn` (defer;
     swapper same-domain first).

## PROGRESS 2026-07-23 — CALL transfer DONE; ENTS B-advance pinned as the next gap
CALL `TBC,SUBR` landed and validated (commit 562d24620): swapper 20 -> 50 macro instrs, multiple
working CALLs + privileged dctsb, full suite 206/206 + oracle sweep at baseline. RET still falls
through because the frame it reads is unpopulated — traced to **ENTS never advancing B**:

- The microword ENTS_NEQ0 path (0o4171-0o4202) DOES perform the frame WRITES, matched to functional
  `Ents.cs`: `0o4177 A,SC13`→PREVB[newB+0] (SC13 = old B, saved by CALL 0o644 `D,SC13`),
  `0o4201 A,SC2`→RETA[newB+4] (SC2 = L), `0o4200 A,SC1`→SP[newB+8], `0o4176`→AUX/0. All via
  `WRITE AD_ARTI=1 ADACT AA=7` (newB-relative EA).
- BUT there is **NO `D,DAC,REG04` (== architectural B) write anywhere in the ENTS path**. B stays at
  the caller's value (0x08024254 across every nested call in the trace). So RET reads [oldB+0]/[oldB+4]
  (unpopulated) instead of [newB+*], gets PREVB=0 → restores B=0 → reads RETA from [0+4]=garbage.
- Functional ground truth (`Ents.cs`): `newB = [oldB+8]` (old frame SP field); after writing the frame,
  `regs.B = newB`. `Init.cs`: INIT seeds the initial frame so the first ENTS works — `[B+0]=0`(PREVB),
  `[B+4]=0`(RETA), `[B+8]=bottom+stackDemandMain`(SP). CONFIRM our microword INIT writes `[B+8]` (SP);
  if not, the first ENTS's `newB=[oldB+8]` is 0 and the whole chain fails regardless.

NEXT (Phase 2): commit `newB` to `Regs.B` on ENTS retire — but faithfully, NOT a blind `Regs.B=newB`.
B-update is a DAC/EA0 hardware side-effect (memory `nd5000-init-datatype-swapper-blocker`: "DO NOT
guess-implement a B write"). Trace the ENTS_NEQ0 EA0/AA=7 path to see where newB is formed
(A,DAC,EAO at 0o4172 = frame base) and hook B to that computed value, matching the oracle. Then RET
(Phase 3) reads [B+0]/[B+4] correctly. Gate on full suite + Sweep_NoRegressionsAgainstBaseline
(ENTS vectors are in the corpus — watch for regression).

## PROGRESS 2026-07-23 (2) — ENTS gap pinned to DAC descriptor indirection (needs ND-05.022.1)
Raw-decoded the ENTS frame words (test `CallEnts_FrameWords_RawDecodeDump`) — the .md render is
accurate, no hidden fields:
- `0o663` (ENTS new-frame-base): `AA=1 AB=2 MARG=8 AdArti=1 Adact=1 **MemOp=0** EaSave=0` → computes
  `LatchedEa = B+8` but performs **no memory read**. `0o4171`: `AA=3(Data) AdArti=1 EaSave=3 MemOp=0`
  → `Ea[0]=Ea[3]=Data`. `0o4172`: `A,DAC,EAO(=Ea[0]) + SC1`. So the frame base = `Data` at `0o4171`,
  and `Data` must equal `newB=[oldB+8]` — but NOTHING in the ENTS path reads `[oldB+8]`.
- The frame WRITES (`0o4176-0o4201`, `MemOp=7`) and their addresses (`AA=7 = Ea[3]`) are all present
  and correct RELATIVE to that base; and PREVB=SC13(old B), RETA=SC2(L), SP=SC1 are right.
- **The tell:** RET's frame read (`0o4407`) uses a real `RD,PX` MemOp to fetch `[B+4]`, but ENTS's
  frame-base word (`0o663`) has `MemOp=0`. So ENTS's `[oldB+8]` fetch is a **DAC descriptor
  indirection** NOT encoded as a microword MemOp — the DAC dereferences the SP-field pointer as a
  hardware side-effect of the `AdArti=1 ADACT` descriptor. Our flattened model only computes the
  address (no indirection), so `Ea[0]`/`Data` stays stale (first ENTS: `newB=0x00000001`; the second
  ENTS only "works" because a prior instruction left `[B+8]` in `Data` by coincidence).
- Second gap: the **B-advance** (`regs.B = newB`) also has no `D,DAC,REG04` in the ENTS path — it too
  is a DAC frame-pointer side-effect.

BLOCKER: both gaps are DAC-descriptor microarchitecture. Cannot distinguish "read the SP-field
descriptor" from an ordinary `B+8` address calc using the microword fields alone; needs the ND-05.022.1
DAC / descriptor-addressing chapter (when does `AdArti=1 ADACT` dereference vs latch, and how the DAC
frame pointer / B updates). Per the standing "DO NOT guess-implement a B write / DAC side-effect" rule
this was NOT hacked. Options for next: (a) source the ND-05.022.1 DAC/descriptor spec and model the
DAC unit; (b) as a pragmatic stand-in, model ENTS/RET at the architectural level (functional Ents.cs/
Ret.cs semantics: newB=[oldB+8], write PREVB/RETA/SP, B=newB) driven off the microword ENTS retire —
gated on Sweep_NoRegressionsAgainstBaseline. CALL transfer (562d24620) remains the solid milestone.

## Constraints / risk
- `RouteBranch` is on the **per-instruction fetch path**. Any new `TBC` arm MUST gate exactly on the
  `Tbc` value so the existing `TBC,NEXT (0)` and `TBC,NPCREL (3)` behavior is byte-for-byte unchanged
  — the ~24k-vector oracle sweep (`Sweep_NoRegressionsAgainstBaseline`) exercises those.
- Prefer to let the **microcode do the frame work** (ENTER/RET microwords already write PREVB/RETA via
  D,DAC + memory) — implement only the missing P/L transfer + whatever operand routing ENTS needs so
  its DACR/ADACT reads land with a valid B. Verify by single-stepping ENTS with a correct post-CALL B,
  rather than hand-coding the frame in C# (that would duplicate the functional CPU — against the
  no-copy rule).
- Gate every step on full suite + `Sweep_NoRegressionsAgainstBaseline`.

## Key references
- CpuND5000UC.cs:474-502 (RouteBranch), :151 (Tick), :1273 (EnsureOcaDecoded throw), :544 (FetchAndDispatch).
- Generated\MicroMnemonics.g.cs:800-809 (TBC table: SUBR=1, L=2, NPCREL=3, PREL=4).
- Generated\DispatchMapB30.g.cs:211 (0xC3→0o644).
- microcode\MICRO-5800-B30.md: 441-443 (CALL 0o644-0o646), 449-478 (INIT/ENT* entries),
  469-477 (RET family), 2331-2332 (RET_1/RET_2), 2244 (ENT_PARAM 0o4257 — current throw word).
- Oracle: Emulated.HW\ND\CPU\ND500\Instructions\CALL\Call.cs, Ret.cs (+ Retk/Retb/Rett/Retd).
- Harness: tests\SwapperStartDiagnosticTests.cs (`RealSwapper_Start23B_Diagnostic`).
