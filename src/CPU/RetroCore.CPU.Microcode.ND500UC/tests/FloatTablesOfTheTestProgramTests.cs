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
    /// Divisions, powers, and rounding to 32 bits, with the results that Norsk Data expects of the machine: tables in the modules FLOAT-ARIT, FLOAT-CONR and FLOAT-FUNC of the test program
    /// DESMODUR, version 88.02.01.
    /// </summary>
    /// <remarks>
    /// The quotients are not all the rounded true value. 1 divided by the number just below -1 is a little more than half a unit of the last place above 1, and the table
    /// has the lower number for it in 64 bits: that is what the divide steps of the machine give.
    /// </remarks>
    [TestFixture]
    public sealed class FloatTablesOfTheTestProgramTests
    {
        private const uint Local = 0x6000;

        // The bits of ST1 that the program looks at.
        private const uint Looked = 0x17AE0;

        /// <summary>
        /// F1 / with the divisor in memory.
        /// </summary>
        /// <param name="a">
        /// The dividend.
        /// </param>
        /// <param name="b">
        /// The divisor.
        /// </param>
        /// <param name="quotient">
        /// The result in the table.
        /// </param>
        /// <param name="status">
        /// The status in the table.
        /// </param>
        [TestCase(0x40400000u, 0x40400000u, 0x40400000u, 0x0u)]
        [TestCase(0x40000000u, 0x40400000u, 0x40000000u, 0x0u)]
        [TestCase(0xC03FFFFFu, 0x40400000u, 0xC03FFFFFu, 0x80u)]
        [TestCase(0x7FEAAAAAu, 0x40400000u, 0x7FEAAAAAu, 0x0u)]
        [TestCase(0x80555555u, 0x40400000u, 0x80555555u, 0x80u)]
        [TestCase(0x40400000u, 0x40000000u, 0x40800000u, 0x0u)]
        [TestCase(0x40400000u, 0xC03FFFFFu, 0xC0400001u, 0x80u)]
        [TestCase(0x40400000u, 0x7FEAAAAAu, 0x008CCCCDu, 0x0u)]
        [TestCase(0x40400000u, 0x80555555u, 0xFFFFFFFFu, 0x4080u)]
        [TestCase(0x40000000u, 0x40000000u, 0x40400000u, 0x0u)]
        [TestCase(0xC03FFFFFu, 0xC03FFFFFu, 0x40400000u, 0x0u)]
        [TestCase(0x7FEAAAAAu, 0x7FEAAAAAu, 0x40400000u, 0x0u)]
        [TestCase(0x80555555u, 0x80555555u, 0x40400000u, 0x0u)]
        [TestCase(0x40400000u, 0x00000000u, 0x7FFFFFFFu, 0x1000u)]
        [TestCase(0x00000000u, 0x40400000u, 0x00000000u, 0x20u)]
        [TestCase(0x00000000u, 0x00000000u, 0x00000000u, 0x1020u)]
        [TestCase(0x40400000u, 0x40800000u, 0x40000000u, 0x0u)]
        public void Single(uint a, uint b, uint quotient, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            seed.A[0] = a;
            OracleState after = Run([0x7C, 0x42], seed, [new OracleRunner.MemCell(Local + 8, 4, b)], out uint s1);
            Assert.That((after.A[0].ToString("X8"), (s1 & Looked).ToString("X")), Is.EqualTo((quotient.ToString("X8"), status.ToString("X"))));
        }

        /// <summary>
        /// D1 / with the divisor in memory.
        /// </summary>
        /// <param name="a">
        /// The dividend.
        /// </param>
        /// <param name="b">
        /// The divisor.
        /// </param>
        /// <param name="quotient">
        /// The result in the table.
        /// </param>
        /// <param name="status">
        /// The status in the table.
        /// </param>
        [TestCase(0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x0u)]
        [TestCase(0x4000000000000000ul, 0x4040000000000000ul, 0x4000000000000000ul, 0x0u)]
        [TestCase(0xC03FFFFFFFFFFFFFul, 0x4040000000000000ul, 0xC03FFFFFFFFFFFFFul, 0x80u)]
        [TestCase(0x7FEAAAAAAAAAAAAAul, 0x4040000000000000ul, 0x7FEAAAAAAAAAAAAAul, 0x0u)]
        [TestCase(0x8055555555555555ul, 0x4040000000000000ul, 0x8055555555555555ul, 0x80u)]
        [TestCase(0x4040000000000000ul, 0x4000000000000000ul, 0x4080000000000000ul, 0x0u)]
        [TestCase(0x4040000000000000ul, 0xC03FFFFFFFFFFFFFul, 0xC040000000000000ul, 0x80u)]
        [TestCase(0x4040000000000000ul, 0x7FEAAAAAAAAAAAAAul, 0x008CCCCCCCCCCCCDul, 0x0u)]
        [TestCase(0x4040000000000000ul, 0x8055555555555555ul, 0xFFFFFFFFFFFFFFFFul, 0x4080u)]
        [TestCase(0x4000000000000000ul, 0x4000000000000000ul, 0x4040000000000000ul, 0x0u)]
        [TestCase(0xC03FFFFFFFFFFFFFul, 0xC03FFFFFFFFFFFFFul, 0x4040000000000000ul, 0x0u)]
        [TestCase(0x7FEAAAAAAAAAAAAAul, 0x7FEAAAAAAAAAAAAAul, 0x4040000000000000ul, 0x0u)]
        [TestCase(0x8055555555555555ul, 0x8055555555555555ul, 0x4040000000000000ul, 0x0u)]
        [TestCase(0x4040000000000000ul, 0x0000000000000000ul, 0x7FFFFFFFFFFFFFFFul, 0x1000u)]
        [TestCase(0x0000000000000000ul, 0x4040000000000000ul, 0x0000000000000000ul, 0x20u)]
        [TestCase(0x0000000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x1020u)]
        [TestCase(0x4040000000000000ul, 0x4080000000000000ul, 0x4000000000000000ul, 0x0u)]
        [TestCase(0x4013A29C779A6B51ul, 0x4021F2FE0A800A07ul, 0x402D4B62FFD48C0Aul, 0x0u)]
        public void Double(ulong a, ulong b, ulong quotient, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            seed.A[0] = (uint)(a >> 32);
            seed.E[0] = (uint)a;
            OracleState after = Run([0xE8, 0x42], seed, [new OracleRunner.MemCell(Local + 8, 4, (uint)(b >> 32)), new OracleRunner.MemCell(Local + 12, 4, (uint)b)], out uint s1);
            ulong result = ((ulong)after.A[0] << 32) | after.E[0];
            Assert.That((result.ToString("X16"), (s1 & Looked).ToString("X")), Is.EqualTo((quotient.ToString("X16"), status.ToString("X"))));
        }

        /// <summary>
        /// D FCONR from memory to A1, from the module FLOAT-CONR. A number with exponent 0 and other bits set is too small, not zero: exponent 0 only takes the
        /// leading 1 away (AEZR to SA62, 5008 sheet 1).
        /// </summary>
        /// <param name="number">
        /// The number.
        /// </param>
        /// <param name="result">
        /// The result in the table.
        /// </param>
        /// <param name="status">
        /// The status in the table.
        /// </param>
        [TestCase(0x0000000000000000ul, 0x00000000u, 0x20u)]
        [TestCase(0x0000000000000001ul, 0x00000000u, 0x2000u)]
        [TestCase(0x0000000080000000ul, 0x00000000u, 0x2000u)]
        [TestCase(0x0000000080000001ul, 0x00000000u, 0x2000u)]
        [TestCase(0x0000000100000000ul, 0x00000000u, 0x2000u)]
        [TestCase(0x0000000100000001ul, 0x00000000u, 0x2000u)]
        [TestCase(0x0000000180000000ul, 0x00000000u, 0x2000u)]
        [TestCase(0x0000000180000001ul, 0x00000000u, 0x2000u)]
        [TestCase(0x3F00000000000000ul, 0x3F000000u, 0x0u)]
        [TestCase(0x3F00000000000001ul, 0x3F000000u, 0x0u)]
        [TestCase(0x3F00000080000000ul, 0x3F000000u, 0x0u)]
        [TestCase(0x3F00000080000001ul, 0x3F000001u, 0x0u)]
        [TestCase(0x3F00000100000000ul, 0x3F000001u, 0x0u)]
        [TestCase(0x3F00000100000001ul, 0x3F000001u, 0x0u)]
        [TestCase(0x3F00000180000000ul, 0x3F000002u, 0x0u)]
        [TestCase(0x3F00000180000001ul, 0x3F000002u, 0x0u)]
        public void RoundToSingle(ulong number, uint result, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            OracleState after = Run([0xFE, 0x84, 0x42, 0xD0], seed, [new OracleRunner.MemCell(Local + 8, 4, (uint)(number >> 32)), new OracleRunner.MemCell(Local + 12, 4, (uint)number)], out uint s1);
            Assert.That((after.A[0].ToString("X8"), (s1 & Looked).ToString("X")), Is.EqualTo((result.ToString("X8"), status.ToString("X"))));
        }

        /// <summary>
        /// D1 AXI, a number in memory to an integer power, from the module FLOAT-FUNC. The negative powers end with a division.
        /// </summary>
        /// <param name="number">
        /// The number.
        /// </param>
        /// <param name="power">
        /// The power.
        /// </param>
        /// <param name="result">
        /// The result in the table.
        /// </param>
        /// <param name="status">
        /// The status in the table.
        /// </param>
        [TestCase(0x4040000000000000ul, 1, 0x4040000000000000ul, 0x0u)]
        [TestCase(0x4090000000000000ul, 3, 0x413D000000000000ul, 0x0u)]
        [TestCase(0xC090000000000000ul, 3, 0xC13D000000000000ul, 0x80u)]
        [TestCase(0x4090000000000000ul, -3, 0x3F4189374BC6A7F0ul, 0x0u)]
        [TestCase(0xC090000000000000ul, -3, 0xBF4189374BC6A7F0ul, 0x80u)]
        [TestCase(0x40D8000000000000ul, 1, 0x40D8000000000000ul, 0x0u)]
        [TestCase(0x40E0000000000000ul, 100, 0x7FFFFFFFFFFFFFFFul, 0x4000u)]
        [TestCase(0x4000000000000000ul, 1, 0x4000000000000000ul, 0x0u)]
        [TestCase(0x3F91EB851EB851ECul, 100, 0x0000000000000000ul, 0x2020u)]
        [TestCase(0x0000000000000000ul, -1, 0x7FFFFFFFFFFFFFFFul, 0x10000u)]
        [TestCase(0x4040000000000000ul, 0, 0x4040000000000000ul, 0x0u)]
        [TestCase(0x0000000000000000ul, 0, 0x4040000000000000ul, 0x0u)]
        [TestCase(0x4040000000000000ul, 2147483647, 0x4040000000000000ul, 0x0u)]
        [TestCase(0x4080000000000000ul, -1, 0x4000000000000000ul, 0x0u)]
        [TestCase(0x40D8000000000000ul, 100, 0x7DBB0E21DE398D6Cul, 0x0u)]
        [TestCase(0x3F9C28F500000000ul, 100, 0x026177EAA3C125F0ul, 0x0u)]
        [TestCase(0x3F9C28F5C28F5C29ul, 100, 0x0261783B048D7370ul, 0x0u)]
        public void Power(ulong number, int power, ulong result, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            byte[] code = [0xFC, 0xC4, 0x42, 0xCF, (byte)(power >> 24), (byte)(power >> 16), (byte)(power >> 8), (byte)power];
            OracleState after = Run(code, seed, [new OracleRunner.MemCell(Local + 8, 4, (uint)(number >> 32)), new OracleRunner.MemCell(Local + 12, 4, (uint)number)], out uint s1);
            ulong got = ((ulong)after.A[0] << 32) | after.E[0];
            Assert.That((got.ToString("X16"), (s1 & Looked).ToString("X")), Is.EqualTo((result.ToString("X16"), status.ToString("X"))));
        }

        // B.8 holds the operand.
        private static OracleState Run(byte[] code, OracleState seed, OracleRunner.MemCell[] operand, out uint status)
        {
            uint s1 = 0;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, operand, [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000);
            status = s1;
            return after;
        }
    }
}
