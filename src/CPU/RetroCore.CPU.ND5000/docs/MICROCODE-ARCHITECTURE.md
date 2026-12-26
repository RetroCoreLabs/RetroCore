# ND-5000 Microcode: Architecture, Sections, and Implementation Status

What the ND-5000 (SAMSON) microcode actually is, how it is laid out, which CPU units it
drives, and — measured, not assumed — what this emulator implements, what it fakes, and
what it does not implement at all.

Subject: the preserved **MICRO-5800-B30** control-store image (16384 x 128-bit words).

## Evidence grades

Every claim below carries one. **Do not upgrade a grade without new evidence.**

| Grade | Meaning |
|---|---|
| **[V]** | Verified: read out of the image/listing, or observed by executing the real microcode in this emulator |
| **[M]** | Manual quote, with citation |
| **[D]** | Derived: follows from a label name, a field name, or arithmetic — not directly observed |
| **[OPEN]** | Unknown. Not guessed at. |

---

## 1. The microword

128 bits per word, 16384 words, big-endian in the `.DATA` file [V]. The field partition is
generated from `tools\microcode-5000-def.json` and is proven to cover all 128 bits exactly
once, with decode->re-encode reproducing every word of the real A30 and B30 images
bit-exactly (32,768 words total) [V].

| Bits | Field | Purpose |
|---|---|---|
| 127-122 | ALU_TRUE | 4-bit ALU op + 2-bit carry select, condition-true path |
| 121-116 | ALU_FALSE | same, condition-false path (selected by COND_ALU) |
| 115 | EXUC | execute-unconditional "sneak" cycle during a pipeline break |
| 114 | COND_ALU | enable the conditional-ALU pair |
| 113-111 | Q_REG | Q register op (hold / load / shift / rotate / divide-step) |
| 110-103 | AAP_CTRL | AAP type (3 bits) + operation (5 bits) |
| 102-101 | TIMING | cycle-time selection (SLOW1/SLOW2) |
| 100-98 | DATATYPE | operand width; value 7 = "take type from the instruction" |
| 97 | OR_ENABLE | enable the OR-logic for operand/destination selection |
| 96-89 | A_OP | A-operand select: 3-bit group + 5-bit register |
| 88-84 | B_OP | B-operand select |
| 83-76 | DEST | destination: 3-bit group + 5-bit register |
| 75-72 | STATUS | status/flag control (K ops, ST,SAV*, ST,ACC*, TE loads) |
| 71 | IXC_INCR | index counter increment |
| 70 | LC_DECR | loop counter decrement |
| 68-65 | SEQ_TRUE | sequencer type + stack op, condition true |
| 64-61 | SEQ_FALSE | sequencer type + stack op, condition false |
| 60 | INVSEQ | invert the condition for sequence selection |
| 59 | CSAVE | push the test condition onto the saved-condition pair |
| 58-53 | TESTOBJ | which condition to test |
| 52-51 | ABR | alternative branch control |
| 50-48 | TBC | target branch cache control |
| 47-44 | GET | instruction/operand fetch control |
| 43 | STOP | stop microprogram execution |
| 42 | AAPSYNC | wait for AAP ready |
| 41 + 34-32 | MEMORY | memory request type (split field) |
| 39-38 | EA_SAVE | which EA register to latch |
| 37 | MEMOT | memory request if data operand |
| 35 | ADACT | address-arithmetic activate |
| 31-0 | LARG / ABS_ADDR / SARG / AA / AB / SCAL / ORCON / MARG | overlaid argument + address-arithmetic + OR-control fields |

The low 32 bits are heavily overlaid: `LARG` (32-bit constant) occupies the whole of it,
`ABS_ADDR` (jump target) sits at 31-16, and `SARG`(15-0) overlaps `AA`(15-13) / `AB`(12-9) /
`SCAL`(8-6) / `ORCON`(5-0) [V]. **A tool that inserts a "default" AA/AB will silently corrupt
SARG** — this has already caused one class of test bug.

### Measured control-flow shape [V]

Scanned across all 16384 words:

- `SEQ_TRUE` type: **JMP 15484, RETURN 553, NEXT 313, JMPREL 34.** The microcode is
  overwhelmingly explicit-jump; almost every word names its successor.
- **STOP words: 10.** Halting is rare and deliberate.
- **EXUC words: 345** — the "sneak" cycle that executes the word at `ABS_ADDR` during a
  pipeline break. This is how constants are fetched (the constant-word trick).
- **ADACT words: 2905** (17.7%) — address arithmetic is pervasive.
- **OR_ENABLE words: 1079** (6.6%) — the operand-resolution logic used by macro
  instruction bodies.

---

## 2. Control-store section map [V]

3432 labels extracted from the `.LABE`, boundaries confirmed against the listing. Filler is
the exact word `ALU,FZRO ALUF,ADRC A,BM00 B,X1 T,JMP ... [ADDR=ILLEG]`.

| Octal | Name | Contents |
|---|---|---|
| 000000-000013 | **Reset / hardware vectors** | SAMSON (reset), VERSION, LOOK_HARDWARE, HWF, POWER_FAIL, CPUMODEL, SIM_EXEC, SIM_BP, trace-memory hooks |
| 000016-000037 | **Idle entry + configuration constants** | GOIDLE; then EXUC-readable constant words: OFFSET, PSTBASE, WIP_PGU(+SIZE), NKMB_POINT, SAMSON_CPU, START_MESS, ZERO_P; MACRO_START*/MACRO_INIT |
| 000044-000057 | Descriptor access vectors | DESC_X1..X4 _RD/_ADL/_WD, one word each |
| 000060-000077 | CMIS00-CMIS17 vector table | 16 one-word entries |
| 000100-000106 | **Trap vector + stubs** | TRAP -> TRAP_SAM; NOTHING, FATAL, DUMMY, DUMMY_2, DUMMY_1, DUMSC14 |
| 000107-000177 | dead | 57 filler words |
| 000200-003011 | **Macro-instruction entry-point table** | see section 4 |
| 003012-003377 | Operand/descriptor helpers | DESC_*, ILL_INDEX, ILL_OP_SPEC, INS_SEQ_ERR, CONV_TO_*, shift/bit primitives |
| 003370-003777 | Bit-field tables + bodies | BFW_TAB, GETBF*, SWAPBI, CALL_MON* |
| 004000-004777 | Call / entry / return + block management | ENTS/ENTF bodies, GETB_1/FREEB_1, LOADMOD/STORMOD, MHOLE_* |
| 005000-005777 | Inter-CPU / NK message + buffer bodies | SEND_*, NKHOMEID, BUILTOWNER, NKRETSTS, MBF_W |
| 006000-010377 | **String / block instruction bodies** | BMOVE*, SMOVE*, SFILL*, SCOMP, SSCAN, SSPAN, SMATCH, SSPAR, SCHPAR |
| 010400-012177 | Register / context load-store | WPHS_*, LOADCT_*, READL_*, LOADRB/STORRB, LOADTOS |
| 012200-012577 | PGU/WIP + **RIOM body** | ZPGUBI_*, RWIPBI_*, RIOM_0 @012255, TRAP_FATAL |
| 012600-014177 | **Trap handling / trace machinery** | TRAP_CHECK, TRAP_IDC*, TRAP_S2_*, TRACE_*, TRAP_GEN*, TRAP_END, TRAP_PGFENA |
| 014200-014516 | Register save / RETT | SAVEREG_1, SAVEDINFR, RETT2 |
| 014517-014777 | **Boot / init / context switch** | INIT_SAMSON @014517, INIT_SAM_3/4, EXECUTE @014636, NEWCNTXT, CNTXTLOAD1 |
| 015000-016377 | **Mailbox (MSG_*) handlers + ACCP primitives** | MSG_LINK7, MSG_DMEMWR, MSG_IMEMRD, MSG_PHYSRD/WR, ACCP_READ @016371, ACCP_WRITE @016402, ACCP_WAITO/WAITI |
| 016400-017377 | **ACCP transfer engine + async trap decode + CPU model** | ACCP_XWRITE, ATRAP_CHK @016572, SCAN_ACCP @016554, TRAP_OCB*, ACCP_RDYW @017073, CPU_READ @017130, ADR_ATRAP @017377 |
| 017400-017777 | Hardware probe / simulator hooks | LOOK_HARD_2, LOOK_HW_WRITE, SIM_EXEC_1, POWERFAIL @017403 |
| 020000-020377 | Constant tables | ATANF_CONST / ATAND_CONST etc. |
| 020400-023777 | **Decimal / BCD package** | DES_IN*/DES_OUT*, PACKBCD, UNPACKR, COMPBCD, BCD_MPY |
| 024000-024377 | Divide + reciprocal table | DIVFI_*, DIV_INT @024120, DIVTAB @024300 |
| 024400-025777 | Shifts, monitor calls, **IDLE** | DES_SH_*, TRAP_SWAP_*, CALL_600, OCB_CLNUP, IDLE @024670, GIVEINT @025422 |
| 026000-027377 | **Transcendental functions** | SIN/COS/ASIN/ACOS/ATAN, ALOG*, XREDU_*, REMD |
| 027400-027647 | Float/decimal loop + AP glue | FLOOP_COMM, DLOOP_H, APFUNC_V |
| 027650-027777 | **AP/vector dispatch jump table** | ~88 one-word jumps into VF_*/VD_* |
| 030000-031377 | **VF_\* single-precision vector/FFT** | VF_SWAP, VF_CONV, VF_RFFT, VF_NMS_* |
| 031400-032240 | **VD_\* double-precision vector** | VD_MAX, VD_CVMUL, VD_TAPER |
| 032241-037777 | dead | 2911 contiguous filler words |

**Occupancy: 13,333 of 16,384 words are real (81.4%); 3,051 are filler (18.6%). Highest used
address 032240. The entire top 17.8% of the store is unused** [V].

Note the shape this reveals: roughly a third of the entire microcode is **mathematics** —
decimal/BCD, transcendentals, and the AP vector/FFT package (020400-032240). That is code
this emulator has never executed.

---

## 3. CPU internal units the microword drives [V]

The A-operand, B-operand and DEST fields are each a 3-bit *group* plus a 5-bit register.
The groups **are** the CPU's internal functional units. Complete inventory, extracted from
the field definitions:

| Group | Unit | Registers reachable from the microword |
|---|---|---|
| 0 | **BMG** — bit-mask generator | BM00-BM37: constant `1 << n`, A-side only. Plus `A,PXBM` (post-index bit mask) |
| 1 | **WRF** — working register file + ALU-adjacent | X1-X4, A1-A4, SC1-SC4, E1-E4, SC5-SC7/SC10, SC11-SC14 (24 registers); DATA (memory data-in), BMLC (`1 << LC`), Q, ALU,STS, ALU,TE; destinations add IXC, LC |
| 2/3 | **MMS** — memory management system, two banks | `DMM,*` (data) and `IMM,*` (instruction), plus `MM,*` writing both: PSTP, PUWP, LA, WR, CAP, PS, PHS, DOM, ADOM, MEM, PHYS, STS, WTSB, CTSB, CTRP, DIRTY |
| 3 (A) / 1 (D) | **SPEC** — special / hardware seam | MOD (modus); **AOB / AIB / AFLAG (the ACCP seam)**; AOBASR; caches: OC,DP / OC,AD / OC,CO / AC / IC / DCALA / DCADAT / MIB / CC / CLDCA / CLICA; LA / FLA / DLAH / OLAH2 / ACH / DACR; DPSDOM / IPSDOM; IAR / IRL / IDIR; trace: STRACE / ITRACE / ATRACE / DTRACE / CTRACE / CSTRC; TRPARM / TRPCLR |
| 4 | **MIC** — microcode control unit | MISTS, VECT (vector dispatch), RFA1/RFA2 (SRF address regs), STS, TE, CURR, CNT32 (free-running counter), BRK (breakpoint), RESTU; RF1/RF2/RF1D/RF2D (SRF indirect, D = post-decrement); SRF0-SRF17 direct. The SRF itself is **4096 words** [V — boot clears exactly (1<<12)-1] |
| 5 | **IDU** — instruction decode unit | TE, HL, LL (stack limits), LIMC, B2, STS, DPA, CSIT, AREG, IBUF |
| 6 | **IAC** — instruction address calculation | P, NPC, L, SP, S, Y, ILAR; SUML, DPA, CLKNPC/CLKP/CLKSP (reclock strobes) |
| 7 | **DAC** — data address calculation | B, R, EA0-EA3, DLAR, DPA, XFER, SUMB, REG04/REG05, LDRES; and the inline argument sources MARG (8-bit), SARG (16-bit), LARG (32-bit) |

Plus four units not addressed as register groups:

- **ALU** — 16 operations x 4 carry selects, width-masked by DATATYPE [V].
- **Q register** — 8 operations: hold, load-from-F, and six shift/rotate/divide-step modes [V].
- **AAP** — the arithmetic accelerator (floating point + integer multiply). 17 distinct
  `AAP_CTRL` values are used by the real image [V].
- **OCA** — the operand cache/address unit. Not a register group; it is driven implicitly by
  `GET`, `ADACT`, `AD_ARTI` and the OR-logic, and it decodes the macro instruction's operand
  specifier bytes.

---

## 4. Macro instruction dispatch: opcode -> microcode address

**The dispatch table is an IMAP PROM on the mother card, and no dump of it is preserved**
[M, manuals]. It holds, per opcode, an entry-point address plus ICHAR/OPTYP/RIN metadata. It
is **not arithmetic** and **not in the control-store image** — so it must be reconstructed.

Reconstruction status [V]: 1075 opcodes mapped, from 130 chapter-12 ground-truth anchors
(all reproduce exactly), 578 LABE-to-manual name matches, 312 naming-derived, and a set
added from the nd500x `instructions.json` opcode table (evidence tag `nd500x-json`).

The table is **many-to-one**: one entry with `TYP,DR` serves every integer width of a
mnemonic, because the operand data type comes from the instruction rather than the
microword. ~500 entries cover ~2500 opcode variants [V].

### The entry-point block is a variable-stride stub table [V]

It occupies **000200-003011**, and entries are **1 to 7 words** of inline code, not a fixed
stride:

| Entry | Words | Note |
|---|---|---|
| NOOP 000202 | 1 | a lone `G,OOPS` — dispatches the next instruction |
| LOADT 000206 | 1 | a complete one-word LOAD; the canonical OR-logic proof |
| COMP 000241 | 1 | |
| ADD 000267 / SUB 000270 | 1 each | adjacent, fall through to ADD2 |
| LOADBI 000203 | 3 | |
| CINDBY 001613 | 4 | |
| AXIF 001437 | 7 | |

Short instructions execute **entirely inside the table**; longer ones jump out to a body.
Unimplemented opcodes are filler words pointing at ILLEG, and there are ~20 such holes
inside the block [V].

Two-byte opcodes are stream byte `0xFF` followed by the second byte [V].

---

## 5. Entry points: how the microprogram is entered

There are exactly **three** ways in [V/M], and only one of them is a CPU-taken vector:

1. **CS 000000 (SAMSON)** — cold reset. Jumps to INIT_SAMSON at 014517.
2. **CS 000100 (TRAP)** — the single trap vector. Jumps to TRAP_SAM at 012545.
3. **CS 000005 (HWF)** — memory-error restart, *forced by the ACCP*: "the ACCP then stops the
   microprogram, performs a reset of the CPU and restarts the microprogram in the
   memory-error handler in CS-address 5" [M, ND-05.020.01:4103]. This is not a vector the CPU
   takes; it is the ACCP reloading the microPC.

`GOIDLE` at 000016/000017 is a warm re-entry that skips the cold-init stages, not an
asynchronous entry [V].

---

## 6. Boot: what startup actually does [V, executed end to end]

`BootTests.Boot_FromAddressZero_ReachesIdle` runs this for real, from CS 0 to IDLE.

1. **Wipe the SRF** (014517-014522). `LC := (1<<12)-1 = 4095`, `MIC,CNT32 := 0`,
   `RFA2 := 4095`, then a one-word loop writing zero through `D,RF2D` with `LCDECR` until
   `LCZ`. 4096 cells in 4096 ticks — this is also the proof that the SRF is 4096 words.
2. **Message/trace plumbing reset** (014523-014526): MSG_CLRADCO, ADR_MOD, MSG_ARMTRACE.
3. **INIT_FROM17** (014527-), the warm-boot join point:
   - **INIT_CLRSTS**: clears ALU TE, MIC,TE, IDU,TE, ALU STS, MIC,STS, IDU,STS; then
     `MIC,MISTS := (1<<8)-1 = 0xFF` [V]; pulses CLEAR / MM,CTRP / TRPCLR / TRPARM.
   - **INIT_REG**: installs the constant bank — `SRF1 := 0x66666666`, `SRF2 := 0x60000000`
     [both V, asserted in the boot test], SRF3-SRF7 derived masks, then MATH_CONST.
   - Cache and TSB clears: CLR_DC, CLR_IC, CLR_DTSB, CLR_ITSB; TRAP_ARM.
4. **FILL_CC / ZERO_INSTR** (014542-014551): a counted loop (~8192 iterations) poking
   `D,SPEC,MIB`, `LOADLA`, `D,SPEC,CC`. This is why the boot test needs a 200k-tick budget.
5. **System parameters and process zero** (014552-014563): ADR_SYSPAR, ADR_ASTBAD +
   ASTS_BADAP1 (first ACCP exchange), ADR_PROC0, SYS_READ, SYS_DATAF, WIP_PGU.
6. **MMS base registers** (INIT_SAM_1/3): `MM,PUWP := 3`, `MM,PSTP := 2` [V that they are
   written; the translation semantics are [D]].
7. **CPU_READ** (017130): the ACCP interrogation and CPUPAR report — see section 8.
8. **Mailbox activation and park** (INIT_SAM_4): reads START_MESS (0x2000), PRNOWR,
   UNLOCK_QUE, then jumps to **IDLE at 024670**. Boot complete.

---

## 7. Traps

**The trap system is the CPU's only asynchronous mechanism.** A pending trap forces
microPC := 0o100, which jumps to TRAP_SAM at 012545 [V].

Verified by execution [V]:

- **The bypass trio.** Trap numbers 44/46/51 octal bypass the enable byte and record their
  own number. `TrapTests.PageFault46_BypassesEnables_RecordsOwnNumber` drives real trap 0o46
  through the microcode and confirms TRAPN = 0o46 in the answered message.
- **Escalation.** An *ignorable* trap with no enabled handler anywhere (OTE/DIT all zero) is
  escalated by the real TRAP_FIND triage to **THM = 37 (0o45)**, "trap handler missing" —
  not to the injected number. This was initially misread as a bug in the emulator; the
  microcode was right.
- **The trap-shaped stop.** The microcode writes `STOPR = 2` (TRAPCODE) and the trap number
  into the process's own mailbox message, sets N5STA to an answered state, and rings the
  doorbell — all in microcode, with no ND-500 instruction involved.
- Trap machinery occupies 012600-014177 (TRAP_CHECK, TRAP_IDC*, TRAP_GEN*, TRACE_*).

`ISAMP` (GET value 3) is **not** an interrupt acknowledge. The Hardware Description defines
it as "Interrupt sample, which is used in long microcode sequences when **traps** can occur"
[M, ND-05.020.01:2444], and in the listing it appears only inside long string/block-move
loops (MHOLE_*, BMOVE*, SMOVE*) — it is a trap-poll point that makes those instructions
interruptible [V].

---

## 8. Interrupts: there are none at the CPU level

This is a negative result, and it is well supported [V + M + field definitions, converging]:

- There is **no** PIE/PID/PIL/LEVEL/interrupt-enable field anywhere in the microword.
- There is **no** `COND,*` condition that tests an external request line.
- There is **no** second vector address.

Everything asynchronous — ACCP messages, octobus kicks, power fail — is funnelled through
the single trap vector at 0o100. **Do not model an interrupt system.**

Independent cross-witness [D, classic ND-500, above the generation seam]: the NDIX Release-3
kernel hands the ND-100 an `intvec`/`trapvec` pair at FE_INIT so the ND-100 can *force* the
CPU into a context, and NDIX's own text calls it "a single interrupt vector associated with
I/O interrupts from the ND-100." That is a software convention layered on a **forced-context
primitive** (the same "reset + reload microPC" move the ACCP uses for the CS-5 memory-error
restart in section 5) — not evidence of CPU interrupt hardware. It corroborates this negative
result rather than contradicting it. The witness is a classic-generation (3022) kernel, so it
only bears on transport-independent facts like this one; its TAG/DATA-OUT transport mechanics
do **not** apply to B30 (which has no TAG registers at all — verified absent in the field map
and symbol table).

Interrupt hardware in this machine belongs to the **ACCP's MC68000**, not to the ND-5000:
"Autovector interrupt is used... there is only one interrupt handler for each of the seven
interrupt levels" [M, ND-05.020.01:3567]. The 16-level vectored interrupt system belongs to
the ND-120/ND-100 side [M, :1352].

Beware of false friends in the label file: `DFL_INT`, `FL_INT`, `DIV_INT`, `INTD`, `INTF`,
`EXINT`, `DINTC` are all **integer-conversion** routines ("convert to INTeger"), not
interrupts [V].

---

## 9. The ACCP seam: how messages get in and out

The Access Module is three microcode-visible registers [M, ND-05.020.01:3478]: **AOB**
(ACCP -> CPU), **AIB** (CPU -> ACCP), and **AFLAG** (status). ATRAP is a hardware trap line
from the ACCP.

### AFLAG bit map [V, from two independent identical decode trees in the microcode]

| Bit | Meaning |
|---|---|
| 5 | **OMESS** — the trap came from an octobus message |
| 6 | **ATRAP** — ACCP trap signal |
| 9 | **AOBF** — AOB full (data available from ACCP) |
| 10 | **AIBF** — AIB full (CPU's word not yet consumed) |
| 13/14 | power fail |

### Inbound — two paths, by CPU state [V]

**While executing:** the ACCP asserts ATRAP, the CPU takes an ordinary trap to 0o100, and
TRAP_SAM's first word points at `ADR_ATRAP`. "ATRAP is always set during asynchronous
messages to the microprogram (octobus kicks, etc.). ATRAP is not set when the microprogram
asks for data from the ACCP" [M, :3936]. Reading AOB clears AOBF **and** ATRAP in hardware
[M, :3484].

**While idle:** the IDLE loop at 024670 polls, each pass, *two* things [V]:
1. `SCAN_ACCP` (016554) — reads the **AFLAG hardware register** and tests bit 14 (power
   fail) -> TRAP_PWF, bit 5 (OMESS) -> TRAP_OCBAK, bit 6 (ATRAP) -> TRAP_OCBA.
2. A `RD,POF` of the `#CPUDF` mailbox halfword **in memory**; non-zero -> `ACTIVATE 024723`.

IDLE also arms traps via `D,SPEC,TRPARM` at 024701, so an ATRAP arriving during idle still
takes the trap path.

`ATRAP_CHK` (016572) is the same decode tree over a **latched software copy** held in SRF
cell 0o2024 (addressed by `ADR_ATRAP` at 017377), and it clears each bit as it dispatches.

**Classification of an inbound event** [V + M]:
- **ATRAP + OMESS** = octobus message. -> `TRAP_OMESS1` -> `OCB_DECODE` -> for a kick,
  `ACTIVATE` (lock queue, read SRF11, CNTXTSAVE, start a process). This is the wake path.
- **ATRAP without OMESS** = a message from the ACCP itself (the ACCP-MICROTRAP command).
  -> `TRAP_ATRP` reads AOB (which clears the trap) then does a `D,MIC,VECT` **vector
  dispatch** through a table at 016623 (SYS_REDEF / DEB_STOP / DEB_START; anything else ->
  TRAP_NOTREC).
- The microprogram must check ATRAP even when expecting a reply: "if ATRAP is set, the data
  in AOB is messages from the octobus (kick, etc.), which must be handled by the
  microprogram **before** waiting for the requested response" [M, :4099].

### The synchronous request/reply protocol [V, observed at boot]

`ACCP_RDYW` (017073) waits for AIBF clear, sets a MOD bit for the exchange, writes the
command via `ACCP_WRITE` (016402 — spin on AIBF, then `D,SPEC,AIB`), clears the MOD bit,
then `ACCP_WAITI` polls AFLAG until AOBF sets. Each reply word is fetched by `ACCP_READ`
(016371 — poll AOBF, read AOB).

**Multi-word replies carry no intervening command**: the ACCP refills AOB as soon as the
microprogram's read clears AOBF [V]. This is why `AccessModule` exposes an `OnAobRead`
event — a controller that only tops up on command would deadlock the boot.

Observed boot conversation [V]: commands `2` (three-word reply), `1` (three-word), `3`
(one-word), then the CPUPAR multibyte frame `SOMB 0x8030`, payload `04 06 83 01 00 38 0B D3`
(the `0x38` is the baked CPU model byte from control-store word 7), `EOMB 0x8020`.

### Outbound [V]

`GIVEINT` (025422) builds a message in the shared-memory FIFO, then at 025441 masks the
destination with `037400`, ORs in the command word **`100001` octal**, and calls
`ACCP_WRITE` — i.e. a single 16-bit word written to **AIB**. Bit 15 is the octobus "kick"
marker.

Whether that word goes to the octobus or to the ACCP itself is steered by the **ACCPTRAP**
bit in the modus register: with it clear, "all data sent from the microprogram to the ACCP
via the AIB register is sent directly to the octobus... no data checking or protocol
handling is done by the ACCP" [M, :3920]; with it set, the ACCP interprets the word itself
[M, :4075]. Loading AIB generates a level-4 interrupt to the ACCP's 68000 when kicks are
enabled [M, :4055].

**There is no CONTROL register / MAR / TAG-code activation on this path** — those belong to
the 3022 ND-100/ND-500 bus interface, which is a different generation [ABSENT in the
ND-5000 hardware description].

---

## 10. Implementation status — measured

Three tiers. The middle tier is the dangerous one.

### Tier 1 — implemented and validated by executing real microcode [V]

Sequencer (all 4 types + stack ops + INVSEQ), ALU (16 ops x 4 carry selects x width
masking), the flattened I/M/A/F tick, condition evaluation **including the one-word pipeline
delay**, the EXUC sneak-cycle rule, ADACT/EA-save address arithmetic, the OR-logic operand
resolution, memory READ/WRITE, the macro fetch/dispatch path, boot from CS 0 to IDLE, the
mailbox 3START launch, the trap path including the bypass trio and THM escalation, the ACCP
request/reply protocol and multibyte framing, and 20+ macro instruction families.

79 tests, all green.

### Tier 2 — decodes without throwing, but the semantics are absent or simplified

**These will not fail loudly. They will produce wrong answers.**

| Feature | What is modelled | Reality |
|---|---|---|
| **MMS (DMM/IMM)** | identity latches | A real capability -> PST -> PTE walk. Nothing is translated today |
| **RD,POF / WR,POF** | raw physical access | "Physical read/write **with MMS**" [M, ND-05.022.1:2460,2467]; bus request RPOFF, "paging off... physical address translation" [M, ND-05.020.01:5777]. Paging off, MMS still translating. This is the mode **RIOM** uses for ND-100 memory and the mailbox uses for 5MPM |
| **AAP** | counted no-op, except `AAP2,IMUL` | 17 AAP_CTRL values are used by the real image. All floating point is unmodelled |
| **Caches** (OC/AC/IC/DCADAT/MIB/CC/CLDCA/CLICA) | no-op sinks | Real cache and TSB state |
| **Trace module** (STRACE/ITRACE/ATRACE/DTRACE/CTRACE) | no-op sinks | A real trace facility |
| **IDU limits** (HL/LL/LIMC) | plain registers | Stack-limit checking |
| **TSB** (WTSB/CTSB) | no-op | Translation speedup buffer |

### Tier 3 — not implemented; throws with the mnemonic [V, measured]

Scanned across all 16384 words: **357 words (2.2% of the image) use at least one feature
that is not implemented.** Named, ranked by how many words use them:

| Words | Field | Value | Mnemonic / meaning |
|---|---|---|---|
| 60 | STATUS | 6 | `ST,SAVF` — save status from floating operation |
| 50 | TESTOBJ | 38 | (undefined in the field table) |
| 32 | MEMORY | 1 | `LADDR` — load-address request (**this is how RIOM resolves its buffer operand**) |
| 27 | A_OP | 62 | `A,PXBM` — post-index bit mask |
| 23 | GET | 13 | `G,OPSTRD` — second operand specifier for string instructions |
| 20 | STATUS | 12 | `ST,ACCA` — save and accumulate ALU status |
| 19 | TESTOBJ | 48 | `COND,RF1OCT` |
| 16 | TESTOBJ | 49 | `COND,RF2OCT` |
| 16 | STATUS | 14 | `ST,ACCF` — accumulate AAP status |
| 12 | MEMORY | 13 | `RD,DOM` — read data memory in normal domain |
| 11 | GET | 8 | `G,DIR1` — immediate operand, 1 byte |
| 11 | GET | 9 | `G,DIR2` — immediate operand, 2 bytes |
| 7 | Q_REG | 2 | `Q,Q*DIV` — divide-step (calibration failed twice; see below) |
| 7 | A_OP | 111 | `A,SPEC,LA` |
| 6 | MEMORY | 11 | `RD,PX` — read, write-permit required |
| 5 | A_OP | 108 | `A,SPEC,DACR` |
| 4 | TESTOBJ | 24 | `COND,PARITY` |
| 4 | TESTOBJ | 57 | `COND,AQSLZ` — divide-loop steering |
| 4 | A_OP | 107 | `A,SPEC,IRL` |
| 1 | MEMORY | 8 | `QVACC` |
| — | STATUS | 13 | `ST,ACCM` |
| — | TESTOBJ | 59 | `COND,IRALT` — first operand is ALT-addressed |
| — | A_OP | 98, 104, 106, 109, 110, 112-114, 117, 119-124, 134, 164 | SPEC/MIC/IDU registers |
| — | DEST | 134, 136, 200 | `D,MIC,BRK`, `D,MIC,RESTU`, `D,IAC,DPA` |

**Caveat on the 2.2% figure:** it measures *decode* coverage — how much of the image would
hit a `throw`. It says nothing about semantic correctness, which is what Tier 2 is about. A
word using only implemented selects can still be executed wrongly.

### Not exercised at all

By section: the decimal/BCD package (020400-023777), the transcendental functions
(026000-027377), and the entire AP vector/FFT package (027650-032240) — roughly a third of
the live microcode — have never been executed by this emulator.

---

## 11. Open questions [OPEN]

- **`Q,Q*DIV` and `COND,AQSLZ`** — the divide-loop quotient machinery. Two hypotheses tried
  and both refuted by execution: quotient bit = `!MSgn` gave 42/5 = 2; quotient bit = `MCry`
  hung the DIVINTLO loop. Both throw loudly rather than guess. Divide dispatch itself is
  correct and locked by a test that reaches DIV_INT.
- **`TESTOBJ` 38** — used by 50 words and not even defined in the field table.
- **The IMAP PROM** — no dump exists. The dispatch map is reconstructed and the
  layout-derived entries remain [D].
- **MMS translation semantics** — `MM,PUWP`/`MM,PSTP` are written by boot but the walk is
  not modelled.
- **`_private` / ADRZERO** — where a physical ND-100 word address actually lands. Cross-witness
  reframing [D, classic ND-500]: the NDIX kernel does **not** derive this value — SINTRAN *hands
  it to NDIX at boot* (FE_INIT), and NDIX then computes ND-100 word address = `(ND-500 physical
  byte + private) / 2`. So `private` is a **published policy value** set by the memory-window
  placement (DEFINE-MEMORY-CONFIGURATION), not a constant to reverse-engineer. The open item is
  therefore "where does our SINTRAN path publish it," not "what is the right number." The
  arithmetic shape is a classic-3022 witness; confirm the ND-5000/ACCP mailbox uses the same
  `(phys + base)/2` convention before relying on it [OPEN].
- **The manual's per-instruction addressing-mode table** (~lines 14985-15046 of ND-05.009.4)
  exists but OCR has destroyed its column alignment. Unusable until re-OCRed.

---

## 12. Corrections this analysis produced

Recorded so they are not re-derived:

- **001600-001716 is not a dispatch/mode region.** It is LIND/LINDF/LINDD and
  CINDBY/CINDH/CIND/CINDF/CINDD opcode stubs plus reserved-opcode slots — ordinary entry
  table content [V].
- **The macro entry-point block runs to 003011, not ~001000**, and its stride is variable
  (1-7 words), not fixed [V].
- **000104 is DUMMY_2 and 000105 is DUMMY_1** (the order is the reverse of what was
  previously recorded) [V].
- **RIOM 000745 is the opcode entry; 012255 (RIOM_0) is the body** [V].
- **`RD,POF`/`WR,POF` are not raw physical** — see Tier 2 [M].
- **There is no interrupt system** — previously an open assumption, now a supported negative
  result [V+M].
