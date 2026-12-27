//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// BI SWAP (176275B = 0xFCBD) through the real carved entry 000240B, body 001775B-002014B.
    ///
    /// <para>This is the instruction whose microcode PROVED the BMR model was wrong. It cannot
    /// work unless each operand gets its own bit number, and the body says so out loud: it SAVES
    /// BMR before presenting operand 2 and RESTORES it before writing operand 1 back.</para>
    /// <code>
    /// 000240B  ALU,BDIR D,AM#20 ORB TYP,BY JMP 001775        ; operand 1's byte
    /// 001775B  ALU,AND A,AM#20 B,BMR SET COND,MZRO ST,SAVA   ; operand 1's BIT
    /// 001776B  ALU,ADIR A,XD,BMR D,AM#30 CSAVE PRF,PCONT     ; SAVE BMR, present operand 2
    /// 001777B  ... D,AM#21 ORB TYP,BY                        ; operand 2's byte
    /// 002000B  ALU,AND A,AM#21 B,BMR                         ; operand 2's BIT (reloaded BMR)
    /// 002005B  C,ALU T,ANDCB F,OR A,AM#21 B,BMR D,AM#21      ; set/clear operand 2's bit
    /// 002006B  ... MEM,WR1 AA,EA2                            ; write operand 2's byte back
    /// 002007B  ALU,A-B-1 A,AM#22 B,EA1 SET COND,MZRO         ; SAME BYTE? (aliasing)
    /// 002010B  C,ALU T,ADIR F,BDIR A,AM#21 B,AM#20 D,AM#20   ; if so, keep the updated byte
    /// 002011B  ALU,BDIR B,AM#30 D,BMR                        ; RESTORE operand 1's BMR
    /// 002014B  C,ALU T,ANDCB F,OR A,AM#20 B,BMR ... MEM,WR1 AA,EA1   ; write operand 1 back
    /// </code>
    ///
    /// <para>The cases below give the two operands DIFFERENT bit numbers - post-indexed source
    /// (bit 4 by <c>bn = 7 - REM(index/8)</c>) against an absolute destination (not post-indexed,
    /// so bit 0). A single latched BMR would write the wrong bit into at least one of the two
    /// bytes, and BOTH bytes are read back and compared against the functional lane.</para>
    /// </summary>
    /// <para><b>PASSING since 2026-09-21, and the diagnosis that got here is worth keeping,
    /// because the obvious one was wrong twice.</b> The failure looked like a SAVED-CONDITION
    /// bug - 002014B taking the F,OR arm where T,ANDCB was due. It was not. A per-microword
    /// trail (<c>BiSwapMicrowordTrailTests</c>) showed the saved conditions were correct all
    /// along and that operand 1's EFFECTIVE ADDRESS was gone by the first body word:</para>
    /// <code>
    /// 240    ... EA1=00006098 EA2=000060A0      &lt;- decode had both right
    /// 1775   ... EA1=000060A0 EA2=000060A0      &lt;- operand 1's EA replaced by operand 2's
    /// </code>
    /// <para>Everything followed from that one value: 002014B writes operand 1 back through
    /// <c>AA,EA1</c>, so it landed in operand 2's byte, and 002007B's aliasing compare
    /// (AM#22 against EA1) then matched, firing 002010B's same-byte fix-up too - which is
    /// what set bit 4 in operand 2's byte in the third case.</para>
    /// <para>THREE ENGINE DEFECTS, ALL THE SAME SHAPE: something resolved "the" destination
    /// for an instruction that has TWO. (1) the swap EA look-ahead ran on a word that does
    /// not advance the operand cursor - BI SWAP's entry 000240B carries neither PRF,PCONT nor
    /// EA1INH, unlike 000241B/000242B which carry both; (2) the SWAP store arm demanded ORMEM,
    /// so the BI body's plain <c>MEM,WR1</c> writes fell into the destination-operand
    /// redirects; (3) the ORD register arms 002004B/002013B wrote the destination register
    /// twice instead of one operand each. Each is fixed by the rule the microcode states -
    /// the WORD names its operand, through the EA latch it passes.</para>
    [TestFixture]
    public sealed class BiSwapOracleTests
    {
        private const uint BaseB = 0x6000;
        private const uint BaseR = 0x6800;

        /// <summary>
        /// Swap a set bit with a clear one, and a clear bit with a set one, across two operands
        /// whose bit numbers differ. Both bytes are checked, so neither write can hide.
        /// </summary>
        [Test]
        public void Oracle_BiSwap_TwoOperands_EachWithItsOwnBitNumber()
        {
            var tally = new OracleRunner.Tally("bi swap (176275B -> 240B)");

            // operand 1 = B.BITA(R3):H -> ea 06098H, bit 4.  operand 2 = absolute 060A0H, bit 0.
            // 1 <-> 0 : afterwards op1's bit 4 must be CLEAR and op2's bit 0 must be SET.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;                                   // R3 = 403B -> bit 4
                byte[] code = { 0xFC, 0xBD, 0xDA, 0x00, 0x78, 0xC4, 0x00, 0x00, 0x60, 0xA0 };
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0x10),       // op1: bit 4 SET
                    new OracleRunner.MemCell(0x60A0, 1, 0x00),       // op2: bit 0 clear
                };
                OracleRunner.MemCell[] check =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0),
                    new OracleRunner.MemCell(0x60A0, 1, 0),
                };
                tally.Count("op1 bit4=1 <-> op2 bit0=0",
                    OracleRunner.RunBoth(code, seed, seedMem, check));
            }

            // The other direction, with every OTHER bit set in both bytes so a wrong mask shows
            // up as the wrong neighbour moving.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;
                byte[] code = { 0xFC, 0xBD, 0xDA, 0x00, 0x78, 0xC4, 0x00, 0x00, 0x60, 0xA0 };
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0xEF),       // op1: bit 4 CLEAR, rest set
                    new OracleRunner.MemCell(0x60A0, 1, 0x01),       // op2: bit 0 SET, rest clear
                };
                OracleRunner.MemCell[] check =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0),
                    new OracleRunner.MemCell(0x60A0, 1, 0),
                };
                tally.Count("op1 bit4=0 <-> op2 bit0=1",
                    OracleRunner.RunBoth(code, seed, seedMem, check));
            }

            // Both bits already equal - the swap must be a no-op on both bytes. This catches a
            // set/clear arm that fires unconditionally.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;
                byte[] code = { 0xFC, 0xBD, 0xDA, 0x00, 0x78, 0xC4, 0x00, 0x00, 0x60, 0xA0 };
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0x10),
                    new OracleRunner.MemCell(0x60A0, 1, 0x01),
                };
                OracleRunner.MemCell[] check =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0),
                    new OracleRunner.MemCell(0x60A0, 1, 0),
                };
                tally.Count("both bits already 1 (no-op)",
                    OracleRunner.RunBoth(code, seed, seedMem, check));
            }

            tally.AssertAndPrint();
        }
    }
}
