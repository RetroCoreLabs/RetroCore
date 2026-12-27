# ND-5000 Macro-Opcode → Microcode Entry-Point Dispatch Map (MICRO-5800-B30)

Date: 2026-07-19

Evidence markers used throughout:

- **[V]** verified — directly read from a primary source (LABE cross-reference, the B30 listing, or a manual), with the location cited
- **[D]** derived — conclusion built from verified facts by correlation/naming; the reasoning is stated
- **[?]** open — unknown or unresolved; explicitly NOT claimed

Sources:

| Ref | File |
|-----|------|
| LABE | `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\tests\MC\MICRO-5800-B30.LABE` |
| LST | `E:\Dev\Ronny\ND5000UC\microcode\MICRO-5800-B30.md` (lossless disassembly, 16384 words) |
| HWD | `E:\Dev\Ronny\ND5000UC\manual\ND-05.020.01 EN ND-5000 Hardware Description.md` |
| MPG | `E:\Dev\Ronny\ND5000UC\manual\ND-05.022.1 EN ND-5000 Microprogram Guide.md` (chapter 12) |
| REF | `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\ND500\spec\instructions.md` (OCR of the ND-500 Reference Manual; per-instruction octal opcode tables in chapters 9/10) |

Machine-readable result: `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\docs\dispatch-map-b30.json` (1020 opcode→entry records, see section 5).

---

## 1. The mapping mechanism (Question A)

**[V] The map is a lookup table in a PROM called IMAP (Instruction MAP); it is NOT an arithmetic function of the opcode, and it is NOT part of the control-store image.**

Evidence, all from HWD:

- Line 1223: *"the instruction map (IMAP) and the operand map (OMAP) are used. Both these maps are PROM memory. They are addressed by the IDU, and contain information about the instruction opcodes and operands respectively."*
- §3.3.1 (lines 2370–2378): *"The operand map (OMAP) is physically placed on the IDA baby card, while the instruction map (IMAP) is placed on the mother card."* — *"The IMAP consists of the ICHAR, OPTYP and RIN fields. It contains information about the instruction given from INSTR-CODE. **The entry point field contains the start address for the microprogram part that executes a specific macroinstruction.**"* OMAP is stated as 18 bits × 256 entries, addressed by the ADDR-CODE (operand-specifier byte).
- Line 1247: the decoded-instruction cache entry holds a *"Control word Cache (CC)"* which *"contains the first microinstruction used to execute the macroinstruction"* — i.e. after decode, the word AT the entry point is cached; on a cache hit the IMAP is not consulted again.
- Line 2352: *"The instruction related control bits IC(0-12) contain a copy of the instruction map (IMAP) contents."*
- Line 3172: some illegal opcodes are flagged directly in IMAP; others have *"an ordinary IMAP entry and microcode entry point"* and set the IIC trap from microcode (in B30 these jump to `ILLEG`, CS 000200).

**[V] The table content is block-allocated, not globally arithmetic.** Demonstration with ch-12 ground-truth pairs (MPG ch. 12): within the group-2 EXT block the relation is locally linear (entry = block base + 2 × (opcode − opcode base), e.g. 177460→1721, 177461→1723 … 177527→2037), but each block has a different base (group 1: 236→1637 with stride 1; group 3: four opcodes per entry), and standard instructions land on family entries in no arithmetic relation to their code (e.g. opcode 200 `RET` → CS 000701, opcode 236 → CS 001637). So each opcode's entry must come from the table, not a formula.

**[?] Open:** the IMAP's exact depth/width and how the two-byte (177xxx) codes index it (page-select vs. wider address) are not stated in the HWD sections read. **[?]** Whether the physical PROM contents survive anywhere in this repo — no IMAP dump file was found; the map below is reconstructed from LABE + manuals, not read out of the PROM.

**Consequence for the emulator:** the dispatch table cannot be extracted from `MICRO-5800-B30` (the CS image holds only the entry *targets*); it has to be reconstructed exactly as done here — LABE labels anchored by the ch-12 opcode↔entry pairs and the ND-500 reference-manual opcode tables.

---

## 2. Ground-truth anchors: chapter 12 vs. the B30 LABE (validation)

MPG chapter 12 lists every EXT (user-microprogram) instruction code with its microprogram entry. **[V] Every one of these entries carries a matching `RES*` label at exactly that address in the B30 LABE:**

| ch-12 opcode(s) | ch-12 entry | LABE label @ address | Match |
|---|---|---|---|
| 236 | 1637 | RES1 001637* | ✔ |
| 237 | 1640 | RES2 001640* | ✔ |
| 177004…177007 | 1641…1644 | RES3…RES6 | ✔ |
| 177036, 177037 | 1645, 1646 | RES7, RES8 | ✔ |
| 177436, 177437 | 1647, 1650 | RES9, RES10 | ✔ |
| 177300–177303 … 177314–177317 | 1651…1657 | RESBY11…RESBY14 | ✔ |
| 177320–…, 177340–…, 177360–…, 177440–… | 1661…1717 | RESH11-14, RESW11-14, RESF11-14, RESD11-14 | ✔ |
| 177460…177467 | 1721…1737 (stride 2) | RESBY15…RESBY22 | ✔ |
| 177470…177477 | 1741…1757 | RESH15…RESH22 | ✔ |
| 177500…177507 | 1761…1777 | RESW15…RESW22 | ✔ |
| 177510…177517 | 2001…2017 | RESF15…RESF22 | ✔ |
| 177520…177527 | 2021…2037 | RESD15…RESD22 | ✔ |

**[V] Independent triple cross-check:** REF documents `CLINIT` = 177436 and `CLREAD` = 177437 (lines 6086, 6102); ch-12 marks 177436→1647 "Timer clear" and 177437→1650 "Timer read"; the B30 LABE has `CLINIT 001647*` and `CLREAD 001650*` (each address double-labelled with RES9/RES10). Three independent sources agree on the same opcode→entry pairs.

**[V] B30 repurposes several EXT slots for real instructions** (address equality of the double labels in the LABE):

| EXT opcode(s) | Entry | RES label | B30 label at same address | B30 content (LST) |
|---|---|---|---|---|
| 177036 | 1645 | RES7 | DCDUMP | jump to DC_DUMP |
| 177037 | 1646 | RES8 | EXINT | jump to EX_INT |
| 177436 | 1647 | RES9 | CLINIT | jump to RTC_CLEAR |
| 177437 | 1650 | RES10 | CLREAD | jump to RTC_READ |
| 177300–303 | 1651 | RESBY11 | WDUSBY | implemented (LADDR EA1SAVE ADACT) |
| 177320–323 | 1661 | RESH11 | WDUSH | implemented |
| 177340–343 | 1671 | RESW11 | WDUSW | implemented |
| 177463 | 1727 | RESBY18 | PLCCNBY | implemented (TYP,DF READ) |
| 177473 | 1747 | RESH18 | PLCCNH | implemented |
| 177503 | 1767 | RESW18 | PLCCN | implemented |
| 177504 | 1771 | RESW19 | LOADPS | implemented |
| 177513 | 2007 | RESF18 | PLCCNF | implemented |
| 177523 | 2027 | RESD18 | PLCCND | implemented |

**[?]** REF also lists `W PLCCN` = 177775 and `W NCPLC` = 177776, while B30 has `PLCCN` on the EXT slot 1767 and separate labels `PLCCNBI` 001073 / `NCPLC` 001075 in the family region. Whether 177775 maps to 001073 (as assumed in the JSON, marked `derived`) or also/instead to 1767 cannot be verified without the IMAP contents.

---

## 3. The entry region and the entry-stub shapes (Question C)

**[V] Entry points for standard instructions occupy CS 000200–~003002**, one label per instruction *family* (mnemonic × datatype-group), 495 labels below 002040 plus the arithmetic/BCD families up to ~003002 (ADD2F 002172, MUL2D 002400, UMUL 002567, TESTF 003000, TESTD 003002 …). CS 000000–000106 is a separate table of microprogram *service* entries (SAMSON, VERSION, MACRO_STARTP, CMISxx …) invoked by the ND-100/monitor, not by macro-instruction dispatch; 000100–000106 are trap-related (TRAP, FATAL, DUMMY).

**[V] The entry is the first real microinstruction of the implementation, not a pointer.** Consistent with HWD line 1247 (the CC cache holds "the first microinstruction"). Examples read from LST:

- `000203 LOADBI`: `ALU,A TYP,BI … READ ADACT ADDR=000204 ORCON=04` — starts the operand read immediately.
- `000267 ADD`: `ALU,A+B TYP,DR … READ ADACT [ADDR=SUB] ORCON=04` — a complete one-word implementation; the ADDR field simply falls through to the next family entry.
- `000211 LOADR`: `… D,DAC,LDRES …` and `000213 LOADB`: `… D,DAC,REG04 …` — destination decodes match the R (record) and B (base) registers.

**[V] Datatype sharing:** entries carrying `TYP,DR` take the operand datatype dynamically from the decoded instruction (the IC bits copied from IMAP), so ONE entry serves several opcodes of one mnemonic (e.g. `ABS` 000263 `TYP,DR` serves the BY/H/W register variants, while F has its own entry `ABSF` 000265 `TYP,F`). This is why the family region has ~500 entries for ~2500 opcode variants: IMAP is many-to-one.

**[V] EXT stub shapes** (read from LST at 001637–002037):

- **Group 1** (no operand): ONE word per opcode. Unused slots: `ALU,FZRO A,BM00 B,X1 T,JMP COND,MSEXO TBC,NEXT [ADDR=ILLEG]` (RES1…RES6). Used slots jump to their implementation (RES7→DC_DUMP, RES9→RTC_CLEAR, …).
- **Group 2** (memory operand) and **Group 3** (general operand, OR-register select): TWO words per entry, stride 2.
  - Unused slot, word 0: `ALU,XOR TYP,<t> A,BM00 B,X1 T,JMP … ADDR=<+1>` — establishes the data type (`TYP,BY/HW/F/DF`; W slots carry no TYP field), then falls to word 1: `ALU,FZRO … [ADDR=ILLEG]`. Example RESBY12 001653/001654.
  - Used slot, word 0 starts the operand access (`LADDR EA1SAVE ADACT`, `READ … ADACT`, group 3 additionally uses the OR-logic register path `ORB,IN`), word 1 jumps into the implementation. Examples: WDUSBY 001651/001652 (`LADDR EA1SAVE ADACT` then `[ADDR=WDUS_1]`), PLCCNBY 001727/001730 (`TYP,DF READ EA1SAVE ADACT`).

---

## 4. The opcode → entry table (Question B) — method and confidence

Construction:

1. **[V]** All label→definition-address pairs parsed from the LABE (3456 labels; regex `^(\S+)\s+(\d{6})\*`).
2. **[V]** All EXT opcodes taken from MPG ch. 12 (the 12 anchor pairs given in the task all reproduce, plus the rest of the chapter: groups 2 and 3 tables to 177527/177457).
3. **[V]** Standard opcodes taken from REF chapters 9/10, which give one octal code (or `base+(n-1)` register series) per mnemonic × datatype.
4. **[D]** Each (mnemonic, datatype) bound to its LABE family label. For most rows the label IS the mnemonic (+ type suffix): SQRT→SQRTF/SQRTD, SCPUNO, RPHS, CHAIN, SFILLNBY, BICONVW, RESx… (JSON evidence `labe`). For the rest the binding is by naming convention plus stub inspection: `:=`→LOADBI/LOADT/LOADD/LOADB/LOADR, `=:`→STORE*, IF-branches→IFEQL…IFLSEM, PADD→ADDBCD, AMODB→IREM_*, etc. (JSON evidence `derived`).
5. Rows were **excluded** whenever the OCR hex and octal columns disagree irreparably or no LABE label exists (see §6).

### Spot checks against the listing (all [V], read from LST)

| Opcode | Mnemonic | Entry | What the entry word does |
|---|---|---|---|
| 176004 | BI1 := | 000203 LOADBI | `TYP,BI … READ ADACT` operand fetch |
| 034 | BY1 =: | 000215→(family STORE verified at 000220) | `WRITE ADACT` store head |
| 302 | GO:W | 000541 GOW/JUMPEND | `TBC,NPCREL G,OOPS [ADDR=JUMPG]` — PC-relative branch head |
| 303 | CALL | 000644 CALL | reads B via DAC, chains to 000645 |
| 176500 | BY TSET | 000757 TSET | `TYP,BY … LADDR EA1SAVE ADACT` (locked access setup) |
| 177765 | RPHS | 001057 RPHS | `READ ADACT` head |
| 266 | W1 SEND | 001067 SEND | `READ ADACT` head |
| 177060 | A1:= | 001160 LOADA1 | `D,A1 … READ ADACT` — destination is the A1 register |
| 177530 | F1 SIN | 001354 SINF | `TYP,DR … READ ADACT` |
| 176324 | F1 SQRT | 001477 SQRTF | `TYP,DR … READ ADACT` |
| 177724 | D1 CIND | 001633 CINDD | `READ ADACT` head |
| 177260 | PADD | 002043 ADDBCD | `Q,F … READ ADACT` head |
| 176200 | W1 UMUL | 002567 UMUL | `TYP,DR … READ ADACT` |
| 177240–177257 | RDUS (all int types) | 000747/000751 | RDUSBY/RDUSH/RDUSW all defined at 000751 (`TYP,DR`, shared entry) |
| 177400 | BY1 ABS | 000263 ABS | `TYP,DR`, two-word implementation ending in `COND,MSGN` |

Plus the full RES1–RESD22 block and the WDUS/PLCCN/LOADPS repurposed slots (§2, §3).

### Result size

`dispatch-map-b30.json`: **1020 opcode records** — 130 `ch12`, 578 `labe`, 312 `derived`. Fields: `opcode` (integer value of the 1- or 2-byte code), `octal`, `mnemonic`, `entry` (decimal CS address), `entryOctal`, `label` (LABE label at the entry), `evidence`.

---

## 5. JSON evidence semantics (Question D)

- `ch12` — opcode↔entry pair printed in MPG chapter 12 (and, for CLINIT/CLREAD, additionally in REF); entry address confirmed by the LABE RES label. Strongest.
- `labe` — opcode from REF, entry from a LABE label whose name matches the mnemonic+datatype directly (no interpretation needed).
- `derived` — opcode from REF, entry bound by naming-convention interpretation and/or stub inspection as described in §4. Correct with high confidence but not mechanically provable without the IMAP PROM contents.

Nothing was emitted for opcodes lacking a supportable entry (see §6) — coverage was not fabricated.

---

## 6. Open items ([?] — NOT in the JSON)

> **UPDATE 2026-08-23 — item 1 RESOLVED for the two-operand/three-operand/four-operand
> arithmetic families (add2/sub2/mul2/mul3/mul4/div2/div3/div4).** The missing opcode source is
> **nd500x's `src/cpu/instructions.json`** (538 opcodes, opcode→mnemonic+datatype-variant, derived
> from ND-05.009.4 — the reference-manual pages the REF OCR here lacks). Method (three-source,
> no guessing): opcode+datatype from nd500x → entry label from the LABE (mnemonic+type) → **verify
> the entry word in the LST** (every one is an `ALU,A TYP,DR/F/DF … READ … ADACT` arithmetic head).
> Datatype→dataType-enum: W=0 F=1 H=2 BY=3 D=5 (read off the already-trusted add3/sub3 rows, which
> this method independently reproduced — a self-check). 33 opcodes added/updated in
> `dispatch-map-b30.json` (add2/sub2/mul2/mul3/mul4 batch, then div2/div3/div4). Measured on the
> nd500x conformance sweep: **match 35513→35641 (+128), unsupported 430→296 (−134), 0 wrong
> bindings** (the handful of new diverges are vectors that now run PAST the filled hole and hit the
> already-known divergent instructions — nd500x's own divide-golden bug, float 1-ULP, Sfilln).
> add2/sub2/add3/sub3 share ONE integer entry across BY/H/W (`TYP,DR`); mul/div have per-type
> entries (MUL2BY/HW/W, DIV2BY/HW/W). STILL OPEN below: the packed-decimal and W↔packed
> conversions (177260-177277: padd/psub/pshift/pupack/wpconv/pwconv) — most have no clean LABE
> label (see item 4), so they stay holes rather than guesses.

1. **Basic arithmetic opcodes** (`+ - * / +2 -2 *2 /2 +3 -3 *3 /3` families). Their entry labels are known **[V]**: ADD 000267, SUB 000270, ADD2 000271, SUB2 000274, ADD3 000277, SUB3 000302, MUL 002305, MUL2BY 002311 … MUL3D 002407, DIV2BY 002435 … DIV3D 002533, ADD2F 002172, ADD2D 002212, ADD3F 002177, ADD3D 002221. ~~But the OCR of REF is missing the reference-manual pages with their opcode tables~~ (RESOLVED 2026-08-23 via nd500x instructions.json — see the UPDATE banner above; the single-multiply/single-divide `* /` and the `+ -` one-operand forms remain to be swept the same way). The alternative source (`ND500_OPCODE_REFERENCE.md` / NDIX-derived tables) proved unreliable at row level (identical opcode lists appear under different mnemonics, e.g. `entm` vs `init`; duplicate opcodes within one mnemonic) — nd500x's table does NOT have that defect.
2. **Conversions without labels**: F/D→BY (176531/176536), F/D→H, F/D→W, BY/H/W→F, BY/H/W→D, and all rounded CONVR codes (177160–177165, 177203, 177204) have no matching LABE family label; candidate unlabeled words exist between FCONVBI 001561 and FCONVD 001565 etc., but binding would be a guess. Also `WCONVBY 001553` exists in the LABE while the corresponding "BY WCONV" row is missing from the OCR.
3. **REF OCR contradictions excluded**: Dn ABS and Dn NEG rows repeat the Fn codes; Fn LADDR repeats Wn (kept once as "Wn/Fn", plausible since the address does not depend on 4-byte type); BIn AND and BIn XOR both printed as 176714 (both dropped; only BIn OR 176770 kept); SETBI rows' octal column contradicts their hex column (hex 0FE80–82 = 177200–177202 kept, marked `derived`).
4. **Unbound labels**: SREGBL 001033 (probably 177767 by adjacency to LREGBL 177766 — unverified), GETINF 001065, SSMOV 001200, SMOVEBI…SMOVED 001235–001245 (SMOVE opcode rows missing from OCR), LOAMOD/STORMOD 001154/001156, STORCES/STORCAS 001146/001150, ENTB 000676 (opcode not in OCR; probably 275), BCDC 002077, unassigned BCD slots 002053/002055 (candidates for PSHIFT 177262 / PSHIFTR 177207), PUPACK/PUPACKR/PWCONV/WPCONV (177266/177223/177274+/177270+ — no matching labels found), RHOLE 177236, TOSSP 177237, DDIRT 177772.
5. **AMODB caveat**: mapped `derived` to IREM_BY/IREM_H/IREM_W, which are all defined at CS 027537 — far outside the entry region and reference-free in the LABE (consistent with being reached only via IMAP, but atypical).
6. **F TEST head**: TESTF/TESTD live at 003000/003002; the unlabeled words 000252/000253 inside the TEST chain also read F/DF operands — their exact role is unresolved.
7. **IMAP indexing of two-byte opcodes** and the physical PROM dump: see §1.

---

## 7. Bottom line

- Mechanism: **IMAP PROM lookup table** (mother card), entry-point field = CS start address; first microword also cached in the decoded-instruction cache (CC). Not in the CS image; not arithmetic. **[V]**
- B30 opcode→entry map: reconstructed for **1020 opcodes** with per-record evidence grading; all 12 task anchor pairs and the full remainder of MPG ch. 12 reproduce exactly against the LABE. **[V/D]**
- Entry stubs: group 1 = 1 word (jump), groups 2/3 = 2 words stride 2 (TYP + operand-access setup, then jump; unused → ILLEG); standard families = first microword of the implementation, with `TYP,DR` entries shared across integer datatypes. **[V]**
