# Motorola 68000 Family — MC68020 & MC68030 Technical Reference
### New Instructions · Addressing Modes · Pin Signals · Emulator Validation Test Plan

> **Scope:** Differences introduced by the MC68020 (relative to MC68000/68010) and the MC68030 (relative to MC68020).
> All MC68000 instructions, registers, and addressing modes are assumed baseline and are not re-listed here.
> Sources: Motorola MC68020 User's Manual (1992), MC68030 Enhanced 32-Bit Microprocessor User's Manual (1992), NXP/Freescale datasheet archives.

---

## Table of Contents

1. [MC68020 Overview](#1-mc68020-overview)
2. [MC68020 — New Addressing Modes](#2-mc68020--new-addressing-modes)
3. [MC68020 — New and Extended Instructions](#3-mc68020--new-and-extended-instructions)
4. [MC68020 — New and Changed Registers](#4-mc68020--new-and-changed-registers)
5. [MC68020 — Pin Signals](#5-mc68020--pin-signals)
6. [MC68030 Overview](#6-mc68030-overview)
7. [MC68030 — Addressing Modes](#7-mc68030--addressing-modes)
8. [MC68030 — New and Changed Instructions](#8-mc68030--new-and-changed-instructions)
9. [MC68030 — New and Changed Registers](#9-mc68030--new-and-changed-registers)
10. [MC68030 — New Pin Signals](#10-mc68030--new-pin-signals)
11. [Emulator Validation Test Plan](#11-emulator-validation-test-plan)

---

## 1. MC68020 Overview

| Property | MC68000 | MC68020 |
|---|---|---|
| Release | 1979 | 1984 |
| ALU width | 16-bit | 32-bit |
| External data bus | 16-bit | 32-bit |
| External address bus | 24-bit (no A0) | 32-bit (A0–A31) |
| Max addressable memory | 16 MB | 4 GB |
| On-chip instruction cache | None | 256 bytes (64 × 4-byte entries, direct-mapped) |
| On-chip data cache | None | None |
| On-chip MMU | None | None |
| Pipeline | 2-stage | 3-stage |
| Addressing modes | 14 | 18 |
| Bus protocol | Asynchronous only | Asynchronous only |
| Package | 64-pin DIP | 114-pin PGA / CQFP |
| Transistors | ~68,000 | ~200,000 |
| Clock speeds | 8–12.5 MHz | 12–33 MHz |

The 68020 is fully backward compatible — all MC68000 and MC68010 object code runs unmodified.

---

## 2. MC68020 — New Addressing Modes

The 68000 supports 14 addressing modes. The 68020 expands this to 18, organized into three additions:

### 2.1 Scaled Index

All modes that previously accepted an index register `Xn` (8-bit displacement, address or data register) now accept:

```
Xn.W * {1|2|4|8}     ; sign-extended word index, scaled
Xn.L * {1|2|4|8}     ; full longword index, scaled
```

The scale factor multiplies the index register value before it is added to the base. This eliminates the need for explicit `ASL` instructions when indexing into arrays of words, longwords, or quadwords.

**Examples:**

```asm
MOVE.L  (A0, D1.L*4), D0    ; array[D1] where each element is 4 bytes
MOVE.W  (A2, D3.W*2), D4    ; word array index
LEA     (A5, D0.L*8), A1    ; 8-byte struct array pointer
```

### 2.2 Larger Base Displacements (Brief, Word, Long)

All indexed indirect modes now allow the base displacement to be:

| Size | Range | Encoding |
|---|---|---|
| Null (suppressed) | 0 | bd = 0 field in extension word |
| Word (16-bit signed) | −32768 to +32767 | extension word |
| Long (32-bit signed) | −2^31 to +2^31−1 | two extension words |

Additionally, the **base register** (address register or PC) can be **suppressed** (omitted from the computation), and the **index register** can be suppressed independently.

This gives the following full indexed mode variants:

```
(bd, An, Xn.size*scale)        ; base + index + displacement
(bd, An)                        ; index suppressed
(bd, Xn.size*scale)             ; base register suppressed (absolute+index)
(bd)                            ; both suppressed (absolute displacement only)
```

### 2.3 Memory Indirect Addressing (entirely new to 68020)

Two forms of memory-indirect, each with a pre-index and post-index variant. The CPU dereferences a pointer from memory, then optionally adds an outer displacement and/or index.

#### Pre-indexed memory indirect

The index is applied **before** the memory fetch. The address used for the fetch is:
`EA_fetch = An + bd + Xn*scale`
The final EA is then: `EA_final = [EA_fetch] + od`

```asm
([bd, An, Xn.size*scale], od)
([bd, PC, Xn.size*scale], od)
```

#### Post-indexed memory indirect

The index is applied **after** the memory fetch. The address used for the fetch is:
`EA_fetch = An + bd`
The final EA is: `EA_final = [EA_fetch] + Xn*scale + od`

```asm
([bd, An], Xn.size*scale, od)
([bd, PC], Xn.size*scale, od)
```

In both forms:
- `bd` (base displacement): null, 16-bit, or 32-bit signed
- `od` (outer displacement): null, 16-bit, or 32-bit signed
- `Xn.size*scale`: data or address register, word or long, scale 1/2/4/8
- Either `An` or `Xn` (not both) may be suppressed in each variant

**Practical use case — C pointer to pointer:**

```c
// C: result = (**(ptr + offset))[index]
// 68020 post-indexed:
MOVE.L  ([ptr, A0], D1.L*4, 8), D0
```

### 2.4 Summary Table — All 18 Addressing Modes (68020)

| # | Mode | Syntax | Notes |
|---|---|---|---|
| 1 | Data Register Direct | `Dn` | Unchanged |
| 2 | Address Register Direct | `An` | Unchanged |
| 3 | Address Register Indirect | `(An)` | Unchanged |
| 4 | Address Register Indirect + Postincrement | `(An)+` | Unchanged |
| 5 | Address Register Indirect + Predecrement | `-(An)` | Unchanged |
| 6 | Address Register Indirect + Displacement (16-bit) | `(d16, An)` | Unchanged |
| 7 | Address Register Indirect + Index (8-bit disp) | `(d8, An, Xn)` | **Extended: scale factor, word/long Xn** |
| 8 | Address Register Indirect + Index (base disp) | `(bd, An, Xn)` | **New: 16/32-bit bd** |
| 9 | Memory Indirect Pre-indexed | `([bd, An, Xn], od)` | **New** |
| 10 | Memory Indirect Post-indexed | `([bd, An], Xn, od)` | **New** |
| 11 | PC Indirect + Displacement | `(d16, PC)` | Unchanged |
| 12 | PC Indirect + Index (8-bit disp) | `(d8, PC, Xn)` | **Extended: scale factor** |
| 13 | PC Indirect + Index (base disp) | `(bd, PC, Xn)` | **New: 16/32-bit bd** |
| 14 | PC Memory Indirect Pre-indexed | `([bd, PC, Xn], od)` | **New** |
| 15 | PC Memory Indirect Post-indexed | `([bd, PC], Xn, od)` | **New** |
| 16 | Absolute Short | `$xxxx.W` | Unchanged |
| 17 | Absolute Long | `$xxxxxxxx.L` | Unchanged |
| 18 | Immediate | `#<data>` | Unchanged |

---

## 3. MC68020 — New and Extended Instructions

All MC68000 instructions are present. The following are additions or significant extensions.

### 3.1 Bit-Field Instructions (8 new mnemonics)

A **bit field** is a contiguous sequence of 1–32 bits starting at any bit offset in memory or a data register.

Syntax: `<mnemonic> <ea>{offset:width}` where:
- `offset` = bit number of the most significant bit of the field (0–31, or Dn for dynamic)
- `width` = number of bits in the field (1–32, or Dn for dynamic; 0 encodes as 32)

All bit-field instructions set N (MSBit of field = 1) and Z (all field bits = 0) condition codes. V and C are always cleared. X is unaffected.

| Mnemonic | Full Name | Operation | Result |
|---|---|---|---|
| `BFTST <ea>{o:w}` | Bit Field Test | Test field, set CC | Field unchanged |
| `BFCHG <ea>{o:w}` | Bit Field Change | Complement (invert) all field bits | Field inverted |
| `BFCLR <ea>{o:w}` | Bit Field Clear | Set all field bits to 0 | Field = 0 |
| `BFSET <ea>{o:w}` | Bit Field Set | Set all field bits to 1 | Field = all 1s |
| `BFEXTU <ea>{o:w}, Dn` | Bit Field Extract Unsigned | Copy field to Dn, zero-extend to 32 bits | Dn = ZX(field) |
| `BFEXTS <ea>{o:w}, Dn` | Bit Field Extract Signed | Copy field to Dn, sign-extend to 32 bits | Dn = SX(field) |
| `BFFFO <ea>{o:w}, Dn` | Bit Field Find First One | Find offset of first set bit; store in Dn | Dn = offset of first 1 |
| `BFINS Dn, <ea>{o:w}` | Bit Field Insert | Insert low `w` bits of Dn into field | Field = Dn[w-1:0] |

**BFFFO detail:** Scans from the MSB of the field toward the LSB. If no bit is set, Dn receives the value `offset + width`. If the first bit is set, Dn receives `offset`.

**Allowed addressing modes for bit-field instructions:**

| Mode | BFTST/BFCHG/BFCLR/BFSET | BFEXTS/BFEXTU/BFFFO | BFINS |
|---|---|---|---|
| `Dn` | Yes | Yes | Yes |
| `(An)` | Yes | Yes | Yes |
| `(An)+` | No | No | No |
| `-(An)` | No | No | No |
| `(d16,An)` | Yes | Yes | Yes |
| `(d8,An,Xn)` | Yes | Yes | Yes |
| `(bd,An,Xn)` | Yes | Yes | Yes |
| Memory indirect | Yes | Yes | Yes |
| `$xxx.W` / `$xxx.L` | Yes | Yes | Yes |
| `(d16,PC)` | No | Yes | No |
| `(d8,PC,Xn)` | No | Yes | No |
| PC indirect | No | Yes | No |

### 3.2 Extended Multiply Instructions

The 68000 only supports 16×16→32 multiply. The 68020 adds full 32-bit forms:

| Mnemonic | Form | Operation | Result |
|---|---|---|---|
| `MULS.W <ea>, Dn` | 16×16→32 | Existing (unchanged) | Dn = Dn.W × src.W (signed) |
| `MULS.L <ea>, Dl` | 32×32→32 | **New** | Dl = low 32 bits of Dl × src (signed) |
| `MULS.L <ea>, Dh:Dl` | 32×32→64 | **New** | {Dh,Dl} = full 64-bit product (signed) |
| `MULU.W <ea>, Dn` | 16×16→32 | Existing (unchanged) | Dn = Dn.W × src.W (unsigned) |
| `MULU.L <ea>, Dl` | 32×32→32 | **New** | Dl = low 32 bits of Dl × src (unsigned) |
| `MULU.L <ea>, Dh:Dl` | 32×32→64 | **New** | {Dh,Dl} = full 64-bit product (unsigned) |

**Condition codes for long multiply:** N set if result is negative, Z if result is zero, V set if 32×32→32 result overflows 32 bits (i.e., the high 32 bits are non-zero/non-sign-extended), C always cleared.

### 3.3 Extended Divide Instructions

The 68000 supports only 32÷16 divide. The 68020 adds long divide:

| Mnemonic | Form | Operation |
|---|---|---|
| `DIVS.W <ea>, Dn` | 32÷16→16q:16r | Existing (unchanged) |
| `DIVS.L <ea>, Dq` | 32÷32→32q | **New** — 32-bit quotient only, remainder discarded |
| `DIVS.L <ea>, Dr:Dq` | 64÷32→32q:32r | **New** — 64-bit dividend in {Dr,Dq}, 32-bit quotient in Dq, remainder in Dr |
| `DIVSL.L <ea>, Dr:Dq` | 32÷32→32q:32r | **New** — 32-bit dividend (not 64-bit), remainder preserved |
| `DIVU.W <ea>, Dn` | 32÷16→16q:16r | Existing (unchanged) |
| `DIVU.L <ea>, Dq` | 32÷32→32q | **New** — unsigned |
| `DIVU.L <ea>, Dr:Dq` | 64÷32→32q:32r | **New** — unsigned 64-bit dividend |
| `DIVUL.L <ea>, Dr:Dq` | 32÷32→32q:32r | **New** — unsigned 32-bit dividend, remainder preserved |

**Condition codes:** N = quotient negative, Z = quotient zero, V = overflow (quotient exceeds 32 bits), C = 0.
**Division by zero:** Generates a divide-by-zero exception (vector 5) for all forms.

### 3.4 Compare and Swap — Atomic Primitives

Intended for lock-free multiprocessor algorithms. Uses the `RMC` pin to make the read-modify-write cycle indivisible on the bus.

#### CAS — Compare and Swap (single location)

```asm
CAS.B  Dc, Du, <ea>
CAS.W  Dc, Du, <ea>
CAS.L  Dc, Du, <ea>
```

**Operation:**
1. Read operand at `<ea>` 
2. Compare with `Dc`
3. If equal: write `Du` to `<ea>`, Z=1
4. If not equal: load `<ea>` into `Dc`, Z=0

**Condition codes:** Z = 1 if equal, N/V/C set by the comparison.

#### CAS2 — Compare and Swap Two (dual location)

```asm
CAS2.W  Dc1:Dc2, Du1:Du2, (Rn1):(Rn2)
CAS2.L  Dc1:Dc2, Du1:Du2, (Rn1):(Rn2)
```

Performs two simultaneous CAS operations on two independent memory locations. Both must succeed or both fail. Intended for safe doubly-linked list manipulation without locks.

### 3.5 CHK2 — Extended Range Check

```asm
CHK2.B  <ea>, Rn
CHK2.W  <ea>, Rn
CHK2.L  <ea>, Rn
```

Reads a lower bound and an upper bound from consecutive memory locations at `<ea>`. Traps (CHK exception, vector 6) if `Rn < lower` or `Rn > upper`. Sets Z=1 if `Rn == lower` or `Rn == upper`. Handles both signed and unsigned comparison depending on whether Rn is a data or address register.

The 68000's `CHK.W <ea>, Dn` only checks `0 ≤ Dn ≤ <ea>`. CHK2 is more general.

### 3.6 BCD Pack/Unpack

#### PACK

```asm
PACK Dx, Dy, #<adjustment>
PACK -(Ax), -(Ay), #<adjustment>
```

Adds the adjustment immediate to the source, then combines the two low nibbles of the two-byte source into a single packed BCD byte in the destination. Used to convert ASCII/EBCDIC digits to packed BCD.

Flags: none modified.

#### UNPK

```asm
UNPK Dx, Dy, #<adjustment>
UNPK -(Ax), -(Ay), #<adjustment>
```

Reverse of PACK. Splits the two nibbles of a packed BCD byte into two separate bytes, then adds the adjustment. Used to convert packed BCD to ASCII/EBCDIC.

Flags: none modified.

### 3.7 EXTB — Byte-to-Longword Sign Extension

```asm
EXTB.L Dn
```

Sign-extends the low byte of `Dn` directly to 32 bits (bit 7 propagated to bits 8–31). The 68000 required two instructions (`EXT.W Dn` then `EXT.L Dn`) to achieve this.

Condition codes: N, Z set; V = 0, C = 0, X unaffected.

### 3.8 TRAPcc — Conditional Trap

```asm
TRAPcc
TRAPcc.W  #<imm16>
TRAPcc.L  #<imm32>
```

Generates a TRAP exception (vector 7) if the condition `cc` is true. The optional immediate is encoded in the instruction stream and accessible to the trap handler, but is not used by the CPU itself. Condition codes are not affected.

All standard 68000 condition codes `cc` are supported (T, F, HI, LS, CC, CS, NE, EQ, VC, VS, PL, MI, GE, LT, GT, LE).

### 3.9 CALLM / RTM — Module Call and Return (68020 ONLY — removed in 68030)

```asm
CALLM  #<arg_count>, <ea>
RTM    Rn
```

`CALLM` pushes a module descriptor frame on the stack including all registers and calls the module entry point at `<ea>`. `RTM` restores state on return.

**These instructions were removed from the 68030 and must not be used in portable code.**

### 3.10 Enhanced Existing Instructions

| Instruction | 68000 limit | 68020 extension |
|---|---|---|
| `Bcc label` | 8-bit or 16-bit displacement | **32-bit displacement (`.L` form)** |
| `BRA label` | 8-bit or 16-bit | **32-bit displacement (`.L` form)** |
| `BSR label` | 8-bit or 16-bit | **32-bit displacement (`.L` form)** |
| `MOVEC Rc, Rn` | VBR, SFC, DFC (68010) | Adds: `CACR`, `CAAR`, `MSP`, `ISP` |
| `RTD #d16` | Present in 68010 | Retained; pops return address then adjusts SP by ±d16 |
| `MOVES <ea>, Rn` | 68010 only with basic modes | All 68020 addressing modes now apply |

---

## 4. MC68020 — New and Changed Registers

### 4.1 Additional Control Registers (accessible via MOVEC)

| Register | Mnemonic | Width | Purpose |
|---|---|---|---|
| Cache Control Register | `CACR` | 32-bit | Controls on-chip instruction cache: enable (E bit), freeze (F), clear (C), clear entry (CE), cache address (CAAR companion). |
| Cache Address Register | `CAAR` | 32-bit | Used with `CACR` CE bit to clear a specific cache entry by address |
| Master Stack Pointer | `MSP` | 32-bit | Supervisor stack used during normal supervisor execution (distinct from ISP) |
| Interrupt Stack Pointer | `ISP` | 32-bit | Supervisor stack used during interrupt exception processing |

### 4.2 Status Register Changes

The 68020 SR is 16 bits, same as 68000, but the **S** bit meaning is refined: the 68020 adds a **Master/Interrupt (M) bit** (bit 12) in the supervisor byte:

```
Bit 15: T1 (trace mode bit 1)
Bit 14: T0 (trace mode bit 0, new — 68000 had only one trace bit)
Bit 13: S  (supervisor state)
Bit 12: M  (master/interrupt state — new in 68020)
Bit 11: 0
Bits 10–8: I2 I1 I0 (interrupt mask)
Bits 7–5: 0
Bit 4: X (extend)
Bit 3: N (negative)
Bit 2: Z (zero)
Bit 1: V (overflow)
Bit 0: C (carry)
```

**T1:T0 trace modes:**
- `00` — No tracing
- `01` — Trace on change of flow (branches, jumps, calls, returns)
- `10` — Trace on any instruction (as in 68000's T=1)
- `11` — Undefined (reserved)

**M bit:** When M=1 and S=1, the ISP is the active stack pointer. When M=0 and S=1, the MSP is active. This allows distinction between interrupt handlers and general supervisor code.

---

## 5. MC68020 — Pin Signals

### 5.1 New Pins (absent on 68000/68010)

| Signal | Dir | Description |
|---|---|---|
| **A0** | Out | Least significant address bit. The 68000 had no A0 pin; byte selection used `UDS`/`LDS`. |
| **A24–A31** | Out | Upper 8 address bits completing the 32-bit address bus. |
| **D16–D31** | Bidir | Upper 16 data bits completing the 32-bit data bus. |
| **SIZ0, SIZ1** | Out | Transfer size. Encoding: 01=byte, 10=word, 11=3-byte, 00=longword. Valid while `AS` is asserted. Together with `A0`/`A1` and `DSACK0`/`DSACK1`, enables dynamic bus sizing. |
| **DSACK0** | In | Data/Size Acknowledge bit 0. When asserted without `DSACK1`: signals 32-bit port. |
| **DSACK1** | In | Data/Size Acknowledge bit 1. When asserted without `DSACK0`: signals 16-bit port. Both asserted: signals 8-bit port. Either/both: terminates the bus cycle. Replaces `DTACK`. |
| **OCS** | Out | Operand Cycle Start. Asserted with `ECS` only on the first bus cycle of a multi-cycle operand access. Used to distinguish instruction fetches from data accesses. Absent on 68EC020. |
| **ECS** | Out | External Cycle Start. Asserted one half-clock before `AS` at the start of every external bus cycle. Allows early decode. May be cancelled if an internal cache hit aborts the cycle. Absent on 68EC020. |
| **RMC** | Out | Read-Modify-Write Cycle. Held asserted for the entire duration of a `CAS`/`CAS2` or `TAS` operation, preventing other bus masters from accessing memory between the read and write phases. |
| **DBEN** | Out | Data Bus Enable. Drives external data bus transceivers. Asserted when data is valid on the bus during a cycle. |
| **CDIS** | In | Cache Disable. When asserted, the on-chip instruction cache is disabled. Provided for in-circuit emulator use. |
| **AVEC** | In | Autovector. When asserted during an interrupt acknowledge cycle, the CPU internally generates the interrupt vector number (interrupt level + 24), bypassing the external vector number on the data bus. Replaces the 68000's `VPA`. |
| **IPEND** | Out | Interrupt Pending. Asserted to indicate that an unmasked interrupt is awaiting acknowledgement. Useful for external interrupt logic and debuggers. |

### 5.2 Removed Pins (present on 68000, absent on 68020)

| Signal | Reason |
|---|---|
| `UDS`, `LDS` | Replaced by `A0` + `SIZ0`/`SIZ1` scheme |
| `DTACK` | Replaced by `DSACK0`/`DSACK1` (adds port-width information) |
| `VPA` | Replaced by `AVEC` |
| `VMA`, `E` | 6800-family synchronous bus compatibility removed entirely |

### 5.3 Retained Signals

`AS`, `DS`, `R/W`, `BERR`, `HALT`, `RESET`, `IPL0–IPL2`, `FC0–FC2`, `BR`, `BG`, `BGACK`, `CLK`, `VCC`, `GND`

### 5.4 DSACK Port Width Encoding

| DSACK1 | DSACK0 | Port width signalled |
|---|---|---|
| 1 (negated) | 1 (negated) | No acknowledge (wait state) |
| 0 (asserted) | 1 (negated) | 16-bit port |
| 1 (negated) | 0 (asserted) | 32-bit port |
| 0 (asserted) | 0 (asserted) | 8-bit port |

### 5.5 SIZ1:SIZ0 Transfer Size Encoding

| SIZ1 | SIZ0 | Transfer size requested |
|---|---|---|
| 0 | 0 | Longword (4 bytes) |
| 0 | 1 | Byte (1 byte) |
| 1 | 0 | Word (2 bytes) |
| 1 | 1 | 3-byte transfer |

---

## 6. MC68030 Overview

| Property | MC68020 | MC68030 |
|---|---|---|
| Release | 1984 | 1987 |
| On-chip instruction cache | 256 bytes (64×4-byte) | 256 bytes (16×16-byte lines) |
| On-chip data cache | None | 256 bytes (16×16-byte lines) |
| On-chip MMU | None (external 68851) | Yes (68851-compatible) |
| MMU: ATC entries | N/A | 22 fully associative |
| Cache line size | 4 bytes | 16 bytes (4 longwords) |
| Cache burst fill | No | Yes (4 LW in one burst) |
| Bus protocols | Async only | Async + synchronous (`STERM`) |
| Performance vs 68020 | Baseline | ~+5% at same clock |
| Power vs 68020 | Baseline | ~−25% |
| Transistors | ~200,000 | ~273,000 |
| Package | 114-pin PGA | 128-pin PGA / 132-pin QFP |
| Max clock | 33 MHz | 50 MHz (PGA only; QFP limited to 33 MHz) |

The 68030 is nearly a drop-in replacement for the 68020. Software compatibility is very high; hardware compatibility is also high for the asynchronous bus.

---

## 7. MC68030 — Addressing Modes

**No new addressing modes.** The 68030 inherits all 18 addressing modes of the 68020 without change or addition.

---

## 8. MC68030 — New and Changed Instructions

### 8.1 Instructions Removed from 68030 (were in 68020)

| Instruction | Status |
|---|---|
| `CALLM` | **Removed.** Not present in 68030, 68040, or later. |
| `RTM` | **Removed.** Not present in 68030, 68040, or later. |

### 8.2 MMU Control Instructions (new in 68030)

These instructions control the on-chip paged MMU. They are privileged (supervisor mode only).

#### PFLUSH — Flush ATC Entries

```asm
PFLUSH  FC, Mask              ; flush by function code
PFLUSH  FC, Mask, <ea>        ; flush entry for specific address
PFLUSHA                       ; flush all ATC entries
PFLUSHS FC, Mask              ; flush supervisor entries
PFLUSHS FC, Mask, <ea>
```

Invalidates one or more entries in the 22-entry Address Translation Cache (ATC). Must be called after modifying page table entries to ensure the TLB is consistent.

#### PLOAD — Load ATC Entry

```asm
PLOAD.W FC, <ea>
PLOAD.L FC, <ea>
```

Forces a page table walk for the given function code + virtual address and loads the result into the ATC. Allows software to pre-populate the TLB before accessing a range of addresses.

#### PMOVE — Move MMU Register

```asm
PMOVE  Preg, <ea>     ; write MMU register to memory
PMOVE  <ea>, Preg     ; load memory into MMU register
PMOVEFD <ea>, Preg    ; load with flush disabled (for partial updates)
```

Accesses the following MMU programming model registers:

| Register | Mnemonic | Width | Purpose |
|---|---|---|---|
| Translation Control | `TC` | 32-bit | Enables/configures paged translation; defines page size (bits SRP, CRP, enable) |
| CPU Root Pointer | `CRP` | 64-bit | Base of user-mode page table hierarchy |
| Supervisor Root Pointer | `SRP` | 64-bit | Base of supervisor-mode page table hierarchy |
| Transparent Translation 0 | `TT0` | 32-bit | Defines a range of untranslated addresses (pass-through) |
| Transparent Translation 1 | `TT1` | 32-bit | Second transparent range |
| MMU Status Register | `MMUSR` | 16-bit | Result of `PTEST`; contains fault/address info |

#### PTEST — Test Address Translatability

```asm
PTEST.W FC, <ea>, Level
PTEST.L FC, <ea>, Level
PTEST.W FC, <ea>, Level, An
PTEST.L FC, <ea>, Level, An
```

Walks the page table hierarchy up to `Level` levels deep for the given function code and virtual address. Loads the result into `MMUSR`. Optionally stores the physical address of the last descriptor accessed into `An`. Used by OS memory management code to inspect or fault-in page mappings.

### 8.3 Cache Control Register Differences (68030 vs 68020)

The `CACR` (accessed via `MOVEC`) has additional bits in the 68030 for the data cache:

| Bit | 68020 CACR | 68030 CACR |
|---|---|---|
| 31–16 | Reserved | Data cache control: `DBE`, `CD`, `FD`, `ED`, `WA` bits |
| 15–8 | Reserved | Reserved |
| 3 | `CE` — Clear entry | `CE` — Clear entry (instruction cache) |
| 2 | `F` — Freeze | `F` — Freeze instruction cache |
| 1 | `C` — Clear cache | `C` — Clear instruction cache |
| 0 | `E` — Enable cache | `E` — Enable instruction cache |

New 68030 CACR bits (upper word):

| Bit | Mnemonic | Meaning |
|---|---|---|
| 25 | `DBE` | Data Cache Burst Enable |
| 24 | `CD` | Clear Data Cache |
| 23 | `FD` | Freeze Data Cache |
| 22 | `ED` | Enable Data Cache |
| 21 | `WA` | Write Allocate (allocate cache line on write miss) |

---

## 9. MC68030 — New and Changed Registers

### 9.1 New MMU Registers (listed in Section 8.2)

`TC`, `CRP`, `SRP`, `TT0`, `TT1`, `MMUSR` — all accessed via `PMOVE`.

### 9.2 Status Register

The 68030 uses the identical 16-bit SR layout as the 68020. No changes.

---

## 10. MC68030 — New Pin Signals

All 68020 signals are retained. The following are added:

### 10.1 Synchronous Bus Termination (new)

| Signal | Dir | Description |
|---|---|---|
| **STERM** | In | Synchronous Termination. Asserted by external memory to terminate a synchronous bus cycle in a minimum of 2 clocks (vs 3 minimum for asynchronous). Always implies a 32-bit transfer. Enables zero-wait-state operation with fast static RAM. Not present on 68020. |

Unlike `DSACK0/DSACK1`, `STERM` does not encode the port width — it always indicates a 32-bit transfer.

### 10.2 Cache Control Signals (new)

| Signal | Dir | Description |
|---|---|---|
| **CIIN** | In | Cache Inhibit In. When asserted by external logic, prevents the data in the current bus cycle from being cached in either the instruction or data cache. Typically driven from `CIOUT` via the MMU output or from address decode for I/O regions. |
| **CIOUT** | Out | Cache Inhibit Out. Driven by the on-chip MMU when the current physical address is marked with the Cache Inhibit (CI) bit in the page descriptor. External logic should connect this to `CIIN` to complete the inhibit path. |
| **CBREQ** | Out | Cache Burst Request. Asserted by the CPU when it wishes to burst-fill a 16-byte cache line (4 consecutive longwords). The external memory must respond per-longword with `CBACK`. |
| **CBACK** | In | Cache Burst Acknowledge. Asserted by external memory to indicate it can provide the next longword in the burst on the following clock edge. Negating `CBACK` terminates the burst early. |

### 10.3 Emulator Support Signals (new)

| Signal | Dir | Description |
|---|---|---|
| **STATUS** | Out | Pipeline status output. Encodes the current state of the prefetch pipeline. Used by in-circuit emulators (ICEs) to track instruction boundaries without relying on PC sampling. |
| **REFILL** | Out | Asserted at the start of each new instruction fetch from memory (i.e., when the pipeline requires a new instruction word). Useful for emulators to detect instruction boundaries. |

The 68020 provided only `CDIS` for ICE support. The 68030 retains `CDIS` and adds `STATUS` + `REFILL`.

---

## 11. Emulator Validation Test Plan

This section defines a comprehensive test plan for validating MC68020 instruction, addressing mode, register, and condition code behavior in a software emulator (such as RetroCore's 68020 implementation).

Tests are organized by category. Each entry specifies: the feature being tested, a specific test case (with input state and expected output/flags), and any variant dimensions that must be swept.

### 11.1 Testing Strategy

For each test:
1. Set up initial register and memory state precisely
2. Execute exactly one instruction (or a minimal sequence)
3. Assert register values, memory contents, and all condition code bits (X, N, Z, V, C)
4. Run all variant dimensions noted

Condition code tests must always verify **all five flags** (X, N, Z, V, C), not just the one that is "interesting" — many bugs are silent flag corruptions.

---

### 11.2 Addressing Mode Tests

#### 11.2.1 Scaled Index — Basic Scale Factors

**Purpose:** Verify all four scale values (×1, ×2, ×4, ×8) produce correct effective addresses.

| Test | Setup | Instruction | Expected EA | Expected result |
|---|---|---|---|---|
| Scale ×1 | A0=$1000, D0=3 | `MOVE.L (A0, D0.L*1), D1` | $1003 | D1 = mem[$1003] |
| Scale ×2 | A0=$1000, D0=3 | `MOVE.L (A0, D0.L*2), D1` | $1006 | D1 = mem[$1006] |
| Scale ×4 | A0=$1000, D0=3 | `MOVE.L (A0, D0.L*4), D1` | $100C | D1 = mem[$100C] |
| Scale ×8 | A0=$1000, D0=3 | `MOVE.L (A0, D0.L*8), D1` | $1018 | D1 = mem[$1018] |

**Variants:** Repeat with `.W` index (sign-extended), all 8 data registers as index, all 8 address registers as index, all 4 scale values.

#### 11.2.2 Scaled Index — Negative Index Value

**Purpose:** Verify that index register is sign-extended before scaling.

```
A0=$2000, D0=$FFFFFFFE (-2 as signed 32-bit longword)
MOVE.L (A0, D0.L*4), D1
→ EA = $2000 + (-2 × 4) = $2000 - $8 = $1FF8
```

**Variants:** Negative values in .W index register (sign-extended to 32-bit before scaling).

#### 11.2.3 Base Displacement — 16-bit

```
A0=$1000
MOVE.L ($0100, A0, D0.L*1), D1  ; 16-bit bd
→ EA = $1000 + $0100 + D0 = $1100 + D0
```

#### 11.2.4 Base Displacement — 32-bit

```
A0=$00001000
MOVE.L ($00010000, A0, D0.L*1), D1  ; 32-bit bd
→ EA = $1000 + $00010000 + D0 = $00011000 + D0
```

#### 11.2.5 Base Register Suppressed

```
D0=3
MOVE.L ($00001000, ZA, D0.L*4), D1  ; no base register
→ EA = 0 + $1000 + (3 × 4) = $100C
```

#### 11.2.6 Index Suppressed

```
A0=$1000
MOVE.L ($0200, A0), D1              ; index suppressed
→ EA = $1000 + $0200 = $1200
```

#### 11.2.7 Memory Indirect Pre-indexed

```
Memory at $1010: contains $00002000  (longword)
A0=$1000, D0=2

MOVE.L ([8, A0, D0.L*4], 0), D1
→ fetch_addr = A0 + 8 + D0*4 = $1000 + $8 + $8 = $1010
→ ptr = mem[$1010] = $00002000
→ EA = ptr + 0 = $00002000
→ D1 = mem[$00002000]
```

#### 11.2.8 Memory Indirect Post-indexed

```
Memory at $1008: contains $00002000
A0=$1000, D0=2

MOVE.L ([8, A0], D0.L*4, 0), D1
→ fetch_addr = A0 + 8 = $1008
→ ptr = mem[$1008] = $00002000
→ EA = ptr + D0*4 + 0 = $2000 + $8 = $2008
→ D1 = mem[$2008]
```

#### 11.2.9 Outer Displacement — Non-zero

```
Memory at $2000: contains $00003000
MOVE.L ([0, A0, D0.L*1], $100), D1  ; od = $100
→ EA = mem[A0 + D0] + $100
```

**Variants for all indirect modes:** bd=null/word/long, od=null/word/long, index suppressed/present, base register suppressed/present. This gives 2×3×3×2×2 = 72 structural variants per indirect mode.

#### 11.2.10 PC-relative Memory Indirect

```
; Instruction at address $00004000:
MOVE.L ([0, PC, D0.L*4], 0), D1
; PC at decode time = $00004000
; fetch_addr = $4000 + 0 + D0*4
```

All PC-relative indirect variants must be tested. PC value at decode time is the address of the extension words, not the opcode word.

#### 11.2.11 Addressing Mode × Instruction Combinations

Each of the following instructions must be tested with all applicable addressing modes:

- `MOVE.B/.W/.L`
- `MOVEA.W/.L`
- `MOVEQ`
- `LEA`
- `PEA`
- `ADD`, `SUB`, `AND`, `OR`, `EOR`, `CMP`
- `CLR`, `NEG`, `NOT`, `TST`
- `BFxxx` instructions
- `CAS`, `CAS2`

---

### 11.3 Bit-Field Instruction Tests

#### 11.3.1 BFTST — Flag Behavior

| Test | Field content | Expected N | Expected Z |
|---|---|---|---|
| All zeros | `0000 0000` | 0 | 1 |
| MSbit set | `1000 0000` | 1 | 0 |
| All ones | `1111 1111` | 1 | 0 |
| Only LSbit | `0000 0001` | 0 | 0 |

**Variants:** All widths 1–32. Dynamic offset via Dn. Fields crossing byte boundaries in memory.

#### 11.3.2 BFCHG / BFCLR / BFSET — Write Correctness

For BFCHG: After inversion, re-read the field with BFEXTU and verify each bit is flipped. Check that bits outside the field are not modified (write bytes before and after the field, read them back after).

```
Memory [$1000]: 0xABCDEF12

BFCHG ($1000){4:8}   ; invert bits [27:20] of the longword
Expected: bit positions 4–11 from MSBit inverted, all others unchanged

Before: 1010 [1011 1100] 1101 1110 1111 0001 0010
After:  1010 [0100 0011] 1101 1110 1111 0001 0010
```

#### 11.3.3 BFEXTS vs BFEXTU — Sign Extension

```
Field = 0b10110 (5 bits, value = 22 unsigned, = -10 signed)

BFEXTU: Dn = 0x00000016  (22)
BFEXTS: Dn = 0xFFFFFFF6  (-10)
```

#### 11.3.4 BFFFO — First One Scan

| Field bits | Width | Expected Dn |
|---|---|---|
| `10000000` | 8 | offset + 0 |
| `00100000` | 8 | offset + 2 |
| `00000001` | 8 | offset + 7 |
| `00000000` | 8 | offset + 8 (no bit found) |
| `00000000` | 32 | offset + 32 |

#### 11.3.5 BFINS — Insert and Round-trip

Insert a known pattern, then extract it and compare. Verify no bits outside the field changed.

#### 11.3.6 Cross-Byte-Boundary Fields

```
Memory [$1000-$1003]: 0x00000000
BFSET ($1000){6:8}    ; field starts at bit 6, spans bytes 0 and 1

Expected [$1000]: 0x03FC0000
                   = 0000 0011  1111 1100  0000 0000  0000 0000
                          ^^    ^^^^^^
                          last 2 bits of byte 0, first 6 bits of byte 1
```

**Variants:** Test fields crossing 2, 3, and 4 byte boundaries. Test fields of width 32 starting at offset 1 (spans 5 bytes).

#### 11.3.7 Dynamic Offset and Width via Data Registers

```
D0 = 6   (offset)
D1 = 8   (width)
BFEXTU ($1000){D0:D1}, D2
```

Verify that Dn offset/width values are taken modulo 32 for width (0→32), and that negative offsets are handled by scanning backward from the start of the memory location.

---

### 11.4 Multiply / Divide Tests

#### 11.4.1 MULS.L — 32×32 → 32 Overflow Detection

```
D0 = $00010000, src = $00010000
MULS.L src, D0
→ Product = $0000000100000000 (64-bit)
→ D0 = $00000000 (lower 32 bits only)
→ V = 1 (overflow — upper 32 bits are non-zero/non-sign)
→ N = 0, Z = 1
```

```
D0 = 2, src = 3
MULS.L src, D0
→ Product = 6
→ D0 = 6
→ V = 0, N = 0, Z = 0
```

#### 11.4.2 MULS.L — 32×32 → 64

```
D0 = $7FFFFFFF (max positive), src = $7FFFFFFF
MULS.L src, D1:D0
→ 64-bit product = $3FFFFFFF00000001
→ D1 = $3FFFFFFF, D0 = $00000001
→ V = 0, N = 0
```

#### 11.4.3 DIVS.L — Quotient Only

```
D0 = 100, src = 7
DIVS.L src, D0
→ quotient = 14 (remainder = 2, discarded)
→ D0 = 14
```

#### 11.4.4 DIVS.L — Quotient + Remainder

```
D0 = 100, src = 7
DIVS.L src, D1:D0    ; D1=remainder, D0=quotient
→ D0 = 14, D1 = 2
```

#### 11.4.5 DIVSL.L — 32-bit Dividend (not 64-bit)

```
D0 = 100, src = 7
DIVSL.L src, D1:D0   ; 32-bit dividend only, both quotient and remainder preserved
→ D0 = 14 (quotient), D1 = 2 (remainder)
```

The difference from `DIVS.L Dr:Dq` is that `DIVSL.L` treats `{Dr,Dq}` as a 32-bit dividend (Dq only), not a 64-bit dividend.

#### 11.4.6 Divide by Zero

```
D0 = anything, src = 0
DIVS.L src, D0
→ Exception vector 5 (divide by zero) must be taken
→ PC, SR, format word saved on stack correctly
→ V flag NOT set (exception prevents result)
```

#### 11.4.7 Signed Divide — Negative Operands

| Dividend | Divisor | Expected quotient | Expected remainder |
|---|---|---|---|
| 7 | 3 | 2 | 1 |
| −7 | 3 | −2 | −1 |
| 7 | −3 | −2 | 1 |
| −7 | −3 | 2 | −1 |

Sign of remainder must match sign of dividend (MC68020 standard).

---

### 11.5 CAS / CAS2 Tests

#### 11.5.1 CAS — Successful Swap

```
Memory[$2000] = $12345678
Dc = D0 = $12345678   (compare value)
Du = D1 = $AABBCCDD   (update value)

CAS.L D0, D1, ($2000)

Expected:
  Memory[$2000] = $AABBCCDD  (updated)
  D0 = $12345678             (unchanged)
  Z = 1, N = 0
```

#### 11.5.2 CAS — Failed Swap

```
Memory[$2000] = $99999999
Dc = D0 = $12345678   (compare value — does NOT match)
Du = D1 = $AABBCCDD

CAS.L D0, D1, ($2000)

Expected:
  Memory[$2000] = $99999999  (unchanged)
  D0 = $99999999             (loaded with current value)
  Z = 0
```

#### 11.5.3 CAS — All Size Variants

Repeat CAS tests for `.B`, `.W`, `.L`. Verify only the specified-size portion of the memory operand participates.

#### 11.5.4 CAS2 — Dual Location Success

```
Memory[$3000] = $AAAA, Memory[$4000] = $BBBB
Dc1:Dc2 = D0:D2 = {$AAAA, $BBBB}
Du1:Du2 = D1:D3 = {$1111, $2222}
(Rn1):(Rn2) = A0:A1 = {$3000, $4000}

CAS2.W D0:D2, D1:D3, (A0):(A1)

Expected:
  Memory[$3000] = $1111, Memory[$4000] = $2222
  Z = 1
```

#### 11.5.5 CAS2 — Partial Mismatch (both must match for success)

```
Memory[$3000] = $AAAA, Memory[$4000] = $CCCC   (CCCC ≠ BBBB)
Same Dc1:Dc2 as above

Expected:
  Both memory locations unchanged
  D0 = $AAAA (loaded), D2 = $CCCC (loaded)
  Z = 0
```

---

### 11.6 CHK2 Tests

#### 11.6.1 Value In Range

```
Memory[$1000]: lower=$0010 (word), upper=$0080 (word at $1002)
D0 = $0040

CHK2.W ($1000), D0
→ No exception, Z = 0 (value not equal to a bound)
```

#### 11.6.2 Value Equal to Lower Bound

```
D0 = $0010  (equals lower bound)
CHK2.W ($1000), D0
→ No exception, Z = 1
```

#### 11.6.3 Value Equal to Upper Bound

```
D0 = $0080
CHK2.W ($1000), D0
→ No exception, Z = 1
```

#### 11.6.4 Value Below Lower Bound

```
D0 = $0005  (below lower bound $0010)
CHK2.W ($1000), D0
→ CHK exception (vector 6) taken
```

#### 11.6.5 Value Above Upper Bound

```
D0 = $0090  (above upper bound $0080)
CHK2.W ($1000), D0
→ CHK exception (vector 6) taken
```

#### 11.6.6 Size Variants

Repeat with `.B` (byte bounds) and `.L` (longword bounds). Verify sign handling for negative bounds (bounds treated as signed when Rn is a data register, unsigned when Rn is an address register per Motorola specification).

---

### 11.7 PACK / UNPK Tests

#### 11.7.1 PACK — Register Form

```
D0 = $0037  (ASCII '7' in low byte = $37, ASCII '3' in next byte = $33 — packed BCD source)
PACK D0, D1, #$0000  (no adjustment)
→ D1 low byte = $37 (packed BCD from the two nibbles)
```

Standard use: convert two ASCII digits to one packed BCD byte.

```
D0 = $0033_0037   (upper bytes contain '3', lower byte contains '7')
PACK D0, D1, #$F9F9  ; adjustment $F9F9 to strip ASCII offset (0x30 = '0')
Expected D1 low byte = $37 (BCD digits 3 and 7)
```

#### 11.7.2 UNPK — Register Form

```
D0 = $37    (packed BCD)
UNPK D0, D1, #$3030
→ D1 = $3337  ('3' in high byte, '7' in low byte — ASCII digits)
```

#### 11.7.3 PACK / UNPK — Memory Form (predecrement)

Verify that the source memory is read correctly with `-(Ax)` mode and the result written with `-(Ay)` mode.

Flags: Neither PACK nor UNPK modifies any condition code flags. Verify all flags unchanged after both instructions.

---

### 11.8 Extended Branches (32-bit Displacement)

#### 11.8.1 BRA.L — Long Branch

```
Instruction at $00001000: BRA.L $00020000
→ PC must become $00020000
```

#### 11.8.2 BSR.L — Long Subroutine Call

```
A7 (SP) = $00005000
Instruction at $00001000: BSR.L $00020000
→ mem[$00004FFC] = $00001006  (return address = instruction addr + 6)
→ A7 = $00004FFC
→ PC = $00020000
```

#### 11.8.3 Bcc.L — All 16 Conditions

For each condition code (T, F, HI, LS, CC/HI, CS/LO, NE, EQ, VC, VS, PL, MI, GE, LT, GT, LE):
- Set up flags so condition is TRUE → branch taken, verify PC = target
- Set up flags so condition is FALSE → branch not taken, verify PC = fall-through

Use a 32-bit displacement that would not be reachable with 8- or 16-bit forms.

---

### 11.9 EXTB.L Test

```
D0 = $0000_00FF (byte value -1 signed)
EXTB.L D0
→ D0 = $FFFFFFFF  (sign-extended to longword)
→ N = 1, Z = 0

D0 = $0000_007F (byte value 127)
EXTB.L D0
→ D0 = $0000007F
→ N = 0, Z = 0

D0 = $0000_0000
EXTB.L D0
→ D0 = $00000000
→ N = 0, Z = 1
```

---

### 11.10 TRAPcc Tests

#### 11.10.1 Condition True — Exception Taken

```
; Set Z = 1
MOVE.W #0, D0   ; Z = 1
TRAPcc (cc = EQ)
→ TRAP exception (vector 7) must be taken
→ PC, SR, format saved correctly on stack
```

#### 11.10.2 Condition False — No Exception

```
; Z = 0
TRAPcc (cc = EQ)
→ No exception, execution continues at next instruction
→ Condition codes unchanged
```

#### 11.10.3 With Immediate Word/Longword

```
TRAPNE.W  #$1234
TRAPNE.L  #$12345678
→ Exception handler can read the immediate from the instruction stream
→ Verify PC saved on stack points past the immediate
```

---

### 11.11 Register Tests

#### 11.11.1 CACR — Cache Enable/Disable

```
MOVEC D0, CACR  ; write 0 (disable cache)
MOVEC CACR, D1  ; read back
→ D1 bits must reflect what was written (subject to writable-bit mask)
```

Verify that:
- Enabling the cache (bit 0 = 1) results in bit 0 = 1 on readback
- Clearing the cache (bit 1 = 1) auto-clears bit 1 after the clear is done
- Non-writable bits read back as 0

#### 11.11.2 MOVEC — All 68020 Control Registers

For each control register accessible via MOVEC (`VBR`, `SFC`, `DFC`, `CACR`, `CAAR`, `USP`, `MSP`, `ISP`):
- Write a known pattern (e.g., all-ones, then all-zeros, then walking-ones)
- Read back and compare
- Verify write/read is only possible in supervisor mode (privilege check)

#### 11.11.3 Status Register M Bit and T1:T0 Bits

```
; Test T1:T0 encoding
MOVE.W #$A700, SR   ; T1=1, T0=0 = trace on flow change
→ Must not fault
→ SR bits 15:14 = 10

MOVE.W #$8700, SR   ; T1=0, T0=0 = no trace
```

Verify that T0 (bit 14) is writable independently of T1 (bit 15), and that M bit (bit 12) controls which stack pointer is active.

#### 11.11.4 ISP vs MSP Selection via M Bit

```
; Switch to ISP mode (M=0 in supervisor)
MOVE.W #$2000, SR   ; S=1, M=0, I=0
→ A7 now refers to ISP
→ Write to A7 (or stack via MOVE/PUSH): changes ISP, not MSP

; Switch to MSP mode
MOVE.W #$3000, SR   ; S=1, M=1, I=0
→ A7 now refers to MSP
```

---

### 11.12 Condition Code Correctness — Systematic Tests

Every instruction must be tested for correct setting of **all five condition codes** (X, N, Z, V, C). Focus areas:

#### 11.12.1 Instructions That Must Not Change X

X (extend) is only modified by: `ADD`, `ADDX`, `SUB`, `SUBX`, `NEG`, `NEGX`, `MOVE` to CCR/SR, `LSL`, `LSR`, `ASL`, `ASR`, `ROL`, `ROR`, `ROXL`, `ROXR`, `ABCD`, `SBCD`, `NBCD`.

Verify that: `BFTST`, `BFEXTS`, `BFEXTU`, `BFFFO`, `BFINS`, `CAS`, `CHK2`, `TRAPcc`, `PACK`, `UNPK` all leave X **unchanged**.

#### 11.12.2 Overflow Detection

For signed arithmetic, V must be set when the result cannot be represented in the destination size:

```
D0 = $7FFFFFFF
ADD.L #1, D0
→ D0 = $80000000
→ V = 1 (overflow into sign bit)
→ N = 1, Z = 0, C = 0
```

```
D0 = $80000000
SUB.L #1, D0
→ D0 = $7FFFFFFF
→ V = 1 (underflow)
→ N = 0, Z = 0, C = 0
```

#### 11.12.3 Carry vs Overflow Independence

```
D0 = $FFFFFFFF
ADD.L #1, D0   (unsigned: wraps; signed: -1 + 1 = 0, no overflow)
→ D0 = $00000000
→ C = 1 (carry out)
→ V = 0 (no signed overflow)
→ Z = 1, N = 0
```

---

### 11.13 Unaligned Memory Access Tests

The 68020 removes the alignment restriction present in the 68000. Unaligned accesses are legal but slower.

#### 11.13.1 Unaligned Word Read

```
Memory[$1001]: $0102 (at odd address)
MOVE.W ($1001), D0
→ D0 low word = $0102  (no bus error)
→ Requires two byte accesses internally
```

#### 11.13.2 Unaligned Longword Read

```
Memory[$1001-$1004]: $01020304
MOVE.L ($1001), D0
→ D0 = $01020304  (no bus error)
→ Requires multiple bus cycles
```

#### 11.13.3 Unaligned Write

```
D0 = $AABBCCDD
MOVE.L D0, ($1003)
→ Memory[$1003-$1006] = $AABBCCDD
→ No bus error
```

---

### 11.14 Dynamic Bus Sizing Behavior Tests

These tests verify the CPU's internal re-sequencing of bus cycles when the port width (from DSACK0/DSACK1) is narrower than the requested transfer.

#### 11.14.1 32-bit Request to 16-bit Port

When the CPU requests a longword (SIZ=00) and the port responds as 16-bit (DSACK1=0, DSACK0=1):
- CPU must automatically issue a second word bus cycle
- Verify the address increments by 2 on the second cycle
- Verify the data is correctly assembled

#### 11.14.2 32-bit Request to 8-bit Port

Three additional byte cycles must follow. Addresses increment by 1 each cycle. Data assembled in correct big-endian order.

#### 11.14.3 Byte Request

SIZ=01. Single cycle regardless of port width (byte access is always one cycle for 8-, 16-, and 32-bit ports). Verify the correct byte lane is used based on A0:A1.

---

### 11.15 Exception Handling Tests

#### 11.15.1 Format Word and Stack Frame

For each exception type, verify the exception stack frame written to the active supervisor stack:

```
Format/Vector word: bits 15:12 = frame format, bits 11:0 = vector offset × 4
SR: saved supervisor status register
PC: saved program counter
(additional words depending on format)
```

Test frame formats generated by: TRAP, bus error, address error, privilege violation, divide by zero, CHK/CHK2, TRAPcc.

#### 11.15.2 Privilege Violation

```
; In user mode:
MOVE.W D0, SR    ; privileged instruction
→ Privilege violation exception (vector 8)
→ SR, PC saved on supervisor stack
```

Instructions that are supervisor-only: `MOVE to SR`, `RESET`, `STOP`, `RTE`, `MOVEC`, `MOVES`.

#### 11.15.3 Vector Base Register

```
; Set VBR to point to alternate vector table
LEA new_table, A0
MOVEC A0, VBR
→ All subsequent exceptions use new_table as the vector table base
→ Verify by triggering a TRAP #0 — handler at new_table + (32 × 4) must be called
```

---

### 11.16 Test Matrix Summary

The following dimensions must be cross-multiplied for comprehensive coverage:

| Dimension | Values |
|---|---|
| Operand sizes | `.B`, `.W`, `.L` (where applicable) |
| Source operand sign | Positive, negative, zero, max-positive, min-negative |
| Destination operand sign | Positive, negative, zero |
| All addressing modes | Modes 1–18 (where instruction supports) |
| Bit-field widths | 1, 2, 7, 8, 15, 16, 23, 24, 31, 32 |
| Bit-field offsets | 0, 1, 7, 8, 15, 16, 23, 24, 31 |
| Scale factors | ×1, ×2, ×4, ×8 |
| Index register type | All 8 Dn (sign-extended word), all 8 Dn (long) |
| Base displacements | 0, positive word, negative word, positive long, negative long |
| Outer displacements | 0, positive word, negative word, positive long, negative long |
| All condition codes | T, F, HI, LS, CC, CS, NE, EQ, VC, VS, PL, MI, GE, LT, GT, LE |
| Processor mode | User mode, Supervisor mode |
| M bit state | M=0 (ISP active), M=1 (MSP active) |
| Cache state | Enabled, Disabled (CDIS or CACR) |

---

### 11.17 Recommended Test Sequence for RetroCore

Implement tests in this order to maximize early coverage with minimal dependency on unverified features:

1. **Basic register and flag tests** — EXTB.L, extended MULS/DIVS, TRAPcc
2. **Simple new addressing modes** — scaled index with all scale factors, using MOVE.L
3. **LEA with all new modes** — LEA is read-only (no write side effects), ideal for EA computation testing
4. **Bit-field instructions on registers only** — Dn destination before memory variants
5. **Bit-field instructions on memory** — start byte-aligned, then cross-boundary
6. **Memory indirect modes** — pre-indexed, then post-indexed; null bd/od first
7. **BFFFO edge cases** — empty field, all-ones, single-bit fields
8. **CAS on aligned addresses** — success and failure paths
9. **CAS on unaligned addresses** — if implemented
10. **CAS2** — both locations match, one mismatch, both mismatch
11. **Unaligned memory access** — word and longword on odd addresses
12. **Exception stack frames** — all supported exception classes
13. **VBR relocation** — exceptions with non-zero VBR
14. **CACR / CAAR** — write/read-back, cache flush
15. **ISP / MSP switching** — via M bit in SR
16. **32-bit branch displacements** — BRA.L, BSR.L, all Bcc.L conditions

---

*Document prepared for RetroCore MC68020 emulator implementation validation.*
*Based on: Motorola MC68020 User's Manual (1992 edition, NXP/Freescale), MC68030 Enhanced 32-Bit Microprocessor User's Manual (1992 edition), and Motorola 68000 Family Programmer's Reference Manual.*
