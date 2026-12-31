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
    /// The floating multiply against the parts of the multiplier board, 5011 (drawing 322511): sheet 1 and 3 have 34 multipliers of 8 by 8 bits,
    /// sheet 5 has the gates that collect what is lost below the result.
    /// </summary>
    [TestFixture]
    [Category("ND500UC")]
    public class FloatMultiplierTests
    {
        private const uint One = 0x40400000;                // 1.0: exponent 257, mantissa 0.5
        private const uint Largest = 0x7FFFFFFF;

        // The multipliers as drawn: the lowest bit of SA and of SB that each one takes.
        private static readonly int[] PartsSa =
        {
            48, 40, 32, 24, 16, 8,
            56, 48, 40, 32, 24, 16, 8,
            56, 48, 40, 32, 24, 16,
            56, 48, 40, 32, 24,
            56, 48, 40, 32,
            56, 48, 40,
            56, 48,
            56,
        };

        private static readonly int[] PartsSb =
        {
            8, 16, 24, 32, 40, 48,
            8, 16, 24, 32, 40, 48, 56,
            16, 24, 32, 40, 48, 56,
            24, 32, 40, 48, 56,
            32, 40, 48, 56,
            40, 48, 56,
            48, 56,
            56,
        };

        /// <summary>A number times 1.0 is the number, to the last of the 54 bits.</summary>
        /// <param name="most">The most significant half.</param>
        /// <param name="least">The least significant half.</param>
        [TestCase(One, 1u)]
        [TestCase(0xC0555555u, 0x55555555u)]
        [TestCase(Largest, 0xFFFFFFFFu)]
        [TestCase(0x00400000u, 0x80000001u)]
        public void DoubleTimesOne_KeepsEveryBit(uint most, uint least)
        {
            ExtArith unit = new ExtArith();
            unit.ArithDouble(2, most, least, One, 0);
            Assert.That((unit.Result, unit.ResultLeast, unit.FO, unit.FU), Is.EqualTo((most, least, false, false)));
            unit.ArithDouble(2, One, 0, most, least);
            Assert.That((unit.Result, unit.ResultLeast, unit.FO, unit.FU), Is.EqualTo((most, least, false, false)));
        }

        /// <summary>A 64-bit product is the sum of the 34 partial products, and the other 15 are not there.</summary>
        [Test]
        public void DoubleProduct_IsWhatThePartsGive()
        {
            Assert.That((PartsSa.Length, PartsSb.Length), Is.EqualTo((34, 34)));
            ExtArith unit = new ExtArith();
            Random random = new Random(5011);
            int notTheExactProduct = 0;
            for (int i = 0; i < 20000; i++)
            {
                ulong a = NextFraction(random, i);
                ulong b = NextFraction(random, i >> 1);
                UInt128 sum = 0;
                bool sticky = false;
                for (int part = 0; part < PartsSa.Length; part++)
                {
                    ulong product = (((1UL << 62) | (a << 8)) >> PartsSa[part] & 0xFF) * (((1UL << 62) | (b << 8)) >> PartsSb[part] & 0xFF);
                    int weight = PartsSa[part] + PartsSb[part] - 64;
                    if (weight < 0)
                    {
                        sticky |= (product & 0xFF) != 0;
                        product >>= 8;
                        weight = 0;
                    }

                    sum += (UInt128)product << weight;
                }

                (uint most, uint least) = RoundToEven(sum, sticky, 54);
                unit.ArithDouble(2, One | (uint)(a >> 32), (uint)a, One | (uint)(b >> 32), (uint)b);
                Assert.That((unit.Result, unit.ResultLeast), Is.EqualTo((most, least)), $"{a:X14} * {b:X14}");
                UInt128 exact = (UInt128)((1UL << 54) | a) * ((1UL << 54) | b);
                if (RoundToEven(exact, false, 54) != (most, least))
                {
                    notTheExactProduct++;
                }
            }

            Assert.That(notTheExactProduct, Is.GreaterThan(0), "the missing part must be seen now and then");
        }

        /// <summary>Two 32-bit numbers use only multipliers that are there, so their product is exact before it is rounded.</summary>
        [Test]
        public void SingleProduct_IsExactAndRoundedToEven()
        {
            ExtArith unit = new ExtArith();
            Random random = new Random(5014);
            for (int i = 0; i < 20000; i++)
            {
                uint a = (uint)random.Next(1 << 22);
                uint b = (uint)random.Next(1 << 22);
                (uint most, _) = RoundToEven((UInt128)((1UL << 22) | a) * ((1UL << 22) | b), false, 22);
                unit.MulFloat(One | a, One | b);
                Assert.That(unit.Result, Is.EqualTo(most), $"{a:X6} * {b:X6}");
            }
        }

        /// <summary>Half of the last bit goes to the even number, 7.2.7 in ND-05.009.4.</summary>
        /// <param name="a">The first operand.</param>
        /// <param name="b">The second operand.</param>
        /// <param name="expected">The product.</param>
        [TestCase(0x40400001u, 0x40600000u, 0x40600002u, Description = "(1 + 2^-22) * 1.5, L = 1: up")]
        [TestCase(0x40400003u, 0x40600000u, 0x40600004u, Description = "(1 + 3 * 2^-22) * 1.5, L = 0: down")]
        public void SingleProduct_HalfWay(uint a, uint b, uint expected)
        {
            ExtArith unit = new ExtArith();
            unit.MulFloat(a, b);
            Assert.That(unit.Result, Is.EqualTo(expected));
        }

        /// <summary>Above the largest number, below the smallest, and with 0.</summary>
        [Test]
        public void Limits()
        {
            ExtArith unit = new ExtArith();
            unit.ArithDouble(2, 0x7FC00000, 0, 0x40800000, 0);
            Assert.That((unit.Result, unit.ResultLeast, unit.FO, unit.FU), Is.EqualTo((Largest, 0xFFFFFFFFu, true, false)), "2^254 * 2");
            unit.MulFloat(0xFFC00000, 0x40800000);
            Assert.That((unit.Result, unit.FO, unit.FS), Is.EqualTo((0xFFFFFFFFu, true, true)), "-2^254 * 2");
            unit.MulFloat(0x80400000, 0x40000000);
            Assert.That((unit.Result, unit.FU, unit.FZ), Is.EqualTo((0x80000000u, true, false)), "-2^-256 * 0.5");
            unit.MulFloat(0x003FFFFF, 0xC0400000);
            Assert.That((unit.Result, unit.FU, unit.FZ, unit.FS), Is.EqualTo((0u, false, true, false)), "exponent 0 is 0");
        }

        /// <summary>SA is filled from the floating bus, behind the round adder (5008 sheet 1, 5014 sheet 5): it holds a rounded number of 64 bits.</summary>
        [Test]
        public void SavedProduct_IsRoundedBeforeTheSum()
        {
            ExtArith unit = new ExtArith();
            unit.MulADouble(One, 1, One, 1);                                // 1 + 2^-53 + 2^-108
            Assert.That((unit.FZ, unit.FS, unit.FO, unit.FU), Is.EqualTo((false, false, false, false)));
            unit.ASumDouble(0xC0400000, 2);                                 // - (1 + 2^-53)
            Assert.That((unit.Result, unit.ResultLeast, unit.FZ), Is.EqualTo((0u, 0u, true)));

            unit.MulAFloat(0x40400001, 0x40400001);                         // 1 + 2^-21 + 2^-44
            unit.ASum(0xC0400002);
            Assert.That((unit.Result, unit.FZ), Is.EqualTo((0u, true)));
        }

        /// <summary>
        /// The least significant half of the bus has what the round adder of a SINGLE function left: the bits below the 32-bit number, and first the
        /// one that RSF is added to (5014 sheet 3 and 4). It is added also when the number does not go up.
        /// </summary>
        [Test]
        public void SingleResult_LeavesTheBitsBelowTheRounding()
        {
            ExtArith unit = new ExtArith();
            unit.MulFloat(0x40400001, 0x40400001);                          // 1 + 2^-21 + 2^-44
            Assert.That((unit.Result, unit.ResultLeast), Is.EqualTo((0x40400002u, 0x80000400u)));
            unit.MulFloat(0x40400001, 0x40600000);                          // 1.5 + 1.5 * 2^-22, up
            Assert.That((unit.Result, unit.ResultLeast), Is.EqualTo((0x40600002u, 0u)));
            unit.Sum(One, 0x3A400000);                                      // 1 + 2^-24, down
            Assert.That((unit.Result, unit.ResultLeast), Is.EqualTo((One, 0xC0000000u)));
        }

        private static ulong NextFraction(Random random, int kind)
        {
            ulong value = (ulong)random.NextInt64(1L << 54);
            return (kind & 7) switch
            {
                0 => value & 0x3F_FFFF_0000_0000,
                1 => value & 0x0000_0000_00FF_FFFF,
                _ => value,
            };
        }

        private static (uint Most, uint Least) RoundToEven(UInt128 product, bool sticky, int fractionBits)
        {
            int leading = 127 - (int)UInt128.LeadingZeroCount(product);
            int below = leading - fractionBits;
            // The product of two numbers in [1, 2) as the drawing has it: bit 60 is 1.0. The exact one has 1.0 at twice the fraction.
            int one = leading >= 100 ? 108 : leading >= 60 ? 60 : 44;
            UInt128 last = (UInt128)1 << below;
            UInt128 rest = product & (last - 1);
            UInt128 kept = product >> below;
            UInt128 half = last >> 1;
            if (rest > half || (rest == half && (sticky || !UInt128.IsEvenInteger(kept))))
            {
                kept++;
            }

            uint exponent = (uint)(257 + leading - one);
            if (kept >> (fractionBits + 1) != 0)
            {
                kept >>= 1;
                exponent++;
            }

            ulong fraction = (ulong)kept & ((1UL << fractionBits) - 1);
            return fractionBits == 22
                ? ((exponent << 22) | (uint)fraction, 0u)
                : ((exponent << 22) | (uint)(fraction >> 32), (uint)fraction);
        }
    }
}
