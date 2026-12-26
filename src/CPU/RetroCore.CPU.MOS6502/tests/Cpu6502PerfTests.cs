//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Perf;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// Performance tests for the 6502 — matches the shape required by
    /// PACKAGE-STANDARD.md §7.1 (1M-instruction absolute-floor gate) and §7.2
    /// (eight-scenario debugger/tracer overhead matrix).
    ///
    /// <para>The §7.1 test fills 64 KB with <c>NOP</c> (<c>$EA</c>) and executes
    /// 1,000,000 instructions, gating on the machine-agnostic over 1M instr/sec
    /// floor. Any modern PC clears this threshold by an order of magnitude; the real
    /// machine-local median comparison lands once the shared <c>PerfHarness</c> is
    /// wired in. The §7.2 matrix mirrors the 8080 reference fixture — same eight
    /// scenarios, same reporting shape, adapted to the 6502 fetch / decode / execute
    /// path.</para>
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    public class Cpu6502PerfTests
    {
        private const string CpuPackage = "RetroCore.CPU.MOS6502";
        private const string CpuLevelName = "NMOS6502";
        private const int WarmupIterations = 200_000;
        private const int MeasureIterations = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        [Test]
        public void Perf_OneMillionNOPs_MeetsFloorAndRecordsHistory()
        {
            CpuMOS6502 cpu = BuildCpu();
            cpu.Reset();
            SetPcTo8000(cpu);

            string perfFolder = ResolvePerfFolder();
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: CpuPackage,
                cpuLevel: CpuLevelName,
                benchmarkName: "TightLoopNOP",
                perfFolder: perfFolder,
                executeOne: () => cpu.ExecuteOne(),
                instructionCount: MeasureIterations,
                warmupIterations: WarmupIterations);

            ReportOutcome("TightLoopNOP", outcome, perfFolder);

            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
                "6502 CPU must sustain at least 1M instr/sec — machine-agnostic floor.");
        }

        /// <summary>
        /// Resolve the <c>perf/</c> folder at the package root from the test
        /// bin directory — pkg/tests/bin/Config/net10.0 — four segments up.
        /// </summary>
        private static string ResolvePerfFolder()
        {
            string testDir = TestContext.CurrentContext.TestDirectory;
            string packageRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
            return PerfRecorder.ResolvePerfFolder(packageRoot);
        }

        private static void ReportOutcome(string benchmark, PerfRunOutcome outcome, string perfFolder)
        {
            string medianText = outcome.MachineLocalMedian > 0
                ? $"{outcome.MachineLocalMedian:N0} instr/sec on this processor"
                : "no processor-local history yet";
            TestContext.Out.WriteLine(
                $"[6502 perf] {benchmark}: {MeasureIterations:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = " +
                $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[6502 perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[6502 perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }

        // ── §7.2 overhead matrix (eight scenarios) ────────────────────────────

        [Test]
        public void Overhead_Baseline_NoDebugger_NoTracer()
        {
            CpuMOS6502 cpu = BuildCpu();
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_Baseline_NoDebugger_NoTracer));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_DebuggerAttached_ShouldBreakAlwaysFalse()
        {
            CpuMOS6502 cpu = BuildCpu();
            cpu.Debugger = new NoBreakHost();
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_DebuggerAttached_ShouldBreakAlwaysFalse));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_TracerAttached_Disabled_ZeroOverheadGate()
        {
            CpuMOS6502 cpu = BuildCpu();
            cpu.Tracer = new NoOpTracer();
            cpu.TracingEnabled = false;
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_TracerAttached_Disabled_ZeroOverheadGate));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_TracerEnabled_EmptyFormatter()
        {
            CpuMOS6502 cpu = BuildCpu();
            cpu.Tracer = new NoOpTracer();
            cpu.TracingEnabled = true;
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_TracerEnabled_EmptyFormatter));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_TracerEnabled_FormatsButNoRouting()
        {
            CpuMOS6502 cpu = BuildCpu();
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_TracerEnabled_FormatsButNoRouting));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_TracerEnabled_RingBufferRouting()
        {
            CpuMOS6502 cpu = BuildCpu();
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 256);
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_TracerEnabled_RingBufferRouting));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_DebuggerAndTracer_FullInMemoryPipeline()
        {
            CpuMOS6502 cpu = BuildCpu();
            cpu.Debugger = new NoBreakHost();
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 256);
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_DebuggerAndTracer_FullInMemoryPipeline));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_TracerEnabled_FileIO_Disk_Bound()
        {
            CpuMOS6502 cpu = BuildCpu();
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 256);
            string tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"retrocore-6502-trace-{Guid.NewGuid():N}.log");
            cpu.EnableTraceFile(tempFile);
            try
            {
                double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_TracerEnabled_FileIO_Disk_Bound));
                // File I/O is disk-bound — 100K/sec is a sane floor that still catches catastrophic regressions.
                Assert.That(ips, Is.GreaterThan(100_000),
                    "File I/O tracing is disk-bound — expect 100K–1M lines/sec.");
            }
            finally
            {
                cpu.DisableTraceFile();
                try { System.IO.File.Delete(tempFile); } catch { /* best effort */ }
            }
        }

        // ── Helpers ────────────────────────────────────────────────────────────

        private static CpuMOS6502 BuildCpu()
        {
            TestBus6502 bus = new TestBus6502();
            // Fill all 64 KB with NOP ($EA). PC wraps at 64K for long loops.
            Array.Fill<byte>(bus.Memory, 0xEA);
            CpuMOS6502 cpu = new CpuMOS6502(bus);
            cpu.Reset();
            SetPcTo8000(cpu);
            return cpu;
        }

        private static void SetPcTo8000(CpuMOS6502 cpu)
        {
            // Reset reads PC from $FFFC/$FFFD, but memory is all $EA so PC becomes $EAEA
            // — that's fine, NOPs fill the space. Force PC to a canonical start for
            // reproducibility.
            cpu.Registers.State.PC = 0x8000;
        }

        private static double MeasureInstructionsPerSecond(CpuMOS6502 cpu, string scenario)
        {
            // Warmup.
            for (int i = 0; i < WarmupIterations; i++) cpu.ExecuteOne();
            cpu.Reset();
            SetPcTo8000(cpu);

            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < MeasureIterations; i++) cpu.ExecuteOne();
            sw.Stop();

            double ips = MeasureIterations / sw.Elapsed.TotalSeconds;
            double nsPer = sw.Elapsed.TotalMilliseconds * 1_000_000.0 / MeasureIterations;
            TestContext.Out.WriteLine($"[{scenario}] {MeasureIterations:N0} instr in {sw.Elapsed.TotalMilliseconds:F2} ms = {ips:N0} instr/sec ({nsPer:F2} ns/instr)");
            return ips;
        }

        // ── Test doubles ───────────────────────────────────────────────────────

        private sealed class NoBreakHost : IDebuggerHost
        {
            public bool ShouldBreak(uint pc) => false;
            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }
        }

        private sealed class NoOpTracer : ICpuTracer
        {
            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
            }
        }

        private sealed class FormattingTracer : ICpuTracer
        {
            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                if (stage == CpuTraceStage.BeforeExecution) return;
                output.Append("PC=").Append(evt.Pc.ToString("X4")).Append(" OP=").Append(evt.OpCode.ToString("X2"));
            }
        }
    }
}
