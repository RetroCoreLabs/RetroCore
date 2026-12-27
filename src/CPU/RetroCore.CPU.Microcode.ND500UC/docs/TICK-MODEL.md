# TICK-MODEL - classic ND-500 microengine, milestones 1-10 (2026-08-11)

What `CpuND500UC` implements, what is a counted no-op, and what throws.
Scope of milestone 1: execute the REAL CONT-STORE-10611 init path from control-store
address 0 until the microprogram parks in the IDLE loop (011014-011021 octal).
Scope of milestone 2: from IDLE, run the REAL activate/mailbox path end to end for
one message against a modeled 3022 (activate handler 007570, queue walk 011413+,
header fetch 007615+, MICFU JMPREL dispatch 007636+fn, fn-1 version answer 011430,
shared answer block + queue-empty exit 011405-011427, back to IDLE).
Scope of milestone 3a: execute the FIRST real MACRO INSTRUCTIONS through the real
microcode - enter dispatch the way the real start path does (011377-011401: DP:=P
PRF,ISAMP / PRF,START / JMPMAP PRF,PCONT; the 3START context load is shortcut by
staging P and the macro registers directly), then run W-type register instructions
through their real map entries (W+ 000047, W:= 000002, if=go 000270 + the shared
dispatch word 000266) and terminate on the real illegal entry 000453. Everything on
these paths is implemented for real and everything off them surfaces as
`NotImplementedException` (the ND5000 pattern: run, hit the throw, read the
disassembly, implement, repeat).
Scope of milestone 3b: MEMORY OPERANDS + the first DIFFERENTIAL ORACLE run.
Part A: the full general-operand addressing-mode decoder (all memory modes of
ND-05.009.4 ch.8 except ALT/DESC prefixes and :D constants), the MEMRQ
microword group (ORMEM "OR'ed type" requests, the plain MEM,RDn/WRn channel,
MEMNBY widths, C,MEM gating, ALTMOD counted), the address arithmetic (AA+AB /
PASSAA / PASSAB, AA,EA1/EA2/DP1/DP2, AB,DPARG/B/R/PC, EA1INH/EA2INH latch
gating, the DP1->DP2 stack) and the STORE family (`Rn =: <dest>`, entry
000011B). **3b simplification: address translation is PHYSICAL** - the logical
byte address goes straight to the `IMicroMemory` seam; no MMU, no APT/PTI, no
cache. Part B: the functional-vs-microword differential oracle
(`tests\OracleRunner.cs` + `DifferentialOracleTests.cs`) - see the oracle
section at the end.
Scope of milestone 5: a REAL 3START (MICFU 23B) process activate runs END TO
END - dispatch entry 007661 -> start path 010201/010206 -> limit arm 007604-
007606 -> context switch 011473 -> CONTEXT LOAD from the process context block
(driver 010337+, JMPREL slot table 010422-010457, P through AD,NPC/AD,PC) ->
TE cells -> re-entry 010202 -> 011370 -> 011377-011401 JMPMAP -> the macro
program runs -> the terminator's illegal instruction (000453, S2 bit 1) is
FORCED by the armed trap system into the micro-trap sorter (000627 -> 011022)
-> the trap writer answers the message IN PLACE (011271+: STOPR 2, restart-P,
P, TRAPN 41B) -> shared answer block + queue-empty exit -> IDLE. See the
milestone-5 section at the end for every new microorder.
Scope of milestone 6b: the milestone-6 deferred list closed - WRITE-PROTECT
enforcement (capability WPM -> DCSEG -> TSB permit; a protected store answers
the carved TRAPN 44B = PV record through the sorter's 011142/011146 arm),
ALT-mode requests (ALTMOD selects MMOD bit 1, plain requests bit 0; ALT
translation through ADOM and the REAL walker ALT arm 012102-012104, ALTPV for
parameter-access denial), and INSTRUCTION-SIDE paging (IPROCC.PON = 1 fetches
through the IMM, the REAL instruction walker 012207-012324, the 46B record
with the +100B program-side flag). See the milestone-6b section at the end.
Scope of milestone 6: REAL MEMORY MANAGEMENT - the milestone-3b "physical
addressing" simplification is GONE. Logical-to-physical translation through a
real per-side TSB (PON-gated), the hardware fault latch (DLADDR/DMSTS/S2 bit
8/9), the REAL microcode TSB-miss walkers (012067+/012207+) reading the
classic 16-bit capability/PST/index tables, instruction restart, and the 46B
page-fault stop record - all verified against the functional CpuND500 with
the extended differential oracle (zero diverge). See the milestone-6 section
near the end for the pinned model, the INFERRED items 32+ and the results.
Scope of milestone 3c: WIDEN the oracle and GRADE the map. New engine
plumbing (all oracle-confirmed): ST,SAVAC compare status (S = sign XOR
overflow, O reset - the "K,ONE + ST,SAVA" print IS the SAVAC composite),
CRY,STAT main-status carry-in (ADDC/SUBC/INVC), BY/H register destinations
zero-fill (§7.4), TYP,F plain-ALU register destination (Fn CLR), the
OperandDest shape (STZ/SET1/INCR/DECR - ORD writes a register-mode operand,
the ORMEM write covers memory operands). New families in DispatchMap500:
COMP/TEST/CLR/STZ/SET1/INCR/DECR/ADDC/SUBC/INVC/NEG/ABS + the BY/H variants
of load/add/sub/logical/INV; the GO/NOOP and INCR/DECR rows carry the new
OracleVerified grade. Plus the MASS golden-vector sweep
(`tests\GoldenVectorSweepTests.cs`) - the ~28k functional-generated vectors
replayed through the real microcode. See the 3c section at the end.

Sources of truth:
- Bit positions: `ND500Fields.cs` (ND110Compile, round-trip proven) -> `MicroField.cs`.
- Numeric codes: Appendix A of ND-30.013.02 (`E:\Dev\Ronny\ND500UC\docs\ND500-MNEMONIC-VALUES.md`,
  machine-readable in `E:\Dev\Repos\Ronny\ND110Compile\ND110Compile\ND500Tokens.cs`).
- Semantics: ND-05.012.01 Micro Program Guide ch. 8 (sequencing), ch. 9 (conditions);
  `E:\Dev\Ronny\ND500UC\docs\FIELD-EXTRACTION-NOTES.md`;
  `E:\Dev\Ronny\ND500UC\docs\ND500-CPU-DEEP-DIVE-2026-08-10.md` sections 1-2.
- The executed path itself: `E:\Dev\Repos\Ronny\ND110Compile\ND110Compile\uCode\CONT-STORE-10611.uc`.
- The mailbox protocol oracle (milestone 2):
  `E:\Dev\Ronny\ND500UC\docs\ND500-5015-MICROCODE-INTEGRATION.md` sections 3-9 (TAG-OUT
  codes, STATUS bits, the carved activate flow) and the P5 conformance table in
  `E:\Dev\Ronny\ND500UC\docs\ND500-CPU-DEEP-DIVE-2026-08-10.md`; message word offsets
  from `N5MailboxProtocol.cs` (swapper N500-SYMBOLS.SYMB grade).

## Tick order

1. Fetch decoded word (pre-decoded at load, `MicrowordCache`).
2. Guards: ORMEM without MEMRQ -> throw (no such Appendix A composite exists).
   ORA/ORB/ORD/ORT are REAL since 3a; ORMEM+MEMRQ and plain MEMRQ since 3b.
3. Pre-ALU condition sample (see "Condition pipeline"). C,MEM joins
   C,SEQD/C,ALU/CSAVE as a current-selection consumer.
4. A/B operand read; the OR-logic DOMINATES (guide ch.4): ORA -> the macro
   instruction's register on A (X#n for integer types), ORB -> the general operand
   on B (live register value / sign-extended short constant / data-part constant),
   ORT -> data type from the macro instruction.
5. ALU + micro status flags (MZro/MSgn always; MCry/MOvfl on arithmetic, cleared on
   logic). C,ALU false path takes function/carry from the ALU_FALSE/CARRY_FALSE
   overlay (EXFUNC/EXUNIT bits).
6. External unit: counted no-op; XRES delivers 0 onto the result bus - EXCEPT
   when the XRES result would reach a MACRO destination (ORD, or an ORMEM
   write): that throws (3b guard - a float instruction must surface as
   unsupported, never silently write 0).
7. Address arithmetic (REAL since 3b, guide ch.12): AA+AB / PASSAA / PASSAB
   over AA = DP1/EA1/DP2/EA2 and AB = DPARG (sign-extended SARG, pushes
   DP1->DP2) / B / R / PC; output latches EA1 and EA2 unless EA1INH/EA2INH.
   The index-register AB sources (IX, scaled IX, ORAB) still throw.
8. Destination write (ORD dominates DSEL: prefetch register destination), every
   DSEL write counted in `Registers.DselWrites[dsel]`. D,DP pushes DP1->DP2.
9. Memory request (REAL since 3b; executes BEFORE the PRF block - the operand
   address belongs to the CURRENT instruction and a same-word PRF,EOP
   re-decodes for the next one). C,MEM gates the request on the selected
   condition (guide §9.4). ORMEM form (MEM,RD/MEM,WR "OR'ed type" = ORMEM +
   MEMRQ (+MEMWR)): address/width/redirect from the decoded operand - memory
   operand -> read latches `Regs.MemData` (the A,DATA source) / write stores
   the result at the operand EA with the OR'ed type's element size; REGISTER
   operand + write -> redirected to the operand register (`W1 =: W2`);
   constant + write -> throw. Plain form (MEM,RDn/WRn): address = the
   address-arithmetic output when the same word activates it, else the EA1
   latch; width = MEMNBY+1 bytes. MEMMV (move buffer) throws; ALTMOD is REAL
   since 6b - it selects MMOD bit 1 (instead of the default bit 0) as the
   request's ALT-mode source; ALT requests translate under ADOM (item 42).
10. ST,SAVA (REAL since 3a): micro flags -> S1 data-status bits Z=5/C=6/S=7/O=9
   (ND-05.009.4 §6.5.1), rest of the data-status group cleared. The STCTL bits
   overlay the composite selection (Appendix A rows 704-707): STCTL=1 with SAVA
   = ST,SAVAC "save COMPARE status" (REAL since 3c: Z, C = no-borrow carry,
   S = MSgn XOR MOvfl - the true-comparison sign - and O reset; oracle-pinned
   against the functional Comp and consistent with the ND5000 ST,SAVC
   adjudication of 2026-07-27); SAVF/SAVB (STCTL 2/3) throw. Then K flag (pure
   STCTL codes on words WITHOUT SAVA).
11. LCDECR (real), IADJ (counted).
12. CSAVE (SavC1/SavC2), then SET (latch COND selection).
13. WAIT field: `W,IO` (code 2) strobes the pending TAG-OUT transaction against the
    attached `ITagOutSink` (milestone 2 - REAL); all other waits complete instantly
    (counted) - W,MEM/W,PMEM are satisfied trivially because the memory request
    executes synchronously at its own word.
14. PRF prefetch command (REAL since 3a, after SET so CEOPT/CEOPF can use the same
    word's selection, before the sequencer so a same-word `JMPMAP PRF,EOP`
    dispatches the NEXT instruction): EOP = advance/decode next instruction (P :=
    its start), CEOPT/CEOPF = arm the branch decision from the selected condition,
    START = decode at P, CLEAR = invalidate; PCONT/ISAMP counted no-ops;
    FOPC/FADC/FARG/FOPR/ACONT/WFIN throw.
15. Sequencer: C,SEQ picks SEQ_TRUE/SEQ_FALSE; stack op decoded from the SEQ code's
    bits 2-1 (00=PUSH 01=LOAD 10=POP 11=HOLD - the Appendix-A-proven decomposition);
    JMPREL adds CAR to the next address (the MICFU dispatch); JMPMAP/JSRMAP take the
    opcode-map output (`Prefetch500.MapEntry` through the reconstructed
    `DispatchMap500` - the macro dispatch).

## Condition pipeline (guide section 9.2, verified against the binary)

- `SET` latches the 5-bit COND code into `CondSelected`.
- A word with `C,SEQ` tests the SELECTED condition evaluated against the machine
  state at the START of the word - i.e. flag conditions reflect the PREVIOUS word's
  ALU result. This is the compute-at-N / test-at-N+1 idiom the IDLE dispatch
  (011015-011020) and the init cache/TSB polls use. The selection persists across
  words (010312 selects MZRO once; 010313, 010317, 010326, 010327 all test it against
  successive ALU results).
- `C,SEQD` (and `C,ALU` / `CSAVE`) may take the selection from the SAME word's SET;
  the evaluated state is still the pre-ALU state.
- Micro flags are updated by EVERY ALU cycle, including the implicit code-0 (A-1)
  operation of words with no ALU mnemonic.

## Implemented for real (the init path needs them)

- PACKED18 image load, per-word odd parity over all 144 bits (bit 143; 0 errors on
  CONT-STORE-10611), decode-at-load of all partition fields + argument overlays.
- Register file AM/AL#0-37 (32 x 64-bit as two 32-bit halves), X#0-3, S1, S2, XST1,
  TE, LC, CAR, DP, TAG latch, IODOUT/IODIN latches, TRAPONOFF, pointer regs L/P/B/R/SP.
- ALU functions: A-1 (0), A-B-1 (6B), A+B (11B), A+A (14B), A/A+1 (17B), and the
  logic set 20B-37B (ADIRC NAND ORCA FONE NOR BDIRC XNOR ORCB ANDCA XOR BDIR OR FZRO
  ANDCB AND ADIR) - semantics per the Appendix A row comments. Carry select CRY,ZRO /
  CRY,ONE / CRY,MISTAT, and since 3c CRY,STAT (carry-in from the S1 main-status C
  bit, resolved in Tick - the ADDC 000135B / SUBC 000136B / INVC 001146B idiom).
- A sources: AM/AL registers, BM# one-hot bit masks, X#, L/P/B/R/SP, XD: SARG
  (sign-extended, see INFERRED below), LARG, S1, S2, TE, IODIN; external status
  sources DSTS1/ISTS1/ICINHLL/ICINHLU/DCINHLL/DCINHLU/IZPA/DZPA read as 0 (idle).
- B sources: BM# masks, AM/AL registers; BSEL 0 (no B mnemonic) reads 0.
- Destinations: AM/AL/AD (AD writes both halves), X#, S1, S2, TE, XST1, CAR, DP, LC,
  TAG, IODOUT, TRAPONOFF.
- Sequencer: NEXT/NEXTNS, JMP, JMPNS/JSR (push), POPRET (return+pop, target read
  pre-pop), JMPSTK/NOPOPRET, REP, JMPREL (next address + CAR - see INFERRED), and
  the LOAD/POP/PUSH/HOLD stack modifiers.
- Conditions: MZRO, MCRY, MSGN, MOVFL, K, LCZ, SAVC1/2, TRAP.
- LCDECR loop counter decrement; K,ONE/K,ZRO/K,1IFZ.

### The 3022 interface path (milestone 2)

- `W,IO` (WAIT code 2) executes the TAG-OUT transaction latched via D,TAG against
  the attached `ITagOutSink` (`CpuND500UC.IoSink`; throws when none is attached).
  The dataway moves 16 bits per strobe; TAG bit 7 (+200B) selects which half of the
  32-bit IODOUT goes out / which half of IODIN latches the returned data, the other
  IODIN half is PRESERVED (the two-strobe 32-bit idiom of subs 007543/007546/007552).
- `Nd3022Model` (the test seam, NOT the production `NDBusND500IF`): MAR (24-bit
  ND-100 WORD address), STATUS, CONTROL, a word-addressed ND-100 memory, and a
  chronological trace of every strobe. TAG codes: 0/200B read MAR halves, 1/201B
  write MAR halves, 2/3 read/write STATUS, 4 read CONTROL, 5 reset-activate (drops
  the activate line, NOT the lock - see the contradiction note below), 6/7 DMA
  read/write one word at MAR **with MAR auto-increment** (pinned by the back-to-back
  header reads 007624-007631 and by the fn-1 version answer landing on message HW 7).
- `D,TRAPCLR` is real: clears the S2 pending-trap bits (see INFERRED).
- `UNLOCK` stays a counted no-op - and the milestone-2 tests assert it NEVER fires
  on the mailbox path (the 2026-08-11 carve: 011404 belongs to terminate/power-fail).

### The macro-instruction path (milestone 3a)

- `Prefetch500` - the minimal 5018 prefetch + OR-logic model: decodes ONE macro
  instruction at a time from `IMicroMemory` (1-byte opcodes < 374B, 2-byte
  176000B+), tracks P = current instruction start, exposes the opcode-map output
  (`MapEntry`) for JMPMAP, and delivers ORA/ORB/ORD/ORT (+ the ORMEM request
  since 3b). Operand modes decoded: register (0xD0-0xD3), constants (short
  0x00-0x3F AND :B/:H data-part constants SIGN-extended to the data type per
  ND-05.009.4 Table 13 - the 3a "data-part constants unsigned" note was an
  ORACLE-CAUGHT bug; :W passes as-is), and since 3b ALL the memory modes: local
  short/record short (d*4), local/record :B/:H/:W (unsigned displacements),
  absolute, pre-indexed, local/absolute post-indexed (scale = element size),
  local indirect (+ post-indexed). Data-part size code 3 = FOUR bytes (the
  second oracle-caught bug: :W displacements were read as 3 bytes). Still
  throwing: ALT (0xC8) / DESC (0xF0-0xF3) prefixes, :D constants (0xCC).
- `DispatchMap500` - the reconstructed opcode-map PROM (the real PROM on the 5004
  card is NOT preserved). Every row carries a `MapGrade`: SemanticVerified
  (entries whose microwords read exactly like the instruction - the map doc's
  section 5), ManualDocumented (guide ch.16 user area), FamilyInferred
  (UNCONFIRMED - e.g. GO->266 vs NOOP->452; the functional-vs-microword
  differential oracle must grade these), Unmapped (routed to the illegal entry
  000453 - the real PROM behavior for undefined codes, but a reconstruction GAP
  for defined-but-unpinned opcodes).
- Macro register homes, PINNED by the context save/restore JMPREL tables at
  010362-010417 / 010422-010447 (slot order P, L, B, R, X#0-3, AM#0-3, AL#0-3,
  S1, ...): **I1-I4 = X#0-3, A1-A4 = AM#0-3, E1-E4 = AL#0-3**.
- Conditional branches: the entry words (000270-000303) do `SET COND,<c>` +
  `PRF,CEOPT/CEOPF` + `JMP 266`; CEOP arms the branch decision (condition
  evaluated against the S1 data-status bits the previous instruction's ST,SAVA
  wrote); the shared word 000266 `JMPMAP PRF,EOP` completes the operation using
  it. Displacements are sign-extended (1 byte even opcode / 2 bytes odd) and
  relative to the branch instruction's START address.
- Main-status conditions COND,ZRO/CRY/SGN/OVFL/SORZ/CNZ read S1 bits Z=5 C=6 S=7
  O=9 (the M-less variants of guide §9.1).
- Raw DSEL 1514B (no Appendix A mnemonic; only at 011400 next to PRF,START) is a
  counted no-op.

### The memory-operand path (milestone 3b)

- W load from memory (`Wn := <mem>`, entry 000002B): the prefetch resolves the
  operand EA and ORB delivers the memory value (read at ALU time; the real 5018
  fetched ahead and W,PMEM waited - equivalent because decode happens after the
  previous instruction's writes).
- W/BY/H store (`Rn =: <dest>`, opcodes 034B-043B + 176020B-023B, entry 000011B
  `ALU,BDIR ORB ORD ORT MEM,WR JMPMAP PRF,EOP SLOW2 W,MEM ST,SAVA`): new
  `MapRow.StoreShape` rows - ORB delivers the source REGISTER, ORD delivers
  nothing, the ORMEM request writes the result at the operand EA (width = the
  OR'ed type's element size) or redirects to the operand register. Fn/Dn stores
  stay unmapped.
- Memory-operand ADD/SUB/AND/OR/XOR ride the SAME entries as the register
  forms - only the ORB delivery differs.
- The plain memory channel (MEM,RDn/WRn at the address-arithmetic output /
  EA1, A,DATA consume) has NO executed real path yet - pinned by synthetic
  words built from the Appendix A encodings (`MemoryOperandMilestoneTests`,
  guide ch.12 idiom `AA+AB AA,EA1 AB,DPARG 4 MEM,RD4` -> `A,DATA`).
- New registers: EA1, EA2, DP2 (the DP1/DP2 stack), MemData (A,DATA source).
  New counters: MemoryReads/MemoryWrites/MemoryRequestsSkipped (C,MEM false),
  AltModRequests, OrMemRegisterRedirects.

## Counted no-ops (trace counters, no behavior)

- External MMS/cache destination group DSEL 1400B-1477B: ICON0/1, DCON0/1,
  ICLCACH/DCLCACH, ITSB/DTSB, IPROCC/DPROCC, ISCFA/DSCFA, ICSEG ...
  (`Registers.DselWrites`). Milestone 5 carved FOUR cells OUT of this group as
  real: D,LL 1460B / D,HL 1461B (the limit registers) and D,ISCRF 1426B /
  D,DSCRF 1446B (the scratch-file write latches).
- Interface/system strobes: D,CSCNT (5015), UNLOCK, raw DSEL 1514B, D,SETLIM
  (1504B - limit checking not modeled), D,ICCLR (1522B - the index counters
  never accumulate). (D,TRAPCLR became REAL in milestone 2 - it clears S2;
  D,MMOD became a REAL latch in milestone 5 - the trap prelude reads it back.)
- External arithmetic unit (EXACT/EXUNIT/EXFUNC): counted; XRES words deliver 0
  UNLESS the result would reach a macro destination (ORD / ORMEM write) - that
  throws since 3b. EXCEPTIONS made REAL in milestone 5: EX,SHL (12B), EX,SHR
  (13B) and EX,UCTF (1B) deliver real results - the context addressing and the
  trap-number extraction consume them (see the milestone-5 section).
- (ALTMOD became REAL in milestone 6b: an ALTMOD request consults MMOD bit 1,
  a plain one bit 0; a set bit selects ALT-mode translation through ADOM -
  see the 6b section. Still counted in `AltModRequests` for tracing.)
- WAIT field (all waits complete instantly - nothing asynchronous exists yet),
  PRF,PCONT / PRF,ISAMP, MVBUS, IADJ, TIM (SLOW1/SLOW2). (ST,SAVA and the other
  PRF codes became REAL in 3a; AACTL/AA/AB and MEMRQ became REAL in 3b.)

## Throws NotImplementedException (with octal field value + CS address)

- ORA/ORB/ORD/ORT when the prefetch has no decoded instruction, and the
  float SOURCE paths (ORA/ORB reading an AM register). (Integer OR paths
  became REAL in 3a; ORMEM/MEMRQ in 3b; BY/HW register DESTINATIONS - §7.4
  zero-fill - and the TYP,F plain-ALU register destination in 3c.)
- ST,SAVF / ST,SAVB (float/BCD status saves - STCTL 2/3 under SAVA).
- ORMEM without MEMRQ (no such Appendix A composite); MEMMV (the move buffer);
  an ORMEM WRITE with a constant operand (illegal store destination - the trap
  path is not modeled); XRES delivering into a macro destination (float ops).
- Address-arithmetic AB index-register sources (AB,IX / scaled / ORAB) and
  AACTL codes other than AA+AB/PASSAA/PASSAB.
- Operand ALT/DESC prefixes and :D constants (0xCC), and PRF codes
  FOPC/FADC/FARG/FOPR/ACONT/WFIN.
- SEQ codes JMPCAR (CAR as absolute address), HBRET, JMPWA, and unknown codes.
  (JMPREL became REAL in milestone 2; JMPMAP/JSRMAP in 3a - they throw only when
  no valid map output exists, i.e. prefetch not started or cleared.)
- W,IO with no `ITagOutSink` attached.
- TAG-OUT values with bit 3 set (non-ND-100 units) in `Nd3022Model`.
- ALU arithmetic codes 1-5, 7-8, 10-13B, 15-16B. (CRY,STAT became REAL in 3c.)
- COND codes other than the implemented set (main-status ZRO/CRY/SGN/OVFL/SORZ/CNZ
  became REAL in 3a; the float/BCD/PARITY/DATOP/CONOP/PDONE/ENTER group still
  throws).

## INFERRED (documented, not doc-settled - flag loudly if contradicted)

1. **A,XD,SARG sign-extends** the 16-bit short argument to 32 bits. Pinned by
   000640B `AD#37 := SARG 177777B` which the guide (ch. 2) documents as INTEGER -1:
   only sign extension gives 0xFFFFFFFF in both halves.
2. **D,AD#n writes BOTH 64-bit register halves** with the 32-bit result. Pinned by
   the same init path: AD#5 := FZRO must give float 0.0 (all-zero 64 bits) and
   AD#37 the 64-bit -1.
3. **COND,TRAP = TRAPONOFF != 0 AND S2 != 0.** NEC-01 §3.17.3 defines the S2 bits
   (5 activate, 6 terminate, 10 power fail); guide ch. 13 says only activate/
   terminate leave IDLE. The exact TE trap-enable masking is NOT settled and not
   modeled; with S2 = 0 (the milestone case) the value is false regardless.
4. **XRES delivers 0** while the external unit is a no-op (the real unit would
   deliver shift results; the affected registers are cache-configuration values).
5. **JMPREL target = current address + 1 + CAR** (milestone 2). Triple-pinned: the
   MICFU dispatch loads CAR := MICFU (007632) and JMPRELs at 007635 with CSA = 0
   into the table the integration doc §8 places at 007636+fn ("verified three
   independent ways" - 007636 IS 007635+1); fn 1 must land on 007637 (JMP 011430,
   the version answer SINTRAN's post-load verify checks); the idiom repeats at
   010360/010361.
6. **D,TRAPCLR clears the S2 pending-trap bits** (milestone 2). Pinned by 007574
   (right after the TAG 5 reset-activate; deep dive: "TRAPCLR (drop S2 bit 5)") -
   without it the IDLE loop re-dispatches the same activate forever. Whether the
   hardware clears ALL S2 bits or only the serviced one is NOT doc-settled; all are
   cleared here.
7. **Logic-function results are width-masked by TYP** like arithmetic ones
   (milestone 2). Pinned by the MICFU extract 007632 (`CAR := SARG 177777 AND
   AM#20, TYP,HW`): AM#20's MOST half holds a stale IODIN link half, and only a
   halfword-masked result makes CAR a valid dispatch displacement. A,XD,SARG stays
   sign-extended to 32 bits regardless of TYP (the milestone-1 pin from 000640).
8. **IODIN half-preservation** (milestone 2): a read strobe latches only the
   TAG-selected 16-bit half, keeping the other. Pinned both ways: the 32-bit
   assemblies (subs 007543/007552, MOST first) and the deliberate stale-MOST reads
   the microcode masks with TYP,HW (007617/007620/007632).
9. **MAR auto-increments on DMA (TAG 6/7)** (milestone 2). Pinned by the
   back-to-back header reads 007624/007625/007630/007631 landing SENDE/X5CPU/X5ACT/
   MICFU on consecutive words, and the fn-1 version write hitting HW 7 straight
   after the MICFU read. Register accesses (TAG 0-5) leave MAR alone.
10. **ORB register-mode operands deliver the VALUE, not a select code**
    (milestone 3a). The guide routes general operands to the B bus, but BSEL has
    no Appendix A code for the X registers, so HOW a register-mode operand
    physically reaches B is not doc-settled. `Prefetch500.ReadOperandB` reads the
    live register at ALU time - semantically identical for everything executed.
11. **ST,SAVA clears the whole S1 data-status group** before setting Z/C/S/O from
    the micro flags (ND-05.009.4: "all data status bits not mentioned are reset" -
    per instruction; that the SAVA hardware does the group clear is INFERRED).
    3c UPDATE: **ST,SAVAC is now REAL and oracle-pinned** (STCTL=1 under SAVA,
    Appendix A row 705 "SAVE COMPARE STATUS"): Z = MZro, C = MCry (no-borrow),
    S = MSgn XOR MOvfl (the true-comparison sign - matches the functional Comp
    and the ND5000 ST,SAVC adjudication), O reset. The disassembler prints the
    overlap as "K,ONE ... ST,SAVA" - that K,ONE token is the SAVAC selection,
    NOT a K write. SAVF/SAVB (STCTL 2/3) throw until the external unit's
    status exists.
12. **PRF,CEOPT/CEOPF arm, PRF,EOP completes** (milestone 3a). Pinned by the
    branch entries themselves: 000270+ carry `SET COND,<c> PRF,CEOPT JMP 266` and
    000266 carries the actual `JMPMAP PRF,EOP` - if CEOP itself completed the
    operation, 266's EOP would advance twice. The condition is evaluated at the
    CEOP word against the selection its own SET latched (guide ch.11 "enable
    prefetch branch if condition is true").
13. **PRF,START fetches from DP** (milestone 3a said "P"; RESOLVED to DP by
    milestone 8). The dispatch sequence loads DP := P at 011377 and starts the
    prefetch at 011400 - indistinguishable there; but the RET tail (002545
    `DP := L, PRF,CLEAR` -> 002546 `PRF,START`) and the CALL redirect (002344
    `DP := target, PRF,CLEAR` -> 002345 `PRF,START`) load ONLY DP, never P -
    the fetch source must be DP. Decode still sets P to the instruction start.
    Raw DSEL 1514B on the 011400 word is an unnamed strobe - counted no-op.
14. **The dispatch map itself is a graded reconstruction** (milestone 3a). The
    5004 map PROM is not preserved; `DispatchMap500` carries an evidence grade
    per row (see the map doc). Family-inferred rows (GO->266 vs NOOP->452, the
    divide-type splits, ...) are UNCONFIRMED until the differential oracle grades
    them; a wrong entry will surface as a semantic mismatch against the
    functional CpuND500.
16. **The STORE shape's OR-logic routing** (milestone 3b). The store entry
    000011B is `ALU,BDIR ORB ORD ... MEM,WR`: only the B bus reaches the result
    bus and thence memory, so for a store ORB MUST deliver the source REGISTER
    (guide ch.4's "general operand -> B" rule describes source operands; a
    store's general operand is the destination). ORD delivers NOTHING for a
    store ("select register destination (IF ANY)" - a store has none). Both
    INFERRED from the word shape; the differential oracle corpus (15 store
    cases) matches the functional CPU on values, flags and memory bytes.
17. **ORMEM suppresses the physical request for non-memory operands**
    (milestone 3b). A store to a register-mode operand (`W1 =: W2`) redirects
    to the operand register (manual ch.10.4: "same effect as a load destination
    register", BY/H zero-fill via the ALU width mask); a read with a
    register/constant operand has nothing to fetch. Nothing else can make the
    register-destination store legal through the same microword.
18. **The prefetch leaves a memory operand's EA in EA1** (milestone 3b).
    Pinned by the read-modify-write entries (e.g. memory INCR 000154B:
    `... ORMEM=1 MEMWR=1 ... PASSAA AA,EA1` - re-driving EA1 as the write
    address only hits the operand if the prefetch put it there). EA2 (the
    prefetch's own calculation register per guide ch.12) is left alone until a
    path pins its value.
19. **Memory-operand values are read at ALU time, EAs resolved at decode**
    (milestone 3b modeling shortcut). The real 5018 fetches ahead and W,PMEM
    waits; because decode happens after the previous instruction's writes, the
    collapsed model is exact for everything executed. Indirection pointer cells
    are read at decode.
20. **Plain-MEMRQ address = the same-word address-arithmetic output, else the
    EA1 latch** (milestone 3b). Guide ch.12: "the address arithmetic activate
    will cause address latch to be sent to the cache and the memory system when
    it is required"; NADL (which would suppress the latch) shares bit 89 with
    C,MEM and is not modeled. No executed real path uses the plain channel yet -
    pinned by synthetic-word tests only.
21. **TAG 5 (reset activate) does NOT drop the 3022 lock.** The carve says 5ILOCK
    is dropped only by UNLOCK or the ND-100 itself, and the mailbox exit has NO
    UNLOCK yet must leave the interface locked. NOTE: the production
    `NDBusND500IF.ProcessTagOut` clears InterfaceLocked on TAG 5 - that CONTRADICTS
    the 2026-08-11 carve (flagged in the milestone-2 report; that file was not
    touched).
22. **ORD on an operand-is-destination instruction writes the REGISTER-MODE
    operand and nothing else** (milestone 3c, `MapRow.OperandDest`). The
    STZ/SET1/INCR/DECR entries (000142/147/154/160) carry BOTH ORD and the
    ORMEM write; guide ch.4's "select register destination (IF ANY)" is read
    as: register-mode operand -> ORD writes it (the ORMEM redirect writes the
    same masked value - harmless double delivery), memory operand -> ORD
    delivers nothing (the ORMEM request is the write). Oracle-confirmed for
    all four families, register and memory operands.
23. **BY/H ORD register writes zero-fill through the ALU width mask**
    (milestone 3c). ND-05.009.4 §7.4 ("the upper part of the register is zero
    filled") + the same rule per instruction chapter; the ALU result is
    already TYP-masked, so the full 32-bit write IS the zero-fill.
    Oracle-confirmed (BY/H load/add/sub/logical/NEG/INV vs the functional
    zero-fill helpers).
24. **A TYP,F ORD destination is the 32-bit float register AM#n** (milestone
    3c). Only reachable through plain-ALU results today (Fn CLR entry 000140B
    `ALU,FZRO ORD TYP,F`); external-unit float results still throw at the
    XRES guard. Oracle-confirmed for Fn CLR (A-register cleared, Z=1).

## The verified milestone-1 execution trace

0 -> 630 (JMPNS 632, push 631) -> 632 (AL#16:=0, JMPNS 623) -> 623 (ICSEG, POPRET)
-> 633-640 (the four constants: AM#4:=C0400000 float -1.0, AL#4:=0, AD#5:=0 float
0.0, AM#6:=40400000 float +1.0, AL#6:=0, AD#37:=FFFFFFFF/FFFFFFFF integer -1)
-> 641-642 (ICON0/DCON0 := 14B) -> 643 (TE:=400B, call 7765: AL#22:=370B)
-> 644 (ICON1, call 7764) -> 645 (DCON1, call 7766: MMOD:=0)
-> 646 (AM#20 := sign-ext 147717B, call cache init 10312)
-> 10312-10317, 10322-10327 (cache partition mask AND-chain, ICLCACH strobe on the
   partitions-present branch, external shifts deliver 0, DSTS1/ISTS1 polls read idle,
   POPRET)
-> 647-652 (DPROCC/IPROCC := 0, DTSB/ITSB strobes, call TSB init 10346)
-> 10346-10357 (PROCC clears, ICINHLU/DCINHLU := 20B, LC:=7, DSCFA:=7, the 8-pass
   DSCRF F,REP/LCDECR scratch clear, ICINHLL/DCINHLL polls read idle, POPRET)
-> 653-657 (AM#30 := -1, S2 := S2 ANDCB AM#30 = 0, S1 := 0, XST1 := 0, POPRET to 631)
-> 631 -> 7565-7567 (AL#10:=1, AM#10:=0, TE:=0, JMP 11014)
-> **IDLE: 11014 (TRAPONOFF:=1, SET COND,TRAP) <-> 11015 (C,SEQ false -> F,JMP 11014)**
   spinning forever with S2 = 0. 61 ticks from address 0 to the first IDLE word.
   MILESTONE-5 UPDATE: **63 ticks** - the EX,SHR cache-config value is now real
   (0xCFCF instead of 0), so the D-cache partition test at 010316/010317 takes
   the partitions-present branch and the D-cache clear strobes 010320/010321
   execute, exactly like their I-side twins always did.

All addresses octal. Setting S2 bit 5 makes 11015-11017 dispatch to the activate
handler entry 7570 (test-pinned); continuing past there is milestone 2:

## The verified milestone-2 MAILBOX-PATH trace (one 3RMICV message)

From the IDLE spin with S2 bit 5 set and the 3022 MAR pointing at a staged message
(link -1, N5STA 1, MICFU 1): **155 ticks, 69 distinct words, 39 TAG-OUT strobes**,
then back to the 011014/011015 spin (`Mailbox_Trace_Summary` prints the full list).

Address ranges executed (octal): 7540-7554 + 7564 (the interface access library:
MAR write, DMA read/write, MAR read, the W,IO strobe word), 7570-7575 (activate
handler), 7607-7617, 7620-7635 + 7772 (finished-set sub, marker sub, header fetch,
status filter, MICFU extract/bounds/dispatch), 7637 + 7777 (fn-1 version answer via
LARG 24563B), 11014-11017 (IDLE dispatch out), 11405-11432 (queue walk, shared
answer block, queue-empty exit).

The strobe sequence, matching the carved oracle in order:

1. TAG 2 read STATUS, TAG 3 write STATUS (busy OR'd in - lock bit preserved),
   **THEN** TAG 5 reset-activate (007570-007573); D,TRAPCLR drops S2.
2. TAG 0 + 200B read MAR (message address, LS then MS; 007552-007554).
3. TAG 201B/1 write MAR := base; TAG 206B + 6 DMA-read the 32-bit link (MOST
   first); TAG 6 read N5STA; filter accepts 1/2 (007617-007621).
4. TAG 201B/1 MAR := base+2; TAG 7 DMA-write N5STA := 2 (007623).
5. TAG 6 reads SENDE, X5CPU; **X5CPU is DMA-written to ND-100 word 0** via MAR:=0
   (007626 / sub 7612 - same sub the queue-empty marker uses); TAG 6 reads X5ACT,
   MICFU (MAR parked at base+7).
6. JMPREL to 7636+1 -> 7637 -> 11430: TAG 7 DMA-writes the version 24563B into
   message HW 7 (the MAR auto-increment put it there).
7. Answer block 11405+: MAR := base+2, TAG 7 write N5STA := 3; TAG 2/OR bit 3/TAG 3
   set finished (busy still up) - once for the message.
8. Link re-read at base -> -1 -> queue-empty 11421+: TAG 7 writes 177777 to word 0
   (MAR:=0); TAG 2/3 write STATUS with busy CLEARED; a SECOND TAG 2/3 pair sets
   finished again; **no UNLOCK anywhere**; 11427 clears the in-progress flag
   (AL#10 bit 1) and jumps to IDLE.

An undefined MICFU (36B -> table entry 7674 -> JMP 7740) answers N5STA := 4 through
the same block with no data write (test-pinned).

## The verified milestone-3a MACRO-DISPATCH trace

From IDLE, P and the macro registers staged directly, MPC set to the real dispatch
sequence (the taken-3START exit path idiom, context load shortcut). All addresses
octal, program bytes hex:

- **Dispatch preamble = 3 ticks**: 011377 (DP := P, PRF,ISAMP) -> 011400 (raw DSEL
  1514 strobe, PRF,START decodes the first instruction, P stays at its start) ->
  011401 (JMPMAP PRF,PCONT -> the map entry).
- **W register ADD = 1 tick** (entry 000047, the whole instruction in one
  microword): `55 D0` = "W2 + W1" reads X#1/X#0 via ORA/ORB, writes X#1 via ORD,
  saves Z/C/S/O to S1 via ST,SAVA, and its own `JMPMAP PRF,EOP` dispatches the
  next instruction. `54 02` = "W1 + 2" exercises the sign-extended short-constant
  operand through the same entry.
- **Conditional branch = 2 ticks**: `C4 06` (if=go +6) enters 000270 (SET COND,ZRO
  + PRF,CEOPT arms the branch from the S1 Z bit the previous ADD saved, JMP 266),
  then 000266 (JMPMAP PRF,EOP) completes: taken -> P = branch start + 6, the
  TARGET instruction's entry is dispatched; not taken -> fall-through. Test-pinned
  both ways (taken executes the target ADD only; not-taken executes the
  fall-through ADD only).
- **Register move = 1 tick** (entry 000002): `0D D2` = "W2 := W3" through ALU,BDIR
  ORB ORD ORT.
- **Termination**: an unmapped opcode dispatches to the REAL illegal entry 000453
  (`ALU,OR A,XD,S2 B,BM#1 D,S2 REP SLOW1`) - S2 bit 1 set, REP spin, test-pinned.

Taken-branch program trace: **7 ticks, 6 distinct words**
(011377 011400 011401, 000047 x2, 000270, 000266), 3 macro instructions completed.

## Milestone 3b part A - the verified MEMORY-OPERAND traces

Every memory-operand instruction is still ONE microword (the entry does the
whole operation; the prefetch resolved the EA at decode):

- `W2 := B.4:B` (entry 000002B, 1 tick): ORB delivers mem32[B+4]; EA1 = B+4.
- `W1 =: B.8:B` (entry 000011B, 1 tick): MEM,WR stores the register at B+8
  big-endian, ST,SAVA saves Z/S (C/O cleared - logic op).
- `W1 + B.4:B` (entry 000047B, 1 tick): the same add entry as the register
  form; memory operand delivered on B.
- `W1 =: W2` (entry 000011B, 1 tick): ORMEM register redirect, NO memory
  access.
- Addressing-mode spread test-pinned: record short, record :H, absolute,
  pre-indexed, local post-indexed (scale 4), local indirect.
- The plain channel (synthetic words): `AA+AB AA,EA1 AB,DPARG 4 MEM,RD4` ->
  `ALU,ADIR A,DATA D,AM#20 W,PMEM` reads mem32[EA1+4] into AM#20 with
  EA1/EA2 latched and DP pushed; PASSAA + MEM,WR4 writes at EA1; EA1INH holds
  EA1 while EA2 latches; C,MEM skips the request when the selected condition
  is false.

## Milestone 3b part B - the FIRST differential-oracle run

Harness: `tests\OracleRunner.cs` (mirrors the ND5000 package's
`MacroInstructionOracle`): the microword engine boots the REAL init path to
IDLE, is seeded, enters the real dispatch sequence 011377-011401 and ticks
until PRF,EOP retires exactly ONE instruction; the functional CpuND500
(Emulated.HW - the answer key) runs the SAME bytes from the SAME seeded
registers/flags/memory via ExecuteOneClockCycle until the cycle count drains.
Compared: P (the decode-at-EOP model lands P exactly on the functional PC -
no prefetch offset, unlike the ND5000 oracle), L, B, R, W1-4 (X#0-3),
A1-4 (AM#0-3), E1-4 (AL#0-3), the S1 flags Z/C/S/O, and any checked memory
cells. UNSUPPORTED = the engine threw NotImplementedException (coverage data).

**Tally of the first corpus run (2026-08-11, zero DIVERGE asserted per family):**

| family | match | diverge | unsupported |
|---|---|---|---|
| W+ register | 20 | 0 | 0 |
| W+ constants (short + :B/:H/:W) | 34 | 0 | 0 |
| W+ memory (11 addressing modes x 2 values) | 22 | 0 | 0 |
| W- register/mem/const | 10 | 0 | 0 |
| W logical AND/OR/XOR/INV (+mem) | 22 | 0 | 0 |
| W:= load (reg/const/mem) | 18 | 0 | 0 |
| =: store W/BY/H (mem checked) + reg redirect | 15 | 0 | 0 |
| if..go (10 pairs, taken/not/backward/:H) | 40 | 0 | 0 |
| go:B/:H/:W + noop (FamilyInferred rows) | 5 | 0 | 0 |
| unsupported probes (BY+ / BY:= / F+) | 0 | 0 | 3 |
| **total** | **186** | **0** | **3** |

The two K-flag branches (ifkgo/if-kgo) are deferred - the micro K flag's
S1-bit-8 home is not pinned yet.

**Oracle findings (all adjudicated):**

1. **Engine bug (fixed):** :B/:H data-part CONSTANTS are SIGN-EXTENDED to the
   instruction's data type (ND-05.009.4 Table 13; functional
   SignExtendConstant) - 3a had them unsigned. Caught by `W2 + 0xFF:B`.
2. **Engine bug (fixed):** data-part SIZE CODE 3 = 4 bytes - the decoder read
   every :W displacement as 3 bytes and shifted P. Caught by `W1 + local:W`.
3. **Functional-CPU discrepancy (documented, NOT changed from here):** the
   functional `SetStatusZS` PRESERVES C/O where the microcode's ST,SAVA on
   load/move/store/logical CLEARS them (all four micro flags are saved and a
   74181 logic function yields MCry=MOvfl=0; ND-05.009.4: "all data status
   bits not mentioned are reset"). The microcode is the authority. Pinned by
   `StatusClear_KnownFunctionalCpuDiscrepancy_Probe` (goes red the day the
   functional CPU is fixed, so the corpus can lift its C=O=0 seeding for
   non-arithmetic families).
4. **Grading limit:** the `go`/`noop` FamilyInferred rows point at the two
   IDENTICAL bare `JMPMAP PRF,EOP SLOW2` words 000266B/000452B - the oracle
   confirms the SEMANTICS but cannot tell which word each opcode maps to.

Suite after 3b: 62/62 green (30 milestone-1 + 3 milestone-2 + 7 milestone-3a in
`MacroInstructionMilestoneTests.cs` + 11 milestone-3b part A in
`MemoryOperandMilestoneTests.cs` + 11 oracle tests in
`DifferentialOracleTests.cs`).

## Milestone 3c - the WIDENED oracle + the golden-vector sweep (2026-08-11)

**Live-vs-live oracle corpus** (`DifferentialOracleWideningTests.cs`, zero
DIVERGE asserted per family; adds to the 3b table above):

| family | match | diverge | unsupported |
|---|---|---|---|
| BY/H := load (reg/mem/const, §7.4 zero-fill) | 20 | 0 | 0 |
| BY/H +/- (reg/mem, width flag edges) | 22 | 0 | 0 |
| BY/H AND/OR/XOR (+mem) + BY/H INV | 20 | 0 | 0 |
| COMP BY/W/H (SAVAC: S=sign^ovf, C=no-borrow) | 14 | 0 | 0 |
| TEST BY/H/W (vs 0 through AL#37 = -1) | 13 | 0 | 0 |
| NEG BY/H/W (scratch AM#20 + 001142B) | 17 | 0 | 0 |
| ABS BY/H/W (conditional ALU 001147B) | 18 | 0 | 0 |
| ADDC/SUBC (CRY,STAT, both C polarities) | 29 | 0 | 0 |
| INVC (CRY,STAT through 001146B) | 9 | 0 | 0 |
| CLR int + Fn CLR (TYP,F register dest) | 8 | 0 | 0 |
| STZ/SET1 (OperandDest, memory checked) | 8 | 0 | 0 |
| INCR/DECR (OperandDest RMW, relabeled opcodes) | 24 | 0 | 0 |
| **3c subtotal** | **202** | **0** | **0** |

Combined with the 3b families (unchanged at 186 match; the 3b unsupported
probes were replaced by ALT/:D/float probes after the BY paths became real):
**388 live-oracle matches, 0 diverges, 3 deliberate unsupported probes.**

**Golden-vector sweep** (`GoldenVectorSweepTests.cs`): the ~28k
functional-generated vectors (`Emulated.Tests.ND500\TestData\JsonTests\
Comprehensive`, expected-after state carried IN the vectors) replayed through
the real microcode on a single booted engine. Baseline 2026-08-11:
**match=4048, diverge=144, unsupported=24007** (of 28199). Every executing
file is gated to ZERO diverge except the four adjudicated STALE-GOLDEN files
(see finding 4) which are gated to EXACTLY 36 each.

**3c findings (all adjudicated):**

1. **ST,SAVAC pinned** (was INFERRED item 11's open nuance): STCTL=1 under
   SAVA = save COMPARE status - S = MSgn XOR MOvfl, C = no-borrow carry, O
   reset. The COMP overflow pairs (0x80000000 vs 1 etc.) match the functional
   `signBit ^ overflow` exactly.
2. **Functional-CPU bugs (documented + probe-pinned, NOT fixed from here -
   the microcode is the authority):**
   - `Invc` adds `(~value) + carry` in 32-bit uint space - the wrap loses the
     carry-out (INVC of 0 with C=1 must set C).
     Probe: `Invc_WrapCarry_KnownFunctionalCpuDiscrepancy_Probe`.
   - `Add`/`Subtract`/`Neg` derive BY/H carry / zero / min-negative tests from
     the FULL 32-bit register content instead of the typed width (hidden in
     correct programs by the §7.4 zero-fill; exposed by W-typed garbage above
     a BY/H operand). Probe: `ByHArithWidthCarry_KnownFunctionalCpuDiscrepancy_Probe`.
   - `Abs` keeps a positive BY/H value's upper register part and computes Z at
     word width - the manual (10.15) demands the upper-part clear.
     Probe: `ByHAbsUpperClear_KnownFunctionalCpuDiscrepancy_Probe`.
   - (3b, still open) `SetStatusZS` preserves C/O where ST,SAVA clears them -
     `StatusClear_KnownFunctionalCpuDiscrepancy_Probe`. The same preserve-
     vs-reset class also covers O on COMP (functional preserves, SAVAC resets)
     - the corpus seeds O=0 there.
3. **Map corrections (doc updated in place):** INCR opcodes relabeled -
   BY INCR = 176212B, H = 116B, W = 117B (the doc's "116,117,120 = BY/H/W" was
   wrong; 120B is F INCR -> 000155B, and 176213B is D INCR -> 000156B).
   BY/H DECR pinned at 176214B/176215B. GO/NOOP + INCR/DECR rows upgraded to
   the new `MapGrade.OracleVerified` (GO/NOOP semantics only - the 266/452
   entry pick stays unobservable).
4. **Stale goldens:** the four unsigned-carry branch files
   (BRANCH_ifgtgt=go / ifgtgtgo / ifltlt=go / ifltltgo, 36 vectors each)
   record x86-style borrow polarity (if>>go TAKEN with C=0). Today's
   functional CPU and the real microcode AGREE against them (the live oracle
   runs all four pairs both polarities, zero diverge) - the goldens predate
   the functional branch-polarity fix. Not regenerated from this package (the
   corpus is shared with the ND5000 sweep and nd500x conformance); the sweep
   gates them to exactly 36 diverges each so a regen forces a re-baseline.

The K-flag branches (ifkgo/if-kgo) remain deferred: the micro K flag's
S1-bit-8 home is still unpinned (the golden ifkgo file matches trivially -
every vector seeds st=0, so K=false on both sides and nothing observes a
taken path).

Suite: **79/79 green** (the 62 above + 16 in
`DifferentialOracleWideningTests.cs` - 12 family corpora + 4 discrepancy
probes - + the golden-vector sweep gate in `GoldenVectorSweepTests.cs`).

## Milestone 4 - the PRODUCTION 3022 adapter (2026-08-11)

The engine now runs behind the real emulated bus interface. The adapter lives
in the RetroCore tree, NOT in this package (the package stays free of
Emulated.HW dependencies - the acyclic rule the ND5000 package established):

- `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\ND500\CpuND500UCAdapter.cs` -
  implements this package's `ITagOutSink` against the REAL 3022
  (`NDBusND500IF`) registers and its ND-100 memory path, plus an
  `IMicroMemory` backed by the shared MPM RAM (ND-500 byte address 0 = the
  MPM window start, the servicer world's `Nd500AddressBase` convention).
- Attach: `NDBusND500IF.AttachMicrowordCpu(cpu)` - creates the adapter, wires
  `IoSink` + `Memory`, and runs the real init path to IDLE (the 61-tick
  power-on). While attached, the ND-100 activate bypasses the C# servicer
  entirely: the REAL microcode does the busy OR-in, message fetch, answer,
  177777 marker and the two-write exit through TAG-OUT strobes.
- Integration tests:
  `E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests.ND500\nd500if\Nd500UCAdapterTests.cs`
  (8 tests: power-on gate, the full carved 3RMICV order at the IOX register
  level including level-12 + TERM5, unknown-MICFU status 4, no-int-enable
  gating, the 5CLOST CS-load window gate + RETG5 micro-start, MCLR5 restart,
  a macro W-ADD program fetched from the real MPM RAM, and the 3START
  coverage pin).

**Clocking model: SYNCHRONOUS on the IOX thread** - the classic shape (the
live traces show finished visible in RSTA5 right after the activate). The
engine runs only inside ND-100 IOX writes:

- LCON5 activate (bit 2): sets S2 bit 5, ticks the engine OUT of the IDLE
  spin (it is parked INSIDE the RunUntil target range - the first adapter bug),
  then runs until the microprogram is back in IDLE (budget 1M ticks).
  Gated OFF while STATUS bit 9 (5CLOST) is set - SINTRAN's WRTAG helper wraps
  every CS-load TAG strobe in a bare activate with the clock stopped - and
  when MAR = 0 (bare activate, the servicer's rule).
- MCLR5 / CONTROL bit 4 (programmed clear) / RETG5 micro-start: engine reset
  to CS 0 + init path to IDLE. (Whether RETG5 restart resumes or restarts is
  not doc-settled; CS 0 is the only defined entry - INFERRED.)
- There is no run thread: `INd500ProcessCpu` (the octobus lifecycle seam of
  `CpuND5000Adapter`) is deliberately NOT implemented - nothing in the
  classic 3022 world calls it.

**Wired vs stubbed:**

- WIRED: TAG 0/1 (MAR halves), 2/3 (STATUS - a TAG 3 that RAISES the finished
  bit latches the interface's level-12 request, so the R2-8/R2-9 latch/IDENT
  protocol is identical in servicer and microword modes), 4 (CONTROL), 5
  (drops the CONTROL activate bit ONLY - the carve-conformant semantics; the
  legacy `ProcessTagOut` TAG 5 lock-clear stays untouched on the
  SimulatedND500 path and remains flagged as carve-refuted), 6/7 (one-word
  DMA with MAR auto-increment; inside the MPM window it hits the shared RAM,
  outside it takes the interface's DMA fallback - ND-100 word 0, the live
  X5CPU/177777 cell, goes through `DMAWrite`).
- STUBBED: the UNLOCK microorder (DSEL 1555B) stays a counted no-op - it
  lives on the terminate/power-fail microcode paths nothing executes yet; the
  ND-100-side TERM5/UNLC5 strobes drop the lock in practice. The 5015 TAG-IN
  CS-load path is NOT connected to the engine's control store (the engine
  executes its preloaded image). The servicer + SimulatedND500 stay
  constructed but inert while the adapter is attached.

**Engine-coverage pin found during milestone 4:** a 3START (MICFU 23B)
mailbox activate throws `NotImplementedException "ASEL code 660B at CS 7604B
not implemented yet"` - the start path reads an unmodeled XD source before
reaching the context-load tables. RESOLVED BY MILESTONE 5 (below): the whole
start path is real and the integration tests start macro programs through a
real 3START activate.

## Milestone 5 - the REAL 3START, end to end (2026-08-11)

The full process-start cycle executes through the real microcode with no
shortcut: **723 ticks, 351 distinct words, 50 TAG strobes** from the activate
to the post-stop IDLE (`StartPath_Trace_Summary` prints the word list).

### The carved start path (all addresses octal)

- **Dispatch**: MICFU 23B -> table entry 007661 -> `JMP 010201` -> JMPNS
  010206 (AL#10 := 0, clears the in-progress/current-process flags).
- **Limit arm sub 007604-007606** (called from 010207, 011575, 011234,
  012545...): HL := LL (`A,XD,LL` 660B / `D,HL`); SETLIM := 0 with
  `COND,ICRDY SET`; DPROCC := 0 and C,SEQ true -> JMP 007767 (MMOD := 30B,
  POPRET) - false REPs until the instruction channel is ready.
- **Context switch sub 011473-011477**: compare AM#10 (current process) with
  AM#22 (the message's X5CPU **+1** - incremented at 007635); equal -> POPRET
  (registers still live, no reload); else SAVE the old context (011474:
  AM#20 := AM#10 << 10B via **EX,SHL**, JMPNS 010330 - skipped when AM#10 = 0,
  the 010331 POPRET) and LOAD the new one (011477: AM#20 := AM#22 << 10B,
  JMPNS 010337).
- **Context block address** = (X5CPU+1) * 400B + the LARG base constant of sub
  007773. It is 0 in the FILE - and the milestone-10 guess that it is one of the
  loader-patched words is now PROVEN (P6v3/A2, 2026-08-18): ND-60.136.04A
  section 8.10.6.4 says the loader always modifies words after the download, and
  a real SINTRAN CS load rewrites 11 words, leaving 6 different from the file.
  **The live machine runs 007773 := 0x25000** - the process context-block base.
  Any code that hardcodes 0 here addresses the WRONG context block under real
  SINTRAN. It does not bite today only because the engine syncs the patched
  store out of the 5015 rather than loading the file directly.
- **Load driver 010337-010345**: AM#23 := addr (+base via 7773); DP := addr-4;
  `PASSAA` latches EA; LC := 35B; per slot: MEM,RD4 at EA2+4 (EA relatches),
  AM#20 := DATA, JMPNS 010420 (CAR := slot counter + 1, JMPREL into the slot
  table 010422+), slot word POPRETs; LCZ ends the loop. **Slot table
  010423-010457** (cells at ctx + 4*(slot-1)): P (via DP -> 010460 `AD,NPC
  PASSAA` -> 010461 `AD,PC` -> the P register), L (`D,L` 401B), B, R, X#0-3,
  AM#0-3, AL#0-3, S1 (+XST1 at 010463), AL#16, AL#17, AM#7, LL at ctx 120B
  (`D,LL` + 010462 HL := LL), skip (ctx 124B = the HL cell, read and
  discarded on load), AL#7, AM#15, AM#14, skip, skip, AM#11, AL#11 = 35B
  slots. The SAVE table 010362-010417 mirrors it (010373 shows ASEL 0 =
  AM#0; the 010410/010414/010415 words skip cells by bumping EA and the slot
  counter without a POPRET).
- **Post-load 011500-011517**: AM#10 := AM#22 (current process claim); TSB/
  PROCC re-init sub 010346; cache-config sub 010312 (LARG 147717B); DADOM/
  IADOM/DDOMR/IDOMR from AM#14/AM#15; the **scratch-file handshake** 011506 ->
  012341/012350-012355: DSCRF := process number, DSCFA := 7, poll the 650B
  read (`A,XD,DCINHLU/DSCRF` - the Appendix A alias row) until it matches,
  8-pass LC timeout arm; DPROCC/IPROCC := unpacked context flags (EX,SHL
  -20B/-10B unpacking AL#17).
- **TE cells** (011576-011603): AM#26 := ctx[164B], AL#26 := ctx[204B],
  TE := ctx[234B]==0 ? AL#26|AM#26 : AL#26 (C,ALU); then the LL/HL reload
  chain 012544-012557 (LL := ctx[120B], HL := ctx[124B], DPROCC := the DSCRF
  read-back, MMOD := 0, SETLIM re-arm).
- **Re-entry 010202 -> 011370**: AM#37 := -1, PRF,CLEAR, JMPNS 011340 (ICON1/
  DCON1 := 370B, **TRAPONOFF := 1 via 011402**, MMOD bit-5 pulse, S2 := 0);
  S1-bit-4 / terminate re-polls (011371-011376); **011377 DP := P, PRF,ISAMP;
  011400 PRF,START; 011401 JMPMAP PRF,PCONT** - the macro program runs. The
  whole start path carries ZERO D,TAG orders: busy and the interface lock stay
  up, the message stays at status 2.

### The carved stop path (illegal-instruction trap)

- 000453 (`ALU,OR A,XD,S2 B,BM#1 D,S2 REP`) raises S2 bit 1; the armed trap
  system (TRAPONOFF = 1) **forces 000627** (`JMP 011022`) and disarms itself.
- **Sorter 011022-011101**: ICRDY wait; PRF,CLEAR; TRAPINF-steered XST1
  scrubs (TRAPINF reads 0); AL#20 := S2; power-fail / instruction-fault /
  S2-low-bits triage (011044-011061) -> the S2-trap arm 011071-011077:
  AM#37 != 0 -> DP := P -> 010460/010461 (P unchanged) -> AM#21 := P ->
  JMPNS 012057 (**index-counter rollback**: X#n -= INDXC#n, all read 0);
  AM#24 := masked TE, AL#24 := S2 & 1437B.
- **Writer prelude 011232-011270**: TRAPCLR; ICON1/DCON1 scrub; the limit sub
  again; ctx[230B] read (0 -> AL#23 stays 1); ctx[224B] := AM#21 (restart P,
  via the 011542-011544 write sub); ctx[230B] := AL#23; ctx[240B] := P;
  ctx[244B] := TRAPINF<<10B; ctx[250B] := DLADDR; **TRAPN extraction
  011262-011265**: AM#21 := S2&77B -> EX,UCTF DOUBLE -> MS word >> 26B ->
  minus 400B minus 1 = the highest set bit's number; AL#24 := TRAPN + 40B
  (S2 bit 1 -> stop code 41B).
- **Answer-in-place 011271+**: MAR := AM#12+7 (the saved status-word address
  + 7 = message HW 11B); STOPR := 2; restart-P (ctx[224B]) 32-bit to HW
  12B-13B; P (ctx[240B]) to 14B-15B; TRAPN halfword to 16B; the per-trap
  parameter arms 011301-011313 classify 41B as "no fault parameters" ->
  011321; the 011350 status scrub clears the serviced S2 bit through
  **D,BMR/B,BMR** (BMR := 41B, S2 &= ~decoded-bit-1); ctx[230B] cleared via
  the 010203/011542 chain; LL/HL reloaded (012544 chain); TRAPONOFF re-armed
  (011327 -> 011402); 011330 -> 010537: link re-read, AM#37 := -1,
  AL#10 |= 1, **JMP 011405** - the SHARED answer block: N5STA := 3 (AL#25,
  set at 011275), finished (sub 7607), link walk -> queue-empty exit
  (177777 marker, busy clear THEN finished, NO UNLOCK) -> IDLE.

### New microorders implemented (sources cited)

| Microorder | Code | Semantics | Source |
|---|---|---|---|
| A,XD,LL / A,XD,HL | ASEL 660B/661B | read the limit registers | Appendix A rows 432/433 (microcode-500-def.json); 007604/010407/011304/012556 |
| D,LL / D,HL | DSEL 1460B/1461B | write the limit registers (carved out of the ext no-op group) | Appendix A rows 816/817; 010447/010462/012550/012555 |
| D,SETLIM | DSEL 1504B | "SET LIMIT CONDS FOR HL-LL" - counted no-op (no limit model) | Appendix A row 836; 007605/012557 |
| COND,ICRDY | COND 32B | instruction channel ready - always true (synchronous channels) | 007605-007606, 011022-011023, 010554 |
| D,L / D,R / D,B | DSEL 401B/402B/403B | pointer-register destinations | Appendix A rows 257/258/259; load slots 010424-010426 |
| AD,NPC -> AD,PC | ASEL 662B/703B | AA output -> NPC latch -> P | Appendix A rows 434/451; 010460/010461 (P slot), 011074/011076/011104 |
| AD,ILC | ASEL 666B | instruction look-ahead counter - counted no-op | Appendix A row 438; 007556/007562 |
| EX,SHL | EXFUNC 12B + XRES | logical shift of B by the SIGNED sarg (typed-width masked) | token table 002012; 011474/011477/011527 (<<10B ctx addressing), 011510/011514 (unpack) |
| EX,SHR | EXFUNC 13B + XRES | rotate right within the typed width (INFERRED - unobservable) | token 002013; 010313 |
| EX,UCTF | EXFUNC 1B + XRES | MS word of the unsigned->float conversion; format PINNED by the init constants (sign 31, exponent bits 30-22 excess-400B, hidden-leading-bit mantissa: +1.0 = 0x40400000 at 000636) | token 002001; 011262 (TRAPN = exponent - 400B - 1) |
| B,DATA | BSEL 100B | memory DATA-in on the B bus | BSEL chart (BMUX=1 code 0); 012547/012550 |
| A,BMR / B,BMR / D,BMR | 440B / 240B / 1524B | bit-mask register: D loads the bit NUMBER, A/B read the decoded one-hot | Appendix A rows 288/160/852; 011364-011367 (S2 bit clear), 011614/011635 |
| A,XD,MMOD (+ real D,MMOD) | ASEL 704B | memory-modus read-back | Appendix A row 452; 011343/011345 RMW |
| A,XD,TRAPINF | ASEL 706B | 5010 trap information - reads 0 | Appendix A row 454; 011025+ |
| A,XD,DLADDR | ASEL 652B | DMM logical address - reads 0 | Appendix A row 426; 011027/012074 |
| A,XD,LC | ASEL 762B | loop-counter read-back | Appendix A row 498; 012355 |
| A,XD,INDXC#0-3 | ASEL 730B-733B | index counters - read 0 (IADJ never accumulates) | Appendix A rows 472-475; 012057-012066 rollback |
| A,XD,ICINHLU/DCINHLU alias | ASEL 630B/650B | scratch-file read-back = the last ISCRF/DSCRF write | the Appendix A ALIAS rows 408/424 ("... / IMM|DMM SCRATCH F."); 012350-012355 handshake, 012553/012554 |
| D,ISCRF / D,DSCRF | DSEL 1426B/1446B | scratch-file write latches (carved out of the ext group) | Appendix A rows 790/806; 011513/011517/012350 |
| D,ICCLR | DSEL 1522B | index counter clear - counted no-op | Appendix A row 850; 010540/011246/012072 |
| Trap force | - | TRAPONOFF armed + forcing S2 bit -> MPC := 000627, one-shot disarm | 000627 = `JMP 011022`; re-arm sites 011402 (start re-entry + writer tail) + the IDLE head |

Both integration-level start tests (package `StartPathMilestoneTests`, adapter
`MacroProgram_WAdds_FetchedFromMpm_ComputedByRealMicrocode`) assert the carved
protocol: busy before reset-activate, N5STA 2 at fetch, ZERO STATUS writes and
the message parked at 2 for the whole run, the stop record (STOPR 2 at HW 11B,
restart-P/P at 12B-15B, TRAPN 41B at 16B, ctx 224B/240B cells), N5STA 3 at the
stop, finished/marker/busy-clear/finished exit, NO UNLOCK, level 12 at the
stop's finished edge.

### New facts fed back to the carve docs

- **The ND-500 float format is pinned by the microcode itself**: the init
  constants (000633/000636) give +1.0 = 0x40400000 / -1.0 = 0xC0400000 ->
  sign bit 31, 9-bit exponent excess-400B in bits 30-22, hidden-leading-bit
  mantissa in [0.5,1). The sorter's TRAPN extraction only works with exactly
  this layout.
- **The process context block** is 400B bytes at (X5CPU+1)*400B (+ a LARG
  base, 0 here): 35B register slots at +0.. (P,L,B,R,X#0-3,AM#0-3,AL#0-3,S1,
  AL#16,AL#17,AM#7,LL,(HL),AL#7,AM#15,AM#14,-,-,AM#11,AL#11), then LL/HL at
  120B/124B, local-trap-enable mask at 170B, TE cells at 164B/204B/234B, the
  stop record cells at 224B (restart P), 230B (continuation flag), 240B (P),
  244B (TRAPINF<<10B), 250B (DLADDR).
- **The trap-stop answer**: STOPR = 2 at message HW 11B, TRAPN at HW 16B in
  the +40B stop-code convention (S2 bit n -> 40B+n; illegal instruction =
  41B), answered with N5STA 3 through the SAME shared answer block as every
  mailbox answer.
- **X5CPU+1**: the microcode increments the message's X5CPU at 007635 before
  using it - process n lives in context block n+1.

## Milestone-5 INFERRED items (continuing the list)

25. **The trap force**: TRAPONOFF armed + a pending S2 bit outside
    {5 activate, 6 terminate, 10 power fail} forces MPC := 000627B (`JMP
    011022`, the sorter) and DISARMS the trap system (one-shot). The
    exclusion of 5/6/10 keeps the carved IDLE/queue-walk POLL structures
    meaningful; the one-shot is pinned by the explicit re-arms at 011402
    (start re-entry AND writer tail) - without it the sorter would re-force
    on its own pending bit until the 011232 TRAPCLR.
26. **AD,NPC / AD,PC routing**: AD,NPC latches the same-word
    address-arithmetic output, AD,PC transfers the latch into P. Pinned by
    the context-load P slot (010423/010460/010461) - the started program
    fetches from the context P. AD,ILC is a counted no-op (the prefetch
    re-syncs from P).
27. **RETIRED BY MILESTONE 6** (was: scratch-file read-back = the last
    write). The real model is the ADDRESSED 16-slot file with
    post-increment mod 16 on every access (NEC-01 §3.17.8.1): the
    012350-012355 handshake converges as a slot SCAN (the poll walks
    slots until it meets the written one), and the TSB-miss walker
    REQUIRES addressed slots (slot 0 = PROCC image, slot 5 = capability).
    All milestone-5 paths re-verified green on the addressed model.
28. **EX,SHR = rotate within the typed width** ("SHIFT ROTATIONAL"): no
    carved path observes the rotated bits (010313 rotates 0xCFCF by 8 in HW
    width - a fixed point).
29. **BMR truncates to 5 bits at decode**: the sorter loads stop codes
    (40B+bit) and must clear S2 bit (code mod 40B) - only the low 5 bits can
    select it.
30. **TRAPINF and DLADDR read 0**: no hardware micro-trap source or MMU
    fault path exists in the engine; 0 steers the sorter down the plain
    S2-trap arms, the carved path for the modeled trap.
31. **D,SETLIM is a counted no-op**: HL/LL limit CHECKING has no consumer in
    the engine (addressing WAS physical through milestone 5; milestone 6 adds
    translation but still no limit checking).

## Milestone 6 - MEMORY MANAGEMENT: the translation model (written BEFORE coding, 2026-08-11)

This section replaces the milestone-3b "addressing is PHYSICAL" simplification.
It was pinned from the sources FIRST; the engine implements exactly this.

### Sources

- **NEC-01 ND-500 course** §3.17.4-3.17.8 (`E:\Dev\Ronny\NDInsight\Reference-Manuals\500\NEC-01 - ND-500 course.md`
  lines 2821-3115): DSTS0/1/2 + ISTS0/1/2 bit tables, MMOD bits, IMSTS/DMSTS bit
  table, scratch files, IPROCC/DPROCC, DOMR/ADOM/CSEG/ASEG, ITSB/DTSB, the TSB
  hash, IMCNTR/DMCNTR. This is the register-level authority for the 5012/5013
  boards.
- **ND-05.009.4** ch.4 (segments, capabilities, domain information table, PST,
  index pages, TSB principle).
- **The microcode itself** (`CONT-STORE-10611.LISTING.TXT`): the micro-trap
  sorter MM triage 011040-011145, the DATA TSB-miss walker 012067-012207, the
  INSTRUCTION walker 012207-012324, the shared index-page subs 012214-012233,
  the PS/DIT locator sub 012025-012056, the 46B record writer 012425-012450 +
  011300-011316, the limit/PROCC sub 007604-007606, PSTBASE in 007771.
- The SINTRAN-side record carve: `ND500-CPU-DEEP-DIVE-2026-08-10.md` ("Trap
  record is GENERATION-SPECIFIC": classic 46B = LA @17-20, phys seg @21
  (12-bit), composed status halfword @22 = TRAPINF<<8|subtype).

### The classic table formats - READ OFF THE MICROCODE (they differ from ND-05.009.4's general layout AND from the functional CpuND500)

**NEW FACTS (all from the listing, addresses cited):**

1. **PST entries are 16-bit halfwords**: PST entry address = PSTBASE + PSN*2
   (012113 `AL#20 := PSN*2` -> sub 007771 `DP := LARG + AL#20`, then 012114
   `MEM,RD1 MEMNBY=1` = a 2-byte read). Entry format: bits 15-14 = access mode
   (0 = direct, 1 = single index, 2 = double index, 3 = illegal -> fault
   subtype 17B), bits 13-0 = 14-bit physical page number (012116 masks
   37777B; 012117 masks 140000B; mode dispatch 012120-012123 XOR 40000B /
   100000B). A 14-bit page * 2KB = 32MB = the classic 24-bit-halfword
   physical space (NEC-01 §3.17.8: "real address ... divided by 2 ... a
   halfword address", 24 bits).
2. **PSTBASE is the LARG constant of microword 007771** (`DP := LARG + AL#20`,
   POPRET). It is 0 in this image - SINTRAN patches it at CS load (one of the
   loader-patched words). Engine tests therefore place the PST at physical 0.
3. **Index-page entries are 16-bit too**, same shape (page in bits 13-0; the
   single-index read 012231-012232 takes the RAW entry as the TSB page value,
   so bits 15-14 of a last-level entry ride into the TSB - INFERRED to be the
   write-protect/permit bits; not enforced yet).
4. **The segment-relative split is 6+10+11 bits, NOT ND-05.009.4's 7+9+11**:
   double-index level 1 index = LA bits 26-21 (sub 012214: shift -21B=-17...
   correction: SARG 177753B = -21 decimal, mask 77B = 6 bits), level 2 /
   single-index index = LA bits 20-11 (sub 012224: shift -11, mask 1777B = 10
   bits). 16-bit entries pack 1024 per 2KB page, hence the 10-bit second
   level. Segment = LA bits 31-27 (012075: shift -27).
5. **The capability is read at DIT + 100B(data)/0(program) + seg*2** (012105
   `seg*2`; 012107 `DP := DIT + seg*2 + BM#6` where BM#6 = 64 = the data
   capability table offset - ND-05.009.4 Table 6 conforms). **The physical
   segment number is 12 bits** in the classic walker: cap & 7777B (012112),
   and the 46B record masks the same 7777B (011315).
6. **The DIT (domain information table) is found through the PST entry of the
   process segment**: sub 012025 reads PST[PS] (PS = AL#17 low halfword * 2 ->
   007771), direct or single-indexed (double is not allowed for a process
   segment; the sub bound-checks dom*256 against the page/index range with
   fault subtypes 200B/201B/204B/205B), DIT = page*2048 + (dom & 7)*256.
7. **The context AL#17 slot packs the whole MM identity**:
   bits 15-0 = PS (process segment number), bits 23-16 = DPROCC image,
   bits 31-24 = IPROCC image (start path 011507-011517: shifts -16/-8 of
   AL#17>>16, OR'd with the process number, written to D/IPROCC AND to
   scratch-file slot 0 of each side - `DSCFA := 0; DSCRF := value`).
   **Scratch slot 0 = the PROCC restore image**: the walker (012140-012143)
   and the walk/stop tails (012427-012430, 012551-012554) reload
   DPROCC/IPROCC from slot 0.
8. **AM#15 = main domain number home, AM#14 = alternative domain** (walker
   012100-012102: normal mode (DMSTS.PAMT=1) takes AM#15; ALT mode takes
   AM#14 and re-points DDOMR := AM#14 at 012103; restore 012160
   `DDOMR := AM#15`).
9. **The walk runs with PAGING OFF, not through a bypass**: the walker's first
   act (012074 -> sub 007604-007606) writes `DPROCC := 0` - PON off - so all
   its table reads are plain physical MEM,RDn requests. Before the TSB write
   it restores DPROCC from scratch slot 0 (012143), issues a PROBE read at
   the fault LA (012144-012145: `DP := AM#31; MEM,RD1`) so the MM hardware
   re-presents the address (recomputes the TSB hash index), checks TSEF is
   still up (012146-012150 - "not faulting again" is the error subtype 13B),
   sets PROCC bit 4 (TSB write mode, 012151), and writes `D,DTSB := page`
   (012154) + `D,TSBIND := 1` (012155).
10. **The retry is a full instruction restart**: walk tail -> 012325 -> TE
    reload -> LL/HL reload (012544-012557) -> 012336 -> 011370 -> the
    dispatch sequence 011377-011401 re-decodes at the unchanged P. Index
    counters are rolled back by the 012057 sub (X#n -= INDXC#n; all zero in
    this engine).
11. **The 46B page-fault record** (fault arms 012375-012381 -> 012421-012450 ->
    011300-011316): subtype OR'd into AM#27 (0 = zero PST entry, 1 = zero
    first-level index entry, 2 = zero second-level entry, 4 = beyond direct
    segment, 5 = beyond single-index segment, 17B = illegal mode 3;
    +100B variants = the instruction side; 200B/201B/204B/205B = the PS walk;
    22B = ZERO CAPABILITY which goes to the 011146 arm instead - protect
    violation class, NOT 46B), AL#35 := the DSCRF slot-5 read-back (= the
    capability; the PS-walk faults put PS there instead, 012054-012056),
    TRAPN := 46B (012431), record = LA(AM#31) 32-bit @ HW 17-20, AL#35&7777B
    @ 21, AM#27 @ 22 where AM#27 = (TRAPINF & 0xFF) << 8 | subtypes (sorter
    011041-011042). Answered through the SAME shared answer block.
12. **The TSB is re-initialized on the start path** (sub 010346, called from
    011501): `ICINHLU/DCINHLU := 20B` = the IMCNTR/DMCNTR clear strobe
    (NEC-01 §3.17.8.6 bit 4 "Clear"), which also UNLOCKS the MM status.

### The hardware model the engine implements (`src\Mms.cs`)

Per side (IMM instruction / DMM data), an `MmsChannel`:

- **PROCC** (8-bit): bits 0-2 process number, 3 = PON (paging on), 4 = TSB
  write mode, 5 = HX8 (TSB part select), 6 = FAS2 (sequential TSB enable),
  7 = SWP. [NEC-01 §3.17.8.8]
- **DOMR/ADOM** (8-bit), **CSEG/ASEG** (8-bit). [§3.17.8.9-12]
- **Scratch file**: 16 x 16-bit, addressed by the 4-bit SCFA, **post-increment
  mod 16 on EVERY access** (read via the A,XD,ICINHLU/DCINHLU alias row,
  write via D,ISCRF/DSCRF) - NEC-01 §3.17.8.1 verbatim. This UPGRADES the
  milestone-5 write-through-latch model (INFERRED item 27): the addressed
  file explains the start-path handshake as a SCAN (the poll loop
  012351-012354 walks slots 7,8,... until it meets the value written at the
  slot the clear loop parked SCFA on) and is REQUIRED by the walker (slot 5
  = capability at 012114/012422, slot 0 = PROCC image at 012140-012143).
- **STS** (IMSTS/DMSTS) composed at fault time per NEC-01 §3.17.8.2: PAMT=bit0
  (1 = normal, 0 = ALT), SMM0=1, SMM1=2, TSEF=6 (TSB fault), NEWS=7, MWTR=8
  (locked; OR of 6,7,9,10,23), ALTPV=9, WRPV=10, PQN=11 (paging on),
  FAS2A=13. Read through the Appendix A ALIAS rows **A,XD,ICINHLL (631B) /
  A,XD,DCINHLL (651B)** - pinned by the sorter (011127/011130 test DMSTS bits
  23/6 through 651B) and the walker head (012073).
- **LADDR** (fault logical address, read 632B/652B), **RADDR** (24-bit real
  halfword address of the last successful translation, 634B/654B).
- **STS0** (ISTS0 623B / DSTS0 643B): bit 4 mirrors TSEF ("TSB-fault",
  NEC-01 §3.17.4.1) - the sorter's first MM test (011126/011133).
- **TSB**: 2 parts (HX8) x 256 hashed entries (the sequential section is NOT
  modeled - FAS2 off in every executed scenario; FAS2A reads 0). Entry =
  {valid, tag, page14, permit bits}. Tag = process(3) | domain(8) |
  effective-segment(5) | LA bits 26-11 (16). Effective segment = LA bits
  31-27, or CSEG bits 4-0 when they are zero (NEC-01 §3.17.8.13's SEG4-0
  substitution - which is WHY the walker writes DCSEG before the TSB write).
  The hash is an XOR fold of the NEC-01 §3.17.8.13 A/B/C/D rows; the printed
  table is OCR-garbled, so the exact bit spread is INFERRED - behaviorally
  invisible because the engine uses the SAME function to fill and to look up.
- **Fault/lock behavior**: a PON=1 lookup miss latches LADDR + STS
  (TSEF/MWTR/...), raises the S2 failure bit (bit 9 data / bit 8 instruction,
  NEC-01 §3.17.3) and completes WITHOUT any physical access. While LOCKED
  (MWTR set), a PON=1 request only RE-PRESENTS the address (recomputes the
  TSB index for the coming D,xTSB write) - no new S2 edge, no memory access
  (the walker's probe 012145 discards the data). UNLOCK on: D,ITSB/D,DTSB
  write, the MCNTR bit-4 TSB clear (D,ICINHLU/DCINHLU value 20B), or engine
  reset - "Locked bits are unlocked when the memory management is turned
  off, or when the TSB is written into" (NEC-01 §3.17.8.2); PROCC/TRAPCLR
  writes do NOT unlock (the walker reads DMSTS at 012073 AFTER 007606's
  DPROCC := 0 and AFTER the 012070 TRAPCLR).
- **TRAPINF** (A,XD,TRAPINF 706B) is COMPUTED from the lock state:
  bit 0 = DMM trap pending, bit 4 = IMM trap pending. Pinned by hand-tracing
  the sorter with the delayed-condition pipeline: a pure data fault
  (S2 bit 9) runs 011044-011055 and needs TRAPINF bit 4 CLEAR at 011055 to
  reach the data arm 011112 -> 011105/011106 -> 011126-011132 -> 012067;
  a pure instruction fault (S2 bit 8) needs bit 4 SET at 011055/011057 to
  reach 011133-011135 -> 012207. Bits 1,2,5,6,7 belong to other micro-trap
  sources and read 0. (INFERRED assignment, execution-pinned by the
  milestone tests reaching the real walkers.)
- **Translation** (PON=1, not locked): TSB hit -> physical = page*2048 +
  (LA & 3777B), RADDR = physical >> 1. Since 6b a hit also checks the
  entry's capability-derived permits: write & no-WPM -> WRPV, ALT-mode &
  no-PAC -> ALTPV (fault latched, locked, S2 raised, NO memory access).
  Accesses that cross a 2KB page boundary translate each page separately.
- **Where translation applies**: instruction fetches (Prefetch500 opcode/
  operand/displacement bytes -> IMM), operand effective-address probes at
  DECODE time (the real 5018 fetched ahead - a fault aborts the decode
  structurally and the armed trap force preempts the dispatched entry
  before it executes), operand value reads/writes (ORB / ORMEM -> DMM),
  indirect-pointer cells at decode (DMM), and plain MEMRQ words (DMM) -
  UNLESS MMOD bit 5 is set, which turns a plain MEMRQ into an
  INSTRUCTION-side presentation at the AD,ILC latch (the I-walker's probe
  idiom 012271-012275; NEC-01 §3.17.5 bit 5 "instruction memory reference
  from micro code"). AD,ILC (666B) latches the same-word AA output for
  this (upgraded from counted no-op).
- **ALTMOD (SUPERSEDED by 6b - now real)**: ALT-mode requests translate
  through ADOM, the walker's ALT arm (012102-012104) is executed and
  test-pinned - see the milestone-6b section. MMOD bits 3/4 (cache inhibits,
  the run-time 30B value) have no behavioral content in an engine without a
  cache model; bit 5 is real (above).

### Milestone-6 INFERRED items (continuing the list)

32. **TRAPINF bit 0 = DMM pending, bit 4 = IMM pending** (see above) - the
    only assignment that steers BOTH sorter MM arms onto their carved
    walkers; the other TRAPINF bits (0-7 exist) belong to unexercised trap
    sources and read 0.
33. **Fault-while-locked does not re-raise S2** - the walker's probe
    (012145) happens with TSEF latched, and the restart re-arms TRAPONOFF
    (011402) BEFORE the S2 clear (011347); a probe-raised S2 bit would
    force the sorter forever. Present-only, no edge.
34. **The TSB write takes tag context from the LAST PRESENTED request**
    (fault or probe): D,xTSB writes {presented tag -> page = value bits
    13-0, permit = value bits 15-14}; D,TSBIND bit 0 sets/clears the
    entry's valid/used indicator (Appendix A "SET AND RESET TSB INDIC";
    the data walker strobes 1 right after the DTSB write, 012155).
35. **The hash function's exact bit spread** (NEC-01 §3.17.8.13's table is
    OCR-garbled): any consistent fold is behaviorally equivalent inside
    this engine (same function fills and looks up); implemented as an XOR
    of the four documented byte groups reconstructed as far as legible.
36. **REFUTED BY MILESTONE 6b** (was: 16-bit last-level index entries carry
    the write-permit in bits 15-14). The bits DO ride into the D,xTSB value
    uninspected (012232 -> 012154), but the classic enforcement home is the
    CAPABILITY's WPM bit, moved into the TSB via the walker's DCSEG write -
    ND-05.020.01 Table 12 states the PRESENT ND-500/1+2 solution verbatim
    ("the microprogram moves the capability WPM bit into the TSB WPM-bit";
    the per-PAGE write-protect bit in the last index page is the LATER
    ND-5000-era extension needing "microprogram changes ... in the ND-500/1
    and ND-500/2"). See items 40-41.
37. **Locked-channel PON accesses deliver 0 and touch nothing** - real
    hardware would deliver stale/garbage data from the locked real-address
    register; nothing consumes the probe's data.
38. **MISTAT (707B) reads 0** (micro status register - only the collision
    arm 012164 tests bit 15); PDONE evaluates true (synchronous prefetch)
    if any path tests it.
39. **DSTS1/DSTS2/ISTS1/ISTS2 keep reading 0** (parity/cache-module status;
    the 44B/51B hardware-fault collector consumes them - out of scope).
    Codes read off the DETAILS decode: ISTS2 = 621B, DSTS2 = 641B (the
    sub-code ordering is 2,1,0,... per the second-column bits - NOT
    sequential; DSTS0 = 643B, DSTS1 = 642B).

### Milestone-6 RESULTS (2026-08-11, all executed)

- **The REAL walk runs end to end**: a translated 3START (data paging on
  through the context AL#17 word) takes ONE TSB miss on the first operand
  probe, the sorter triage runs 011040-011055 -> 011112 -> 011105/011106 ->
  011126-011132 -> 012067 exactly as hand-traced, the walker reads the
  16-bit capability/PST/index tables physically, writes D,DTSB + D,TSBIND,
  restarts, and the instruction completes at the PHYSICAL address. Whole
  cycle: **909 ticks, 99 distinct walker words in 012000-012377**
  (`MmWalk_Trace_Summary`). The second operand on the same page is a TSB
  HIT - no second walk (`TsbMisses == 1` asserted).
- **The 46B page-fault record is byte-exact against the SINTRAN carve**: a
  zero last-level index entry answers STOPR 2, restart-P = P = the faulted
  instruction, TRAPN 46B, **LA @ HW 17-20, physical segment (cap & 7777B) @
  21, composed status @ 22 = TRAPINF<<8 | subtype = 402B** (TRAPINF bit 0 =
  DMM pending; subtype 2 = zero last-level index entry) - closing the loop
  with `CARVE .. TRAP-RECORD-OFFSETS` and the classic record carve.
- **Zero capability is NOT a page fault** (execution-pinned): the 012112
  arm (subtype 22B -> 011146) answers **TRAPN 44B** with the 7-slot
  failure-class record - consistent with SINTRAN's {44B,46B,51B}
  fault-parameter grouping; 45B (PV) is not what the classic microcode
  produces for this case.
- **The differential oracle runs both CPUs under EQUIVALENT MMU configs**
  (same seg-0 page mapping; classic 16-bit tables on the engine vs the
  functional CPU's 32-bit guest PST + shadow capabilities + EnableDataMMU):
  **30 MATCH / 0 DIVERGE / 0 unsupported** across translated loads (abs +
  local), stores (checked at the PHYSICAL address), memory-operand adds
  (flag edges) and INCR read-modify-write - every case includes a real
  TSB-miss walk on the microword side (`DifferentialOracleMmuTests`).
- **The scratch-file upgrade did not disturb milestones 1-5**: all 81
  previous tests stay green unchanged - the start-path handshake converges
  as a slot scan on the addressed model (INFERRED item 27 retired), and the
  adapter suite (Emulated.Tests.ND500, 2136 green) is unaffected because a
  PON-less context keeps every path physical.
- **Deferred honestly** (CLOSED BY MILESTONE 6b except as noted): ~~write-
  protect enforcement~~, ~~ALT-mode requests~~ and ~~instruction-side paging
  scenarios~~ are all real and test-pinned in 6b; still out of scope: the
  sequential TSB (FAS2) and the 44B/51B hardware-fault collector's
  DSTS1/DSTS2 detail values (both read 0; the 44B record's hw 23 composite
  is therefore 0 in every executed scenario).

Suite after milestone 6: **89/89 green** (81 + 4 `MmTranslationMilestoneTests`
+ 4 `DifferentialOracleMmuTests`); Emulated.Tests.ND500: 2136 green / 7
skipped, zero regressions.

## Milestone 6b - WRITE PROTECT, ALT MODE, INSTRUCTION-SIDE PAGING (2026-08-11)

Closes the milestone-6 deferred list. Everything below was pinned from the
sources FIRST; the engine implements exactly this and every path is executed
through the REAL microcode.

### Target 1 - write-protect enforcement (TRAPN 44B = PV)

**Pinned facts (citations):**

1. **The write-permit home is the DATA CAPABILITY's bit 15 (WPM)** -
   ND-05.009.4 Figure 9 (data capability = write-permitted(15) |
   parameter-access(14) | shared(13) | PSN(12-0)); the functional CpuND500
   agrees (DC_WRP = 0x8000). The per-PAGE write-protect bit in the last
   index page is the ND-5000-era extension, NOT in this microcode
   (ND-05.020.01 ch.6 Table 12: present vs modified ND-500/1+2 solutions).
2. **The microprogram moves the WPM into the TSB** - ND-05.020.01 Table 12
   verbatim; the visible vehicle in CONT-STORE-10611 is the walker's DCSEG
   composition **012135-012137**: `AM#32 := cap >> 8` (EX,CTF -8), `DCSEG :=
   340B AND NOT AM#32` - CSEG bits 7-5 = COMPLEMENT of capability bits
   15-13, matching NEC-01 §3.17.8.11 (CSEG bit 7 "0: Write permitted", bit 6
   "0: Parameter access permitted", bit 5 shared) - written right BEFORE the
   D,DTSB at 012154. The engine's TsbWrite composes the entry's permits from
   CSEG at that moment (INFERRED item 40 - the transfer vehicle).
3. **A WRPV is an MM trap WITHOUT TSEF**: DMSTS bit 10 WRPV + bit 8 MWTR
   (NEC-01 §3.17.8.2; MWTR = OR of 6,7,9,10,23), S2 bit 9 "data failure"
   (§3.17.3 - the SAME bit as a TSB miss). The sorter's data MM triage
   distinguishes them: 011126 (DSTS0 bit 4) -> 011127 (DMSTS bit 23) ->
   011130/011131 (DMSTS bit 6 TSEF): TSEF set -> the walker 012067; TSEF
   CLEAR -> **011142** (subtype 10B) -> the **011146 protect-class arm** -
   the SAME arm the walker's zero-capability exit uses (012405, subtype 22B).
4. **The stop code is TRAPN 44B = the architectural PV trap (trap 36)** -
   ND-05.009.4 trap list (33 IIC, 34 IOS, 35 ISE, **36 PV**, 37 THM, 38
   PGF); ND-05.020.01 bit-36 text: "PV ... set by the microprogram when a
   segment without a capability is accessed, or when an ALT or WRITE
   protection is violated". Read off the microcode: the 011146 arm loads
   AL#20 := 20B (bit 4) at 011157/011161 and the writer's TRAPN extraction
   (AM#21 := AL#20 & 77B -> highest-set-bit + 40B) yields 44B. **45B is THM
   (trap handler missing), NOT protect violation** - the old carve note
   claiming 45B = PV was a mislabeled inference; SINTRAN's own {44,46,51}
   fault-parameter grouping and the 5SWAP live measurement (TRAPN 44B ->
   "PROTECT VIOLATION" printed) agree.
5. **The 44B record** (carve CARVE-ANSWER-CLASSIC-TRAPWRITER-S2-CONTROL,
   writer 011331-011337 + tail 011316, collector 011172-011210): hw 17-20 =
   DRADDR & 0xFFFFFF (the LAST SUCCESSFUL translation - NEC-01 §3.17.7 "if
   errors occur, the real address registers are locked"; 0 when nothing
   translated yet), hw 21-22 = DLADDR (the fault LA), hw 23 = DSTS1/DSTS2
   composite (0 - no module errors modeled), hw 24 = DSTS0 (0x10), hw 25-26
   = collect-loop state (0), hw 27-30 = **DMSTS 32-bit** (the WRPV/ALTPV
   evidence SINTRAN reads), hw 31 = composed status = TRAPINF<<8 | subtype
   (10B direct sorter route, 22B zero-cap walker route).

**Executed** (`WriteProtectMilestoneTests`, all through a real 3START): a
load from the read-only page walks + completes; the following store's decode
probe faults WRPV; the sorter runs 011142 -> 011146 -> 011172 -> 011331 and
answers TRAPN 44B with DMSTS = 0xD81 (PAMT|NEWS|MWTR|WRPV|PQN) and composed
status 0x0108 - byte-asserted against the carve, memory untouched at both
addresses. The STORE-FIRST case pins the walk path: miss -> real walk fills
the entry (WPM off via DCSEG) -> restart -> WRPV (TsbMisses=1 AND
ProtectFaults=1) - a write through a read-only entry is never silently
written. A WPM-set capability keeps stores working (regression guard).
**Oracle**: read-only loads = 4/4 MATCH vs the functional CPU
(`Oracle_ReadOnlySegment_LoadsMatch`); the protected store is REFUSED by
BOTH CPUs and BOTH classify PV/44B (functional: DC_WRP check ->
MM_PVWVIOL -> ST trap bit 36; `Oracle_WriteProtect_BothSidesRefuseAndClassifyPV`).

### Target 2 - ALT-mode requests (ALTMOD)

**Pinned facts:**

1. **ALTMOD = "SELECT BIT 1 IN MEMORY MODUS"** (Appendix A token table) =
   "SELECT APT/PTI ACCORDING TO FIRST OPERAND" (guide ch.16); MMOD bit 0 =
   "Alternative address area (default)", bit 1 = "Alternative address area
   selected by AIMMOD" (NEC-01 §3.17.5). Composed rule (INFERRED item 42): a
   plain request's ALT-ness = MMOD bit 0, an ALTMOD word's = MMOD bit 1.
   **No word in CONT-STORE-10611 carries the ALTMOD bit (bit 97) - grep
   verified - and no executed path sets MMOD bits 0-1.**
2. **ALT requests translate under ADOM** (the alternative domain register,
   NEC-01 §3.17.8.10) and a fault records DMSTS.PAMT = 0 (§3.17.8.2 bit 0).
   The walker reads PAMT at 012077/012100 and takes its ALT arm
   **012102-012104**: domain := AM#14, **DDOMR := AM#14** (so its own
   normal-mode probe/TSB-write land on the ALT request's slot - the pinning
   argument for the tag-domain model), capability-select flag BM#17; the
   tail restores DDOMR := AM#15 (012160).
3. **The ALT data capability is read at DIT(alt dom) + 200000B + seg*2 +
   100B** - read off 012104 (BM#17 = bit 15 OR'd into the segment number)
   doubled at 012105 and offset at 012107 (BM#6); execution-confirmed (the
   full-path test's ALT capability lives exactly there).
4. **MMOD is CLEARED by the restart tail** (the 012544-012557 chain writes
   MMOD := 0) - observed: a single MMOD-bit-0 poke loses its ALT-ness after
   the walk's instruction restart (the retry then walked the MAIN domain
   into the zero-cap 44B). So per-request ALT-ness cannot be a sticky MMOD
   bit; on real hardware the decode re-derives it from the operand's ALT
   prefix (AIMMOD) at every PRF,START. The full-path test holds the bit
   across ticks to model a persistent ALT-prefixed operand.
5. **ALTPV** (DMSTS bit 9) = an ALT access through a segment whose
   capability denies PARAMETER ACCESS (bit 14 -> CSEG bit 6, NEC-01
   §3.17.8.11) - INFERRED item 43; same no-TSEF protect route -> TRAPN 44B
   ("an ALT or WRITE protection is violated").

**Executed** (`AltModMilestoneTests`): a full 3START under MMOD bit 0 loads
through the REAL walker ALT arm (012102-012104 executed, the main arm 012101
NOT taken) from the ALTERNATIVE domain's physical page while the MAIN domain
has NO capability; DDOMR verified restored. The PAC-denied variant answers
TRAPN 44B with DMSTS = 0xB80 (PAMT=0!). The ALTMOD BIT itself is pinned by a
synthetic-word selection matrix (plain follows bit 0, ALTMOD follows bit 1
and IGNORES bit 0), since no real word carries it - said honestly.

### Target 3 - instruction-side paging

**Executed** (`InstructionPagingMilestoneTests`, real 3STARTs): IPROCC.PON
set through the context AL#17 word (bits 31-24, start path 011507-011517):

- The first instruction fetch (PRF,START 011400) misses the ITSB, raises S2
  bit 8, the sorter's I triage (011133-011135: ISTS0 bit 4, IMSTS TSEF)
  dispatches the REAL instruction walker **012207-012324** - which reads the
  PROGRAM capability at DIT + seg*2 (program table at +0, 012245-012247;
  direct program cap = PSN in the low 13 bits, ND-05.009.4 fig 9), walks
  PST/index physically (the 007604 sub turns the DATA side off for its table
  reads), writes **D,ITSB (012304/012320)** and restarts - the program then
  runs from the PHYSICAL page (it exists nowhere else) to a clean 41B stop.
  One walk per page; later fetches hit.
- An unmapped program page answers the carved **46B record with the
  program-side flag**: LA = ILADDR @ hw 17-20, physical segment = the
  I-scratch slot-5 capability & 7777B @ hw 21, composed status @ hw 22 =
  **0x1042** = TRAPINF 20B (bit 4 = IMM pending, item 32) << 8 | subtype
  102B (100B instruction side + 2 zero last-level entry) - the +100B
  subtype arms 012406-012412. Restart-P = P = the never-fetched instruction.
- BOTH sides paged at once: one I-walk + one D-walk (independent capability
  tables at DIT+0 / DIT+100B), the data load completes translated.

### Milestone-6b INFERRED items (continuing the list)

40. **The TSB entry's permits are composed from CSEG at D,xTSB time**
    (write-permit = NOT CSEG bit 7, parameter-permit = NOT CSEG bit 6).
    That the capability WPM reaches the TSB is FACT (ND-05.020.01 Table 12
    + the 012135-012137 DCSEG write); that the 5013 hardware samples CSEG at
    the TSB write (rather than an unseen side channel) is the inferred
    vehicle - it is the only WPM path visible in the microcode, and the
    DCSEG write's position immediately before D,DTSB is exactly what the
    mechanism requires. D,xTSB value bits 15-14 are NOT the permit home
    (refutes item 36); the classic TSB holds "14-bit page addresses"
    (NEC-01 §3.17.8.13).
41. **DSTS0/ISTS0 bit 4 = the MWTR latch (MM trap pending), not TSEF
    specifically.** NEC-01 §3.17.4.1 labels it "TSB-fault", but the sorter's
    protect arm needs DSTS0.4 = 1 with TSEF = 0 (011126 -> 011131 -> 011142)
    - a pure TSEF mirror would make subtype 10B unreachable. Behaviorally
    identical for TSB faults (TSEF implies MWTR).
42. **The ALT-mode selection rule**: plain request -> MMOD bit 0, ALTMOD
    word -> MMOD bit 1; ALT -> tag/hash under ADOM, fault PAMT = 0. Each
    piece is documented (Appendix A row, NEC-01 §3.17.5/§3.17.8.10, the
    walker's PAMT branch + DDOMR re-point), but no executed real path
    exercises the selection, so the composition is pinned by synthetic-word
    and injected-MMOD tests only.
43. **ALTPV = ALT access without parameter access** (capability bit 14 ->
    CSEG bit 6 -> the TSB entry's parameter-permit). The trigger set is read
    off NEC-01's register tables + ND-05.020.01's WPROTV/ALT lists; no
    manual sentence spells the exact ALTPV condition for the classic 5013 -
    smallest honest version, execution-pinned to the 44B protect answer.

### New facts fed back to the carve docs

- **TRAPN 44B = PV (protect violation), TRAPN 45B = THM (trap handler
  missing)** - from the ND-05.009.4 trap list (trap 36/37) + the microcode's
  own AL#20 := 20B protect arm. The carve note "45B = protect violation
  [reference-manual claim, I]" in
  CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS-2026-08-11 is refuted; the
  {44,46,51}-carry-parameters grouping was right all along.
- **The classic protect check is SEGMENT-granular** (capability WPM); page-
  granular write protect arrives only with the ND-5000-era index-page bit.
- **DCSEG after a walk holds the capability protect bits complemented in
  bits 7-5 and ZERO in bits 4-0** (012136 masks 340B) - the "segment
  register" seg-substitution field is never loaded with a real segment
  number by this microcode.
- **The restart tail clears MMOD** (012544-012557) - MMOD bits are
  per-instruction-attempt state, re-established at each decode.

Suite after milestone 6b: **100/100 green** (89 + 5
`WriteProtectMilestoneTests` + 3 `AltModMilestoneTests` + 3
`InstructionPagingMilestoneTests`); Emulated.Tests.ND500: 2136 green / 7
skipped, zero regressions.

**Still deferred after 6b** (ALL THREE CLOSED BY MILESTONE B3 - see the B3
section at the end of this file): the sequential TSB (FAS2 - never enabled by any
executed scenario, FAS2A reads 0), DSTS1/DSTS2 hardware-fault detail values
(read 0; the 44B/51B record's hw 23 composite is 0), the operand ALT prefix
(0xC8) in the decoder (still a NotImplementedException - the AIMMOD source),
and ALT on the INSTRUCTION side (the I-walker has no ALT arm - 012245 takes
AM#15 unconditionally, so I-side ALT does not exist in this microcode).

## Milestone 7 - K FLAG + the SINGLE-FLOAT family + golden regeneration (2026-08-11)

Implements the survey doc
`E:\Dev\Ronny\ND500UC\docs\ND500UC-LEARNINGS-FROM-ND5000-AND-FUNCTIONAL-2026-08-11.md`.

### The K flag lives in S1 bit 8 (PINNED - survey §2.1)

The engine's separate `bool K` (CpuState) is GONE; K is `Registers.S1K =
1u << 8`. Evidence chain (all verified): SETK/CLRK entries 000454/000455 are
bare `JMPMAP K,ONE/K,ZRO PRF,EOP`; the microcode ALSO writes the same bit
through the ALU (`A,XD,S1 B,BM#10 D,S1` at 000334/000335 + 5 conditional
idioms); the branch entries 000276/000277 test `COND,K`; the context tables
save/restore S1 - K round-trips a context switch for free (execution-pinned:
the 3START milestone test now seeds ctx slot 17 with bit 8 and asserts the
stop-path save returns it). K is NOT in `S1DataStatusMask` - ST,SAVA/SAVAC/
SAVF never touch it. The STCTL microorders write the bit: K,ONE sets, K,ZRO
clears, K,1IFZ copies micro-Z.

- **Oracle-graded K families** (all zero diverge): SETK 177002B -> 000454B,
  CLRK 177003B -> 000455B (6/0/0, `Oracle_Setk_Clrk`); ifkgo 320/321B ->
  000276B and if-kgo 322/323B -> 000277B (10/0/0 + the skip-shadow idiom,
  `Oracle_Ifkgo_IfNotKgo`). Map rows upgraded to OracleVerified.
- **ifkret (0x009D) DEFERRED honestly**: its taken path is a subroutine
  return (B.RETA -> P/L, B.PREVB -> B) - the call/frame family (unresolved
  entry cluster 000226-000267). Ships with the call/frame milestone.
- The oracle state now seeds AND compares K on both sides (bit 8 parity:
  functional Registers.cs packs K at bit 8 too; its InstructionHelpers.cs:200
  bit-4 mapping remains a known bug there, not evidence).

### The external ARITH unit (src\FloatUnit.cs + ExecuteExternalOp)

Value-level model per the ND-5000 precedent: decode ND bits -> host math ->
re-encode; never align/normalize word by word. Synchronous (the microcode's
own word spacing is the hardware delay). The unit (`ExtArith`) holds the
result register, SA/SP divide-pipeline registers and the float status
(FZ/FS/FO/FU + the Dz divide-by-zero latch).

**EXFUNC inventory decoded from Appendix A** (F7 halfword; the disassembler
prints composites as `EX,CTF` + an `F,*` overlay token - e.g. entry 000050B
`EX,CTF F,NAND` = 002000|000021 = **EX,SUM**): CTF 0, UCTF 1, CTIR/CTI 4/5,
INTR/INT 6/7, SHA 10B, SHL/SHR 12/13B, DTOFR 17B, SUM 21B, ASUM/ASUMA
22/23B, DIFF 24B, COMPARE 25B, ARMULA 26B, TORMULA 27B, MUL 30B, UMUL 31B,
MULA 32B, BRMULP 33B, APMULA 34B, PPIMULP 35B, APIMULA 36B, APIMUL 37B.
EXUNIT (bits 41-40): 1 = DOUBLE, 2 = BCD - both refused per-function
(NotImplementedException only when a macro destination would consume the
result); the shifts + UCTF accept ANY EXUNIT (the sorter's TRAPN word
011262 is literally `EX,UCTF DOUBLE`).

**Issue/collect**: EXACT issues into the unit; XRES delivers the unit's
result register to the result bus - same word (F+ 000050B) or a later
collect (001104B/001105B/001110B `ALU,BDIR BSEL=700 ... XRES`). Raw
BSEL 700B = the external result register on the B bus (INFERRED, pinned by
the F*/F/ oracles).

**The F/ reciprocal pipeline** (entry 000066B `COND,MDZ SET EX,ARMULA JMP
1261` -> 001261B `C,SEQ(MDZ) EX,BRMULP` -> 001262B `C,SEQ(MZRO dividend)
EX,APIMUL` -> collect 001105B): ARMULA latches Dz=(divisor==0) and computes
the quotient into SA host-exactly, which makes BRMULP (SP := B*1/B = 1.0)
and the Newton steps (x * (2 - SP)) identities. The DZ arm (001264B ->
5221B) and dividend-zero arm (001263B FZRO) are real microcode; DZ's 5221B
trap-raise tail stays uncarved (corpus keeps divisors nonzero).

**ST,SAVF** (STCTL=2 + STSAVA; printed "K,ZRO + ST,SAVA"): Z = float zero,
S = negative, **C := 0 always**, O = float overflow (+ sticky FO bit 14 /
FU bit 13) - the ND5000 STATUS-6 shape; classic manual row unread, oracle-
pinned on Z/C/S/O. New conditions: COND,MDZ 33B, MFS 25B, MFO 26B, MFU 27B,
MFUFO 12B.

**Intermediate widths** (deliberate, survey §1.1): ADD/SUB/DIV host FLOAT
(matches the functional ToIeee754Single path bit-for-bit), MUL host DOUBLE
(the Aap.cs FU lesson - tiny products must reach the ND range check),
EX,COMPARE native double (status-only, no encode constraint). Consequence:
ND values beyond the IEEE-float range (the format carries ~5.8e76) clip in
add/sub/div - documented, report-only test, real ARITH-board range behavior
UNVERIFIED.

### Float families mapped + oracle results (functional axis / host-math axis)

| Family | Opcodes | Entry | Oracle |
|---|---|---|---|
| Fn + | 130B+ (0x58+) | 000050B (EX,SUM, one word) | 20/0/0 + host-math |
| Fn - | 144B+ (0x64+) | 000054B (EX,DIFF) | (same tally) + host-math |
| Fn * | 160B+ (0x70+) | 000060B (EX,MUL TYP,F) | 8/0/0 + host-math |
| Fn / | 174B+ (0x7C+) | 000066B -> 1261/1262 -> 1105B | 8/0/0 + host-math |
| Fn COMP | 070B+ (0x38+) | 000024B (EX,DIFF, no ORD, SAVF) | 6/0/0 agreeing cases + probe |
| F INCR | 120B (0x50) | 000155B (+1.0 EX,SUM) -> 1110B | 5/0/0 (memory operands) + host-math |
| Dn +/-/* | 0x5C/0x68/0x74 | 000052B/000056B/000062B | FamilyInferred, EXECUTION DEFERRED |

W* (0x6C -> 000057B integer EX,MUL + 1104B collect) identified but NOT
mapped - its ST,SAVA flag source on the collect word is unpinned.

**New functional-CPU discrepancies probe-pinned (functional untouched)**:
(1) F COMP - the classic entry is a TRUE float compare (SAVF: C:=0, S =
float-difference sign); functional Comp.cs deliberately mirrors the ND-5000
B30's raw-bit integer compare (its own comment warns the classic remap needs
the float shape). `FComp_KnownFunctionalCpuDiscrepancy_Probe` + the 100
gated COMPARE_comp.json wrong-goldens. (2) Float overflow encodes to bits
0x00000000 in the functional (ND500Float.FromDoubleNative has no infinity
branch - Math.ILogB(inf) wraps into the underflow arm); the engine saturates
to max magnitude. `FAdd_Overflow_KnownFunctionalCpuDiscrepancy_Probe`.
(3) The F* goldens flushed tiny products to zero through the functional's
float intermediate - 16 gated wrong-goldens in ARITHMETIC__mul_.json (the
engine's double-intermediate results are the representable ND values).

### D (double float) - deferred honestly

The D twins need the 64-bit float-bus plumbing: MV,DTOXBL/DTOXBM most/least
B-bus latches, the 'A,A#n / 'B,A#n double register selects, the two-word
memory entries (000051B/000055B/000061B/000067B fetch the least half at
EA+4), and 8-byte operand strides in the prefetch. None of that is modeled;
the D map rows dispatch to their real entries and surface via the EXUNIT
guard. Per the survey: when D arrives, the HOST-MATH axis is the only valid
oracle (the functional D codec drops 2 mantissa bits by design).

### Target 4 - the four stale branch goldens REGENERATED

`TestND500_DualWriter` (env ND500_REGEN_MNEMONIC) regenerated if>>go /
if>>=go / if<<go / if<<=go into the source-tree Comprehensive corpus, 36
vectors each, self-consistency 36/36 - and `SetupBranchInitialState` now
seeds ST BOTH WAYS for the whole `if..go` family (pattern cycle 0 / C /
C|Z / Z / S / K over the value sweep; the old corpus ran every BRANCH case
with ST=0). Scratch copies for the nd500x merge:
`%TEMP%\nd500_regen_if{gtgt,gtgt=,ltlt,ltlt=}go.json` (the WSL merge is a
separate step, not performed here). Consumers checked: the ND5000
JsonVectorSweepTests reads the same corpus - after the regen its gate is
STRICTLY BETTER (match 23957 vs floor 22248, diverge 1424 vs ceiling 1638,
gate green; its baselines belong to that read-only package and were not
edited). The UC sweep's exact-36 stale gates are REMOVED - the four files
now assert zero diverge; MatchFloor raised 4048 -> 4659.

### Milestone-7 INFERRED items (continuing the list)

44. **Raw BSEL 700B = the external ARITH result register on the B bus** (no
    Appendix A mnemonic; only the collect words 001104/001105/001110 use it,
    always with XRES on the same word). Pinned by the F*/F/ oracle matches.
45. **ST,SAVF writes Z/S/O + sticky FO(14)/FU(13) and clears C + the rest
    of the data-status group** - the ND5000 STATUS-6 shape carried over; the
    classic Appendix A row only names the composite. Oracle-pinned for
    Z/C/S/O; bits 13/14 unobserved by any oracle axis yet.
46. **The divide pipeline's value-level fold** (exact quotient at ARMULA,
    SP = 1.0, Newton steps as identities) - the hardware refines a ROM
    reciprocal seed over the real steps; only the DELIVERED result is
    pinned (oracle + host-math), not the intermediate SA/SP values.
47. **EX,MUL is type-dispatched**: TYP,F = float multiply, other types =
    32-bit integer multiply (the W* issue word 000057B is ORT-typed).
    Integer status semantics unpinned until W* is mapped.
48. **F INCR's register-mode fan-out**: the collect 001110B writes through a
    plain 4-byte MEMRQ at AA,EA1 with no ORMEM redirect - how the hardware
    suppresses that write for a register-mode operand is unpinned; the map
    row is exercised with memory operands only.

Suite after milestone 7: **117/117 green** (100 + 3 K + 6 float-oracle + 7
host-math + probes); Emulated.Tests.ND500: **2136 green / 7 skipped / 0
failed** (regen included); ND5000 sweep gate green (strictly better).

## Milestone 8 - the CALL/FRAME cluster + the load-address family (2026-08-11)

The swapper gap list's top item (survey doc section 3): CALL (627 swapper
uses), ENTS (119), RET/RETK (145/43), ifkret (349), comp2 (297), laddr (350),
rladdr (233) now run through the REAL microcode and match the functional
CpuND500 with ZERO diverge. All addresses octal.

### The carved CALL -> ENTS handshake (entries 000317/000320/000324)

- **CALL (303B -> 000317)**: `A,XD,DISP D,AM#31` reads the bare inline 4-byte
  subroutine address (13.8 "direct operand"); 002341 saves P to AM#36;
  002343 `D,LC ORB` reads the argument COUNT into the loop counter, gated by
  COND,CONOP (non-constant count -> 002352, S2 bit 2 -> sorter); 002344
  `AD,PC B,AM#31 D,DP PRF,CLEAR` redirects the prefetch; 002345
  `A,P D,L COND,ENTER SET PRF,START` captures the RETURN-ADDRESS/ARGUMENT
  pointer into L (P was advanced past the argument-count operand by the
  PRF,PCONT pair 000317+002341) and decodes the target; 002346 tests
  COND,ENTER + CSAVE (not an entry point -> 002350/002351 -> 002353, S2
  bit 3 = ISE) and zeroes AM#37 (the CALL INTERLOCK); 002347
  `AL#36 := LC, JMPMAP PRF,PCONT` dispatches the target's ENTS.
  **CALLG (265B -> 000320)** is the same body via 002342 with the target as
  a general operand (`ALU,BDIR D,AM#31 ORB`).
- **ENTS (270B -> 000324)**: `A,AM#37 COND,MZRO` - the interlock test
  (AM#37 != 0 = no CALL -> 002415's false arm 002353 ISE; init leaves
  AD#37 = -1, so a stray ENTS traps from cold). Frame build 002415-002454:
  AM#34 := stack demand (ORB); DP := B+8 (002416); mem32[B+8] = the old
  frame's SP -> the NEW frame base via **MV,DTODP** (002417: "ADDR SAVE FR
  MEM TO DP1-DP2" - the read data pushes into DP1); AM#34 := newB + demand
  (002420); STACK-OVERFLOW compare vs **AM#7 = TOS** (002421/002422; the
  overflow arm 002423/002424 = TE bit 33B gate -> S1 bit 33B -> sorter);
  PREVB write mem32[newB] := oldB (the 002366 subroutine, PASSAA at DP1);
  SP write mem32[newB+10B] (002426, AA=EA2+10B with **EA2INH** - the
  100000-flagged target keeps EA2 = newB); N write mem32[newB+20B] :=
  argcount (002433/002434); B := newB, AM#37 := -1 (release), L := AM#31
  and RETA write mem32[newB+4] := AM#31 (002451-002454, EA1 = newB via
  002453's PASSAB AB,B, write at EA1+4). **The AUX cell (newB+14B) is
  NEVER written** - the functional Ents.cs's AUX := 0 is an embellishment
  (probe: Ents_LeavesAuxUntouched_MicroOnly_KnownFunctionalCpuDiscrepancy).
- **The ARGUMENT WALK (args > 0)**: 002435 `SPAREBIT AD,PC B,AM#31 D,DP`
  redirects the prefetch back to the CALLER's argument list (AM#31 = the
  L captured at 002345); the loop 002440 (`COND,DATOP SET PRF,FADC LCDECR
  JSR 2455`) fetches one argument operand per pass - 002455 `ALU,BDIRC
  B,EA2 D,AM#22` collects its EA (see the EA-complement item below) and
  traps non-memory arguments through COND,DATOP (F,JMP 002352 - the
  microcode side of the functional IOS check); 002441 writes each EA at
  EA1+4 (EA1 starts at newB+20B from the N write, so slots newB+24B+4k...
  i.e. args land at newB+20+4k DECIMAL); the LAST argument uses PRF,PCONT
  (002442) instead of FADC; 002444-002447: B := newB, EA1 := DP1(=4, the
  last AB,DPARG push) + B = newB+4, DP := AM#32 (= the ENTS fall-through
  captured at 002437 from the PCONT-advanced P), PRF,CLEAR + PRF,START,
  L := P and RETA := P (P = after the LAST argument = the true return
  address), 002450 releases AM#37 and `JMPMAP PRF,EOP` dispatches the
  callee body.

### RET / RETK / IFKRET (entries 000332/000333/000340)

- RET/RETK entry: `A,B D,AM#21 MEM,RD1(4) K,ZRO/K,ONE PASSAB AB,B` - PREVB
  read at B, K written by the bare STCTL codes; 002542 reads RETA at EA1+4
  and tests PREVB==0; 002543 B := PREVB (underflow -> 002554: B restored
  from AM#21, JSR 012615); 002544 L := RETA; 002545 DP := L + PRF,CLEAR;
  002546 clears S1 bit 34B (STU) + PRF,START; 002221 `JMPMAP PRF,EOP`
  dispatches the return-target instruction (the fresh-start EOP rule below).
- IFKRET (000340): `A,B D,AM#21 COND,K SET JMP 2540`; 002540 K-false ->
  JMP 000266 (CEOPT-armed not-taken advance), K-true -> 002541 reads PREVB
  and JOINS the RET flow at 002542 - with K REMAINING SET (no K,ZRO on the
  path; matches the functional Ifkret's documented multi-level-propagation
  fix).
- **Underflow with STU disabled** (PREVB==0, TE bit 34B clear, domain regs
  equal): 012615-012622 set S1 bit 34B and then POPRET into 002555-002557 -
  the return COMPLETES anyway (B := 0, L := RETA, resume at RETA). The
  functional Ret.cs ABORTS instead (pc+1) - adjudicated as a functional
  discrepancy (microcode is authority): probe
  Ret_UnderflowDisabled_KnownFunctionalCpuDiscrepancy_Probe + the sweep's
  CALL_ret/CALL_retk wrong-golden gates (exactly 1 diverge each).

### COMP2 and the LOAD-ADDRESS family

- COMP2 BY/H/W (055B/176026B/056B -> 000030): first operand to scratch
  AM#20 (entry word ORB + PRF,PCONT), second operand at 001130 (`A-B-1
  CRY,ONE A,AM#20 ORB ORT ST,SAVAC JMPMAP PRF,EOP`) - the first executed
  consumer of the SEQUENTIAL ORB delivery.
- LADDR/RLADDR/BLADDR (entries 000442-000450, all `A,XD,DLADDR D,AM#20
  COND,DATOP SET JMP <tail>`): the operand's EFFECTIVE ADDRESS is read
  back from the DMM's presented-logical-address latch **DLADDR** - the
  prefetch's decode-time operand presentation put it there. Tails 002774-
  003011: store via ORD (000442, the register-coded 1770xxB block) or into
  the EXPLICIT X#0-3 (000443-000446 = W/F laddr 176474B-176477B), R
  (000447 = rladdr) or B (000450 = bladdr), all with ST,SAVA on a W-typed
  word (Z/S from the address, C = O = 0 - exactly the functional family's
  flag shape). Non-memory operands take the DATOP false arm 005225 (S2
  bit 2 -> sorter). D-typed variants stay unmapped (operand stride 8
  undecoded); BI variants are FamilyInferred.

### New/changed engine mechanics (all oracle-pinned)

- **Multi-operand prefetch**: operands decode into a LIST; ORB delivers
  them IN SEQUENCE (a delivery cursor); ORMEM/OperandDest keep operand 0.
- **PRF,PCONT is REAL**: advances P past one more consumed operand (the
  inline part first); clamped no-op when exhausted (the dispatch preamble
  011401 stays harmless). In the ARMED argument walk it fetches the next
  CALL argument instead.
- **PRF,FADC**: fetches one CALL argument operand from the pending walk
  list (EA -> EA2, DATOP flag, P advances). **PRF,WFIN**: counted no-op.
- **PRF,START fetches from DP** (updates INFERRED item 13): RET/CALL load
  ONLY DP before starting; the dispatch preamble's 011377 `DP := P` keeps
  every old path identical.
- **Fresh-start EOP**: a PRF,STARTed-but-not-dispatched instruction is
  COMPLETED IN PLACE by PRF,EOP (the RET tail's `PRF,START` ... `JMPMAP
  PRF,EOP` must dispatch the instruction AT the return address); a JMPMAP
  dispatch clears the flag.
- **MV,DTODP** (MVBUS 2): memory data -> DP1 with the DP push.
- **B,EA1/B,EA2** (300B/301B): the EA latches read back COMPLEMENTED on
  the B bus (every consumer pairs them with ALU,BDIRC).
- **A,XD,DISP** (763B): the inline 4-byte address part.
- **COND,ENTER (1B) / CONOP (13B) / DATOP (7B)**: prefetch-driven,
  evaluated live through Registers.Prefetch.
- **DLADDR latches every UNLOCKED presentation** (not only faults); locked
  presentations and the walker's paging-off table reads leave the fault
  address intact (the first cut latched on the locked bypass and sent every
  translated run down the page-fault stop arm - caught by the milestone-6
  suite, fixed with the Locked gate).

### Milestone-8 INFERRED items (continuing the list)

49. **AM#7 = the TOS (top-of-stack limit) home** - the only reading that
    makes the ENTS overflow compare 002421 (`A,AM#34 B,AM#7 COND,MCRY`)
    the manual's "newB + demand >= TOS" check. Oracle-pinned end to end;
    no context-table slot for it carved yet.
50. **AM#37 = the CALL/ENTER interlock** (0 = call pending): written 0 by
    CALL (002346), -1 by the ENTS tails (002450/002453) and by init
    (AD#37 := -1); tested by every ENT-family entry (000322-000331) and by
    the trap-restart tail 012335/012336 (a pending CALL restarts through
    012337's saved-P path). The restart interplay is UNTESTED (no fault is
    injected mid-CALL yet) - flag when paging tests reach the call family.
51. **The EA1/EA2 B-bus read ports invert** (B,EAn + ALU,BDIRC = the true
    address; two other-function consumers - 002007's A-B-1, 003043's AND -
    are consistent with inversion on their paths). Pinned by the ENTS
    argument slots and the LADDR results matching the functional CPU.
52. **The argument walk is a pre-decoded list replay** (the engine decodes
    CALL argument operands - and resolves their EAs - at CALL decode time;
    the real 5018 re-reads them when ENTS's 002435 redirect arrives). The
    decode-time collapse is exact for everything executed because nothing
    writes between the CALL and the walk on these paths; a self-modifying
    argument list would diverge - flag if one ever appears.
53. **The walk-arm idiom** = SPAREBIT + AD,PC + D,DP in one word
    (002435/002403; 002446 re-arms harmlessly). The other SPAREBIT+AD,PC
    words (002224, 002414) carry no D,DP and do not arm.
54. **PRF,EOP on a fresh (undispatched) PRF,START completes in place** -
    forced by the RET tail (002546 START -> 002221 `JMPMAP PRF,EOP`): an
    advancing EOP would skip the return-target instruction. The dispatch
    preamble uses PRF,PCONT (011401), so the previously executed paths
    never observed the difference.
55. **DLADDR = the last UNLOCKED presented logical address** (item 49's
    family reads it as "the operand EA"); the milestone-6 reading ("the
    fault logical address") is the special case where the fault locked the
    channel right after latching.

Oracle results (2026-08-11, zero diverge asserted per family):
call/ents/ret no-args 1, with args 3 (1/2/3 arguments, frame bytes incl.
argument EA slots and RETA checked word by word against BOTH the functional
CPU and the ND-05.009.4 13.10 layout), callg 2 (register + :W-constant
target), ret/retk 4 (both K polarities), ifkret 4 (both polarities x flag
survival), comp2 10 (reg/mem/const, BY/H/W, signed edges), laddr 9 (all four
W register entries, BY/H ORD forms, Z/S edges, post-indexed), rladdr/bladdr
5. Golden-vector sweep: match=4696 (floor raised from 4659), diverge=118 =
the adjudicated wrong-golden files ONLY (116 float + the 2 new RET-underflow
vectors), unsupported=23385.

Suite after milestone 8: **127/127 green** (117 + 8 call-frame + 2 map-hole
family tests); Emulated.Tests.ND500: **2136 green / 7 skipped / 0 failed**.

Deferred honestly (the cluster is bigger than one milestone): ENTM/INIT
(candidate entries 000325/000321 carved as far as the 002427/012604 bodies -
the bare-inline decode machinery is READY via RowFlags.InlineAddressFirst),
ENTSN (000326, joins the ENTS body at 002416), ENTD (000330 -> 011640,
uncarved), ENTF/ENTB/ENTT, RETB/RETBK (000334/000335 - the AUX-based return
via 002560), RETD, the D-typed laddr/rladdr/bladdr variants, and the
ISE/IOS/STO trap-arm oracle cases (the arms execute real words but no test
drives them against the functional trap records yet).

## Milestone 9 - the remaining ENTER family + the MONITOR-CALL stop/resume (2026-08-11)

Two deliverables: (1) INIT/ENTM (and the cheap siblings ENTD/ENTSN/ENTF/
ENTFN/RETD), oracled word by word; (2) the MON-call stop path end to end -
detection, the MOCALL (STOPR 1) record writer, and the 3MONCO/3WMONCO resume.
All addresses octal.

### Enter-family entry carve - CORRECTIONS to the milestone-8 candidates

The milestone-8 note "ENTM candidate -> 000325" was WRONG; every body was
re-matched against the ND-05.009.4 ch.13 operation lists and the functional
CALL-family files, then oracle-verified (EnterFamilyOracleTests):

| Opcode | Instr | Entry | Body |
|---|---|---|---|
| 334B | INIT  | 000321 | 012604-012614: bottom inline -> AM#20; SP/TOS-cand := bottom+main/total (ORB x2) + STO sub 002362; mem[bottom]:=0 AND L:=0 (012610); SP write (012611); TOS(AM#7) (012612); B (012613); RETA:=0 (012614). NO interlock test, NO N/args writes |
| 337B | ENTM  | 000322 | 002367-002402 + tails: inline bottom -> AM#33 (ISE arm 2353), AM#31:=L, demand ORBs + 002362 STO, DP:=oldB+8 (002373), read oldSP + AM#30:=LC (002374), mem[oldSP]:=AM#7 - THE OLD-TOS SAVE (002376), PREVB via 002366, SP (002400), N (002401/002402), the arg walk (002403 arm, 002406/002407 loop), tails 012452/012453 set TOS:=AL#30 and join 002444/002451 |
| 335B | ENTF  | 000325 | 002427-002432 (the misattributed "ENTM candidate"): inline area ONLY (no demand operands); reads oldB.SP (entry PASSAB AB,DPARG 10B preloads DP2; 002431 reads B+DP2) and COPIES it to the new frame's SP cell (002432, EA2INH) - "oldB.SP -> B.SP"; joins the shared N/walk tail at 002433. No TOS change, no STO |
| 336B | ENTFN | 000327 | 002474-002501: ENTF + max-args clamp (the MSORZ idiom), joins 002430 |
| 272B | ENTSN | 000326 | 002467-002473: ENTS + LC := min(LC, max) (002471 MSORZ compare, 002473 LC reload), joins ENTS at 002416 |
| 234B | ENTD  | 000323 | entry tests LC==0 (the map doc's "loop instruction" note was a guess from the XD,LC read); 002412-002414: interlock/ISE, AM#37 := -1, JMPMAP PRF,EOP - no frame, L already holds the return |
| 202B | RETD  | 000336 | DP := L + PRF,CLEAR; 002551 clears S1 STU + PRF,START; 002221 dispatches |

New microorder: COND,MSORZ (22B) = micro sign OR zero (Appendix A row 363) -
the ENTSN/ENTFN clamp compare.

Functional-CPU discrepancies adjudicated (microcode is authority,
probe-pinned in EnterFamilyOracleTests, servicer/functional NOT edited):

- INIT never writes the N cell (functional Init.cs writes argc) and never
  writes AUX; ENTM never writes AUX (same embellishment as the milestone-8
  ENTS pin).
- INIT with main demand >= total and the STO trap DISABLED: the microcode's
  002362-002365 sets S1 bit 33B and POPRETs - the frame IS BUILT and INIT
  completes; the functional Init.cs aborts before any write (the
  RET-underflow divergence pattern again).

Deferred honestly: ENTB (275B -> 000330 -> 011640, the buddy-heap
allocator) and RETB/RETBK (177034B/177035B -> 000334/000335, the free-list
release via 002560/002642) need the ENTB heap model, not just decode shape;
ENTT/RETT (trap-handler frames) untouched.

### The MON-call stop path (carved AND executed end to end)

A MON call is a CALL whose target lies in an INDIRECT segment (SINTRAN
seg 37B; the target's LOW BITS are the MON number - "OUTBYTE : EQU 37B9+2B"
gives target 37B shifted into bits 31-27, low bits 2). There is NO MON
opcode. The executed route:

1. Detection: the CALL redirect (002344/002345 PRF,START) faults the
   instruction channel on the unmapped segment; sorter I-triage -> the
   I-walker (012207+) reads the PROGRAM capability at DIT + 2*seg
   (012245-012250); capability BIT 15 = indirect -> the 012252/012253
   arm F,JMP 2354 (bit 15 clear = the normal PT walk).
2. Screen 002354-002361: DSCFA := 0 + the 011340 scrub sub (see the CON1
   item below), DPROCC restored from D-scratch; AM#37 == 0 test (no
   pending CALL -> 2353 ISE); capability BIT 14 routes: SET -> 010470 ->
   the MOCALL writer; CLEAR -> 012454 -> 7734 (uncarved - presumably the
   real same-machine cross-domain call).
3. The MOCALL writer 010501-010543 (record offsets AS EXECUTED - they
   match the functional servicer's AnswerMonitorCallStopLocked layout
   exactly):
   - 010502/010503: argc > 16 -> 2353 ISE; DP := AM#36 + PRF,CLEAR.
     AM#36 = P after the argument-count operand (saved by CALL's 002341)
     = the ARGUMENT LIST start = the return address when argc = 0.
   - 010504 PRF,START = the ARGUMENT RE-PARSE (the prefetch re-reads the
     CALL's own operand area as an operand parser, not a decode).
   - 010505-010511: preamble (AL#35 := MCNO low halfword; the A,XD,PSTAT
     bit-1 privilege arm; the special-MON screens - MCNO 504B/511B/512B
     divert to 010662+/010741, uncarved).
   - 010512/010513: LCZ gates (zero-arg skip to 010527; single-arg to the
     last-arg fetch).
   - The argument loop 010514-010526: PRF,FADC per argument (last one via
     the COND,DATOP SET PRF,PCONT idiom, 010522); each argument's EA is
     read back through A,XD,DLADDR (010515/010523) and its VALUE through a
     same-word MEM,RD1 at EA1; the message cursor arithmetic (AL#20 -36B /
     +40B, sub 7540 = MAR := AL#20) walks the TWO STRIDED ARRAYS:
     addresses at HW 40B+2k, values at HW 100B+2k (MAR auto-increment
     gives the 2-halfword stride). Non-memory argument -> COND,DATOP false
     arm 2352 (S2 bit 2).
   - 010527 AD,PC: P := after the last argument = the return address (the
     resume point - the functional "P := L before parking").
   - The record: saved P at HW 7B-10B (010531/010532), STOPR := 1 at HW
     11B (010533), argc at HW 12B (010534), MCNO = the CALL target's low
     halfword at HW 13B (010535); S1 bit 2 cleared; link re-read (010537);
     AM#37 := -1 (010542); AL#10 |= 1 and JMP 011405 - the SHARED answer
     block (N5STA := 3, finished, queue walk, level 12).
   No context save runs - the registers stay LIVE (the process is merely
   parked; nothing else can run).

### The 3MONCO (24B) / 3WMONCO (26B) resume (MICFU table 007662/007664 -> 010212/010223)

- Header re-reads position MAR at HW 11B; 010216/010227 read KFLIP|MASK
  (HW 11B-12B as one 32-bit) - the stop record's STOPR/argc slots
  REINTERPRETED, exactly the servicer contract.
- KFLIP -> K (S1 bit 8): the conditional-ALU idiom 010217/010220 (24B)
  and 010230/010231 (26B) - AND-out bit 8, OR it back when KFLIP bit 0 set.
- FUNCV (HW 13B-14B) -> X#0 = macro X1 (010222/010233 D,X#0).
- 26B block copy (010234-010270): dest process address at HW 15B-16B,
  byte count at HW 17B, source ND-100 WORD address at HW 140B-141B (32-bit
  cell; word address = MAR halfword address directly, no shift). Count 0
  skips; count > 4000B skips the copy and resumes with FUNCV := 174B and
  K := 1 (010237/010241 - NOT an error; note the classic threshold 4000B
  vs the servicer's 0x2000 - flagged, not reconciled). Alignment dispatch
  via JMPREL (010250-010256; ALU fn 17B + CRY,ONE = A pass-through); the
  aligned 32-bit loop 010257/010260.
- The MASK write-back loop 010272-010306: mask bit k -> mem32[address
  slot k] := value slot k (the -36B/+40B cursor sub 010302-010306, net +2
  halfwords per slot).
- ORDER DIVERGENCE (26B), documented loudly: the CLASSIC microcode runs
  the COPY FIRST and the mask write-back AFTER (010242-010270, then 010271
  falls into 010272) - on overlap the WRITE-BACK wins. The functional
  servicer (Nd500MicrocodeServicer, R2-7) applies write-back first, copy
  second - copy wins. Execution-pinned by
  MonCall_Resume26B_BlockCopy_ThenWriteBack; the microcode is the
  authority; the servicer was NOT edited (its own re-verification is a
  functional-world task).
- Tail: the message's MICFU cell is REWRITTEN to 23B (010276, using the
  AM#33 := 23B parked at 010214/010225) and the path falls into the
  start-path re-entry 011370 - PRF,START at the parked P (the return
  address), JMPMAP, the program CONTINUES. P is never touched by the
  resume; no context reload for the same process.

### New/changed engine mechanics (execution-pinned)

- Deferred instruction-fault force + JMPMAP stall: a PURE S2-bit-8 force
  (instruction failure) is DEFERRED while the faulted decode's own
  microwords still run - the real prefetch fetch is asynchronous, and
  CALL's 002346 (AM#37 := 0, the interlock the MON screen 002356 tests!)
  and 002347 execute before the dependency stall. A JMPMAP with a faulted
  decode STALLS (no dispatch - dispatching the abort placeholder would
  raise a spurious S2 bit 1); the force fires at the next tick. Any other
  forcing bit forces immediately (milestone-5/6 behavior unchanged; all
  milestone-6/6b walk tests still green with identical TSB-miss counts).
- The argument RE-PARSE (Prefetch500): a CallArgs decode records the
  anchor (= AM#36's value); the anchor survives the CALL's OWN dispatch and
  retires at the NEXT real dispatch (the ENTER's) - on the MON path that
  JMPMAP stalled, so PRF,START at DP == anchor enters re-parse mode: the
  surviving walk list replays; FADC/PCONT-with-DATOP consume arguments,
  each consume latching EA1 := argEA and PRESENTING the EA to the DMM
  (DLADDR) - the MON flavor only (the ENTS walk must NOT touch EA1, its
  002441 frame cursor lives there - the milestone-8 pin). Preamble PCONTs
  without COND,DATOP consume nothing.
- A,XD,PSTAT (725B) - "PREFETCH STATUS": a latch reading 0 (the 010506
  privilege test; INFERRED default).
- D,ICON1/D,DCON1 (1423B/1443B) - control register 1: REAL as the
  channel-status UNLOCK, gated on BIT 4 of the written value: the walkers'
  mid-walk writes clear bit 4 (012141/012273 ANDCB AL#22,BM#4) and the
  probe idiom requires the lock to survive them; the scrub sites
  (011341/011342 via the 011340 sub - called from the MON screen 002354,
  the trap-writer prelude 011325, and the 011370 dispatch re-entry) write
  the full AL#22 image with bit 4 up and DO unlock - the ONLY unlock on
  the MON path (the indirect arm never writes a TSB entry) and the reason
  the resume's PRF,START can fetch again. Execution-pinned: an
  unconditional unlock doubled every milestone-6 walk's TSB-miss count.
- COND,MSORZ (22B) implemented (see the enter-family section).

### Milestone-9 INFERRED items (continuing the list)

56. The re-parse trigger (PRF,START at DP == the CALL's argument-list
    address while the CALL's walk list is pending and its target dispatch
    never happened) stands in for the real 5018's re-reading of the
    instruction stream as an operand parser. Exact for everything executed
    (same decode-time collapse as item 52); a self-modifying argument list
    between CALL and the MON stop would diverge.
57. PSTAT reads 0 - nothing on the executed paths writes it; bit 1 = 0
    routes the carved 010507 -> 010510 arm. The other polarity's arms are
    uncarved.
58. CON1 bit-4-gated unlock (see above) - NEC-01's control-register bit
    table was not read for this; the gate is pinned three ways (milestone-6
    walk counts, the walker probe idiom, the MON resume).
59. Capability bit 14 on the indirect route selects the MONITOR-CALL arm
    (SET -> the 010470/010501 writer; CLEAR -> 12454, uncarved). Pinned by
    execution with 0xC000 capabilities; whether bit 14 means "other
    machine" or "monitor" in NEC-01's vocabulary is not settled.
60. The MICFU-cell rewrite to 23B at resume (010276) - INFERRED to be
    SINTRAN-side bookkeeping (the answered message reads as a 3START);
    execution-pinned, consumers unknown.
61. The special-MON screens 504B/511B/512B (010511/010657-010661) divert
    to uncarved fast-path arms (010662+/010741). Any test MON number must
    avoid them.

Oracle results (2026-08-11, zero diverge asserted per family):
init 1 (+2 discrepancy probes), entm 3 (0/1/2 args, frame + old-TOS save
word by word vs BOTH the functional CpuND500 and ch.13.10), entf 2, entfn 1,
entsn 2 (clamped + unclamped), entd 1, entd/retd round trip 1. TOS (AM#7)
joined the oracle compare on both sides.

MON package tests (MonCallStopMilestoneTests, real 3START + paged
instruction side + indirect seg-37B capability): the full STOPR=1 record
(every offset as executed AND against the servicer layout - ZERO record
divergence), zero-arg MON, 24B resume (write-back per mask, FUNCV->X1,
KFLIP->K both polarities, program continues to the next 41B stop), 26B
block copy + overlap-order pin + the too-big-count arm (FUNCV 174B, K=1).

Suite after milestone 9: **143/143 green** (127 + 10 enter-family + 6 MON);
Emulated.Tests.ND500: **2136 green / 7 skipped / 0 failed** (identical to the
milestone-8 tally - the functional world was not touched).

## Milestone 10 - THE SWAPPER ATTEMPT (2026-08-11)

The real SWAPPER-K01 (SINTRAN's ND-500 process 0; PSEG 38,161 B + DSEG
218,117 B, copied byte-exact into `tests\SWAPPER\`) runs on the microword
engine, staged the way SINTRAN stages it. All addresses octal unless 0x.

### The staged world (SwapperAttemptTests)

Mirrors the LIVE SINTRAN-L boot (recon vs the D4/GATE1 traces + the
functional bridge `Nd500CpuProcessBridge.InstallSwapperMapping`): PSEG at
physical 0x6F800 (19 pages; SINTRAN's "Loading Swapper" places it - direct
placement is the faithful staging), DSEG area at 0x24800 x 107 pages,
classic 16-bit tables mapping program segment 1 AND data segment 1 (live
carve `dom=0 progSeg=1 dataSeg=1 P=0x08000004`), seg-37B program capability
0xC000 (the MON route), X5CPU = 0 (context block at 400B).

### The carved MICFU dispatch (complete table, executed)

Header fetch 007615-007634 (AL#25 := 3 preloaded at 007630; MICFU > 50B ->
answer 4; 007635 also does AM#22 := X5CPU + 1), JMPREL to 007636+fn:

- **fn 0**: slot 007636 is a bare `NEXT` - FALLS INTO fn 1 (3RMICV). An
  all-zero-MICFU message is answered BENIGNLY: HW 7 := 24563B (= 10611),
  N5STA := 3. Cold-start tolerance is real microcode behavior.
- **12B CacheControl -> 010307**: NOT a no-op ACK - the parameter's 4-bit
  fields drive ICLCACH/DCLCACH/DCON0/ICON0 (cache-less engine: counted
  no-ops) with DSTS1/ISTS1 & 17B completion polls (read 0 -> instant), then
  answer 3. Rejecting 12B is the documented "Loading Swapper" infinite loop.
- **14B RESIWR -> 010063 -> 010041**: HW 7-10B = 32-bit ND-500 dest BYTE
  address (-> DP, biased -4), HW 11B-12B = ND-100 WORD address (-> MAR,
  unshifted), HW 13B = byte count; TAG-206B/6 DMA pairs, 4 bytes per
  iteration + halfword tail. Byte-exact delivery test-pinned.
- **17B 3DEPR -> 011533**: HW 7 = register index, HW 10B-11B = value; cell =
  LARG(007773) + (X5CPU+1 << 8) + index*4 - one context cell. That LARG is 0
  in the file but 0x25000 on the live machine (SINTRAN patches it at CS-load -
  see the milestone-10 note above). The live
  deposit triple: index 0 (P) := 0x08000004, 16 (the S1 slot) := 2 (bit 1 =
  PRIVILEGED - what the RIOM/PCTSB/DCTSB gates test), 33 (ctx 204B TE cell)
  := 0x08000000 (arms local trap 33B STO).
- **21B 3WREG -> 011561**: first index @HW 7, count @HW 10B, ND-100 buffer
  @HW 11B-12B; DMA loop into consecutive context cells via the same 011542
  store sub. Used by the harness to deliver the register image (AL#17 slot).
- **22B -> 007660 = the error stub 007740**: NO handler in this image -
  N5STA := 4 (5ERANSWER). Matches the live observation (22B = SINTRAN's
  watchdog bookkeeping, never a start).
- 23B/25B identical pair (010201/010177); 13B = RESIRD mirror (010036).

All six shapes are pinned by `SwapperLoadRhythmTests` (package-level
Nd3022Model tests - the milestone's message-protocol gap list is CLOSED).

### New instruction families (entries carved from the listing, mapped in DispatchMap500)

| Family | Opcodes | Entry -> body | Verified |
|---|---|---|---|
| MOVE BY/H/W | 31B/176024B/32B | 000020 -> 001121 (scratch AM#20, ORD+ORMEM to op 2) | oracle |
| r:= / b:= / tos:= | 30B/176010B/176675B | 000006/000007/000466 -> 001112/001113/012472 (D,R / D,B / D,AM#7) | oracle (tos:= sweep) |
| r=: / b=: / tos=: | 176011B/176012B/176711B | 000015/000016/000504 (one-word StoreShape) | oracle + sweep |
| PUTBI BY/H/W x Rn | 176724B-176737B | 000214-000216 -> 001467 (bit number -> D,BMR, range vs AM#30, conditional ANDCB/F,OR insert at AA,EA1) | oracle |
| WCONV BY/H/F -> W | 176513B/176520B/176533B | 000403/000410/000423 (BYTW/HWTW B-mux sign extends; F via EX,CTF EXFUNC=5) -> 002702/002711/002736 | oracle |
| JUMPG | 264B | 000267 (`ALU,BDIR D,DP ORB`) -> 002217/002220/002221 | oracle |
| Wn * | 154B-157B | 000057 (EX,MUL integer flavor) -> collect 001104 | sweep (+16 pinned wrong-goldens unchanged) |
| RIOM (H) | 177166B | 000363 (S1 bit 1 gate) -> 005416-005425 | swapper execution |
| PCTSB / DCTSB | 177434B/177435B | 000364/000365 -> 007520/007531 (PROCC := 0, **BM#4 -> ICINHLU/DCINHLU** = the MCNTR bit-4 TSB clear, 010312 sweep, PROCC reload, full pipe restart 007530 -> 002220) | swapper execution |
| PCC / DCC | 177424B/177425B | 000345/000346 (D,ICLCACH/DCLCACH literal 17B + STS1 poll; **NOT privilege-gated**) | swapper execution |
| DMON/PMON/DMOF/PMOF | 177426B-177431B | 000347/000350/000351/000352 (AL#17 bit 23B/33B set/clear + cache sweep + restart) | mapped, unexercised bodies |
| SMOVE BI/BY/H/W | 176546B-176551B | 000665-000672 -> 003401+ (8-byte descriptor fetch, deep string engine) | **OPEN - see the sweep gate** |

**RIOM word-vs-byte PINNED**: the ND-100 address operand's VALUE goes to
AL#20 -> IODOUT -> TAG 201B/1 (MAR) with NO shift anywhere on the path
(contrast 007761/011440 which double with ALU,A+A) - it is an ND-100 WORD
address used as-is; MAR auto-increments per TAG-6 read; the ND-500 side is
written in HALFWORDS at the op-2-EA cursor (DP := EA1(op2) - 2, stride 2).
NOTE the divergence from the functional `Riom.cs` (which dereferences op 2's
CONTENTS as the destination): the microcode writes AT op 2's effective
address. Microcode is the authority; the functional CPU is NOT a valid RIOM
oracle (flagged, not edited).

### Map-doc corrections fed back (carve 2026-08-11)

- The bit-instruction continuation table read `1461/1475/1503/1467 =
  GETBI/PUTBI/CLEBI/SETBI`; the bodies prove **GETBI/SETBI/CLEBI/PUTBI**
  (001474 = conditional insert = PUTBI; 001502 = unconditional OR = SETBI).
- 000665-000730 is the 36-entry STRING block (not double-float math);
  001046-001073 is the transcendental float block (not string/loop/edit).
- 000374-000431 is a 6x5 CONVERSION GRID (source type x dest type), not an
  "enter/adjust family"; the *CONR rounded variants are 000432-000441.
- JUMPG is entry 000267 (not inside 000317-000344).

### Engine mechanics added (all execution-pinned)

- **Mid-body MM-fault restart**: an S2 bit-8/9 force rolls P (and NPC) back
  to `Prefetch.InstructionStart` - the walk tail's re-decode (011377
  `DP := P`) must restart the FAULTED instruction, and the entry/preamble
  PCONTs had already advanced P (INIT's frame write was the first mid-body
  fault ever executed; without the rollback the restart re-decoded the NEXT
  instruction against a half-built frame).
- **Fresh-start PCONT = alignment no-op**: the PCONT paired with a fresh
  PRF,START's dispatch (011401) consumes NO operand - both dispatch routes
  (preamble vs `JMPMAP PRF,EOP` terminators) now give the same AM#36
  (002341 `A,P` = the COUNT OPERAND'S ADDRESS, matching what the MOCALL
  writer 010503 and the I-walk CALL restart 012337 load into DP).
- **The CALL-pending I-walk restart** (012334-012340): after an
  instruction-side TSB walk with AM#37 == 0, the microcode restarts the
  prefetch at AM#36 and 011401's JMPMAP re-dispatches the STALE MAP OUTPUT -
  the CALL's own entry - so the whole redirect re-executes against the
  now-mapped page. Engine: the milestone-9 re-parse mechanism, upgraded -
  the CallArgs decode snapshots the operand list + map output; the re-parse
  restores them, clears the decode fault, re-arms the anchor, and stages its
  PCONTs (align, count-step, then DATOP-only walk consumes). One mechanism
  serves BOTH the MOCALL writer and the page-fault CALL. CALLG's target
  operand precedes the anchor and could not be re-read - flagged,
  unexercised.
- **COND,ENTER reads TRUE while the target decode is FAULTED** - the
  validation cannot be answered before the fetch completes; taking the ISE
  arm (002350-002353) would pollute S2 with bit 3 and derail the walker.
  The stall + deferred force takes over instead (unchanged MON records).
- **ORB is STRICTLY SEQUENTIAL** and decoupled from the PCONT stream
  (INIT's body runs three PCONTs before its first ORB, which still gets
  operand 0). An operand whose value is never ORB'd is consumed by the
  **B,EA1 read** instead (RIOM's op 2 - `Prefetch500.ConsumeEa1Read`, gated
  on a pending mid-list MEMORY operand).
- **B-side sign extension** (chart bits 119-118 in BSelect): BYTW/HWTW on an
  ORB delivery sign-extend the operand AND widen the result type to W (the
  ALU width mask must not re-truncate the conversion). Also B,X#0-3 (500B+)
  with the same modifiers.
- **AB index-scaled sources** (AB,IX/1-8IX/ORAB): index register from
  BSelect bits 1-0 (the def json IXSEL note); 1/8IX = >>3, ORAB = x element
  size.
- **OperandDest destination index**: MOVE's destination is the LAST operand;
  PUTBI/SETBI/CLEBI write the FIRST (RowFlags.DestFirstOperand); the decode
  write-probe follows the same rule. The WCONV continuations' plain
  MEMWR-at-AA,EA2 routes through the operand model (register destination
  suppresses the memory side - the ORMEM redirect rule).
- COND,PDONE (24B) reads TRUE (synchronous engine - extends item 38).
- The golden-vector sweep now seeds TOS = AM#7 per vector (the functional
  generator ran fresh CPUs; leftovers leaked into the newly mapped tos=:).

### THE ATTEMPT - how far the swapper gets (pinned in SwapperAttemptTests)

**Zero DSEG (the FAITHFUL live shape - SINTRAN never delivers DSEG
content)**: the build-tag comp2 pair (0x08000016/27 vs DSEG 'REV.'/'-K01')
mismatches, the boot routes to the FATAL REPORTER (0x0800062F): dcc + MON
377B (argc = 2, SWPFA park) from saved P 0x08000687. Clean MOCALL record,
clean IDLE, RIOM never reached. This differs from the functional D4 trace
(which crashed at 0x0800913B) because the LIVE DSEG was demonstrably NOT
all-zero (its 0x28F60 trace flag read nonzero there) - the functional run's
"zero DSEG" claim holds only for the probed cells.

**Populated DSEG (file content via real 14B RESIWR chunks, then 12B ->
21B register image -> 17B deposit triple -> 23B 3START)**: INIT builds the
stack at DSEG 0x24254 (real TSB walks, mid-body restart), the build tags
MATCH, MAIN (0x080081A5) runs, and the swapper's WORK LOOP CLOSES:

1. MON 377B self-announce (argc = 4) from saved P 0x08008255, argument
   ADDRESSES = [0x08012A28, 0x080240B0, 0x080240B4, 0x0802428C] - the
   HANDSHAKE: SINTRAN's 24B reply writes the next FUNCTION CODE into
   0x080240B0 and the SWMSG ND-100 WORD address into 0x080240B4 through the
   write-back mask.
2. The harness (playing N5SWAP) issues function 1 + a staged SWMSG; the
   swapper consumes it: fn -> [0x240B8], bounds check 0..34B, **RIOM**
   (MAR := 0x300, 13 halfwords via TAG 6), r := intake, wconv, counter
   [0x08026280]++ , the small-fn arm dispatches the work, and the loop
   returns for MORE work (MON again, mask 0 -> the stale fn cell 0x223 is
   out of range -> the fatal reporter, correctly).
3. ~200-280 macro instructions per scenario, 12+ MON round trips, every
   cycle back to IDLE - no park, no hang, no NotImplementedException.

**The milestone-11 wall (precise)**: the CPU side no longer blocks the
swapper - the wall is PROTOCOL KNOWLEDGE: (a) the real N5SWAP function
vocabulary + SWMSG format (what SINTRAN writes back per announce; fn > 5
would exercise the 29-way jumpg table at DSEG 0x08026198), (b) the announce
cells' semantics (0x08012A28 status word, the 0x223 value the swapper parks
in its fn cell, 0x0802428C), (c) the SMOVE string engine (48 pinned sweep
diverges - wrong source offsets + index end state; the swapper's control
flow survives because it reloads registers after the trace call), (d) the
un-probed handler bodies (getbf/udiv/rphs/zwip/... live INSIDE the 29
handlers - demand-driven, same method).

### Milestone-10 INFERRED items (continuing the list)

62. Mid-body MM-force P rollback to InstructionStart (see above) - the real
    5018's instruction-start latch; pinned by INIT's frame build completing
    after a mid-frame TSB miss.
63. Fresh-start PCONT alignment no-op - route-independent AM#36; pinned by
    the intact milestone-8/9 oracles + the CALL restart.
64. The CALL-pending restart re-dispatches the STALE map output through the
    re-parse (single mechanism with the MOCALL writer); CALLG unexercised.
65. B,EA1-read operand consumption (RIOM's op 2) - gated on a pending
    mid-list memory operand; every other B,EA1/EA2 consumer unchanged.
66. COND,ENTER true-on-faulted-decode (the ISE arm defers to the trap).
67. BYTW/HWTW widen the ALU result type to W (the TYP field tags the SOURCE
    width on conversion words).
68. AB index select = BSelect bits 1-0 (IXSEL); 1/8IX = >>3.
69. The WCONV continuations' AA,EA2 write routes through the operand model
    (register-destination suppression - the ORMEM redirect rule extended).
70. COND,PDONE = true (synchronous engine; extends INFERRED 38).

Suite after milestone 10: **157/157 green** (143 + 6 rhythm + 2 attempt + 6
family oracles); Emulated.Tests.ND500: **2136 green / 7 skipped / 0
failed** - zero regressions.

## Milestone 11 - SMOVE string engine + a REAL N5SWAP function end to end (2026-08-17)

Two halves:

**SMOVE (the string engine).** The milestone-10 "48 pinned SMOVE diverges"
fell to ONE root cause: COND,PDONE is NOT a synchronous "part completed"
signal - it is S1 BIT 2, the macro PART-DONE flag (ND-05.012.01's vector
example sets/clears it through S1 explicitly; ND-05.020.01 and NEC-01 place
PD at S1 bit 2). The string bodies branch on it: fresh entry (clear) takes
the full setup path, a mid-string restart (set) takes the continue arm with
the saved AM#11/AL#11 state. Constant-true (old INFERRED 38/70) sent every
FRESH string instruction down the continue arm. `Conditions.cs` now reads
S1 bit 2 - a CORRECTION of INFERRED items 38 and 70. F SMOVE shares the W
4-byte body (000670B); D SMOVE gets the 8IX body 003532B (000671B) - see
the DispatchMap500 comments for the stride-grid derivation. The golden
sweep's SMOVE rows went from pinned-divergent to green
(`GoldenVectorSweepTests`).

**N5SWAP fn 22B + 24B through the REAL jumpg table**
(`SwapperN5Swap_Fn22B_SetConfig_ThroughJumpgTable`). The harness plays
SINTRAN's full work-loop role: 3START, main-loop MON 377B announce
(savedP 0x08008255, fn cell 0x080240B0 + SWMSG-address cell 0x080240B4 as
by-reference OUT args), MICFU 24B resume with write-back mask delivering
fn 22B and the ND-100 SWMSG address, then a second cycle with fn 24B
(MSWSWAIT). Execution-proven on the microword engine, macro-P-traced:
bound check -> RIOM intake (24 halfwords for fn 22B from the word-entry
count table at 0x0802403C) -> slot-table gate `comp2 [0x080128E4],$24`
-> `jumpg [0x08026198 + fn*4]` -> stub 0x08008524 -> worker 0x0800693E
lands all three config stores ([224114B]=0x1284C, [246434B]=0x14D1C,
[246440B]=0x14D20, values = SWMSG halfwords 13/9/10); fn 24B's handler
0x08008652 is a proven no-op and the loop cycles back for more work.
Record-base carve correction: the stub's `r := $1000440274` is a :W
CONSTANT (descriptor 317B) - R is the intake buffer ADDRESS, and
`by1 laddr r.20` (record-short, word-scaled) makes the worker's record
base intake+16 = SWMSG halfword 8. There is NO record pointer in the
message. Full protocol carve:
`E:\Dev\Ronny\NDInsight\SINTRAN\ND500\CARVE-ANSWER-N5SWAP-FUNCTION-VOCABULARY-2026-08-17.md`.

**Engine fix this half required (RIOM per-operand types)**: the manual's
own format line (ND-05.009.4 §16.23) types RIOM's operands explicitly -
`H RIOM <ND-100 addr/r/W>,<buffer/w/H>,<no of halfwords>` - ops 1 and 3
are WORDS. The engine decoded all three with the row's H type, so the
post-indexed count operand `$1000440074+` scaled fn by 2 (landing between
the 4-byte table entries - fn 22B read count 0 and the intake stayed
empty) and the ORB reads of the word cells delivered their zero high
halfwords. `RowFlags.IoWordOperands` decodes ops 1+3 as TYP,W (scale AND
access width); the buffer operand keeps H. The byte-fact anchors: the
count table is 29 32-bit words ending exactly at the fn cell 0x080240B0,
and the functional decoder's OperandDataTypeConstraint.WordOnly rows
(corrected there 2026-07-29) say the same.

### Milestone-11 INFERRED items (continuing the list)

71. How the real OR-logic delivers PER-OPERAND types for RIOM (map PROM
    field? operand-walk microcode?) - the TYPES are the manual's (§16.23),
    the delivery mechanism is modeled as decode-time per-operand TYP
    (`RowFlags.IoWordOperands`; ORB access width now follows the operand's
    decode type, which equals the row type everywhere else).
72. F/D SMOVE entry split - F shares the W 4-byte body 000670B, D owns the
    8IX body 003532B (000671B); INFERRED from the stride grid
    (BI=1/8IX, BY=IX, H=2IX, W/F=4IX, D=8IX), pinned by the golden rows.
73. K,1IFZ tests the PREVIOUS word's Z (the SMOVE dest-full exit 005123B) -
    INFERRED timing, see Conditions.cs.
74. N5SWAP harness staging: the slot-table gate cell [0x080128E4] is pre-set
    to 100B (the state a completed fn-3 initialization leaves via the fn-3
    worker's store at PSEG 1000061202) so non-{3,5} functions pass the
    `> 24B` gate. Driving fn 3 itself needs the zpgu/zwip page ops (open
    instruction gap). PROTOCOL staging, not an engine claim.

Suite after milestone 11: **158/158 green** (157 + the fn-22B/24B
end-to-end test; the temporary SMOVE trace scratch was deleted).


---

## Milestone 12 - the WIP/PGU page-op family + fn 3 (slot-table init) end to end (2026-08-17)

**The page-op family carved and executing** (entries 000353B-000362B; tests
`PageOpFamilyTests`). The eight privilege-gated entries between the monitor
ops and RIOM are the WIP/PGU instructions, PROVEN by the twin structure:
each body pair differs ONLY in the SARG literal 0 vs 200B = the PROCC bit-7
SWIP table selector (ND-30.013.02 §3.17.8.4/§3.17.8.8). Assignment (PGU ops
in manual order, then the WIP twins - per-family linearity):

| entry | opcode | op | body |
|---|---|---|---|
| 000353B | 177210B+ | BIn RPGU | 010572B (lit 0) |
| 000354B | 177214B+ | Hn RPGU  | 010614B |
| 000355B | 177220B  | BI ZPGU  | 010631B |
| 000356B | 177432B  | CPGU     | 010644B |
| 000357B | 177224B+ | BIn RWIP | 010574B (lit 200B) |
| 000360B | 177230B+ | Hn RWIP  | 010616B |
| 000361B | 177234B  | BI ZWIP  | 010633B |
| 000362B | 177433B  | CWIP     | 010646B |

Shared machinery (all word-by-word in the DispatchMap500 milestone-12
block): selector -> I/DPROCC via sub 010570B (scratch slot 0 restores the
real PROCC at the 010606B exit), `EX,SHL` by 13B/17B turns bit/group number
into the physical BYTE address, presentation sub 010562B (DP := address,
MMOD bit 5, `AD,ILC PASSAA`), MCNTR bit-9 broadside strobes, the
`ANDCB B,BMR` clear-bit RMW, the CPGU/CWIP 1024-group sweep whose -100000B
start cursor wraps to group 0 and stops at byte-address bit 25 (= the
16 Kbit / 32 MB table), and the exit tail 010613B (`DP := P, PRF,CLEAR,
JMP 2327B`).

**The PUWP model** (`MmsChannel`): per-channel PGU/WIP tables of 1024
16-bit groups; PGU marked on every real memory access, WIP additionally on
writes ("the bit is automatically set by hardware", ND-05.009.4
§16.16/16.20); IMSTS/DMSTS bits 3 (PUS) / 4 (WIP) composed for the
presented page; `A,XD,IWIPGU` 633B / `A,XD,DWIPGU` 653B read the broadside
buffer, `D,IWIPGU` 1436B / `D,DWIPGU` 1456B write the group back (codes
from the def json row order ILADDR<IWIPGU<IRADDR / ITSB<IWIPGU<ISTSB and
the token-table encodings).

**Wn / (integer divide) and the DOUBLE pipeline** (entries
000063B/000064B/000065B = BY/H/W by the divide-by-zero clamp widths
BM#7/BM#17/BM#37 minus 1): the microcode converts both integers to DOUBLE
floats (EX,CTF DOUBLE - the new `Float500` 54-bit-mantissa pair codec),
runs the DOUBLE reciprocal pipeline (ARMULA reads the 64-bit REGISTER PAIRS
AM#n:AL#n; BRMULP/APIMULA/PPIMULP share the exact-quotient SA/SP fold),
delivers the pair (sub 001421B + the microcode's own +epsilon rounding
001422B/001423B) and truncates back (EX,CTI DOUBLE, EXFUNC 5). A DOUBLE
XRES into D,AD#n writes AM := most / AL := least. Oracle: 6/6 vs the
functional Divide; golden sweep: 284 match, the single INT_MIN/-1 vector
adjudicated WRONG-GOLDEN on O (the 001104B collect is a logic-ALU ST,SAVA -
O resets; the value wraps to 0x80000000 on both sides).

**W ADD2** (entry 000071B -> continuation 001150B, the DestFirstOperand
RMW) and **CLEBI memory forms** (177175B-177177B -> the 000211B-000213B
triple, continuation 001503B; the 001510B `ALU,ANDCA A,BMR B,AM#20` clear
through the 001512B range check and its NEXT+POP / POPRET stack split).
ADD2's carry edge is probe-pinned
(`Add2_CarryOut_KnownFunctionalCpuDiscrepancy`): the microword saves the
74181's UNSIGNED carry out of bit 31; the functional Add2.cs widens the
addends SIGNED and reports C=0 for 0xFFFFFFF0+40 - functional-CPU
discrepancy, functional NOT edited.

**fn 3 (MSWMI - slot-table init) END TO END**
(`SwapperN5Swap_Fn22B_SetConfig_ThroughJumpgTable`, reworked): the harness
now drives fn 3 FIRST - announce -> 24B write-back (fn 3 + SWMSG address)
-> RIOM (138 halfwords, the 0x0802403C count table) -> the fn-3 gate-BYPASS
arm (PSEG 1000101515) -> stub 1000101642 (arg pre-staged through the
frame's SP cell b.10) -> worker 1000060473: SWMSG hw 8 = inline entry
count, entries at hw 10+ stride 4 ({start page, page count} - carved:
`laddr r.24` + `by rladdr @b.60+`), sub 1000034221 takes its empty-list
fast path (the list-head CELL [0x080128F8] holds a halfword element id,
0 = empty; the worker passes the cell's ADDRESS - descriptor 317B :W
constant), the 0-page entry skips the per-page release loop, and the
bookkeeping tail runs REAL: watermark [0x080128E0] := start-1, the GATE
CELL write 1000061202 `[0x080128E4] := [0x080128EC] + [0x080128E8]`, and
`[0x0801284C] := gate/2` through the real W / divide. fn 22B then passes
the gate FN 3 COMPUTED and lands its three stores - INFERRED item 74
(the direct gate poke) is RETIRED. Remaining INFERRED staging is one level
deeper (item 79).

**PRF,CLEAR consumption resync** (item 78): ZPGU/ZWIP exit `A,P D,DP ->
PRF,START 2327B` with a plain P, while the 0-operand system ops
(pctsb/dctsb/dmon... 007530B/010544B) add the 2-byte opcode length
explicitly (`ALU,A+B A,P B,BM#1`) - so P stays at the instruction start
until the mid-body PRF,CLEAR (010635B) advances it to the consumed-operand
boundary. Guarded: dispatched + clean decode + ALL operands ORB-consumed +
no CALL-argument walk + no pending fault rollback (the new
`MarkRestartPending` latch protects the walker tail's 011370B CLEAR).

### Milestone-12 INFERRED items (continuing the list)

75. The PUWP tables live INSIDE the channel model (per-channel ushort[1024]
    pairs), not in guest memory - the real PUWP is a physical-memory bit
    table via the PSTP pointer (ND-05.020.01 §5846), but no carved path
    reads it through the memory system; the broadside port is the only
    access. Geometry (16 Kbit, group = 10 MS bits of the 24-bit halfword
    address, bit 0 = lowest page) is the manual's.
76. The broadside presentation latch is modeled SEPARATE from RADDR
    (`BroadsideHalfAddr`, set by AD,ILC-under-MMOD-bit-5 on BOTH channels):
    the hardware home is RADDR itself, but a shared-latch model keeps the
    fault walkers' RADDR diagnostics byte-stable. Pinned by the page-op
    family tests.
77. The IMSTS/DMSTS PUS/WIP bits (3/4) join the STS read ONLY under MMOD
    bit 5 (the page-op presentation mode) - a gate protecting the
    milestone-6 sorter/walker STS consumers; the real bits are presumably
    always live.
78. PRF,CLEAR resyncs P to the ORB-consumption boundary (see above) -
    INFERRED semantics; CPGU/CWIP remain anomalous (no PCONT and no
    mid-body CLEAR on their path - the engine re-decodes them once per
    completion and completes in place; how the real 5018 advances past
    them is OPEN. Not needed by fn 3/5: the swapper uses cwip only in the
    fn-5 path).
79. N5SWAP harness staging (replaces item 74): [0x080128EC] (the
    released-page accumulator the per-page release loop's `add2` feeds) is
    pre-set to 100B after the swapper's own boot zero-init - the state a
    page-releasing fn-3 message leaves. The gate cell itself is now
    COMPUTED AND WRITTEN by the real fn-3 worker. Retiring this last
    staging needs the per-page release loop = the deferred GETBF/PUTBF
    (entries 000217B-000224B - the SHC shift-count register + SHCFR
    machinery, continuations 001514B/001524B) and UDIV (the 3-operand
    divide flavors, entries around 000120B/000122B), plus sub 1000023641's
    Table-C/timestamp bookkeeping.

Suite after milestone 12: **175/175 green** (158 + 13 page-op/PUWP tests +
4 fn-3 arithmetic tests (the W / , ADD2 and CLEBI oracles + the ADD2 carry
probe); the fn-22B end-to-end now carries the fn-3 drive).

## Milestone 13 - SHC + GETBF/PUTBF/UDIV; the fn-3 per-page release loop runs REAL (2026-08-17)

**The SHC shift-count register carved and modeled** (`Registers.Shc`).
Three microorders, all from Appendix A + the round-trip-proven listing:

- `D,SHC` = DSEL **1520B** (row 533 "SHIFT COUNT REGISTER"): GETBF loads
  `SHC := 0 - position` (001520B `ALU,A-B-1 CRY,ONE A,AM#5 B,AM#21 D,SHC` -
  AM#5 is the init-path zero constant), PUTBF loads the position (001530B).
- `A,XD,SHC` = ASEL **723B** (row 171): the read-back port. NO word in
  CONT-STORE-10611 uses it; modeled anyway.
- `SHCFR` = **bit 131** (row 699 "SHIFT COUNT FROM SH COUNT RG") = ASEL
  bit 6 INSIDE the register-file mux group (codes 0-77B never use bit 6;
  the XD group's sub-selects do, so the modifier strip is gated to raw
  ASEL 100B-177B). It rides bare (001531B `SHCFR B,AM#32`, raw ASEL 100B)
  or OR'ed onto a register select (001521B ASEL=122B = SHCFR + A,AM#22,
  001532B = +AM#20, 001535B = +AM#34). Semantics: the external ARITH
  shift's count comes from SHC instead of SARG - signed, the ND
  convention (negative = right for EX,SHL). The A-bus strip makes the
  underlying register read go through; bare SHCFR reads AM#0 (unconsumed).

**XRES + BSEL 700B + a real ALU function = the ALU wins the result bus.**
The GETBF/PUTBF mask words (001522B `ALU,AND ASEL=132 BSEL=700 XRES`,
001532B ANDCB, 001535B OR) consume the shifter output on the B bus and
deliver the ALU result; the old unconditional `result := ext result`
override clobbered the AND. The classic collects (001104B/001105B/
001110B/001100B/001416B) are all `ALU,BDIR BSEL=700 XRES` - both routes
identical there, so the rule change is invisible to every older path.
INFERRED priority, pinned by the getbf/putbf oracles.

**GETBF/PUTBF real** (entries 000217B-000224B = BY/H/W by the AL#20
element-width constant BM#3/4/5; continuations 001514B/001524B). Shared
machinery: the argument collector sub 001537B-001547B (position -> AM#21,
size -> AM#22, both TYP,BY; the validity checks - position sign, size
sign, size zero, position+size vs AL#20 - POP-jump (SEQ 305B = JMP+POP)
to the 001547B POPRET, unwinding to the OUTER caller's push = the
invalid arm), the mask build `2^size - 1` in AM#32 (001544B-001546B: the
default-ALU A-1 on BMR one-hots), the S-flag sub 001550B-001552B
(`BMR := AM#23 - 1`, one-hot AND, conditional-ALU S1-bit-7 rewrite -
AM#23 = size for GETBF, position+size for PUTBF: **S = the field's own
top bit**, the manual's rule). GETBF: SHC := -pos, SHCFR EX,SHL, AND
mask, `A,AM#31 ORD ORT JMPMAP` (Rn := field); invalid = 0 with Z + the
**S1 bit-20B trap condition** via 005224B. PUTBF: old value -> AM#20,
AM#34 := old & ~(mask<<pos), AM#33 := Rn & mask (ORA), OR of the shifted
field, write-back 001536B (ORD + OR'ed MEM,WR - DestFirstOperand);
invalid = field UNTOUCHED, Rn's value to the status tail, S1 bit 20B.
Flag adjudication: the classic Z/S shape differs from the functional/B30
model on purpose (B30: BY/H getbf S:=0, W getbf flags unchanged, putbf
S:=positioned bit 31) - 94+60 golden diverges pinned WRONG-GOLDEN
(generation split), live probes in BitFieldUdivOracleTests.

**UDIV real - and the milestone-12 entry claim CORRECTED**: UDIV is
entry **000134B** (not the 000120B/000122B chains): `ALU,BDIR D,AM#30
ORB JMP 1402B`, divisor -> AM#31 (001402B), both operands through
**EX,UCTF DOUBLE** (001403B/001404B - the UNSIGNED pair converts, new
`ExtArith.UctfDouble`; the MOST word is bit-identical to the single-form
UCTF, keeping the trap sorter's 011262B untouched), the DOUBLE
reciprocal pipeline + the 001421B-001423B rounding sub, quotient
EX,CTI DOUBLE -> AM#23 (001415B; `Float500.PairToInt32`'s (2^31, 2^32)
saturation REMOVED - raw 32-bit wrap, the unsigned range needs it and no
signed quotient can land there), quotient -> operand 3 (001416B ORD +
plain MEM,WR at AA,EA2 + ST,SAVA), **remainder = AM#30 - AM#31*AM#23**
(001417B EX,MUL + 001420B `ALU,A-B-1 CRY,ONE ORD`) -> Rn. DZ: quotient
all-ones + remainder 0 + S1 bit 14B (001407B/001410B/005221B; the
functional hard-traps instead - split pinned). The **000120B-000124B
chains are DIV3** (BY/H/W/F/D 3-operand SIGNED divide, ch.11.8 - the
SIGNED EX,CTF DOUBLE staging and the BM#7/17/37 DZ clamps); BY/H/W
mapped (176166B-176170B), F/D deferred.

**ORD on a register-field 3-operand row** (`RowFlags.RegisterFieldDest`,
INFERRED item 81): UDIV has TWO ORD words with different homes - ORD
delivers **Rn** on both; the quotient word's Rn write is transient (the
remainder word overwrites it) and the register-mode operand-3 quotient
rides the memory-request redirect. Every path (normal/DZ/zero-dividend)
ends right.

**fn 3's per-page release loop runs FOR REAL** (the fn-22B end-to-end,
reworked): 64 pages (entry {start 20B, count 100B}), per page the
Table-C getbf state check (state 0 skips the 1000003057 MON arm),
`bi zpgu`/`bi zwip`, `w clebi`, and the leaf 1000023641 (getbf state
fields, `w1 udiv` against the DSEG's own divisor cell [0x12A0C] =
0x10000, putbf state := 4 into Table C). The tail's
`add2 [0x128EC],b.44` feeds the accumulator FROM THE MESSAGE - item 79
RETIRED; gate = 0x40 computed, [0x1284C] = gate/2, watermark [0x128E0]
= the LAST released page (0x4F - with a 0-page entry it was start-1).
Table C = data segment 6 (VA 0x30000000 + page*8, stride 8), mapped as
a writable zero page in the harness.

### Milestone-13 INFERRED items (continuing the list)

79. **RETIRED** (was: the [0x128EC] accumulator staging). The real
    release loop + the tail's add2 compute it from the fn-3 message.
80. SHC width/consumption: stored as the full 32-bit ALU result,
    consumed as a SIGNED count by the SHCFR-modified shifts. The real
    register's hardware width is undocumented; only small signed counts
    (-31..31) are ever loaded by the executed paths. Pinned by the
    getbf/putbf oracles.
81. RegisterFieldDest ORD routing (see above) - how the real OR-logic
    steers ORD for a 3-operand register-field instruction is not
    doc-settled; the two-ORD-word overwrite model reproduces the
    functional CpuND500 byte for byte.
82. fn-3 staging one level deeper (replaces the retired 79): (a) Table C
    as a writable zero page in data segment 6 - the shared-segment
    mapping is faithful, the ZERO content is the staged part (a real
    system has live state there; state 0 = "skip the MON arm" is what a
    releasable page looks like); (b) the leaf's state-0 slot-table BASE
    cell [0x12974] := a zero DSEG scratch area (0x08033000) - the
    SINTRAN init that populates the 8-entry state table at [0x0801296C]
    (stride 12, +8 = the per-state base) is uncarved. The divisor cell
    [0x12A0C] is NOT staged - the DSEG file ships 0x10000.

Suite after milestone 13: **183/183 green** (175 + the 8
BitFieldUdivOracleTests: SHC decode pins, getbf 7/0 + putbf 4/0 +
udiv 6/0 + div3 5/0 oracles, the generation-split probes, the DZ clamp
pin). Golden sweep: match floor 6364 -> 6774; getbf/putbf flag diverges
(94/60) adjudicated WRONG-GOLDEN (classic-vs-B30 generation split).

## Milestone 14 - the CPGU/CWIP exit RESOLVED (SPAREBIT), F/D DIV3 + the
## 3-op arithmetic batch, and the fn-5 (MSWIN) drive (2026-08-17)

**The item-78 anomaly RESOLVED - the SPAREBIT out-of-line exit (item
83).** The milestone-12 reading (PRF,CLEAR resyncs P to the consumption
boundary) is RETIRED: PRF,CLEAR does not move P at all. The listing keeps
TWIN dispatch terminators apart on bit 142 (SPAREBIT):

- 002325B `SPAREBIT JMPMAP PRF,EOP` - the OUT-OF-LINE exit: the page-op
  family (010613B `A,P D,DP PRF,CLEAR` -> 002327B PRF,START at DP = P),
  the float exits 002253B/002255B/002270B/002272B (2326B/2327B), the
  trap-path twin 002666B, and LOOPI's not-taken arm (002255B via the
  002323B POPRET). The freshly STARTed decode presents an address INSIDE
  the just-completed instruction (its start for operand-less CPGU/CWIP;
  the mid-body consumption boundary for LOOPI, whose trailing
  displacement byte is never PCONT-consumed) - the EOP steps OVER it to
  the completed instruction's BYTE END and the same-word JMPMAP
  dispatches the successor.
- 002221B `JMPMAP PRF,EOP` (no sparebit) - the IN-PLACE dispatcher: the
  RET/ifkret tail (002546B) and the 0-operand system ops (007530B
  computes DP := P + 2 itself via 2220B).

Engine: `Prefetch500.EndOfOperation(cs, spareBit)` + the
`_lastDispatchStart/_lastDispatchEnd` range test; `ByteEnd` (the raw
decode end, never the BranchAtDecode target) is the advance target.
Pinned by `CpguThenCwip_BothComplete_PAdvances_Item83`, the page-op
oracle (both exit shapes) and BRANCH_loopi going 30/0 in the sweep.
Without it an operand-less CPGU/CWIP re-dispatches itself forever.

**F/D DIV3 real** (176171B/176172B -> 000123B/000124B, bodies
001272B-001276B / 001322B-001334B): F rides the classic F,XNOR/F,OR/
F,ADIR divide pipeline into the 001110B collect; DZ arm 001276B delivers
the signed max via the C,ALU ORCA overlay + 005221B; zero-dividend arm
001275B. D introduced the 64-bit plumbing: `RowFlags.DoublePair` (item
84 - a memory/register D operand delivers on ORB in TWO steps, most then
least at EA+4/AL#m, with EA1 advancing to the NEXT memory operand on the
least step - what parks EA1 on operand 2 for 001323B's `MEM,RD1 EA1+4
MV,DTOXBL`), the MV,DTOXBL B-least latch (`Registers.XblLatch`, MVBUS
code 1), `TryReadDoublePair`'s ORB+XBL pair route, BSEL 704B = the ext
result LEAST word (001107B), and the EA1-based OperandDest write
redirect (the plain `PASSAA AA,EA1` / `AA+AB AB,DPARG 4` collect writes
route to the DESTINATION operand; register dests are ORD's business -
unlike the EA2 gate's integer register write). Oracles: F 3/3 vs the
functional, D host-math (the functional drops 2 mantissa bits by design
on D), DZ clamps pinned micro-only.

**ADD3/SUB3/MUL3** (176147B-176165B -> the {int-ORT, F, D} triples
000107B-000117B, continuations 001151B/001163B/001175B + the F/D chains
into 001110B/001106B; opcodes from the functional variant tables - the
first mapping attempt mis-read add3 as 176143B+ and the oracle caught
it). D forms use the same DoublePair machinery plus the new
`ExtArith.ArithDouble` (SUM/DIFF/MUL DOUBLE - gated to words WITHOUT
ORA: the ORA'd 2-operand D entries 000052B+ still need the 64-bit ORA
pair delivery and keep surfacing through the EXUNIT guard, pinned by the
D1+ probe). ADD3's carry edge = the SAME functional discrepancy as
milestone-12's ADD2 (74181 unsigned bit-31 carry vs the functional's
signed widening) - probe `Add3_CarryOut_KnownFunctionalCpuDiscrepancy`.

**MULAD** (`Tn MULAD <x>,<y>`: Rn := Rn*x + y; BY 176350B+, H 176354B+,
W 250B-253B, F 176360B+ -> 000256B (int, ORT) / 000257B (F); D 000260B
NOT mapped - its entry word reads op1's least at EA1+4 BEFORE any ORB,
needing decode-time EA1 latching the engine does not model). The int
path's COND,MFO overflow arm (002127B -> 005220B) made `ExtArith.MulInt`
width-typed: signed inputs sign-extend from the OR'ed width and FO =
"product does not fit the SIGNED width" (BY 33*7 overflows the byte) -
matching the functional Mulad's two-step model AND dropping the __mul_
sweep diverges 48 -> 16 (the adjudicated F* flushes remain). One F MULAD
golden adjudicated WRONG-GOLDEN: its intermediate product underflows -
the classic 002130B MFUFO arm flushes, the functional computes r*x+y in
one host expression.

**LOOPI** (BY:B 176336B / H:B 176337B - the swapper's `374 337` sites -
W:B 277B, W:H 341B, BY:H/H:H 176436B/176437B -> entry 000306B):
index+1 (`ALU,A+B A,BM#0`), limit compare 002241B (COND,MSORZ SET),
002254B PRF,CEOPT arms the decoded TRAILING DISPLACEMENT
(RowFlags.TrailingDisp1/2 - a direct signed byte/halfword after the
general operands, target = instruction START + disp), 002323B ORMEM
write-back of the index (DestFirstOperand) + C,SEQ: continue -> JMP
002325B (EOP takes the armed branch), done -> POPRET -> 002255B = the
item-83 exit. F/D LOOPI and the LOOPD family (000307B-000313B) stay
unmapped (unexecuted).

**SHL** (BY/H/W 176250B-176252B -> 000172B-000174B by the width one-hot
BM#3/4/5): SHC := count (001453B), the 001454B/001455B range check (S1
bit 20B + SHC clamp on |count| > width), SHCFR EX,SHL (001445B), collect
001452B (BSEL 700B XRES + ORMEM RMW of the FIRST operand). SHA/rotate
twins unmapped.

**W GETBI** (176720B+ -> 000205B, the milestone-12 bit-triple block) and
the special-register stores **l=:** (176700B -> 000470B `A,L ORD
MEM,WR`, the r=:/b=: one-worder shape) and **ced=:** (177124B ->
000507B `A,AM#15 ORD MEM,WR` - CED = the MAIN-DOMAIN register AM#15,
item 86, CONFIRMED by all 76 MOVE_ced=_ goldens once the sweep seeds
CED onto Am[13]).

**TUTTI -> 000452B (INFERRED item 85)**: the older map-doc note left
SOLO/TUTTI unresolved, but fn 5's sub 1000107011 contains `tutti` on its
error arms, so the classic CS must complete it; 000452B is the bare
`JMPMAP PRF,EOP` no-op completion word next to the K-flag pair (setk
454B / clrk 455B) and a single-CPU no-op is the only semantic fit. SOLO
stays unmapped. (Unexecuted so far - the healthy fn-5 staging skips the
error arms.)

**SFILL/BMOVE** (string-dispatch-block carve, relay doc
`STRING-DISPATCH-BLOCK-CARVE-RELAY-2026-08-17.md`): SFILL = entries
000703B-000707B (BI/BY/H/W+F/D; fill loops with NO source read, data =
Rn via ORA - one descriptor operand, the SMOVE TypW count rule); BMOVE =
000661B-000664B (BY/H/W+F/D; op1 consumed as an ADDRESS via B,EA1, op2
ORB'd, op3 via B,EA2, EXFUNC-12 count scaling, overlap direction).
Execution-verified in-swapper for W SFILL (the fn-5 stats sweep) and W
BMOVE (sub 1000110007's three 3-word moves + the spine). The BMOVE body
forced the EA-latch generalization: ConsumeEa1Read serves B,EA2 too and
latches BOTH EA registers, and a memory ORB delivery latches EA2
alongside EA1 (003215B/003216B - the value delivery is followed by a
same-body B,EA2 address read of the SAME operand).

**fn 5 (MSWIN) - driven DEEP, completion deferred (item 87).** The
fn-22B end-to-end now issues fn 5 as a fourth work order: the
gate-BYPASS arm (1000101504) dispatches it, and the worker 1000077534
runs ~2500 real instructions: block A skipped (init-done [0x14CFC]
ships 0), sub 1000110007 (sub3/mulad + the sfill stats sweep that
ZEROES the message counter + three bmoves), the spine bmove/move, the
jumpg helper 1000077515 (entd/l=:/ced=:/clrk), sub 1000065427 + the
segment-15B descriptor stamp 1000003444 (putbf/putbi into data segment
15B), the slot-table reset (the fn-3 gate cell goes 0x40 -> 0), sub
1000103415 (the SWMSG hw-68/69 PHYSICAL descriptor-block unpack under
dmof - which is why fn 5's RIOM count is exactly 70), sub 1000077433
(MON arm skipped - options hw 8 = 0), sub 1000066175 (mode flags from
the options word) + 1000107011 (the dmof/dmon PHYSICAL mailbox
list-walk; its two 1000003057 announces are ERROR arms - the announce
arg-1 cell [0x12A20] ships 0o2047 = SWPFATAL, correcting the
handlers-doc "sub-fn 2" reading - and are SKIPPED with a healthy
one-node done-flagged list), and the 255-entry Table-B stamp loop
(LOOPI). THE WALL: sub 1000071273's per-segment Table-A rebuild dives
into SINTRAN-maintained descriptor state the DSEG ships stale/null;
the flow reaches the fatal-announce machinery whose deeper argument
pointers are null too (page fault 46B during the announce's argument
walk). The attempt pins dispatch, the execution footprint (ExecCount
per family), the durable writes (counter zeroed, gate reset, the
descriptor-unpack cells) and the recorded trap park; the engine returns
to IDLE cleanly.

### Milestone-14 INFERRED items (continuing the list)

83. The SPAREBIT out-of-line exit (replaces the retired item-78 CLEAR
    resync; see above). The range test against the last dispatched
    extent is the engine's stand-in for the real prefetch's
    presented-instruction knowledge.
84. DoublePair operand delivery (D DIV3/ADD3/SUB3/MUL3): two ORB steps
    per D operand + the EA1 advance-on-completion; D CONSTANTS
    (8 inline bytes) unmodeled; D register DESTINATIONS unmodeled
    (surfaced in ExecuteDestOperandWrite).
85. TUTTI -> 000452B (no-op completion) - assignment inferred from the
    setk/clrk cluster adjacency + the fn-5 execution requirement; SOLO
    unmapped.
86. CED = AM#15 (ced=: -> 000507B) - the pairing was inferred from the
    special-register store block order, then CONFIRMED by 76/76
    MOVE_ced=_ goldens; kept in the list because the REGISTER identity
    (CED == the main-domain register) rests on that sweep + the
    swapper's usage, not on a manual quote.
87. fn-5 staging and the completion gap: (a) the SWMSG hw-68/69
    descriptor block + one healthy done-flagged mailbox node (physical
    0xF8000 area); (b) shared data segments mapped as writable zeros -
    segment 4 (Table B, 132 pages), segment 5 (pages 32-63), segment
    15B (96 pages); (c) the [0x1280C] slot pointer -> the item-82 zero
    scratch. DEFERRED: sub 1000071273's per-segment Table-A rebuild
    onward (cwip at 1000100120, the shared copier 1000064476 re-run,
    `set1 [0x14CFC]`) needs the uncarved SINTRAN Table-A/descriptor
    init; the mid-worker announce reply protocol (the 1000003057 wait
    loop breaks only on K=1, which the ifkret chain treats as an error
    unwind) is OPEN on the ND-100 side.
88. The BMOVE EA-latch rule (B,EA2 consumption + the ORB-time EA2
    latch) - INFERRED from the 003215B/003216B body shape; pinned by
    the in-swapper BMOVE execution and the intact milestone-8 frame
    oracles.

Suite after milestone 14: **191/191 green** (183 + the item-83 pin, the
3-op arithmetic oracle, the ADD3 carry probe, the D host-math tests,
the F/D DIV3 oracles + DZ pins). Golden sweep: match floor 6774 ->
9234; BRANCH_loopi 30/0 and MOVE_ced=_ 76/0 clean; ARITHMETIC_mulad's
single intermediate-underflow vector adjudicated WRONG-GOLDEN;
ARITHMETIC__mul_ dropped 48 -> 16 diverges (width-typed MulInt).

## Milestone 15 - fn 5 (MSWIN) driven TO COMPLETION, the Table-A carve,
## SHA/SHR/LOOPD/BY-H-ADD2, the 6-bit SHC, and the reply protocol (2026-08-17)

**fn 5 COMPLETES - item 87 retired.** The fourth work order now runs the
whole worker: 1000071273 (list-head init, hw-44-bounded record loops, the
seg-6 chain build), the 1000066411 two-level table CONSTRUCTOR (stamps
slot 6's descriptor state 0 -> 1 -> 2 while building base := Q[102] = D,
dir D[0..2] := Q[103..105] = T0/T1/T2, probe leaf write T0[0] := Q[pA],
capacity (pages+1)*256, Table-A header {seg-6 VA, 0, cap-1}), 70054 (the
b.44 == 1 harvest of T1/T2 + the collapse to {state 1, base T0}, drain
list D->T2->T1), 75410 (free-page probe -> the heap window [0x14D04/8] as
VA-page numbers 0x100ED/0x100F1, drain re-maps the trio as A[237..239],
one 8192-byte heap release), 76133 (four per-code passes, each alloc 16
bytes / split / zero-fill / release), cwip, the hw-51 store to [0x12854],
the 64476 copier re-run (hw 53/54/57), 65112 (slot 4 := {state 1, base
Q[100] & 0x3FFF}), 65622, the 24-record pool build, 72767 (phase-1 base
unlinks + the slot-1 1024-page sweep, phase-2 unlink of T0[0] and base T0
with the state-1 early exit) and `set1 [0x14CFC]; ret` - back to the
MAIN-LOOP announce with NO completion MON (there is none on the success
path). No mid-worker announce fires; the harness now treats one as
TERMINAL (see the protocol result below). Carve provenance:
`E:\Dev\Ronny\NDInsight\SINTRAN\ND500\FN5-COMPLETION-STAGING-CARVE-RELAY-2026-08-17.md`
+ the dated addenda in `CARVE-ANSWER-N5SWAP-FN5-SWAP-IN-2026-08-17.md`.

**Execution-forced carve corrections** (doc-recorded): the 71273 loop
bound is SWMSG hw 44, NOT hw 51; hw 44 = 0 is NOT a live shape (the
count-minus-1 cell [0x128D4] goes 0xFFFF and 76133's `if >>` scan bound
is UNSIGNED - the real microcode walks off the DSEG); the record
type-remap table at DSEG 0x24014 rewrites every raw type to 0 or 3, so
the 4..7 per-code arm is UNREACHABLE with the shipped table; the
record tail BUILDS the free chain out of seg-6 entry indexes 1..count-1
and reads its "old head" from a frame-LOCAL zero - pre-staged chains at
[0x128F8] are ORPHANED, so every frame the rebuild unlinks must BE a
small index inside the record-built chain; phase 2's b.64 bound divides
the Table-A HEADER capacity word ([0x1280C]+8), not seg-6 word 8.

**Engine fixes the drive forced (all pinned):**

- **SHC is a SIX-BIT two's-complement register.** The D,SHC load
  truncates and sign-extends (`h shl r2,$72` = -6, `w shl r1,$66` = -10
  = the 1000001165 directory index, `w sha r1,$76` = -2). Stored as the
  raw ALU byte (0xFE = +254) the EX range guard zeroed every swapper
  shift and the 1165 walk collapsed every dir index to 0. No functional
  discrepancy - the operand decoders sign-extend 6-bit constants on both
  sides; pinned by ShiftCount_SixBitNegativeConstant_BothEnginesAgree.
- **EX,SHA (10B) exists now** (the SHA triple 175B-177B -> body 001446B,
  EXFUNC word 001447B; opcodes 176253B-176255B = 0xFCAB-0xFCAD): the
  arithmetic twin of EX,SHL - negative count = right shift with sign
  copy. The ExFunc dispatch needed case 0x08 (the first cut lived only
  in ExecuteExternal and fell to a fallback - caught by the
  Sha_W_16_ByMinus2_Is4 pin returning 12).
- **EX,SHR direction fixed: positive count = rotate LEFT** (the manual's
  shift-direction rule + the functional Shr.cs citing the ND-5000
  SHR_PSC microcode; SHIFT_shr golden sweep 308/16 -> 324/0). The SHR
  triple 200B-202B (176256B-176260B) is now mapped; its 001457B prep
  ANDs the count to width-1 first.
- **New dispatch rows:** SHA BY/H/W (175B-177B), SHR BY/H/W (200B-202B),
  LOOPD BY/H/W :B and :H (176443B-176445B/176450B-176452B -> the integer
  entry 000311B - index MINUS 1 via A,AL#37, compare 002256B, CEOPF arm
  002271B - the decrement twin of LOOPI; F/D twins 312B/313B stay
  unmapped), BY/H ADD2 (176027B/176124B -> the shared 071B entry).
- **String boundary pins** (StringBoundaryTests): W SFILL count-4 fills
  EXACTLY 16 bytes (sentinels both sides), and the heap allocator's full
  split+fill sequence (1000006020-6122, byte-for-byte) leaves the
  remainder header {next, size} intact - the sequence that starved the
  heap while EX,SHA was broken.

**The mid-worker announce reply protocol (ND-100 side) RESOLVED:**
KFLIP bit 0 of the 24B 3MONCO is the ONLY source of the resumed
process's K flag (proven both sides). Legal announces are replied:
5ACTSWAPPER (KFLIP=0, NUMPA=6 - the next work order), OKMONICO
(KFLIP=0) / EMONICO (KFLIP=1, e.g. disc error 0o1055 - the K=1 ifkret
unwind is how the swapper learns of a failure). A SWPFA (0o2047)
announce gets NO REPLY AT ALL: MP-P2-N500.NPL 1192-1193 ESWPFATAL ->
XRSTARTALL errors every queued message, restarts the ND-100 owners,
sets FERROR and abandons the ND-500 - the swapper parks at the MON stop
forever. The harness plays that faithfully: a mid-worker SWPFA announce
breaks the drive loop and fails the completion pins.

**String-block entry 660B stays OPEN** (elimination complete): the body
is an interruptible aligned block copy - CAR sub-op selects 1/2/4-WORD
elements (sub-op 3 -> the illegal stub 000453B), alignment masks
3/7/17B on both addresses AND the count, EXFUNC-12 count scaling,
PART-DONE resume, plain logical memory, no privilege gate. Every
documented candidate is eliminated (BMOVE/SMOVE-family/RDUS/WDUS/RIOM/
LOOP*/the '87 physical-access extensions/all 1078 functional
codepoints); the entry sits inside the manual's RESERVED user-entry
hole 551B-730B. Two hypotheses stay alive (an undocumented OS/
diagnostic block-transfer opcode; a special-entry PROM target) -
unresolvable without the JMPMAP PROM image (TST08) or a binary that
executes it.

### Milestone-15 INFERRED items (continuing the list)

89. **[PARTLY RETIRED 2026-08-18 - see milestone 21.** The staged DSEG BSS
    page 236 turned out to be UNNECESSARY: it was a workaround for an engine
    defect (the decode-time EA probe faulting on a LADDR, which entry 000442B
    proves makes no memory request). With the defect fixed, fn 5 completes
    identically without it. The staged VALUES stay UNKNOWN.]
    The fn-5 completion staging (replaces item 87's deferred half): the
    harness plays the uncarved SINTRAN Table-A init with a small closed
    world - slot-1 = {state 1, base Q}, slots 2/3 = {state 0, base n},
    Q[102..105] = D/T0/T1/T2 (four zeroed frames), Q[108] = the token F
    (pA = 108 via [0x1280C] := 0x08036000), Q[100] = Y, one segment
    record {raw type 4 -> remapped 3, 20 pages} building the free chain
    as indexes 1..19, DSEG BSS pages 108/112/236-240 mapped writable.
    Every value is pinned to its byte-carved consumer; what SINTRAN
    actually writes there is STILL uncarved (the SINTRAN-side carve
    found no writer for any fn-5 body field - the ITOSWP word-7..127
    wholesale copy is the best-supported vehicle, and Table A's live
    supplier is explicitly unknown).
90. **RETIRED-REFUTED 2026-08-18 (milestone 21) - the ENGINE WAS RIGHT.**
    The 66411/65112 write-backs are not "identity rewrites"; they store
    ZERO on purpose - the swapper UNMAPPING the slot-1 PTEs for pages it
    has just handed to slot 6 / slot 4. The carve relay misread the byte
    `0o204` before each of the three `call 1000001755` sites as an
    index-register clear; it is **CLR R1**, and R1 is exactly where 1755
    takes its value argument. Full argument + citations in milestone 21.

Suite after milestone 15: **195/195 green** (191 + the SFILL boundary
pin, the heap split+fill pin, the SHA pin, the 6-bit-count agreement
pin). Golden sweep: match floor 9234 -> 10213; SHIFT_sha 324/0 and
SHIFT_shr 324/0 (from unmapped); no new diverges.

## Milestone 16 - the BIG INTEGRATION attempt: real SINTRAN boot with the
## engine attached (2026-08-17/18) - SEAM BUILT, BOOT BLOCKED UPSTREAM

**Goal:** boot SINTRAN III L (BIGDISK0-L SMD image) on the emulated
ND-100 with CpuND500UC behind the 3022 (AttachMicrowordCpu) and have the
REAL OS answer the engine's MON calls for the first time. Gates: (1)
SINTRAN's own control-store load reaches the engine and it parks in
IDLE; (2) LOAD-SWAPPER/START-SWAPPER through the real 14B...23B rhythm
into the engine, first MON 377B announce; (3) the real MICFU 24B
write-back vs the SwapperAttemptTests harness replies.

**What was BUILT and is green (in RetroCore, uncommitted this session):**

- **5015 -> engine control-store sync** (gate-1 plumbing). The 5015
  (`ND500ControlII`) now counts CNTCLK LOAD strobes and tracks the
  highest WA written (`ControlStoreLoadCount` / `ControlStoreMaxLoadedWa`).
  `NDBusND500IF.MicrowordMicroStart()` - now the single micro-start
  entry for MCLR5, programmed clear and RETG5 restart - copies the
  5015's 16-bit parts into the engine's `ControlStore` (part 0 = CS8 =
  bits 143-128 ... part 8 = CS0 = bits 15-0, the PACKED18 order) BEFORE
  running the init path, but ONLY when the load counter moved (a boot
  master-clear with an empty part store must not wipe a preloaded
  engine image).
- **Empty-store guards.** `CpuND500UCAdapter.ControlStoreLoaded` (word 0
  all-zero = never loaded; every real image carries the version in word
  0 CS0); MicroStart and OnActivate skip an unloaded store.
- **Boot integration fixture** `Emulated.Tests.ND500\nd500if\
  Nd500UCSintranBootTests.cs` (env-gated ND500UC_BOOT=1; the NUnit3
  adapter 3.17 in this repo refuses `--filter` selection of [Explicit]
  tests, hence the env gate): machine setup copied line for line from
  the functional track's `Nd100SintranNd500BootHarnessTests` (ND100CX/
  MMS2/FPP48/2MB, FX/SMD/HD/ND500/TERM 5-7, raw block-0 boot, app-like
  wall-clock RTC timing), plus a TAG-OUT strobe-trace decoder that
  renders the real mailbox conversation activate-by-activate with
  N5MessageOffsets field names - the gate-3 capture instrument.

**Measured results (five full boots):**

- Boot + SYSTEM login work every time (~40 s wall to RUNNING).
- `@nd-500` answers `"ND-500" NO SUCH FILE NAME` in EVERY mode:
  adapter with empty store, adapter with empty store + power-on 5CLOST,
  adapter with preloaded CONT-STORE-10611, each with and without
  `set-avail` - AND in pure servicer mode with NO adapter attached,
  which is exactly the July known-good configuration. Not one 3022
  register access is emitted in any run.
- The D:\BIGDISK0-L.IMG file was rewritten 2026-08-03, after the July
  captures that reached N500:.

**Verdict: gate 1 BLOCKED UPSTREAM of the interface** on the D:\ packs.
The current pack revision does not bring up the ND-500 monitor by the
captured operator sequence (login -> [set-avail] -> nd-500); the
microword seam is not the cause (servicer mode fails identically).

**RESOLVED 2026-08-18 (task P6v2, filesystem-verified with ndtool):**
`NO SUCH FILE NAME` was LITERALLY true - neither D:\BIGDISK0-L.IMG
(post-08-03) nor D:\BIGDISK0-L2-100.IMG carries the ND-500 subsystem
at all (only (SYSTEM)N500-SYMBOLS:SYMB). The July known-good pack
lives at `F:\ND\SINTRAN-L - 2026\HDD\BIGDISK0-L.IMG` (2026-07-30) with
(SYSTEM)ND-500-MON-J:PROG, SWAPPER-K:PSEG/:DSEG and
(SYSTEM)CONTROL-STORE:DATA all present; a copy at
D:\BIGDISK0-L-JULY.IMG reaches `N500:` (ND-500/5000 MONITOR J04) in
~1 minute and `status` runs the REAL 5015 download ("> Loading Control
Store", WA/BREAK/CNTCLK strobes arriving at the part store).

**THE MILESTONE-DECIDING FACT, byte-proven:** the pack's
`(SYSTEM)CONTROL-STORE:DATA` (262,144 bytes) is **byte-for-byte
identical to MICRO-5800-B30.DATA** - the 128-bit ND-5000 (SAMSON)
microcode, 16384 x 16 bytes, which also explains the long-observed
load WAs up to $38E3 (14563 < 16384). This SINTRAN-L installation is
an **ND-5800 system**: its control-store download can never produce
the 144-bit CONT-STORE-10611 image, so "SINTRAN drives the classic
microword engine" is a hardware-model mismatch on ALL available
BIGDISK packs, not a defect in the engine or the seam. Gates 2-3 need
a classic ND-500/1 SINTRAN distribution whose CONTROL-STORE:DATA is a
144-bit 10611-family image.

**Hardening from the measured failure:** syncing the B30 bytes raw
into the engine put garbage at CS 0 and the init run threw
(`Prefetch used at CS 0B before PRF,START`) on the ND-100 IOX thread.
The sync now validates the classic 144-bit odd-parity invariant over
the loaded part store BEFORE committing and REFUSES a foreign image
(threshold: more than WordCount/16 words failing), leaving the
engine's store untouched and tracing the refusal. Pinned by
`ForeignControlStoreLoad_ParityRefused_EngineImageUntouched`
(adapter suite 8 -> 9 tests).

**One measured model correction kept:** presenting STATUS bit 9
(5CLOST) at power-on makes SINTRAN drop the ND-500 outright (first
failed run) - the emulated interface must present STATUS 0 at boot,
and 5CLOST keeps its role only on the RETG5 stop/start path. Recorded
as comments at `AttachMicrowordCpu`.

Suites after milestone 16: package **195/195**, Emulated.Tests.ND500
full suite green with the two boot-gate tests skipped-by-default
(their Ignore message names the blocker).

## Milestone 17 - the 071B-134B map hole CLOSED + the ENTB/RETB buddy-heap
## cluster real (2026-08-18)

**Goal 1 result: every entry 000063B-000134B now has a named instruction.**
The region is the ch.11 two-/three-operand arithmetic catalog in MANUAL
ORDER (11.5-11.16), one {int, F, D} triple per family - the full pairing
table and per-entry evidence live in the DispatchMap500 milestone-17
comment block and the map doc's new milestone-17 section:

- ADD2 071B/072B/073B (F twin + D DoublePair newly mapped), SUB2
  074B-076B, MUL2 077B-101B, DIV2 102B-106B (int triple BY/H/W pinned by
  the DZ-clamp widths 001226B BM#7 / 001230B BM#17 / 001232B LARG
  77777,177777 - the DIV3 evidence shape; dest = operand 1 via the ORMEM
  write-back at AA,EA1), ADD3..DIV3 107B-124B (milestones 13/14), MUL4
  125B-127B, DIV4 130B-132B, UMUL 133B, UDIV 134B.
- Oracle results (MapHole071To134OracleTests, all vs the functional
  CpuND500): sub2 7/0, mul2 5/0, div2 7/0, mul4 4/0, div4 5/0, umul 3/0;
  W DIV2 divide-by-zero pinned micro-only (signed-max clamp + S1 bit
  14B - the functional hard-traps, the DIV3/UDIV generation split); the
  D 2-operand twins host-math-pinned (dest pair written at op1's
  EA/EA+4 through the 001106B/001107B collect).
- ENGINE ADDITIONS the region forced: (a) the WIDE integer multiply -
  MUL4-W/UMUL collect the 64-bit product in TWO EX words (001345B/
  001376B `EX,MUL/EX,UMUL 40B` = SARG 40B selects the wide mode and
  delivers the HIGH word into AD#23; 001346B/001377B deliver the held
  LOW word into AD#22 - see INFERRED item 91); (b) MulInt's Z/S are
  computed at the OR'ed TYPE's width (the 001336B `ST,SAVF TYP,BY`
  collect wants the typed low part - BY MUL4 0x30*0x20 has low byte 0).

**Goal 2 result: ENTB/RETB/RETBK REAL, and the milestone-9 entry claim
CORRECTED.** ENTB is entry **000331B**, NOT 000330B: the entry cluster is
opcode-linear - ENTT (274B) -> 000330B, ENTB (275B) -> 000331B. The
flipping evidence: 000331B's body 002502B/002503B reads ONE BY-typed
operand (ENTB's `<log size/r/BY>`) and calls the buddy ALLOCATOR sub
002572B+; 000330B's body 011640B+ reads TWO W-typed operands (ENTT's
main/total stack demands) and accesses the process CONTEXT BLOCK through
the 011527B/011542B read/write subs (AM#23 := AM#10 << 8 staging = the
(X5CPU+1)*400B context base; offsets 224B/240B/244B/270B/274B) - the
THA/domain-information world only a trap-handler entry needs. 000337B
(`A,B D,AM#20 JMP 11737B`) is RETT (203B) - the register-block reload
next to ENTT's store loops. ENTT/RETT stay UNMAPPED (deferred honestly:
their context-block world has no oracle harness; the servicer-side
staging registers AM#10/AM#22 are not part of the macro seed).

The carved buddy heap (ND-05.009.4 section 3.3 word for word - the full
word-by-word carve is the DispatchMap500 milestone-17 ENTB comment):
heap variables at TOS (AM#7): MAXL@+0, FLOG freelist-head array from
+14B; ENTB's allocator walks the ladder UP on empty lists (one-hot BMR
compares vs 2^MAXL), unlinks the found head, and the split walk hands
each buddy half to its own FLOG cell with a ZERO next pointer; the
frame build adds [block+14B] := LOG (the AUX cell the stack family
never writes) and COPIES oldB.SP to the new SP cell (the ENTF
inheritance rule), then joins the shared ENTS tail 002444B. RETB/RETBK
(000334B/000335B) write K at the ENTRY word (ANDCB/OR S1 bit 8), read
LOG + PREVB, link the released frame to FLOG[LOG] (002642B-002650B; the
002646B `ALU,BDIRC B,EA1` complement-undo idiom recovers the block
address), and JOIN the plain RET flow at 002543B. Elements are NOT
combined on release - buddy merging is the STO trap handler's job
(manual 3.3), and no microcode word merges.

Oracle results (BuddyFrameFamilyOracleTests): CALL->ENTB->RETB exact-size
round trip, the split path (FLOG[5] -> FLOG[4]+FLOG[3] halves), and
RETBK-with-argument - 3/3 match vs the functional Entb/Retb/Retbk +
frame cells + heap cells, plus manual-layout byte pins. Golden sweep:
the two CALL_retb/CALL_retbk vectors moved unsupported -> diverge-gated
(B = 0 stack underflow: the golden aborts like the functional, the REAL
microcode frees block 0 and COMPLETES the return - the same adjudicated
wrong-golden family as CALL_ret/CALL_retk).

**Sweep bookkeeping note:** the milestone-15 text above records "match
floor 9234 -> 10213", but the FILE kept MatchFloor 9234 and the current
189-file corpus measures match=9912 baseline (verified 2026-08-18 by
stashing the milestone-17 edits and re-running: 9912/274 without them,
9912/276 with them - milestone 17 regressed ZERO matches). The 10213
figure belongs to a different corpus snapshot; the committed floor 9234
stands until the corpus story is reconciled.

### Milestone-17 INFERRED items (continuing the list)

91. **The wide-multiply hold-and-read model** (ExtArith.MulIntWide /
    MulIntWideLow): EX,MUL / EX,UMUL with EXACT and SHORT ARG 40B (= 32)
    computes the 64-bit product ONCE, delivers the HIGH word, and holds
    the LOW word for the NEXT EX,MUL/EX,UMUL word (no arg) to deliver.
    The second word's ORB consume has stepped the operand cursor to the
    DESTINATION operand, so its A/B inputs cannot be multiplicands - the
    hardware's second word must be a result-half read. Pinned by
    Oracle_Mul4 / Oracle_Umul (product low -> operand 3, overflow ->
    Rn, both vs the functional CpuND500); the flag delivery (Z/S from
    the LOW word at the read, O from the wide computation) matches the
    manual's "lower part of double length result" status rule.

Suite after milestone 17: package **206/206** green (195 + the 8
MapHole071To134OracleTests + the 3 BuddyFrameFamilyOracleTests);
Emulated.Tests.ND500 full suite 2152/0 (9 skipped), unchanged.

## Milestone 18 - ENTT/RETT end to end (the local trap-handler world),
## SOLO/TUTTI resolved, F LOOPD (2026-08-18)

**Goal 1: ENTT (274B -> 000330B) and RETT (203B -> 000337B) EXECUTE end to
end on the real microcode** - including the trap-handler INVOCATION path
(011606B-011636B) that every earlier stop test screened through with a zero
enable mask (EnttRettMilestoneTests). All addresses octal.

### The carved invocation (011606B-011636B)

Reached from the trap writer's 011260B arm (process running, AL#10 bit 1
clear). Gates in order: stop code AL#24 <= 44B (011606B/011607B); ctx[234B]
== 0 (011610B/011611B - the handler-ACTIVE flag; the delayed-condition
pipeline makes 011611B's C,SEQ test the ctx-read sub's LAST ALU result);
enable word = **ctx[164B]** for trap numbers < 40B (011613B) / **ctx[170B]**
for stop codes 40B+ (011634B), tested via BMR decode of AL#24 (5-bit
truncate) at 011615B/011616B; a pending CALL (AM#37 == 0, 011617B/011620B)
diverts to 011162B. Then: PSD (S1 bit 4) cleared (011620B/011621B), vector
cell read at **AL#7 + 4*AL#24** (011622B-011624B - **AL#7 = the THA
register home**, and the vector index is the ARCHITECTURAL trap number =
the stop code: 41B = trap 33 IIC); **AM#37 := 1** - the unique invocation
token (ENTT's entry word 000330B carries NO ALU mnemonic, so its implicit
A-1 makes COND,MZRO true exactly for AM#37 == 1; CALL's 0 and the normal
-1 both take the ISE arm 2353B); a ZERO vector cell -> the 011633B THM arm;
PRF,START at the handler + COND,ENTER screen (011625B-011627B, not-an-entry
-> 011631B/011632B THM); 011630B `JMPMAP PRF,PCONT` dispatches the
handler's ENTT. TRAPONOFF is re-armed INSIDE the invocation: 011623B's
scrub-sub call runs 011340B -> 011341B -> 011342B `JMPNS 11402` (TRAPONOFF
:= 1) and 011347B clears S2 - which is why the re-executed instruction's
second trap forces again after RETT.

### The ENTT frame (body 011640B-011736B) - ND-05.009.4 fig.41 exactly

B = THA + 400B (011640B `AL#7 + BM#10`). PREVB = RETA = L = 0; SP cell =
B + main demand (the two W ORBs 011642B/011643B); AUX = ctx[244B] (the
trap-information cell); the [B+20B] N-position cell = ctx[250B] (as
executed); arg1 = trapping P (ctx[224B]); arg2.. = the 29-slot register
block via the 010332B SAVE driver at B+30B (the context slot-table order
IS Table 5's arg2..arg30: P,L,B,R,I1-4,A1-4,E1-4,ST1,ST2,PS,TOS,LL,HL,
THA,CED,CAD,mic,mic,mic,mic); the TRUE old HL is patched into arg23
afterwards (011652B/011653B - the 011650B LL/HL call collapsed HL := LL
for the handler); ctx[164B..230B] copied to arg31-40 (the TE/OTE/CTE/MTE/
TEMM block); **arg41-50 = a 10-word COPY OF PROGRAM MEMORY starting AT
the ALIGNED trapping word** (011665B-011673B: the 011671B pre-increment
nets out the entry's -4) read through the INSTRUCTION channel - MMOD bit
5 + AD,ILC + sub 007555B's **A,XD,IDAT (760B) / A,XD,CONST (761B)**
read-back ports (CONST reads back COMPLEMENTED - 007560B pairs it with
ALU,ADIRC; item 92). TOS := B + total demand; B := frame; **ctx[234B] :=
1** ("OTE is cleared by hardware at the ENTT instruction"); saved-ST
cells ctx[270B]/[274B] written; AM#37 := -1; exit via the 002255B
SPAREBIT dispatcher.

### RETT (body 011737B-012024B)

Register block RELOADED from frame arg2.. by the 010340B load driver (the
handler's own register changes are DISCARDED); the live domain registers
parked around the reload (011742B-011746B / 011750B-011754B = "OTE, TEMM,
CED and CAS are loaded from the domain information table"); ctx[234B] :=
0; S2 := ctx[274B] & 7777B; the ST MERGE = frame ST1 & LARG 37757,177740B
(the modifiable mask) OR ctx[270B] & ~mask (011770B-011776B), minus the
TE-enabled before/during trap bits (012007B-012011B); LL/HL reloaded from
frame arg22/23 AND written back to ctx[120B/124B]; resume at the SAVED P
(frame arg2): DP := AL#36, PRF,START (012023B, raw DSEL 1514B) and
012024B `DSEL=1513 JMPMAP PRF,EOP` - the fresh-start EOP completing the
instruction at the saved P. The harness handler clears ctx[170B] and
returns; the re-executed illegal instruction then stops NORMALLY (TRAPN
41B answer) - closing the manual's "re-executed" cycle.

**Engine additions**: ASEL 760B/761B (IDAT/CONST); raw DSEL 1513B/1762B
counted no-ops; PRF,EOP on a CLEARED prefetch = counted no-op (the RETT
tail's bare 012020B strobe; a JMPMAP with no map output still throws);
the MMOD-bit-5 plain MEMRQ now performs a REAL I-side read (MemData
latched ONLY on a completed read, so the walker probes' locked-channel
re-present stays byte-identical); the ORMEM register redirect routes
TYP,F results to AM#m (the F LOOPD register write-back).

**Goal 2: SOLO (177000B) -> 000341B and TUTTI (177001B) -> 000342B** -
REFUTING milestone-14's INFERRED item 85 ("TUTTI -> 000452B"). PSD =
ST bit 4 (ND-05.009.4 §6.5, "only modifiable by SOLO and TUTTI") and
000341B/000342B are the image's only adjacent S1-bit-4 writer pair: SOLO
zeroes the cycle counter AL#15 (the I-walk increments it at 012331B and
tests bit 4), screens a REPEAT (already-set PSD -> 002667B/002670B:
XST1 |= BM#37, JMP 627B = the trap force - "timeout occurs if
unprivileged users attempt to repeat SOLO's"), sets S1 bit 4 (002665B)
and exits via the 002666B SPAREBIT terminator ("the 2 [microcycles]
spent in the SOLO instruction"); TUTTI's entry word clears the bit and
dispatches through 002221B. ENTT's invocation clears the same bit.
GENERATION SPLIT, documented not oracled: the classic repeat arm TRAPS a
nested SOLO; the functional CpuND500 (mirroring the ND-5000 B30
modus-bit level-set, its own Solo.cs comment) treats it as benign - the
functional stays untouched. Both golden vectors (CONTROL_solo /
SYSTEM_tutti) moved unsupported -> match; sweep floor ratcheted 9234 ->
9913 (the measured 189-file corpus value; the milestone-15 "10213" note
belonged to another snapshot).

**Goal 3: F LOOPD (176446B :B / 176453B :H) -> 000312B** - the float
decrement twin (AM#4 = -1.0 through EX,SUM, EX,DIFF limit compare into
the BSEL=700 collect, COND,MSGN over the encoded difference = a true
float ordering, the shared 002271B CEOPF / 002324B write-back / SPAREBIT
exit skeleton). Oracle: register + memory index forms vs the functional
CpuND500, taken/not-taken (SoloTuttiLoopdOracleTests). **D MULAD
(176364B+ -> 000260B) and D LOOPI/LOOPD (000310B/000313B) DEFERRED with
the blocker pinned** (DMulad_EntryShape_StillUnsupported_Probe): their
ENTRY words read operand 1's LEAST half at EA1+4 with MV,DTOXBL BEFORE
any ORB - needing (a) decode-time EA1 latching, (b) a most-only ORB
delivery variant of item 84, (c) the 64-bit ORA register-pair the
2-operand D entries also wait for, and (d) for D LOOPD an uncarved
8-byte index write-back tail (002324B writes 4 bytes); register-mode D
operands additionally have no XBL source. The probe goes red the day
the machinery lands.

### Milestone-18 INFERRED items (continuing the list)

92. **A,XD,CONST (761B) reads back COMPLEMENTED** (A,XD,IDAT 760B reads
    direct): the ENTT program-copy sub collects each fetched word with
    `ALU,ADIRC A,XD,CONST` (007560B), and only an inverted port delivers
    TRUE program bytes into the fig.41 "copy of program memory" cells.
    Same inversion family as the B,EA1/EA2 read ports (item 51). Both
    ports are modeled on the MemData latch (the I-side MEMRQ executes
    synchronously at its own word).
93. **PRF,EOP on a cleared prefetch is a counted no-op** (the RETT tail's
    012020B `AD,PC NEXT PRF,EOP` between PRF,CLEAR and the resume's
    PRF,START) - the real 5018 has nothing to complete either; the
    actual resume dispatch is 012024B's fresh-start JMPMAP form.
94. **The MMOD-bit-5 request reads instruction memory for real**
    (upgrading the milestone-6 presentation-only model): ENTT's program
    copy consumes the data through IDAT/CONST. Walker-probe semantics
    preserved - a locked channel only re-presents (items 33/37) and
    MemData latches only on a completed read. I-side WRITES (the 007563B
    D,IDAT patch twin, no executed path) stay presentation-only.

(Item 85 is RETIRED-REFUTED: TUTTI = 000342B, see goal 2. Item 51's
inversion family gains the 761B member.)

Suite after milestone 18: package **213/213** green (206 + 2
EnttRettMilestoneTests + 5 SoloTuttiLoopdOracleTests); golden sweep
9913/276/18010 with MatchFloor 9913; Emulated.Tests.ND500 full suite
**2153/0 (9 skipped)**, zero regressions.

## Milestone 19 - the D-twin XBL ENTRY shape: D MULAD, D LOOPI, D LOOPD (2026-08-18)

The milestone-18 deferral closed: the three D instructions whose ENTRY
words read a D operand's LEAST half at `AA,EA1 + 4` with MV,DTOXBL
BEFORE any ORB delivery now run on the real microcode. New map rows (all
SemanticVerified, `RowFlags.DoubleXbl`): **D MULAD 176364B+ (0xFCF4+) ->
000260B, D LOOPI :B 176435B (0xFD1D) / :H 176442B (0xFD22) -> 000310B,
D LOOPD :B 176447B (0xFD27) / :H 176454B (0xFD2C) -> 000313B** (opcodes
from the functional variant table). The milestone-18 blocker probe is
converted positive (`DMulad_EntryShape_Machinery_Landed`); the family
oracle lives in `tests\DTwinXblFamilyOracleTests.cs`.

### The carved bodies (all octal, CONT-STORE-10611)

**D MULAD (260B -> 2135B)**: entry reads op1's least at EA1+4 (NO
EA1INH - EA1 relatches op1EA+4, then the 2135B ORB completion advance
re-points it at op2); 002135B `ORA ORB TYP,F COND,MFUFO SET EX,MULA
DOUBLE` (printed "F,BDIR" = EXFUNC 32B) = SA := Rn-pair * op1-pair;
002136B op2's least at EA1+4 MV,DTOXBL + the C,SEQ MFUFO split; 002137B
`ORB ORD EX,ASUM DOUBLE XRES` (printed "F,ORCA" = 22B) = Rn-pair := SA +
op2-pair through the ORD PAIR write, ST,SAVF, JMPMAP PRF,EOP. Underflow
arm 002140B->002141B (AM#5 = 0.0 + op2, the 5222B FU tail), overflow
002142B (SA + op2, 5223B FO tail). Semantics = Rn := Rn*x + y, the same
scratch shape as W/F MULAD (000256B/000257B) with the ext unit's SA
accumulator replacing AM#20.

**D LOOPI (310B -> 2244B)**: entry reads the index least at EA1+4 with
EA1INH (EA1 = the index EA survives for the write-back); 002244B `A,AM#6
D,AD#20 ORB EX,SUM DOUBLE XRES` = AD#20 := index-pair + +1.0 (the AM#6
init-constant pair; EA2 advances to the limit's EA at this ORB's
completion); 002245B limit least at `AA,EA2 + 4` MV,DTOXBL (EA1INH);
002246B `A,AM#20 ORB EX,DIFF DOUBLE` = new index - limit-pair; 002247B
BSEL=700 collect -> AM#21 + SET COND,MSORZ (continue while index <=
limit); 002250B CSAVE + PRF,CEOPT; the **8-byte write-back tail**
002251B (`B,AM#20 ORD MEM,WR 4 bytes, PASSAA AA,EA1` + ST,SAVA +
COND,SAVC1 SET) and 002252B (`B,AL#20 ORD TYP,F MEM,WR 4 bytes, AA+AB
AB,DPARG AA,EA1 4`) - most at the index EA, least at EA+4, the two ORD
words writing a register-mode index's AM#m then AL#m halves; C,SEQ:
continue -> JMP 002325B (the SPAREBIT terminator EOPs with the armed
branch), done -> the 002253B/2326B/2327B out-of-line re-decode exit
(item 83).

**D LOOPD (313B -> 2261B)**: the CEOPF mirror - 002261B `A,-1 D,AD#20
ORB EX,SUM XRES` with **NO DOUBLE**: the decrement is a SINGLE-precision
sum over the MOST word only, and the AD#20 LEAST half takes the XBL
latch = the index's own least word passed through unchanged (item 98);
002262B limit least at EA2+4; 002263B EX,DIFF DOUBLE (AM#20:AL#20 pair
vs limit pair); 002264B collect + SET COND,MSGN (continue while index >=
limit); 002265B CSAVE + PRF,CEOPF; write-back 002266B/002267B (same
tail, C,SEQ arms inverted: stop -> NEXT 002270B out-of-line, continue ->
JMP 002325B).

### Engine machinery (RowFlags.DoubleXbl)

- **Decode-time EA1 latch**: the prefetch re-points EA1 at the FIRST
  memory operand's EA when the decode completes - the entry word's
  EA1+4 read needs it at dispatch. No memory operand -> the stale EA1
  stands and the entry read fetches garbage that the register delivery
  overwrites (below).
- **Most-only ORB**: each D operand delivers its MOST word in ONE ORB
  step (cursor advances immediately; unlike item 84's DoublePair there
  is never a least step). Memory operands' least halves ride the XBL
  latch from the explicit MV,DTOXBL reads; a REGISTER operand has no
  XBL memory source - the OR-logic drives AL#m onto the float bus's
  least latch at the delivery. D constants (8 inline bytes) still throw.
- **Inhibit-gated EA advance**: on each ORB delivery the EA1/EA2 latches
  advance to the next remaining memory operand's EA UNLESS the
  delivering word carries EA1INH/EA2INH. That single rule serves both
  populations: MULAD's 002135B (no inhibits) hands EA1 to op2 for the
  002136B fetch; LOOPI/LOOPD's 002244B/002261B carry EA1INH so the
  write-back tail's `PASSAA AA,EA1` still hits the index, while EA2
  advances freely for the limit-least reads.
- **Pair deliveries**: EX,MULA DOUBLE (new - SA := A-pair * B-pair, the
  ORA 64-bit register-pair read; range flags feed the same-word SET
  COND,MFUFO) and EX,ASUM DOUBLE (new - result pair := SA + B-pair).
  The SUM/DIFF/MUL ArithDouble arms now flag `_xresPairDelivery` (their
  results ARE pairs; the D3-op compute words 001161B/001173B/001205B
  carry no XRES, so nothing changes there). An XRES DOUBLE reaching ORD
  writes the Rn pair (`WriteRegisterDPair`); a SINGLE XRES into D,AD#n
  under this shape takes the XBL latch as the least half (item 98).
  The LOOPI/LOOPD tail's two plain ORD words write most-then-least
  halves in order (item 99).

### Milestone-19 INFERRED items (continuing the list)

95. **Decode-time EA1 latching for the DoubleXbl rows**: the entry words
    000260B/000310B/000313B consume EA1 before any ORB, so the prefetch
    must present the first memory operand's EA at dispatch. (The
    milestone-3b "EA1 = last-decoded operand" behavior stands for every
    other row.)
96. **Most-only ORB with the least half on the XBL latch** - and for a
    register-mode D operand the OR-logic stashes AL#m onto the latch at
    the delivery (no doc settles HOW the register least reaches the
    float bus; the entry word's stale-EA read being harmlessly
    overwritten is part of the same inference).
97. **The EA-latch advance is gated by the delivering WORD's
    EA1INH/EA2INH bits.** Pinned by the pattern: every LOOPI/LOOPD body
    word that PCONTs or ORBs carries EA1INH (42244B/40000B args) while
    MULAD's twins carry none - the one free parameter that makes both
    bodies address correctly.
98. **A SINGLE (non-pair) XRES delivery into D,AD#n under the DoubleXbl
    shape writes the XBL latch as the LEAST half** - D LOOPD's 002261B
    decrement carries no DOUBLE, yet 002263B compares the full AD#20
    pair and the tail stores AL#20: only a passed-through least makes
    (5.0 + 2^-30) - 1.0 come out 4.0 + 2^-30 (exact while the exponent
    is unchanged - pinned by DLoopd_LeastHalf_PassesThrough_Pin; the
    alternative "least := result bus" garbles it, "least := 0" drops
    it). Every previously executed single-XRES AD write keeps the
    both-halves semantics (the gate is the prefetch shape).
99. **The write-back tail's ORD pair convention**: the first plain ORD
    of the instruction writes the register-mode destination's MOST half,
    the second its LEAST (002251B carries B,AM#20, 002252B B,AL#20 -
    the OR-logic has no other way to address the halves).

### Results

- `DTwinXblFamilyOracleTests`: D MULAD register + memory operands
  oracled vs the functional CpuND500 (clean values - the functional D
  path drops 2 mantissa bits by design, so full-precision is HOST-MATH
  micro-only, the same split as D DIV3/ADD3); D LOOPI 1.0->4.0 limit
  3.0 (3 passes) + not-taken; D LOOPD 5.0->1.0 limit 2.0 (4 passes) +
  not-taken; memory-index forms with the 8-byte write-back pair
  byte-checked on both engines; the item-98 least-pass-through pin.
- Golden sweep: the D rows unlocked exactly 20 vectors - measured
  **9933/276/17990**, diverge total UNCHANGED (the one ARITHMETIC_mulad
  diverge is the pre-existing F4 case); MatchFloor ratcheted 9913 ->
  9933.
- Entry 000660B stays OPEN (no new evidence surfaced - the full
  milestone-15 elimination stands); items 89/90 untouched.

Suite after milestone 19: package **221/221** green (213 + 7
DTwinXblFamilyOracleTests + the converted probe); Emulated.Tests.ND500
full suite **2153/0 (9 skipped)**, zero regressions.

## Milestone 20 - F LOOPI (the last LOOPI/LOOPD family member) and the D inline constant (2026-08-18)

**F LOOPI (176434B :B / 176441B :H -> entry 000307B)**: entry word
`A,AM#6 D,AM#20 ORB TYP,F EX,CTF XRES F,NAND 42242B` - the exact
F LOOPD shape (000312B) with the INCREMENT constant AM#6 (+1.0)
replacing A,-1: AM#20 := index + 1.0 (EA1INH keeps EA1 on the index).
Body 002242B (EX,DIFF of the new index vs the op2 limit) -> 002243B
BSEL=700 collect + SET COND,MSORZ (continue while index <= limit - the
increment-loop mirror of F LOOPD's COND,MSGN) -> the SHARED
integer-LOOPI tail 002254B `PRF,CEOPT JMPNS 42323B` + the 002323B ORMEM
write-back (the milestone-18 TYP,F register redirect) into the item-83
exit. NO new machinery - two map rows only (opcodes 0xFD1C/0xFD21 from
the functional variant table). Oracled register + memory index, taken/
not-taken, :B and :H (FLoopiDConstantOracleTests).

**D inline constants (address code 0xCC, 8 data-part bytes)** - the
decoder used to throw; no executed path had ever delivered one. The
carve: the microcode has NO conversion words on any D operand path -
op2's least always arrives via a `MEM,RD1 at EA+4 MV,DTOXBL` word that
is STALE-EA for a constant, and the ORB delivery runs AFTER it in word
order. So the OR-logic itself owns both halves of a constant D operand
(item 100): the MOST word on the ORB delivery, the LEAST onto the float
bus's XBL latch at the same delivery (DoubleXbl shape and the pair
shape's op2), or on the second ORB step (the pair shape's op1 -
001157B). Widths per ND-05.009.4 Table 13 row D: **:D (8 bytes) = NC**
(the pair IS the operand), **:W/:F (4 bytes) = 32LZ** (least half
zero-filled - what the decode leaves in ConstantLeast), **:S/:B/:H =
CDF** (convert to double float) - UNMODELED, no executed path, and the
functional CPU is NOT a valid oracle there (SignExtendConstant's D arm
returns the raw value "for simplicity"). An 8-byte constant reaching a
non-double row is Table 13's IOS trap - not modeled, the delivery
throws.

**Two NEW functional-CPU discrepancies pinned** (functional untouched -
read-only answer key):

- `DLoopd_ConstantLimit_KnownFunctionalCpuDiscrepancy_Probe`: the
  functional Loopd/Loopi read an F/D CONSTANT limit through
  ReadOperandAsIeeeFloatOrIntConstant = `(int)ReadOperandValue(op, W,
  4)` (the C reference's integer-constant rule) - an 8-byte :D constant
  keeps only its LOW 32 bits (2.0:D -> limit 0.0 - the functional loops
  forever). The classic microcode compares the raw delivered pair
  (002263B EX,DIFF DOUBLE, Table 13 NC).
- `DAdd3_WordConstant_32LZ_KnownFunctionalCpuDiscrepancy_Probe`: a :W
  constant under a D instruction is Table 13's 32LZ (the 4 bytes are
  the MOST word); the functional's raw-return lands them in the LEAST
  half (a denormal-tiny D).

### Milestone-20 INFERRED items (continuing the list)

100. **A CONSTANT D operand's least half is delivered by the OR-logic**
     - onto the XBL latch at the most-word ORB delivery (DoubleXbl, and
     the DoublePair op2), or as the second ORB step (DoublePair op1);
     the stale-EA MV,DTOXBL reads (001160B/002245B/002262B and the
     DoubleXbl entry words) are harmlessly overwritten because the ORB
     word follows them. The same inference family as items 84/96;
     pinned by the D ADD3/D MULAD constant oracles (both operand
     positions) and the D LOOPD constant-limit micro pin.

### Results

- `FLoopiDConstantOracleTests` (9 tests): F LOOPI register/memory/:H
  oracled vs the functional CpuND500 (4/4 match); D ADD3 :D constant as
  op1 (pair two-step) and op2 (XBL-latch consumption) with memory dest,
  D MULAD :D constant x - all RunBoth matches; D LOOPD :D constant
  limit micro-pinned (4-pass count + exit value + fall-through P) plus
  the two discrepancy probes above.
- Golden sweep UNCHANGED at **9933/276/17990** - the 189-file corpus
  contains no F LOOPI or D-constant vectors; MatchFloor stays 9933.
- A D REGISTER destination for the 3-operand D collect (001106B ORD
  pair write to Dn) remains unmodeled (pre-existing
  ExecuteDestOperandWrite gap) - the constant tests use memory dests.

Suite after milestone 20: package **230/230** green (221 + 9);
Emulated.Tests.ND500 full suite re-verified (see the milestone log).

## Milestone B3 - the last MMS deferrals: FAS2, the DSTS detail bits, the ALT prefix (2026-08-18)

Closes all three items the milestone-6b section left open. Everything below was
read off `CONT-STORE-10611.LISTING.TXT` and the NEC-01 / ND-05.009.4 register
tables FIRST; every claim is graded.

### Target 1 - FAS2, the SEQUENTIAL TSB

**The hardware rules (PROVEN, NEC-01 verbatim):**

- §3.17.8.13: "Two buffers, each contains 1024 14-bit page addresses ... Each
  buffer has two parts. Bit 5 (HX8) ... selects which part to use. Each part is
  divided into two sections. The lower section is addressed by a hashing
  algorithm, and the upper is addressed sequentially."
- §3.17.8.8 PROCC bit 6 FAS2 = "Enable use of sequential TSB (SNSB)".
- §3.17.8.14 ISTSB/DSTSB = "Top of sequential buffer. 0 means that the
  sequential buffer is empty, 0377 means that it is full (255 entries).
  ISNSB/DSNSB must be set and updated by software (micro program)."
- §3.17.8.2 bit 13 FAS2A = "Match not found in sequential TSB, if TSB fault.
  Sequential TSB is accessed only if TSEF = 1 and if FAS2 = 1 (in IPROCC/DPROCC)
  and if USED = 0 (in actual hashed TSB entry)". Bit 5 USED is INVERTED
  ("0: Used"), so "USED = 0" = the hashed slot is OCCUPIED = a hash COLLISION.

**What the REAL microcode does (PROVEN - the data walker, octal):**

```
012152/ ALU,AND A,AL#33 B,BM#15 COND,MZRO NEXT SET      # DMSTS bit 13 = FAS2A
012153/ ... D,DSCFA C,SEQ NEXT F,JMP 12164,6            # FAS2A set -> 012164
012164/ ALU,AND A,XD,MISTAT B,BM#17 COND,MZRO NEXT SET  # MISTAT bit 15
012165/ ... D,DSCFA C,SEQ NEXT F,JMP 12170,6            # bit 15 SET -> 012170
012166/ ALU,AND A,XD,SARG B,AL#32 D,DPROCC ... 277      # CLEAR FAS2 (0277 = ~0100)
012167/ ALU,OR A,AL#32 B,BM#4 D,DPROCC JMP 12154,0      # + TSB-write -> the HASHED write
012170/ ALU,ADIR A,AL#35 D,DTSB                         # the SEQUENTIAL write
012171/ ALU_TRUE=17 CRY,ONE A,XD,DCINHLU D,AL#33 TYP,HW # scratch[6] + 1 = the new top
012172/ ALU,AND A,AL#33 B,BM#10 COND,MZRO NEXT SET      # bit 8 = 256 entries = FULL
012173/ ... D,DSCFA C,SEQ COND,PDONE NEXT SET F,JMPNS 12176,6
012174/ ALU,ADIR A,AL#33 D,DSCRF                        # store the new top in scratch slot 6
012175/ ALU,ADIR A,AL#33 D,DSTSB JMP 12160,0            # DSTSB := top, then the walk tail
012176/ C,SEQ COND,MZRO NEXT SET F,JMP 12403,0          # overflow -> 012177
012177/ ALU,FZRO D,DPROCC                               #   -> 012200+ = clear the WHOLE TSB
```

So the microprogram keeps its own copy of the DSTSB top pointer in **scratch-file
slot 6**, grows the sequential buffer by one entry per collision, and when the
counter's bit 8 sets (buffer full) it throws the entire TSB away and starts over.
That is the complete FAS2 semantics of this microcode.

**The engine now implements**: the TSB is 1024 entries = 2 parts x (256 hashed +
256 sequential); a hashed miss on an OCCUPIED slot with FAS2 on searches
sequential slots `0..STSB-1`; a sequential miss latches FAS2A on top of TSEF;
`D,ISTSB` / `D,DSTSB` really bound the search. New counters in `Mms.cs`:
`SequentialHits` / `SequentialMisses`.

**Executed** (`tests\Fas2AndStsDetailMilestoneTests.cs`): a translated 3START
whose context PROCC image carries FAS2 runs two loads whose logical addresses
collide in the hash. The first walks normally; the second faults with FAS2A and
the REAL microcode runs `012152 -> 012164 -> 012166 -> 012167 -> 012154`; both
loads deliver their values, TRAPN 41B, and `012170` is never touched.

**The honest limit**: the walk tail `012161` (`ALU,ADIR A,AL#32 D,DPROCC`)
RESTORES the saved PROCC image, so the FAS2 clear at 012166 lasts only for the
duration of the D,DTSB write - its purpose is to steer that write into the
HASHED section. The process keeps FAS2 enabled and the colliding entry REPLACES
the previous one in the hashed slot: on this hardware FAS2 buys nothing, which
is consistent with no SINTRAN-driven scenario ever turning it on.

### Target 2 - the DSTS1/DSTS2 hardware-fault detail bits

**Register meaning (PROVEN, NEC-01 §3.17.4.1 / §3.17.4.2)**: STS1 bits 0-3
memory parity per byte, 4-7 cache parity per byte, 8-9 cache module number, 10
memory timeout, 11 illegal partition, 12-14 cache-control parity, 15 cache clear
active; STS2 bits 0-7 = memory channel 0-7. STS1 bits 0-7 belong to ONE cache
module, selected by **CON1 bits 0-1** ("Select cache module no. for bits 0-7").

**The 44B/51B collector (PROVEN, 011172-011210; 011213-011231 is the
byte-identical instruction-side twin):**

```
011170/ A,BM#10 D,AM#30 JMPNS 11172,0                # AM#30 := BM#10 - 1 = 0377 (ALU code 0 = A-1)
011176/ ALU,ANDCB A,XD,DSTS1 B,AM#30 D,AL#33 TYP,HW  # DSTS1 AND NOT 0377
011177/ ALU,AND   A,XD,DSTS2 B,AM#30 D,AL#34         # DSTS2 AND 0377
011200/ ALU,OR    A,AL#33 B,AL#34 D,AL#33            # THE COMPOSITE
```

=> the record's DSTS halfword is **`(DSTS1 & 0xFF00) | (DSTS2 & 0x00FF)`**.

The collector's SECOND value is a CON1 module scan (011201-011207): AL#35 counts
4,3,2,1 into DCON1 (module select 0,3,2,1) and each pass does
`AM#30 := AM#30 SHL 8` (011203, EXFUNC=12 with short argument 10B),
`AL#34 := DSTS1 AND AM#30` (011204), `AM#30 := AM#30 OR AL#34` (011206). **The
accumulator IS the mask**, so the OR cannot change it: after four left shifts of
0377 the value is 0, for ANY DSTS1 content, on real hardware as much as here.
The record's collect-loop halfwords are structurally always zero - which
retroactively explains the milestone-6b observation "hw 25-26 = collect-loop
state (0)".

**The engine now implements** DSTS1/DSTS2 (and the I-side twins) as REAL
registers with the CON1 module multiplexer (`MmsChannel.Sts1Module[4]`,
`Sts1Upper`, `Sts2`, `Con1`). There is still no cache/parity model, so they read
0 in every scenario - but they are now INJECTABLE, and
`Collector_ComposesDsts1Upper_Or_Dsts2Low` injects `DSTS1 = 0x0C00`,
`DSTS2 = 0x0005` plus four distinct module bytes, drives the REAL
protected-store 44B route, and reads `0x0C05` back out of the answered record
with the collect-loop halfwords at 0.

### Target 3 - the operand ALT prefix (address code 0310B = 0xC8)

**PROVEN (ND-05.009.4 §8.14 + §5)**: `ALT(<operand>)` is a one-byte PREFIX in
front of the real address code. "If the operand specifies indirect addressing,
the indirect address is taken from the current addressing domain ... Only the
last memory access which actually fetches the data goes to the alternative
addressing domain." "Alternative addressing is illegal for register addressing
and constant operand addressing" (-> IOS). "Data will be taken from CAD when the
address code prefix ALT is used" - CAD = the alternative domain = DADOM
(NEC-01 §3.17.8.10), i.e. exactly the milestone-6b ALT-mode request.

**The engine now implements** the prefix in `Prefetch500.DecodeGeneralOperand`
(`DecodedOperand.Alt`): the operand's decode-time EA probe, its ORB value read
and its ORMEM / destination write present in ALT mode; the indirection-pointer
read deliberately does not. ALT on a register/constant operand, and a doubled
ALT, throw (IOS is not modeled). The milestone-6b MMOD bit-0/bit-1 machinery is
untouched and still covered by `AltModMilestoneTests`.

**Executed** (`tests\AltPrefixMilestoneTests.cs`): a translated 3START where the
MAIN domain has NO capability for data segment 0 and the ALTERNATIVE domain
(AM#14) does. `W1 := ALT(absolute 0x2020)` faults, the REAL walker takes its ALT
arm 012102-012104, and W1 ends up holding the alternative domain's data - with
`Regs.Mmod == 0` throughout (nothing pokes MMOD; the prefix is the only ALT
source). Without PAC on the ALT capability the same program answers TRAPN 44B
with ALTPV and PAMT = 0. The §8.14 indirect/final split is executed at the
channel level (pointer page mapped only in CED, data page only in CAD - the load
resolves only if the two accesses are split the way the manual says).

**Oracle**: `Oracle_AltPrefix_DecodeMatchesFunctional` = **6 match / 0 diverge /
0 unsupported** (load / add / store / record-short / absolute / local-indirect,
paging off) - this grades the DECODE, above all that the prefix byte is consumed
so P lands identically. The retired probe in
`DifferentialOracleTests.Oracle_Unsupported_Probes` dropped from 3 to 2 expected
UNSUPPORTED.

**KNOWN FUNCTIONAL-CPU DISCREPANCY** (documented, functional CPU NOT touched):
`CpuND500.Fetch.Prefixes.cs ProcessALTPrefix` returns the address unchanged and
says so in its own comment ("Note: Full implementation would temporarily swap
CED with CAD during memory access") - the functional CPU reads an ALT-prefixed
operand from the CURRENT domain. Pinned by
`AltPrefix_DomainSwitch_KnownFunctionalCpuDiscrepancy_Probe`. The oracle is
therefore valid for the ALT DECODE only; translated ALT cases can be added the
day the functional CPU implements the switch.

### Milestone-B3 INFERRED items (continuing the list)

101. **The ALT prefix reaches the memory request through the MMOD bit-0
     default-area line, driven by the 5018 prefetch.** No microword in
     CONT-STORE-10611 carries ALTMOD (bit 97 - grep-verified in milestone 6b),
     so the prefix cannot ride a microorder; MMOD bit 0 is "Alternative address
     area (default)" (NEC-01 §3.17.5) and MMOD's LIFETIME fits exactly - the
     restart tail 012544-012557 clears it, i.e. it is per-instruction-attempt
     state re-established at each decode. The engine carries the ALT-ness PER
     OPERAND (`DecodedOperand.Alt`) rather than as a sticky MMOD poke, which is
     strictly more correct for a multi-operand instruction with only one
     prefixed operand and is behaviourally identical for everything executed.
102. **MISTAT bit 15 reads 0, so the walker's sequential-TSB WRITE arm
     (012170-012176) is dead code on this hardware.** NEC-01 p.61 (the 5019
     board) lists "Micro status registers of 15 bits" = bits 0-14, so bit 15 has
     no defined source; the engine has read MISTAT as 0 since milestone 6 (item
     38). With that reading the FAS2A arm always takes 012166/012167 - clear
     FAS2, write the hashed section. If bit 15 ever turns out to have a source,
     the sequential write path is fully carved above and can be implemented
     against it.

### Results

- Package suite: **241/241** green (230 + 6 `AltPrefixMilestoneTests` + 5
  `Fas2AndStsDetailMilestoneTests`; the retired ALT probe moved, not lost).
- `Emulated.Tests.ND500` full suite: **2153 passed / 0 failed / 9 skipped** -
  zero regressions.
- Golden sweep untouched (no vector in the 189-file corpus uses an ALT prefix,
  FAS2, or a module-status injection).
- **Still deferred**: the DESC operand prefix (0xF0-0xF3) - now the last decoder
  throw; the IOS trap itself (an illegal ALT surfaces as a
  NotImplementedException instead of a trap record); a real cache/parity model
  behind DSTS1/DSTS2 (they stay 0 without injection).

## Milestone 21 - INFERRED items 89 and 90 adjudicated against REAL SINTRAN
## traffic (2026-08-18)

Both items had been parked since milestone 15 waiting for the real operating
system to drive the engine. It now does (RetroCore 369b146fc: both SINTRAN boot
gates pass), so they were re-opened and settled. Nothing in the engine was
changed - both verdicts confirm the engine and correct the DOCUMENTS. The
functional `CpuND500` was not touched; no discrepancy probe was needed because
the two engines AGREE on the instruction at the heart of item 90.

Companion write-up (evidence tables, the full instruction traces, the handed-back
corrections):
`E:\Dev\Ronny\ND500UC\docs\CARVE-ANSWER-ITEMS-89-90-ADJUDICATION-2026-08-18.md`

### Item 90 - RETIRED, REFUTED. The engine was right; the carve misread one byte.

**The claim under test** (item 90 as written): sub 1000066411's steps (c)/(e)
and sub 1000065112 perform "identity rewrites" of slot-1's page-table entries -
A[102..105] and A[pA] keep their values, A[100] unchanged - while the engine was
observed storing ZERO, with the disagreement left unadjudicated.

**Verdict: the writes ARE zero, and zero is CORRECT.** They are UNMAP writes.

The argument, in the order the evidence forces it:

1. **Sub 1000001755 takes its VALUE argument in R1.** Its first instruction is
   `1000001763  w1 =: b.34`, and both of its store arms write that local back
   out under `dmof`: `1000002343 w1 := b.34` / `1000002351 h1 =: r.0`
   (halfword) and `1000002360 w1 := b.34` / `1000002366 w1 =: r.0` (word).
   Its other two arguments arrive in the caller-built record (`r.24` = the
   slot descriptor pointer -> the callee's `b.24`, `r.30` = the page index ->
   `b.30`). PROVEN, `swapper-k01-pseg.asm` lines 308-372.
2. **Every "identity" call site executes the single byte `0o204` immediately
   before the call**, and the value-carrying calls do not:

   | site | preceding byte | value written |
   |---|---|---|
   | 1000067133 (step c, A[102..105]) | `1000067132 bi1 clr` | **0** |
   | 1000067267 (step e, A[pA..]) | `1000067266 bi1 clr` | **0** |
   | 1000065222 (65112, A[100]) | `1000065221 bi1 clr` | **0** |
   | 1000067006 (dir build, B[k] := PTE) | *(none)* | the PTE 1422 returned |
   | 1000067217 (the PROBE, T0[0] := F) | *(none)* | the PTE 1422 returned |

   The relay read `bi1` as an index register and wrote "none touch r1".
3. **`0o204` is CLR R1.** The swapper disassembler prints R1 in BI (bit) type
   as `bi1`; opcodes 0o204-0o207 = CLR R1-R4. Independent confirmation from the
   read-only functional oracle's own source: `Clr.cs:18` "BIn CLR (bit register
   clear) Hex 0x0084 + (n-1)". `DispatchMap500` maps 0x84-0x87 -> entry 000137B.
4. **The listing settles the WIDTH** - `CONT-STORE-10611.LISTING.TXT` line 97:

   ```
   000137/ ALU,FZRO ORD ORT JMPMAP PRF,EOP SLOW2 ST,SAVA ;
   ```

   No TYP field, so the ORD register write is the default 32 bits: CLR zeroes
   the WHOLE register whatever type prefix the assembler printed. The float
   twin 000140B *does* carry TYP,F - which is what makes the absence load-bearing.

**Semantics, now coherent:** 66411 borrows pages 102-105 (and the probe page pA)
from slot 1's table to build slot 6's two-level table, then zeroes slot 1's
entries for them; 65112 does the same for page 100 when it hands it to slot 4.
That is ordinary pager unmapping, and it explains the harness observation the
item recorded as a puzzle ("what keeps the slot-1 sweep from double-unlinking
slot 4's base") - there is nothing left to unlink because the entries are gone.

**Knock-on: the relay's chain requirement is WRONG and must not be re-adopted.**
`FN5-COMPLETION-STAGING-CARVE-RELAY-2026-08-17.md` says "slot-1's sweep will find
identity PTEs {102,103,104,105,pA} ... all those halfword values must be in the
[0o224370] chain". They are zero, so they must NOT be. The harness's small closed
world (free chain = indexes 1..19) was right by accident and is now right on
purpose. That file lives in NDInsight and is outside this package - **handed back**.

**Pins:** `tests\ClrR1UnmapWriteBackTests.cs` (CLR R1 zeroes all 32 bits and
touches no other register - agreed by BOTH engines; and R1 survives an ordinary
instruction, so the zero comes from `bi1 clr` and nothing else), plus the
cell-level assertions added to
`SwapperAttemptTests.SwapperN5Swap_Fn22B_SetConfig_ThroughJumpgTable`:
A[100]/A[102..105]/A[pA=108] are ZERO **and** the no-`bi1 clr` probe store at
1000067217 DID land its real value in T0[0] - the discriminator, so a future
engine bug that zeroed everything would still go red.

### Item 89 - PARTLY RETIRED. One element PROVEN against the real machine; the staged VALUES stay UNKNOWN.

**What the real traffic gives** (measured 2026-08-18 on real SINTRAN III VSX/500 L
off `D:\BIGDISK0-L-JULY.IMG` with CONT-STORE-10611 installed, CpuND500UC behind
the 3022; two reproducing runs - see
`E:\Dev\Ronny\ND500UC\docs\CARVE-ANSWER-REAL-SINTRAN-VS-HARNESS-REPLIES-2026-08-18.md`
§1.5 / §2.1):

- SINTRAN's ENTIRE pre-3START delivery through the mailbox is 8 x 13B RESIRD,
  43 program pages (`0x0005A000`-`0x0006F7FF`), **exactly ONE data page**
  (`0x00024800`, 2048 bytes), 12B cache, 21B 3WREG (44 context cells), 20B 3RREG
  (53 back), 3 x 17B deposits, 23B 3START. It maps no DSEG BSS and writes no
  Table-A world.
- Its first work order at cold start is **fn 5 (MSWIN)** - the very function
  item 89 stages for.
- The real swapper then wrote this trap record: STOPR 2, TRAPN 46B, failing
  program address `0x08007B14`, failing logical data address `0x0807679C`,
  micro status 402B; SINTRAN printed PAGE FAULT / "Contents of data page pointer
  = 0" and killed the ND-500.

**The finding: `0x0807679C` is DSEG page 236** (`0o1663634 = 0x7679C =
236*2048 + 0x79C`) - the exact page, and the exact 32-bit address, the
milestone-15 harness had already recorded at sub 1000075410's free-page probe
park before it staged that page (the comment sat in `SwapperAttemptTests` at
`DsegPage236Phys` all along).

**THE FIRST DRAFT OF THIS SECTION GOT THE VERDICT WRONG, AND THE ERROR IS WORTH
KEEPING ON THE RECORD.** Re-running the fn-5 drive with page 236 unmapped
reproduced the real boot's trap record in four fields (STOPR 2, TRAPN 46B,
program address `0x08007B14`, logical address `0x0807679C`, status 402B; only
the physical segment number differed, 4 vs 1, a per-installation PST
assignment). That looked like independent corroboration. **It is not.** The
gate-2/3 boot is real ND-100 code + real microcode + `CpuND500UC`, and the trap
record in that boot was written BY THE ENGINE. Harness and boot share the
engine, so a four-field match proves only that the engine fails the same way
twice. Any argument that cites that boot to validate the engine's own trap
record is double-counting.

**What the LISTING says, which is what actually settles it.** The faulting
instruction is not a data reference at all:

```
1000075416: w1 :=      $763634
1000075424: by1 laddr  $1000700000+          <- 0x08007B14 = 0o75424
```

and `0o1000700000 + 0o763634 = 0x0807679C` exactly. `by1 laddr` (0o177044) is
BY1 LADDR -> entry **000442B**, whose word is (listing line 292):

```
000442/ ALU,ADIR A,XD,DLADDR D,AM#20 COND,DATOP JMP SET SLOW2 W,PMEM 2774,0 ;
```

Raw fields (`.DETAILS.TXT` word 000442, CS6 = `0o40000`): **MEMRQ (bit 98) = 0,
MEMWR (95) = 0, MEMMV (96) = 0.** The address is read back from the DMM's
presented-logical-address latch DLADDR.

**A3's stronger leg, which beats the one above and is adopted here:** across ALL
14 words of the family - entries 000442B-000450B (listing lines 292-298) and
their seven tails (lines 1534-1547) - there is no MEM field and, decisively,
**no ORB anywhere**. The operand's VALUE is never delivered to the microcode at
all. Neighbouring load entries do carry ORB. A read whose value goes nowhere
would be pointless, so no read is being asked for. The seven tails end in ORD /
D,X#0..X#3 / D,R / D,B, matching Wn LADDR / RLADDR / BLADDR one for one - the
family is established per entry, not extrapolated from one.

**A W,PMEM objection that must not be re-raised:** `W,PMEM` on 000442B does NOT
imply an operand fetch already happened. Entry 000426B carries BOTH `MEM,RD1`
AND `W,PMEM`, and 000436B uses `W,MEM` - so W,PMEM is a pipeline interlock that
coexists with issuing your own read. It says nothing either way.

And taking the address of an UNMAPPED page is precisely what sub 1000075410
exists to do: it is the FREE-PAGE PROBE, hunting the first zero PTE. The heap
head it builds (`[0x14D00]` = 0x8076810) LIVES in page 236 and is handed to
SINTRAN rather than dereferenced - the only mechanism available to a pager.

So the page fault was an **engine defect** in the decode-time EA probe, which
was translating for real where the microcode asks for no access. A3 fixed it
2026-08-18 (the LADDR address-only work in `Prefetch500`/`Mms`).

**Grade: INFERRED (strong), NOT proven** - joint verdict with A3, and the limit
is worth stating precisely. What the bits PROVE is that the MICROCODE issues no
data access (MEMRQ = 0, no ORB, 14 words). What stays inferred is that the real
5018 PREFETCH does not fault while presenting the address to the MMS - the
listing constrains the microcode, not the prefetch hardware, and no manual
consulted settles it. Two legs of the argument are engine-INDEPENDENT (they
never cite the engine's own trap record): the static disassembly showing both
operands are inline constants, and SINTRAN's page tables - written by the ND-100
and only read by our walker - genuinely leaving that page zero, verified cell by
cell.

**Executed after the fix - and this is the real result.** With DSEG page 236
still UNMAPPED, fn 5 now runs its entire spine to `set1 [0x14CFC]; ret`,
reaching a state indistinguishable from the staged variant: `[0x14CFC]` = 1,
`[0x14D04]` = 0x100ED, `[0x14D00]` = 0x8076810, identical slot descriptors,
identical zeroed `Q[]` cells, **156,327 instructions in both**. The two
`[Test]` entries therefore share every assertion; the identity IS the pin
(`Fn5_Dseg236Unmapped_CompletesIdentically_LaddrIsAddressOnly`).

**What this does to item 89:**

- The staging element "DSEG BSS page 236 mapped writable, supplier uncarved" is
  **RETIRED, and the question dissolves rather than being answered**: nothing
  ever needed to supply that page. The harness mapped it to work around an
  engine defect, and item 89 recorded the workaround as if it were a fact about
  SINTRAN. Grade: **PROVEN** (listing + executed both ways).
- Correspondingly, the real SINTRAN boot's "The Swapper stopped" was **our
  defect, not SINTRAN's behaviour and not a missing page**. This replaces open
  item 1 of the real-SINTRAN carve answer ("whether the page *should* have been
  mapped - UNKNOWN") with a definite answer: it should not have needed mapping,
  and the swapper should never have faulted.
- The "ITOSWP word-7..127 wholesale copy is the best-supported vehicle" clause is
  clarified, not refuted: ITOSWP is MON 60B subfunction 076B "MESSAGE TO
  SWAPPER" and can only supply the SWMSG fields. It was never a candidate for
  the DSEG-side Table-A world.
- **STILL UNKNOWN, honestly:** the VALUES of the staged Table-A world (slot
  descriptors, Q[100]/Q[102..105]/Q[108], the segment record), and whether the
  other staged BSS pages (108/112/237-240) are equally unnecessary - only 236
  was tested. The real boot never got far enough to show any of them.

**What would settle the remainder** (specific, not a wish):

1. **Re-run the real SINTRAN gate-2/3 boot now that LADDR is address-only.** The
   defect that ended it is gone, so the real swapper should get further than
   `0x08007B14` for the first time. That single re-run is worth more than any
   amount of harness staging, and it is cheap - the fixture already exists.
2. An engine instruction trace of that boot from the resume at P `0x08008255`
   onward, logging every DSEG read the fn-5 body makes with address and value.
   It dumps the live values of exactly the cells item 89 stages.
3. Drop each remaining staged BSS page (108/112/237-240) one at a time in the
   harness and see which are load-bearing - the same experiment that retired
   236, and it costs 325 ms per page.
4. **A caveat that must not be skipped:** the measured delivery is everything
   that crossed the 3022 MAILBOX. If SINTRAN can also reach ND-500 memory
   through a shared-memory window on this configuration, a mailbox trace cannot
   see it and "SINTRAN writes nothing else" is only INFERRED. Closing that needs
   a write-watch on ND-500 physical memory during the boot - NDBUS/boot lane,
   **handed back, not made here**.

### Milestone-21 INFERRED items (continuing the list)

103. **The three `bi1 clr`-preceded 1755 calls are page-table INVALIDATIONS**
     (semantic reading, one level above the proven mechanics). That CLR R1
     makes the stored value 0 is PROVEN (item 90 above); that the *purpose* is
     unmapping a page slot 1 no longer owns is inferred from the surrounding
     flow - each zeroed entry names a page 66411/65112 has just installed in
     another slot's table. No manual states it and no SINTRAN source was found
     that does.
104. **SINTRAN maps no swapper DSEG BSS at all** (so page 236 was never going
     to be mapped, and - now that LADDR is address-only - never needs to be).
     Supported by the measured delivery (one data page, no page-table writes)
     and by the pre-existing harness observation that the live boot never
     delivers DSEG content (`SwapperAttempt_ZeroDseg_Faithful`); NOT proven,
     because only one pack and one cold start were measured, and only through
     the mailbox. The DEPENDENT half - that the swapper's free-page probe is
     *supposed* to walk unmapped DSEG looking for a zero PTE - is PROVEN
     separately by entry 000442B's MEMRQ = 0 and by fn 5 completing with the
     page absent.
105. **The cold-start work order fn 5 is the normal order, not a pack-specific
     accident** (carried over from the real-SINTRAN carve answer §1.6, which
     graded it INFERRED on one pack / two runs). Recorded here because item
     89's whole staging assumes fn 5 arrives against unbuilt tables, and the
     measurement now says it does.

### Results

- Package suite: **248/248** green, measured. Split by owner: 241 baseline
  + **3 from this milestone** (`ClrR1UnmapWriteBackTests` 2, plus the second
  `[Test]` entry on the fn-5 drive) + **4 from A3's concurrent LADDR work**
  (`LaddrAddressOnlyTests.cs`). The item-90 cell assertions were added inside
  the existing completion test, so they add no count.
- `Emulated.Tests.ND500` full suite: see the run log for this milestone.
- Golden sweep untouched by THIS milestone (no engine change here); A3's LADDR
  change is theirs to re-sweep.
- **Cross-lane note**: this milestone's item-89 tripwire went red the moment
  A3's LADDR fix landed - which is exactly what it was for. The red was the
  finding, not a regression.
- **Handed back, not edited here**: (a) the wrong "identity PTE" chain
  requirement in
  `E:\Dev\Ronny\NDInsight\SINTRAN\ND500\FN5-COMPLETION-STAGING-CARVE-RELAY-2026-08-17.md`
  (ITEM 1, the "66411 ORDERING" steps 3/5, and the knock-on chain list);
  (b) the ND-500 physical-memory write-watch in the NDBUS/boot lane needed to
  close caveat 4 above; (c) the re-run of the real SINTRAN gate-2/3 boot now
  that the LADDR defect is fixed (boot lane).

## Milestone 22 - the BY HCONV map hole (2026-08-18)

One instruction-coverage hole, closed from the listing and A/B-proven against
the real SINTRAN boot. Nothing to do with the MMS.

### The hole

With the LADDR address-only fix in (RetroCore ca4981c11) the real swapper ran
on past the load-address family and stopped here:

```
 *** FATAL SYSTEM ERROR ***
ND-500(0) error:      The Swapper stopped
ILLEGAL INSTRUCTION CODE
at program address:  1     77610B
```

77610B = 0x7F88, and `SWAPPER-K01.PSEG` holds `FD 4A ...` at that offset -
opcode 176512B. `DispatchMap500.TwoByte[0x14A]` had NO row, so the opcode took
the illegal entry 000453B (S2 bit 1) and the trap sorter wrote the record.

### What 176512B is: BY HCONV (byte -> halfword convert)

PROVEN - two independent chains meet.

**The listing side.** The conversion grid is entries 000401B-000441B
(`CONT-STORE-10611.LISTING.TXT` lines 259-291). Its layout is five
SOURCE-type subblocks of five entries each; inside a subblock the
DESTINATIONS run in the canonical type order BI, BY, H, W, F, D with the
source type removed:

| entries | source | destinations |
|---|---|---|
| 000401B-000405B | BY | BI, H, W, F, D |
| 000406B-000412B | H  | BI, BY, W, F, D |
| 000413B-000417B | W  | BI, BY, H, F, D |
| 000420B-000424B | F  | BI, BY, H, W, D |
| 000425B-000431B | D  | BI, BY, H, W, F |

Anchors already in the map: BY WCONV = 000403B (`ALU,BDIR BYTW`, the 3rd cell
of the BY subblock) and H WCONV = 000410B (`HWTW`, the 3rd of the H
subblock). Corroborating signatures across the grid: every subblock's FIRST
cell carries `COND,DATOP` (the BI destination), the F/D destinations carry
`EX,CTF` / `EX,CTF DOUBLE`, and the float SOURCES carry `EXFUNC=5` (CTI
truncated) with an overflow arm - which is the functional CPU's own
overflow-trap behaviour for F HCONV.

**The opcode side.** instructions.json numbers each convert mnemonic's
variants by SOURCE type in the same canonical order minus the destination, so
`hconv` variant 1 = BY. The functional `Hconv.cs` states the same grid
independently and lists `BY HCONV ... Hex 0xFD4A` outright.

So **176512B (0xFD4A) BY HCONV -> entry 000402B**, and the entry word is the
exact twin of its already-oracle-run BY WCONV neighbour:

```
000402B  ALU,BDIR BSEL=4 D,AM#20 ORB TYP,BY JMP PRF,PCONT SLOW2 W,PMEM 2701,0
000403B  ALU,BDIR BYTW   D,AM#20 ORB TYP,BY JMP PRF,PCONT SLOW2 W,PMEM 2702,0
```

with the continuation likewise the same word at halfword width:

```
002701B  ALU,ADIR A,AM#20 ORD TYP,HW MEM,RD1 MEMWR=1 MEMNBY=1 JMPMAP PRF,EOP
         W,MEM ST,SAVA PASSAA AA,EA2         (2-byte write)
002702B  ALU,ADIR A,AM#20 ORD         MEM,RD1 MEMWR=1 MEMNBY=3 JMPMAP PRF,EOP
         W,MEM ST,SAVA PASSAA AA,EA2         (4-byte write)
```

### The engine change it needed: BYTH, the third B-mux extension code

`BSEL=4` is not a mystery code. Appendix A of ND-30.013.02 (via
`microcode-500-def.json`'s B_OPERAND group) gives the family: "BYTW = bit 119
(byte to word), HWTW = bits 119+118 (halfword to word), **BYTH = bit 118 PLUS
bit 41** (byte to halfword - the extra bit 41 is as printed in the appendix)".
Bits 119-118 are BSEL bits 3-2, so the field is a complete 2-bit code
0 = none, 1 = BYTH, 2 = BYTW, 3 = HWTW.

Bit-level check against the image (`CONT-STORE-10611.DETAILS.TXT`):

```
uC: 000402 : 132000 000106 040430 000014 070000 077000 000000 002701 000000
uC: 000403 : 132000 000206 040430 000014 070000 077000 000000 002702 000000
                    ^^^^^^ word 2: 000100B = bit 118 (BYTH) vs 000200B = bit 119 (BYTW)
```

The image's 000402B carries bit 118 but NOT bit 41 (word 6 is 000000B), which
is why the disassembler prints the raw `BSEL=4` instead of the BYTH mnemonic.
Reading bit 118 alone as the byte-to-halfword extension is INFERRED item 106.

`CpuND500UC.Tick` now handles `bsx == 1`: sign-extend the ORB-delivered byte
and set the RESULT type to TYP,HW (2) - the entry word's own TYP,BY tags the
SOURCE width and must not re-truncate the extension, exactly as BYTW/HWTW
already widen to TYP,W (item 67).

This is load-bearing, not cosmetic: with the `bsx == 1` arm suppressed the new
oracle test reports 3 diverges (`W2=0000FF80!=00000080`, `S=1!=0`,
`mem[2040]=0000FFF0!=000000F0`) - measured, not assumed.

### Oracle

`SwapperFamilyOracleTests.Oracle_Hconv_ByToHalfword`: **7 match / 0 diverge /
0 unsupported** - register->register (negative byte, upper-register garbage,
positive, zero), memory->memory both signs (the continuation's MEMNBY=1 write
checked at 2 bytes), and constant->register (the swapper's own shape). Row
grade **OracleVerified**.

### How much further the swapper got - measured A/B on the real boot

Same fixture, same pack (`D:\BIGDISK0-L-JULY.IMG`), the only difference being
whether `TwoByte[0x14A]` exists:

| | ticks at `[after start-swapper]` | P | console |
|---|---|---|---|
| row ABSENT | 3,189,065 | 0x08007F88 | `*** FATAL SYSTEM ERROR *** / The Swapper stopped / ILLEGAL INSTRUCTION CODE at program address: 1 77610B` + `ND-500(0) CPU locked` |
| row PRESENT | 3,445,996 | 0x08008255 | no error of any kind |

+256,931 ticks, and the swapper now parks at 0x08008255 - which is not a wall
at all but the **main work-loop MON 377B self-announce** already carved in
milestones 10/11 (STOPR := 1 MOCALL, MCNO := 377B, argc = 4, argument
addresses [0x08012A28, 0x080240B0, 0x080240B4, 0x0801428C]). The MICFU
sequence gains a full extra resume round and ends `... 23B 24B 1B 1B` (SINTRAN
still polling a live ND-500) instead of `... 23B 24B` followed by the fatal.
Both boot gates pass either way - they never asserted on the illegal.

**Method note, per the standing rule:** the boot is the *demand* signal and the
*progress* measurement only. It cannot corroborate that the engine's HCONV
behaviour is right, because every record in it was written by the engine. The
correctness claims above rest on the listing, the DETAILS bit dump, Appendix A
via the def json, and the differential oracle against the functional CpuND500.

### Milestone-22 INFERRED items (continuing the list)

106. **B-mux extension code 1 (bit 118 alone) = BYTH, byte -> halfword sign
     extension, and the widened result's type is TYP,HW.** Appendix A names
     BYTH as "bit 118 PLUS bit 41"; the only user in this image (000402B)
     carries bit 118 without bit 41, so taking bit 118 alone as the
     byte-to-halfword code is the inference. What bit 41 does on a full
     Appendix-A BYTH is UNKNOWN - it sits in the external-unit field and no
     word in CONT-STORE-10611 sets it together with bit 118. The reading is
     what makes the 2-bit field complete (0/1/2/3 = none/BYTH/BYTW/HWTW) and
     is oracle-pinned end to end by BY HCONV; it extends item 67.

### Results

- Package suite: **249/249** green, measured (248 baseline + 1 new oracle
  test). No existing test changed.
- No hole remains visible from the real-SINTRAN boot: after this fix the run
  reaches the main work loop and cycles with SINTRAN's real 23B/24B handshake
  with no fatal, no trap record and no `NotImplementedException`. The next
  limit is the harness (it stops driving after `start-swapper`), not the
  engine - i.e. the milestone-11 verdict stands: what is left is PROTOCOL
  knowledge, not instruction coverage.
- **Deliberately NOT done**: the grid derivation now names 25 of the 30 convert
  cells, but only the demanded one was mapped. The other unmapped cells stay
  unmapped so they keep SURFACING at the illegal entry rather than silently
  executing an unverified row. Map them when something demands them, one
  oracle run each. The BI-SOURCE subblock (BI -> BY/H/W/F/D) is NOT inside
  000401B-000431B and was not located - open question, not a claim.

### Milestone-22 reproduction note (2026-08-18) - READ THIS BEFORE BELIEVING A RED

The milestone-22 numbers above were independently re-measured and they hold:
package suite **249 passed / 0 failed**, `Oracle_Hconv_ByToHalfword` **7 match
/ 0 diverge**, and the A/B with the `bsx == 1` arm suppressed gives exactly the
3 diverges listed.

They did NOT reproduce on the first attempt, and the reason is worth writing
down because it will happen again. Two separate sessions ran the package suite
against a **stale `RetroCore.CPU.Microcode.ND500UC.dll`**: the DLL on disk
was NEWER than `DispatchMap500.cs` yet did not contain the new
`TwoByte[0x14A]` row, so `DispatchMap500.Lookup(0xFD4A)` still returned
`Unmapped`, the opcode dispatched to the illegal entry 000453B, and the test
failed as

```
instruction did not retire within 64 microwords (parked at CS 11237B)
```

11237B is inside the TRAP SORTER (the region entered from 011232B
`D,TRAPCLR JMPNS 7764`), i.e. the budget was being eaten by the illegal-code
trap being written - not by a long instruction. A plain
`dotnet build -t:Rebuild` on the src project fixed it and the row appeared.
Confirming the state without guessing takes one command:

```powershell
$p='...\src\bin\Debug\net9.0\RetroCore.CPU.Microcode.ND500UC.dll'
$a=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($p))
$t=$a.GetType('RetroCore.CPU.Microcode.ND500UC.DispatchMap500')
$r=$t.GetMethod('Lookup').Invoke($null,@([int]0xFD4A))
[Convert]::ToString([int]$r.GetType().GetField('Entry').GetValue($r),8)   # -> 402
```

To make the next one self-diagnosing, `OracleRunner.RunMicro`'s non-retirement
exception now prints the **whole CS path** the run took plus the opcode and the
map entry it dispatched to. A dispatch problem is visible in the first hop
(`453 453 11022 ...` = straight into the trap sorter); a genuine long
instruction looks nothing like that.

## Milestone 23 - driving the real SINTRAN conversation past START-SWAPPER (2026-08-18)

Milestone 22 ended with "the next limit is the harness - it stops driving after
`start-swapper`". That is now measured rather than assumed, and the honest
answer is that the harness was only half the limit.

New gate: `Nd500UCSintranBootTests.Gate4_KeepDrivingAfterStartSwapper_MonRoundTripsContinue`
(same fixture, same `ND500UC_BOOT=1` opt-in, same July pack). It arms the
strobe trace AFTER `start-swapper` - so the 55k delivery strobes do not swamp
the count - then keeps the machine running through a scripted sequence of
ND-500 monitor commands, counting **closed MON round trips**: an ANNOUNCE
(microcode writes STOPR := 1 MOCALL and MCNO := 377B into the message) matched
by a CONTINUE (engine reads MICFU = 24B, 3MONCO).

### The parked swapper is the CORRECT steady state, not a stall

The swapper's work-request announce is the argc-4 MON 377B at PSEG
1000101077. SINTRAN replies to it **only** through 5ACTSWAPPER - "here is a new
work order", KFLIP = 0, NUMPA = 6 - carved from the NPL nucleus
(MP-P2-N500.NPL:2884; see
`E:\Dev\Ronny\NDInsight\SINTRAN\ND500\CARVE-ANSWER-N5SWAP-FN5-SWAP-IN-2026-08-17.md`,
addendum "the ND-100 reply protocol RESOLVED"). No ND-500 process means no work
order means no reply, by design. So "the engine keeps ticking on its own" was
never the right gate.

### What actually raises a demand (MEASURED, two driven boots)

| command | engine ticks it costs | swapper reached? |
|---|---|---|
| `status`, `list-swap-file-info ALL`, `memory-configuration`, `list-system-parameters`, `set-nd-500-available`, `give-nd-500-pages`, `take-nd-500-pages` | 155 each | NO - answered from ND-100 tables; the engine sees only the MICFU 1B version probe |
| `start-swapper` | ~269,400 | YES - 3 x MICFU 17B deposits, 23B 3START, announce, 24B, run on, re-announce |

`give-`/`take-nd-500-pages <n>` are additionally rejected by this monitor build
with `TOO LONG PARAMETER` when the count is on the command line.

### Result: 4 closed round trips, no fatal error, clean park each time

Four `start-swapper` commands with idle windows between them produced, in one
run: **8 announces / 4 continues = 4 closed round trips** (announces are always
2 x closed - the second announce of each cycle is the unanswered work request),
engine ticks 3,445,996 -> 4,523,618 (**+1,077,932**, i.e. 269,483 / 269,342 /
269,328 / 269,483 per cycle - stable to 0.06%), and after every cycle the
engine is back at `Mpc=011014B` (IDLE), `P=0x08008255` (the work-loop announce
return point), `S2=0` (no trap latched). Post-start MICFU sequence:

```
1B 1B  17B 17B 17B 23B 24B 1B 1B  17B 17B 17B 23B 24B 1B 1B
       17B 17B 17B 23B 24B 1B 1B 1B  17B 17B 17B 23B 24B 1B 1B 1B
```

The idle windows in between add 155-310 ticks and zero round trips - the
control measurement that shows the park is real and quiet.

### The actual blocker for an OPEN-ENDED conversation

Not the harness and not the engine: **this pack has no ND-500 domain to run.**
`list-domain` answers

```
DESCRIPTION FILE ERROR: DESCRIPTION-FILE
NO SUCH FILE NAME
```

- user SYSTEM has no `DESCRIPTION-FILE:DESC`, so there is not one domain to
place or start, and therefore never a 5ACTSWAPPER work order. Getting a domain
onto the pack (the HELLO.DOM goal) is the next milestone's work; until then
`start-swapper` is the only demand signal the machine offers, and the gate
measures exactly that.

## 2026-09-05 - P during an instruction body, and trap restart (INFERRED items 100-102)

100. **P is not moved by operand consumption.** Only `AD,PC` moves the hardware P
     during a body (CALL 002344B, ENTT 011735B, the MOCALL writer 010527B, the
     0-operand system ops' explicit +2 at 007530B). The engine still advances
     `Regs.P` at decode and PCONT, so the stand-in is: at the trap-force word
     000627B, a trap raised before this instruction's `AD,PC` presents
     `Prefetch.FaultRestartStart` as P (`Prefetch.AdPcSeen`). Measured need:
     cpu-stat's STO inside GETB recorded GETB+3 and RETT never retried GETB.
101. **A page fault inside a locally invoked trap handler's ENTT restarts the
     TRAPPING instruction, not ENTT.** The dispatch 011622B-011630B never writes
     P, and a restarted ENTT would meet 011370B's `AM#37 := -1` and take the ISE
     arm. `Prefetch.FaultRestartStart` stays on the trapping instruction across
     the 011626B dispatch. Pinned by `EnttFaultRestartTests`.
102. **The MM rollback survives a mid-body PRF,CLEAR.** ENTT's 011666B clears the
     prefetch while its frame build is still writing; `Prefetch.BodyInFlight`
     (cleared only at a process switch) gates the rollback instead of
     `HasInstruction`.

With 100-102 `Gate5_PlaceAndRunCpuStatDomain_UserProgramExecutes` passes on the
microword lane (2026-09-05): four STO cycles, GETB retried each time, the full
cpu-stat report printed. Log kept at
`%TEMP%\nd500uc-loadlog-CPUSTAT-PASSES-2026-09-05.txt`.
