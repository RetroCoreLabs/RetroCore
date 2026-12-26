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
    /// Targeted trace of the Sun3 SI board CSR + NCR5380 register accesses
    /// during the multi-user hang (PC observed bouncing between
    /// <c>si_intr_handler</c> at 0xE08F8A8..0xE08F8FB and
    /// <c>kernel_DELAY_loop_entry</c> at 0xE0D22EC..0xE0D2326). Unlike the
    /// earlier <c>Sun3_60_ScsiRegisterTraceTests</c>, this one DOES NOT
    /// filter NCR5380 polling -- that polling is exactly what we need to
    /// see to identify which SCSI condition the kernel waits on.
    /// </summary>
    /// <remarks>
    /// Outputs three artefacts next to the test binary:
    ///   * <c>Sun3_Hang_CSR.tsv</c>           -- raw event ring (1M tail)
    ///   * <c>Sun3_Hang_CSR_UniqueWrites.tsv</c> -- distinct (offset, value) writes with counts
    ///   * <c>Sun3_Hang_CSR_UniqueReads.tsv</c>  -- distinct (offset, value) reads with counts
    /// The unique-value summaries reveal the exact bit pattern the kernel
    /// is reading/writing during the hang, which we can match against
    /// either the TME-derived layout (what our chip implements) or the
    /// NetBSD <c>sireg.h</c> layout to decide which is correct.
    /// </remarks>
    [TestFixture]
    public sealed class Sun3_60_ScsiHangCsrTraceTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        private const long MaxInstructions = 1_500_000_000L;
        private const int BatchSize = 4096;
        private const int RingCapacity = 1 << 20;

        private readonly struct RegEvent
        {
            public readonly long Instr;
            public readonly int Offset;
            public readonly byte Value;
            public readonly bool IsWrite;
            public RegEvent(long i, int o, byte v, bool w)
            { Instr = i; Offset = o; Value = v; IsWrite = w; }
        }

        [Test]
        public void Sun3_60_ScsiHang_FullCsrTrace()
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

            // Unique-value summaries: key = (offset << 8) | value, value = count.
            // Separate maps for reads vs writes so we can see what the kernel
            // PUTS vs what our chip RETURNS.
            Dictionary<int, long> uniqueReads = new Dictionary<int, long>(256);
            Dictionary<int, long> uniqueWrites = new Dictionary<int, long>(256);

            // Per-offset access counts (proxy for "what is the kernel polling
            // hardest"). Big counts on a particular offset = that's where the
            // hang spin loop reads.
            long[] offsetReadCount = new long[64];
            long[] offsetWriteCount = new long[64];

            RetroCore.Chips.Sun.SCSI.Sun3SIBoard.Sun3SIBoardRegisterTrace probe =
                (offset, value, isWrite) =>
                {
                    ring[ringHead] = new RegEvent(retired, offset, value, isWrite);
                    ringHead = (ringHead + 1) % RingCapacity;
                    ringTotal++;

                    int key = (offset << 8) | value;
                    if (isWrite)
                    {
                        uniqueWrites.TryGetValue(key, out long c);
                        uniqueWrites[key] = c + 1;
                        if (offset >= 0 && offset < 64) offsetWriteCount[offset]++;
                    }
                    else
                    {
                        uniqueReads.TryGetValue(key, out long c);
                        uniqueReads[key] = c + 1;
                        if (offset >= 0 && offset < 64) offsetReadCount[offset]++;
                    }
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

            string dir = TestContext.CurrentContext.TestDirectory;
            string ringPath = Path.Combine(dir, "Sun3_Hang_CSR.tsv");
            string writesPath = Path.Combine(dir, "Sun3_Hang_CSR_UniqueWrites.tsv");
            string readsPath = Path.Combine(dir, "Sun3_Hang_CSR_UniqueReads.tsv");

            // ── Raw ring (tail of trace -- contains the hang loop) ──
            using (StreamWriter sw = new StreamWriter(ringPath, append: false, Encoding.ASCII))
            {
                sw.WriteLine("# Sun-3/60 SCSI hang full register trace (NO FILTER)");
                sw.WriteLine($"# total accesses : {ringTotal:N0}");
                sw.WriteLine($"# captured (tail): {System.Math.Min(ringTotal, RingCapacity):N0}");
                sw.WriteLine($"# instructions   : {retired:N0}");
                sw.WriteLine("instr\tdir\toffset\tvalue");
                int n = (int)System.Math.Min(ringTotal, RingCapacity);
                int start = ringTotal < RingCapacity ? 0 : ringHead;
                for (int i = 0; i < n; i++)
                {
                    int idx = (start + i) % RingCapacity;
                    RegEvent e = ring[idx];
                    sw.WriteLine($"{e.Instr}\t{(e.IsWrite ? "W" : "R")}\t0x{e.Offset:X2}\t0x{e.Value:X2}");
                }
            }

            // ── Unique writes (what the kernel TELLS the chip to do) ──
            using (StreamWriter sw = new StreamWriter(writesPath, append: false, Encoding.ASCII))
            {
                sw.WriteLine("# Distinct (offset, value) writes by kernel");
                sw.WriteLine($"# total writes : {SumValues(uniqueWrites):N0} across {uniqueWrites.Count} unique pairs");
                sw.WriteLine("offset\tvalue\tcount");
                List<KeyValuePair<int, long>> rows = new List<KeyValuePair<int, long>>(uniqueWrites);
                rows.Sort((a, b) => b.Value.CompareTo(a.Value));
                for (int i = 0; i < rows.Count; i++)
                {
                    int off = (rows[i].Key >> 8) & 0xFF;
                    int val = rows[i].Key & 0xFF;
                    sw.WriteLine($"0x{off:X2}\t0x{val:X2}\t{rows[i].Value:N0}");
                }
            }

            // ── Unique reads (what the chip REPORTS to the kernel) ──
            using (StreamWriter sw = new StreamWriter(readsPath, append: false, Encoding.ASCII))
            {
                sw.WriteLine("# Distinct (offset, value) reads observed by kernel");
                sw.WriteLine($"# total reads  : {SumValues(uniqueReads):N0} across {uniqueReads.Count} unique pairs");
                sw.WriteLine("offset\tvalue\tcount");
                List<KeyValuePair<int, long>> rows = new List<KeyValuePair<int, long>>(uniqueReads);
                rows.Sort((a, b) => b.Value.CompareTo(a.Value));
                for (int i = 0; i < rows.Count; i++)
                {
                    int off = (rows[i].Key >> 8) & 0xFF;
                    int val = rows[i].Key & 0xFF;
                    sw.WriteLine($"0x{off:X2}\t0x{val:X2}\t{rows[i].Value:N0}");
                }
            }

            // Per-offset summary for the console (helps narrow which offset is
            // the hang spin loop without opening the TSV).
            StringBuilder perOffset = new StringBuilder(512);
            perOffset.AppendLine("=== Per-offset access counts (top 12 by total) ===");
            List<(int off, long reads, long writes, long total)> hot =
                new List<(int, long, long, long)>(32);
            for (int i = 0; i < 64; i++)
            {
                long r = offsetReadCount[i], w = offsetWriteCount[i];
                if (r + w > 0) hot.Add((i, r, w, r + w));
            }
            hot.Sort((a, b) => b.total.CompareTo(a.total));
            int top = hot.Count < 12 ? hot.Count : 12;
            perOffset.AppendLine("offset  reads        writes       total");
            for (int i = 0; i < top; i++)
            {
                var h = hot[i];
                perOffset.AppendLine($"0x{h.off:X2}    {h.reads,12:N0} {h.writes,12:N0} {h.total,12:N0}");
            }

            // SER-IRQ diagnostic: read NCR5380SCSI counter fields via reflection
            // to avoid compile-time symbol resolution against a possibly-stale DLL.
            int serFireCount = -1;
            string serFirstCtrl = "?", serFirstTcmd = "?", serFirstSer = "?";
            string serLastCtrl = "?", serLastTcmd = "?", serLastSer = "?";
            try
            {
                var siType = machine.Scsi.GetType();
                var ncrField = siType.GetField("_ncr",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                object? ncr = ncrField?.GetValue(machine.Scsi);
                if (ncr != null)
                {
                    var ncrType = ncr.GetType();
                    object? cnt = ncrType.GetField("SerIrqFireCount")?.GetValue(ncr);
                    if (cnt is int ci) serFireCount = ci;
                    object? fc = ncrType.GetField("SerIrqFireFirstCtrl")?.GetValue(ncr); if (fc is int ifc) serFirstCtrl = $"0x{ifc:X2}";
                    object? ft = ncrType.GetField("SerIrqFireFirstTcmd")?.GetValue(ncr); if (ft is int ift) serFirstTcmd = $"0x{ift:X2}";
                    object? fs = ncrType.GetField("SerIrqFireFirstSer")?.GetValue(ncr); if (fs is byte bfs) serFirstSer = $"0x{bfs:X2}";
                    object? lc = ncrType.GetField("SerIrqFireLastCtrl")?.GetValue(ncr); if (lc is int ilc) serLastCtrl = $"0x{ilc:X2}";
                    object? lt = ncrType.GetField("SerIrqFireLastTcmd")?.GetValue(ncr); if (lt is int ilt) serLastTcmd = $"0x{ilt:X2}";
                    object? ls = ncrType.GetField("SerIrqFireLastSer")?.GetValue(ncr); if (ls is byte bls) serLastSer = $"0x{bls:X2}";
                }
            }
            catch { }
            string serDiag = serFireCount < 0
                ? "  (counter fields not found via reflection — DLL may be stale)\n"
                : $"  SerIrqFireCount      : {serFireCount:N0}\n"
                  + $"  First fire ctrl/tcmd : {serFirstCtrl}/{serFirstTcmd}  ser={serFirstSer}\n"
                  + $"  Last fire ctrl/tcmd  : {serLastCtrl}/{serLastTcmd}  ser={serLastSer}\n";

            TestContext.Out.WriteLine(
                $"=== SER-IRQ diagnostic ===\n{serDiag}"
                + $"Sun-3/60 SCSI HANG full CSR trace -- {ringTotal:N0} events, "
                + $"retired={retired:N0}, halted={machine.M68K.State.HaltedFlag}\n"
                + $"Ring:    {ringPath}\n"
                + $"Writes:  {writesPath}\n"
                + $"Reads:   {readsPath}\n"
                + perOffset.ToString());

            Assert.Pass("Full CSR trace captured -- inspect TSVs for hang diagnosis.");
        }

        private static long SumValues(Dictionary<int, long> d)
        {
            long s = 0;
            foreach (KeyValuePair<int, long> kv in d) s += kv.Value;
            return s;
        }
    }
}
