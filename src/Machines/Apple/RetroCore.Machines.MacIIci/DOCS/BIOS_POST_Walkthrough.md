# Mac IIci BIOS POST — Walkthrough

**ROM:** 512 KB Mac IIci, big-endian uint32 checksum `0x368CADFE`.

**Scope:** cold-boot path from the MC68030 reset vector to either the
Happy Mac handoff (not yet reached in our emulator) or the
fault-recovery serial monitor at `0x40842AA4` (where boot currently
stalls). Toolbox / System Software / disk-driver code is OUT OF SCOPE.

**Status:** in progress. See
[`BIOS_POST_Walkthrough_PLAN.md`](BIOS_POST_Walkthrough_PLAN.md) for
phase plan. Phases marked `✅` are complete; `⏸` are pending.

---

## TL;DR — boot flow at a glance

```mermaid
flowchart TD
    R[Reset vector<br/>SSP=0x368CADFE<br/>PC=0x4080002A] --> T[ROM+0x002A: JMP trampoline]
    T --> E[ROM+0x008C: ResetEntry<br/>SR=0x2700, RESET, CACR, PMMU TC]
    E --> M[ROM+0x02E00: POST_Main<br/>SP=0x2600, VBR init, D2=0]
    M --> D[ROM+0x02F18: POST_DispatchTests<br/>★ descriptor walk ★]
    D --> R2[ROM+0x008E0: POST_RouteResult<br/>D2.high & DIAG_ROUTING_MASK?]
    R2 -->|D2=0 NORMAL| N[ROM+0x41118: POST_NormalBootEntry]
    R2 -->|D2.high in 5/8/9/10| F2[ROM+0x42AE4: diagnostic jump-table]
    N -->|chip init chain runs<br/>Phase 7..19| MR[POST_DispatchTests<br/>re-entered for more phases]
    MR -->|matches fault descriptor| SF[ROM+0x429AC: SCC fault-monitor block]
    SF --> SM[ROM+0x42AA0: SCC_SerialMonitor_StateMachine<br/>⛔ CURRENT STALL]
    SM -.->|expects serial terminal<br/>connection per Adrian Black| EX[*-prefix commands]
```

The stall in our emulator is at `SCC_SerialMonitor_StateMachine`. POST
succeeds; the BIOS routes into the serial fault-recovery monitor
because a chip-presence test fired in `POST_DispatchTests` (after
re-entry from `POST_NormalBootEntry`) and selected the
fault-diagnostic descriptor instead of the normal-boot-continuation
descriptor. **Phase 2** of this walkthrough is where we identify that
failing test.

---

## Conventions

### Mirror addressing

The 512 KB ROM is mirrored across the 16 MB physical window
`0x40000000..0x4FFFFFFF`. The CPU's reset PC of `0x4080002A` resolves
to ROM offset `(0x8002A & 0x7FFFF) = 0x2A`. Throughout this doc:

- **ROM-relative addresses** are written as `ROM+0xXXXXX` and are 19
  bits wide (`& 0x7FFFF`).
- **Ghidra addresses** match the image base `0x40000000`. So
  `ROM+0x008C` is at Ghidra address `0x4000008C`.
- **Runtime PCs** (what shows up in CPU traces) usually carry the
  upper-mirror flag, e.g. `0x4080008C`. Mask with `& 0x7FFFF` to
  recover the ROM offset for matching against this doc.

### Subroutine convention: LEA+JMP

The IIci ROM uses a recurring two-instruction call idiom:

```
LEA  (0x6, PC), A6     ; A6 = address of the instruction AFTER the JMP
JMP  target            ; target's last instruction is "JMP (A6)"
```

This is a **caller-saved return pointer in A6**, not a true subroutine
call (no stack push). Returns are `JMP (A6)`. Functions that call
sub-functions save their own A6 into A5 first, then restore it before
returning.

### Register usage

| Register | Common role on the boot path |
|---|---|
| A2       | VIA1 base (`0x50F00000`) once loaded |
| A3       | SCC base (`0x50F04000`) or other "current chip" pointer |
| A4       | Caller return PC saved by `POST_Main` |
| A5       | Local saved-return when calling sub-subroutines |
| A6       | LEA-target return pointer (per the LEA+JMP idiom above) |
| D2       | POST test-result code (high byte = phase that failed) |
| D7       | Boot state-machine flag vector. Bits documented per chapter. |

### D7 state-machine bits (cumulative)

| Bit | Meaning | Set by | Cleared by |
|---|---|---|---|
| 16  | "Got byte from SCC, process it"           | byte-processing path     | monitor outer loop |
| 17  | "SCC initialized"                          | `SCC_Init_FromRegisterPairTable` | force HW reset |
| 19  | "Received '*' command-prefix character"   | command-prefix detect    | command dispatch |
| 22  | "Use VIA1 T2 timeout in monitor wait"     | (UNKNOWN — open mystery)  | (UNKNOWN) |
| 27  | "Warm-boot indicator"                      | upstream USP probe       | normal-boot entry |

---

## Phase 1 — Reset + early POST ✅

**Region:** ROM+`0x0000` (vectors) through ROM+`0x02E26` (JMP into
`POST_DispatchTests`).

### Reset vector  (`ROM+0x0000`)

The first 8 bytes of the ROM are the MC68030's reset vector. Big-endian:

| Offset | Bytes | Value | Meaning |
|---|---|---|---|
| 0x00   | `36 8C AD FE` | `0x368CADFE` | Initial Supervisor Stack Pointer (SSP) |
| 0x04   | `40 80 00 2A` | `0x4080002A` | Reset PC |

Apple cleverly reuses the **ROM's 32-bit big-endian checksum** as the
SSP. If the ROM is corrupted, the SSP value also changes — and the
first stack push will land somewhere wrong, catching the corruption
at the very first cycle.

The reset PC lands in the **upper half of the mirrored ROM window**,
not in the low half. After mirror-masking `(0x4080002A & 0x7FFFF) =
0x2A`, fetch lands at ROM+`0x002A`.

### Reset trampoline  (`ROM+0x002A`)

```
ROM+0x002A:  4E FA 00 60      JMP  (0x60, PC)     ; -> ROM+0x008C
```

A single `JMP` to the real reset handler. The 4-byte vector words
in `ROM+0x000C..0x008B` are other exception handlers / data tables
that the BIOS loads into RAM later.

### ResetEntry  (`ROM+0x008C`)

The real reset handler. Six things, in order:

```
ROM+0x008C:  46 FC 27 00          MOVE.W  #0x2700, SR     ; sup mode, IPL=7
ROM+0x0090:  4E 70                RESET                   ; assert /RESET to chips
ROM+0x0092:  20 3C 00 00 20 00    MOVE.L  #0x2000, D0     ; D0 = CACR.IE bit
ROM+0x0098:  4E 7B 00 02          MOVEC   D0, CACR        ; enable I-cache
ROM+0x009C:  4E 7A 00 02          MOVEC   CACR, D0        ; read CACR back
ROM+0x00A0:  4A 80                TST.L   D0              ; non-zero -> 68020+
ROM+0x00A2:  67 08                BEQ.B   0x400000AC      ; skip PMMU on pre-020
ROM+0x00A4:  41 FA FF E4          LEA     (-0x1C, PC), A0 ; A0 = ROM+0x0070
ROM+0x00A8:  F0 10 40 00          PMOVE.L (A0), TC        ; load MMU TC
ROM+0x00AC:  4D FA 00 06          LEA     (0x6, PC), A6   ; A6 = ROM+0x00B4
ROM+0x00B0:  4E FA 2D 4E          JMP     0x40002E00      ; -> POST_Main
ROM+0x00B4:  60 00 08 2A          BRA.W   0x400008E0      ; -> POST_RouteResult
```

**What this accomplishes:**
1. `MOVE #0x2700, SR` puts the CPU into supervisor mode with interrupts
   completely masked (IPL=7). Stays this way through most of POST.
2. `RESET` asserts /RESET on every external peripheral — the VIAs, SCC,
   SCSI controller, IWM, sound chip — putting them into known states.
3. CACR write-read-test detects whether the CPU is a 68020+. If yes,
   it also enables the instruction cache. If no (would be a 68000/010
   masquerading), POST skips MMU init.
4. PMOVE TC loads the MMU Translation Control register from a longword
   stored in the ROM constants area at ROM+`0x0070`. The TC value here
   leaves MMU translation DISABLED (bit 31 = E = 0) — addresses pass
   through untranslated until `POST_NormalBootEntry` builds page tables.
5. LEA+JMP idiom: A6 = ROM+`0x00B4` (return address). Call `POST_Main`.
6. After `POST_Main` returns with D2 = phase result code,
   `BRA.W ROM+0x008E0` falls through into `POST_RouteResult`.

### POST_Main  (`ROM+0x02E00`)

Entry stub that sets up the early-POST environment and dispatches to
`POST_DispatchTests`:

```
ROM+0x02E00:  30 7C 26 00         MOVEA.W  #0x2600, SP
ROM+0x02E04:  28 4E               MOVEA.L  A6, A4         ; A4 = ResetEntry's return PC
ROM+0x02E06:  41 FA 00 7C         LEA      (0x7C, PC), A0 ; A0 = ROM+0x02E84
ROM+0x02E0A:  20 08               MOVE.L   A0, D0         ; D0 = 0x40002E84
ROM+0x02E0C:  B1 A0               CMP.L    -(A0), D0      ; pre-dec, compare
ROM+0x02E0E:  67 0A               BEQ.B    0x40002E1A     ; found self-ref
ROM+0x02E10:  4A 90               TST.L    (A0)
ROM+0x02E12:  66 F8               BNE.B    0x40002E0C     ; keep scanning
ROM+0x02E14:  41 F8 00 08         LEA      (0x8).W, A0    ; fallback -> low mem
ROM+0x02E18:  20 80               MOVE.L   D0, (A0)
ROM+0x02E1A:  50 88               SUBQ.W   #8, A0
ROM+0x02E1C:  4E 7B 88 01         MOVEC    A0, VBR
ROM+0x02E20:  74 00               MOVEQ    #0, D2         ; D2 = success
ROM+0x02E22:  4D FA 00 06         LEA      (0x6, PC), A6  ; A6 = ROM+0x02E2A
ROM+0x02E26:  4E FA 00 F0         JMP      0x40002F18     ; -> POST_DispatchTests
```

The interesting part is the **self-referencing pointer search** for
VBR. The BIOS walks backwards from `0x40002E84` looking for a longword
whose contents equal that longword's own address — the canonical
"magic self-pointer" idiom Mac ROMs use to bind VBR to a known
location without hardcoding it.

If no self-ref is found in the search range, the fallback installs one
at low memory `0x00000008`. Then `MOVEC A0, VBR` after subtracting 8
from `A0` to put the VBR pointer 8 bytes before the self-ref slot —
because the MC68030 vector table starts at VBR+0 (SSP) and VBR+4
(reset PC), and the self-ref slot becomes vector #2 (Address Error
handler).

After VBR is set, `D2 = 0` (initial result = success) and execution
jumps to `POST_DispatchTests` at `ROM+0x02F18`, with `A6 = ROM+0x02E2A`
as the return point.

### Chip access in Phase 1

**None.** Phase 1 only touches CPU control registers (SR, CACR, TC,
VBR) and the dedicated `RESET` instruction. The first chip access is
in Phase 2 / dispatcher handlers.

### Landmarks defined by Phase 1

| Landmark name      | PC (mirrored)    | ROM offset | What it means |
|---|---|---|---|
| `Reset_Trampoline` | `0x4080002A`     | `0x0002A` | First instruction after reset (JMP to ResetEntry) |
| `Reset_Entry`      | `0x4080008C`     | `0x0008C` | Disable interrupts + start CACR/MMU init |
| `POST_Main_Entry`  | `0x40802E00`     | `0x02E00` | POST_Main stub start |
| `POST_Main_VBR_Set`| `0x40802E1C`     | `0x02E1C` | MOVEC A0, VBR done |
| `POST_Main_Dispatch`| `0x40802E26`    | `0x02E26` | JMP into POST_DispatchTests |

---

## Phase 2 — POST_DispatchTests 🚧 (in progress)

**Region:** ROM+`0x02F18`..`0x03150` (dispatcher) + descriptor table at
ROM+`0x032B0`..`0x03300` + descriptors at ROM+`0x035C0`..`0x03940`.

### Dispatcher entry  (`ROM+0x02F18`)

POST_Main JMPs here with `D2 = 0` (first time) or `D2 = result-code`
(on re-entry from a test handler). The dispatcher has two distinct
entry paths:

```mermaid
flowchart TD
    E[ROM+0x02F18 POST_DispatchTests] --> S[BSET #27,D7<br/>SP saved to A5]
    S --> T{D2.b == 0?}
    T -- yes --> F[ROM+0x02F52: FIRST-TIME path<br/>walks Table 2 at ROM+0x032B4]
    T -- no --> R[ROM+0x02F22: RE-ENTRY path<br/>walks Table 1 at ROM+0x032C0]
    R --> K[CMP.W desc[+0x12], D2.w]
    K -- mismatch --> R
    K -- match --> H[descriptor's handler runs]
    F --> H2[handler at A0+A2 jumps via descriptor]
```

### Descriptor Table 1 (re-entry path, D2 != 0)  ROM+`0x032C0`

15 entries (last one is the `0x00000000` terminator). Each entry is
a 4-byte PC-relative offset to its descriptor.

| Idx | Entry addr   | Offset       | Descriptor addr | Key (word at +0x12) | Handler PC* |
|----:|--------------|-------------:|-----------------|---------------------|-------------|
| 1   | `0x400032C4` | `0x000002FC` | `0x400035C0`    | `0x0004`            | `0x400033E8` |
| 2   | `0x400032C8` | `0x00000338` | `0x40003600`    | `0x0104`            | `0x400033E8` |
| 3   | `0x400032CC` | `0x00000374` | `0x40003640`    | `0x0304`            | `0x400033E8` |
| 4   | `0x400032D0` | `0x000003B0` | `0x40003680`    | `0x0204`            | `0x400033E8` |
| 5   | `0x400032D4` | `0x000003EC` | `0x400036C0`    | `0x0505`            | `0x4000349C` |
| 6   | `0x400032D8` | `0x00000428` | `0x40003700`    | `0x0505`            | `0x4000349C` |
| 7   | `0x400032DC` | `0x00000524` | `0x40003800`    | `0x0605`            | `0x4000348C` |
| 8   | `0x400032E0` | `0x000004E0` | `0x400037C0`    | `0x0706`            | `0x40003530` |
| 9   | `0x400032E4` | `0x0000045C` | `0x40003740`    | `0x0905`            | `0x4000349C` |
| 10  | `0x400032E8` | `0x00000498` | `0x40003780`    | `0x0A05`            | `0x4000349C` |
| 11  | `0x400032EC` | `0x00000554` | `0x40003840`    | `0xFD04`            | `0x400033E8` |
| 12  | `0x400032F0` | `0x00000590` | `0x40003880`    | `0xFD05`            | `0x4000348C` |
| 13  | `0x400032F4` | `0x000005CC` | `0x400038C0`    | `0xFD06`            | `0x40003530` |
| 14  | `0x400032F8` | `0x00000608` | `0x40003900`    | (special)           | `0x40003344` |

*Handler PC computed from descriptor's `desc + (signed long at +0x00)`.

**Key observations:**

- Only **5 unique handler entry points**: `0x400033E8`, `0x4000348C`,
  `0x4000349C`, `0x40003530`, `0x40003344`.
- The descriptors differ in their 64-byte payload (config / chip
  pointers / expected values), not in their handler — they're like
  "instances" of 5 test types, each with different parameters.
- Key low-byte pattern: `04`, `05`, `06`. High-byte families: `00`,
  `01`, `02`, `03`, `05`, `06`, `07`, `09`, `0A`, `FD` (= -3 signed).
- The `FD` high-byte family (idx 11-13) are the **fault-recovery
  descriptors** — they match phase codes that POST returned with the
  high bit set, indicating a previous test failed. These are most
  likely where our fault path enters.
- **None of the 5 handler entry points is anywhere near `0x429AC`**
  (the SCC fault-monitor block we've been chasing). The SCC monitor
  must therefore be reached INDIRECTLY — one of these 5 handlers does
  its own work then JMPs to the SCC monitor block when a chip-presence
  check fails.

### Descriptor Table 2 (first-entry path, D2 == 0)  ROM+`0x032B4`

3 entries, 4 bytes each, PC-relative offsets:

| Idx | Entry addr   | Offset       | Target addr     |
|----:|--------------|-------------:|-----------------|
| 0   | `0x400032B4` | `0x00000134` | `0x400035E8`    |
| 1   | `0x400032B8` | `0x000001D4` | `0x4000368C`    |
| 2   | `0x400032BC` | `0x00000274` | `0x40003730`    |

These target addresses fall INTO existing descriptors (e.g. `0x400035E8`
is +0x28 into descriptor 1). The first-entry dispatcher does an extra
indirection (`MOVE.L (-8, A0), A2; JMP (0, A0, A2)`) to land on a
specific sub-routine of that descriptor.

### Descriptor anatomy (64 bytes)

Each descriptor in Table 1 is 64 bytes laid out as:

| Offset | Size | Meaning |
|--------|------|---------|
| +0x00  | long (signed) | PC-relative offset to the descriptor's handler |
| +0x04  | long | (per-descriptor data; varies — possibly hash / size?) |
| +0x08  | long | (per-descriptor data) |
| +0x0C  | long | (per-descriptor data) |
| +0x10  | byte | always `0xDC` (descriptor marker?) |
| +0x11  | byte | high byte of phase code (the "0x00".."0xFD" prefix above) |
| +0x12  | word | **KEY** — the value of D2.w that selects this descriptor |
| +0x14  | long | flags / mode mask |
| +0x18  | long | conditional test value (read at dispatcher 0x02F3E) |
| +0x1C  | long | secondary conditional test value (read at 0x02F44) |
| +0x20  | long | (often `0x40000008` — absolute address) |
| +0x24  | long | second masked-compare value (read at 0x02F90) |
| +0x28  | long | (data) |
| +0x2C  | long | (data) |
| +0x30..0x3F | mostly zero | reserved |

### Chip-pointer tables (not handler code!)

**Critical correction:** the addresses `0x400033E8`, `0x4000348C`,
`0x4000349C`, `0x40003530`, `0x40003344` are **NOT handler code** —
they are **chip-pointer tables** (data, not instructions).

The dispatcher's continuation after a descriptor match is:

```
40002F36:  MOVE.L (0x10,A1), D2    ; D2 = phase result code (from desc+0x10)
40002F3A:  MOVEA.L (A1), A0         ; A0 = signed offset at desc+0x00
40002F3C:  ADDA.L A1, A0            ; A0 += A1 -> A0 = chip-table base
40002F3E:  MOVE.L (0x18,A1), D0     ; D0 = flag bits (from desc+0x18)
40002F44:  MOVE.L (0x1C,A1), D1     ; D1 = secondary flags (from desc+0x1C)
40002F4C:  BCLR #27, D7
40002F50:  JMP (A6)                  ; RETURN to caller (POST_Main+0x2A)
```

The dispatcher **returns**; it does NOT JMP to a handler at A0. The
actual test code lives in **POST_Main's continuation** at
ROM+0x02E2A, which uses A0 + D0/D1/D2 to drive the test against the
chips listed in A0's table.

### Chip-table format

Decoded sample of table at `0x400033E8` (used by descriptors with
keys `0x0004 / 0x0104 / 0x0204 / 0x0304 / 0xFD04`):

| Slot | Value         | Interpretation |
|------|---------------|----------------|
| [0]  | `0x40800000`  | ROM upper-mirror base (test-context anchor) |
| [1]  | `0x58000000`  | (unknown — possibly NuBus / pseudo-slot space) |
| [2]  | `0x50F00000`  | **VIA1 base** |
| [3]  | `0x50F04000`  | **SCC base** |
| [4]  | `0x50F16000`  | (within SCSI alt window?) |
| [5]  | `0x50F12000`  | (SCSI alt) |
| [6]  | `0x50F02000`  | (VIA1 alt — same chip, second decode) |
| [7]  | `0x50F14000`  | **ASC base** |
| [8]  | `0x50F20000`  | (RBV area) |
| [9]  | `0x50F40000`  | **VIA1 alt mirror** |

Test code in POST_Main's continuation indexes into this table per
descriptor's flag bits (D0/D1) to pick which chip(s) to probe.

### Implication for the failing-test hunt

The **chip-table family** tells us WHICH CHIPS each test variant
probes:

- `0x400033E8` (type-4 tests, descriptors 1/2/3/4/11): probes
  VIA1 + SCC + SCSI alt + ASC + RBV + VIA1 alt.
- `0x4000348C` (type-5, descriptors 7/12): a different chip group.
- `0x4000349C` (type-5, descriptors 5/6/9/10): another chip group.
- `0x40003530` (type-6, descriptors 8/13): yet another.
- `0x40003344` (special, descriptor 14): special.

When our boot fails a chip-presence test, the test sets D2.b high to
the fault code, the dispatcher re-enters, matches one of the `FDxx`
descriptors, the dispatcher loads that descriptor's chip-table into
A0, and POST_Main's continuation runs the **fault path** that
eventually chains to the SCC fault monitor at `0x400429AC`.

**The right next step** is to disassemble POST_Main's continuation at
ROM+0x02E2A to see how it uses A0/D0/D1/D2 to drive the test — that
shows exactly which chip register each test variant probes. Once we
know the probe, we can compare against our emulator and find the
divergence.

**Status:** dispatcher structure decoded, descriptor table mapped,
chip-pointer tables identified, failure key empirically captured
(`D2.W = 0xFD05`), failing test handler identified (`0x40003064`),
classifier identified (`0x4000321A`), and **the probed chips have
been resolved to VIA1 (`0x50F00000`) and a paired VIA-class chip at
`0x50F02000`**.

### Phase 2.5 — The failing test (decoded 2026-05-19 PM)

**Empirical trace (test `RealRom_FindWhereD2_BecomesFD05`):**
D2 first takes `0x5000FD05` at instruction step 318 from reset,
matching descriptor at `0x40003880` (KEY at +0x12 = `0xFD05`).
PC ring buffer shows the call chain:
`POST_Main (0x40002E00)` → `POST_DispatchTests (0x40002F18)` →
test handler at `0x40003064` → inner sub at `0x40003124` (3 passes) →
classifier at `0x4000321A` → dispatcher descriptor walk → match.

**Test handler at `0x40003064`** — three-pass register probe:

```asm
40003064: movea.l (0x8,A0), A2     ; A2 = chip-pointer +0x8 = 0x50F00000 (VIA1)
40003068: lea (0x1c00,A2), A2       ; A2 += 0x1C00 (= VIA reg 14 IER, 0x200 stride)
4000306c: move.l #0x20000, D2       ; D2 = 128 KB walk count
40003072: lea (0x6,PC), A6
40003076: jmp 0x40003124            ; inner-probe routine
4000307a: bne.w 0x40002f58          ; fail -> next test
; second iteration with count 0x40000 then SUB #0x20000 (mid-range stride probe)
; third iteration ends with `bra.w 0x40002F64` (success path to classifier)
```

The 0x20000-byte stride and 0x1C00 (= VIA register 14 = IER) offset is
the classic Apple VIA-decode-aliasing existence test. The probe walks
the VIA1 128 KB decode window and verifies that the VIA's IER register
appears at every 0x20000-byte alias.

**Classifier at `0x4000321A`** — two-VIA register cross-probe:

```asm
4000321a: moveq #0, D1
4000321c: btst.l #0x2, D0           ; bit 2 of D0 -> probe VIA1?
40003220: beq.b 0x40003266
40003222: movea.l (0x8,A0), A1      ; A1 = VIA1 = 0x50F00000
40003226: move.b (0x1e00,A1), D2b   ; read VIA reg 15 (vBufA)
4000322a: lsl.w #0x8, D2w
4000322c: move.b (0x600,A1), D2b    ; read VIA reg 3  (DDRA)
40003230: move.b D2b, D1b
40003232: and.b (-0xc,A0), D1b      ; AND with descriptor mask
40003236: move.b D1b, (0x600,A1)    ; write back to DDRA
4000323a: move.b (0x1e00,A1), D1b   ; re-read vBufA
4000323e: move.b D2b, (0x600,A1)    ; restore DDRA
... same pattern for DDRB (0x400) and vBufB (0x0) ...
40003266: swap D1
40003268: btst.l #0xb, D0           ; bit 11 of D0 -> probe VIA2?
4000326c: beq.b 0x400032b2
4000326e: movea.l (0x2c,A0), A1     ; A1 = VIA2/paired-chip = 0x50F02000
... identical 4-register probe on (0x2C,A0) ...
400032b2: jmp (A6)                   ; return with D1 = test result
```

The classifier reads/modifies/restores four VIA registers
(`vBufA`, `DDRA`, `DDRB`, `vBufB`) on both VIA1 (`(0x8,A0)`) and the
paired chip (`(0x2C,A0)` — likely VIA1 mirror at `0x50F02000` or a
VIA2 stub).  The masked-write returns the post-mask byte; classifier
accumulates D1 from all eight reads.

**Chip-pointer tables (decoded 2026-05-19, summary):**
Every table at `0x400033E8`, `0x4000348C`, `0x40003530` starts with
header `40 80 00 00 58 00 00 00 50 F0 00 00`. Offset `+0x08` is
universally `0x50F00000` (VIA1), `+0x0C..+0x14` are SCC/IWM, `+0x20`
is SCSI, `+0x2C` is the paired VIA-class chip (`0x50F02000`), `+0x30`
is ASC (`0x50F14000`), and `+0x38` is RBV (`0x50F24000`). The table
at `0x40003344` is zero-filled (placeholder / disabled).

**The bug is in our VIA1 (or paired-chip) emulation.** Specifically,
one of these byte reads from VIA1 or `0x50F02000`:

- `(0x1E00, A1)` = VIA reg 15 (vBufA)
- `(0x0600, A1)` = VIA reg 3 (DDRA)
- `(0x0400, A1)` = VIA reg 2 (DDRB)
- `(0x0000, A1)` = VIA reg 0 (vBufB)

returns a value that, after AND with descriptor mask bytes at
`(-0xC..-0x9, A0)`, makes the classifier emit fault code `0x05`.

**Next session's work** is purely emulator-side:
1. Confirm what `MacIIciMachine` maps at `0x50F00000` and `0x50F02000`
   (likely the Apple VIA1 chip; the 0x50F02000 may be VIA1 alias or
   a stub).
2. Run a unit test that does byte R/W at the four register offsets
   on both chip bases — read returned value compared against Apple
   docs for VIA1 power-on state.
3. Fix the VIA1 implementation so the register-existence + masked-RW
   sequence produces the same D1 that the unmodified ROM expects
   (most likely: VIA register decode is wrong, or DDR/buf bits are
   not preserved across write-then-read).

Per `feedback_no_rom_bypass_hacks` — do not patch the ROM to skip
this test. Fix VIA1 emulation.

---

## Phase 3 — POST_RouteResult

**Region:** ROM+`0x008E0`..`0x00904` (routing core) plus the routing-mask
constant at ROM+`0x00908` and the diagnostic jump-table head at
ROM+`0x42AE4`.

`POST_RouteResult` is the very small (24-byte) router that decides what
happens after `POST_Main` / `POST_DispatchTests` returns with a result
in `D2`. The caller is the `BRA.W` tail of `Reset_Entry` at
ROM+`0x000B4` (`BRA.W 0x400008E0`). On entry:

- `D2.l` carries the POST result code. The **high byte of the low word**
  (`(D2 >> 8) & 0xFF`) is the "phase / fault class" selector — `0x00`
  means "POST passed, go boot", non-zero values select diagnostic
  branches. `0xFD` etc. are handled upstream in `POST_DispatchTests`
  and never reach here.
- All other CPU state is as `POST_Main` left it: supervisor mode,
  IPL=7, MMU disabled, VBR installed, SP=`0x2600`.

The router picks one of two destinations:

- **Normal-boot path** → JMP `ROM+0x41118` (`POST_NormalBootEntry`,
  Phase 4's entry point).
- **Diagnostic path** → JMP `ROM+0x42AE4` (head of the diagnostic
  jump-table — short BRAs into the SCC fault-monitor / built-in test
  routines).

### Routing decision tree

```mermaid
flowchart TD
    E[POST_RouteResult<br/>ROM+0x008E0<br/>D2 = POST result] --> M[D3 = D2.w >> 8<br/>D3.b += 3]
    M --> B{BTST D3, 0x00003900<br/>DIAG_ROUTING_MASK}
    B -- bit clear --> N[LEA 0x4081E.L, A0<br/>JMP 0x4081E + A0*1<br/>= ROM+0x41118]
    B -- bit set   --> D[LEA 0x42BF4.L, A0<br/>JMP 0x42BF4 + A0*1<br/>= ROM+0x42AE4]
    N --> P4[Phase 4<br/>POST_NormalBootEntry<br/>chip-init chain]
    D --> P5[Diagnostic jump-table<br/>BRAs into SCC fault monitor /<br/>built-in self-tests]
```

Note: both JMPs use the indexed-PC form `JMP (disp, PC, A0.l*1)` but
because `A0` was just loaded with the same absolute longword the JMP
uses as its base, the effective target is just `A0` itself — the
PC-relative scaling cancels out. The disassembly form is a quirk of
how the assembler encoded a small absolute-into-mirror jump.

### Routing math, annotated

```
400008e0: 36 02              move.w D2w, D3w        ; D3.w = D2.w (lower word of POST code)
400008e2: e0 4b              lsr.w  #8, D3w         ; D3.w = D2.w >> 8 (the "phase byte")
400008e4: 04 03 00 fd        subi.b #-3, D3b        ; D3.b = phase + 3   (range shift, see below)
400008e8: 28 3a 00 1e        move.l (0x1e,PC), D4   ; D4 = [PC+0x1E] = [0x40000908] = 0x00003900
400008ec: 07 04              btst.l D3, D4          ; test bit D3 in DIAG_ROUTING_MASK
400008ee: 67 0a              beq.b  0x400008fa      ; bit clear -> normal-boot path
400008f0: 41 f9 00 04 2b f4  lea    (0x42bf4).l, A0 ; A0 = diagnostic target absolute
400008f6: 4e fb 88 f8        jmp    (-0x8,PC,A0.l*1); -> 0x40042AE4 (diagnostic jump-table)
400008fa: 41 f9 00 04 08 1e  lea    (0x4081e).l, A0 ; A0 = normal-boot target absolute
40000900: 4e fb 88 f8        jmp    (-0x8,PC,A0.l*1); -> 0x40041118 (POST_NormalBootEntry)
40000908: 00 00 39 00        dc.l   0x00003900      ; DIAG_ROUTING_MASK
```

The `subi.b #-3` is a compact way of writing `add.b #3` (`-(-3) = +3`),
chosen so the mask can use low bit indices and still cover phase byte
values that would otherwise sit above 8. After the shift `D3.b` ranges
over the **diagnostic-bit index** rather than the raw phase byte.

### `DIAG_ROUTING_MASK = 0x00003900`

Hex `0x3900` = binary `0011 1001 0000 0000`. The set bits, mapped back
through `D3 = phase + 3`, identify which `D2` high-byte values route to
the diagnostic jump-table:

| Mask bit | D3 value (= bit index) | Phase byte (D3 − 3) | Diagnostic class (per `0x42AE4` jump-table) |
|---------:|-----------------------:|--------------------:|----------------------------------------------|
| 8        | 8                      | 5                   | Slot 5 — SCC fault-monitor entry             |
| 11       | 11                     | 8                   | Slot 8 — VIA1 / power diagnostic              |
| 12       | 12                     | 9                   | Slot 9 — RAM diagnostic                      |
| 13       | 13                     | 10                  | Slot 10 — extended self-test                  |

(Class names inferred from the BRA destinations in the jump-table at
`0x40042AE4`; this section only documents the routing — Phase 5 already
covers the SCC fault-monitor branch in detail.)

A `D2` high-byte of **any other value** (including `0`, `1`, `2`, `3`,
`6`, `7`, `0xFD`, ...) leaves the BTST result clear and falls through to
the normal-boot LEA/JMP. The non-routed cases are not failures — values
like `0xFD` are consumed upstream by `POST_DispatchTests` and never
propagate to `POST_RouteResult`.

### Why our boot takes the normal-boot path

Empirically, when `POST_RouteResult` is entered on the real-ROM trace,
`D2 = 0x00000000`. With `D2.high = 0`, `D3 = 0 + 3 = 3`, and bit 3 of
`0x00003900` is clear, so the BTST sets Z and the `BEQ` falls through to
the normal-boot LEA/JMP at ROM+`0x008FA`.

This is locked in by the NUnit test
`RealRom_CaptureD2_AtPostRouteResultEntry` in
`MacIIciBootExplorationTests.cs`, which steps the real ROM from reset
and asserts `D2 == 0` when `PC == 0x408008E0`. Any future regression
that lands here with a non-zero phase byte will flip the boot into the
diagnostic table and fail the test — pinpointing the upstream phase
that started failing.

### Landmarks added by Phase 3

| Landmark name             | PC (mirrored)   | ROM offset | What it means                          |
|---------------------------|-----------------|-----------:|----------------------------------------|
| `POST_RouteResult_Entry`  | `0x408008E0`    | `0x008E0`  | Phase 3 router entry                   |
| `POST_RouteResult_DiagJmp`| `0x408008F6`    | `0x008F6`  | JMP into diagnostic jump-table         |
| `POST_RouteResult_NormJmp`| `0x40800900`    | `0x00900`  | JMP into `POST_NormalBootEntry`        |
| `DIAG_ROUTING_MASK`       | `0x40000908`    | `0x00908`  | `dc.l 0x00003900` — diag-bit mask      |

**Status:** ✅ done.

---

## Phase 4 — POST_NormalBootEntry chain

**Region:** ROM+`0x41118` onwards (extends through ROM+`0x47624`).

This phase is what a HEALTHY IIci runs after `POST_RouteResult` picks
the normal-boot branch (D2=0 at end of Phase 2). It walks the
chip-init chain that corresponds to Apple's POST phases 7..19:
clear early CPU state, initialise the on-board chips in order
(VIA1/RBV → ASC → SCSI → VIA2 → IWM → ADB), then sweep NuBus for
declaration ROMs, size physical RAM, and finally jump into the
System ROM dispatcher that loads the boot disk.

> ⚠️ **Our emulator never reaches Phase 4.** `POST_DispatchTests`
> in Phase 2 fails the VIA1 / paired-VIA cross-probe and sets
> `D2.w=0xFD05` long before `POST_RouteResult` runs. Phase 4 is
> documented here for completeness — every stage below is
> **📋 documented but not exercised in our emulator** until the
> Phase 2.5 VIA1 emulation bug is fixed.

### Entry-stage flow

```mermaid
flowchart TD
    A[ROM+0x41118<br/>POST_NormalBootEntry] --> B[Clear D6/D7<br/>VBR=ROM+0x40EEE]
    B --> C[ROM+0x4132E<br/>State-vector probe via D7]
    C --> D{Warm-boot flag<br/>D2 bit 30?}
    D -- set --> E[ROM+0x4113C<br/>Magic 0xAAAA5555 check<br/>JMP saved A0]
    D -- clear --> F[ROM+0x4115A<br/>USP probe -> D2]
    F --> G{D2 bit 27<br/>(SCC re-init)?}
    G -- set --> H[ROM+0x42E48<br/>SCC_LoadChipPointers_FromUSP<br/>JMP ROM+0x416C0]
    G -- clear --> I[ROM+0x4117E<br/>USP probe -> ROM+0x4142C]
    I --> J[A2 = USP+0x8<br/>= VIA1 base 0x50F00000]
    J --> K{D2.b switch:<br/>0x03 / 0x05 / 0x06}
    K --> L[ROM+0x411A4<br/>Clear VIA1 DDRA bit0<br/>+ vBufA bit1]
    L --> M[ROM+0x411B0<br/>Test vBufA bit0]
    M --> N[ROM+0x411E0<br/>MOVEC CACR<br/>ICACHE+IBE enable, DCACHE off]
    N --> O[ROM+0x411F4<br/>D7w=1, JMP ROM+0x44690<br/>= primary chip-init dispatcher]
    O --> P[STARTUPROMTEST @ 44690<br/>then chip-init JMP chain @ 41202]
    P --> Q[Jump to System ROM<br/>dispatcher / Happy Mac]
```

### Per-stage breakdown

| Stage | ROM addr | What it does (high level) |
|------:|----------|----------------------------|
| 4.0  | `0x40041118` | **State clear** — `MOVEQ #0,D7` and `MOVEQ #0,D6`, then `LEA (-0x22E,PC),A1` loads the runtime VBR (ROM+0x40EEE, the post-POST exception-vector image) and `MOVEC A1,VBR`. SP is saved into A5 as the monitor-restart anchor. |
| 4.1  | `0x4004132E` | **State-vector probe** (sub from 0x4112A). Inspects the D7 bit-vector / warm-boot indicators that `POST_RouteResult` may have left set, returns updated D2 in flags so the entry stub can branch warm-boot vs cold-boot. |
| 4.2  | `0x4004113C` | **Warm-boot magic check** (only if `D2 bit 30` set). Loads a saved `{D0,A0}` pair from `(0x4,A0)`, compares D0 against `0xAAAA5555` and, on match, `JMP (A0)` — a "resume from sleep / soft restart" hand-off to a previously parked PC. Cold boot skips this entirely. |
| 4.3  | `0x4004115A` / `0x4004117E` | **USP-shadow probe** (`MOVE USP,A0`). The USP register doubles as a 32-bit scratch the BIOS uses to remember which chip pointer table is current; `D2` is loaded from it and bit 27 ("SCC re-init wanted") is tested. Cold boot path falls through to `0x4004117E` which calls the sub at `ROM+0x4142C` to validate the pointers. |
| 4.4  | `0x40042E48` | **SCC chip-pointer reload** (shared with Phase 5). Only reached on the bit-27 branch; otherwise control merges back at `0x4004117E`. |
| 4.5  | `0x40041186` | **VIA1 latch via A2** (`MOVEA.L (0x8,A0),A2` → `A2 = 0x50F00000`). All subsequent VIA register touches in this stage are `(0x600,A2)` = DDRA, `(0x1E00,A2)` = vBufA — same register window the Phase 2.5 cross-probe uses. |
| 4.6  | `0x400411A4` | **VIA1 reset bits** (D2.b=0x03 path): `BCLR.B #0,(0x600,A2)` clears DDRA bit 0 (PA0 -> input) and `BCLR.B #1,(0x1E00,A2)` clears vBufA bit 1 ("sound enable" on IIci is PA1 on RBV-equivalent VIA1). D2.b=0x05/0x06 paths skip the BCLRs and go straight to the vBufA bit 0 test at `0x400411B0`. |
| 4.7  | `0x400411E0` | **CACR shake** — `MOVEC CACR,D0`, `ORI.W #0x9,D0` (enable ICACHE + I-burst), `ANDI.W #-0x101,D0` (force DCACHE off + CIE off), `MOVEC D0,CACR`. The IIci leaves the data cache OFF during chip-init because RBV / SCSI / IWM windows are not safely cacheable. |
| 4.8  | `0x400411F4` | **`STARTUPROMTEST`** — `MOVE.W #1,D7w; JMP 0x40044690`. Apple lst name **STARTUPROMTEST** (ROM checksum loop), **not** a per-chip init dispatcher. Returns via `JMP (A6)` to `0x400411FC`; on success falls into the chip-init stub chain at `0x40041202`. |
| 4.9  | `0x40043148` | **`U_RDXBYTE`** — called from the settle loop at `0x400411D4` with `D5 = 0xC8..0xCC`. Used as a timing/poll hook between init passes (read SCC while counting). |
| 4.10 | `0x400416C0` | **`U_SETSCCIOPBYPASS`** — SCC IOP bypass table program + readback (lst). Entered from `0x40041170` when USP shadow **D2 bit 27** set. Returns phase count in **D6**. |
| 4.11 | `ROM+0x41202` onwards | **Chip-init LEA+JMP chain** (Ghidra plate comment @ `0x40041202`). Stubs call **JGETHARDWAREINFO** (`0x4142C`), **SIZEMEMORY** (`0x431C0`), **BlockCompare** (`0x45C6E`), **PGC_ControlLines** / **PGC_DataBus**, **INITOVERPATCH_ApplyPatches** / **INITOVERPATCH_LocateDRVR**, etc. Listing repaired 2026-05-19. |
| 4.12 | (end of chain) | **Hand-off to System ROM** — once chip-init completes, the chain falls through into the high ROM dispatcher (`ROM+0x46xxx`/`0x47xxx`) which performs the Happy-Mac display, reads the boot block from the selected SCSI device, and jumps to the loaded System file's `Boot Blocks` entry. We have no traces past `0x41118` because boot stalls in Phase 5. |

### Ghidra symbols in the Phase 4 range (2026-05-19)

| Ghidra name | ROM+ | lst / evidence |
|-------------|------|----------------|
| `U_STARTTEST1` | `0x41118` | U_STARTTEST1 |
| `U_SETSCCIOPBYPASS` | `0x416C0` | U_SETSCCIOPBYPASS |
| `U_RDXBYTE` | `0x43148` | U_RDXBYTE |
| `U_SENDTOCLK` | `0x430D2` | U_SENDTOCLK |
| `SIZEMEMORY` | `0x431C0` | SIZEMEMORY |
| `U_STARTTEST1_RamPatternInvertTest` | `0x43266` | RE — RAM invert/compare helper |
| `STARTUPROMTEST` | `0x44690` | STARTUPROMTEST (ROM checksum) |
| `BlockCompare` | `0x45C6E` | RE — `cmpm.b` block compare |
| `PGC_ControlLines` / `PGC_DataBus` | `0x46240` / `0x46390` | lst |
| `INITOVERPATCH_CheckPresent` / `ApplyPatches` / `LocateDRVR` | `0x474D8` / `0x47524` / `0x47624` | RE children of lst `INITOVERPATCH` |

Instruction-level stepping still deferred until Phase 2.5 VIA1 passes.

### Why this matters for our port

When the VIA1 emulation in Phase 2.5 is corrected, the CPU will
exit `POST_DispatchTests` with `D2=0`, `POST_RouteResult` will
JMP here, and **every chip in our `MacIIciMachine` will be probed
for real**. The most likely next-failure points (in execution
order) will be: RBV interrupt-enable register at `0x50F26000`,
the ASC presence read at `0x50F14000`, and the SCSI NCR5380
reset-register sequence. None of those have been validated yet —
they have only been wired into the machine class.

**Status:** ✅ high-level chain documented. Ghidra symbols applied;
instruction-level **stepping** of the `0x41202` JMP chain is deferred
until the Phase 2.5 fix lets us reach this code with a live CPU
trace to cross-check against.

---

## Phase 5 — SCC Serial Fault Monitor (the stall destination)

**Region:** ROM+`0x429AC`..`0x43002`.

This is the **hardware-fault diagnostic mode** the boot enters when
`POST_DispatchTests` matches a `0xFDxx` descriptor (i.e. a previous
chip-presence test set D2.b high). Per Adrian Black's "Digital
Basement" videos on real-Mac diagnostics, a working IIci would here
expose a `*`-prefixed serial command interpreter on the printer/modem
SCC port — technicians would attach a serial terminal, send `*`
followed by a short command, and read back chip / register state to
localise the fault. Our emulator deterministically lands in this
monitor and spins forever, because no terminal is attached and the
upstream chip-presence test should never have failed in the first
place.

### Flow into the monitor

```mermaid
flowchart TD
    A[ROM+0x429AC<br/>SCC_MonitorBlock_Entry] --> B[ROM+0x42E48<br/>SCC_LoadChipPointers_FromUSP]
    B --> C[ROM+0x42E76<br/>SCC_Init_FromRegisterPairTable]
    C --> D[ROM+0x42F6A<br/>SCC_Poll_ChA_RR0_RxByte]
    D --> E[ROM+0x42AA0<br/>SCC_SerialMonitor_StateMachine]
    E -->|no byte ready| F[ROM+0x42F3E<br/>VIA1_T2_DelayTickAndDecrement]
    F --> D
    E -->|byte ready, D7 bit 19 set| G[*-prefix command dispatch<br/>ROM+0x429C0]
```

### Function rollup

- **`SCC_MonitorBlock_Entry` @ `0x400429AC`** — Entry stub for the
  fault-monitor block. Reached via the `0xFDxx` descriptor path out of
  `POST_DispatchTests`. Sets up the monitor's register conventions
  (D7 state flags, A3 = SCC base) and falls through into the chip-
  pointer load.

- **`SCC_LoadChipPointers_FromUSP` @ `0x40042E48`** — Reloads the SCC
  base address (and any adjunct chip pointers) from a slot in the
  user-stack-pointer-shadow area. Used so the monitor can be re-entered
  with a known chip-pointer baseline regardless of which descriptor
  reached it.

- **`SCC_Init_FromRegisterPairTable` @ `0x40042E76`** — Walks a
  packed `(WRn, value)` table and writes each pair to the SCC's Channel
  A control register, programming WR9 reset / WR4 async-8N1 /
  WR3/WR5 Rx+Tx enable / WR11/WR12/WR13/WR14 BRG / WR1 interrupt mode.
  Sets D7 bit 17 ("SCC initialized") on completion.

- **`SCC_Poll_ChA_RR0_RxByte` @ `0x40042F6A`** — Reads SCC Channel A
  RR0; if RxReady (bit 0) is set, reads RR8 (the Rx data FIFO) into
  a byte slot and sets D7 bit 16 ("got byte, process it"). Otherwise
  returns without setting bit 16, so the caller loops via the T2 timer.

- **`SCC_SerialMonitor_StateMachine` @ `0x40042AA0`** — Outer command
  state machine. Clears D7 bit 16 each iteration, then drives the
  poll → (optional) timer-tick → dispatch cycle. On received byte
  it checks D7 bit 19 (`*` prefix seen): if clear, compare the byte to
  `'*'` and set bit 19; if set, jump into the `*`-prefix command
  dispatch at `ROM+0x429C0`. **This is the current emulator stall PC.**

- **`VIA1_T2_DelayTickAndDecrement` @ `0x40042F3E`** — Polls VIA1
  Timer 2 for the one-shot underflow flag, then decrements an in-
  memory tick counter. Used as a coarse timeout when D7 bit 22 is
  set so the monitor can time out a stuck Rx instead of spinning
  forever in the pure poll.

### D7 state-flag conventions

| Bit | Meaning | Set by | Cleared by |
|-----|---------|--------|------------|
| 16  | "Got byte from SCC, process it"          | byte-processing path     | monitor outer loop each iteration |
| 17  | "SCC initialized"                         | `SCC_Init_FromRegisterPairTable` | force HW reset |
| 19  | "Received `*` command-prefix character"   | command-prefix detect in state machine | command dispatch after exec |
| 22  | "Use VIA1 T2 timeout in monitor wait"     | (upstream — open mystery) | (upstream) |

### Why our emulator stalls here — and why the fix is upstream

Our SCC emulation is behaving **correctly per the Z8530 datasheet**:
Channel A `RR0` reads as `0x56` with `RxReady` (bit 0) = 0 because no
serial peer is feeding bytes in. `SCC_Poll_ChA_RR0_RxByte` therefore
never sets D7 bit 16, the state machine loops forever via the T2
tick path, and the boot appears hung at `PC=0x40842AA4` inside
`SCC_SerialMonitor_StateMachine`.

The fix is **not in Phase 5 code**. Per the project rule
`feedback_no_rom_bypass_hacks`, we must not patch the ROM forward by
feeding fake SCC RX bytes or skipping over the monitor. The stall
is a symptom: the boot only enters Phase 5 because Phase 4's
`POST_NormalBootEntry` chip-init chain failed an `FDxx` test in
`POST_DispatchTests`. Resolving the stall means finding the failing
chip-presence probe in Phase 4 and fixing whichever VIA1 / RBV / SCC /
ASC / SCSI emulation detail it depends on. Phase 5 itself stays
read-only documentation.

**Status:** rollup complete; `*`-prefix command-interpreter dispatch
at `ROM+0x429C0` is annotated in Ghidra but not yet walked here —
deferred until upstream fix lets us run past the monitor.

---

## Phase 6 — Composite landmark test + boot-progress index

This phase is the **regression-locked checkpoint** for the entire boot
path. A single NUnit test walks the real ROM from reset, marks each
documented landmark PC the first time the CPU touches it, and prints
a `✅ / ⏸` progress table at the end. As the emulator fixes its
upstream chip bugs (currently Phase 2.5's VIA1 cross-probe), new
landmarks flip from `⏸` to `✅` and the test's `Assert` minimums get
ratcheted forward.

**Test method:** `RealRom_Boot_CompositeBootProgressLandmarks`
**File:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\tests\MacIIciBootExplorationTests.cs`

### Behaviour

1. Skip with `Assert.Ignore` if the ROM is not available locally.
2. Construct `MacIIciMachine`, load the ROM, `Reset()`, then step up
   to 10 000 000 instructions one at a time.
3. Walk an ordered `(uint pc, string name, string phase)` array of
   landmark PCs. As each is seen for the first time, record `stepIdx`.
4. Stop early once the CPU has been parked at the stall PC
   `0x40842AA4` for 200 000 consecutive instructions.
5. Print the boot-progress table (see below).
6. Assert that at minimum the Phase 1 / Phase 2 / Phase 2.5 landmarks
   were reached. **Currently fails to reach Phase 4 / Phase 5** —
   that's the bug we're hunting in Phase 2.5.

### Landmark table

| PC (mirrored) | Function                                   | Phase            | Currently reached? |
|---------------|--------------------------------------------|------------------|--------------------|
| `0x4080002A`  | ResetTrampoline                            | Phase 1          | ✅ |
| `0x4080008C`  | ResetEntry                                 | Phase 1          | ✅ |
| `0x40802E00`  | POST_Main                                  | Phase 1          | ✅ |
| `0x40802F18`  | POST_DispatchTests                         | Phase 2          | ✅ |
| `0x40803064`  | POST_Test01_VIA1_DecodeAliasProbe          | Phase 2.5        | ✅ |
| `0x40803124`  | POST_Test01_InnerProbe_WalkVIADecode       | Phase 2.5        | ✅ |
| `0x4080321A`  | POST_Test01_Classifier_VIARegisterRMW      | Phase 2.5        | ✅ |
| `0x408008E0`  | POST_RouteResult                           | Phase 3 (D2!=0)  | ⏸ (only on D2!=0 path) |
| `0x40841118`  | POST_NormalBootEntry                       | Phase 4          | ⏸ (blocked by Phase 2.5 fail) |
| `0x408429AC`  | SCC_MonitorBlock_Entry                     | Phase 5 (fault)  | ✅ |
| `0x40842E48`  | SCC_LoadChipPointers_FromUSP               | Phase 5          | ✅ |
| `0x40842E76`  | SCC_Init_FromRegisterPairTable             | Phase 5          | ✅ |
| `0x40842F6A`  | SCC_Poll_ChA_RR0_RxByte                    | Phase 5          | ✅ |
| `0x40842AA0`  | SCC_SerialMonitor_StateMachine             | Phase 5          | ✅ |
| `0x40842AA4`  | SCC_SerialMonitor_StateMachine+4           | Phase 5 (stall)  | ✅ (CURRENT STALL) |

### Re-baselining

When `POST_NormalBootEntry` (`0x40841118`) starts being reached, that
means the Phase 2.5 VIA1 bug (see [Phase 2 §2.5](#phase-25--the-failing-test-decoded-2026-05-19-pm))
is fixed and the dispatcher now hands off to Phase 4 with `D2 == 0`.
At that point: bump the `Assert.That(visited[...], Is.True)` minimums
in the test to include the Phase 3 / Phase 4 landmarks, and update the
"Currently reached?" column above.

### Cross-references

- [Phase 2 §2.5 — VIA1 / paired-chip cross-probe](#phase-25--the-failing-test-decoded-2026-05-19-pm) — the upstream bug that blocks Phase 4.
- `feedback_no_rom_bypass_hacks` (user memory) — do not patch the SCC stall.

**Status:** ✅ done.

---

## Landmark master table

The composite NUnit test
`RealRom_Boot_CompositeBootProgressLandmarks` (Phase 6) walks
boot for up to 10 M instructions and records the step index at which
each landmark PC is first reached. Any landmark that fails to flip from
⏸ to ✅ pinpoints the phase where the regression sits.

| #  | Phase | Name | PC (runtime mirror) | ROM offset | Comment |
|----|-------|------|---------------------|------------|---------|
| 1  | 1 | `Reset_Trampoline`      | `0x4080002A` | `0x0002A` | First instruction after CPU reset |
| 2  | 1 | `Reset_Entry`           | `0x4080008C` | `0x0008C` | SR=0x2700 etc — start of real reset code |
| 3  | 1 | `POST_Main_Entry`       | `0x40802E00` | `0x02E00` | POST_Main stub |
| 4  | 1 | `POST_Main_VBR_Set`     | `0x40802E1C` | `0x02E1C` | VBR installed |
| 5  | 1 | `POST_Main_Dispatch`    | `0x40802E26` | `0x02E26` | JMP into POST_DispatchTests |
| 6  | 3 | `POST_RouteResult_Entry`| `0x408008E0` | `0x008E0` | (Phase 3 will detail) |
| 7  | 3 | `POST_NormalBoot_Entry` | `0x40841118` | `0x41118` | D2=0 normal-boot landing |
| 8  | 5 | `SCC_MonitorBlock_Entry`| `0x408429AC` | `0x429AC` | Fault-monitor descriptor handler |
| 9  | 5 | `SCC_Init_Entry`        | `0x40842E76` | `0x42E76` | SCC init from table |
| 10 | 5 | `SCC_Monitor_StateMachine`| `0x40842AA0` | `0x42AA0` | The current stall PC |

More entries added per phase.

---

## Memory map cheat sheet

### Real IIci hardware reference (user-provided 2026-05-19)

```
0x00000000  ┌─────────────────────────────────────┐
            │  RAM (MMU may alias FB at phys 0)   │
0x3FFFFFFF  └─────────────────────────────────────┘
0x40800000  ┌─────────────────────────────────────┐
            │  ROM (512K/1MB, 32-bit clean)       │
0x40FFFFFF  └─────────────────────────────────────┘
0x50000000  ┌─────────────────────────────────────┐
            │  I/O: VIA1, SCC, SCSI, ASC, SWIM…   │
0x50026000  │  RBV registers (IIci)               │
0x51000000  │  RBV VRAM (onboard video)           │
0x5FFFFFFC  │  Model ID register                  │
0x5FFFFFFF  └─────────────────────────────────────┘
0x60000000  ┌─────────────────────────────────────┐
            │  NuBus super-slot space             │
0xF0FFFFFF  └─────────────────────────────────────┘
0xF1000000  ┌─────────────────────────────────────┐
            │  NuBus standard-slot space          │
0xFFFFFFFF  └─────────────────────────────────────┘
```

**Note on the `0x50F00000` chip addresses below:** the IIci ROM's
chip-pointer tables (decoded in [Phase 2.5](#phase-25--the-failing-test-decoded-2026-05-19-pm))
use absolute addresses of the form `0x50FXXXXX`. The `0xF` in
position 5 is a chip-select decode within the I/O region — `0x50F00000`
is VIA1's canonical decoded address in the IIci's NetBSD-style memory
map (see `E:\Dev\Emulators\os\netbsd\sys\arch\mac68k\include\obio.h`,
`obio_base = 0x50F00000`). The Apple-published diagram above uses the
nominal `0x50000000` I/O base; the ROM's `0x50F00000` is the chip-
decoded form. Both refer to the same hardware.

### 🚨 Critical finding from macemu reference (2026-05-19 PM)

Per `E:\Dev\Emulators\68k\macemu\docs\mac-memory-map-reference.md` §3.2,
the `0x50F00000` addresses are **legacy I/O-space mirror aliases** from
the Mac II / IIx / IIcx / SE/30 family. **On real IIci hardware there
is NO mirroring** — each I/O offset is unique. From the macemu doc:

> | Models | I/O mirroring |
> |--------|----------------|
> | Mac II, IIx, IIcx, SE/30   | Entire I/O space mirrors every `0x20000` |
> | Mac IIsi, IIfx              | Mirrors every `0x40000` |
> | **Mac IIci**, Color Classic, LC series | **No mirroring** — each offset is unique |

And §6 ("Legacy 0x50Fxxxxx aliases"):

> Older Mac II ROM code often uses **mirrored** addresses in the
> `0x50Fxxxxx` range … **On a real IIci (no mirroring), init code
> may still contain these addresses from shared ROM sources**;
> Basilisk neutralizes the side effects rather than decoding the bus.

This reshapes our understanding of Phase 2.5:

1. **The IIci's REAL I/O addresses are at `0x50000000` base**, not
   `0x50F00000`:
   - VIA1: **`0x50000000`** (not `0x50F00000`)
   - SCC: **`0x50004000`** (not `0x50F04000`)
   - SCSI: `0x50010000`
   - ASC: `0x50014000`
   - SWIM: `0x50016000`
   - VDAC: `0x50024000`
   - **RBV: `0x50026000`** (not `0x50F24000` / `0x50F26000`)
   - Model ID: `0x5FFFFFFC`

2. **The ROM's chip-pointer tables at `0x400033E8` / `0x4000348C` /
   `0x40003530` containing `0x50F00000` are stale / legacy.** The
   IIci-specific code path may patch these, OR the bus is supposed to
   alias `0x50F00000` → `0x50000000` (with `0xF` as a chip-decode flag
   the IIci ignores), OR — most likely — POST_Test01 is the
   "detect mirroring" test that classifies Mac II vs IIci.

3. **POST_Test01_VIA1_DecodeAliasProbe (at `0x40003064`) is most
   likely the model-identification test** — it walks the `0x20000`
   stride and checks whether VIA1 reads from aliased addresses match
   the base reads:
   - Mac II family: reads at `0x50000000`, `0x50020000`, `0x50040000`,
     …, `0x50F00000` all return the SAME VIA1 (mirroring → MATCH).
   - Mac IIci: reads at `0x50020000` etc. return DIFFERENT values
     (no mirroring → MISMATCH → "this is an IIci").

4. **Our emulator's likely bug:** we map VIA1 at `0x50F00000` (because
   the ROM expects it there per chip-pointer tables), but we don't
   correctly handle the `0x20000` stride alias test. The test probably
   reads `0x50F00000`, gets VIA1's value, reads `0x50F20000` expecting
   it to be DIFFERENT (per IIci spec), and our emulator either:
   - Returns the same VIA1 value (we accidentally mirror), or
   - Returns garbage that matches the descriptor's expected "fault" mask.

5. **Critical addresses Basilisk II actively patches** (§13):
   - `0x50F1A101` — 5× NOP if pattern matches
   - `0x5FFFFFFC` — Model ID register reads NOP'd
   - VIA init blocks — NOP'd
   - SCC init — RTS'd
   - SCSI init — RTS'd at ~0x9a0
   - ASC init — JMP (A6) over

6. **Address-space contract per macemu §3.1:**
   ```
   0x00000000 – 0x3FFFFFFF   RAM
   0x40000000 – 0x4FFFFFFF   ROM (32-bit-clean ROMs at 0x40800000)
   0x50000000 – 0x5FFFFFFF   On-board I/O
   0x60000000 – 0xEFFFFFFF   NuBus super-slot
   0xF1000000 – 0xFFFFFFFF   NuBus standard-slot
   ```

7. **Apple custom ICs on IIci** (§4.1):
   - MDU (343S1018): Memory Decode Unit
   - **RBV (343S1019): RAM-Based Video; partial VIA2 replacement**
   - ASC: Apple Sound Chip
   - SCC (Z8530): Serial
   - VIA1 (6522): NMI, sound/overlay lines
   - SWIM: floppy (not IWM)
   - 53C80: SCSI
   - "Bit-bang" MCU: ADB via VIA lines
   - **There is NO discrete VIA2 on IIci.** RBV absorbs VIA2's role.

This is why Phase 2.5's "paired VIA at `0x50F02000`" probe is suspect —
on real IIci that address is unused; the IIci uses RBV (`0x50026000`)
for what would have been VIA2 on Mac II.

**Next-session priorities (updated):**
- Audit MacIIciMachine's I/O bus layout. Confirm whether we map
  `0x50000000`-based chips (correct) or `0x50F00000`-based (legacy).
- Implement the `0x20000` mirror-alias behaviour correctly: reads at
  `0x50000000 + N*0x20000` must NOT mirror VIA1 for the IIci ROM to
  identify the machine.
- Implement RBV at **`0x50026000`** (not `0x50F24000`).
- Check that `0x5FFFFFFC` returns the IIci model ID (high word
  `0xA55A` + IIci product kind).

### Resolved I/O addresses used by POST

| Region | Address | Used by |
|---|---|---|
| RAM start              | `0x00000000`       | Boot overlay points here until first ROM read |
| Low-mem stack          | `0x00002600`       | `POST_Main` sets SP here |
| VBR self-ref slot      | (search range starts `0x40002E84`, fallback `0x00000008`) | `POST_Main` |
| ROM physical           | `0x40000000..0x4007FFFF` | ROM contents |
| ROM mirrored window    | `0x40000000..0x4FFFFFFF` | 16 MB mirror of the 512 KB ROM |
| VIA1 base              | `0x50F00000`       | Loaded into A2 |
| VIA1 alt mirror        | `0x50F40000`       | Same VIA1 chip, secondary decode window |
| SCC base               | `0x50F04000`       | Loaded into A3 |
| SCSI / NCR5380         | `0x50010000..0x5001FFFF` | Stride-0x10 decode |
| SCSI DRQ pseudo-DMA    | `0x50006000`, `0x50012000` | Two separate decode windows |
| RBV                    | `0x50024000..0x50027FFF` | Video + pseudo-VIA + interrupt aggregator |
| ASC                    | `0x50014000..0x50015FFF` | Sound chip |
| IWM (floppy)           | `0x50016000..0x50017FFF` | Floppy controller |

---

## Cross-references

- [`BIOS_POST_Walkthrough_PLAN.md`](BIOS_POST_Walkthrough_PLAN.md) — plan for this effort.
- [`../TODO.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Apple/RetroCore.Machines.MacIIci/TODO.md) — current MacIIci port status.
- `Emulated.Machines/Apple/MacII/MachineMacIIci.cs` — legacy machine class with extra notes.
- MAME source: `E:\Dev\Emulators\mame\src\mame\apple\maciici.cpp` — MAME's IIci.
- NetBSD source: `E:\Dev\Emulators\os\netbsd\sys\arch\mac68k\` — cold-boot driver init expectations.
- Adrian's Digital Basement (YouTube) — videos demonstrating real-Mac diagnostic mode reached via serial terminal when hardware faults are detected at boot. The `*`-prefix command interpreter we end up in is the same one Adrian uses.
- `feedback_no_rom_bypass_hacks` (user memory) — do not "fix" the stall by feeding fake SCC RX bytes. Find the failing chip-presence test.
- `feedback_ghidra_annotate_renames` (user memory) — every `FUN_*`/`DAT_*` touched in this walkthrough must be renamed + commented in Ghidra.

---
