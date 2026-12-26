//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Throughput baseline for the full Sun-4m machine boot — CPU +
    /// SRMMU + scheduled chips + framebuffer paint. Distinct from the
    /// raw <c>CPU.SPARC</c> perf gate which only measures the
    /// instruction-dispatch loop in isolation; this one measures what
    /// users actually experience because it walks the same bus / MMU /
    /// scheduler chain the demo runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Records each run into
    /// <c>RetroCore.Machines.Sun4m/perf/perf-history.jsonl</c>
    /// via <see cref="PerfHarness.RunAndRecord"/>. The harness compares
    /// the current run to the machine-local median of the last 10
    /// matching entries (filtered by <c>processorId</c> + benchmark name)
    /// and flags regressions. Need ≥3 prior samples for the comparison
    /// to be meaningful; the first three runs report
    /// <see cref="PerfOutcome.InsufficientHistory"/> and just record.
    /// </para>
    /// <para>
    /// Hard-floor assertion: must sustain at least 1 M instr/sec end-to-end.
    /// The current observed throughput is ~5 MHz with no TLB and ~22 MHz
    /// with the (parked) TLB; both are well above the 1 M floor. If the
    /// floor fires, something fundamental has regressed.
    /// </para>
    /// <para>
    /// Falls <see cref="Assert.Inconclusive"/> when no PROM image is
    /// present — perf comparisons against a 0xFF placeholder PROM are
    /// meaningless (CPU traps immediately and the loop measures trap
    /// overhead).
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("Performance")]
    public class Sun4mPerfTests
    {
        /// <summary>
        /// Throughput baseline: how fast we boot OpenBIOS from PROM
        /// through the full SRMMU + scheduler + chip stack. The number
        /// to optimise.
        /// </summary>
        [Test]
        public void SS5_BootThroughput_FullStack_RecordsHistory()
        {
            string romsRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Sun4m");
            if (!Directory.Exists(Path.Combine(romsRoot, "Roms")))
            {
                Assert.Inconclusive($"PROM not in {romsRoot}\\Roms. Put the openbios-sparc32 image there.");
                return;
            }

            // OpenBIOS by NAME, so the throughput history keeps measuring the same boot. With the
            // real Sun PROM (ss5.bin) in the Roms folder FromRomDirectory would load that instead.
            string loadedPath = Path.Combine(romsRoot, "Roms", "openbios-sparc32");
            if (!File.Exists(loadedPath))
            {
                Assert.Inconclusive($"OpenBIOS PROM not at {loadedPath}.");
                return;
            }
            Sun4mMachine machine = new Sun4mMachine("ss5", File.ReadAllBytes(loadedPath));
            // Opt into the SRMMU TLB for the perf measurement. Default
            // boot path runs with TLB off (correctness-safe) until the
            // 601 M-instr halt at PC 0x65E4 is rooted out.
            machine.Mmu.TlbEnabled = true;
            machine.Reset();

            // Resolve perf folder relative to the package root. TestContext's
            // current directory is bin/Release/net10.0; walk up to the
            // package root (where perf/ lives alongside src/ and tests/).
            string perfFolder = ResolvePerfFolder();

            // 100 M instructions is the middle ground: long enough for
            // OpenBIOS to walk through fw_cfg + SBus probe (~30 M instr)
            // so the SRMMU TLB warms up, short enough that a single run
            // costs <20 s wall-clock on a developer laptop. Each
            // SS5_BootThroughput run executes machine.Step() which
            // advances the CPU + scheduler in lock-step.
            const int InstructionCount = 100_000_000;

            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: "RetroCore.Machines.Sun4m",
                cpuLevel: "SS5",
                benchmarkName: "OpenBIOSBoot_FullStack",
                perfFolder: perfFolder,
                executeOne: () => machine.Step(),
                instructionCount: InstructionCount,
                warmupIterations: 0);   // boot starts at reset; no separate warmup

            double mips = outcome.Result.InstructionsPerSecond / 1_000_000.0;
            TestContext.Out.WriteLine($"[perf] Sun-4m SS5 boot throughput: {mips:F2} M instr/sec");
            TestContext.Out.WriteLine($"[perf]   {InstructionCount:N0} instructions in {outcome.Result.ElapsedMilliseconds:F1} ms");
            TestContext.Out.WriteLine($"[perf]   outcome: {outcome.Outcome}");
            if (outcome.MachineLocalMedian > 0)
            {
                double medianMips = outcome.MachineLocalMedian / 1_000_000.0;
                double pctDelta = 100.0 * (outcome.Result.InstructionsPerSecond - outcome.MachineLocalMedian) / outcome.MachineLocalMedian;
                TestContext.Out.WriteLine($"[perf]   median-of-history (this CPU): {medianMips:F2} M instr/sec ({pctDelta:+0.0;-0.0}% delta)");
            }
            else
            {
                TestContext.Out.WriteLine($"[perf]   no prior history yet (recording baseline)");
            }

            // Hard floor — anything below this means the boot path is
            // catastrophically slow and the user can't be expected to
            // wait through it.
            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(1_000_000.0),
                "Sun-4m boot must sustain > 1 M instr/sec. Below this the demo is unusable.");

            // Soft regression flag — report-only via TestContext, doesn't fail.
            // Perf gates that fail CI are too noisy; the history-jsonl trend
            // is the right signal.
            if (outcome.Outcome == PerfOutcome.Regression)
            {
                TestContext.Out.WriteLine($"[perf] WARN: regression vs machine-local median ({mips:F2} < ~{outcome.MachineLocalMedian / 1_000_000.0:F2}).");
            }
        }

        /// <summary>
        /// SRMMU TLB hit-rate diagnostic. Boots OpenBIOS for a fixed
        /// budget then reads the TLB counters out of the SRMMU
        /// instance. A healthy TLB hits over 95 % of translations on
        /// steady-state code paths; if the hit rate drops, either the
        /// OS is over-flushing (find which path issues the flush and
        /// reduce its scope) or the TLB is too small for the working
        /// set (widen <c>TlbBits</c> or go associative).
        /// </summary>
        [Test]
        public void SS5_TlbHitRate_AbovePercentThreshold()
        {
            string romsRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "Sun4m");
            if (!Directory.Exists(Path.Combine(romsRoot, "Roms")))
            {
                Assert.Inconclusive($"PROM not in {romsRoot}\\Roms.");
                return;
            }

            // OpenBIOS by NAME, so the throughput history keeps measuring the same boot. With the
            // real Sun PROM (ss5.bin) in the Roms folder FromRomDirectory would load that instead.
            string loadedPath = Path.Combine(romsRoot, "Roms", "openbios-sparc32");
            if (!File.Exists(loadedPath))
            {
                Assert.Inconclusive($"OpenBIOS PROM not at {loadedPath}.");
                return;
            }
            Sun4mMachine machine = new Sun4mMachine("ss5", File.ReadAllBytes(loadedPath));
            machine.Mmu.TlbEnabled = true;
            machine.Reset();

            const int InstructionBudget = 50_000_000;
            for (int i = 0; i < InstructionBudget; i++)
            {
                if (machine.Sparc.State.HaltedFlag != 0) break;
                machine.Step();
            }

            long hits = machine.Mmu.TlbHits;
            long misses = machine.Mmu.TlbMisses;
            long flushes = machine.Mmu.TlbFlushes;
            long total = hits + misses;
            double hitPct = total > 0 ? 100.0 * hits / total : 0.0;

            TestContext.Out.WriteLine($"[tlb] hits={hits:N0} misses={misses:N0} flushes={flushes:N0}");
            TestContext.Out.WriteLine($"[tlb] hit rate: {hitPct:F2} % ({total:N0} translations total)");

            Assert.That(total, Is.GreaterThan(0),
                "TLB counters must move — if both hits and misses are 0 the MMU is never enabled or the TLB is bypassed.");
            // 80 % is a conservative threshold. Real workloads should
            // see 95+ %; the OpenBIOS boot path includes a lot of cold
            // first-touch pages which depress the rate. Tightening this
            // threshold later is the right way to lock in TLB-related
            // perf wins.
            Assert.That(hitPct, Is.GreaterThan(80.0),
                $"TLB hit rate is {hitPct:F1} %, below the 80 % floor. " +
                "Either the OS is over-flushing (find the offending ASI 0x03 write and reduce scope) " +
                "or the TLB is too small for the boot-time working set (widen TlbBits).");
        }

        // ── Helpers ─────────────────────────────────────────────────

        /// <summary>
        /// Walk from the test-runner's working dir up to the package
        /// root, then return <c>perf/</c> alongside <c>src/</c>.
        /// </summary>
        private static string ResolvePerfFolder()
        {
            string? dir = TestContext.CurrentContext.TestDirectory;
            while (dir != null)
            {
                string candidate = Path.Combine(dir, "..", "..", "..", "..");
                string normalised = Path.GetFullPath(candidate);
                if (File.Exists(Path.Combine(normalised, "src", "Sun4mMachine.cs")))
                {
                    return PerfRecorder.ResolvePerfFolder(normalised);
                }
                DirectoryInfo? parent = Directory.GetParent(dir);
                if (parent == null) break;
                dir = parent.FullName;
            }
            // Fallback: bin/.../perf relative to test dir.
            return Path.Combine(TestContext.CurrentContext.TestDirectory, "perf");
        }
    }
}
