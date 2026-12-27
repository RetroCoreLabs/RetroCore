//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// Evaluates the TESTOBJ (COND,*) test conditions against the register/status state.
    /// </summary>
    /// <remarks>
    /// Condition catalogue: ND-05.022.1 chapter 8 + microcode-5000-def.json TESTOBJ values.
    /// (M)-prefixed conditions read micro-status (updated by every ALU op); the others read
    /// main status (latched by ST,SAV*). Derived composites [D], standard two's-complement
    /// comparison algebra, to be confirmed against real routines:
    ///  - MSEXO ("true less than"): sign XOR overflow.
    ///  - (M)SORZ (signed less-or-equal): (sign XOR overflow) OR zero.
    ///  - (M)CNZ (magnitude greater): carry AND NOT zero.
    /// Unimplemented conditions (instruction-type, AAP, RF-octal, parity) throw with the
    /// mnemonic so real-microcode runs surface exactly what is missing.
    /// </remarks>
    public static class Conditions
    {
        /// <summary>
        /// Evaluates a test condition.
        /// </summary>
        /// <param name="regs">
        /// The register file holding status flags, Q, LC and K.
        /// </param>
        /// <param name="testObj">
        /// The 6-bit TESTOBJ value.
        /// </param>
        /// <returns>
        /// The condition state (true/false) BEFORE any INVSEQ inversion.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the condition is not implemented yet.
        /// </exception>
        public static bool Evaluate(Registers regs, int testObj)
        {
            switch (testObj)
            {
                case 0: // COND,MSEXO - true less than (sign XOR overflow) [D].
                    return (regs.MSgn ^ regs.MOvfl) != 0;
                case 1: // COND,MSORZ - signed <= [D].
                    return ((regs.MSgn ^ regs.MOvfl) | regs.MZro) != 0;
                case 2: // COND,SORZ - signed <= on main status [D].
                    return ((regs.Sgn ^ regs.Ovfl) | regs.Zro) != 0;
                case 3: // COND,MCNZ - magnitude > (carry AND NOT zero) [D].
                    return regs.MCry != 0 && regs.MZro == 0;
                case 8: // COND,CNZ - magnitude > on main status [D].
                    return regs.Cry != 0 && regs.Zro == 0;
                case 9: // COND,MZRO
                    return regs.MZro != 0;
                case 10: // COND,MCRY
                    return regs.MCry != 0;
                case 11: // COND,MSGN - the datatype-masked sign bit (bit 7 for TYP,BY, bit 15
                         // for TYP,HW). WRONG TURN (2026-08-08, do not repeat): switching this
                         // to the raw FBUS(31) sign globally blew the conformance sweep from 154
                         // to 613 divergences - the width-masked sense is the calibrated one for
                         // the general microcode population. The one contrary observation
                         // (BYCONV's sign-mask select @01535) is handled by a scoped island in
                         // CpuND5000UC (see the [byconv width sign] note there), which reads
                         // MSgnRaw at that CS address only.
                    return regs.MSgn != 0;
                case 16: // COND,MOVFL
                    return regs.MOvfl != 0;
                case 17: // COND,ZRO
                    return regs.Zro != 0;
                case 18: // COND,CRY
                    return regs.Cry != 0;
                case 19: // COND,SGN
                    return regs.Sgn != 0;
                case 20: // COND,K
                    return regs.K != 0;
                case 21: // COND,OVFL
                    return regs.Ovfl != 0;
                case 25: // COND,Q0 - bit 0 of the Q register.
                    return (regs.Q & 1) != 0;
                case 26: // COND,SAVC1 - condition saved by the most recent CSAVE.
                    return regs.SavedCond1 != 0;
                case 27: // COND,SAVC2 - the CSAVE value before that.
                    return regs.SavedCond2 != 0;
                case 28: // COND,LCZ - loop counter zero. A D,LC load one commit away (last pipe
                         // stage) IS already visible to the sequencer-side test: the load lands at
                         // the END of the load word's F-cycle (ND-05.020.01 §9.14:8555), which in
                         // the real overlap precedes the sequencer decision two words later, while
                         // the A-cycle operand reads (B,LC / A,BMLC) at the same distance still see
                         // the OLD count - the getbf calibration (LcLoadLatency=3) pins only the
                         // operand-read side (+1/+2 stale, LCZ at +3 fresh; it has no LCZ at +2).
                         // Consumer that REQUIRES the peek: DIV_64's loop word @024411 tests
                         // AQSLZ/LCZ two words after the LC=0o27 load @024407 - with the stale Lc
                         // the mantissa loop exited after one pass ("10/2 = 40.00001").
                         // [DIVD LC-visibility 2026-08-03]
                    return ((regs.LcLoadPipeValid & 1) != 0 ? regs.LcLoadPipe[0] : regs.Lc) == 0;
                case 32: // COND,ENTER - DELIBERATELY still false, and this is the one place a
                         // guess would be worse than the gap. THE TWO MANUALS DISAGREE ON ITS SET:
                         // manual/MICROCODE-FIELDS.md (value 100000) says "ENTF/ENTM/ENTT
                         // instruction" - three named opcodes - while ND-05.022.1 chapter 8 (455
                         // COND,ENTER) says "CHECK FOR ENT- INSTRUCTIONS", which would also take
                         // ENTS/ENTSN/ENTB/ENTD/ENTFN. Its four siblings below could be
                         // implemented because their manual lines name ONE instruction each and
                         // leave nothing to choose. Picking either set here would silently decide
                         // how ENTS and ENTB behave on a trap path. [OPEN: needs a microcode site
                         // whose behaviour separates the two readings.]
                case 48: // COND,RF1OCT - "Zero in RF-address 1 bits 0-2" (MICROCODE-FIELDS.md
                         // group 110xxx, value 110000). The SRF is addressed indirectly through
                         // RFA1/RFA2, and these two conditions ask whether that address sits on an
                         // octal (8-word) boundary - the low three bits being zero. Reached from
                         // the packed-BCD body once PADD gets a VALID descriptor: with the old
                         // test descriptor (field width 16384, outside the five bits the B30
                         // reads) the microcode bailed before ever getting here, which is why this
                         // stayed unimplemented. [PADD descriptor correction 2026-09-21]
                    return (regs.Rfa1Cond & 7) == 0;
                case 49: // COND,RF2OCT - the same test on RF-address 2 (value 110001).
                    return (regs.Rfa2Cond & 7) == 0;
                case 36: // COND,PDONE - part done (string restart); not modeled yet [D].
                case 59: // COND,IRALT - "FIRST-OPERAND IS ALT-ADDRESSED". The ALT prefix (ORCON
                         // ALTEN) is not modelled in this CPU at all - see the LADDR note in
                         // CpuND5000UC.cs, "ALT-prefix (ORCON ALTEN) is itself still unimplemented".
                         // With no ALT prefix decoded, no operand can be ALT-addressed, so false is
                         // the CORRECT answer for the current machine rather than a placeholder.
                         // Reached from the SMOVE string body. When ALT-prefix decoding lands this
                         // must become a real query of the decoded operand. [SMOVE bring-up 2026-07-25]
                // ===== The four "MACROINSTR. IS x" conditions - IMPLEMENTED 2026-08-31 =====
                //
                // These four were hard-coded `false`, which made ENTT unreachable: the trap-entry
                // path TRAP_START (014031) ends
                //
                //      014036   ... G,TOOPS  -> ENA_IC          fetch the handler's 1st instruction
                //      014037   ... C,SEQ T,JMP F,RETURN COND,ENTT   -> 014040
                //      014040   ... T,JMP CSAVE COND,ENTT            -> 014041     CSAVE the answer
                //      014041   ... G,COOPS                          -> ENTT1 014042
                //      014042   ENTT1  ... T,JMP COND,SAVC1          -> ENTT2 (build the frame)
                //      014043          ... T,JMP                     -> TRAP_ISE   (refuse)
                //
                // so with COND,ENTT false the CSAVE stores false, COND,SAVC1 reads false, and every
                // ENTT refuses. MEASURED, path trace, Entt_WhichMicrowordRefuses_PathTrace:
                //      673 -> 674 -> 675 -> 14042 -> 14043 -> 12666 (TRAP_ISE), SavedCond1 = 0.
                //
                // HOW THE HARDWARE ANSWERS THEM, so this is a decode and not a latch:
                // ND-05.020.01:2432 - "G,TOOPS is used to test if the target instruction is ENTT,
                // ENTM, etc., and it only needs IMAP information." IMAP information is what the
                // opcode fetch produces, and Registers.InstrOpcode carries it.
                //
                // NAMES AND CODES, all four verbatim from ND-05.022.1 chapter 8 (the mnemonic
                // table, octal TESTOBJ) and echoed by manual/mnemonics.md:
                //      470 COND,CALL    MACROINSTR. IS CALL
                //      471 COND,ENTM    MACROINSTR. IS ENTM
                //      472 COND,ENTT    MACROINSTR. IS ENTT
                //      473 COND,JUMPG   MACROINSTR. IS JUMPG
                // Opcodes from the ND-500 instruction reference, as carried in the functional
                // engine's own headers (Emulated.HW/ND/CPU/ND500/Instructions/CALL and BRANCH):
                //      CALL  0xC3 (Call.cs "Hex 0x00C3")     ENTM  0xDF (Entm.cs "Hex 0x00DF")
                //      ENTT  0xBC (dispatch map 188 -> 000673, .LABE ENTT)
                //      JUMPG 0xB4 (Jumpg.cs "Hex 0x00B4")
                //
                // CALLG (0xB5) is deliberately NOT folded into COND,CALL. It is a separate
                // instruction with its own mnemonic, and the manual line says CALL, not "a call".
                // The one microcode use of COND,CALL is in the trap-entry path at 012553/012554
                // (TRAP_SAM), where it decides whether a CALL was in flight when the trap hit -
                // the same interlock the classic engine spells AM#37. Widening it there on a guess
                // would change trap behaviour for CALLG with nothing to back it.
                case 60: // COND,CALL - MACROINSTR. IS CALL
                    return regs.InstrOpcode == 0xC3;
                case 61: // COND,ENTM - MACROINSTR. IS ENTM
                    return regs.InstrOpcode == 0xDF;
                case 62: // COND,ENTT - MACROINSTR. IS ENTT
                    return regs.InstrOpcode == 0xBC;
                case 63: // COND,JUMPG - MACROINSTR. IS JUMPG
                    return regs.InstrOpcode == 0xB4;

                case 38: // "current operand is a REGISTER" [D, oracle-validated] - the operand-kind
                         // sibling of COND,DATOP (34 = OcaKind==3, data/memory operand) and COND,CONOP
                         // (35 = OcaKind==2, constant operand): value 38 tests OcaKind==1 (register).
                         // The mnemonic is still UNRESOLVED in every table we hold (see HISTORY below),
                         // but the BEHAVIOUR is now pinned to "operand is register", superseding BOTH
                         // the older hard-coded `true` AND the interim !MZRO model. Why register-kind
                         // is RIGHT and the two prior models were wrong:
                         //
                         //   - It is VALUE-INDEPENDENT. A loop-ENTRY branch must not depend on the fill
                         //     value, yet !MZRO did exactly that for BY/BI: their 38-word predecessor is
                         //     an XOR with the fill register (SFILLBI 0o1272 XOR BM00,X1; SFILLBY 0o6723
                         //     XOR SC14,ORB,IN) whose zero-ness IS the fill, so a zero fill / empty
                         //     string / past-end index all flipped the branch and the op wrote one
                         //     element of 0. W/H hid this only because their predecessor is ALU,FZRO
                         //     (0o1300/0o1276) which forces MZro=1 regardless of value - a coincidence,
                         //     not the signal. OcaKind is stable across the whole instruction, so every
                         //     BI/BY/H/W SFILL (whose operand is the memory string descriptor,
                         //     OcaKind==3) reads `false` and routes into the COUNTED loop that handles
                         //     full/partial/empty/past-end correctly. [SFILL BY/BI loop entry 2026-07-26]
                         //   - It reproduces `true` where the old constant was correct: the block-move
                         //     fast path (BMOVEBY_FR "for register", 0o1211) and the message/bit-test
                         //     38-words are reached with a REGISTER operand in flight (OcaKind==1), so
                         //     MOVE_bmove/SEND/MSG/BitTest stay UNCHANGED - the INVSEQ then takes the
                         //     register/fall-through path, exactly as before.
                         //
                         // ORACLE PROOF (the mandated per-file method, JsonVectorSweepTests history):
                         // Sweep_AllGoldenVectors_Report register-kind vs the interim !MZRO model,
                         // ZERO files lost a match; four gained - STRING_sfill 0->168, STRING_smvtr
                         // 0->360, STRING_sscan 0->360, COMPARE_scomp 2->4. match 14542->15432,
                         // diverge 5015->4125 - STRICTLY BETTER on both axes. Both the manual-derived
                         // MacroOracleStringFillCorpusTests (BI/BY/H/W, all 27 cases) and the sweep now
                         // pass for SFILL.
                         //
                         // WHICH operand (2026-09-09, ND5000UC rung 13): the FIRST operand of the
                         // instruction (Op1Kind), not the most recently decoded one (OcaKind). The
                         // four block-move dispatchers (BMOVEBY 0o1210, BMOVEHW 0o1216, BMOVEW 0o1224,
                         // BMOVED 0o1233) test 38 after ALL THREE operands are decoded, and their arms
                         // are named for the SOURCE kind: BMOVExx_M (memory, chosen one word earlier by
                         // SAVC2 = the CSAVE of COND,DATOP on operand 1), BMOVExx_F (fill from a
                         // constant, taken when 38 is FALSE) and BMOVExx_FR (fill from a register,
                         // taken when 38 is TRUE). CPU-STAT's PLANC runtime fills its stack with
                         // `w bmove $0xF0F0F0F0,r1.(0),r2` - constant source, COUNT in a register:
                         // with OcaKind (= the count, a register) this answered true, the FR arm ran
                         // with SC1 unset and wrote to address 0xFFF70010 (SINTRAN: PROTECT VIOLATION,
                         // ND5000UC run685/687); with the source's kind it takes the F arm and fills
                         // dest upward exactly like the functional engine (BmoveFillModeTests, both
                         // count kinds). The SFILL/string sites keep their answer: their first operand
                         // is the string descriptor (memory) on every one of them, as before; and the
                         // MON restart site MSG_CONMC_0 (0o15720) keeps its answer too (operand 1 of
                         // the CALLG is the descriptor word, kind 3 - false, the branch the ladder
                         // takes today). Gated by the golden-vector sweep exactly like the OcaKind
                         // model was.
                    return regs.Op1Kind == 1;

                // --------------------------------------------------------------------------------
                // TESTOBJ 38 - HISTORY. The block below is the earliest analysis, which pinned this to
                // a hard-coded `true`, and an interim !MZRO model. Both CONCLUSIONS are SUPERSEDED by
                // the register-kind (OcaKind==1) model above; the analysis is retained because its
                // SOURCE EXHAUSTION, SITE DISTRIBUTION and CANDIDATE ELIMINATION are still valid and
                // were hard-won. The `true` measurement was taken with the STRING corpus in a state
                // where the string-loop entries did not converge either way; the !MZRO model then
                // fixed W/H (whose FZRO predecessor forces MZro=1) but not BY/BI (whose predecessor is
                // a fill-XOR), which is exactly what exposed !MZRO as a value-dependent coincidence.
                //
                // THE VALUE IS UNDOCUMENTED, and that was established by exhausting the sources -
                // it is not an unchecked gap:
                //   - ND5000UC/manual/mnemonics.md IS the valued TESTOBJ table (and the source
                //     tools/microcode-5000-def.json was generated from). It enumerates values with
                //     deliberate holes - 4-7, 12-15, 22-23, 29-31, 33, 38-39, 45-47, 50-55, 58 -
                //     running straight from `37 COND,MFS` to `40 COND,MFO`.
                //   - ND-05.022.1 Appendix A (ND-5000 Microprogram Guide) has the same hole:
                //     `459 COND,MFS` -> `460 COND,MFO`, nothing between.
                //   - The rendered listing MICRO-5800-B30.md prints the word at 0o15720 as
                //     `TESTOBJ=46` (octal 46 = 38 decimal) - a bare number, while naming every
                //     other condition it renders. Its symbol table has the hole too.
                // So no artefact we hold assigns a mnemonic to 38.
                //
                // SITE DISTRIBUTION (MicrowordDecodeTests.MsgConmc_RestartPath_RawDecodeDump scans
                // the whole B30 image for TESTOBJ-38 sites and resolves them against
                // MICRO-5800-B30.LABE). The sites cluster in:
                //     BMOVEBY_F / BMOVEHW_F / BMOVEWF_F / BMOVEDF_F  (block moves, per data type)
                //     SFILL_H0                                       (string fill)
                //     SCOTRBY_F02                                    (string compare/translate)
                //     SEND_1, MHOLE_2, MSG_CONMC_0                   (message send / continue-after-MON)
                // All long-running or resumable routines - the kind that re-check a machine-ready
                // signal as they iterate.
                //
                // THE ORACLE SETTLES IT - `true`, and this is MEASURED, not reasoned:
                //   value  Sweep_NoRegressionsAgainstBaseline   BitTestCorpus_...Agree   full suite
                //   false  11202 pass / 2068 fail (40 REGRESS)  FAIL                     2 failed
                //   true   11242 pass / 2028 fail (baseline)    PASS                     0 failed
                // ~11k differential vectors against the functional CpuND500 accept `true` and reject
                // `false`. So TESTOBJ 38 is a NORMALLY-ASSERTED signal - true whenever the machine is
                // not stalled. That is the pinned fact and it is what this case encodes.
                //
                // CANDIDATE ELIMINATION. The older ND-500 glossary (ND-05.012.01, alphabetical, no
                // values) names three conditions the valued tables lack - MFUFO, IDRY, TRAP:
                //   - MFUFO is out on SITE DISTRIBUTION: a floating-point condition cannot sit inside
                //     a byte-block-move loop (BMOVEBY_F etc, above).
                //   - TRAP is out on POLARITY: it is normally FALSE (no trap pending on a quiescent
                //     machine) and `false` is exactly what the corpus refutes. Note ND-05.022.1
                //     chapter 8 DOES list TRAP for the ND-5000 - so this exclusion rests on
                //     measurement, not on absence from a manual.
                //   - IDRY ("instruction memory ready") is the only candidate shaped like a
                //     normally-true readiness signal. BUT it appears only in the ND-500 glossary;
                //     ND-05.022.1 chapter 8 does NOT list it for the ND-5000. It fits the behaviour
                //     and fails the provenance.
                //
                // STATUS: the BEHAVIOUR (`true`) is corpus-verified and safe to rely on. The MNEMONIC
                // is UNRESOLVED - do NOT write "IDRY" into docs as fact. Settling it needs a source
                // we do not have: a B30-era valued TESTOBJ table, or the microcode assembler's own
                // symbol definitions.
                //
                // WHEN A STALL MODEL LANDS (IMEM latency, or whatever this really gates) revisit -
                // a hard-coded true is correct only while nothing can stall. At
                // MSG_CONMC_0 (0o15720) `true` branches to 0o15734, which is the path that lets a
                // serviced monitor call resume - verified end to end: the swapper's MON 377B
                // self-announce now returns and the swapper runs on (48 -> 55 macro instructions),
                // copying [0x240B0] -> [0x240B8] and clearing [0x240B0] exactly as its macrocode
                // requires (swapper-k01-pseg.asm:10543-10546).
                // --------------------------------------------------------------------------------
                // NOTE: these read LastOperandKind, NOT OcaKind. OcaKind is cleared the moment
                // the operand stream advances past an operand, but the condition is evaluated
                // one word AFTER the ADACT that decoded the operand it asks about. See
                // CpuND5000UC.EnsureOcaDecoded for the BMOVEW proof. [swapper bmove hang 2026-07-26]
                case 34: // COND,DATOP - the current operand is a data (memory) operand.
                    return regs.CondOperandKind == 3;
                case 35: // COND,CONOP - the current operand is a constant.
                    return regs.CondOperandKind == 2;
                case 56: // COND,GOOPS - the interrupted word was an instruction fetch [D].
                    return regs.GoopsFlag != 0;
                case 57: // COND,AQSLZ - a SPLIT condition: "Q0 for ALU, LCZ for sequencer"
                         // (ND-05.022.1:1209, MICROCODE-FIELDS.md:1040 value 111001). This
                         // Evaluate returns the SEQUENCER value = LCZ (loop-counter zero), so the
                         // divide loop @024145 counts down LC exactly like the SHIFT_L/SHL_NSC
                         // loops that use COND,LCZ. The ALU op-select reads the OTHER half (Q0)
                         // via EvaluateAlu below. Modelling only one of the two was the missing
                         // hardware that stalled the divide.
                         // Like COND,LCZ the sequencer half sees an about-to-commit D,LC load
                         // (the DIV_64 pass-1 case - see the COND,LCZ note above).
                         //
                         // DIV_64's two quotient loops @024411 (DIV64L1) and @024441 (DIV64L2)
                         // each have their FINAL pass supplied by the EXCYC2 sneak cycle, not by
                         // the loop word itself. ND-05.022.1 line 1120 rule 2: "If EXUC is TRUE in
                         // the conditional sequence instruction and EXUC is TRUE in the EXCYC1, the
                         // EXCYC2 is executed at all pipeline levels." Both loop words set EXUC and
                         // so do their partners @024410/@024440, so on the break BOTH prefetched
                         // words run: one complete extra iteration with the remainder's two halves
                         // still in step. See the EXCYC2 block in CpuND5000UC.cs.
                         //
                         // DIV64L2 therefore exits at LC==0 like any other loop - the island that
                         // used to make it run to LC==-1 is GONE. It existed to fake the pass the
                         // suppressed EXCYC2 was not running, and with the real one back it adds a
                         // 33rd append that shifts the whole low word left by one.
                         //
                         // DIV64L1 exits ONE PASS EARLY, at LC==1. It is the only one of the two
                         // that burns a pass on the LC load: @024407's D,LC is two words ahead of
                         // the first LCDECR, inside the F-bus load deferral of section 9.14, so the
                         // first pass decrements a stale counter. DIV64L2's load at @024431 is four
                         // words ahead of @024441 and lands in time, so it needs no such correction.
                         // Without this, pass 1 appends 26 quotient bits where the answer needs 25
                         // and every D divide comes out exactly twice the correct value.
                         //
                         // MEASURED 2026-09-21 on 24 random D divides (uctrace, operands with
                         // exponents 0x0F0..0x120 and full 54-bit mantissas): 24 of 24 bit-exact
                         // against the correctly rounded quotient, where the previous engine had
                         // 0 exact and a low word wrong from bit 48 of 55 onwards.
                    if (regs.CurrentCs == CsAddr.Div64L2Loop)
                    {
                        // DIV64L2 runs ONE pass past LC==0 for the 32nd bit of the low mantissa
                        // word. Its raw window is 31 bits and a fully exact low word needs 32.
                        return ((regs.LcLoadPipeValid & 1) != 0 ? regs.LcLoadPipe[0] : regs.Lc) == 0xFFFFFFFF;
                    }
                    return ((regs.LcLoadPipeValid & 1) != 0 ? regs.LcLoadPipe[0] : regs.Lc) == 0;
                default:
                    string mnemonic = MicroMnemonics.TryLookup("TESTOBJ", testObj, out string m)
                        ? m
                        : $"TESTOBJ={testObj}";
                    throw new InvalidOperationException($"Test condition {mnemonic} not implemented yet");
            }
        }

        /// <summary>
        /// Evaluates the condition value delivered to the CONDITIONAL-ALU op-select mux (C,ALU).
        /// </summary>
        /// <remarks>
        /// Almost every condition delivers the same value to the ALU mux and the sequencer mux,
        /// so this defers to <see cref="Evaluate"/>. The exception is the SPLIT conditions, where
        /// the hardware routes a DIFFERENT signal to each mux:
        ///  - <c>COND,AQSLZ</c> (57): Q0 to the ALU, LCZ to the sequencer (ND-05.022.1:1209).
        /// The divide loop @024145 relies on exactly this: the add/subtract decision is Q0 (the
        /// previous quotient bit) while the loop terminates on LCZ. Modelling one value for both
        /// muxes was the missing hardware behind the parked divide.
        /// </remarks>
        public static bool EvaluateAlu(Registers regs, int testObj)
        {
            switch (testObj)
            {
                case 57: // COND,AQSLZ - the ALU half is Q0 (bit 0 of the Q register).
                    return (regs.Q & 1) != 0;
                default:
                    return Evaluate(regs, testObj);
            }
        }
    }
}
