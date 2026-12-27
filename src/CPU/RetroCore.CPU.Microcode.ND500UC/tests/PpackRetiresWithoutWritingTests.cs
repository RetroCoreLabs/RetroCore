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
    /// PPACK RETIRES AND WRITES NOTHING - a tripwire for the most misleading shape of gap.
    ///
    /// <para><b>Why this is worth pinning.</b> When the packed-BCD corpus was regenerated on
    /// 2026-09-22 with readable descriptors, nine of the ten families started reporting
    /// <c>notfound</c>: the engine parks at <c>CS 7355B</c> and the sweep says so. That is the
    /// honest failure - it names itself. PPACK and PPACKR are the exception. They RETIRE, cleanly,
    /// having done no work at all: the sweep reports
    /// <c>m[21F6]=84!=00 m[21F7]=9C!=0C</c>, which is the seeded destination still sitting there
    /// untouched.</para>
    ///
    /// <para><b>A parked instruction is a question; a silently retired one is a wrong answer.</b>
    /// Nine families announce that the BCD unit is missing. These two look like a completed
    /// instruction that merely disagrees about a couple of bytes, which is exactly the reading
    /// that would send someone hunting a rounding or sign bug in a unit that is not modeled.</para>
    ///
    /// <para><b>The suspected cause is already recorded, and is NOT re-derived here:</b> the
    /// sweep's own ratchet note says "the packed rows never deliver the descriptor word to the
    /// DATA latch (ADJ-A3 1.2, engine gap A)". A descriptor that arrives as zero gives a
    /// zero-length conversion loop, which would retire having moved nothing. This fixture does not
    /// claim that is the cause - it measures the SYMPTOM so the symptom cannot be mistaken for a
    /// near miss, and so that whoever fixes gap A sees this turn green.</para>
    /// </summary>
    [TestFixture]
    public sealed class PpackRetiresWithoutWritingTests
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
        /// Runs PPACK alone on the microword lane and reports the destination bytes and the
        /// engine's own memory-write counter. The counter is the load-bearing measurement: it
        /// distinguishes "wrote the wrong thing" from "wrote nothing", which the destination bytes
        /// alone cannot, because a correct-looking zero and an untouched zero are the same bytes.
        /// </summary>
        [Test]
        public void Ppack_retires_but_performs_no_memory_write()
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

            TestContext.Out.WriteLine(
                $"PPACK B.100, B.200 with source ASCII \"84Q\" (-848):");
            TestContext.Out.WriteLine(
                $"  destination = {vals[0]:X2} {vals[1]:X2} {vals[2]:X2} {vals[3]:X2}"
                + "   (the functional lane produces 00 00 84 8D)");
            TestContext.Out.WriteLine(
                $"  P = 0x{after.P:X8} - the instruction RETIRED, it did not park like the other "
                + "nine packed families");
            TestContext.Out.WriteLine(
                $"  memory writes during the instruction = {writesAfter - writesBefore}");

            // The tripwire. If gap A is fixed and the descriptor reaches the DATA latch, this
            // starts failing and whoever did it gets told that the family is alive - which is the
            // only way a silent no-op ever announces that it stopped being one.
            Assert.That(writesAfter - writesBefore, Is.Zero,
                "PPACK is expected to perform NO memory write on this lane today - it retires "
                + "without doing the conversion. A non-zero count means the packed path started "
                + "working: re-check the destination bytes and retire this fixture.");
            Assert.That(vals[3], Is.EqualTo(0x0Cu),
                "the destination still holds its seeded sign nibble, untouched");
        }
    }
}
