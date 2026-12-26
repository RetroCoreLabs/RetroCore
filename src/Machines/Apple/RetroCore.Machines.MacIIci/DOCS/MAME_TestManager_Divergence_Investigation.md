# Mac IIci boot divergence — MAME oracle investigation (Test-Manager monitor stall)

**Status:** OPEN investigation. Boot team handed off; this doc is the running record so
work can resume cold. Updated 2026-06-09.

**Symptom:** our IIci boot ends deterministically in the SCC "Test-Manager" serial debug
monitor at ROM+0x42AA4 (~14.4M instructions), with `D7=0x01020104`, `D6=0x00007FA0`.
A real IIci (and MAME 0.244 `maciici`, which boots our byte-identical ROM) does NOT do this.

**Full file paths:**
- This doc: `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\DOCS\MAME_TestManager_Divergence_Investigation.md`
- ROM-decode briefing (USP bit-27 lead): `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\DOCS\ROM_Decode_Briefing.md`
- MAME oracle how-to: memory `reference_mame_maciici_oracle` (MAME 0.244 at `F:\Prog\Mame_0244`).

> **Address convention.** ROM offsets are written `ROM+0xNNNNN` or bare `0xNNNNN`
> (offset within the 512 KB image). At run-time the IIci ROM executes from the
> `0x40800000` mirror, so ROM+0xNNNNN ⇒ live PC `0x408NNNNN`. The reset overlay also
> maps the ROM at low memory (`0x000NNNNN`) until `rom_switch_r` disables it. When
> breakpointing in MAME, ALL three forms (`0x000`, `0x400`, `0x408`) were checked.

---

## 1. Headline result (verified in MAME, not deduced)

Three full 24-emulated-second MAME runs, marker-file = "this PC was executed", every
address form covered:

| Probe (any address form) | MAME result |
|---|---|
| VIA1 PA strap (`via_in_a`) | `0xC7` → PA0 = **1** (identical to our strap) |
| ROM+0x44690 (ROM checksum) | **reached**, at the high mirror, entering with **D7 = 0** |
| ROM+0x411B0 (the VIA1-PA `BTST` branch) | **NEVER executed** |
| ROM+0x41140 / 0x4115A / 0x41186 / 0x411F8 (the dispatcher) | **NEVER executed** |
| ROM+0x42AA4 (Test-Manager monitor) | **NEVER reached** |

**Conclusions (firm):**
1. **PA0 = 1 is correct.** MAME boots with the identical strap and never stalls.
   Forcing PA0 = 0 on our side merely *skips* the branch — a mask, and a
   `feedback_no_rom_bypass_hacks` violation. (Boot team already reverted; correct.)
2. **ROM+0x44690 is just the ROM checksum** (see §3) and it PASSES for our
   byte-identical ROM. It is NOT the bug. MAME runs it early (D7=0) and survives.
3. **The entire `0x41140` dispatcher block is dead code in a normal boot.** MAME never
   touches it. Our boot DOES — that is the divergence.

---

## 2. What the `0x41140` block actually is — the ROM Diagnostic / Test-Manager dispatcher

Annotated disassembly (from MAME `dasm`, live `0x408` mirror):

```
; ---- exception-handler stub table: each tags D7 with a vector id then funnels to the common handler ----
40841040: bra 41070            ; (stub) ...
40841042: ori.w #$0D00,D7 / bra 41070
...
40841106: ori.w #$2000,D7 / bra 4110A
4084110A: bset #$18,D7         ; common exception handler
4084110E: move.l A7,D6
40841110: movea.w #$2600,A7    ; switch to diag stack
40841114: jmp  ($408422fa)     ; -> error/exit path (also the monitor route)

; ---- DISPATCHER ENTRY (installs VBR, begins diagnostic dispatch) ----
40841118: moveq #0,D7
4084111A: moveq #0,D6
4084111C: lea  (-$22e,PC),A1   ; A1 = 0x40840EF0 (packed vector template)
40841120: movec A1,VBR         ; VBR := 0x40840EF0
41124..4112A: A5=A7 ; A6=4112E ; jmp 0x4084132E  (sub: builds USP from D0 — see §4)
4084112E: btst #$1e,D2 / beq 41152 / bset #$1b,D7 ; D2 bit30 gate, set D7 bit27
4084113C: movea.l (4,A0),A1
40841140: movem.l (A1)+,D0/A0  ; <table walk: {tag,handler} pairs>
40841144: cmpi.l #$AAAA5555,D0 ; signature match?
4084114A: bne 41152 / jmp (A0) ; matched -> run handler

; ---- the USP-driven sub-dispatch that contains the fatal VIA1-PA branch ----
40841156: move USP,A0 ; 41158: move.l A0,D2     ; D2 := USP
4084115A: btst #$1b,D2 / beq 4117A               ; USP bit27 gate (ROM_Decode_Briefing §4)
4084117A: move USP,A0 ; D2 := USP ; jmp 0x4084142C (ret 41186)
40841186: movea.l ($8,A0),A2                     ; A2 := [USP+8]  (= VIA1 base 0x50F00000)
4084118A: cmpi.b #$3,D2 / bne 41198
40841190:   btst #$2,(A2) / bne 411E0 / bra 411B8 ;  D2==3: bit2 of [A2] -> 0x44690 path or test loop
40841198: cmpi.b #$5,D2 / beq 411B0
4084119E: cmpi.b #$6,D2 / beq 411B0
408411A4: bclr #$0,($600,A2) ; bclr #$1,($1E00,A2)  ; (D2!=3,5,6) set DDRA/PA direction
408411B0: btst #$0,($1E00,A2)                     ; <<< VIA1 reg15 = Port A, bit0 (PA0)
408411B6: bne 411E0                               ;   PA0=1 -> 0x411E0 -> 0x44690 -> monitor
408411B8: bset #$1A,D7 ; ... ; test loop D5=0xC8..0xCC (cmp against table 0x408461AC)
408411E0: movec CACR,D0 ; <disable/flush cache bits> ; D7:=1 ; jmp 0x40844690 (ROM checksum)
408411FC: tst.l D6 / bne 0x408422FA               ; if checksum failed -> error/monitor
```

Key decodes:
- **`A2` = VIA1 base `0x50F00000`** (so `($1E00,A2)` = VIA1 register 15 = ORA/Port-A
  no-handshake; `($600,A2)` = register 3 = DDRA). The boot team's "0x411B0 BTST of
  VIA1 PA bit0" is correct.
- **`D2 = (USP & 0xFF)`** selects the sub-path. If `D2==3`, flow goes
  `0x41190 → 0x411E0`, **bypassing 0x411B0 entirely**. So MAME's USP/D2 here differs
  from ours — but MAME never reaches this code at all, so the real split is upstream.
- The whole block sets diagnostic flags in D7 (`bset #$18/$19/$1A/$1B`) and routes test
  failures to `0x408422FA` (error/exit) and ultimately the monitor at `0x42AA4`.

---

## 3. ROM+0x44690 = ROM checksum (NOT the bug)

```
40844690: moveq #0,D0 ; moveq #0,D1
40844694: lea $FFFBB96C.l,A0 ; lea (-8,PC,A0.l),A0   ; A0 := 0x40800000 (ROM start)
4084469E: move.l (A0)+,D4                            ; D4 := stored checksum
408446A0: move.l #$3FFFE,D3
408446A6: loop: add.w (A0)+,D1 ; subq.l #1,D3 ; bne loop   ; sum 0x3FFFE words
408446B2: eor.l D4,D1 / beq ok / move.w #$FFFF,D6   ; mismatch -> D6 = 0xFFFF (fail)
408446BA: jmp (A6)
```
Sums 0x3FFFE words of the ROM and compares the stored value. Our ROM is byte-identical
(MAME `-verifyroms` GOOD on the same 4 chips), so this PASSES (D6 stays 0). The monitor
is therefore **not** a checksum failure (and note our failing `D6=0x00007FA0 ≠ 0xFFFF`).

---

## 4. The USP discriminant funnel (deterministic, table-driven — not a hardware read)

`0x4084132E` builds **USP from bits of D0**, and D0 comes from the routine reached via
the trampoline at `0x4084142C`:

```
4084132E: D2=0 ; A6=4133A ; jmp 0x4084142C        ; -> D0 (test-descriptor lookup)
4084133A: A2=[A0+8] ; D2 &= 0xFFFF
   D0 bit$0C -> D2 bit$1C        ; (btst/bset chain)
   D0 bit$11 -> D2 bit$1B
   D0 bit$0D -> D2 bit$1D
   D0 bit$12 -> D2 bit$1A
   D0 bit$01 -> D2 bit$1E
40841376: A1=D2 ; move A1,USP                      ; <<< USP := assembled-from-D0
4084137A: jmp (A4)

; trampoline 0x4084142C: ori #$700,SR ; lea $FFFC1AE8.l,A0 ; jmp (-8,PC,A0.l)
;   => jumps to 0x40802F18 (position-independent ROM call)
40802F18: bset #$1B,D7 ; walks test-descriptor table at 0x408032C0, keyed by D2,
          returning a descriptor field in D0. Ends jmp (A6). DETERMINISTIC (static ROM
          tables; no I/O register read on this path).
```

So the USP-driven dispatch is **deterministic ROM logic** once you are inside the
diagnostic subsystem. The divergence is therefore NOT a wrong value computed here — it
is that **our CPU enters this subsystem at all**.

---

## 5. Current best hypothesis

Our IIci runs the ROM's **Diagnostic / Test-Manager** path; MAME runs the **normal boot
POST**. The selection happens at an early "should I run diagnostics / is this a warm
start?" gate. Candidate evidence already seen in the dispatcher:
- `'WLSC'` signature compare at `0x41256` (`cmpi.l #$574C5343,D3`) — a warm-start /
  diagnostic signature read from memory.
- Repeated **USP** bit gating (bits 27/29/30) and the `0x4110A` common exception handler
  that switches to the `0x2600` diag stack and jumps to `0x408422FA`.

Two non-exclusive mechanisms could put us on the diagnostic path:
1. **A spurious CPU exception / MMU fault** early in our 68030/MMU emulation vectors
   through the (relocated) `0x41040` stub table into the diagnostic handler. The stub
   table tags D7 with a vector id (`ori.w #$0D00..#$2000,D7`) — so the failing **D7
   high byte at the monitor encodes which vector**. Our monitor `D7=0x01020104` needs
   decoding against these tags.
2. **A wrong early decision input** (warm-start signature in low RAM, a PRAM/RTC byte,
   or a status register) that the ROM reads to choose diagnostics vs normal boot.

---

## 6. Decisive next experiment (needs OUR emulator's trace — MAME can't show it)

MAME never executes this code, so the instruction-level divergence must come from our
side. Capture, in the RetroCore MacIIci run:

1. **The first transfer of control into `0x408411xx` / `0x4084110A` / `0x40840EF0`-vector
   space** — i.e. the PC and the *preceding* instruction. Was it a `jmp`/`rts` from
   normal boot, or an EXCEPTION (bus/address/illegal/privilege/F-line)? Use the CPU
   trace ring (`debug_get_cpu_trace_ring` / `cpu_trace_*`) or a breakpoint at
   `0x40841118` and `0x4084110A` and dump the trace ring just before.
2. **Decode `D7` at the monitor** (`0x01020104`) against the `ori.w #$XX00,D7` stub tags
   in §2 to identify which exception vector (if any) we took.
3. **If it is an exception:** find the faulting instruction/address in the trace ring —
   that is the actual bug (likely a 68030/MMU/bus-error emulation defect), NOT a chip
   register value. Cross-check the same instruction in MAME (it will NOT fault there).
4. **If it is a clean jump (no exception):** find the early gate that chose diagnostics
   and capture the input it read; compare that input's value to MAME.

Until step 1 is done we cannot say whether the root cause is an exception (mechanism 1)
or a decision input (mechanism 2). Do not guess.

---

## 7. Reusable MAME probes (in `F:\Prog\Mame_0244`)

- `probe_44690.txt`, `probe_411b0.txt`, `probe_allforms.txt` — marker-file path probes.
- `probe_usp.txt` — captures USP/D2/A2 at the dispatcher (fired zero markers: MAME never
  reaches it).
- `dasm_*.txt` + `dis_*.txt` — disassembly dumps of 0x41040–0x41256, 0x44690, 0x42AA4,
  0x4132E, 0x4142C→0x40802F18.
- Run pattern: `mame.exe maciici -rompath roms -debug -debugscript <probe> -seconds_to_run 25 -video none -sound none -nothrottle -window`.

---

## 8. BREAKTHROUGH (2026-06-09 PM) — divergence pinned to one instruction: ROM+0x8EC

Captured BOTH emulators at the early diag-vs-normal gate. This supersedes the "upstream
of 0x411B0" framing in §1–§5 with an exact instruction.

### The gate (ROM+0x008E2..0x00900, routine "POST_RouteResult")
```
408008E2: lsr.w #8,D3            ; D3 := D3 >> 8
408008E4: subi.b #-3,D3          ; D3 := D3 + 3        -> bit index
408008E8: move.l ($1e,PC),D4     ; D4 := [ROM+0x908] = 0x00003900 (const; bits 8,11,12,13 set)
408008EC: btst D3,D4             ; Z := NOT bit[D3] of 0x3900
408008EE: beq 0x008FA            ; bit CLEAR -> 0x8FA ; bit SET -> 0x8F0/0x8F6
408008FA: lea $4081E.l,A0 ; jmp (-8,PC,A0.l)   ; "normal" label -> jumps to ROM+0x41118 (Test-Manager!)
408008F0: lea $42BF4.l,A0 ; jmp (-8,PC,A0.l)   ; -> ROM+0x8F6 = the REAL boot continuation
```
NB: the harness labels 0x8F6 "DIAGNOSTIC ROUTING" and 0x8FA "normal" — that is BACKWARDS.
0x8FA leads to the Test-Manager dispatcher (ROM+0x41118) and the monitor; 0x8F6 is the
path a booting machine takes.

### The two emulators at ROM+0x008EC, first hit
| | Our RetroCore 68030 | MAME 0.244 |
|---|---|---|
| D3 (bit index) | **0x00000005 (bit 5)** | bit ∈ {8,11,12,13} (takes 0x8F6) |
| D4 | 0x00003900 | 0x00003900 |
| bit[D3] of 0x3900 | **0 (CLEAR)** | 1 (SET) |
| branch | beq taken → 0x8FA → **0x41118 → … → monitor** | not taken → 0x8F6 → **real boot** |

Verified our side by `RealRom_Capture_FirstEntryIntoTestManagerDispatcher` (in
`tests/MacIIciBootExplorationTests.cs`): instruction trail 276→0x8EC, 277→0x8EE,
278→0x8FA, 279→0x900, 280→ROM+0x41118. MAME side: full-run markers show 0x408008F6 IS
executed and 0x408008FA is NEVER executed.

**So our D3 = 5 is wrong; it must be in {8,11,12,13}.** D3 at the gate = `(D3_pre >> 8) + 3`,
so our `D3_pre` high byte = 0x02 vs MAME's 0x05/0x08/0x09/0x0A.

### Where D3_pre comes from (the trace-back)
`POST_RouteResult` (ROM+0x8E0) is entered from ROM+0x000B4, which is the return point of
the subroutine called at ROM+0x000B0: `jmp 0x40802E00`. That routine builds D3:
```
40800090: reset
40800092: move.l #$2000,D0 ; movec D0,CACR ; movec CACR,D0 ; tst.l D0 ; beq ...
408000A8: pmove (A0),TC               ; early CPU cache + MMU init
408000B0: jmp 0x40802E00  (ret 0xB4)
...
40802E20: moveq #0,D2 ; jmp 0x40802F18 ; <- descriptor-table walker, returns status in D0
40802E2A: btst #0,D0 ; beq 0x40802E20  ; spin until D0 bit0
40802E30: lea (-$2e32,PC),A2           ; A2 = 0x40800000
40802E34: move.l (A0),D3 ; sub.l A2,D3 ; D3 := [descriptor] - ROM_base  (an OFFSET)
40802E3A: jmp (2,PC,D3.l)              ; computed jump-table indexed by D3
```
So D3 is a **descriptor offset** produced by the table-walker `0x40802F18`, whose central
status word **D0** is the real seed. D0 also feeds the USP build at `0x4132E` (§4). The
walker is deterministic on its inputs; the inputs derive from the early `reset` / CACR
readback / `pmove TC` MMU init at ROM+0x90.

### Leading hypothesis (NOT yet proven — do not assert)
A difference in our 68030's **CACR readback** (`movec #$2000,CACR; movec CACR,D0` at
ROM+0x98) and/or **PMMU TC / descriptor** state vs MAME makes the table-walker compute a
different D0, hence a different D3 offset (0x02xx vs 0x05/08/09/0Axx), hence the wrong
gate branch. CACR bit 13 (0x2000) = Write-Allocate on the 68030; if our CACR does not
retain/return it the same way MAME does, the `tst.l D0` branch at ROM+0xA0 diverges.

### Next experiments (continuation)
1. Capture, in our emulator, **D0 at ROM+0x40802E2A** and the **CACR readback D0 at
   ROM+0x4080009C / 0xA0 branch** direction; capture the SAME in MAME (first overlay
   hit — MAME runs early boot from the `0x000` overlay, so breakpoint the `0x000xxxxx`
   form, not `0x408`). Diff D0.
2. If D0 differs: walk `0x40802F18` with the captured inputs to see which descriptor
   field diverges. If the CACR/TC branch differs: it's a 68030 CACR/PMMU emulation bug.
3. If D0 is identical but D3 differs: the bug is in the `0x40802E3A` computed-jump /
   handler chain (a 68030 addressing or flag bug).

---

## 9. Refinement (same session) — D3 = D2, and a MAME `save` gotcha

### MAME `save` captures MEMORY, not a register
`save <file>,<expr>,<len>` in the MAME debugger evaluates `<expr>` as an ADDRESS and dumps
memory there. So `save file,d3,4` dumps `[D3..D3+4]`, NOT the value of D3. Every "MAME
register = 0x…" value captured this way in earlier passes is therefore meaningless. What
REMAINS valid: breakpoint-marker existence (a PC was executed) and the `trace` command
(PC + disassembly per step). All §1/§8 conclusions rest on markers + trace, so they stand.
To capture a real MAME register value, write it to scratch RAM first
(`d@(0xADDR)=d3 ; save file,0xADDR,4`) — not done yet (needs a safe scratch address during
early boot).

### D3 = D2 (from the MAME trace, confirmed)
The instruction at ROM+0x008E0 is `move.w D2,D3`. So the gate bit index is
`((D2 & 0xFFFF) >> 8) + 3`. Our `D2` low-word high byte = 0x02 (→ bit 5, clear). MAME takes
0x8F6, so its bit ∈ {8,11,12,13} → its `D2` low-word high byte ∈ {5,8,9,10}. **The wrong
value is D2** — the descriptor/status word.

### Verified register values (OUR side, read cleanly via the NUnit test)
| Point | Our value |
|---|---|
| ROM+0x0A0 CACR readback `D0` | **0x00002000** (bit13 WA) → non-zero → `pmove TC` runs (correct) |
| ROM+0x2E2A descriptor-walker `D0` | **0x00001F3F** |
| ROM+0x8EC gate `D2`→`D3` bit index | **5** (bit 5 of 0x3900 = clear → wrong path) |

So our early CACR/MMU branch matches the expected path (D0=0x2000, MMU init runs). The
divergence is in the **descriptor-walker result** (D0=0x1F3F) → the D2/D3 status word.
Whether 0x1F3F itself is wrong (vs MAME) is the next thing to settle — needs MAME's walker
D0 via the scratch-write method above.

### Cleanest next step
1. Get MAME's `D0` at ROM+0x2E2A (walker) and `D2` at ROM+0x8EC via scratch-RAM capture.
   - If MAME's walker D0 ≠ 0x1F3F → bug is in/before the walker (likely a chip-presence or
     68030/MMU read feeding `0x40802F18`).
   - If MAME's walker D0 == 0x1F3F but D2 differs → bug is in the computed-jump handler
     chain after ROM+0x2E3A (a 68030 addressing/flag bug).
2. The walker `0x40802F18` (with D2=0 on entry) takes its ROM+0x2F52 branch and dispatches
   through tables at ROM+0x32B4/0x32C0 — decode what those describe (subsystem presence
   bits?) to interpret 0x1F3F bit-by-bit.

Reusable: `tests/MacIIciBootExplorationTests.cs ::
RealRom_Capture_FirstEntryIntoTestManagerDispatcher` captures CACR D0, walker D0, gate
D2/D3, the first dispatcher PC, and the preceding PC ring — re-run after any 68030/MMU
change to see the gate bit flip to SET.

---

## 10. ROOT MECHANISM (same session) — the walker is VIA-signature machine-ID detection

Captured MAME's walker `D0 = 0x0000773F` (vs ours `0x00001F3F`) via the scratch-RAM-write
method, then `trace`d the full early boot (188 lines, reset → walker result). The walker
`0x40802F18` is a **machine-identification / subsystem-presence detector** driven by VIA
port read-back:

```
; --- VIA port probe (builds signature D1) — 0x4080321A ---
4080321C: btst #$2,D0 ; beq ...                 ; gate on D0 bit2
40803222: movea.l ($8,A0),A1                     ; A1 = VIA1 base  ([A0+0x08])
40803226: move.b ($1E00,A1),D2                   ; read VIA1 reg15 = Port A
4080322C: move.b ($600,A1),D2                    ; read VIA1 reg3  = DDRA
   ... read-modify-write probe of PortA/DDRA/reg2/reg0, accumulating into D2->D1 ...
40803266: swap D1
40803268: btst #$b,D0 ; beq ...                  ; gate on D0 bit11
4080326E: movea.l ($2C,A0),A1                     ; A1 = VIA2/RBV base ([A0+0x2C])
40803272: move.b ($1E00,A1),D2                   ; read VIA2 Port A ... same probe
408032B2: jmp (A6)
; --- signature match against descriptor table 0x408032C4 — 0x40802F7C ---
40802F7C: move.l (A0)+,D0 ; beq end              ; walk descriptor list
40802F84: cmp.b ($13,A1),D2 ; bne next           ; match a type byte
40802F8A: move.l D1,D0 ; and.l ($20,A1),D0       ; D0 = signature & mask
40802F90: cmp.l ($24,A1),D0 ; bne next           ; == expected signature?
40802F96: bra 0x40802F36
40802F36: move.l ($10,A1),D2                      ; matched descriptor fields ->
40802F3E: move.l ($18,A1),D0                      ; D0 := descriptor[0x18] = SUBSYSTEM MASK
```

So `D0` (0x1F3F vs 0x773F) is the **`[descriptor+0x18]` subsystem mask of whichever machine
descriptor matched the VIA-port signature `D1`**. Our VIA1/VIA2 port read-back produces a
signature that matches a DIFFERENT descriptor than MAME's, giving the wrong subsystem mask,
which flows D0 → D2 → D3 → the 0x8EC gate → Test-Manager.

### This is a VIA1 / VIA2(RBV pseudo-VIA) read-back fidelity bug
The probe reads, per VIA, offsets `+0x1E00` (reg15 ORA no-handshake = Port A), `+0x600`
(reg3 = DDRA), `+0x400` (reg2), and `(A1)` (reg0 = ORB). Our VIA1 Port A is correct (0xC7),
so the differing byte(s) are among DDRA / reg2 / reg0 of VIA1, or any of the VIA2/RBV
reads. NOTE: the recent RBV pseudo-VIA read alignment (reg 0x00/0x01 -> 0) is in exactly
this read path — re-examine whether the IIci machine wires the walker's VIA2 base
(`[A0+0x2C]`) to the RBV pseudo-VIA and whether its reg0/reg15/reg3 read-back matches a
real 6522/pseudo-VIA. (Do NOT assume; capture.)

### Decisive next capture (both emulators, at the same instructions)
1. Our side (clean register reads via the NUnit harness): at `0x408032F8A` capture `D1`
   (full signature) and at each `move.b ($1E00,A1),D2` / `($600,A1)` / `($400,A1)` /
   `(A1),D2` capture `D2` + `A1` — for BOTH the VIA1 pass (A1=[A0+8]) and the VIA2 pass
   (A1=[A0+0x2C]).
2. MAME side: same points via scratch-RAM-write (`d@(0x3000)=d1 ; save ...,0x3000,4`) —
   NEVER `save file,d1,4` (that dumps memory at D1; see §9).
3. Diff the per-port bytes. The first VIA register whose read-back differs is the bug —
   fix that VIA/RBV read so the signature matches, the right descriptor is selected, D0
   becomes 0x773F, D2/D3 flip the 0x8EC gate to SET, and the boot leaves the Test-Manager.

### What is now known end-to-end
reset → CACR/pmove TC (OK) → walker reads VIA1/VIA2 ports → builds signature D1 →
**matches WRONG descriptor (ours)** → D0=0x1F3F (vs 0x773F) → D2/D3 → `0x8EC btst` bit
CLEAR (vs SET) → `0x8FA` → `0x41118` Test-Manager dispatcher → ... → `0x42AA4` SCC monitor.
The fix lives in our VIA1/VIA2(RBV) port read-back, not in the diagnostic ROM path.

---

## 11. ROOT CAUSE CONFIRMED + first fix landed — the +0x2000 VIA1 alias was a hack

Captured the exact differing port (both emulators, same instructions):

| signature read | ROM site | our emulator (before fix) | MAME 0.244 |
|---|---|---|---|
| VIA1 Port A | 0x50F01E00 | 0xC7 | 0xC7 |
| **paired-chip Port A** | **0x50F03E00** (`[A0+0x2C]=0x50F02000` +0x1E00) | **0xC7** | **0x00** |
| signature D1 | ROM+0x2F8A | 0xC708C708 | (s3=0x00 ⇒ different) |

`0x50F02000-0x50F03FFF` is an **unmapped gap** on the real IIci (between VIA1
0x50F00000-0x50F01FFF and SCC 0x50F04000) → open-bus `0x00`. A prior session
(`POST_MachineClassifier_Investigation.md`, 2026-06-07) **added a VIA1 alias there** on
the unverified assumption "VIA1 chip-select ignores those address bits", forcing the paired
read to 0xC7. That corrupts the machine-ID signature → wrong descriptor → diagnostic monitor.
Classic `feedback_no_rom_bypass_hacks` / `feedback_blame_us_not_third_party`: making a read
"work" instead of matching ground truth.

### Fix landed (this session)
Removed the `Via1Paired2000` alias from `MacIIciMachine.cs` (the `0x50F02000-0x50F03FFF`
window now reads open-bus 0x00). Verified: paired Port A read flips **0xC7 → 0x00**,
signature **0xC708C708 → 0xC7080000**. Full MacIIci suite green (40/40); the prior
classifier regression still passes (class is non-diagnostic at the *later* 0x42930 gate).
The `+0x20000` alias (0x50F20000) is retained (separate IER walking-bit self-test).

### NOT fully fixed yet — at least one more signature byte diverges
After the fix the boot STILL reaches the dispatcher (gate D3 moved 5→6, i.e. class 2→3,
but bit 6 of 0x3900 is still clear → still 0x8FA → 0x41118). Walker D0 is still 0x1F3F
(MAME 0x773F). The next confirmed divergence:

| signature read | ROM site | ours | MAME |
|---|---|---|---|
| VIA1 reg0 (ORB/IRB) sample | ROM+0x324A `move.b (A1),D2`, A1=0x50F00000 | **0xC7** | **0xE7** |

Differ by bit 5 (0x20) — MAME sets it, we don't. The real IIci's gate bit must be SET
(class ∈ {5,8,9,10}); matching MAME's full signature requires this VIA1 reg0 byte (and
possibly the VIA1 Port B `s2` byte) to match. MAME's full `D1` could not be captured via
scratch-write this pass (the 0x40802F8A breakpoint didn't latch); next session capture it
to a known-safe scratch RAM address and diff byte-for-byte against our 0xC7080000.

### Where to look for the VIA1 reg0 / Port B divergence
MAME `via_in_b` (`maciici.cpp:347`) returns `rtc->data_r() | (adb_irq_pending ? 0 : 0x08)`,
and Port A is `0xC7`. The reg0 *sample* here is taken after the probe's DDR force, so the
0xC7-vs-0xE7 delta (bit 5) is in how our VIA1 composes its Port B input pins / IRB vs MAME.
Compare our `MOS6522VIA` IRB/ORB read composition (PB input pins, DDRB latching) against
MAME's `via6522` `read(0)` for the IIci wiring. (Do NOT assume which pin — capture per-bit.)

### Files changed this session
- `src/MacIIciMachine.cs` — removed the `Via1Paired2000` alias + constants (open-bus 0x00).
- `tests/MacIIciBootExplorationTests.cs` —
  `RealRom_Capture_FirstEntryIntoTestManagerDispatcher` now also captures CACR D0, walker
  D0, VIA1/VIA2 Port A, VIA1 reg0, the signature D1, and the gate D2/D3.

---

## 12. RESOLVED — boot leaves the Test-Manager and runs the full POST (3 fixes)

Three machine-side fixes (all proven against MAME 0.244, no chip changes) make the
machine-ID classifier produce MAME's exact result and the early gate take the real-boot
path:

1. **Remove the `+0x2000` VIA1 alias** (`0x50F02000-0x50F03FFF` → open-bus 0x00). Fixes the
   signature's paired-chip bytes: `s3` 0xC7 → 0x00.
2. **Model VIA1 Port B output-pin readback + PB4/PB5 pull-ups** in `UpdateVia1PortBInput`:
   pin state = `(ORB & DDRB) | (external & ~DDRB)`, with PB4/PB5 (ADB newaction state)
   idling HIGH. Fixes the signature's `s2` 0x08 → 0x38. Result: signature `0xC7080000` →
   **`0xC7380000`** = MAME's raw signature.
3. **Remove the `+0x20000` VIA1 alias** (`0x50F20000-0x50F21FFF` → open-bus 0x00). The
   address-decode walking-bit self-test (ROM 0x40003124) reads VIA1 IER back at 0x50F21C00;
   with the region open-bus the probe selects the machine class the IIci actually boots as
   (I/O-descriptor discriminator `0x05` not `0x04`). Result: walker **`D0` 0x1F3F →
   0x773F** (= MAME), gate `D3` bit **CLEAR → SET**, ROM 0x008EC takes `0x8F6` (real boot)
   instead of `0x8FA` → 0x41118 Test-Manager.

### Verified end-state
- Capture test: signature `0xC7380000`, walker D0 `0x773F`, gate bit SET → real boot, and
  the boot **never enters the Test-Manager dispatcher** (`0x41040-0x41260`).
- DiagPOST checkpoint trace: the boot now runs the **entire POST gauntlet** (tests
  0x01→0x8E all reached) and ends with **D7 = 0x0000** (was 0x01020104) at ROM+0x07A5A,
  vs. the old dead-end SCC Test-Manager monitor at ROM+0x42AA4 (14.4M instr). ~24.5M instr.
- Full MacIIci suite green (40/40), including the prior classifier regression.

### Root-cause summary (what the prior session got wrong)
`POST_MachineClassifier_Investigation.md` (2026-06-07) added BOTH `+0x2000` and `+0x20000`
VIA1 aliases on an **inverted** reading of the classifier — it believed "class 2/4" was the
booting IIci and added aliases to force it, when in fact those aliases corrupt the
signature/class and the real IIci (MAME) is the class whose 0x008EC gate bit is SET. Both
aliases were `feedback_no_rom_bypass_hacks` hacks (making reads "work" instead of matching
MAME's open-bus ground truth). Removed.

### Remaining (separate, later issue — NOT this divergence) — VERIFIED 2026-06-09
The boot now runs the **full normal POST gauntlet** (tests 0x01-0x8E, furthest ROM+0x46382)
— **MAME executes the SAME ROM 0x435AA gauntlet AND ROM+0x07A5A on its normal boot** (probe
confirmed), so this IS the normal boot path, not a diagnostic detour. ROM+0x07A5A is a
nested `move.l D0,D1; swap D1; DBF D0,*; DBF D1,*` **DELAY loop**, not a terminal (the
checkpoint test's "terminal" flag on it is a FALSE positive — fix that table entry).

**Where the boot actually spends its time after the classifier (PC histogram, 2026-06-09):**
- The 0x07A5A delay is NOT the blocker. Decoded: `move.w (0x0D00).w,D0 ; mulu #0x1F4,D0 ;
  DBF D0,* / DBF D1,*` = `TimeDBRA(0x0D00) * 500` ≈ 390k iters for TimeDBRA=780, run ONCE.
  MAME executes the same delay on normal boot.
- The two genuine hot loops are POST memory operations:
  1. **ROM+0x0DB50-0x0DC1A (~1.15M hits)** — a bus-error-guarded pointer-follow
     (Memory-Manager heap / Slot-Manager NuBus declaration-ROM walk): installs vector 2
     (bus error) at 0x8, follows block pointers `(0x38,A6)`/`(0x3c,A6)` masked by the 24/32-bit
     mask `0x031A`, RTEs out of each fault. 1.15M faults = probing a large range / no NuBus
     cards (every probe bus-errors).
  2. **ROM+0x44734 (DiagTest_RAMFillAndXorWalk, ~590k hits)** — the 8 MB POST RAM walk.
- So the boot is running legitimate-looking long POST memory tests + a NuBus/heap probe.

**VERDICT (2026-06-09): a REAL downstream stall, not just slow.** `RealRom_Boot_ReachesOsBoot_2MB`
+ the 8MB progress test:
- 8 MB: furthest ROM+0x46382, then loops in 0xDB50 / 0x44734 forever — never advances past
  0x46382, never reaches Boot_AttemptBoot (ROM+0x002FC) in 120M instr.
- 2 MB: runs ~8.7M instr to the same furthest ROM+0x46382, then **runs off the rails** to an
  invalid PC 0x014520C5 and halts (a SEPARATE RAM-size-dependent bug — cf. §9 RAM-map).
So the boot does NOT reach the OS on either config. This is a **new, separate POST-memory
stall** at/around ROM+0x46382 (the bus-error-guarded heap/NuBus pointer-walk at 0x0DB50 and
the RAM walk at 0x44734) — NOT the Test-Manager divergence (fixed, green suite).

**Next investigation (separate from this doc's Test-Manager topic):**
1. Decode ROM+0x46382 and the 0x0DB50 bus-error-guarded walk: what is its termination
   condition, and why doesn't it terminate in our emulator? Likely our bus-error behaviour
   differs from MAME (we fault where MAME doesn't, or vice versa) — capture which addresses
   the probe touches and which fault, vs MAME.
2. The 2 MB run-off-the-rails (PC 0x014520C5) is a RAM-size bug — likely the same RAM-map /
   bank-contiguity assumption as §9; the IIci's POST RAM map handling needs to match the
   configured size.
Instruments: `RealRom_Boot_ProgressPastPOST`, `RealRom_Boot_ReachesOsBoot_2MB`,
`RealRom_Boot_Pc_FrequencyHistogram`. Ghidra: delay routine (0x7A4E) + alias gotchas
commented; see `DOCS/Ghidra_Annotation_Plan.md`.

### ROOT CAUSE of the post-POST stall (2026-06-09, `RealRom_Boot_CaptureBusErrorProbeAddresses`)
- MAME never executes the bus-error handler at ROM offset 0xDB50 (any mirror). Our boot hits
  it ~1.15M times. So **our emulator faults where MAME's heap is valid.**
- The Memory-Manager heap walk (deref `(0x38,A6)` at ROM offset 0xDC1A, after masking A6 with
  `Lo3Bytes`/`0x031A`) follows a block whose "next" link holds **`0x06DB6DB6` — the POST
  RAM-test pattern `0x6DB6DB6D`** (the RAM walk fills RAM with this). Masked → A6 = 0x00DB6DB6,
  deref `(0x38,A6)` = **0x00DB6DEE ≈ 13.7 MB, BEYOND our 8 MB RAM → unmapped → bus error**, and
  the bus-error recovery retries the same address forever (A6 never advances).
- So a heap-block link field **was never written with a valid pointer/terminator after the RAM
  test** — it still holds the test pattern. MAME's heap is valid here (it boots).
- **Hypothesis for the next step:** our emulator DROPPED the heap-init write to that field (a
  RAM region / overlay / fast-path write-swallow — cf. `feedback_vram_fastpath_shadow`), OR the
  RAM-map / heap-zone bounds are computed from a wrong RAM size so the heap is laid out over
  un-cleared pattern. Next: find where the ROM writes the heap zone's block links during init
  (Memory-Manager `InitZone`/`InitApplZone`), set a data-watchpoint on the faulting field
  (the block at A6 whose +offset link = 0x06DB6DB6), and confirm whether the ROM's write
  reaches our RAM (read-back) — if not, it's a dropped write; if the ROM never writes it, it's
  a layout/size bug. Compare the heap-zone setup against MAME.

---

## Related memory
- `reference_mame_maciici_oracle`, `project_maciici_44690_divergence_upstream_411b0`,
  `project_maciici_post_checkpoints`, `project_maciici_scc_post_probe_hypothesis`.
