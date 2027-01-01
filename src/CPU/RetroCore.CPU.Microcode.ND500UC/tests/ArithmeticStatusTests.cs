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
    /// The data status that ST,SAVF saves (trap board 5109 sheet 3). With a floating data type FO and FU come from the arithmetic unit and O is cleared.
    /// With a whole number O comes from the unit, zero and sign come from the ALU, and FO and FU are cleared.
    /// </summary>
    [TestFixture]
    public class ArithmeticStatusTests
    {
        private const uint Zero = 1u << 5;
        private const uint Carry = 1u << 6;
        private const uint Sign = 1u << 7;
        private const uint Overflow = 1u << 9;
        private const uint FloatingUnderflow = 1u << 13;
        private const uint FloatingOverflow = 1u << 14;
        private const uint All = Zero | Carry | Sign | Overflow | 0xF800;

        /// <summary>
        /// A whole number that is too large is an overflow and not a floating overflow. Zero and sign are those of the 32 bits that are stored.
        /// </summary>
        /// <param name="a">
        /// The first factor.
        /// </param>
        /// <param name="b">
        /// The second factor.
        /// </param>
        /// <param name="status">
        /// The data status bits after the instruction.
        /// </param>
        [TestCase(0x40000000u, 4u, Overflow | Zero)]
        [TestCase(0x40000000u, 2u, Overflow | Sign)]
        [TestCase(0xFFFFFFFFu, 5u, Sign)]
        [TestCase(0u, 5u, Zero)]
        public void WholeNumber(uint a, uint b, uint status)
        {
            OracleState seed = new OracleState();
            seed.X[1] = a;
            seed.X[2] = b;
            Assert.That(Status([0xFC, 0x28, 0xD1, 0xD2, 0xD3], seed), Is.EqualTo(status));
        }

        /// <summary>
        /// Bit 10 (INR, "not used" in the manuals) is in one register with the other data status bits (26D, 5019 sheet 3). Only a floating result can
        /// set it, so ST,SAVA, ST,SAVAC and ST,SAVF for a whole number take it away.
        /// </summary>
        /// <param name="code">
        /// The instruction.
        /// </param>
        [TestCase(new byte[] { 0x54, 0x01 })]                           // W1 + 1
        [TestCase(new byte[] { 0x2E, 0xD0, 0xD1 })]                     // W COMP2 W1, W2
        [TestCase(new byte[] { 0xFC, 0x28, 0xD1, 0xD2, 0xD3 })]         // W MUL3
        public void Bit10_IsClearedByAWholeNumber(byte[] code)
        {
            OracleState seed = new OracleState { B = 0x2000 };
            seed.X[1] = 3;
            seed.X[2] = 5;
            uint status = uint.MaxValue;
            OracleRunner.RunMicroOnly(code, seed, null, null, out _, microCompletions: 1,
                microSetup: cpu => cpu.Regs.S1 |= 1u << 10, microInspect: cpu => status = cpu.Regs.S1);
            Assert.That(status & (1u << 10), Is.Zero);
        }

        /// <summary>
        /// A floating number that is too large is a floating overflow and not an overflow. One that is too small is a floating underflow. It is stored as 0,
        /// but the zero gate looks at the sum before the shift, and the underflow gate needs that sum to be more than 0 (5014 sheet 2, 29G and 9B).
        /// </summary>
        /// <param name="a">
        /// The first factor.
        /// </param>
        /// <param name="b">
        /// The second factor.
        /// </param>
        /// <param name="status">
        /// The data status bits after the instruction.
        /// </param>
        [TestCase(0x7FC00000u, 0x40800000u, FloatingOverflow)]
        [TestCase(0xFFC00000u, 0x40800000u, FloatingOverflow | Sign)]
        [TestCase(0x00400000u, 0x40000000u, FloatingUnderflow)]
        [TestCase(0u, 0x40400000u, Zero)]
        public void FloatingNumber(uint a, uint b, uint status)
        {
            OracleState seed = new OracleState();
            seed.A[0] = a;
            seed.A[1] = b;
            Assert.That(Status([0x70, 0xD1], seed), Is.EqualTo(status));
        }

        /// <summary>
        /// A byte or halfword divided by 0 gives the largest or the lowest number. The microprogram makes a 64-bit floating number of the dividend first,
        /// and then tests its sign at the width of the byte or halfword (001214B, 001233B): bit 7 or 15 of the upper half of the floating number.
        /// So the sign of the result is not always that of the dividend, which the manual asks for (ND-05.009.4, 6.5.1).
        /// </summary>
        /// <param name="operation">
        /// The second byte of the operation code of DIV3.
        /// </param>
        /// <param name="dividend">
        /// The dividend.
        /// </param>
        /// <param name="quotient">
        /// The quotient.
        /// </param>
        [TestCase(0x76, 0x64u, 0x7Fu)]          // 100
        [TestCase(0x76, 0x80u, 0x7Fu)]          // -128
        [TestCase(0x77, 0x8000u, 0x7FFFu)]      // -32768
        [TestCase(0x77, 0x7FFFu, 0x8000u)]      // 32767: bit 15 is a one in its fraction
        public void DivideByZero_TakesTheSignFromTheFloatingNumber(int operation, uint dividend, uint quotient)
        {
            OracleState seed = new OracleState();
            seed.X[0] = dividend;
            OracleState end = OracleRunner.RunMicroOnly([0xFC, (byte)operation, 0xD0, 0xD1, 0xD2], seed, null, null, out _);
            Assert.That(end.X[2], Is.EqualTo(quotient));
        }

        /// <summary>
        /// IXI gives the largest number after an overflow, the lowest when the number is negative and the power odd (000230B, 000232B, 000234B and 001703B to 001706B), and not the lowest bits of the result as in the manual.
        /// </summary>
        /// <param name="operation">
        /// The second byte of the operation code.
        /// </param>
        /// <param name="number">
        /// The number.
        /// </param>
        /// <param name="power">
        /// The power.
        /// </param>
        /// <param name="result">
        /// The result.
        /// </param>
        [TestCase(0xC8, 10u, 127u, 0x7Fu)]
        [TestCase(0xD0, 100000u, 0x7FFFFFFFu, 0x7FFFFFFFu)]
        [TestCase(0xC8, 0xFFFFFFF6u, 4u, 0x7Fu)]                // -10 to the 4th
        [TestCase(0xC8, 0xFFFFFFF6u, 5u, 0x80u)]                // and to the 5th: the lowest number
        [TestCase(0xCC, 0xFFFFFC18u, 2u, 0x7FFFu)]              // -1000
        [TestCase(0xCC, 0xFFFFFC18u, 3u, 0x8000u)]
        [TestCase(0xD0, 0xFFFF0000u, 2u, 0x7FFFFFFFu)]          // -65536
        [TestCase(0xD0, 0xFFFF0000u, 3u, 0x80000000u)]
        public void PowerWithOverflow_GivesTheLargestNumber(int operation, uint number, uint power, uint result)
        {
            OracleState seed = new OracleState();
            seed.X[0] = number;
            seed.X[1] = power;
            OracleState end = OracleRunner.RunMicroOnly([0xFC, (byte)operation, 0xD0, 0xD1], seed, null, null, out _);
            Assert.That((end.X[0], end.Ovfl), Is.EqualTo((result, 1)));
        }

        /// <summary>
        /// The negation of a floating 0 sets carry as that of a whole 0 does (001144B).
        /// </summary>
        [Test]
        public void NegateFloatingZero_SetsCarry()
        {
            Assert.That(Status([0x94], new OracleState()), Is.EqualTo(Zero | Carry));
        }

        private static uint Status(byte[] code, OracleState seed)
        {
            uint status = 0;
            OracleRunner.RunMicroOnly(code, seed, null, null, out _, microInspect: cpu => status = cpu.Regs.S1);
            return status & All;
        }
    }
}
