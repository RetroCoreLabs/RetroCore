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
    /// BI MOVE (176013B = 0xFC0B) through the real carved entry 000017B - the first
    /// TWO-OPERAND bit instruction the engine can run.
    ///
    /// <para><b>What was actually wrong, and it was not a missing feature.</b> The engine
    /// latched BMR ONCE, at decode, from operand 1 (the first fetch code: <c>_regs.Bmr =
    /// _ops[0].BitNumber</c>), and a comment concluded that a two-bit-operand instruction
    /// "would need the microcode's own per-operand reload words ... so that case cannot arise
    /// yet". That model is wrong, and the microcode says so itself. BI SWAP's body:</para>
    /// <code>
    /// 001775B  ALU,AND A,AM#20 B,BMR                      ; operand 1's bit, via BMR
    /// 001776B  ALU,ADIR A,XD,BMR D,AM#30 ... PRF,PCONT    ; SAVE BMR, then present operand 2
    /// 001777B  ... D,AM#21 ORB TYP,BY                     ; operand 2's byte
    /// 002000B  ALU,AND A,AM#21 B,BMR                      ; operand 2's bit, via BMR AGAIN
    /// 002011B  ALU,BDIR B,AM#30 D,BMR                     ; RESTORE operand 1's BMR
    /// 002014B  C,ALU T,ANDCB F,OR A,AM#20 B,BMR ... MEM,WR1
    /// </code>
    /// <para>The microcode SAVES BMR across the operand-2 presentation and RESTORES it after.
    /// You only save what you cannot reconstruct - so presenting an operand CLOBBERS BMR, i.e.
    /// the operand-presentation hardware writes it, once per operand. Two engine fixes follow:
    /// BMR now reloads at the PRF,PCONT step, and <c>A,XD,BMR</c> (ASEL 724B, field-extracted
    /// from word 001776B) reads the raw bit NUMBER - the counterpart of <c>D,BMR</c>.</para>
    ///
    /// <para><b>Why this test is the discriminator.</b> Each case gives the two operands
    /// DIFFERENT bit numbers: the source is post-indexed (bit 4 by the manual's rule
    /// <c>bn = 7 - REM(index/8)</c>) and the destination is absolute (not post-indexed, so
    /// bit 0). Under the old latched-once model the destination write would use the SOURCE's
    /// mask 010H instead of 001H - a wrong byte, in memory, silently. Both bit values are
    /// exercised so the conditional ALU arms are both covered: 001120B clears the destination
    /// bit on one and sets it on the other.</para>
    /// </summary>
    [TestFixture]
    public sealed class BiMoveOracleTests
    {
        private const uint BaseB = 0x6000;
        private const uint BaseR = 0x6800;

        /// <summary>
        /// BI MOVE &lt;post-indexed source, bit 4&gt;,&lt;absolute destination, bit 0&gt; -
        /// run on both engines with the destination byte read back and compared.
        /// </summary>
        [Test]
        public void Oracle_BiMove_TwoOperands_EachWithItsOwnBitNumber()
        {
            var tally = new OracleRunner.Tally("bi move (176013B -> 017B)");

            // Source operand: B.BITA(R3):H, the manual's p.133 worked example shape - ea 06098H,
            // bit 4. Destination: absolute 060A0H, no post-indexing, so bit 0.
            // SOURCE BIT SET -> the destination's bit 0 must be SET (001120B's OR arm).
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;                                   // R3 = 403B -> bit 4
                byte[] code = { 0xFC, 0x0B, 0xDA, 0x00, 0x78, 0xC4, 0x00, 0x00, 0x60, 0xA0 };
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0x10),       // source: bit 4 set
                    new OracleRunner.MemCell(0x60A0, 1, 0x00),       // destination: all clear
                };
                OracleRunner.MemCell[] check = { new OracleRunner.MemCell(0x60A0, 1, 0) };
                tally.Count("src bit4 SET -> dst bit0 set",
                    OracleRunner.RunBoth(code, seed, seedMem, check));
            }

            // SOURCE BIT CLEAR -> the destination's bit 0 must be CLEARED (the ANDC arm), and the
            // other seven bits must survive. Seeded 0FFH so a wrong mask shows up as the wrong
            // bit going down.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;
                byte[] code = { 0xFC, 0x0B, 0xDA, 0x00, 0x78, 0xC4, 0x00, 0x00, 0x60, 0xA0 };
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0xEF),       // source: bit 4 clear
                    new OracleRunner.MemCell(0x60A0, 1, 0xFF),       // destination: all set
                };
                OracleRunner.MemCell[] check = { new OracleRunner.MemCell(0x60A0, 1, 0) };
                tally.Count("src bit4 CLEAR -> dst bit0 cleared",
                    OracleRunner.RunBoth(code, seed, seedMem, check));
            }

            // Both operands post-indexed, with the SAME index value, so both bit numbers are 4.
            // This is the case the old latched-once model would also get right - it is here so a
            // failure can be told apart from a general BI-move breakage.
            {
                OracleState seed = new OracleState { B = BaseB, R = BaseR };
                seed.X[2] = 0x103;
                byte[] code = { 0xFC, 0x0B, 0xDA, 0x00, 0x78, 0xDA, 0x00, 0xA0 };
                OracleRunner.MemCell[] seedMem =
                {
                    new OracleRunner.MemCell(0x6098, 1, 0x10),
                    new OracleRunner.MemCell(0x60C0, 1, 0x00),
                };
                OracleRunner.MemCell[] check = { new OracleRunner.MemCell(0x60C0, 1, 0) };
                tally.Count("both operands bit4 (control)",
                    OracleRunner.RunBoth(code, seed, seedMem, check));
            }

            tally.AssertAndPrint();
        }
    }
}
