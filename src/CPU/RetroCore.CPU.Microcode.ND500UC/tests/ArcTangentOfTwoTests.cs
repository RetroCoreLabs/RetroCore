//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>ATAN2 (ND-05.009.4, chapter 12) on the new fetch unit: two operands that are read, and a register for the result.</summary>
    [TestFixture]
    public sealed class ArcTangentOfTwoTests
    {
        private const uint Local = 0x2000;
        private const uint One = 0x40400000;                // 1.0; bias 400B, mantissa from 0.5
        private const uint QuarterOfPi = 0x402487ED;        // pi/4: one less in the exponent than pi/2 in the microprogram, 406487EDH
        private const byte R1 = 0xD0;
        private const byte R2 = 0xD1;

        /// <summary>The angle of (1, 1) is a quarter of pi, with each operand from a register and from memory. R3 gets it.</summary>
        /// <param name="second">The second byte of the code.</param>
        /// <param name="operands">The operands: B.8 and B.16, R1 and R2 all hold 1.0.</param>
        [TestCase((byte)0x72, new byte[] { R1, R2 }, Description = "F3")]
        [TestCase((byte)0x72, new byte[] { 0x42, R2 }, Description = "F3")]
        [TestCase((byte)0x72, new byte[] { R1, 0x44 }, Description = "F3")]
        [TestCase((byte)0x72, new byte[] { 0x42, 0x44 }, Description = "F3")]
        [TestCase((byte)0x9E, new byte[] { R1, R2 }, Description = "D3")]
        [TestCase((byte)0x9E, new byte[] { 0xC1, 0x08, R2 }, Description = "D3")]
        [TestCase((byte)0x9E, new byte[] { R1, 0xC1, 0x10 }, Description = "D3")]
        [TestCase((byte)0x9E, new byte[] { 0xC1, 0x08, 0xC1, 0x10 }, Description = "D3")]
        public void QuarterTurn(byte second, byte[] operands)
        {
            OracleState seed = new OracleState { B = Local };
            seed.A[0] = One;
            seed.A[1] = One;
            OracleRunner.MemCell[] memory = [new OracleRunner.MemCell(Local + 8, 4, One), new OracleRunner.MemCell(Local + 16, 4, One)];
            long taken = 0;
            byte[] code = [0xFF, second, .. operands];
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, null, out _, budgetOverride: 2000,
                microInspect: cpu => taken = cpu.Prefetch.Board.OperandInstructionsTaken);
            Assert.That((after.P, taken), Is.EqualTo((OracleRunner.Program + (uint)code.Length, 1L)));
            Assert.That(after.A[2], Is.EqualTo(QuarterOfPi));
        }

        /// <summary>
        /// The angle of (-4.0E18, 2.4E5) is -pi/2, with the operands in registers and through descriptors: the numbers and the forms of Norsk Data's floating point test FLOTILJE.
        /// </summary>
        /// <remarks>
        /// 001062B selects the sign of the first operand as condition and 006130B saves it. The two words that fetch the second operand through a descriptor run between them
        /// and select the carry (000565B), so the microprogram saves that. The trap board 5019 (sheet 3) has one select register, loaded by every SET, and nothing that brings the old choice back.
        /// The last two cases ask for what the manual says.
        /// </remarks>
        /// <param name="operands">
        /// The operands. B.8 describes the element with the first number and B.16 the one with the second; R1 and R2 hold both numbers, and as index registers 0.
        /// </param>
        [TestCase(new byte[] { R1, R2 })]
        [TestCase(new byte[] { R1, 0xF1, 0x44 })]
        [TestCase(new byte[] { 0xF0, 0x42, R2 })]
        [TestCase(new byte[] { 0xF0, 0x42, 0xF1, 0x44 })]
        public void ThroughADescriptor(byte[] operands)
        {
            const uint First = 0xCFAF11A0;
            const uint Second = 0x44B63D21;
            OracleState seed = new OracleState { B = Local };
            seed.A[0] = First;
            seed.A[1] = Second;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, 2), new OracleRunner.MemCell(Local + 12, 4, Local + 0x40), new OracleRunner.MemCell(Local + 16, 4, 2),
                new OracleRunner.MemCell(Local + 20, 4, Local + 0x50), new OracleRunner.MemCell(Local + 0x40, 4, First), new OracleRunner.MemCell(Local + 0x50, 4, Second),
            ];
            byte[] code = [0xFF, 0x73, .. operands];
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, null, out _, budgetOverride: 2000);
            Assert.That((after.A[3].ToString("X8"), after.Zro, after.Sgn), Is.EqualTo(("C06487ED", 0, 1)));
        }
    }
}
