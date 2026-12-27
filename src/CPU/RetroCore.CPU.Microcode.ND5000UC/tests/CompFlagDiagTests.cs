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
    /// Locks the COMP sign/overflow convention as an EXECUTABLE test across the overflow boundary,
    /// AFTER the microword ST,SAVC fix (CpuND5000UC.cs case 5). Both engines now follow the ND-500
    /// "true comparison" rule:
    ///
    ///   S = raw sign of (X1 - X2) XOR overflow   (the TRUE signed ordering)
    ///   O = 0                                     (overflow consumed into the sign correction)
    ///   Z, C from the raw subtract.
    ///
    /// This is the ND-500 Reference Manual Ch 10.9 behaviour, confirmed to be what the REAL COMP
    /// microcode (@000241, ST,SAVC + COND,MSEXO) does - so the microword and the functional
    /// CpuND500 AGREE on every case now (overflowing or not). Earlier this test asserted the
    /// microword produced RAW flags; that was a microword-emulator bug in ST,SAVC (it copied the
    /// raw ALU flags like SAVA). History: the differential oracle surfaced the mismatch, the real
    /// microcode + manual + functional CPU all agreed on the corrected sign, and the fix went into
    /// the microword. Now every COMP case is a MATCH.
    /// </summary>
    [TestFixture]
    public class CompFlagDiagTests
    {
        // Signed overflow of A - B: operands differ in sign AND result sign differs from A's sign.
        private static int SubOverflow(uint a, uint b)
        {
            uint result = a - b;
            return (((a ^ b) & (a ^ result)) >> 31) != 0 ? 1 : 0;
        }

        private static int RawSign(uint a, uint b) => (int)(((a - b) >> 31) & 1);

        [TestCase(3u, 7u, TestName = "Comp_3_minus_7")]              // negative, no overflow
        [TestCase(10u, 7u, TestName = "Comp_10_minus_7")]           // positive, no overflow
        [TestCase(7u, 7u, TestName = "Comp_7_minus_7")]             // zero
        [TestCase(0x80000000u, 1u, TestName = "Comp_INTMIN_minus_1")]           // overflow
        [TestCase(0x7FFFFFFFu, 0xFFFFFFFFu, TestName = "Comp_INTMAX_minus_neg1")] // overflow
        [TestCase(0x80000000u, 0x7FFFFFFFu, TestName = "Comp_INTMIN_minus_INTMAX")] // overflow
        [TestCase(0xFFFFFFFFu, 0x7FFFFFFFu, TestName = "Comp_neg1_minus_INTMAX")]    // no overflow
        public void Comp_FlagConvention_IsLocked(uint x1, uint x2)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = x1;
            seed.X[1] = x2;
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0x34, 0xD1 }, seed);   // COMP W1 R2

            int rawSign = RawSign(x1, x2);
            int ovfl = SubOverflow(x1, x2);
            int corrected = rawSign ^ ovfl;

            // Both engines now follow the ND-500 "true comparison" rule and AGREE on every case.
            Assert.That(r.Match, Is.True, $"COMP must agree on both engines; got {r.Diff}");

            // Corrected sign (raw sign XOR overflow) and O cleared, on BOTH engines.
            Assert.That(r.Micro.Sgn, Is.EqualTo(corrected), "micro S = raw sign XOR overflow");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(0), "micro COMP clears O");
            Assert.That(r.Functional.Sgn, Is.EqualTo(corrected), "functional S = raw sign XOR overflow");
            Assert.That(r.Functional.Ovfl, Is.EqualTo(0), "functional COMP clears O");
        }
    }
}
