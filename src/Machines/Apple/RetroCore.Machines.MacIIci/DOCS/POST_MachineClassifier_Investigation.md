# Mac IIci POST Machine-Classifier — Diagnostic-vs-Normal Routing Investigation

> **CORRECTION (2026-06-09):** the §6/§8 conclusion below — that adding the VIA1
> `+0x2000` "paired chip" alias (`0x50F02000`) and classifying as **class 2** is correct —
> is **WRONG**. MAME 0.244 proves `0x50F02000-0x50F03FFF` is an UNMAPPED gap (open-bus
> `0x00`); aliasing VIA1 there forced the paired Port A read to `0xC7`, corrupted the
> machine-ID signature, and routes an EARLIER diagnostic gate (ROM 0x008EC) into the SCC
> Test-Manager monitor. The `+0x2000` alias was a `feedback_no_rom_bypass_hacks` hack and
> has been removed. The real fix path is to match MAME's signature byte-for-byte (paired
> reads `0x00`; VIA1 reg0 must read `0xE7` not `0xC7`; etc.). See the authoritative
> writeup: `DOCS/MAME_TestManager_Divergence_Investigation.md` (§8-§11). The §1-§5 ROM
> decode below is still accurate and useful; the §6/§8 "class 2 is correct" verdict is not.

**Status:** SUPERSEDED — see correction banner above and
`DOCS/MAME_TestManager_Divergence_Investigation.md`. (Original header retained below.)
RESOLVED — root cause found, fix landed, regression test in place.
The IIci no longer routes into the SCC diagnostic monitor; it classifies as the
non-diagnostic machine-class 2 and proceeds into normal POST (RAM test). A new,
later boot stall (POST RAM-test phase) is the next item — separate from this one.
**Date:** 2026-06-07
**ROM:** `368CADFE - Mac IIci.ROM` (base `0x40000000`, also runs mirrored at `0x40800000`), MC68030 BE.
**Scope:** why our boot enters the SCC serial **diagnostic** test-manager (machine class 5)
instead of taking the **normal** boot path (class 0) that reaches the gray "?" insert-disk screen.

> Companion docs: `BIOS_POST_Walkthrough.md` (phase map), `SCC_DIAGNOSTIC_MONITOR.md`
> (the loop we get stuck in), `EMULATOR_MISMATCHES.md`, `MMIO_MAP.md`.

---

## 1. The symptom and the proof it is a bug

Our boot runs the real ROM end-to-end with no patches and reaches the POST hardware
classifier, which returns `D2 = 0xDC000505`. The machine-class byte `(D2 >> 8) & 0xFF = 0x05`
selects a **diagnostic** descriptor body whose I/O table includes the SCC (`0x50F0C000`),
so the boot lands in the SCC serial test-manager loop and never reaches the OS.

**This is confirmed to be OUR bug, not a ROM quirk:** MAME 0.244 with the *byte-identical*
ROM boots normally to the gray "?" floppy-disk insert screen
(`F:\Prog\Mame_0244\snap\maciici\0000.png`). POST passes on real hardware / MAME; it must
pass on ours.

---

## 2. Component comparison (6-agent MAME-vs-ours forensic pass)

Each chip was compared register-by-register against MAME's `apple/*.cpp`. Three components
**ruled themselves out**; the decision lives entirely in the VIA1 address-decode path.

| Component | Verdict | Evidence |
|---|---|---|
| **RBV** (`Chips.Apple/src/Video/RBV.cs` vs `apple/rbv.cpp`) | NOT the cause | Every signature-relevant register byte-identical: monitor-sense `0x30`, slot-status `0x7F`, IFR/IER `0x00`. |
| **RTC** (`Chips.Apple/src/RTC/MacRTC.cs` vs `apple/macrtc.cpp`) | NOT the cause | `data_r()` returns bit0 on both. The "PB=0x48 vs 0x08" delta is a VIA **PB6 output-pin** artifact, not the RTC. (Our PRAM is pre-seeded vs MAME's all-zero — real, but off the classifier path.) |
| **SCC** (`Chips.Zilog/src/SCC/Z8530/...` vs `machine/z80scc.cpp`) | NOT the cause | SCC is read only *inside* the diagnostic loop, **after** the class decision. Two real reset-value bugs found (see §7) but they cannot flip the routing. |
| **VIA1 + address map + ROM ground-truth** | **THE CAUSE** | All three agents converged on the walking-bit + signature probes on VIA1. |

---

## 3. The deciding ROM logic (decoded from raw opcodes)

### 3.1 Orchestrator — `0x40003064` (three calls to the walking-bit probe)

```
40003064: movea.l (0x8,A0),A2   ; A2 = descriptor[+8] = 0x50F00000  (VIA1 base)
40003068: lea (0x1c00,A2),A2    ; A2 = 0x50F01C00  (VIA1 register $E = IER, 0x200/reg stride)
4000306c: move.l #0x20000,D2    ; D2 = alias offset  (call 1)
40003076: jmp 0x40003124        ; -> walking-bit probe
4000307a: bne.w 0x40002f58      ; FAIL -> advance to next descriptor body
4000307e: bra.w 0x40002f64      ; PASS -> continue
40003082: ... D2 = 0x40000 ...  ; call 2 (alias 0x50F41C00), branch at 0x40003098
4000309c: subi.l #0x20000,D2    ; D2 = 0x20000 again -> call 3 (alias 0x50F21C00)
```

Three calls test the VIA1 IER aliases at offsets **`+0x20000` (`0x50F21C00`)** and
**`+0x40000` (`0x50F41C00`)**.

### 3.2 Walking-bit probe — `0x40003124`

Writes a walking bit to VIA1 IER (`0x50F01C00`) — `0xFF`, then clears bits one at a time
(`0x01,0x02,…`) exploiting the 6522 IER bit7 set/clear semantics — and requires every value
to read back **at `0x50F01C00` AND at the alias `A2+D2`**. It returns `Z=1` (PASS) only if
the full bit walk completes; **any mirror mismatch returns `Z=0` (FAIL)**, and the caller's
`bne` advances to the next (diagnostic) descriptor body.

> The probe's pass condition makes the ROM self-test the **authoritative spec** for the VIA1
> address decode: the IIci VIA1 *must* alias its register block at `+0x20000` and `+0x40000`.

### 3.3 Signature builder — `0x4000321A`

Builds a 4-byte machine signature `D1 = (s1<<24)|(s2<<16)|(s3<<8)|s4` via a DDR
read-modify-sample-restore on two chips:

| Sample | Chip | Read | DDR forced to |
|---|---|---|---|
| `s1` | VIA1 `0x50F00000` | RA (reg15 `0x1E00`) | `origDDRA & maskVia1DDRA` |
| `s2` | VIA1 `0x50F00000` | ORB (reg0) | `origDDRB & maskVia1DDRB` |
| `s3` | paired `0x50F02000` | RA | `origDDRA & maskPairedDDRA` |
| `s4` | paired `0x50F02000` | ORB | `origDDRB & maskPairedDDRB` |

Gated by descriptor flag `D0` bit 2 (VIA1 block) and bit 11 (paired block); for the normal
body `D0 = 0x00001F3F` → both run.

### 3.4 Classifier entry + match — `0x40002F18`

```
40002f1e: tst.b D2 ; beq 0x40002f52   ; first pass (D2.b==0) builds the signature
; ... build path runs the walking-bit probe then jmp 0x4000321a (signature) ...
; re-entrant pass walks the descriptor table:
40002f30: cmp.w (0x12,A1),D2          ; D2.w (signature-derived) vs descriptor key (+0x12)
40002f36: move.l (0x10,A1),D2         ; MATCH -> D2 = descriptor result 0xDC0000xx
; after signature build, transform at 0x40002f72:
40002f72: movea.l A2,A6
40002f74: move.b (-0x4,A0),D2         ; <-- D2 rebuilt from descriptor bytes + signature (NOT yet decoded)
```

### 3.5 Normal-body descriptor data (`A0 = 0x400033E8`)

| Address | Field | Value |
|---|---|---|
| `0x400033D4` | `D0` probe-select flags | `0x00001F3F` |
| `0x400033DC` | maskVia1DDRA | `0x10` |
| `0x400033DD` | maskVia1DDRB | `0x00` |
| `0x400033DE` | maskPairedDDRA | `0xC0` |
| `0x400033DF` | maskPairedDDRB | `0x00` |
| `0x400033F0` | I/O[+8]  VIA1 | `0x50F00000` |
| `0x400033F4` | I/O[+C]  SCC | `0x50F04000` |
| `0x400033FC` | I/O[+14] IWM | `0x50F16000` |

Descriptor result longwords observed: NORMAL `0xDC000004` (key `0x0004`),
DIAGNOSTIC `0xDC000505` (key `0x0505`); class-3 `0xDC000304`, class-2 `0xDC000204` are
intermediate descriptors.

---

## 4. Experimental validation (the lever is VIA1 aliasing)

Our bus mapped VIA1 at `0x50F00000` (`Via1Start`) plus one alt window at `0x50F40000`
(`Via1AltStart`, ported from MAME `maciici.cpp:419`). It did **not** alias `0x50F20000`, so
the `+0x20000` probe read unmapped `0x00` → FAIL → class 5.

Adding alias windows walked the fault code monotonically toward normal:

| VIA1 alias windows mapped | Route result | Class |
|---|---|---|
| baseline (`0x50F00000`, `0x50F40000`) | `D2 = 0xDC000505` | **5** |
| `+ 0x50F20000` | `D2 = 0xDC000304` | **3** |
| `+ 0x50F20000 + 0x50F02000` | `D2 = 0xDC000204` | **2** |
| `+ combos 0x50F22000/42000/60000/62000` | `D2 = 0xDC000204` (no change) | **2** |

The plateau at class 2 proves the residual is **not** an aliasing gap — adding the
"ignore bits 13/17/18" combination windows had no effect.

---

## 5. Live trace of the signature (test `RealRom_Boot_TraceSignatureBuilder`)

Captured at the signature builder (`0x40803222` entry, `0x408032B2` exit):

```
ENTRY @40803222  A0=0x408033E8
  VIA1(0x50F00000): DDRA=0x00 DDRB=0x00 RA=0xC7 ORB=0x08
  PAIR(0x50F02000): DDRA=0x00              RA=0xC7 ORB=0x08
END   @408032B2  D1=0xC708C708  s1=0xC7 s2=0x08 s3=0xC7 s4=0x08
```

Findings:

- **DDRA = 0x00 at the classifier**, so the descriptor masks `0x10` / `0xC0` are *no-ops*
  this pass — RA always reads the full PA strap.
- Built signature = `0xC708C708` = `[strap 0xC7][PB 0x08]` repeated, because we aliased the
  paired chip `0x50F02000` to VIA1 (so `s3=s1`, `s4=s2`).
- The raw signature `0xC708C708` does **not** equal the matched key `0x0204` — there is a
  **transform** (`0x40002F72` onward) between the built signature and the compared `D2.w`
  that has not yet been decoded. That transform is the next thing to read.

---

## 6. Resolution — the signature→class transform and the diagnostic gate

### 6.1 The descriptor match (`0x40002F72`)

After the signature builder returns `D1 = 0xC708C708`, the classifier matches it against a
table of descriptor bodies (`0x400032C4`):

```
40002f74: move.b (-0x4,A0),D2      ; D2.b = body discriminator
40002f7c: move.l (A0)+,D0          ; [loop] next body offset
40002f80: lea (-0x4,A0,D0),A1      ; A1 = descriptor body
40002f84: cmp.b (0x13,A1),D2       ; discriminator byte must match
40002f8a: move.l D1,D0             ; D0 = signature
40002f8c: and.l (0x20,A1),D0       ; D0 = signature & mask[+0x20]
40002f90: cmp.l (0x24,A1),D0       ; == expected[+0x24] ?
40002f96: bra.b 0x40002f36         ; MATCH -> D2 = body[+0x10] = 0xDC0000xx
```

So a body matches when **`(signature & mask[+0x20]) == expected[+0x24]`**. The NORMAL body
(`0x400035C0`, result `0xDC000004`) has **mask `0x40000008`, expected `0x00000008`**:

| mask bit | signature byte/bit | needs |
|---|---|---|
| `0x40000000` (bit 30) | s1 bit 6 = VIA1 RA (PA6) | 0 |
| `0x00000008` (bit 3)  | s4 bit 3 = paired ORB (PB3) | 1 |

### 6.2 The diagnostic gate (`0x40042930`) — class 2 is NOT diagnostic

```
4004293a: lsr.w #8,D2          ; D2.b = class = (D2>>8)&0xFF
4004293c: subi.b #-0x3,D2      ; D2.b = class + 3
4004294a: move.l (A0),D3       ; D3 = mask @ 0x40000908 = 0x00003900
4004294c: btst.l D2,D3         ; bit (class+3) of 0x3900
4004294e: beq.b 0x4004295a     ; CLEAR -> NORMAL ; SET -> SCC diagnostic
```

`0x3900` = bits 8/11/12/13, so only classes **5/8/9/10** are diagnostic. **Class 2 → bit 5 →
clear → NORMAL.** The earlier "class != 0 ⇒ diagnostic" reading was wrong.

### 6.3 PA6 must stay 1 — class 2, not class 0, is the IIci

Matching class 0 (normal descriptor) needs PA6 = 0, but MAME's `via_in_a` returns `0xc7`
("IIci: PA6 | PA2 | PA1", `maciici.cpp:339`) — **PA6 = 1 is the real IIci strap**. With the
correct `0xC7` strap the signature is `0xC708C708`, `& 0x40000008 = 0x40000008 ≠ 0x08`, so the
machine does **not** match class 0 — it matches the **class-2** descriptor (`0xDC000204`),
which is the IIci's own machine class and is non-diagnostic. (A throwaway experiment forcing
PA6 = 0 produced class 0 / `D2=0xDC000004`, but that is a *false* match against a different
Mac model and was rejected — the strap stays `0xC7`.)

### 6.4 Root cause + fix

The whole failure was the missing VIA1 decode aliases: without `0x50F02000` (+0x2000) and
`0x50F20000` (+0x20000), the walking-bit probe failed and the paired-chip signature byte was
wrong, dropping the machine to class 5 (diagnostic). MAME's narrow map omits `+0x20000` too,
but MAME never executes this probe path on its normal boot. The ROM's own self-test is the
authoritative spec for the VIA1 decode; adding the aliases is a correct port.

**Fix:** map VIA1 at its `+0x2000`, `+0x20000` (and existing `+0x40000`) aliases. Strap stays
`0xC7`. Result: class 5 → 2, gate passes, boot proceeds into normal POST.

---

## 7. Side findings (correctness, not the routing trigger)

From the SCC agent — real MAME-vs-ours reset-value mismatches in `Chips.Zilog`:

- **RR0** power-on: ours `0x56` (`ZeroCount|TxBufferEmpty|SyncHunt|TxUnderrun`) vs MAME `0x44`
  (`TxBufferEmpty|TxUnderrun`). MAME: `z80scc.cpp:1151-1152`; ours: `Channel.cs:91-92`.
- **RR1** power-on: ours `0x01` (`AllSent`) vs MAME `0x07` (`AllSent|ResidueCode1|ResidueCode2`).
  MAME: `z80scc.cpp:1153-1155`; ours: `Channel.cs:95`.

Neither affects the IIci class decision (SCC is read after it), but both should be corrected
for datasheet/MAME parity and could matter for Sun-2/Sun-3 which share the chip.

---

## 8. Landed fix

- `src/MacIIciMachine.cs`: VIA1 decode aliases `Via1Paired2000Start` (`0x50F02000`) and
  `Via1Mirror20000Start` (`0x50F20000`) attached alongside the existing `Via1AltStart`
  (`0x50F40000`), via `GappedAddressDecoder(via1, …, shift:9, mask:0xF)`. The strap stays
  `0xC7` (PA6 = 1).
- `tests/MacIIciBootExplorationTests.cs`:
  - `RealRom_Boot_ClassifierIsNotDiagnostic_Regression` — boots to the route result and
    asserts bit `(class+3)` of `0x3900` is clear (non-diagnostic). Locks the fix.
  - `RealRom_Boot_TraceSignatureBuilder` — the instrument that produced §5.

Verified: classifier returns class `0x02` (non-diagnostic); fast boot gate still green; the
boot now proceeds into normal POST (RAM test, pattern `0x6DB6DB6D` filling memory) instead of
the SCC diagnostic monitor.

## 9. Next stall — RAM-map descriptor list is empty (separate item)

After clearing the classifier the boot runs the full POST RAM test (writes `0x6DB6DB6D`
across Bank A then Bank B — both banks exercised) and then **hangs in the Memory Manager
RAM-map copy loop at ROM `0x40004508`** (PC pinned in `0x40804508-0x40804536` from ~14M steps
onward).

### What the loop does

`0x4000476C` builds the system RAM map: it calls the copy loop (`0x40004796`) with
`A0 = A5-0x58` (the installed-RAM descriptor list, `(addr,size)` pairs) and `A1 = A4-0x50`
(output), copying until `D2 == 0xFFFFFFFF`, then appends the framebuffer
(`A5-0x64` base / `A5-0x68` size).

### The bug — RESOLVED (traced — `RealRom_Boot_TraceRamMapDescriptorList`)

The copy loop's source is `A0 = 0x007FFFE4` (= `ramTop-0x1C`), read with the **MMU OFF**
(`MmuEnabled=0`, `TC` bit31 clear) — POST treats RAM as one contiguous `0..ramTop` block and
expects the `(addr,size)` list at the top. The list reads as **all zeros** because:

- The valid list physically lives in **Bank B** at `0x043FFFE4`:
  `{addr=0, size=0x800000}` then `0xFFFFFFFF` terminator (dumped via the bus).
- Our banked layout puts Bank B at physical `0x04000000`, so physical `0x7FFFE4` is the
  **inter-bank gap** (Bank A ends `0x400000`) → reads `0` → no terminator → `A0` runs away.

So the list *was* built correctly (in Bank B, written when the MMU mapped logical 8MB→Bank B);
the MMU-off re-read at physical `0x7FFFE4` misses it.

### Fix (landed)

Present Bank B **also** contiguously above Bank A (`0x00400000..0x007FFFFF`, same backing
array as the `0x04000000` window). Physical `0..ramTop` is then real contiguous RAM matching
the ROM's MMU-off model, while `0x04000000` is retained for the banked framebuffer logic.
Validated: RAM test sizes `0x00800000` contiguous, the loop terminates, boot advances to
`0x40842xxx`; classifier still NORMAL, framebuffer + `SurvivesSlotBRamTest` + fast gate green.

### Next stall — I/O mirror

The boot now loops at `0x40842xxx` with `A0=0x50000204` — an I/O address at the `0x50000000`
base, which MAME mirrors (`0x50000000 .mirror(0x00f00000)`, `maciici.cpp:411`) but we map only
at `0x50F00000`. The I/O-mirror question (previously thought ruled out on the class-5 path)
resurfaces on the class-2 normal path.

Diagnostic instruments added: `RealRom_Boot_TrajectoryAfterClassifier` (PC trajectory),
`RealRom_Boot_TraceRamMapDescriptorList` (the gap-vs-BankB capture above).
