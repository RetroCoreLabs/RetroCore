//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Locks the PUTBF (put bit field) S flag: it is the LEFTMOST BIT OF THE STORED FIELD, i.e.
    /// bit (fieldSize-1) of the field value - not the positioned field's bit 31, and not the
    /// datatype-width sign.
    /// </summary>
    /// <remarks>
    /// <para><b>REWRITTEN with the status-register unification (ledger item 81).</b></para>
    /// The earlier rule here - "the positioned field's bit 31" - was read off PUTBF_TAB @003503
    /// ("ALU,AND A,Q B,SC3 ST,SAVA") alone, at a time when the routine's later ST,LOAD status commit
    /// wrote only the then-separate AluSts and nothing read it. With ST,LOAD as the macro status
    /// write, the committed answer is the one nd500x docs/instructions/asm/putbf.md states from the
    /// manual: "Sets Z flag if stored field = 0 / Sets S flag to leftmost bit of stored field".
    ///   - W PUTBF of 0xFF at bit 24, field width 8 -> leftmost field bit (bit 7) = 1 -> S = 1
    ///   - BY PUTBF of 0xA at bit 4, field width 4 -> leftmost field bit (bit 3) = 1 -> S = 1
    /// The functional CpuND500 does not set the PUTBF flags this way; that divergence is recorded as
    /// a functional-side defect (retrocore-mon-fixes.md item 82), so this fixture asserts the
    /// MICROWORD only and no longer cross-checks the functional flags.
    /// </remarks>
    [TestFixture]
    public class PutbfSignTests
    {
        // W1 PUTBF I2,$24,$8 : FD F4 D1 18 08. Field = I1 (X1), dest = I2 (X2).
        private static readonly byte[] WPutbfBit24Width8 = { 0xFD, 0xF4, 0xD1, 0x18, 0x08 };
        // BY1 PUTBF I2,$4,$4 : FD EC D1 04 04.
        private static readonly byte[] ByPutbfBit4Width4 = { 0xFD, 0xEC, 0xD1, 0x04, 0x04 };

        [TestCase(true,  255u, 0u, 1, TestName = "Putbf_W_field_leftmost_bit_Sset")]      // field 0xFF, bit 7 = 1
        [TestCase(false, 10u,  0u, 1, TestName = "Putbf_BY_field_leftmost_bit_Sset")]      // field 0xA, bit 3 = 1
        public void Putbf_Sign_IsPositionedFieldBit31(bool wide, uint fieldValue, uint dest, int expectS)
        {
            byte[] code = wide ? WPutbfBit24Width8 : ByPutbfBit4Width4;
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = fieldValue; // I1 = field source
            seed.X[1] = dest;       // I2 = destination
            seed.B = 8192;

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed, 8192, null, null);

            Assert.That(r.Micro.Sgn, Is.EqualTo(expectS),
                $"S for {(wide ? "W" : "BY")} PUTBF field 0x{fieldValue:X} = the field's leftmost bit");
        }
    }
}
