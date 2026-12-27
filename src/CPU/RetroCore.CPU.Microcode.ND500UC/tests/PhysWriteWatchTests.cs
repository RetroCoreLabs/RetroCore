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
    /// THE MICROWORD LANE'S PHYSICAL WRITE WATCH - does it actually fire?
    ///
    /// <para><b>Why this fixture exists at all.</b> An instrument that is armed and silent is
    /// worse than no instrument, because the silence reads as a measurement. That exact failure
    /// has now cost this project twice in one day: a register-write trace with three untraced
    /// write sites produced an empty section that was read as "no write happens" and COMMITTED,
    /// and a trace filter written in decimal against a listing written in OCTAL watched the wrong
    /// register and printed nothing. <c>RETROCORE_ND500_PHYSWATCH_ADDRS</c> is a third: it hooks
    /// the FUNCTIONAL lane's memory path only, so on a microword-lane run it arms and says
    /// nothing at all.</para>
    ///
    /// <para><b>So this watch is proved to have a caller before it is used for anything.</b>
    /// <c>ChannelWrite</c> stores through three separate paths - paging-off, translated, and the
    /// page-crossing byte loop - and the watch is called from all three. This runs a known
    /// writer and asserts rows come back, so a later silence means "nothing wrote it" rather
    /// than "nobody wired it up".</para>
    ///
    /// <para><b>The known writer</b> is <c>W1 SFILL B.100</c>, which fills 12 four-byte elements
    /// from <c>0x4000</c>. It is used because it was measured byte by byte on 2026-09-22 (see
    /// <c>FloatSfillBankProbeTests</c>) and is known to store, so a failure here is the watch's
    /// fault and not the instruction's.</para>
    /// </summary>
    [TestFixture]
    public sealed class PhysWriteWatchTests
    {
        private const uint Base = 0x2000;
        private const uint Desc = Base + 100;
        private const uint Data = 0x4000;

        /// <summary><c>W1 SFILL B.100</c> = <c>FD 88 59</c>.</summary>
        private static readonly byte[] W1Sfill = { 0xFD, 0x88, 0x59 };

        private static OracleRunner.MemCell[] Descriptor()
        {
            return new[]
            {
                new OracleRunner.MemCell(Desc, 4, 0x0000000Cu),   // 12 elements
                new OracleRunner.MemCell(Desc + 4, 4, Data),      // base address
            };
        }

        [Test]
        public void The_physical_write_watch_records_a_known_writer()
        {
            // The watch is armed from ND500UC_PHYSWATCH at class load. A test arms it directly
            // instead, so the fixture needs no environment and cannot be affected by one.
            CpuND500UC.PhysWatchAddrs.Clear();
            CpuND500UC.PhysWatchAddrs.Add(Data + 4);      // inside the filled range, not its start
            uint savedSpan = CpuND500UC.PhysWatchSpan;
            CpuND500UC.PhysWatchSpan = 0;

            int hits = 0;
            var rows = new System.Collections.Generic.List<string>();
            try
            {
                var seed = new OracleState { B = Base };
                seed.X[0] = 0x3F800000;
                OracleRunner.RunMicroOnly(W1Sfill, seed, Descriptor(), null, out _,
                    microCompletions: 1, budgetOverride: 8192,
                    microInspect: cpu =>
                    {
                        hits = cpu.PhysWatchHits;
                        rows.AddRange(cpu.PhysWatchLog);
                    });
            }
            finally
            {
                CpuND500UC.PhysWatchAddrs.Clear();
                CpuND500UC.PhysWatchSpan = savedSpan;
            }

            TestContext.Out.WriteLine($"physical writes hitting 0x{Data + 4:X8}: {hits}");
            for (int i = 0; i < rows.Count && i < 6; i++)
            {
                TestContext.Out.WriteLine("  " + rows[i]);
            }

            Assert.That(hits, Is.GreaterThan(0),
                "the physical write watch recorded NOTHING for an instruction that is measured to "
                + "store 48 bytes over this address - the watch is not wired to the store path it "
                + "needs to be on");
            Assert.That(rows.Count, Is.GreaterThan(0), "hits counted but no rows kept");
            Assert.That(rows[0], Does.Contain("PHYS=0x00004004"),
                "the row should name the physical address that was hit");
        }

        /// <summary>
        /// A watched byte inside a WIDER store still counts. <c>W1 SFILL</c> stores four bytes at
        /// a time, so watching <c>0x4006</c> - a byte in the middle of the second element's
        /// four-byte store, never the address of a store itself - only produces a hit if the
        /// watch tests the RANGE a write covers rather than just its start address. Testing the
        /// start address alone is the obvious way to write this and it misses exactly the case
        /// the watch is for: a single byte written as part of a word.
        /// </summary>
        [Test]
        public void A_byte_inside_a_wider_store_counts_as_a_hit()
        {
            CpuND500UC.PhysWatchAddrs.Clear();
            CpuND500UC.PhysWatchAddrs.Add(Data + 6);      // mid-word, never a store's own address
            uint savedSpan = CpuND500UC.PhysWatchSpan;
            CpuND500UC.PhysWatchSpan = 0;

            int hits = 0;
            try
            {
                var seed = new OracleState { B = Base };
                seed.X[0] = 0x3F800000;
                OracleRunner.RunMicroOnly(W1Sfill, seed, Descriptor(), null, out _,
                    microCompletions: 1, budgetOverride: 8192,
                    microInspect: cpu => hits = cpu.PhysWatchHits);
            }
            finally
            {
                CpuND500UC.PhysWatchAddrs.Clear();
                CpuND500UC.PhysWatchSpan = savedSpan;
            }

            TestContext.Out.WriteLine($"physical writes covering mid-word 0x{Data + 6:X8}: {hits}");
            Assert.That(hits, Is.GreaterThan(0),
                "a watched byte that falls INSIDE a four-byte store was not recorded - the watch "
                + "is testing the store's start address instead of the range it covers");
        }
    }
}
