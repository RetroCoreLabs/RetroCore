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
        /// <summary>
        /// F1 COMP with the second number in memory, from the module FLOAT-COMP: the table for the ND-500/I. The program has another table for the ND-500/II and the
        /// ND-5000, where the last but two and the last case leave the underflow and overflow bits off.
        /// </summary>
        /// <param name="a">
        /// The number in the register.
        /// </param>
        /// <param name="b">
        /// The number in memory.
        /// </param>
        /// <param name="status">
        /// The status in the table.
        /// </param>
        [TestCase(0x00000000u, 0x00000000u, 0x20u)]
        [TestCase(0x40000000u, 0x40000000u, 0x20u)]
        [TestCase(0x40000000u, 0xC0000000u, 0x0u)]
        [TestCase(0xC0000000u, 0x40000000u, 0x80u)]
        [TestCase(0x41200000u, 0x40E00000u, 0x0u)]
        [TestCase(0xC1200000u, 0x40E00000u, 0x80u)]
        [TestCase(0x40BC0000u, 0x40BC0000u, 0x20u)]
        [TestCase(0xC0BC0000u, 0x40BC0000u, 0x80u)]
        [TestCase(0x004A1B60u, 0x004A1B90u, 0x2080u)]
        [TestCase(0x7FEE8AFFu, 0x7FEE8AFFu, 0x20u)]
        [TestCase(0x7FEE8AFFu, 0xFFEE8AFFu, 0x4000u)]
        public void CompareSingle(uint a, uint b, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            seed.A[0] = a;
            Run([0x38, 0x42], seed, [new OracleRunner.MemCell(Local + 8, 4, b)], out uint s1);
            Assert.That((s1 & Looked).ToString("X"), Is.EqualTo(status.ToString("X")));
        }

        /// <summary>
        /// D1 COMP with the second number in memory, from the module FLOAT-COMP: the table for the ND-500/I.
        /// </summary>
        /// <param name="a">
        /// The number in the register.
        /// </param>
        /// <param name="b">
        /// The number in memory.
        /// </param>
        /// <param name="status">
        /// The status in the table.
        /// </param>
        [TestCase(0x0000000000000000ul, 0x0000000000000000ul, 0x20u)]
        [TestCase(0x4000000000000000ul, 0x4000000000000000ul, 0x20u)]
        [TestCase(0x4000000000000000ul, 0xC000000000000000ul, 0x0u)]
        [TestCase(0xC000000000000000ul, 0x4000000000000000ul, 0x80u)]
        [TestCase(0x4120000000000000ul, 0x40E0000000000000ul, 0x0u)]
        [TestCase(0xC120000000000000ul, 0x40E0000000000000ul, 0x80u)]
        [TestCase(0x40BC000000000000ul, 0x40BC000000000000ul, 0x20u)]
        [TestCase(0xC0BC000000000000ul, 0x40BC000000000000ul, 0x80u)]
        [TestCase(0x004A1B603B064372ul, 0x004A1B90CC1AF9FAul, 0x2080u)]
        [TestCase(0x7FEE8AFF4357FD6Dul, 0x7FEE8AFF4357FD6Dul, 0x20u)]
        [TestCase(0x7FEE8AFF4357FD6Dul, 0xFFEE8AFF4357FD6Dul, 0x4000u)]
        public void CompareDouble(ulong a, ulong b, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            seed.A[0] = (uint)(a >> 32);
            seed.E[0] = (uint)a;
            Run([0x3C, 0x42], seed, [new OracleRunner.MemCell(Local + 8, 4, (uint)(b >> 32)), new OracleRunner.MemCell(Local + 12, 4, (uint)b)], out uint s1);
            Assert.That((s1 & Looked).ToString("X"), Is.EqualTo(status.ToString("X")));
        }

        /// <summary>
        /// A 64-bit number in memory to a halfword or a word in R1: D HCONR and D WCONR (rounded) from the module FLOAT-CONR, D HCONV and D WCONV (cut) from the module
        /// FLOAT-CONV-F. The tables for the ND-500/I and the ND-500/II; the program has another last line for the ND-5000, where a number far too large gives 0 and Z.
        /// </summary>
        /// <param name="first">
        /// The first byte of the instruction code.
        /// </param>
        /// <param name="second">
        /// The second byte of the instruction code.
        /// </param>
        /// <param name="number">
        /// The number.
        /// </param>
        /// <param name="result">
        /// The result in the table.
        /// </param>
        /// <param name="status">
        /// The status in the table.
        /// </param>
        [TestCase((byte)0xFE, (byte)0x73, 0xC06000006B5FCA6Bul, 0xFFFEu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x73, 0xC060000000000000ul, 0xFFFEu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x73, 0xC05FFFFFFFFFFFFEul, 0xFFFFu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x73, 0xC0000000D6BF94D6ul, 0xFFFFu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x73, 0xC000000000000000ul, 0xFFFFu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x73, 0xBFFFFFFFFFFFFFFFul, 0x0000u, 0x20u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x0000000000000000ul, 0x0000u, 0x20u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x3FFFFFFFFFFFFFFFul, 0x0000u, 0x20u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x4000000000000000ul, 0x0001u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x40000000D6BF94D6ul, 0x0001u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x405FFFFFFFFFFFFEul, 0x0001u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x4060000000000000ul, 0x0002u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x406000006B5FCA6Bul, 0x0002u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x43FFFF0000000000ul, 0x7FFFu, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x73, 0xC400000000000000ul, 0x8000u, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x4400000000000000ul, 0x8000u, 0x280u)]
        [TestCase((byte)0xFE, (byte)0x73, 0xC400008000000000ul, 0x7FFFu, 0x200u)]
        [TestCase((byte)0xFE, (byte)0x73, 0x5FDCE0E9A53831E4ul, 0xE400u, 0x280u)]
        [TestCase((byte)0xFE, (byte)0x75, 0xC06000006B5FCA6Bul, 0xFFFFFFFEu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x75, 0xC060000000000000ul, 0xFFFFFFFEu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x75, 0xC05FFFFFFFFFFFFEul, 0xFFFFFFFFu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x75, 0xC0000000D6BF94D6ul, 0xFFFFFFFFu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x75, 0xC000000000000000ul, 0xFFFFFFFFu, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x75, 0xBFFFFFFFFFFFFFFFul, 0x00000000u, 0x20u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x0000000000000000ul, 0x00000000u, 0x20u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x3FFFFFFFFFFFFFFFul, 0x00000000u, 0x20u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x4000000000000000ul, 0x00000001u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x40000000D6BF94D6ul, 0x00000001u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x405FFFFFFFFFFFFEul, 0x00000001u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x4060000000000000ul, 0x00000002u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x406000006B5FCA6Bul, 0x00000002u, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x47FFFFFFFF000000ul, 0x7FFFFFFFu, 0x0u)]
        [TestCase((byte)0xFE, (byte)0x75, 0xC800000000000000ul, 0x80000000u, 0x80u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x4800000000000000ul, 0x80000000u, 0x280u)]
        [TestCase((byte)0xFE, (byte)0x75, 0xC800000000800000ul, 0x7FFFFFFFu, 0x200u)]
        [TestCase((byte)0xFE, (byte)0x75, 0x5FDCE0E9A53831E4ul, 0x3831E400u, 0x200u)]
        [TestCase((byte)0xFD, (byte)0x5F, 0x4040000000000000ul, 0x0001u, 0x0u)]
        [TestCase((byte)0xFD, (byte)0x5F, 0x0000000000000000ul, 0x0000u, 0x20u)]
        [TestCase((byte)0xFD, (byte)0x5F, 0x43FFFF0000000000ul, 0x7FFFu, 0x0u)]
        [TestCase((byte)0xFD, (byte)0x5F, 0xC400000000000000ul, 0x8000u, 0x80u)]
        [TestCase((byte)0xFD, (byte)0x5F, 0x4400000000000000ul, 0x8000u, 0x280u)]
        [TestCase((byte)0xFD, (byte)0x5F, 0xC400008000000000ul, 0x7FFFu, 0x200u)]
        [TestCase((byte)0xFD, (byte)0x5F, 0x5FDCE0E9A53831E4ul, 0xE500u, 0x280u)]
        [TestCase((byte)0xFD, (byte)0x60, 0x4040000000000000ul, 0x00000001u, 0x0u)]
        [TestCase((byte)0xFD, (byte)0x60, 0x0000000000000000ul, 0x00000000u, 0x20u)]
        [TestCase((byte)0xFD, (byte)0x60, 0xC040000000000000ul, 0xFFFFFFFFu, 0x80u)]
        [TestCase((byte)0xFD, (byte)0x60, 0x47FFFFFFFF000000ul, 0x7FFFFFFFu, 0x0u)]
        [TestCase((byte)0xFD, (byte)0x60, 0xC800000000000000ul, 0x80000000u, 0x80u)]
        [TestCase((byte)0xFD, (byte)0x60, 0x4800000000000000ul, 0x80000000u, 0x280u)]
        [TestCase((byte)0xFD, (byte)0x60, 0xC800000000800000ul, 0x7FFFFFFFu, 0x200u)]
        [TestCase((byte)0xFD, (byte)0x60, 0x5FDCE0E9A53831E4ul, 0x3831E500u, 0x200u)]
        public void ToInteger(byte first, byte second, ulong number, uint result, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            OracleState after = Run([first, second, 0x42, 0xD0], seed, [new OracleRunner.MemCell(Local + 8, 4, (uint)(number >> 32)), new OracleRunner.MemCell(Local + 12, 4, (uint)number)], out uint s1);
            bool halfword = first == 0xFE ? second == 0x73 : second == 0x5F;        // D HCONR and D HCONV write a halfword
            uint mask = halfword ? 0xFFFFu : 0xFFFFFFFFu;
            Assert.That(((after.X[0] & mask).ToString("X"), (s1 & Looked).ToString("X")), Is.EqualTo((result.ToString("X"), status.ToString("X"))));
        }

        /// <summary>
        /// F1 AXI, a 32-bit number in memory to an integer power, from the module FLOAT-FUNC: the table for the ND-500/I and the ND-500/II. The program has another
        /// table for the ND-5000, with other last bits in five of the cases.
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
        [TestCase(0x40400000u, 1, 0x40400000u, 0x0u)]
        [TestCase(0x40900000u, 3, 0x413D0000u, 0x0u)]
        [TestCase(0xC0900000u, 3, 0xC13D0000u, 0x80u)]
        [TestCase(0x40900000u, -3, 0x3F418937u, 0x0u)]
        [TestCase(0xC0900000u, -3, 0xBF418937u, 0x80u)]
        [TestCase(0x40D80000u, 1, 0x40D80000u, 0x0u)]
        [TestCase(0x40E00000u, 100, 0x7FFFFFFFu, 0x4000u)]
        [TestCase(0x40000000u, 1, 0x40000000u, 0x0u)]
        [TestCase(0x3F91EB85u, 100, 0x00000000u, 0x2020u)]
        [TestCase(0x00000000u, -1, 0x7FFFFFFFu, 0x10000u)]
        [TestCase(0x40400000u, 0, 0x40400000u, 0x0u)]
        [TestCase(0x00000000u, 0, 0x40400000u, 0x0u)]
        [TestCase(0x40400000u, 2147483647, 0x40400000u, 0x0u)]
        [TestCase(0x40800000u, -1, 0x40000000u, 0x0u)]
        [TestCase(0x40D80000u, 100, 0x7DBB0E22u, 0x0u)]
        [TestCase(0x3F9C28F5u, 100, 0x026177EBu, 0x0u)]
        [TestCase(0x3F9C28F5u, 100, 0x026177EBu, 0x0u)]
        public void PowerSingle(uint number, int power, uint result, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            byte[] code = [0xFC, 0xC0, 0x42, 0xCF, (byte)(power >> 24), (byte)(power >> 16), (byte)(power >> 8), (byte)power];
            OracleState after = Run(code, seed, [new OracleRunner.MemCell(Local + 8, 4, number)], out uint s1);
            Assert.That((after.A[0].ToString("X8"), (s1 & Looked).ToString("X")), Is.EqualTo((result.ToString("X8"), status.ToString("X"))));
        }

        /// <summary>
        /// BY1, H1 and W1 IXI, an integer in memory to an integer power in memory, from the module FLOAT-FUNC: the tables for the ND-500/I. The program has another last
        /// line for the ND-500/II and the ND-5000: a result that is too large is 0 with Z there, and the largest number here.
        /// </summary>
        /// <param name="second">
        /// The second byte of the instruction code.
        /// </param>
        /// <param name="size">
        /// The number of bytes of the operands.
        /// </param>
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
        [TestCase((byte)0xC8, 1, 0x02u, 0x02u, 0x04u, 0x0u)]
        [TestCase((byte)0xC8, 1, 0xFEu, 0x03u, 0xF8u, 0x80u)]
        [TestCase((byte)0xC8, 1, 0x02u, 0xFEu, 0x00u, 0x20u)]
        [TestCase((byte)0xC8, 1, 0x01u, 0xFEu, 0x01u, 0x0u)]
        [TestCase((byte)0xC8, 1, 0x01u, 0x00u, 0x01u, 0x0u)]
        [TestCase((byte)0xC8, 1, 0x00u, 0x01u, 0x00u, 0x20u)]
        [TestCase((byte)0xC8, 1, 0x00u, 0xFEu, 0x00u, 0x10020u)]
        [TestCase((byte)0xC8, 1, 0x02u, 0x08u, 0x7Fu, 0x200u)]
        [TestCase((byte)0xCC, 2, 0x0002u, 0x0002u, 0x0004u, 0x0u)]
        [TestCase((byte)0xCC, 2, 0xFFFEu, 0x0003u, 0xFFF8u, 0x80u)]
        [TestCase((byte)0xCC, 2, 0x0002u, 0xFFFEu, 0x0000u, 0x20u)]
        [TestCase((byte)0xCC, 2, 0x0001u, 0xFFFEu, 0x0001u, 0x0u)]
        [TestCase((byte)0xCC, 2, 0x0001u, 0x0000u, 0x0001u, 0x0u)]
        [TestCase((byte)0xCC, 2, 0x0000u, 0x0001u, 0x0000u, 0x20u)]
        [TestCase((byte)0xCC, 2, 0x0000u, 0xFFFEu, 0x0000u, 0x10020u)]
        [TestCase((byte)0xCC, 2, 0x0002u, 0x0010u, 0x7FFFu, 0x200u)]
        [TestCase((byte)0xD0, 4, 0x00000002u, 0x00000002u, 0x00000004u, 0x0u)]
        [TestCase((byte)0xD0, 4, 0xFFFFFFFEu, 0x00000003u, 0xFFFFFFF8u, 0x80u)]
        [TestCase((byte)0xD0, 4, 0x00000002u, 0xFFFFFFFEu, 0x00000000u, 0x20u)]
        [TestCase((byte)0xD0, 4, 0x00000001u, 0xFFFFFFFEu, 0x00000001u, 0x0u)]
        [TestCase((byte)0xD0, 4, 0x00000001u, 0x00000000u, 0x00000001u, 0x0u)]
        [TestCase((byte)0xD0, 4, 0x00000000u, 0x00000001u, 0x00000000u, 0x20u)]
        [TestCase((byte)0xD0, 4, 0x00000000u, 0xFFFFFFFEu, 0x00000000u, 0x10020u)]
        [TestCase((byte)0xD0, 4, 0x00000002u, 0x00000020u, 0x7FFFFFFFu, 0x200u)]
        public void IntegerPower(byte second, int size, uint number, uint power, uint result, uint status)
        {
            OracleState seed = new OracleState { B = Local };
            OracleState after = Run([0xFC, second, 0x42, 0x44], seed, [new OracleRunner.MemCell(Local + 8, (byte)size, number), new OracleRunner.MemCell(Local + 16, (byte)size, power)], out uint s1);
            uint mask = size == 4 ? 0xFFFFFFFFu : (1u << (8 * size)) - 1;
            Assert.That(((after.X[0] & mask).ToString("X"), (s1 & Looked).ToString("X")), Is.EqualTo((result.ToString("X"), status.ToString("X"))));
        }

        private static OracleState Run(byte[] code, OracleState seed, OracleRunner.MemCell[] operand, out uint status)
        {
            uint s1 = 0;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, operand, [], out _, microInspect: cpu => s1 = cpu.Regs.S1, budgetOverride: 1000);
            status = s1;
            return after;
        }
    }
}
