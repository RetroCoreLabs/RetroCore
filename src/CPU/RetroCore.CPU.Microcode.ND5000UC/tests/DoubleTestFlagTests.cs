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
    /// Locks the double-precision float TEST (opcode 0x46, IMAP dataType 5) Z/S flags: the flag must
    /// reflect the FULL 64-bit operand (D_n = E:A), not just one 32-bit half.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug this exists to catch.</b></para>
    /// The float-test path (TESTF/TESTD -> TESTFD @003171) loads only ONE 32-bit half of the operand
    /// into SC1, so its ST,SAVC flags reflected the low word alone. For a DOUBLE that dropped the high
    /// (E) half entirely. The fix recomputes Z/S from the full 64-bit operand at TESTFD when the macro
    /// datatype is double (CpuND5000UC ST,SAVC block, scoped to Mpc 003171 + InstrDt 5).
    /// <para>The RULE is the manual's, ND-05.009.4 line 2525: "An operand with exponent = 0 is treated
    /// as exactly zero, with no respect to the sign nor the mantissa." A double's exponent is bits
    /// 62..54, so a zero exponent gives Z=1 and S=0 whatever the mantissa and whatever the sign, and
    /// only a nonzero exponent lets bit 63 set S. Re-adjudicated 2026-09-21: these cases used to pin
    /// nd500x Test.c's rule instead (Z = whole 64-bit value nonzero, S = raw bit 63), which the manual
    /// contradicts and which made a 32-bit constant, a nonzero high half and -0.0 all read wrong. The
    /// corpus agrees with the manual - Test_D_NegZero ends st=32, Z alone - but carries no vector with
    /// a zero exponent over a nonzero mantissa, which is why only these tests saw it.</para>
    /// These cases pin BOTH halves and cross-check the functional CpuND500.
    /// </remarks>
    [TestFixture]
    public class DoubleTestFlagTests
    {
        // D TEST <constant>: 46 CF <4 big-endian bytes>. A :W constant of a D instruction is 32LZ in
        // ND-05.009.4 Table 13: the 32 bits are the MOST significant half of the double and the 32
        // least significant bits are zero filled (0xAAAAAAAA gives 0xAAAAAAAA00000000).
        private static byte[] TestConst(uint bits) => new byte[]
        {
            0x46, 0xCF, (byte)(bits >> 24), (byte)(bits >> 16), (byte)(bits >> 8), (byte)bits,
        };

        // D TEST b.0: 46 C1 00 - a B-relative memory double at B+0 (high word first, big-endian).
        private static readonly byte[] TestMemB0 = { 0x46, 0xC1, 0x00 };

        [TestCase(0x00000000u, 1, 0, TestName = "DoubleTest_const_0_zero")]           // +0.0
        [TestCase(0x00000001u, 1, 0, TestName = "DoubleTest_const_1_zeroExponent")]   // exponent 0 -> exactly zero
        // 0xAAAAAAAA00000000: sign 1, exponent field 0x0AA, not zero -> Z=0, S=1 (Table 13, 32LZ).
        // Was Z=1, S=0 under the old assumption that a 32 bit constant is the LOW half of the double.
        // The functional CPU follows the manual; the microword lane still reads the constant as the
        // low half (CpuND5000UC TESTFD net-effect recompute), so this case is RED on the microword side.
        [TestCase(0xAAAAAAAAu, 0, 1, TestName = "DoubleTest_const_AAAA_zeroExponent")]
        public void DoubleTest_Constant_FullOperandFlags(uint bits, int expectZ, int expectS)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.B = 8192;
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(TestConst(bits), seed, 8192, null, null);

            // The manual first: the functional CPU is held to it, then the microword lane.
            Assert.That(r.Functional.Zro, Is.EqualTo(expectZ), $"functional Z for double const 0x{bits:X8}");
            Assert.That(r.Functional.Sgn, Is.EqualTo(expectS), $"functional S for double const 0x{bits:X8}");
            Assert.That(r.Micro.Zro, Is.EqualTo(expectZ), $"microword Z for double const 0x{bits:X8}");
            Assert.That(r.Micro.Sgn, Is.EqualTo(expectS), $"microword S for double const 0x{bits:X8}");
        }

        // Memory doubles at B+0, big-endian (high word first). These exercise what the constant form
        // CANNOT: a nonzero HIGH half with a zero low half (zero-detect must see the high half) and a
        // NEGATIVE double (sign from bit 63 = high word's bit 31).
        [TestCase(0x00000000u, 0x00000000u, 1, 0, TestName = "DoubleTest_mem_allzero")]
        [TestCase(0x00000001u, 0x00000000u, 1, 0, TestName = "DoubleTest_mem_high_1_zeroExponent")]
        [TestCase(0x00000000u, 0x00000001u, 1, 0, TestName = "DoubleTest_mem_low_1_zeroExponent")]
        [TestCase(0xBFF00000u, 0x00000000u, 0, 1, TestName = "DoubleTest_mem_negative")] // -1.0 double: sign from bit 63
        public void DoubleTest_Memory_FullOperandFlags(uint high, uint low, int expectZ, int expectS)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.B = 8192;
            MacroInstructionOracle.MemCell[] mem =
            {
                new MacroInstructionOracle.MemCell(8192, 4, high),  // high word first (big-endian)
                new MacroInstructionOracle.MemCell(8196, 4, low),
            };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(TestMemB0, seed, 8192, mem, null);

            Assert.That(r.Micro.Zro, Is.EqualTo(expectZ), $"Z for double 0x{high:X8}{low:X8}");
            Assert.That(r.Micro.Sgn, Is.EqualTo(expectS), $"S for double 0x{high:X8}{low:X8}");
            Assert.That(r.Micro.Zro, Is.EqualTo(r.Functional.Zro), "Z must match functional");
            Assert.That(r.Micro.Sgn, Is.EqualTo(r.Functional.Sgn), "S must match functional");
        }

        /// <summary>
        /// #50 double -0.0 (high=0x80000000, low=0): magnitude zero (Z=1), bit 63 set (S=1).
        /// FIXED 2026-08-21. The double float-TEST flags come from a C#-side net-effect recompute
        /// (CpuND5000UC ST,SAVC block, scoped to Mpc 003171 + InstrDt 5) - NOT faithful microcode - which
        /// tested the RAW 64-bit value for zero (dv==0), so -0.0 (0x8000000000000000, nonzero bits)
        /// wrongly reported Z=0. All three references (nd500x instruction_helpers.c:868-869 magnitude
        /// mask, functional CpuND500, the manual) say the zero test is on the MAGNITUDE, so -0.0 is zero.
        /// The recompute now masks the sign bit before the zero test. This was a clear C# bug against the
        /// cited reference, not a microcode tie-break. (The SINGLE-float S=0 case IS still a tie-break -
        /// that path runs the real microcode - see FloatTest_NegZero_KnownDivergence.)
        /// </summary>
        [Test]
        public void DoubleTest_NegZero_Contract()
        {
            MacroOracleState seed = new MacroOracleState { B = 8192 };
            MacroInstructionOracle.MemCell[] mem =
            {
                new MacroInstructionOracle.MemCell(8192, 4, 0x80000000u),  // high word (bit 63)
                new MacroInstructionOracle.MemCell(8196, 4, 0x00000000u),  // low word
            };
            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(TestMemB0, seed, 8192, mem, null);

            Assert.That(r.Micro.Zro, Is.EqualTo(1), "double -0.0: Z=1 (exponent 0 -> exactly zero)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(0), "double -0.0: S=0 (exponent 0 -> the sign is not consulted)");
            Assert.That(r.Micro.Zro, Is.EqualTo(r.Functional.Zro), "Z must match functional");
            Assert.That(r.Micro.Sgn, Is.EqualTo(r.Functional.Sgn), "S must match functional");
        }
    }
}
