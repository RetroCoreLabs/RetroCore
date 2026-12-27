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
    /// BI COMP2 (176025B = 0xFC15) through the real carved entry 000027B - the third and last
    /// two-operand BIT instruction, and the one that needed no new capability at all once BMR
    /// followed the presented operand.
    ///
    /// <para>The body, read end to end from the labelled control store:</para>
    /// <code>
    /// 000027B  AND A,BMR ORB TYP,BY SET COND,MZRO JMP 001126   ; op1's byte AND op1's mask
    /// 001126B  C,ALU T,ADIR F,A+1 D,AM#20 JSR 001441 PRF,PCONT ; AM#20 := op1's BIT VALUE,
    ///                                                          ; then present op2 (BMR reloads)
    /// 001441B  AND A,BMR ORB TYP,BY SET COND,MZRO              ; op2's byte AND op2's mask
    /// 001442B  C,ALU T,ADIR F,A+1 D,AM#21 POPRET               ; AM#21 := op2's BIT VALUE
    /// 001127B  A-B-1 CRY,ONE A,AM#20 B,AM#21 JMPMAP ST,SAVA    ; compare the two bit values
    /// </code>
    ///
    /// <para><b>Why the PRF,PCONT placement is the whole point.</b> There are two `A,BMR` reads
    /// - one at the entry for operand 1, one at 001441B for operand 2 - and the operand
    /// advance sits BETWEEN them. Under the old latched-once model both reads used operand 1's
    /// mask, so operand 2's bit was tested at the wrong position. The note in DispatchMap500
    /// said so and refused to enable the row for it; the BMR fix removed that blocker.</para>
    ///
    /// <para><b>What makes these cases discriminating.</b> Each gives the two operands
    /// DIFFERENT bit numbers - a post-indexed source (bit 4, by the manual's
    /// <c>bn = 7 - REM(index/8)</c>) against an absolute destination (not post-indexed, so
    /// bit 0) - and the two BYTES are chosen so that the right answer and the
    /// wrong-mask answer DISAGREE. The comparison is of bit VALUES, so the whole observable
    /// is the status flags, which <c>OracleRunner</c> compares as part of the state.</para>
    /// </summary>
    [TestFixture]
    public sealed class BiComp2OracleTests
    {
        private const uint BaseB = 0x6000;
        private const uint BaseR = 0x6800;

        /// <summary>
        /// BI COMP2 &lt;post-indexed, bit 4&gt;,&lt;absolute, bit 0&gt; on both engines, over the
        /// three combinations that separate "equal bits" from "operand 1's mask reused".
        /// </summary>
        [Test]
        public void Oracle_BiComp2_TwoOperands_EachWithItsOwnBitNumber()
        {
            var tally = new OracleRunner.Tally("bi comp2 (176025B -> 027B)");

            // op1 = B.BITA(R3):H -> ea 06098H, bit 4.  op2 = absolute 060A0H, bit 0.
            //
            // CASE 1: op1 bit4 = 1, op2 bit0 = 0  -> the bits DIFFER.
            // 060A0H is seeded 10H, so bit 4 of THAT byte is set too: under the old
            // latched-once model operand 2 would be tested with mask 10H and read 1,
            // making the bits look EQUAL. Right answer and wrong answer disagree.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;                                   // R3 = 403B -> bit 4
                byte[] code = { 0xFC, 0x15, 0xDA, 0x00, 0x78, 0xC4, 0x00, 0x00, 0x60, 0xA0 };
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0x10),       // op1: bit 4 SET
                    new OracleRunner.MemCell(0x60A0, 1, 0x10),       // op2: bit 0 clear, bit 4 SET
                };
                tally.Count("op1 bit4=1 vs op2 bit0=0 (differ; decoy bit 4 set in op2)",
                    OracleRunner.RunBoth(code, seed, seedMem, null));
            }

            // CASE 2: op1 bit4 = 0, op2 bit0 = 1 -> differ the other way, so the
            // subtraction at 001127B goes negative instead of positive and the sign/carry
            // flags are exercised in the opposite direction.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;
                byte[] code = { 0xFC, 0x15, 0xDA, 0x00, 0x78, 0xC4, 0x00, 0x00, 0x60, 0xA0 };
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0xEF),       // op1: bit 4 CLEAR, rest set
                    new OracleRunner.MemCell(0x60A0, 1, 0x01),       // op2: bit 0 SET, bit 4 clear
                };
                tally.Count("op1 bit4=0 vs op2 bit0=1 (differ, opposite sign)",
                    OracleRunner.RunBoth(code, seed, seedMem, null));
            }

            // CASE 3: both bits 1 -> EQUAL, the zero-result arm. op1's byte has bit 0
            // CLEAR, so a lane that tested op1 with operand 2's mask would call them
            // unequal - the mirror of case 1's decoy.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;
                byte[] code = { 0xFC, 0x15, 0xDA, 0x00, 0x78, 0xC4, 0x00, 0x00, 0x60, 0xA0 };
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0x10),       // op1: bit 4 set, bit 0 CLEAR
                    new OracleRunner.MemCell(0x60A0, 1, 0x01),       // op2: bit 0 set
                };
                tally.Count("both bits 1 (equal; decoy bit 0 clear in op1)",
                    OracleRunner.RunBoth(code, seed, seedMem, null));
            }

            tally.AssertAndPrint();
        }
    }
}
