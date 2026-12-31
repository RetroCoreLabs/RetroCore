//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// POLY with steps that are too small or too large for the format (ND-05.009.4, 12.3): the instruction goes on to its end, a step that is too small counts as 0 and one that is too large as the
    /// largest number, and the status has the bits of all the steps.
    /// </summary>
    /// <remarks>
    /// 002045B to 002047B collect floating underflow (13) and floating overflow (14) of each step in a register, and 002043B puts them in the status after the last one. Zero and sign come from the last
    /// sum (002041B). When that sum is itself too small the result is 0 but the zero status is off: its gate looks at the sum before the shift (5014 sheet 2, 29G and 9B). The manual has the rule for
    /// this in 6.5.1, but the verb of the sentence is missing in print, in the third edition and in the fourth.
    /// </remarks>
    [TestFixture]
    public sealed class PolynomialRangeTests
    {
        private const uint Local = 0x2000;
        private const uint Underflow = 1u << 13;
        private const uint Overflow = 1u << 14;

        private const uint Zero = 0;
        private const uint One = 0x40400000;
        private const uint MinusOne = 0xC0400000;
        private const uint Smallest = 0x00400000;           // 2 to the -256th
        private const uint Largest = 0x7FFFFFFF;            // upper half; the lower half is all ones in 64 bits
        private const uint Up200 = 0x72400000;              // 2 to the 200th
        private const uint Down200 = 0x0E400000;            // 2 to the -200th

        private static IEnumerable<TestCaseData> Polynomials()
        {
            // The argument, the coefficients from the highest power down, the result, the trap conditions and the zero status.
            yield return new TestCaseData(Down200, new uint[] { Down200, Zero, One }, One, Underflow, 0).SetArgDisplayNames("product too small in the first step");
            yield return new TestCaseData(Down200, new uint[] { Down200, One, Zero }, Down200, Underflow, 0).SetArgDisplayNames("product too small, the rest goes on with 0");
            yield return new TestCaseData(Down200, new uint[] { Down200, Zero }, Zero, Underflow, 1).SetArgDisplayNames("last product too small");
            yield return new TestCaseData(One, new uint[] { Smallest | 0x00200000, Smallest | 0x80000000, One }, One, Underflow, 0).SetArgDisplayNames("sum too small in the first step");
            yield return new TestCaseData(One, new uint[] { Smallest | 0x00200000, Smallest | 0x80000000 }, Zero, Underflow, 0).SetArgDisplayNames("last sum too small");
            yield return new TestCaseData(Up200, new uint[] { Up200, Zero, One }, Largest, Overflow, 0).SetArgDisplayNames("product too large in every step");
            yield return new TestCaseData(Up200, new uint[] { Up200 | 0x80000000, One }, Largest | 0x80000000, Overflow, 0).SetArgDisplayNames("product too large and negative");
            yield return new TestCaseData(One, new uint[] { Largest, Largest }, Largest, Overflow, 0).SetArgDisplayNames("last sum too large");
            yield return new TestCaseData(One, new uint[] { Smallest | 0x00200000, Smallest | 0x80000000, Largest, Largest }, Largest, Underflow | Overflow, 0).SetArgDisplayNames("first too small, then too large");
            yield return new TestCaseData(One, new uint[] { One, MinusOne }, Zero, 0u, 1).SetArgDisplayNames("zero without a trap condition");
        }

        /// <summary>
        /// One polynomial, in 32 and 64 bits.
        /// </summary>
        /// <param name="argument">
        /// The upper half of the argument.
        /// </param>
        /// <param name="coefficients">
        /// The upper halves of the coefficients, highest power first.
        /// </param>
        /// <param name="result">
        /// The upper half of the result.
        /// </param>
        /// <param name="conditions">
        /// The status bits for underflow and overflow.
        /// </param>
        /// <param name="zero">
        /// The zero status.
        /// </param>
        [TestCaseSource(nameof(Polynomials))]
        public void Steps(uint argument, uint[] coefficients, uint result, uint conditions, int zero)
        {
            for (int form = 0; form < 2; form++)
            {
                bool wide = form == 1;
                List<byte> code = [0xFC, (byte)(wide ? 0xE4 : 0xE0), 0xC1, 0x10, (byte)(coefficients.Length - 1)];
                List<OracleRunner.MemCell> memory = [];
                Put(memory, Local + 0x10, argument);
                for (int i = 0; i < coefficients.Length; i++)
                {
                    code.Add(0xC1);
                    code.Add((byte)(0x18 + 8 * i));
                    Put(memory, Local + 0x18 + 8 * (uint)i, coefficients[i]);
                }

                uint status = 0;
                OracleState after = OracleRunner.RunMicroOnly(code.ToArray(), new OracleState { B = Local }, memory.ToArray(), null, out _, budgetOverride: 5000, microInspect: cpu => status = cpu.Regs.S1);
                uint lower = wide ? Lower(result) : after.E[0];
                Assert.That((after.A[0], after.E[0], after.Zro, after.Sgn, status & (Underflow | Overflow)),
                    Is.EqualTo((result, lower, zero, (int)(result >> 31), conditions)), wide ? "64 bits" : "32 bits");
            }
        }

        // The largest number has ones in the lower half too
        private static uint Lower(uint upper)
        {
            return (upper & Largest) == Largest ? uint.MaxValue : 0;
        }

        private static void Put(List<OracleRunner.MemCell> memory, uint address, uint upper)
        {
            memory.Add(new OracleRunner.MemCell(address, 4, upper));
            memory.Add(new OracleRunner.MemCell(address + 4, 4, Lower(upper)));
        }
    }
}
