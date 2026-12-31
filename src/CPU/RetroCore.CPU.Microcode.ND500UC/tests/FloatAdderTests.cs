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
    /// EX,SUM and EX,DIFF: the numbers follow from the format (ND-05.009.4, 7.2.5) and the rounding rule in 7.2.7, G and (St or L).
    /// </summary>
    [TestFixture]
    [Category("ND500UC")]
    public class FloatAdderTests
    {
        private const uint One = 0x40400000;                // 1.0: exponent 257, mantissa 0.5
        private const uint Largest = 0x7FFFFFFF;

        /// <summary>A sum with 0.0 is the number itself, to the last of the 54 bits. That is how a register pair is moved.</summary>
        /// <param name="least">The least significant half.</param>
        [TestCase(0x0BAD0002u)]
        [TestCase(0x00000001u)]
        [TestCase(0xFFFFFFFFu)]
        public void DoubleSumWithZero_KeepsEveryBit(uint least)
        {
            ExtArith unit = new ExtArith();
            unit.ArithDouble(0, 0, 0, Largest, least);
            Assert.That((unit.Result, unit.ResultLeast, unit.FO), Is.EqualTo((Largest, least, false)));
            unit.ArithDouble(1, 0xC0400000, least, 0, 0);
            Assert.That((unit.Result, unit.ResultLeast, unit.FS), Is.EqualTo((0xC0400000u, least, true)));
        }

        /// <summary>Rounding of a 64-bit sum. The last bit of 1.0 is 2^-54, and the second operand is counted in it.</summary>
        /// <param name="aLeast">The least significant half of the first operand, 1.0 and up.</param>
        /// <param name="b">The second operand, most significant half.</param>
        /// <param name="bLeast">The same, least significant half.</param>
        /// <param name="expected">The least significant half of the sum.</param>
        [TestCase(0u, 0x32C00000u, 0u, 1u, Description = "2^-54: the last bit")]
        [TestCase(0u, 0x32800000u, 0u, 0u, Description = "half of it, L = 0: down")]
        [TestCase(1u, 0x32800000u, 0u, 2u, Description = "half of it, L = 1: up")]
        [TestCase(0u, 0x32800000u, 1u, 1u, Description = "a little more than half: up")]
        [TestCase(1u, 0x327FFFFFu, 0xFFFFFFFFu, 1u, Description = "a little less than half: down")]
        [TestCase(1u, 0x00400000u, 1u, 1u, Description = "far below: down")]
        public void DoubleSum_Rounds(uint aLeast, uint b, uint bLeast, uint expected)
        {
            ExtArith unit = new ExtArith();
            unit.ArithDouble(0, One, aLeast, b, bLeast);
            Assert.That((unit.Result, unit.ResultLeast), Is.EqualTo((One, expected)));
        }

        /// <summary>The same rule for 32 bits, where the last bit of 1.0 is 2^-22.</summary>
        /// <param name="a">The first operand.</param>
        /// <param name="b">The second operand.</param>
        /// <param name="expected">The sum.</param>
        [TestCase(One, 0x3AC00000u, 0x40400001u, Description = "the last bit")]
        [TestCase(One, 0x3A800000u, One, Description = "half of it, L = 0: down")]
        [TestCase(0x40400001u, 0x3A800000u, 0x40400002u, Description = "half of it, L = 1: up")]
        [TestCase(One, 0x3A800001u, 0x40400001u, Description = "a little more than half: up")]
        [TestCase(0x407FFFFFu, 0x3A800000u, 0x40800000u, Description = "the carry goes to the exponent")]
        public void SingleSum_Rounds(uint a, uint b, uint expected)
        {
            ExtArith unit = new ExtArith();
            unit.Sum(a, b);
            Assert.That(unit.Result, Is.EqualTo(expected));
        }

        /// <summary>
        /// 1 - 2^-56 lies half way between 1 - 2^-55, the number below 1, and 1: up to the even one. One bit is lost in front when the
        /// difference is normalised, so the bit after G must have been kept.
        /// </summary>
        [Test]
        public void DoubleDifference_IsNormalisedBeforeItIsRounded()
        {
            ExtArith unit = new ExtArith();
            unit.ArithDouble(1, One, 0, 0x32400000, 0);
            Assert.That((unit.Result, unit.ResultLeast), Is.EqualTo((One, 0u)), "2^-56, half way");
            unit.ArithDouble(1, One, 0, 0x32400000, 1);
            Assert.That((unit.Result, unit.ResultLeast), Is.EqualTo((0x403FFFFFu, 0xFFFFFFFFu)), "a little more than 2^-56");
            unit.ArithDouble(1, One, 1, One, 0);
            Assert.That((unit.Result, unit.ResultLeast), Is.EqualTo((0x32C00000u, 0u)), "only the last bit is left");
        }

        /// <summary>A difference of nothing is +0, an exponent of 0 is exactly 0 whatever the rest says, and only an underflow gives -0.</summary>
        [Test]
        public void Zero()
        {
            ExtArith unit = new ExtArith();
            unit.ArithDouble(1, 0xC0400000, 5, 0xC0400000, 5);
            Assert.That((unit.Result, unit.ResultLeast, unit.FZ, unit.FS), Is.EqualTo((0u, 0u, true, false)));
            unit.ArithDouble(0, 0x803FFFFF, 7, 0x003FFFFF, 7);
            Assert.That((unit.Result, unit.ResultLeast, unit.FZ), Is.EqualTo((0u, 0u, true)));
            unit.ArithDouble(1, 0x00400000, 0, 0x00400000, 1);
            Assert.That((unit.Result, unit.ResultLeast, unit.FZ, unit.FU), Is.EqualTo((0x80000000u, 0u, false, true)), "underflow");
        }

        /// <summary>The largest number is not an overflow, and one bit more is.</summary>
        [Test]
        public void Overflow()
        {
            ExtArith unit = new ExtArith();
            unit.ArithDouble(0, 0x7FC00000, 0, 0x7FC00000, 0);
            Assert.That((unit.Result, unit.ResultLeast, unit.FO), Is.EqualTo((Largest, 0xFFFFFFFFu, true)), "2^254 + 2^254");
            unit.Sum(0x7FC00000, 0x7FC00000);
            Assert.That((unit.Result, unit.FO), Is.EqualTo((Largest, true)));
            unit.Sum(Largest, 0);
            Assert.That((unit.Result, unit.FO), Is.EqualTo((Largest, false)));
        }
    }
}
