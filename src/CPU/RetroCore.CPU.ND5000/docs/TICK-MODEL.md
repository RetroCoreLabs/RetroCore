# ND-5000 flattened tick model

How this emulator maps the hardware's pipelined microinstruction execution onto a
deterministic one-microword-per-tick interpreter (the proven ND110CPU pattern), and which
pipeline effects must be modeled explicitly because the microprogrammer can observe them.

Sources: ND-05.022.1 Chapter 7 (Microprogram Sequence) and Chapter 8 (Conditional
Operations) — read and transcribed 2026-07-19; MAILBOX-MICROCODE-PSEUDOCODE.md §3.10
(calibrated ADACT model). Items marked [OPEN] are not yet pinned by a primary source and
must be settled by running real microcode against known-good expectations.

## Verified sequencer semantics (ND-05.022.1 ch 7)

- The microprogram stack holds a **maximum of four addresses** (§7.1).
- **Stack control and sequence control are separate** fields; both exist in every word.
  **RETURN does not pop** — it only uses the top of stack as the next address (§7.3.1
  rule 5). A return-and-unwind is `RETURN` + stack op `POP` in the same word.
- Stack ops (§7.1): `HOLD` unchanged; `LOAD` word1 := current address + 1 (rest
  unchanged); `PUSH` shift down, word1 := current address + 1 (word 4 lost); `POP` shift
  up (word4 duplicated into itself).
- Field encodings (microcode-5000-def.json, matches the listing disassembly):
  type 0=JMP 1=JMPREL 2=RETURN 3=NEXT; stack 0=HOLD 1=POP 2=LOAD 3=PUSH.
- **The stack is not stable until the instruction after a load has executed** (§7.1) —
  a one-cycle subroutine is impossible. This is a constraint on the *microprogrammer*;
  real microcode never violates it, so the emulator's always-stable stack is safe.
- `JMP` costs 1 cycle; `NEXT`/`RETURN`/`JMPREL` cost 2 (§7.3.2 rule 2). Cost is
  performance-only; architecturally invisible. Not modeled (initially).
- **Conditional sequence** (§7.2): the TRUE path is the preliminary (predicted) route,
  so the true field should hold a JMP; `INVSEQ` inverts the tested condition so the
  common path can stay on TRUE. Enable of conditional sequencing is via COND_SEQ
  (bit 69) with the condition selected by TESTOBJ (COND,*).
- On a **conditional break** (prediction wrong), the stack is NOT changed (§7.3.5
  rule 3). Model: apply the stack op of the *chosen* path only; if the condition selects
  the false path, apply the false stack op (F,<stack>), not the true one.

## Sneak cycles and EXUC (§7.3.4-7.3.5)

Hardware reality: `NEXT`, `RETURN` and `JMPREL` insert one extra ("sneak") cycle at the
I-level before the target; a conditional sequence inserts two (`EXCYC1`, `EXCYC2`). These
are normally **annulled** (stopped at the I-level) — architecturally invisible — UNLESS
the preceding word sets **EXUC** (bit 115), in which case the sneak word executes at all
pipeline levels with its own stack and sequence fields **ignored**. EXUC chaining for
conditionals: EXUC on the conditional word executes EXCYC1; EXUC also on EXCYC1 executes
EXCYC2.

**Which word is the sneak?** The word the sequencer *prefetched on its jump guess* — the
word at the current word's ABS_ADDR field ("the sequencer picks the jump address from the
I-level and guesses that a jump is in progress", §7.2) — NOT the sequential word N+1.
Dataflow proof from B30 CPU_READ: `017130`/`017134` are `NEXT + EXUC + ADDR=CPUMODEL`;
the CS constant word at CPUMODEL executes as the sneak and its own DEST field writes its
constant into SC4, which `017135` reads (`ALU,AND A,SC5 B,SC4 D,MIC,VECT`) — SC4 is
written nowhere else in that window. This is also why §7.3.1 rule 6 requires hardware-
branch words to point their jump address at the immediately following instruction.

Flattened model: after executing word N whose (chosen) sequence op is NEXT/RETURN/JMPREL,
if `EXUC(N)` is set, execute the word at N's ABS_ADDR once with its sequence/stack
suppressed, then continue at N's computed target. For a conditional word: EXCYC1 likewise
(EXCYC2 chaining deferred until real code needs it). If EXUC is clear, skip nothing —
the annulled cycles never touched architectural state.

## Condition timing — RESOLVED [V]

**The condition tested by word N is produced by word N−1's ALU** (one-word delay).
Calibration proof from the B30 image (raw-bit verified 2026-07-19): the ACCP_READ spin —
`016372` computes `AND AFLAG,SC13`; `016373`'s own ALU is the dummy `XOR BM00,X1` filler
yet its `C,SEQ COND,MZRO` clearly branches on the AND's zero-result (F.type decoded from
raw bits = NEXT/fall-through into the AOB read at `016374`). Identically ACCP_WRITE
`016403`/`016404` (with INVSEQ). The ubiquitous `ALU,XOR A,BM00 B,X1` words throughout
the image are exactly these condition-delay fillers.

Flattened model: evaluate the condition (for COND_SEQ *and* COND_ALU) at the START of the
tick, before this word's ALU updates the micro-status. Register-state conditions
(LCZ/K/Q0) read live register values at that same point — word N's own LC decrement is
not yet applied when its LCZ is tested. Listing note: the lossless listing suppresses
`,NEXT` sequencer tokens (a conditional word printing only `T,JMP` has F.type = NEXT).

## ADACT / memory latch (calibrated, MAILBOX-MICROCODE-PSEUDOCODE.md §3.10)

A memory operation on word N uses the effective address computed by the ADACT of word
N−1 (`EA = AA-base + sign-extended MARG in bytes`, on AB=MARG words the AB/SCAL/ORCON
bits ARE the MARG). Model: tick N computes and latches `nextEa` in its address phase;
tick N+1's memory phase consumes the latch.

## Tick phase order

1. Memory operation (`MemOp`), using the EA latched by the previous tick.
2. A/B operand read (A_OP/B_OP group decode; SRF reads are direct per §7.3.3).
3. ALU true+false paths, Q, AAP; data-type width applied.
4. Destination write + STATUS/K update (MIC/SRF writes are pipelined two levels on
   hardware, §7.3.3 — microcode always spaces them, so direct write is safe).
5. ADACT: compute and latch the EA for the next tick.
6. Condition evaluate (TESTOBJ) → choose true/false path → apply chosen stack op →
   compute next µPC (JMP/JMPREL/RETURN/NEXT) → EXUC sneak handling.

Trap sampling happens between ticks. [OPEN: exact boundary and priority — phase P6, from
ND-05.020.01 chapter 4.]

## P5 design: IDU fetch, IMAP dispatch, OR-logic (ND-05.022.1 ch 4, read 2026-07-19)

- **Dispatch**: a fetch command that fetches the next assembly instruction (`G,OOPS`,
  `G,COOPS`, `G,TOOPS`, `G,OOPS,T/F`) makes the microprogram "start execution in the map
  address of the fetched instruction" (§4.1) — in the flattened model, the tick's next
  µPC becomes `DispatchMapB30.Lookup(opcode)` (the reconstructed IMAP PROM; unmapped →
  the ILLEG entry). Two-byte opcodes are byte `0xFF` + second byte.
- **Operand machinery**: `G,OPS` fetches the next operand specifier; `G,DIR1/2/4` fetch
  direct operands. The OCA (operand cache) holds the decoded specifier; the microword
  AFTER a fetch supplies TBC (instruction-cache next-address policy: PREL/SUBR/NPCREL/
  NEXT), ABR (alternative branch address → IAC S or L), and OR commands.
- **OR-logic** (§4.2): `ORA,IN`/`ORA,OP` OR a register number decoded from the
  instruction code / current operand specifier into the A-operand select; `ORB,IN`
  likewise for B (instruction only); `ORD,IN`/`ORD,OP`/`ORD,OP1` for the destination;
  `TYP,OR` takes the data type from the instruction; `OR,N`/`OR,NE` defer the OR-logic
  to the following word (NE selects the double-float extension register). After a fetch,
  OR-logic is OCA-driven in the read/write cycle itself.
- **G,OOPS,T/F**: conditional instruction-boundary fetch for assembly-level branches —
  route via TBC on the fall-through side and ABR on the break side (§4.1 table).
- Implementation order: instruction-stream byte fetch + IMAP dispatch for no-operand
  instructions first; then specifier decode (reuse the ND500-adressing-modes knowledge /
  CpuND500 decoder as reference) + ORA/ORB/ORD substitution; TBC/ABR caches modeled as
  always-recompute (no instruction cache) initially.

## P5 OCA design (specifier decode + OR-logic), from ND500-adressing-modes.md + ch 4

- **Specifier encoding** (byte-stream after the opcode; 1-9 bytes): first byte
  classifies: `<0x40` constant :S (6-bit), `0x40-0x7F` local B+d*4, `0x80-0xBF` record
  R+d*4, `0xC1/2/3` local :B/:H/:W, `0xC4` absolute :W, `0xC5-7` local indirect,
  `0xC9-B` record :B/:H/:W, `0xCC` const :D, `0xCD/CE/CF` const :B/:H/:W, `0xD0+y`
  REGISTER Rn, `0xD4+`/`0xD8+`/`0xDC+` local post-indexed, `0xE0+` absolute P.I.,
  `0xE4+` local indirect P.I., `0xF0+y` descriptor, `0xF4+`/`0xF8+`/`0xFC+`
  pre-indexed Rn.d, `0xC8` ALT prefix. y: 0=R1..3=R4.
- **AD_ARTI (bit 40) [key insight]**: selects the EA source — 0 = OCA-controlled (the
  decoded operand specifier's effective address), 1 = MICRO-controlled (the word's
  AA/AB/SCAL fields). All mailbox/servicer code prints `AD_ARTI=1`; macro operand-fetch
  words leave it 0. ComputeEffectiveAddress must honor this once the OCA exists.
- **OCA state** (per decoded operand): kind (register / constant / memory), register
  number, constant value, effective address, operand data type.
- **OR-logic resolution** (flattened): `ORA,OP` on a word resolves the A operand to:
  WRF[bank + reg] for a register operand (bank = X for integer, A for float most, E via
  OR,NE for float least — the ORCON.E note); the immediate for a constant operand; the
  DATA register for a memory operand (loaded by the READ from the OCA EA). `ORB,IN` /
  `ORA,IN` decode the register from the INSTRUCTION code (Rn-form opcodes). `ORD,*`
  routes the result symmetrically (register write vs memory WRITE via OCA EA).
  `TYP,OR` = the instruction's/operand's data type. A READ on an OCA-controlled word
  with a register/constant operand performs no memory access.
- **OR ports [raw-bit V]**: the OR-logic substitutes the fixed REG37 selects — A-operand
  select 63 (`A,ALU,REG37`), destination select 31 (`D,ALU,REG37`) — when OR_ENABLE is
  set. LOADT@000206 is the complete pattern, a one-word LOAD instruction:
  `OR_EN=1 ORCON=0x04 (ORA,OP + ORD,IN) AOP=63 DEST=31 TYP=7 ADARTI=0 ADACT=1 MEM=READ
  GET=G,OOPS` — read the operand at the OCA EA (register/constant operands skip the
  memory access), route through the ALU, write to the instruction-decoded destination,
  and fetch the next instruction, all in one microword. TYP=7 (`TYP,DR`) doubles as
  "type from OR-logic".
- **IN-decode metadata**: `ORA,IN`/`ORD,IN` take the register number AND data type from
  the OPCODE (the IMAP's RIN/OPTYP fields - the `BY1 :=` family encodes register 1,
  type BY in the opcode). The reconstructed dispatch table must grow per-opcode
  {rin, datatype} metadata, parseable from its mnemonic strings (`<TYPE><n> <op>`).
- **G,OPS** decodes the next specifier and advances P. G,DIR1/2/4 read direct operands
  (1/2/4 bytes) from the stream into DATA [D].
- Implementation slices: (1) register + small-constant + local/record :S modes with
  ORA/ORB/ORD; (2) displacement + absolute + constant :B/:H/:W; (3) indirect,
  post/pre-indexed, descriptor/ALT; validate each against the ch-4 worked examples
  (`By1 +` and `H ADD2`) and CpuND500 as the oracle.

## JMPREL

"Jump relative to <addr.field>" (§7.2) — used for vectored dispatch (the MICFU jump
table at 015224 is JMPREL indexed by MIC,VECT). [OPEN: the exact operand added to the
address field (MIC,VECT register vs A-operand low bits) — settle when implementing the
MSG dispatch; the sequencer takes the offset as an input parameter until then.]
