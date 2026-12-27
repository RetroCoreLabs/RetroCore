//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// Named control-store addresses for every microword the engine compares
    /// <c>State.Mpc</c> against (islands, scoped fixes, routine ranges).
    /// </summary>
    /// <remarks>
    /// THE POINT IS KILLING THE OCTAL/DECIMAL RADIX TRAP: the docs, the LABE
    /// cross-reference and the mcread tool all talk OCTAL, the engine compares
    /// DECIMAL, and C# has no octal literals — one wrong conversion silently
    /// targets a completely different routine (it has happened; see the
    /// nd5000-microcode skill's "watch the radix" warning). Every constant here
    /// is the DECIMAL value with the OCTAL address and the real LABE label in
    /// the comment; verify any new entry with
    /// <c>tools\McRead\...\McRead.exe &lt;octal&gt;</c>, which prints both radixes.
    /// Names use the LABE label when the address IS a labeled entry, and
    /// label+offset for unlabeled mid-routine words. Constants only (no enum):
    /// comparing an enum against <c>State.Mpc</c> would force casts, and a
    /// <c>const</c> compiles identically to the literal.
    /// </remarks>
    internal static class CsAddr
    {
        // ---- boot / idle ----
        public const int Trap = 64;                 // @000100 TRAP - cold-boot / trap entry
        public const int Dummy = 67;                // @000103 DUMMY - the idle self-loop (StopOnTrapIdle watches it)

        // ---- SET1D (@000330) 1.0-store pair ----
        public const int ClrdHigh = 201;            // @000311 CLRD - "ALU,FZRO TYP,DR D,ALU,REG37
                                                    // ORCON=0x30" (OR,N + OR,NE), the HIGH half of
                                                    // the A:E pair that "D1 CLR" zeroes
        public const int ClrdLow = 202;             // @000312 - the OR,N-deferred LOW half
        public const int Set1dHigh = 217;           // @000331 (SET1D+1) - "BM26|SC5 = 0x40400000 D,ALU,REG37 ORCON=0x31" high, OR,N
        public const int Set1dLow = 218;            // @000332 (SET1D+2) - FZRO deferred low half
        public const int AxifExponent = 800;        // @001440 - AXIF reads the integer exponent operand (Q,F D,SC3)
        public const int AxidExponent = 808;        // @001450 - AXID reads the same integer exponent operand
        public const int IncrValue = 219;           // @000333 INCR - "ALU,A CRY,ONE TYP,DR", the typed +1
        public const int IncrDeliver = 220;         // @000334 - SC5 -> REG37, the INCR result store
        public const int DecrValue = 221;           // @000335 DECR - "ALU,A-1 TYP,DR", the typed -1
        public const int DecrDeliver = 222;         // @000336 - SC5 -> REG37, the DECR result store

        // ---- jump family ----
        public const int JumpG = 354;               // @000542 JUMPG - address-target ORA,OP read (EA, not memory[EA])
        public const int JumpS = 549;               // @001045 JUMPS - same address-target convention

        // ---- convert family ----
        public const int ByconvSignSelect = 861;    // @001535 (BYCONVW+1) - C,ALU COND,MSGN sign-mask select (reads raw FBUS31)
        public const int HconvByValueWrite = 867;   // @001543 (HCONVBY tail) - sign-extended BY->H typed value write

        // ---- double LOOP result store (DLOOP_COMM @027401). The F/D LOOP constant feeds that were keyed here are gone (B39). ----
        public const int DloopCommStoreHi = 12043;  // @027413 - D LOOP result pair, HIGH (TYP,DR, ORD,OP1, OR,N OR,NE)
        public const int DloopCommStoreLo = 12044;  // @027414 - same pair, deferred LOW (TYP,F)

        // ---- DIVD (@002516) E=high island range ----
        public const int DivdFirst = 1358;          // @002516 DIVD - first word of the double-divide island
        public const int DivdLast = 1377;           // @002541 - last word of the DIVD island range
                                                    // (@002540/@002541 are DIV3D's ORD,OP quotient pair;
                                                    //  @002531/@002532 are DIV2D's ORD,OP1 pair)

        // ---- ATAN2D (@001413) two-operand D island range ----
        // Added 2026-09-22 to repair a build break: CpuND5000UC.cs:5141 references these two and
        // they were missing, so the whole solution failed to compile. The values are NOT a guess -
        // the commit that introduced the reference (b531444cf) names the range four times, in its
        // message and in its own code comments: "ATAN2D @001413..@001416 needs the SAME
        // half-select. It is the only D mathematical function with two operands". Encoded the same
        // way as DivdFirst/DivdLast above: decimal word index, octal @address in the comment.
        public const int Atan2dFirst = 779;         // @001413 ATAN2D - operand 1 high, first word of the island
        public const int Atan2dLast = 782;          // @001416 - operand 2 extension, last word of the island

        // ---- constant mismatch branch vectors (ND-05.020.01 8.8: ECMB forces a CSA of 60B-77B) ----
        // CMIS00 @000060 -> CMIS_I_SF @027427 (integer constant to single float, F instructions)
        // CMIS01 @000061 -> CMIS_I_DF @027432 (integer constant to double, D instructions)
        // CMIS02 @000062 -> CMIS_F_DF @003153 (32 bits as the high half of a double, 32LZ)
        // CMIS03-CMIS17 @000063-@000077 -> ILL_OP_SPEC @003136
        public const int CmisBase = 48;             // @000060 CMIS00 (the vector is CmisBase + TPCMB)
        public const int CmisIntToSingle = 0;       // TPCMB code: F instruction, :S/:B/:H constant
        public const int CmisIntToDouble = 1;       // TPCMB code: D instruction, :S/:B/:H constant
        public const int CmisWordToDouble = 2;      // TPCMB code: D instruction, :W/:F constant


        // ---- CALLG (@000650) transfer word ----
        public const int CallG1 = 1996;             // @003714 CALLG_1 - the CALLG control-transfer word (L <- P, P <- SC12)

        // ---- the MON-call exit handed back to the real microcode (2026-09-09, ND5000UC rung 10) ----
        // CALL_MON (003744) takes the queue lock through LOCK_QUE (003754: T,PUSH -> 025442), recovers
        // the MON number, marshals the arguments and writes the stop record (CALL_MON9 004002-004012),
        // then P := L and CALL_END (013613) screens MCNO before CALL_END9 finishes the stop:
        // clear MIC,STS bit 2, SET_IDLE, SC10 := 3 (ANSWER), MSG_END0 -> N5STA := 3 -> GIVEINT
        // (doorbell) -> MSG_END_1 -> CNTXTSAVE -> UNLOCK_QUE -> IDLE. The C# seam stands in for
        // CALL_MON..CALL_MON9 (the flat model has already consumed the argument specifiers, which
        // CALL_MON8 would re-decode with G,OPS) and then enters LOCK_QUE with CALL_END9 pushed as the
        // return address, so everything from the lock onward - the answer, the doorbell, the context
        // save and the later 3MONCO restart through MSG_CONMC - is the microcode's own.
        public const int LockQue = 11042;           // @025442 LOCK_QUE - take X5SEM (TSET via LOCK_COM1), returns to the caller
        public const int CallEnd9 = 6045;           // @013635 CALL_END9 - the normal MON-stop exit into MSG_END0/GIVEINT/CNTXTSAVE/IDLE

        // ---- context save/load: the pending-call (CALL->ENTS) state carry (2026-09-10, ND5000UC rung 18) ----
        // A CALL sets Regs.PendingCallReturn (the C# ENTS-frame arming) but that is NOT part of the ND-500
        // register block CNTXTSAVE/CNTXTLOAD copy, so when a process page-faults at its callee's ENTS fetch,
        // is context-SAVED, then later context-LOADED and resumed, the resumed ENTS sees PendingCallReturn==0
        // and builds NO frame (B stays stale) -> rung-18 2067B. We stash the pending-call state keyed by the
        // process's context-block address at CNTXTSAVE+5 (where DPA = the block base) and restore it at
        // CNTXTLOAD1+1 (where L is restored and DPA still = the block base). SINGLE-INSTRUCTION ENTS ISE
        // vectors never execute these routines, so the golden-vector sweep is untouched.
        public const int CntxtSaveDpaSet = 6587;    // @014673 CNTXTSAVE+5 - "A,SC12 B,SC13 D,DAC,DPA": DPA := context-block base
        public const int CntxtLoadLRestored = 6640; // @014760 CNTXTLOAD1+1 - "A,SC4 B,SC14 D,IAC,L": L := saved return; DPA still = block base

        // ---- DWRITE double-result pair store (DWRITE_0 @020531 / DWRITE_1 @020532) ----
        public const int Dwrite0 = 8537;            // @020531 DWRITE_0 - shared D-lane pair store, HIGH half -> A bank
        public const int Dwrite1 = 8538;            // @020532 DWRITE_1 - OR,N-deferred LOW half -> E bank
        // The DWRITE_1 caller high-words (each is "A,SC5 D,ALU,REG37 ORCON=0x30/31" inside its routine):
        public const int DwriteCallIntd0 = 8426;    // @020352 (INTD_0+1) - INTD result high
        public const int DwriteCallIntd1 = 8434;    // @020362 (INTD_1 tail) - INTD result high, second exit
        public const int DwriteCallSqrtd = 8474;    // @020432 (SQRTD_0+2) - SQRTD result high
        public const int DwriteCallTand3 = 11317;   // @026065 TAND_3 - TAND result high
        public const int DwriteCallTand5 = 11328;   // @026100 (TAND_5-1) - TAND result high, second exit
        public const int DwriteCallXredu = 11333;   // @026105 (XREDU_F-1) - reduction-path result high
        public const int DwriteCallAaps = 12071;    // @027447 (DWRITE_AAPS tail) - AAP-status D-write high
        public const int DwriteCallX = 12078;       // @027456 (DWRITE_X+1) - exponent-scale D-write high

        // ---- DIVF reciprocal-refinement remainder words (DIVFI_V9 tail @024234-024242) ----
        public const int DivfRemScale = 10401;      // @024241 - "AAP2,IMULU A,BM23 B,SC10 D,SC10" remainder minuend: SC10 * 2^19 (BM23 is OCTAL = bit 19), low 32 bits
        public const int DivfQvIssue = 10402;       // @024242 - "ALU,A Q,F AAP2,IMULU A,SC12 B,SC6 D,SC11" q*V product, low 32 bits -> D,SC11; Q,F keeps ALU (q-hat)

        // ---- integer divide exception-status words (DIV_INT @024120 / INTDN @024136) ----
        public const int DivIntOvflStatus = 10325;  // @024125 - INT_MIN/-1 overflow: ST,LOAD OR A,SARG=001200 (O+S)
        public const int DivIntDzPosStatus = 10333; // @024135 - pos-dividend divide-by-zero: OR A,BM14 (DZ), S=0
        public const int DivIntDzNegStatus = 10335; // @024137 - neg-dividend divide-by-zero: OR A,SARG=010200 (DZ+S)
        public const int DivIntDzZeroStatus = 10338; // @024142 - ZERO-dividend divide-by-zero: OR A,SARG=010040 (DZ+Z)
        public const int DesOutrZeroStatus = 9026;  // @021502 DES_OUTR_1W+2 - "OR A,BM05 B,SC4 ST,LOAD",
                                                    // the decimal-output ZERO result status (BM05 = Z, bit 5)

        // ---- DIV_64 low-word loop (DIV64L2 @024440/@024441, LC=0o36) ----
        public const int DesOutrSignStatus = 9039;  // @021517 - "ANDCA/OR A,BM07 B,SC4 ST,LOAD", the
                                                    // decimal-output SIGN status (BM07 = S, bit 7):
                                                    // OR sets it for a nonzero result, ANDCA clears it
        public const int BcdcOvflStatus = 9943;     // @023327 BCDC_OVF_END+6 - "ALU,OR A,SARG B,SC1
                                                    // D,SC1 ST,LOAD", the PWCONV integer-overflow
                                                    // status commit; SARG carries K (bit 8) and O
                                                    // (bit 9). ORed onto the status, never assigned
        public const int DivfRecipSeed = 10366;    // @024176 DIVFI_00 - the float-divide reciprocal-seed
                                                    // IMULUD(BM20, SC6); the ONLY word that may arm the
                                                    // power-of-two normalize latch
        public const int Div64L1Loop = 10505;       // @024411 - the HIGH-half loop-back word of DIV_64 pass 1
        public const int Div64L2Loop = 10529;       // @024441 - the loop-back word; its AQSLZ exit runs ONE pass past LC==0 (32nd low bit; see Conditions case 57)

        // ---- REM_D tail (shared with the DIV_64 core @024400) ----
        public const int RemdQuotHigh = 11896;      // @027170 - REM_D quotient HIGH via ORD,OP (TYP,DF, ORCON=0x31 OR,N)
        public const int RemdQuotLow = 11897;       // @027171 - REM_D quotient deferred LOW (TYP,F)

        // ---- EXPF/EXPD 2^k scale issue words (same D<-AAP / Q<-ALU split as DivfQvIssue) ----
        public const int ExpfScaleIssue = 11203;    // @025703 - "ALU,A Q,F AAP2,IMUL A,BM26 B,SC2 D,SC2" (k*BM26 -> SC2, Q keeps BM26)
        public const int ExpdScaleIssue = 11224;    // @025730 - the EXPD sibling, same shape

        // ---- double MULAD (MULADD_01 @027222 / MULADD_02 @027226) ----
        public const int MuladdAddIssue = 11924;    // @027224 (MULADD_01+2) - "AAP2,ADD TYP,DR" second-op issue (product feed)
    }
}
