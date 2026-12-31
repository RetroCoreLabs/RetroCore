//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The divide steps, against what the boards and the course NEC-01 say about them.
    /// </summary>
    [TestFixture]
    public class FloatDividerTests
    {
        private const int Rounds = 100_000;
        private const uint One = 0x40400000;

        private static readonly BigInteger s_one = BigInteger.One << 54;

        private static BigInteger Mantissa(uint most, uint least)
        {
            return s_one | ((BigInteger)(most & Float500.Mant) << 32) | least;
        }

        // The result less the true quotient, in units of the last of the 54 bits.
        private static double Error(ExtArith unit, BigInteger a, BigInteger b)
        {
            int exponent = (int)((unit.Result & Float500.Exp) >> 22) - 257;                 // 0 or -1
            BigInteger result = Mantissa(unit.Result, unit.ResultLeast) * b;
            BigInteger exact = (a << 54) << -exponent;
            return (double)((result - exact) * 1024 / b) / 1024;
        }

        private static ExtArith Divide(uint aMost, uint aLeast, uint bMost, uint bLeast)
        {
            ExtArith unit = new ExtArith();
            unit.ArMulA(aMost, aLeast, bMost, bLeast);
            unit.BrMulP();
            unit.ApiMulA();
            unit.PpiMulP();
            unit.ApiMul(false);
            return unit;
        }

        /// <summary>
        /// EX,TORMULA with 1.0 as A shows the table. An entry has 16 bits and is made for the middle of its 512 numbers B, so 1/1.0 is not 1.0.
        /// </summary>
        /// <param name="b">
        /// B, most significant half.
        /// </param>
        /// <param name="result">
        /// 1/B from the table.
        /// </param>
        [TestCase(0x40400000u, 0x403FFE00u)]        // 65532 of 65536
        [TestCase(0x404001FFu, 0x403FFE00u)]        // the same entry
        [TestCase(0x40400200u, 0x403FFA00u)]        // the next: 65524
        [TestCase(0x407FFFFFu, 0x40000080u)]        // 32769, the smallest
        [TestCase(0xC0400000u, 0xC03FFE00u)]
        public void Table(uint b, uint result)
        {
            ExtArith unit = new ExtArith();
            unit.TorMulADouble(One, 0, b);
            Assert.That((unit.Result, unit.ResultLeast), Is.EqualTo((result, 0u)), $"0x{unit.Result:X8}");
        }

        /// <summary>
        /// NEC-01: "The rounding error in double precision may be 2 times the value of the least significant bit in the final result."
        /// </summary>
        [Test]
        public void Double_IsWithinTwoUnitsOfTheLastBit()
        {
            Random random = new Random(1);
            double largest = 0;
            for (int i = 0; i < Rounds; i++)
            {
                uint aMost = One | (uint)random.Next(1 << 22);
                uint bMost = One | (uint)random.Next(1 << 22);
                uint aLeast = (uint)random.NextInt64(1L << 32);
                uint bLeast = (uint)random.NextInt64(1L << 32);
                ExtArith unit = Divide(aMost, aLeast, bMost, bLeast);
                largest = Math.Max(largest, Math.Abs(Error(unit, Mantissa(aMost, aLeast), Mantissa(bMost, bLeast))));
            }

            Assert.That(largest, Is.InRange(1.5, 2.5), "half a unit comes from rounding the quotient itself");
        }

        /// <summary>
        /// NEC-01 says that an integer divide has no rounding in the first two steps, so the rounding is at most one unit wrong. To that comes the error of the
        /// method, up to half a unit. The microprogram adds 3 units (001422B) before it cuts the fraction off, so no whole quotient comes out one too small.
        /// </summary>
        [Test]
        public void Integers_AreFarLessThanThreeUnitsWrong()
        {
            Random random = new Random(2);
            double largest = 0;
            for (int i = 0; i < Rounds; i++)
            {
                uint a = (uint)random.NextInt64(1, 1L << (1 + random.Next(32)));
                uint b = (uint)random.NextInt64(1, 1L << (1 + random.Next(32)));
                Float500.PairFromUInt32(a, out uint aMost, out uint aLeast);
                Float500.PairFromUInt32(b, out uint bMost, out uint bLeast);

                // The same fractions with the exponent of 1.0, so that the quotient is from 0.5 to 2.
                aMost = One | (aMost & Float500.Mant);
                bMost = One | (bMost & Float500.Mant);
                ExtArith unit = Divide(aMost, aLeast, bMost, bLeast);
                largest = Math.Max(largest, Math.Abs(Error(unit, Mantissa(aMost, aLeast), Mantissa(bMost, bLeast))));
            }

            Assert.That(largest, Is.InRange(0.5, 2.0));
        }

        /// <summary>
        /// A 32-bit divide has steps 1, 2 and the last. A quotient that fits in the 23 bits comes out exactly.
        /// </summary>
        [Test]
        public void Single_WholeQuotientsAreExact()
        {
            ExtArith unit = new ExtArith();
            for (int b = 1; b < 600; b++)
            {
                for (int quotient = 1; quotient < 100; quotient++)
                {
                    unit.ArMulA(Float500.FromInt32(b * quotient), 0, Float500.FromInt32(-b), 0);
                    unit.BrMulP();
                    unit.ApiMul(true);
                    if (unit.Result != Float500.FromInt32(-quotient))
                    {
                        Assert.Fail($"{b * quotient} / -{b} gives 0x{unit.Result:X8}");
                    }
                }
            }
        }
    }
}
