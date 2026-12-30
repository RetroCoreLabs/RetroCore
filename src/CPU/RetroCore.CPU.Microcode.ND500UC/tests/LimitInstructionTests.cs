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
    /// LIND, load index, and CIND, calculate index, on the new fetch unit. Expected values follow from ND-05.009.4, 15.8 and 15.9.
    /// </summary>
    [TestFixture]
    public sealed class LimitInstructionTests
    {
        private const uint Local = 0x2000;
        private const uint K = 1u << 8;
        private const uint IllegalIndex = 1u << 26;

        // Address codes: B.8, B.12, B.16, and registers 1 to 3.
        private const byte M8 = 0x42;
        private const byte M12 = 0x43;
        private const byte M16 = 0x44;
        private const byte R1 = 0xD0;
        private const byte R2 = 0xD1;
        private const byte R3 = 0xD2;

        /// <summary>
        /// Before: B.8 is the index, B.12 = 3, B.16 = 10, R1 = 7, R2 = 5, R3 = 20. K is set before when the index is inside, and clear when it is outside.
        /// </summary>
        /// <param name="code">The instruction.</param>
        /// <param name="index">B.8.</param>
        /// <param name="register">The register that gets the result, from 0.</param>
        /// <param name="expected">The result.</param>
        /// <param name="outside">K and the illegal index bit afterwards.</param>
        [TestCase(new byte[] { 0xAC, M8, M12, M16 }, 5, 0, 5, false, Description = "LIND")]
        [TestCase(new byte[] { 0xAC, M8, M12, M16 }, 3, 0, 3, false, Description = "LIND, the lower limit")]
        [TestCase(new byte[] { 0xAC, M8, M12, M16 }, 10, 0, 10, false, Description = "LIND, the upper limit")]
        [TestCase(new byte[] { 0xAC, M8, M12, M16 }, 2, 0, 2, true, Description = "LIND, below")]
        [TestCase(new byte[] { 0xAC, M8, M12, M16 }, 11, 0, 11, true, Description = "LIND, above")]
        [TestCase(new byte[] { 0xAC, M8, M12, M16 }, -5, 0, -5, true, Description = "LIND, negative")]
        [TestCase(new byte[] { 0xAF, M8, M12, M16 }, 5, 3, 5, false, Description = "LIND to R4")]
        [TestCase(new byte[] { 0xAD, R1, R2, R3 }, 0, 1, 7, false, Description = "LIND, registers; the lower limit is in the destination")]
        [TestCase(new byte[] { 0xAE, R1, 0x01, R3 }, 0, 2, 7, false, Description = "LIND, a constant; the upper limit is in the destination")]
        [TestCase(new byte[] { 0xAC, 0x08, 0x01, 0x07 }, 0, 0, 8, true, Description = "LIND, constants")]
        [TestCase(new byte[] { 0xFD, 0x11, 0x08, 0x01, 0x09 }, 0, 1, 8, false, Description = "H LIND")]
        [TestCase(new byte[] { 0xFD, 0x0E, 0x08, 0x01, 0x07 }, 0, 2, 8, true, Description = "BY LIND")]
        [TestCase(new byte[] { 0xB0, M8, M12, M16 }, 5, 0, 61, false, Description = "CIND: 7 * 8 + 5")]
        [TestCase(new byte[] { 0xB0, M8, M12, M16 }, 2, 0, 58, true, Description = "CIND, below")]
        [TestCase(new byte[] { 0xB0, M8, M12, M16 }, 11, 0, 67, true, Description = "CIND, above")]
        [TestCase(new byte[] { 0xB1, R1, 0x01, R3 }, 0, 1, 107, false, Description = "CIND: 5 * 20 + 7")]
        [TestCase(new byte[] { 0xFD, 0x18, 0x05, 0x01, 0x06 }, 0, 0, 47, false, Description = "H CIND: 7 * 6 + 5")]
        [TestCase(new byte[] { 0xFD, 0x14, 0x05, 0x01, 0x06 }, 0, 0, 47, false, Description = "BY CIND")]
        public void ResultAndLimits(byte[] code, int index, int register, int expected, bool outside)
        {
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = 7;
            seed.X[1] = 5;
            seed.X[2] = 20;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, (uint)index),
                new OracleRunner.MemCell(Local + 12, 4, 3),
                new OracleRunner.MemCell(Local + 16, 4, 10),
            ];
            uint status = 0;
            long taken = 0;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, null, out _,
                microSetup: cpu => cpu.Regs.S1 |= outside ? 0 : K,
                microInspect: cpu =>
                {
                    status = cpu.Regs.S1;
                    taken = cpu.Prefetch.Board.OperandInstructionsTaken;
                });
            Assert.That(taken, Is.EqualTo(1), "instructions with an operand on the new unit");
            Assert.That((after.X[register], (status & K) != 0, (status & IllegalIndex) != 0), Is.EqualTo(((uint)expected, outside, outside)));
        }
    }
}
