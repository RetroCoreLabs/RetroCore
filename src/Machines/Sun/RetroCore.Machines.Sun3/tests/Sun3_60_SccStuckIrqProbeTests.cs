//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Probes the keyboard SCC chip-side state across the multi-user idle
    /// window to test the "stuck-CurrentIRQStatus" hypothesis. After multi-
    /// user transition, the chip's <c>CurrentIRQStatus</c> and the bitmask
    /// <c>InterruptPending</c> are sampled every ~10 000 instructions. If
    /// <c>CurrentIRQStatus</c> stays <c>true</c> for long stretches with no
    /// new <c>OnInterruptChanged</c> edges, the chip is locked-asserted
    /// (a pending bit was never cleared, typically <c>ChannelA_Tx</c> if
    /// the kernel didn't ack TX-empty via WR0 cmd 5). Outputs a TSV with
    /// the state timeline for human inspection.
    /// </summary>
    [TestFixture]
    public sealed class Sun3_60_SccStuckIrqProbeTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        private const long BootInstructions = 1_450_000_000L;
        private const long ProbeWindowInstructions = 100_000_000L;
        private const long SampleInterval = 10_000L;
        private const int BatchSize = 4096;

        [Test]
        public void Sun3_60_SccStuckIrqProbe()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);

            var scc = machine.SccKeyboard;
            long retired = 0;
            int chipRises = 0;
            int chipFalls = 0;

            RetroCore.Chips.Zilog.SCC.Z8530.Z8530InterruptChanged chipProbe = state =>
            {
                if (state) chipRises++; else chipFalls++;
            };
            scc.OnInterruptChanged += chipProbe;

            try
            {
                machine.Reset();
                // Boot up.
                while (retired < BootInstructions)
                {
                    int remaining = (int)(BootInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }

                int risesAtBootEnd = chipRises;
                int fallsAtBootEnd = chipFalls;

                // Probe window: sample chip state every SampleInterval instructions.
                string path = Path.Combine(TestContext.CurrentContext.TestDirectory,
                    "Sun3_Scc_StuckIrq_Probe.tsv");
                using var sw = new StreamWriter(path, append: false, Encoding.ASCII);
                sw.WriteLine("# Sun-3/60 SccKeyboard chip-state probe across multi-user idle window");
                sw.WriteLine($"# boot ended at instr {retired:N0}");
                sw.WriteLine($"# rises during boot: {risesAtBootEnd}, falls during boot: {fallsAtBootEnd}");
                sw.WriteLine($"# sample interval  : {SampleInterval:N0} instructions");
                sw.WriteLine($"# probe window     : {ProbeWindowInstructions:N0} instructions");
                sw.WriteLine("instr\tCurrentIRQ\tRR3.InterruptPending\trises_since_start\tfalls_since_start\tstuckCount");

                long probeEnd = retired + ProbeWindowInstructions;
                long nextSample = retired + SampleInterval;
                long stuckRuns = 0;       // how many samples in a row had CurrentIRQ=true
                long longestStuckRun = 0; // longest such streak
                long samplesWithCurIrq = 0;
                long totalSamples = 0;

                while (retired < probeEnd)
                {
                    int remaining = (int)(System.Math.Min(probeEnd, nextSample) - retired);
                    if (remaining > BatchSize) remaining = BatchSize;
                    long thisBatch = machine.Run(remaining);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;

                    if (retired >= nextSample)
                    {
                        bool cur = scc.HasPendingInterrupt;
                        byte pend = scc.DiagInterruptPendingByte;
                        long stuckCount = scc.DiagCheckIrqAlreadyAssertedCount;

                        sw.WriteLine($"{retired}\t{(cur ? 1 : 0)}\t0x{pend:X2}\t{chipRises}\t{chipFalls}\t{stuckCount}");

                        totalSamples++;
                        if (cur) { samplesWithCurIrq++; stuckRuns++; if (stuckRuns > longestStuckRun) longestStuckRun = stuckRuns; }
                        else stuckRuns = 0;

                        nextSample += SampleInterval;
                    }
                }

                TestContext.Out.WriteLine(
                    "=== SccKeyboard stuck-IRQ probe ===\n"
                  + $"  total samples              : {totalSamples:N0}\n"
                  + $"  samples with CurrentIRQ=1  : {samplesWithCurIrq:N0} ({(totalSamples > 0 ? (100.0 * samplesWithCurIrq / totalSamples).ToString("F1") : "0")}%)\n"
                  + $"  longest stuck-asserted run : {longestStuckRun:N0} consecutive samples\n"
                  + $"  chip rises during probe    : {chipRises - risesAtBootEnd:N0}\n"
                  + $"  chip falls during probe    : {chipFalls - fallsAtBootEnd:N0}\n"
                  + $"  DiagCheckIrqAlreadyAsserted: {scc.DiagCheckIrqAlreadyAssertedCount:N0} (calls that did not fire edge)\n"
                  + $"  Trace at: {path}");
            }
            finally
            {
                scc.OnInterruptChanged -= chipProbe;
            }

            Assert.Pass("Stuck-IRQ probe complete.");
        }
    }
}
