//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// SFILL and SFILLN termination rules from ND-05.009.4.
    /// 14.1 ADDRESSING OUTSIDE STRINGS: "If the pointer register points outside the string when
    /// the instruction starts execution, a descriptor range trap condition arises ... Addressing a
    /// string of length zero will always be outside the string." 14.8 / 14.9: outside dest gives
    /// K=1, I2 unmodified, DR trap condition. 14.1: "When more than one termination condition is
    /// reached at the same time, the instruction terminates with the first one mentioned" - for
    /// SFILLN that is "m elements filled" (K=0 Z=1) before "dest full".
    /// DR is ST bit 25; with OTE clear the trap is not taken, so the bit stays set in ST.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_StringFillOutside
    {
        private const uint ZBit = 1u << 5;
        private const uint KBit = 1u << 8;
        private const uint DrBit = 1u << 25;

        // B = 0x2000. Descriptor at B.0 (count, address 0x4000); a word m at B.8.
        private static int[][] Ram(uint count, uint m)
        {
            return new[]
            {
                new[] { 0x2000, (int)(count >> 24) & 0xFF }, new[] { 0x2001, (int)(count >> 16) & 0xFF },
                new[] { 0x2002, (int)(count >> 8) & 0xFF }, new[] { 0x2003, (int)count & 0xFF },
                new[] { 0x2004, 0 }, new[] { 0x2005, 0 }, new[] { 0x2006, 0x40 }, new[] { 0x2007, 0 },
                new[] { 0x2008, (int)(m >> 24) & 0xFF }, new[] { 0x2009, (int)(m >> 16) & 0xFF },
                new[] { 0x200A, (int)(m >> 8) & 0xFF }, new[] { 0x200B, (int)m & 0xFF },
            };
        }

        private static TestResult Run(int[] bytes, uint count, uint m, uint i2, ND500RegisterState final)
        {
            ND500Test test = new ND500Test
            {
                Name = "sfill",
                Bytes = bytes,
                Initial = new ND500State { Regs = new ND500RegisterState { PC = 0x1000, B = 0x2000, I2 = i2 }, Ram = Ram(count, m) },
                Final = new ND500State { Regs = final },
            };
            return ND500OpcodeTester.ExecuteTest(test, 0);
        }

        [Test]
        public void Sfilln_ZeroLengthString_IsOutside_DrK()
        {
            // FD 98 40 42 = BY SFILLN B.0, B.8
            TestResult r = Run(new[] { 0xFD, 0x98, 0x40, 0x42 }, 0, 3, 0,
                new ND500RegisterState { ST = KBit | DrBit, I2 = 0 });
            Assert.That(r.Passed, Is.True, r.ToString());
        }

        [Test]
        public void Sfilln_MFilledAtEndOfString_MFilledWins()
        {
            TestResult r = Run(new[] { 0xFD, 0x98, 0x40, 0x42 }, 4, 4, 0,
                new ND500RegisterState { ST = ZBit, I2 = 4 });
            Assert.That(r.Passed, Is.True, r.ToString());
        }

        [Test]
        public void Sfill_R2IsI2_OutOfRange_DrK_I2Unmodified()
        {
            // FD 81 40 = BY2 SFILL B.0; R2 is I2, so the fill value is also the index
            TestResult r = Run(new[] { 0xFD, 0x81, 0x40 }, 4, 0, 0x55,
                new ND500RegisterState { ST = KBit | DrBit, I2 = 0x55 });
            Assert.That(r.Passed, Is.True, r.ToString());
        }
    }
}
