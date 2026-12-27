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
    /// A DOUBLE constant operand - specifier 0xCC, ND-500 Reference Manual "constant :D" = 0CCH,
    /// eight data bytes - decodes on the microword CPU and feeds the D-type arithmetic with all
    /// 64 bits.
    /// </summary>
    /// <remarks>
    /// B31 (ND5000UC BUGS.md, 2026-09-27): on the ND-5000 microword lanes every domain that used
    /// a double constant hung at its first one. CPU-STAT's runtime at 0x0800411B is
    /// <code>5F CC 40 40 00 00 00 00 00 00   d4 + $2.0</code>
    /// and the operand decoder's default arm threw "Operand specifier 0xCC ... not implemented
    /// yet", the station stopped the CPU, and SINTRAN's `run` never returned. The fixture is that
    /// exact instruction. D4 = (A4 : E4), A = HIGH. CPU-STAT's constant 0x4040000000000000 is 1.0
    /// in the ND-500 double format (9-bit exponent at bits 62-54 biased 256, hidden bit, 0.5 &lt;=
    /// M &lt; 1: 1.0 = 0.5 * 2^1 -> exponent 257 = 0x101 -> 0x101 &lt;&lt; 54 = 0x4040000000000000).
    /// The expected encodings come from Aap.DoubleFromDouble - the codec both engines are held to -
    /// not from hand arithmetic (the first draft of this test placed the exponent field one bit
    /// low and asserted a wrong constant).
    /// </remarks>
    [TestFixture]
    public class DoubleConstantOperandTests
    {
        // CPU-STAT 0x0800411B, byte for byte.
        private static readonly byte[] CpuStatDoubleAdd =
            { 0x5F, 0xCC, 0x40, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

        [Test]
        public void DoubleAdd_DoubleConstant_CpuStatInstruction_MatchesFunctional()
        {
            ulong one = Aap.DoubleFromDouble(1.0, out _, out _);
            Assert.That(one, Is.EqualTo(0x4040000000000000UL), "CPU-STAT's constant bytes are 1.0 in the ND-500 double codec");
            ulong two = Aap.DoubleFromDouble(2.0, out _, out _);
            ulong three = Aap.DoubleFromDouble(3.0, out _, out _);

            MacroOracleState seed = new MacroOracleState();
            seed.A[3] = (uint)(two >> 32);   // D4 = 2.0, A = HIGH
            seed.E[3] = (uint)two;
            seed.B = 8192;

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(CpuStatDoubleAdd, seed, 8192, (MacroInstructionOracle.MemCell[]?)null, null);

            ulong microD4 = ((ulong)r.Micro.A[3] << 32) | r.Micro.E[3];
            ulong funcD4 = ((ulong)r.Functional.A[3] << 32) | r.Functional.E[3];

            Assert.That(microD4, Is.EqualTo(funcD4),
                $"D4 after `d4 + $1.0` must match the functional engine; micro=0x{microD4:X16} func=0x{funcD4:X16}");
            Assert.That(microD4, Is.EqualTo(three), "2.0 + 1.0 = 3.0 in the ND-500 double codec");
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "Z=0 for a non-zero double result");
        }

        /// <summary>
        /// The LOW word of the constant must reach the AAP too - a value whose whole difference from
        /// 2.0 sits below bit 32. 2.0 + tiny, where tiny's bits are only in the low word of the
        /// constant, must not equal 2.0 + 0.
        /// </summary>
        [Test]
        public void DoubleAdd_DoubleConstant_LowWordIsNotDropped()
        {
            byte[] op = { 0x5F, 0xCC, 0x40, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01 };   // d4 + (1.0 + 1 ulp)
            MacroOracleState seed = new MacroOracleState();
            seed.A[3] = 0x00000000;   // D4 = 0.0 (exponent 0)
            seed.E[3] = 0x00000000;
            seed.B = 8192;

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(op, seed, 8192, (MacroInstructionOracle.MemCell[]?)null, null);

            ulong microD4 = ((ulong)r.Micro.A[3] << 32) | r.Micro.E[3];
            ulong funcD4 = ((ulong)r.Functional.A[3] << 32) | r.Functional.E[3];
            Assert.That(microD4, Is.EqualTo(funcD4), $"micro=0x{microD4:X16} func=0x{funcD4:X16}");
            Assert.That(microD4 & 0xFFFFFFFFUL, Is.EqualTo(1UL), "the constant's low word must survive into the result");
        }
    }
}
