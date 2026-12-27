# The ND-5000 Microcode CPU — Comprehensive Documentation

**Date:** 2026-07-19
**Status:** All solo phases (P0–P3, P5, P6 core) demonstrated green — 56/56 tests.
**Package:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\`
**Everything in this document was produced in one build campaign on 2026-07-19** (21
loop iterations), executing the REAL, unmodified `MICRO-5800-B30.DATA` control-store
image at microword level.

Evidence grades used throughout (the project's honesty convention):
**[V]** verified against a primary source (raw image bits, manual text, or observed
execution matching an independent decode) · **[D]** derived/inferred, believed correct,
awaiting independent confirmation · **[OPEN]** known unknown.

---

## 1. What this is

A microcode-level emulator of the ND-5000 (SAMSON, ND-5800 model) CPU. Unlike the
existing macro-level `CpuND500` in `Emulated.HW`, this engine does not implement
instructions in C#. It executes the preserved 16384 × 128-bit control-store microcode
one microword per tick, and everything the ND-5000 does — the SINTRAN mailbox servicer,
process launch, macro-instruction execution, and the trap system — happens because the
*real microcode* does it. The C# supplies only the hardware substrate: register files,
ALU, sequencer, memory, the Access Module port toward the ACCP, and the reconstructed
IMAP dispatch table.

Demonstrated end-to-end on the real B30 image:

| Capability | Proof |
|---|---|
| Mailbox servicing (the Nd500MicrocodeServicer's job) | IDLE→ACTIVATE→3RMICV answer→GIVEINT→doorbell→IDLE, full cycle |
| Process launch | 23B 3START → CPU_AVAIL gate → NEWCNTXT context load → EXECUTE |
| Macro execution | `:=` loads, `+` adds, 2-operand `ADD2` RMW, `GO`/`IF=` branches, NOOP streams |
| Trap system (the original question's crux) | RaiseTrap → fixed vector 0o100 → TRAP_SAM/FIND/GEN → trap-shaped mailbox stop; THM escalation AND the 44/46/51 bypass both verified |
| ACCP protocol | microcode's own ACCP_READ/ACCP_WRITE handshakes; complete OCB multibyte (SOMB…model byte 0x38…EOMB) |

---

## 2. Package layout

```
RetroCore.CPU.Microcode.ND5000UC\
├── RetroCore.CPU.Microcode.ND5000UC.sln
├── README.md
├── docs\
│   ├── TICK-MODEL.md                  ← the flattened pipeline contract (living spec)
│   ├── DISPATCH-MAP.md                ← IMAP research report (agent-produced, evidence chains)
│   ├── dispatch-map-b30.json          ← 1035-opcode reconstructed IMAP table
│   └── ND5000-MICROCODE-CPU-COMPREHENSIVE-2026-07-19.md   ← this document
├── src\                               ← the CPU package (namespace RetroCore.CPU.Microcode.ND5000UC)
│   ├── CpuND5000UC.cs                   ← the engine: Tick(), phases, OCA, OR-logic, traps, dispatch
│   ├── CpuState.cs                    ← µPC + 4-deep sequencer stack (mutable struct, public fields)
│   ├── Registers.cs                   ← WRF/SRF/IAC/DAC/SPEC/IDU/MMS registers + status + OCA state
│   ├── ControlStore.cs                ← 16384 × 128-bit (Hi/Lo ulong arrays), .DATA/.CODE loader, write event
│   ├── Microword.cs                   ← readonly struct: every field pre-decoded
│   ├── MicrowordCache.cs              ← Microword[16384], eagerly re-decoded on CS writes (LOCSD-ready)
│   ├── MicroField.cs / Bits128.cs     ← field descriptors + 128-bit extract/insert (63/64-straddle safe)
│   ├── Sequencer.cs                   ← JMP/JMPREL/RETURN/NEXT + HOLD/POP/LOAD/PUSH stack
│   ├── Alu.cs                         ← 16 ops, carry select, width masking, micro-status
│   ├── Conditions.cs                  ← TESTOBJ (COND,*) evaluation
│   ├── OperandRouter.cs               ← A/B/DEST select routing to all register groups
│   ├── AccessModule.cs                ← AIB/AOB/AFLAG seam toward the ACCP
│   ├── IMicroMemory.cs                ← byte-addressed big-endian memory seam (+ ArrayMicroMemory)
│   ├── DispatchEntry.cs               ← IMAP record: entry + RIN + data type
│   └── Generated\
│       ├── MicroFields.g.cs           ← 38-field partition + overlays + subfields (from JSON)
│       ├── MicroMnemonics.g.cs        ← value→mnemonic tables for tracing
│       └── DispatchMapB30.g.cs        ← the IMAP lookup (opcode → DispatchEntry)
├── stub\                              ← dev-only ACCP stand-in (never packaged)
│   └── StubAccpController.cs          ← logs AIB traffic, auto-consumes, scripted AOB replies
├── tests\                             ← NUnit, 56 tests (see section 10)
│   └── MC\                            ← MICRO-5800-A30/B30 .DATA + .LABE (vendored, no LFS)
└── tools\
    ├── microcode-5000-def.json        ← THE single source of truth (same JSON ND110Compile's
    │                                     ND5000Tokens.cs is generated from)
    └── ND5000FieldGen\                ← generator: JSON → MicroFields/MicroMnemonics;
                                          'dispatch' mode: dispatch-map JSON → DispatchMapB30
```

Build standards: net9.0, NRT, `TreatWarningsAsErrors`, `GenerateDocumentationFile`,
full `///` XML docs on the public surface, RetroCore C# rules (no LINQ, no foreach,
named delegates, public-field hot-path structs), SPDX MIT headers on every file.
Regeneration commands (from the package folder):

```
dotnet run --project tools\ND5000FieldGen -- tools\microcode-5000-def.json src\Generated
dotnet run --project tools\ND5000FieldGen -- dispatch docs\dispatch-map-b30.json src\Generated
```

---

## 3. The execution model — the flattened tick

The real ND-5000 runs a 4-level pipeline (I/M/A/F) with branch prediction. The emulator
flattens it: **one complete microword per `Tick()`**, in this phase order, with the
program-visible pipeline effects carried as explicit one-word latches. (The full
contract with all calibration proofs lives in `docs\TICK-MODEL.md`.)

1. **Trap divert** — a pending trap forces µPC := octal 100 (the fixed vector).
2. **Memory phase** — READ consumes the EA latched by the *previous* word's ADACT
   (or, on an OCA-controlled word, the decoded operand's EA in the same cycle);
   WRITE is deferred until the ALU result exists.
3. **GET decode** — ISAMP/LOADLA/CLEAR handled; instruction/operand fetches flagged.
4. **Condition evaluation** — from the flags AS LEFT BY THE PREVIOUS WORD's ALU
   ([V], see 4.2); feeds COND_ALU, CSAVE, the sequencer, and conditional fetches.
5. **Compute body** — operand read (with OR-port substitution), ALU with width
   masking, destination write (with OR-port routing), STATUS/K ops, Q ops, LC/IXC.
6. **Deferred WRITE** — the word's F-bus result, unless the OR destination already
   routed it (the C,MEMOT conditionality).
7. **ADACT phase** — micro-controlled (AD_ARTI=1): EA := AA-base + AB-operand
   (scaled); EA_SAVE latches EA0/EAn. OCA-controlled EA was resolved in phase 2.
8. **G,OPS advance** — the current operand becomes the ORD,OP1 target; OCA reset.
9. **STOP check.**
10. **Sequencer** — path select (COND_SEQ/INVSEQ), chosen-path stack op, next µPC;
    EXUC sneak execution; branch routing + IMAP dispatch on instruction fetches.

### What is deliberately NOT modeled

Cycle counts (JMP=1 vs others=2), branch-misprediction stalls, SLOW1/2/3 timing, the
stack-instability window, the instruction/target-branch caches (always recomputed), the
MMS translation (identity map), the AAP (counted no-ops via `Regs.AapOpsIgnored`), and
the trace/cache-diagnostic SPEC registers (no-op sinks). All are either programmer
constraints the real microcode respects, or performance-only.

---

## 4. Calibrated hardware semantics — the discovery catalog

These are the facts the manuals do not state (or state ambiguously) that were pinned
during the campaign, each by running or raw-decoding the real image.

### 4.1 The EXUC sneak word is the GUESSED JUMP TARGET [V, dataflow]

The sequencer prefetches the word at the current word's ABS_ADDR ("guesses that a jump
is in progress", ND-05.022.1 §7.2). `NEXT/RETURN/JMPREL` annul that prefetch — unless
EXUC executes it. **Proof:** CPU_READ's `NEXT + EXUC + ADDR=CPUMODEL` (017130/017134)
executes the CS constant word 7, whose own DEST field deposits the model constant into
SC4, read back at 017135. This is how the microcode reads control-store constants.
Additionally [V]: on a *conditional* word, the sneak fires **only on the pipeline break**
(false path chosen) — a taken TRUE-field JMP is 1-cycle with no sneak (§7.3.1 rule 2).
Getting this wrong double-decrements LC and hangs SHIFT_ROT@017070.

### 4.2 Condition timing: one-word delay [V, raw bits]

The condition tested by word N is produced by word N−1's ALU. **Proof:** the ACCP_READ
spin — 016372 computes `AND AFLAG,SC13`; 016373's own ALU is the dummy `XOR BM00,X1`
yet its `COND,MZRO` branches on the AND result (raw SEQ bits: F-path = NEXT). The
ubiquitous `XOR BM00,X1` words throughout the image are condition-delay fillers.
Corollary: a subroutine's final ALU op is the condition producer for the word after
RETURN (CPU_AVAIL? pattern). Register-state conditions (LCZ/K/Q0) read live values at
evaluation time.

### 4.3 ADACT: the one-word EA latch [V, previously calibrated]

A memory op on word N uses the EA computed by word N−1's ADACT. EA = AA-base +
AB-operand, in BYTES; MARG is sign-extended 8-bit; on AA/AB=MARG words the SCAL/ORCON
bits ARE the MARG constant (field overlay).

### 4.4 AD_ARTI selects the EA source [D-strong, behaviorally verified]

Bit 40: **1 = MICRO-controlled** (AA/AB fields — every mailbox/servicer ADACT word),
**0 = OCA-controlled** (the decoded operand specifier's EA — macro operand fetches,
same-cycle read/write per §4.2 of the guide). Register/constant operands perform no
memory access at all.

### 4.5 The OR-logic ports are the fixed REG37 selects [V, raw bits]

With OR_ENABLE set: A-operand select 63 (`A,ALU,REG37`), B select 31 (`ORB,IN`), and
destination select 31 (`D,ALU,REG37`) resolve through the OR-logic. ORCON sub-fields:
`.A` (bits 3-2): 0=IN (register from the opcode) 1=OP (from the operand) — `.D` (bits
1-0): 0=IN 1=OP 2=OP1 (the operand before the last G,OPS) — `.N` (bit 5): latch the
destination OR-control for the NEXT word — `.E` (bit 4): double-float extension select.
`TYP` value 7 = "type from the OR-logic" (the instruction's IMAP OPTYP).
**LOADT@000206 is the canonical proof**: a complete one-word LOAD —
`OR_EN=1 ORCON=0x04 AOP=63 DEST=31 TYP=7 ADARTI=0 ADACT MEM=READ GET=G,OOPS`.
ORCON bits on words WITHOUT OR_ENABLE are inert data (017135's `ORCON=0x0F`).

### 4.6 Macro dispatch is an IMAP PROM lookup [V, manuals + ch12 anchors]

The mother-card IMAP PROM holds per-opcode entry point + ICHAR/OPTYP/RIN. It is
many-to-one (one `TYP,DR` entry serves all integer variants of a mnemonic; ~500 entries
cover ~2500 opcode variants), NOT arithmetic, NOT in the CS image, and **no dump is
preserved** — the table is reconstructed (docs\DISPATCH-MAP.md): 130 chapter-12
ground-truth anchors (all reproduce exactly), 578 LABE↔manual name matches, 312
naming-derived, plus campaign additions (the `+` family, ADD2, GO, IFEQL) with evidence
`ndix-layout-derived` [D]. Two-byte opcodes are stream byte `0xFF` + second byte.
Entry-stub shapes [V]: group 1 = 1 word; groups 2/3 = 2 words at stride 2 (word 0 =
TYP + operand access, word 1 = jump to implementation or ILLEG).

### 4.7 The mailbox geography is baked into the image [V, raw constant words]

The X500DF global header base is the **START_MESS constant word** (CS 000026,
LARG octal 20000 = byte 0x2000), reached via the EXUC constant-trick in LOCK_QUE —
not any srf cell. SAMSON_CPU (CS 000025, LARG=0 unpatched) provides the per-CPU ×256
offset; the real CS-load patches it. Header layout (bytes): X5SEM word@0 (the queue
lock; test-and-set writes marker 0xFF00), X5HEN HW@6, X5FYL HW@8, X5MXF HW@10.
Ring: base in srf 0o2002 (FIFOB), **capacity cached in srf 0o2001** [V empirical — zero
there wraps X5FYL to 0 on every insert], slots 4 bytes, slot[FYL] := message byte
address. Interrupt word = `(srf[0o2006] & 037400) >> 3 | 0o100001` (= the observed
0x8001 with an empty SYSPAR). Per-CPU 600-lock = srf[0o2017] + 0x4C & ~1 (ADR_600L).

### 4.8 Trap semantics [V, executed]

Fixed vector: µPC := octal 100 → TRAP_SAM@012545. The trap number rides the IDU status
low byte. TRAP_SAM: SC5 := ALU_STS (masked) | MIC_STS; SC4 := IDU_STS; SC6 := SC4 &
0o377; GET CLEAR resets the operand pipeline; record written to SRF area 0o40 via RF2D
descending writes. TRAP_FIND triages against the context block (base 0o4000 +
(X5CPU+1)×256). **Verified outcomes:** an IGNORABLE trap with no enabled handler
(OTE/DIT zero) escalates to **THM (octal 45, "trap handler missing")** — TRAPN records
THM, not the original number; the bypass trio **44/46/51** records its own number
(page-fault 46 verified). The stop: message STOPR (byte 18) := 2 TRAPCODE, TRAPN (byte
28), N5STA := 3/4, GIVEINT doorbell. Trap-relevant conditions: COND,GOOPS (was the
interrupted word an instruction fetch — modeled from the per-tick fetch flag [D]);
COND,CALL/ENTM/ENTT/JUMPG/ENTER/PDONE currently false [D — no CALL machinery yet];
COND,DATOP/CONOP = OCA operand kind.

### 4.9 Assorted pinned facts

- CPU_AVAIL polarity: srf 0o2016 == 0 means AVAILABLE [V] (CPU_AVAIL? returns
  `XOR(srf[2016], 0)`, caller branches on MZRO).
- The DATATYPE field masks the ALU F-bus result and Z/sign flags (TYP,HW=16,
  TYP,BY=8) [V — SHIFT_ROT's `ALU,A TYP,BY A,Q` byte extract].
- Branches: unconditional GO = fetch word with TBC,NPCREL → P := NPC + direct
  displacement (NPC = the branch instruction's START [V by execution]); conditional
  IF* = G,OOPS,T/F with ABR,NPCREL taken on the break; displacement bytes are always
  consumed; width per instruction data type, sign-extended [D].
- The lossless listing suppresses `,NEXT` sequencer tokens; SEQ encodings: type
  0=JMP 1=JMPREL 2=RETURN 3=NEXT; stack 0=HOLD 1=POP 2=LOAD 3=PUSH; TBC 0=NEXT
  1=SUBR 3=NPCREL 4=PREL 7=NOOP; ABR 1=NEXT 2=NPCREL 3=NEXTL [V raw bits].
- DEST 24 = D,NONE is the no-op destination; DEST 0 is D,X1 (omitting DEST clobbers
  X1 — a classic test-authoring trap).
- SARG (bits 15-0) OVERLAYS AA/AB/SCAL/ORCON: a word carries either a 16-bit
  constant or address-arithmetic fields, never both.
- A,DAC,XFER = the DAC address-output latch (last ADACT EA) read back as data [D].
- CS word 7 low byte = the baked CPU model `(type<<4)|model` (0x38 = 5800) [V];
  word 1 low halfword = the microprogram version (0x2E9A for B30) [V].

---

## 5. Subsystem summaries

### 5.1 Control store and decode

`ControlStore`: `Hi[16384]`/`Lo[16384]` ulongs, big-endian `.DATA`/`.CODE` loader
(formats byte-identical), per-word `WriteWord` (the future ACCP LOCSD path) raising
`OnWordWritten`. `MicrowordCache` decodes eagerly on every write — a LOCSD-written word
is immediately executable, as on hardware. The 38-field partition covers all 128 bits
exactly once (generator-enforced) and decode→re-encode is proven bit-lossless over all
32,768 words of A30+B30.

### 5.2 Registers

WRF (24 cells in A/B-encoding order: X1-4, A1-4, SC1-4, E1-4, SC5-7+SC10, SC11-14),
SRF (4096 × 32-bit; RFA1/RFA2 indirection with RF1D/RF2D post-decrement; the comm block
lives at 0o2000-0o2025), IAC (P/L/NPC/SP/Y/S/ILAR), DAC (EA0-3/B/R/DPA/DISP + internal
latches), SPEC (MOD, the Access Module, TRPARM/TRPCLR, no-op diagnostic sinks), IDU
latches (STS/TE/LL/HL/LIMC), MMS latch banks (Dmm[16]/Imm[16], identity translation),
micro + main status flags, K, LC/IXC, Q, saved-condition pair, and the OCA state
(current + previous operand).

### 5.3 The ACCP seam and the stub

`AccessModule`: AIB/AOB buffers with AIBF (bit 10) / AOBF (bit 9) handshake flags in
the AFLAG word [V], ATRAP; microcode side auto-clears AOBF+ATRAP on AOB read and
auto-sets AIBF on AIB write (manual §5.1.3); `OnAibWritten` named-delegate event.
`StubAccpController` (stub project): logs every transfer, auto-consumes AIB, plays
queued replies per write, `DeliverNow` for async messages. Replaced at P4b by the
RetroCore ACCP controller refactored out of `OctobusND5000Station` (riding
`OctobusFabric`/`NDBusOctobus` unchanged — coordinate with the architect sessions;
those files are frozen).

### 5.4 The trap API

`CpuND5000UC.RaiseTrap(int trapNumber)`: trap number → IDU status low byte + pending
flag; boundary sampling forces the fixed vector [D — the exact hardware sampling point
is pipeline-level]. ISAMP (GET 3) is the designated future hook for asynchronous
interrupt sampling (AFLAG-driven OCB traps, phase P6 completion).

---

## 6. Test inventory (56 green)

| Fixture | Tests | Proves |
|---|---|---|
| MicroFieldPartitionTests | 4 | 128-bit exactly-once coverage, anchors, straddle extract/insert, mnemonics |
| ControlStoreImageTests | 4 | model/version bytes; decode→re-encode lossless over ALL A30+B30 words |
| MicrowordDecodeTests | 5 | field decode vs hand-computed raw bytes; split MemOp; cache write-through |
| SequencerTests | 8 | ch-7 rules: RETURN no-pop, RETURN+POP unwind, LOAD, INVSEQ, path+stack coupling |
| MicroEngineTests | 9 | ALU/carry, LC spin, MZRO branch w/ delay word, SRF RF1D, subroutines, EXUC sneak + annul, K ops |
| AdactMemoryTests | 6 | ADACT latch contract, widths, EA_SAVE, base+scaled-index; FIRST REAL WORDS (017126-27) |
| AccpRoutineTests | 2 | real ACCP_READ/ACCP_WRITE spin/handshake/return |
| StubControllerTests | 1 | command-response round trip through real routines |
| CpuReadRoutineTests | 1 | full CPU_READ: EXUC constant reads, SHIFT_ROT, complete OCB multibyte SOMB→0x38→EOMB |
| MailboxIdleTests | 1 | the FULL mailbox cycle back to IDLE (answer, ring, FYL, doorbell, pristine LINK) |
| StartProcessTests | 1 | 3START → NEWCNTXT → EXECUTE → real NOOP macro stream |
| DispatchMapTests | 2 | ch-12 anchors, LABE opcodes, unmapped fallback |
| MacroOperandTests | 10 | `:=` const/register/memory, chained programs, ADD reg+const/mem, ADD2 both dest kinds, GO skip, IFEQL both directions |
| TrapTests | 2 | THM escalation (no handler) and PGF-46 bypass, full trap-shaped stops |

Test idioms worth knowing: plant a STOP word at an unused CS address + preload Stack1
to run a leaf routine; program termination = the "no entry" throw on the 0x00 byte
after the last instruction; `WriteTracingMemory` (in MailboxIdleTests) logs every
memory write with the issuing CS address — the tool that solved the header-collision
mystery.

---

## 7. The build campaign (iteration log)

| # | Landed |
|---|---|
| 1-2 | Repo scaffold; generator + field tables; ControlStore; lossless round-trip gate; Microword + cache. **User decisions:** run real dumps; RetroCore Nuget location + CPU.Base reuse; stub octobus first; images vendored plainly. |
| 2 | Mid-flight relocation into the RetroCore Nuget tree (standalone repo deleted). |
| 3 | Sequencer + CpuState; ch-7 semantics transcribed into TICK-MODEL.md. |
| 4 | ALU, conditions, operand router, minimal engine; synthetic programs. P3: memory + ADACT; **first real microcode executed** (017126-27). |
| 5 | Condition-delay discovery [V]; AccessModule; real ACCP_READ/ACCP_WRITE green. |
| 6 | Stub controller; Q ops; datatype F-bus masking [V]; break-only sneak [V]; **full CPU_READ with complete OCB multibyte**. |
| 7 | Mailbox IDLE→ACTIVATE→3RMICV→answer→doorbell (stopped at ring). |
| 8 | Post-answer path mapped by write tracing (LOCK_600, CNTXTSAV live at 0o4000). |
| 9 | START_MESS baked-header discovery [V]; srf 2001 ring capacity [V]; **full mailbox cycle to IDLE**. |
| 10 | 3START to the P5 boundary; CPU_AVAIL polarity [V]; MMS/DAC/IAC latches; CSAVE; AAP no-ops. |
| 11 | P0 research agent → DISPATCH-MAP.md + 1020-opcode JSON (IMAP PROM model). |
| 12 | DispatchMapB30 generated; ch-4 GET/TBC/ABR/OR contract captured. |
| 13 | Instruction fetch + IMAP dispatch; **first macro instructions (NOOP stream) via full 3START chain**. |
| 14-15 | OCA design; OR-port model pinned by raw bits (LOADT). |
| 16 | OCA slice 1 + OR substitution; **`:=` with const/register/memory operands**. |
| 17 | `+` family mapped from CpuND500's table; ORB,IN; **real ADD**. |
| 18 | G,OPS, OR,N latch, ORD,OP1, C,MEMOT suppression; **ADD2 both dest kinds**. |
| 19 | Branch routing (TBC,NPCREL / G,OOPS,T+ABR); **GO and IF= executing**. |
| 20 | P6: RaiseTrap → real TRAP_SAM/FIND/GEN; THM escalation semantics [V]. |
| 21 | Page-fault 46 bypass verified; campaign closed at 56/56. |

---

## 8. Known gaps and open items

### [D] items awaiting independent confirmation
- Opcode↔datatype WIDTH assignments for the campaign-added families (`+` blocks,
  ADD2=0x53, GO=0xC0-C2, IFEQL=0xC4) — layout-derived from the `:=` calibration and
  CpuND500's contiguous tables; **the differential-validation campaign against
  CpuND500 is the designated closer**.
- MARG sign-extension of A,SARG zero-extension; branch displacement signedness;
  register-write width behavior (upper bits currently cleared by the ALU mask).
- OR register bank for F/D types (A bank; OR,NE extension unhandled).
- COND composites: MSEXO = sign⊕ovf; SORZ = (sign⊕ovf)|zero; CNZ = carry&!zero.
- RD,POF/WR,POF currently treated as raw physical. **This is now known wrong**
  [V, corrected 2026-07-20]: the Microprogram Guide defines them as "PERFORM A
  PHYSICAL READ/WRITE **WITH MMS**" (`ND-05.022.1:2460,2467`) and the Hardware
  Description calls the request `RPOFF`/`WPOFF`, "paging off read/write memory -
  physical address translation" (`ND-05.020.01:5777-5778`) - paging off, but the
  MMS still translates. `RD,PHYS`/`WR,PHYS` are the raw pair. POF is the mode
  RIOM uses to read ND-100 memory and the mode the mailbox uses for 5MPM, so
  this is an ND-100-seam correctness issue as well as an MMU one.
- CCD as no-op; BI memory width = 1 byte.
- ISAMP/LOADLA as no-ops; GET CLEAR as OCA reset; trap boundary sampling.

### [OPEN] — not yet built
- **P4b**: swap the stub for the RetroCore ACCP controller (refactor of the frozen
  `OctobusND5000Station` — requires architect-session coordination).
- **P7**: SINTRAN bring-up — CS-load (LOCSD/LOCSM) from the ACCP into ControlStore,
  STARTMIC, the OctobusPhase3-style canaries on the microcode engine.
- Remaining specifier modes: post/pre-indexed, indirect, descriptor, ALT prefix,
  G,DIR1/2/4 direct operands, G,OPSTRD strings.
- CALL/ENTER/RETT machinery (COND,CALL etc. currently false), TBC,SUBR/PREL.
- The remaining STATUS ops (ST,SAVC/SAVF/SAVB/SAVM/ACC*), Q,Q*DIV divide step.
- Local trap-handler resume (DIT + ctx enables → TRAP_ENT/TRAP_START), the swapper
  message of TRAP_SWAP, SYSTRA→OCB 201B, async AFLAG-driven traps via ISAMP.
- The AAP (floating point) — G5; `Regs.AapOpsIgnored` flags affected runs.
- MMS translation (currently identity), CpuBase/RegistersBase/[Register] debugger
  wiring, the ND5000Cli microstepper, DocFX site, packaging (currently IsPackable=false).

### Everything is UNCOMMITTED
The package folder is new and self-contained. Committing = `git add` of ONLY
`src\CPU\RetroCore.CPU.Microcode.ND5000UC\` (shared-tree hygiene: other sessions have
WIP elsewhere in the RetroCore repo).

---

## 9. Companion documents

| Document | Content |
|---|---|
| `docs\TICK-MODEL.md` (this package) | The flattened-pipeline contract with all calibration proofs — the engine's living spec |
| `docs\DISPATCH-MAP.md` (this package) | The IMAP research report: mechanism, evidence chains, honesty boundaries |
| `E:\Dev\Ronny\ND5000UC\docs\ND5000-MICROCODE-CPU-FEASIBILITY-2026-07-19.md` | The original feasibility assessment + P0-P7 plan and decisions |
| `E:\Dev\Ronny\ND5000UC\manual\MICROCODE-FIELDS.md` | The decoded 128-bit field semantics (source of the JSON) |
| `E:\Dev\Ronny\ND5000UC\microcode\MAILBOX-MICROCODE-PSEUDOCODE.md` | The decoded mailbox/MON/trap pseudo-C this engine now executes for real |
| `E:\Dev\Ronny\ND5000UC\microcode\MICRO-5800-A30.md` / `B30.md` | The lossless listings (the campaign's constant companion) |
| ND-05.022.1 / ND-05.020.01 / ND-05.009.4 | The primary Norsk Data manuals |
