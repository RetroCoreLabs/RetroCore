//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// Test-condition evaluation (COND field, bits 88-84; guide ND-05.012.01 §9.1).
    /// </summary>
    /// <remarks>
    /// Numeric codes come from the Appendix A COND,* rows (field value = printed F4
    /// value &gt;&gt; 4). Only conditions the real init path exercises are implemented;
    /// the rest throw with their octal code and CS address - the ND5000 Conditions
    /// pattern: real-microcode runs surface exactly what is missing.
    /// </remarks>
    public static class Conditions
    {
        /// <summary>COND,ZRO (2B): main-status Z (S1 bit 5).</summary>
        public const int CondZro = 0x02;

        /// <summary>COND,CRY (3B): main-status C (S1 bit 6).</summary>
        public const int CondCry = 0x03;

        /// <summary>COND,SGN (4B): main-status S (S1 bit 7).</summary>
        public const int CondSgn = 0x04;

        /// <summary>COND,OVFL (5B): main-status O (S1 bit 9).</summary>
        public const int CondOvfl = 0x05;

        /// <summary>COND,K (6B): the K flag.</summary>
        public const int CondK = 0x06;

        /// <summary>COND,SORZ (10B): main-status S or Z.</summary>
        public const int CondSorz = 0x08;

        /// <summary>COND,CNZ (11B): main-status C and not Z ("carry and not zero").</summary>
        public const int CondCnz = 0x09;

        /// <summary>COND,DATOP (7B): data source/destination operand (prefetch-driven).
        /// REAL since milestone 8: the argument operand the last PRF,FADC/walk-PCONT
        /// fetched is a data-MEMORY operand (the ENTS argument loop's 002455B test -
        /// register/constant arguments take the S2-bit-2 trap arm 002352B, the
        /// microcode side of the functional CALL's IOS check).</summary>
        public const int CondDatop = 0x07;

        /// <summary>COND,ENTER (1B, Appendix A "NEXT MACRO INSTR IS ENTER"): the
        /// decoded instruction is an ENTER-type entry point. Milestone 8: CALL
        /// tests it at 002346B after restarting the prefetch at the target.</summary>
        public const int CondEnter = 0x01;

        /// <summary>COND,CONOP (13B, "CONSTANT OPERAND"): the next ORB-deliverable
        /// operand is a constant. Milestone 8: CALL/CALLG's argument-count check
        /// (000317B/000320B select, 002343B tests).</summary>
        public const int CondConop = 0x0B;

        /// <summary>COND,MZRO (14B): micro zero.</summary>
        public const int CondMZro = 0x0C;

        /// <summary>COND,MCRY (15B): micro carry.</summary>
        public const int CondMCry = 0x0D;

        /// <summary>COND,MSGN (16B): micro sign.</summary>
        public const int CondMSgn = 0x0E;

        /// <summary>COND,MOVFL (17B): micro overflow.</summary>
        public const int CondMOvfl = 0x0F;

        /// <summary>
        /// COND,MSEXO (20B): micro SIGN EXOR OVERFLOW - the TRUE signed
        /// less-than, and the next code after MOVFL in the 14B/15B/16B/17B/20B
        /// run of micro-status conditions.
        /// </summary>
        /// <remarks>
        /// <para>ND-05.012.01's condition table gives it a heading of its own,
        /// "True less or greater or equal": <c>Less MSEXO -&gt; true</c>,
        /// <c>Greater or equal MSEXO -&gt; false</c>. That is deliberately
        /// separate from the plain "Signed" block above it, where
        /// <c>Less (M)SGN</c> is the bare sign bit. The sign bit alone gets a
        /// signed comparison WRONG whenever the subtraction overflows; sign XOR
        /// overflow is right for every pair, which is why the bounds checks use
        /// it. The mnemonic table spells the code out: "COND,MSEXOR - TEST COND
        /// IS MICRO SIGN EXOR OVERFLOW".</para>
        /// <para>Its absence was the whole of the LIND/CIND hole - 2,160 golden
        /// vectors, not one of which executed, because 002167B tests it (see
        /// <c>IndexBoundsAdjudicationTests</c>).</para>
        /// </remarks>
        public const int CondMSexo = 0x10;

        /// <summary>COND,MSORZ (22B, "M. SIGN OR M. ZERO" - Appendix A row 363,
        /// F4 000440B &gt;&gt; 4). Milestone 9: the ENTSN/ENTFN max-args clamp
        /// compares LC - max - 1 + 1 and tests sign-or-zero (002471B/002477B) -
        /// LC &lt;= max keeps the caller's count, otherwise LC := max.</summary>
        public const int CondMSorz = 0x12;

        /// <summary>COND,MFUFO (12B): micro float under/overflow (Appendix A
        /// F4 000240B &gt;&gt; 4). Milestone 7 - the F CLR-family arm 000257B tests it.</summary>
        public const int CondMFuFo = 0x0A;

        /// <summary>COND,TRAP (21B): a trap is pending.</summary>
        public const int CondTrap = 0x11;

        /// <summary>COND,MFS (25B): micro floating sign (F4 000520B).</summary>
        public const int CondMFs = 0x15;

        /// <summary>COND,MFO (26B): micro float overflow (F4 000540B).</summary>
        public const int CondMFo = 0x16;

        /// <summary>COND,MFU (27B): micro float underflow (F4 000560B).</summary>
        public const int CondMFu = 0x17;

        /// <summary>COND,MDZ (33B): divide by zero (F4 000660B) - latched by
        /// EX,ARMULA; the F/ entry 000066B selects it and 001261B branches on it.</summary>
        public const int CondMDz = 0x1B;

        /// <summary>COND,ICRDY (32B): instruction memory ready.</summary>
        public const int CondIcRdy = 0x1A;

        /// <summary>COND,SAVC1 (35B): saved condition 1.</summary>
        public const int CondSavC1 = 0x1D;

        /// <summary>COND,SAVC2 (36B): saved condition 2.</summary>
        public const int CondSavC2 = 0x1E;

        /// <summary>COND,LCZ (37B): loop counter zero.</summary>
        public const int CondLcz = 0x1F;

        /// <summary>COND,MCNZ (460B): micro carry AND NOT micro zero - the string
        /// loops' element-count test (added 2026-09-02 for SSPAR/SCHPAR).</summary>
        public const int CondMCnz = 0x13;

        /// <summary>COND,PARITY (700B): odd parity of the last ALU output within
        /// the data-type width (added 2026-09-02 for SSPAR's even/odd arms).</summary>
        public const int CondParity = 0x1C;

        /// <summary>
        /// Evaluates a test condition against the current machine state.
        /// </summary>
        /// <param name="code">
        /// The 5-bit COND code (normally <see cref="CpuState.CondSelected"/>).
        /// </param>
        /// <param name="state">
        /// The microengine state (micro status flags, saved conditions).
        /// </param>
        /// <param name="regs">
        /// The registers (S2 for TRAP, LC for LCZ).
        /// </param>
        /// <param name="address">
        /// The control-store address of the testing word, for diagnostics.
        /// </param>
        /// <returns>
        /// The condition value.
        /// </returns>
        /// <exception cref="NotImplementedException">
        /// Thrown for condition codes not implemented yet, with the octal code and CS
        /// address.
        /// </exception>
        public static bool Evaluate(int code, in CpuState state, Registers regs, int address)
        {
            switch (code)
            {
                // Main-status conditions (guide §9.1 "(M)ZRO" etc.: the M-less
                // variants take the test result from MAIN status, i.e. the S1
                // data-status bits Z=5, C=6, S=7, O=9 per ND-05.009.4 §6.5.1,
                // written by ST,SAVA). These are what the conditional-branch
                // entries 000270B-000303B test after the previous instruction's
                // ST,SAVA - the macro-level flag pipeline.
                case CondZro:
                    return (regs.S1 & Registers.S1Zero) != 0;
                case CondCry:
                    return (regs.S1 & Registers.S1Carry) != 0;
                case CondSgn:
                    return (regs.S1 & Registers.S1Sign) != 0;
                case CondOvfl:
                    return (regs.S1 & Registers.S1Overflow) != 0;
                case CondSorz:
                    return (regs.S1 & (Registers.S1Sign | Registers.S1Zero)) != 0;
                case CondCnz:
                    return (regs.S1 & Registers.S1Carry) != 0 && (regs.S1 & Registers.S1Zero) == 0;

                case CondMZro:
                    return state.MZro;
                case CondMCry:
                    return state.MCry;
                case CondMSgn:
                    return state.MSgn;
                case CondMOvfl:
                    return state.MOvfl;
                case CondMSexo:
                    // Signed less-than done properly: sign XOR overflow. Used by
                    // LIND/CIND's bounds checks (002166B/002170B set it, 002167B
                    // and 002210B test it) and by ENTSN's argument clamp.
                    return state.MSgn ^ state.MOvfl;
                case CondMSorz:
                    return state.MSgn || state.MZro;
                case CondMCnz:
                    // 460B "MICRO CARRY AND NOT M. ZERO" (mnemonic table) - the
                    // string loops' "more elements left" test (SSPAR 004634B,
                    // 004670B: A-B-1 of the count against the index, CRY,ONE).
                    return state.MCry && !state.MZro;
                case CondParity:
                    // 700B "PARITY OF ALU OUTPUT" - odd parity of the last ALU
                    // result (see CpuState.MPar). SSPAR's even arm flips bit 7
                    // when this is true, its odd arm when it is false - the
                    // polarity that makes both arms produce the parity named.
                    return state.MPar;
                case CondK:
                    // K = S1 bit 8 (milestone 7, PINNED - see Registers.S1K):
                    // the ifkgo/if-kgo branch entries 000276/000277 test this.
                    return (regs.S1 & Registers.S1K) != 0;
                case CondLcz:
                    return regs.Lc == 0;

                // ----- The external ARITH unit's float conditions (milestone 7;
                // see ExtArith - status latched at each delivering op) -----
                case CondMDz:
                    return regs.Fpu.Dz;
                case CondMFs:
                    return regs.Fpu.FS;
                case CondMFo:
                    return regs.Fpu.FO;
                case CondMFu:
                    return regs.Fpu.FU;
                case CondMFuFo:
                    return regs.Fpu.FU || regs.Fpu.FO;
                case CondTrap:
                    // INFERRED: "trap pending" = any S2 trap-status bit set, gated by
                    // the TRAPONOFF register the IDLE loop arms every iteration
                    // (NEC-01 §3.17.3: S2 bit 5 activate, bit 6 terminate, bit 10
                    // power fail; guide ch.13: only activate/terminate leave IDLE).
                    // With S2 = 0 this is false and the engine spins - the milestone
                    // behavior. The exact trap-enable masking (TE register) is NOT
                    // settled by the docs and is deliberately not modeled yet.
                    return regs.TrapOnOff != 0 && regs.S2 != 0;
                case CondSavC1:
                    return state.SavC1;
                case CondSavC2:
                    return state.SavC2;

                // ----- Milestone 8: the prefetch-driven conditions of the
                // CALL/ENTS handshake (see the constants' remarks). The live
                // prefetch is reached through Registers.Prefetch - wired at
                // engine construction. -----
                case 0x14:
                    // COND,PDONE (24B, "PART DONE") = S1 BIT 2, the macro
                    // PART-DONE flag - NOT a synchronous-pipe "done" signal.
                    // Milestone 11 CORRECTION of INFERRED items 38/70 (which
                    // read it constant-true): ND-05.012.01's own vector-
                    // instruction example is explicit - `SET COND,PDONE % TEST
                    // RESTART`, `ALU,OR A,XD,S1 B,BM#2 D,S1 % SET PART DONE IN
                    // S1`, `ALU,ANDCB A,XD,S1 B,BM#2 D,S1 % RESET PART DONE`;
                    // ND-05.020.01 ("PD ... signals that a macroinstruction is
                    // partially executed ... such as string instructions") and
                    // ND-30.013.02/NEC-01 both place PD at S1 bit 2. The string
                    // bodies ride it: fresh entry (bit 2 clear) takes the full
                    // setup path (SMOVE 003513B F,NEXT -> 003514B+), a mid-
                    // string restart (bit 2 set by 003371B, cleared at the
                    // 005226B exit) takes the continue arm (003524B) using the
                    // saved AM#11/AL#11 state. Constant-true sent every FRESH
                    // string instruction down the continue arm with stale
                    // state - the milestone-10 "48 pinned SMOVE diverges".
                    return (regs.S1 & (1u << 2)) != 0;
                case CondEnter:
                {
                    // ── Milestone 10: a FAULTED target decode cannot answer the
                    // ENTER question - the real fetch never completed. The
                    // validation must NOT take the ISE arm (002350B-002353B
                    // would pollute S2 with bit 3 and derail the coming
                    // I-walker restart / MOCALL route); it falls through to
                    // 002347B whose JMPMAP stalls and the deferred S2-bit-8
                    // force takes over - the milestone-9 stall model, now
                    // covering the plain instruction-page-fault CALL too (the
                    // swapper's CALL into a not-yet-TSB-mapped PSEG page).
                    // INFERRED; pinned by the swapper attempt + intact MON
                    // milestone tests. ──
                    Prefetch500 p = RequirePrefetch(regs, address);
                    return p.DecodeFaulted || p.IsEnterInstruction;
                }
                case CondConop:
                    return RequirePrefetch(regs, address).NextOperandIsConstant;
                case CondDatop:
                    return RequirePrefetch(regs, address).DatopFlag;
                case CondIcRdy:
                    // Instruction memory ready (milestone 5). The cache/memory
                    // channels are synchronous no-ops here, so the channel is
                    // ALWAYS ready - which is what lets the limit-arm sub
                    // 007605/007606 (SET COND,ICRDY; C,SEQ true -> JMP 7767,
                    // false -> REP) and the trap-sorter head 011022/011023 fall
                    // straight through instead of spinning.
                    return true;
                default:
                    throw new NotImplementedException(
                        $"COND code {Convert.ToString(code, 8)}B tested at CS {Convert.ToString(address, 8)}B not implemented yet");
            }
        }

        /// <summary>
        /// The engine's prefetch processor (milestone 8: ENTER/CONOP/DATOP are
        /// prefetch state). Throws when nothing is wired - a synthetic-word
        /// harness testing these conditions without a prefetch is a setup bug.
        /// </summary>
        private static Prefetch500 RequirePrefetch(Registers regs, int address)
        {
            if (regs.Prefetch == null)
            {
                throw new NotImplementedException(
                    $"prefetch-driven COND tested at CS {Convert.ToString(address, 8)}B with no prefetch wired");
            }
            return regs.Prefetch;
        }
    }
}
