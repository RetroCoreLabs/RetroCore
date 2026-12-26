//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Captures a runtime trace of every Sun3SIBoard register access
    /// during a SunOS 4.1.1 boot, saved to a sibling .tsv file. The trace
    /// is the input artifact for diagnosing the disk-corruption / poll-
    /// stall bug -- without it, every hypothesis is speculation. Skips
    /// when the disk image is absent.
    /// </summary>
    /// <remarks>
    /// Trace format: TSV with columns instr, dir, offset, value. Captures
    /// the last <see cref="RingCapacity"/> non-NCR5380-register accesses
    /// (skipping offsets 0..7 because NCR5380 register polling is high-
    /// frequency noise that drowns out the meaningful SI-board CSR / UDC
    /// / FIFO writes). Adjust the filter when investigating NCR-internal
    /// timing.
    /// </remarks>
    [TestFixture]
    public sealed class Sun3_60_ScsiRegisterTraceTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        /// <summary>Cap CPU drive at ~30 s sim time.</summary>
        private const long MaxInstructions = 1_500_000_000L;
        private const int BatchSize = 4096;
        /// <summary>Ring buffer capacity. 1M entries * ~40 bytes = ~40 MB. The
        /// sample run from commit 172e3725d captured 345 K events over 1.5 B
        /// instructions; 1 M cap easily fits the whole boot so we see the
        /// transition INTO the stall (not just the stall steady state).</summary>
        private const int RingCapacity = 1048576;

        private readonly struct RegEvent
        {
            public readonly long Instr;
            public readonly int Offset;
            public readonly byte Value;
            public readonly bool IsWrite;
            public RegEvent(long i, int o, byte v, bool w)
            {
                Instr = i; Offset = o; Value = v; IsWrite = w;
            }
        }

        [Test]
        public void Sun3_60_ScsiRegisterTrace_DuringSunosBoot()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);

            RegEvent[] ring = new RegEvent[RingCapacity];
            int ringHead = 0;
            long ringTotal = 0;
            long retired = 0;
            int writes = 0;
            int reads = 0;

            RetroCore.Chips.Sun.SCSI.Sun3SIBoard.Sun3SIBoardRegisterTrace probe =
                (offset, value, isWrite) =>
                {
                    // Filter: skip NCR5380 register window (0..7). Those
                    // polling reads are extremely noisy during DMA waits
                    // and drown out the SI-board CSR / UDC / FIFO writes
                    // we actually care about. Adjust this filter when
                    // chasing NCR-internal timing bugs.
                    if (offset < 8) return;
                    ring[ringHead] = new RegEvent(retired, offset, value, isWrite);
                    ringHead = (ringHead + 1) % RingCapacity;
                    ringTotal++;
                    if (isWrite) writes++; else reads++;
                };

            machine.Scsi.OnRegisterAccess += probe;
            try
            {
                machine.Reset();
                while (retired < MaxInstructions)
                {
                    int remaining = (int)(MaxInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }
            }
            finally
            {
                machine.Scsi.OnRegisterAccess -= probe;
            }

            // ── Write trace TSV ──
            string tsvPath = Path.Combine(TestContext.CurrentContext.TestDirectory,
                "Sun3_SCSI_RegisterTrace.tsv");
            using (StreamWriter sw = new StreamWriter(tsvPath, append: false, Encoding.ASCII))
            {
                sw.WriteLine("# Sun-3/60 + SunOS 4.1.1 SCSI register trace");
                sw.WriteLine("# total accesses    : " + ringTotal.ToString("N0"));
                sw.WriteLine("# captured          : " + System.Math.Min(ringTotal, RingCapacity));
                sw.WriteLine("# writes / reads    : " + writes + " / " + reads);
                sw.WriteLine("# instructions      : " + retired.ToString("N0"));
                sw.WriteLine("# filter            : offsets >= 0x08 (SI board CSR / UDC / FIFO / DMA registers)");
                sw.WriteLine("instr\tdir\toffset\tvalue");

                int n = (int)System.Math.Min(ringTotal, RingCapacity);
                int start = ringTotal < RingCapacity ? 0 : ringHead;
                for (int i = 0; i < n; i++)
                {
                    int idx = (start + i) % RingCapacity;
                    RegEvent e = ring[idx];
                    sw.WriteLine(e.Instr.ToString() + "\t"
                        + (e.IsWrite ? "W" : "R") + "\t0x"
                        + e.Offset.ToString("X2") + "\t0x"
                        + e.Value.ToString("X2"));
                }
            }

            TestContext.Out.WriteLine(
                "Sun-3/60 SCSI register trace captured -- " + ringTotal.ToString("N0")
                + " events (filtered to offsets >= 0x08), writes=" + writes
                + " reads=" + reads + ", retired=" + retired.ToString("N0")
                + " instructions.\nTrace written to: " + tsvPath);

            Assert.Pass("Trace capture complete. Compare " + tsvPath + " against legacy.");
        }
    }
}
