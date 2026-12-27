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
    /// Trace facility, Piece 3: the microword data watch counts EVERY hit in a total
    /// (<c>WatchHits</c>), even after the row cap, so a busy watched region never reads as "256
    /// writes, that is all". The ND-100 lane already does this (DiagMemWatchHits); this pins the
    /// same denominator on the ND-500 microword lane. See docs/TRACE-FACILITY-PLAN.md and memory
    /// record-all-not-the-last / diagnostic-rings-not-first-N-caps.
    /// </summary>
    [TestFixture]
    public sealed class MemAccessWatchTests
    {
        // A BY SMOVE that copies a 6-byte string to DstData (0x6100..0x6105) - the exact program and
        // seeds StringFamilyAuditTests.Smove_By_SystemSixBytes uses, so it is known to run and write.
        private const uint SrcDesc = 0x5800, DstDesc = 0x5810, SrcData = 0x6000, DstData = 0x6100;
        private const uint SystWord = 0x53595354, EmHalf = 0x454D;

        [Test]
        public void DataWatch_CountsEveryHit_InWatchHitsTotal()
        {
            byte[] code =
            {
                0xFD, 0x67,                            // BY SMOVE
                0xC4, 0x00, 0x00, 0x58, 0x00,          // absolute SrcDesc
                0xC4, 0x00, 0x00, 0x58, 0x10,          // absolute DstDesc
            };
            OracleState seed = new OracleState();
            seed.X[0] = 0;
            seed.X[1] = 0;

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SrcDesc, 4, 6),
                new OracleRunner.MemCell(SrcDesc + 4, 4, SrcData),
                new OracleRunner.MemCell(DstDesc, 4, 6),
                new OracleRunner.MemCell(DstDesc + 4, 4, DstData),
                new OracleRunner.MemCell(SrcData, 4, SystWord),
                new OracleRunner.MemCell(SrcData + 4, 2, EmHalf),
                new OracleRunner.MemCell(DstData, 4, 0),
                new OracleRunner.MemCell(DstData + 4, 2, 0),
            };

            int hits = -1;
            int rows = -1;
            OracleRunner.RunMicroOnly(
                code, seed, memSeed, null, out _, budgetOverride: 4000,
                microSetup: cpu =>
                {
                    // Arm the watch over the destination string range.
                    cpu.WatchLow = DstData;
                    cpu.WatchHigh = DstData + 5;
                },
                microInspect: cpu =>
                {
                    hits = cpu.WatchHits;
                    rows = cpu.WatchLog.Count;
                });

            // The SMOVE writes the destination range, so the watch must register hits, and the
            // stored-row count must not exceed the total (the denominator is >= what is shown).
            Assert.That(hits, Is.GreaterThan(0), "the SMOVE writes the watched range, so WatchHits must be > 0");
            Assert.That(rows, Is.LessThanOrEqualTo(hits), "stored rows must never exceed the counted total");
        }
    }
}
