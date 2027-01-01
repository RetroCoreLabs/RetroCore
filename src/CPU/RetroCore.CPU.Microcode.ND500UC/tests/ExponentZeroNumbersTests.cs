//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// A 64-bit number with exponent 0 and other bits set, here 00000001 00000000 hexadecimal, in add, subtract, compare, test and divide.
    /// </summary>
    /// <remarks>
    /// The reference manual calls every number with exponent 0 zero (ND-05.009.4, 7.2.5). The machine does not:
    ///  - add, subtract, compare and test are one microword each that hands both numbers to the adder (<c>EX,SUM</c> at 000052B and 000037B, <c>EX,DIFF</c> at 000056B).
    ///    The adder only leaves the leading 1 out when the exponent is 0 and takes the other bits as they are (drawing 5008 sheet 1, 8E), so the result is too small
    ///    for the format: underflow, not zero. Norsk Data's test program DESMODUR has this for the ND-500 in D FCONR, which is the adder with 0.0 as the other number
    ///    (002767B); see <see cref="FloatTablesOfTheTestProgramTests"/>.
    ///  - the divide asks the arithmetic unit whether the divisor is zero (<c>COND,MDZ</c>), and then tests the upper word of the dividend with the ALU
    ///    (<c>ALU,ADIR A,AM#20 SET COND,MZRO</c>). Only an upper word of 0 gives the result 0; any other dividend over a divisor of zero gives the largest number.
    /// </remarks>
    [TestFixture]
    public sealed class ExponentZeroNumbersTests
    {
        private const uint Local = 0x2000;
        private const uint Zero = 0x20;
        private const uint Negative = 0x80;
        private const uint DivideByZero = 0x1000;
        private const uint Underflow = 0x2000;

        /// <summary>
        /// D1 + D2 and D1 - D2 with 0 in D2: underflow, and Z stays off.
        /// </summary>
        /// <param name="second">
        /// The second byte of the instruction code: D ADD2 or D SUB2.
        /// </param>
        [TestCase((byte)0x57)]
        [TestCase((byte)0x5C)]
        public void AddAndSubtractGiveUnderflow(byte second)
        {
            OracleState seed = new OracleState();
            seed.A[0] = 1;
            uint s1 = 0;
            OracleRunner.RunMicroOnly([0xFC, second, 0xD0, 0xD1], seed, [], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000);
            Assert.That((s1 & (Zero | Underflow)).ToString("X"), Is.EqualTo(Underflow.ToString("X")));
        }

        /// <summary>
        /// D3 := D1 + number and D3 := D1 - number with 0 in D1 and the number in memory: underflow with Z off, and the subtraction leaves 0 with the sign.
        /// </summary>
        /// <remarks>
        /// The forms with three operands hand both numbers to the adder in one word too: <c>EX,SUM</c> at 001161B and <c>EX,DIFF</c> at 001173B. The result is stored
        /// by 001106B and 001107B. A 0 with the sign is what an underflow leaves (ND-05.009.4, 7.2.5).
        /// </remarks>
        /// <param name="second">
        /// The second byte of the instruction code: D ADD3 or D SUB3.
        /// </param>
        /// <param name="words">
        /// The microwords that are passed, as octal addresses.
        /// </param>
        /// <param name="most">
        /// The upper word of D3 afterwards.
        /// </param>
        /// <param name="status">
        /// Zero, negative and underflow afterwards.
        /// </param>
        [TestCase((byte)0x6B, "111 1157 1160 1161 1106 1107 ", 0x00000000u, Underflow)]
        [TestCase((byte)0x70, "114 1171 1172 1173 1106 1107 ", 0x80000000u, Negative | Underflow)]
        public void ThreeOperandFormsGiveUnderflow(byte second, string words, uint most, uint status)
        {
            OracleState seed = new OracleState();
            seed.B = Local;
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            OracleState after = OracleRunner.RunMicroOnly([0xFC, second, 0xD0, 0xC1, 0x01, 0xD2], seed,
                [new OracleRunner.MemCell(Local + 1, 4, 1), new OracleRunner.MemCell(Local + 5, 4, 0)], [], out _,
                microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000, microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));
            Assert.That(path.ToString(), Is.EqualTo(words));
            Assert.That((after.A[2].ToString("X8"), after.E[2].ToString("X8"), (s1 & (Zero | Negative | Underflow)).ToString("X")),
                Is.EqualTo((most.ToString("X8"), "00000000", status.ToString("X"))));
        }

        /// <summary>
        /// D1 TEST of the number in memory: underflow, and Z stays off.
        /// </summary>
        [Test]
        public void TestGivesUnderflow()
        {
            Assert.That((InMemory(0x46) & (Zero | Negative | Underflow)).ToString("X"), Is.EqualTo(Underflow.ToString("X")));
        }

        /// <summary>
        /// D1 COMP with 0 in D1 and the number in memory: 0 minus the number is negative and too small, so S and underflow.
        /// </summary>
        [Test]
        public void CompareGivesNegativeAndUnderflow()
        {
            Assert.That((InMemory(0x3C) & (Zero | Negative | Underflow)).ToString("X"), Is.EqualTo((Negative | Underflow).ToString("X")));
        }

        /// <summary>
        /// D1 / D2 with 0 in D2 goes through the words for a divisor of zero and a dividend that is not zero: the largest number, and the divide by zero bit.
        /// </summary>
        [Test]
        public void DividedByZeroIsNotZeroOverZero()
        {
            OracleState seed = new OracleState();
            seed.A[0] = 1;
            uint s1 = 0;
            StringBuilder path = new StringBuilder();
            OracleState after = OracleRunner.RunMicroOnly([0xFC, 0x66, 0xD0, 0xD1], seed, [], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000,
                microPerTick: cpu => path.Append(Convert.ToString(cpu.State.Mpc, 8)).Append(' '));

            // 001311B asks for the divisor, 001312B tests the upper word of the dividend and goes to 001320B for a divisor of zero, 001320B and 001321B choose the
            // largest number because that upper word is not 0, 005221B sets the bit.
            Assert.That(path.ToString(), Is.EqualTo("106 1307 1310 1311 1312 1320 1321 5221 266 "));
            Assert.That((after.A[0].ToString("X8"), after.E[0].ToString("X8"), (s1 & (Zero | DivideByZero)).ToString("X")), Is.EqualTo(("7FFFFFFF", "FFFFFFFF", DivideByZero.ToString("X"))));
        }

        private static uint InMemory(byte code)
        {
            OracleState seed = new OracleState { B = Local };
            uint s1 = 0;
            OracleRunner.RunMicroOnly([code, 0x42], seed, [new OracleRunner.MemCell(Local + 8, 4, 1), new OracleRunner.MemCell(Local + 12, 4, 0)], [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000);
            return s1;
        }
    }
}
