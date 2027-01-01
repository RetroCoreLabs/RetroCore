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
    /// PPACK with the operands of a recorded case, and the count of what it writes to the memory.
    /// </summary>
    /// <remarks>
    /// As long as the decimal unit was missing, this instruction ended as if all was well and wrote nothing. The bytes alone do not show that: a zero that was
    /// written and one that was never touched look the same.
    /// </remarks>
    [TestFixture]
    public sealed class PpackExampleTests
    {
        private const uint Base = 0x2000;
        private const uint SrcDesc = Base + 100;
        private const uint SrcData = Base + 400;
        private const uint DstDesc = Base + 200;
        private const uint DstData = Base + 500;

        /// <summary><c>PPACK B.100, B.200</c> - opcode 177265B = 0xFE 0xB5, then the two short
        /// local operand bytes, exactly the four bytes the corpus vector carries.</summary>
        private static readonly byte[] PpackProgram = { 0xFE, 0xB5, 0x59, 0x72 };

        /// <summary>
        /// Source ASCII "84Q" = -848 (embedded trailing overpunch, <c>0x51</c> = minus 8), and a
        /// packed destination pre-set to zero. Same shape the regenerated golden carries, where
        /// the functional lane produces <c>00 00 84 8D</c>.
        /// </summary>
        private static OracleRunner.MemCell[] Seed()
        {
            var cells = new List<OracleRunner.MemCell>
            {
                // Descriptors: FW in the low five bits (ND-05.009.4 §17.1), address in word 1.
                new OracleRunner.MemCell(SrcDesc, 4, 3u),          // ASCII, FW = 3 bytes
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 7u),          // packed, FW = 7 nibbles incl sign
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                // "84Q"
                new OracleRunner.MemCell(SrcData, 1, 0x38u),
                new OracleRunner.MemCell(SrcData + 1, 1, 0x34u),
                new OracleRunner.MemCell(SrcData + 2, 1, 0x51u),
                // destination = packed zero, sign nibble 0x0C in the last byte
                new OracleRunner.MemCell(DstData, 1, 0x00u),
                new OracleRunner.MemCell(DstData + 1, 1, 0x00u),
                new OracleRunner.MemCell(DstData + 2, 1, 0x00u),
                new OracleRunner.MemCell(DstData + 3, 1, 0x0Cu),
            };
            return cells.ToArray();
        }

        /// <summary>
        /// "84Q" is -848: 00 00 84 8D, written as one word.
        /// </summary>
        [Test]
        public void Ppack_WritesTheNumber()
        {
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(DstData, 1, 0),
                new OracleRunner.MemCell(DstData + 1, 1, 0),
                new OracleRunner.MemCell(DstData + 2, 1, 0),
                new OracleRunner.MemCell(DstData + 3, 1, 0),
            };

            long writesBefore = 0, writesAfter = 0;
            OracleState after = OracleRunner.RunMicroOnly(
                PpackProgram, new OracleState { B = Base }, Seed(), check, out uint[] vals,
                microCompletions: 1,
                microSetup: cpu => writesBefore = cpu.Regs.MemoryWrites,
                microInspect: cpu => writesAfter = cpu.Regs.MemoryWrites,
                budgetOverride: 4096);

            Assert.That((vals[0], vals[1], vals[2], vals[3]), Is.EqualTo((0x00u, 0x00u, 0x84u, 0x8Du)));
            Assert.That(writesAfter - writesBefore, Is.EqualTo(1));
            Assert.That((after.P, after.Sgn, after.Zro), Is.EqualTo((OracleRunner.Program + 4, 1, 0)));
        }
    }
}
