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
    /// POLY on the new fetch unit (ND-05.009.4, 12.3): the number of operands is known only when the degree has been read, and
    /// the microprogram asks for each coefficient but the last with PRF,FADC (002034B, 002057B).
    /// </summary>
    [TestFixture]
    public sealed class PolynomialInstructionTests
    {
        private const uint Local = 0x2000;
        private const uint One = 0x40400000;
        private const uint Two = 0x40800000;
        private const uint Three = 0x40A00000;
        private const uint Four = 0x40C00000;
        private const uint Six = 0x40E00000;
        private const uint Fourteen = 0x41300000;

        // B.8 holds 2.0, B.16 1.0, B.24 3.0, B.32 4.0, all as 64-bit numbers; B.40 is a descriptor of an array at B.48 with 6.0 and 1.0.
        private const byte X = 0x42;
        private const byte C2 = 0x44;
        private const byte C1 = 0x46;
        private const byte C0 = 0x48;

        private static OracleState Run(byte[] code)
        {
            // The instruction after it, W3 := 7, shows that the program goes on at the right byte.
            byte[] program = new byte[code.Length + 2];
            code.CopyTo(program, 0);
            program[code.Length] = 0x0E;
            program[code.Length + 1] = 0x07;
            OracleState seed = new OracleState { B = Local };
            seed.X[3] = 1;
            seed.A[1] = Three;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, Two), new OracleRunner.MemCell(Local + 12, 4, 0),
                new OracleRunner.MemCell(Local + 16, 4, One), new OracleRunner.MemCell(Local + 20, 4, 0),
                new OracleRunner.MemCell(Local + 24, 4, Three), new OracleRunner.MemCell(Local + 28, 4, 0),
                new OracleRunner.MemCell(Local + 32, 4, Four), new OracleRunner.MemCell(Local + 36, 4, 0),
                new OracleRunner.MemCell(Local + 40, 4, 2), new OracleRunner.MemCell(Local + 44, 4, Local + 48),
                new OracleRunner.MemCell(Local + 48, 4, Six), new OracleRunner.MemCell(Local + 52, 4, One),
            ];
            long taken = 0;
            OracleState after = OracleRunner.RunMicroOnly(program, seed, memory, null, out _, 2, budgetOverride: 1000,
                microInspect: cpu => taken = cpu.Prefetch.Board.OperandInstructionsTaken);
            Assert.That(taken, Is.EqualTo(2), "both instructions on the new unit");
            Assert.That(after.X[2], Is.EqualTo(7u), "the instruction after it");
            return after;
        }

        /// <summary>F1 POLY and D1 POLY; the result is exact.</summary>
        /// <param name="code">The instruction.</param>
        /// <param name="expected">The result, or its most significant half.</param>
        [TestCase(new byte[] { 0xFC, 0xE0, X, 0x00, C0 }, Four, Description = "degree 0")]
        [TestCase(new byte[] { 0xFC, 0xE0, X, 0x01, C2, C0 }, Six, Description = "degree 1: 2 + 4")]
        [TestCase(new byte[] { 0xFC, 0xE0, X, 0x02, C2, C1, C0 }, Fourteen, Description = "degree 2: 4 + 6 + 4")]
        [TestCase(new byte[] { 0xFC, 0xE0, X, 0xCD, 0x02, C2, C1, C0 }, Fourteen, Description = "the degree as a byte constant")]
        [TestCase(new byte[] { 0xFC, 0xE0, X, 0x02, 0x01, 0xD1, C0 }, Fourteen, Description = "a constant to convert, a register and memory")]
        [TestCase(new byte[] { 0xFC, 0xE0, X, 0x02, C2, 0x03, 0x04 }, Fourteen, Description = "constants to convert, also the last")]
        [TestCase(new byte[] { 0xFC, 0xE0, 0x02, 0x02, C2, C1, C0 }, Fourteen, Description = "x is a constant to convert")]
        [TestCase(new byte[] { 0xFC, 0xE0, X, 0x01, 0xF3, 0x4A, C0 }, Six, Description = "DESC(B.40)(R4) is 1.0")]
        [TestCase(new byte[] { 0xFC, 0xE4, X, 0x00, C0 }, Four, Description = "D, degree 0")]
        [TestCase(new byte[] { 0xFC, 0xE4, X, 0x02, C2, C1, C0 }, Fourteen, Description = "D, degree 2")]
        [TestCase(new byte[] { 0xFC, 0xE4, X, 0x02, 0x01, 0xD1, 0x04 }, Fourteen, Description = "D, constants to convert and a register")]
        public void Values(byte[] code, uint expected)
        {
            OracleState after = Run(code);
            Assert.That((after.A[0], after.E[0], after.Zro, after.Sgn), Is.EqualTo((expected, 0u, 0, 0)));
        }

        /// <summary>
        /// Twenty coefficients of 1.0 with x = 1.0: the list is as long as the degree says, up to 256.
        /// </summary>
        [Test]
        public void ManyCoefficients()
        {
            byte[] code = new byte[24];
            code[0] = 0xFC;
            code[1] = 0xE0;
            code[2] = C2;
            code[3] = 19;
            for (int i = 4; i < code.Length; i++)
            {
                code[i] = C2;
            }

            Assert.That(Run(code).A[0], Is.EqualTo(0x41500000u), "20.0");
        }
    }
}
