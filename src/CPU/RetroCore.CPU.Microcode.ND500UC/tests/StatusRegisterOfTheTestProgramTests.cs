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
    /// What the status register gives back after a number is written to it, with the results that Norsk Data expects of the machine: the module LOADWORD of the test
    /// program DESMODUR, version 88.02.01.
    /// </summary>
    /// <remarks>
    /// The program writes a number with ST1 := and reads the register twice with ST1 =:. Its table for the ND-500/I and the ND-500/II keeps bits 5 to 16 and 22 to 29
    /// of the number; when the two reads store to memory, the second read has bits 22 to 24 off. The table for the ND-5000 has bits 22 to 24 off in every read.
    /// </remarks>
    [TestFixture]
    public sealed class StatusRegisterOfTheTestProgramTests
    {
        private const uint Local = 0x6000;

        /// <summary>
        /// ST1 := a number, then ST1 =: twice.
        /// </summary>
        /// <param name="number">
        /// The number written.
        /// </param>
        /// <param name="fromMemory">
        /// The number comes from memory; from R4 otherwise.
        /// </param>
        /// <param name="toMemory">
        /// The two reads store to memory; to R1 and R2 otherwise.
        /// </param>
        /// <param name="first">
        /// The first read in the table.
        /// </param>
        /// <param name="second">
        /// The second read in the table.
        /// </param>
        [TestCase(0x7FFFFFFFu, true, true, 0x3FC1FFE0u, 0x3E01FFE0u)]
        [TestCase(0x7FFFFFFFu, true, false, 0x3FC1FFE0u, 0x3FC1FFE0u)]
        [TestCase(0x7FFFFFFFu, false, true, 0x3FC1FFE0u, 0x3E01FFE0u)]
        [TestCase(0x7FFFFFFFu, false, false, 0x3FC1FFE0u, 0x3FC1FFE0u)]
        [TestCase(0xAAAAAAAAu, true, true, 0x2A80AAA0u, 0x2A00AAA0u)]
        [TestCase(0xAAAAAAAAu, true, false, 0x2A80AAA0u, 0x2A80AAA0u)]
        [TestCase(0xAAAAAAAAu, false, true, 0x2A80AAA0u, 0x2A00AAA0u)]
        [TestCase(0xAAAAAAAAu, false, false, 0x2A80AAA0u, 0x2A80AAA0u)]
        [TestCase(0x55555555u, true, true, 0x15415540u, 0x14015540u)]
        [TestCase(0x55555555u, true, false, 0x15415540u, 0x15415540u)]
        [TestCase(0x55555555u, false, true, 0x15415540u, 0x14015540u)]
        [TestCase(0x55555555u, false, false, 0x15415540u, 0x15415540u)]
        public void WrittenThenReadTwice(uint number, bool fromMemory, bool toMemory, uint first, uint second)
        {
            OracleState seed = new OracleState { B = Local };
            seed.X[3] = number;
            byte load = fromMemory ? (byte)0x42 : (byte)0xD3;               // B.8 or R4
            byte one = toMemory ? (byte)0x44 : (byte)0xD0;                  // B.16 or R1
            byte two = toMemory ? (byte)0x45 : (byte)0xD1;                  // B.20 or R2
            byte[] code = [0xFD, 0xB9, load, 0xFD, 0xC3, one, 0xFD, 0xC3, two];
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(Local + 16, 4, 0), new OracleRunner.MemCell(Local + 20, 4, 0)];
            OracleState after = OracleRunner.RunMicroOnly(code, seed, [new OracleRunner.MemCell(Local + 8, 4, number)], check, out uint[] stored, microCompletions: 3, budgetOverride: 1000);
            uint gotFirst = toMemory ? stored[0] : after.X[0];
            uint gotSecond = toMemory ? stored[1] : after.X[1];
            Assert.That((gotFirst.ToString("X8"), gotSecond.ToString("X8")), Is.EqualTo((first.ToString("X8"), second.ToString("X8"))));
        }
    }
}
