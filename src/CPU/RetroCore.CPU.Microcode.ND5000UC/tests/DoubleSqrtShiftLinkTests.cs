//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Numerics;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// D SQRT must be the correctly rounded root in all 55 mantissa bits.
    /// </summary>
    /// <remarks>
    /// SQRTD @020430 is a bit by bit square root that keeps its remainder in SC2:Q and its root in
    /// SC5:SC6. It shifts the remainder with "ALU,A-B,*2 ... Q,Q*LOG" (@020446, @020472, ...) and
    /// assembles the root with "ALU,A+B,/2 Q,Q/LOG" (@020442). ND-05.022.1 6.1: "When both the
    /// Q-register and the F-BUS are shifted in the same direction, they are controlled so that a
    /// 64-bit shift is performed." Without that link the operand's low word never reaches the
    /// remainder and the result is wrong from bit 24 down (relative error about 1e-7) on every
    /// operand. The expected value here is computed with integer arithmetic, not with the engine.
    /// </remarks>
    [TestFixture]
    public class DoubleSqrtShiftLinkTests
    {
        private const int NoopEntry = 130;   // octal 000202 - a lone G,OOPS word
        private const uint Program = 0x5000;

        // Operands with a nonzero low word, an even and an odd exponent, and a small and a large value.
        private static readonly ulong[] Operands =
        {
            0x4217615A06FDC007ul,   // 187.04...  (the traced case: root low word E4FCA409)
            0x3A81DC83310F0619ul,
            0x4040000000000001ul,   // just above 1.0
            0x40800000FFFFFFFFul,   // just above 2.0, odd exponent
            0x45C12345789ABCDEul,
            0x3F0FEDCBA9876543ul,
        };

        /// <summary>The correctly rounded square root of a positive ND-500 double (9 bit exponent, bias 256, 55 bit mantissa with the top bit implied).</summary>
        private static ulong ExactRoot(ulong x)
        {
            int e = (int)((x >> 54) & 0x1FF) - 256;
            BigInteger m = (BigInteger.One << 54) | (x & ((1ul << 54) - 1));    // value = m / 2^55 * 2^e
            BigInteger n = (e & 1) == 0 ? m << 55 : m << 54;                    // root * 2^55, squared
            int rootExponent = (e & 1) == 0 ? e / 2 : (e + 1) / 2;
            BigInteger r = ISqrt(n);
            if (n - r * r > r) r += 1;                                           // round to nearest; a tie cannot occur
            return ((ulong)(rootExponent + 256) << 54) | ((ulong)r & ((1ul << 54) - 1));
        }

        private static BigInteger ISqrt(BigInteger n)
        {
            BigInteger x = BigInteger.One << (int)((n.GetBitLength() + 1) / 2);
            while (true)
            {
                BigInteger y = (x + n / x) >> 1;
                if (y >= x) return x;
                x = y;
            }
        }

        [Test]
        [TestCaseSource(nameof(Operands))]
        public void DoubleSqrt_IsTheCorrectlyRoundedRoot(ulong operand)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.Regs.P = Program;
            cpu.State.Mpc = NoopEntry;

            // FC D8 D0 = D1 SQRT A1 (register operand D1), then NOOP (0x03).
            byte[] code = { 0xFC, 0xD8, 0xD0, 0x03 };
            for (uint i = 0; i < code.Length; i++) cpu.Memory.Write(Program + i, 1, code[i]);

            cpu.StepOneMacroInstruction(); // prime the NoopEntry prologue
            cpu.Regs.Wrf[4] = (uint)(operand >> 32);    // A1 = most significant half
            cpu.Regs.Wrf[12] = (uint)operand;           // E1 = least significant half
            cpu.StepOneMacroInstruction(); // execute D1 SQRT A1

            ulong got = ((ulong)cpu.Regs.Wrf[4] << 32) | cpu.Regs.Wrf[12];
            Assert.That(got, Is.EqualTo(ExactRoot(operand)),
                $"D SQRT of 0x{operand:X16}: got 0x{got:X16}, the correctly rounded root is 0x{ExactRoot(operand):X16}");
        }
    }
}
