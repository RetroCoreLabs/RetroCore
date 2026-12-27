//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Numerics;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// F divide (DIV_32, DIVFI_00 @024175) must be the exactly rounded quotient in all 23 mantissa bits.
    /// </summary>
    /// <remarks>
    /// DIV_32 estimates the quotient with a table reciprocal, forms the true remainder from two low
    /// 32 bit products (@024241-@024244), steps the quotient until the remainder is in range (QUOT_UP
    /// @024250, QUOT_DOWN @024246) and rounds on the dropped quotient bit and that remainder (QUOT_RND
    /// @024254) - manual 7.2.7. With the two products taken shifted right by 19 the engine lost the
    /// remainder's low bits and about 1 in 100 quotients came out one unit low. The expected value
    /// here is computed with integer arithmetic, not with the engine or the AAP model.
    /// </remarks>
    [TestFixture]
    public class DivideF32ExactTests
    {
        private const int NoopEntry = 130;   // octal 000202 - a lone G,OOPS word
        private const uint Program = 0x5000;

        /// <summary>The exactly rounded quotient of two ND-500 singles with exponents that cannot overflow.</summary>
        private static uint ExactQuotient(uint a, uint b)
        {
            BigInteger ma = (1u << 22) | (a & 0x3FFFFFu), mb = (1u << 22) | (b & 0x3FFFFFu);
            int e = (int)((a >> 22) & 0x1FF) - (int)((b >> 22) & 0x1FF);      // value = (ma / mb) * 2^e
            BigInteger n = ma << 24;
            BigInteger q = BigInteger.DivRem(n, mb, out BigInteger rem);         // (ma / mb) * 2^24, 24 or 25 bits
            int shift = q.GetBitLength() > 24 ? 2 : 1;                           // bits to drop to keep 23
            BigInteger dropped = q & ((BigInteger.One << shift) - 1);
            BigInteger half = BigInteger.One << (shift - 1);
            q >>= shift;
            bool sticky = !rem.IsZero || (dropped & (half - 1)) != 0;
            if ((dropped & half) != 0 && (sticky || !q.IsEven)) q += 1;
            // q is the 23 bit mantissa (top bit implied); a quotient mantissa never rounds up to 2^23
            // here because ma / mb < 2 exactly bounded - guard anyway.
            int exponent = e + 256 + (shift == 2 ? 1 : 0);
            if (q.GetBitLength() > 23) { q >>= 1; exponent++; }
            uint sign = (a ^ b) & 0x80000000u;
            return sign | ((uint)exponent << 22) | ((uint)q & 0x3FFFFFu);
        }

        [Test]
        public void SingleDivide_IsTheExactlyRoundedQuotient()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;

            // 7C D1 = F1 / A2 (register operand F2), then NOOP (0x03).
            byte[] code = { 0x7C, 0xD1, 0x03 };
            for (uint i = 0; i < code.Length; i++) cpu.Memory.Write(Program + i, 1, code[i]);

            Random rng = new Random(20260919);
            int wrong = 0;
            string first = "";
            for (int k = 0; k < 2000; k++)
            {
                // Exponents 240..271 keep every quotient far from overflow and underflow.
                uint a = ((uint)rng.Next(2) << 31) | ((uint)rng.Next(240, 272) << 22) | (uint)rng.Next(1 << 22);
                uint b = ((uint)rng.Next(2) << 31) | ((uint)rng.Next(240, 272) << 22) | (uint)rng.Next(1 << 22);
                // The traced case that came out one unit low.
                if (k == 0) { a = 0x41CFEFD6u; b = 0x3F52CE8Du; }

                cpu.Regs.P = Program;
                cpu.State.Mpc = NoopEntry;
                cpu.StepOneMacroInstruction(); // prime the NoopEntry prologue
                cpu.Regs.Wrf[4] = a;           // A1 = F1
                cpu.Regs.Wrf[5] = b;           // A2 = F2
                cpu.StepOneMacroInstruction(); // execute F1 / A2

                uint got = cpu.Regs.Wrf[4], want = ExactQuotient(a, b);
                if (got != want)
                {
                    wrong++;
                    if (first.Length == 0) first = $"0x{a:X8} / 0x{b:X8}: got 0x{got:X8}, exact 0x{want:X8}";
                }
            }
            Assert.That(wrong, Is.EqualTo(0), $"{wrong} of 2000 F divides are not the exactly rounded quotient; first: {first}");
        }
    }
}
