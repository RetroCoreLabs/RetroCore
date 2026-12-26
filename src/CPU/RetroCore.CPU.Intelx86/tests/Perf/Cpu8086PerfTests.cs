//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Perf
{
    /// <summary>
    /// Performance gate: drive Cpu8086 through two representative loops — a
    /// tight NOP loop (pure dispatch) and a mixed MOV/ADD/JMP loop (handler
    /// bodies + ModR/M decode) — and assert the floor of 1 M instructions/second
    /// on each. Records every run to the package's <c>perf/perf-history.jsonl</c>
    /// via <see cref="PerfHarness"/>.
    /// </summary>
    /// <remarks>
    /// <para>The harness uses the generic <see cref="IPerfRunner"/> struct overload
    /// of <see cref="PerfHarness.RunAndRecord{TRunner}"/> — the JIT specialises
    /// the inner loop per runner type so <c>Step()</c> is a direct call rather than
    /// a boxed-delegate invocation. The earlier <c>Action</c>-based overload added
    /// measurable noise on tight-NOP measurements that masked sub-10 % inner-dispatch wins.</para>
    /// <para>Iteration count is 10 M (was 1 M) so stopwatch jitter falls below 1 %
    /// of the measured window on commodity hardware.</para>
    /// </remarks>
    [TestFixture]
    public class Cpu8086PerfTests
    {
        // 50 M iterations chosen so the measured window is ~200 ms at the expected
        // tight-NOP throughput on commodity hardware. Shorter windows (≤50 ms) are
        // dominated by Windows scheduler / GC jitter and produce 30 %+ run-to-run
        // variance even with all warm-up done; ~200 ms drops noise below 5 %.
        private const int InstructionCount = 50_000_000;
        private const int WarmupIterations = 250_000;

        [Test]
        [Category("Performance")]
        public void TightNopLoop_MeetsFloor_AndAppendsHistory()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x0000;
            cpu.Registers.IP = 0x0000;

            // Fill the first 64K of code with NOPs — execution wraps
            // back to offset 0x0000 of the same segment at offset 0xFFFF
            // courtesy of the 16-bit IP increment.
            for (int i = 0; i < 0x10000; i++) bus.Memory[i] = 0x90;

            // Direct (delegate-free) measurement first — this is the gating value.
            // Warmup so JIT / branch predictor settle before timing.
            for (int i = 0; i < WarmupIterations; i++) cpu.ExecuteOne();
            cpu.Registers.IP = 0x0000;

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < InstructionCount; i++) cpu.ExecuteOne();
            sw.Stop();

            double ips = InstructionCount / sw.Elapsed.TotalSeconds;
            TestContext.Out.WriteLine($"Cpu8086 tight-NOP throughput: {ips:N0} instr/sec ({sw.ElapsedMilliseconds} ms)");

            Assert.That(ips, Is.GreaterThan(1_000_000.0),
                "Cpu8086 floor: > 1 M instr/sec on tight NOP loop");

            // Record to the per-package JSONL history via the shared
            // PerfHarness recorder using the generic struct-runner overload
            // (no delegate indirection — see class remarks).
            try
            {
                cpu.Registers.IP = 0x0000;
                string perfFolder = ResolvePerfFolder();
                PerfHarness.RunAndRecord(
                    cpuPackage: "RetroCore.CPU.Intelx86",
                    cpuLevel: "Intel8086",
                    benchmarkName: "TightLoopNOP",
                    perfFolder: perfFolder,
                    runner: new Cpu8086Runner(cpu),
                    instructionCount: InstructionCount,
                    warmupIterations: WarmupIterations);
            }
            catch
            {
                // Don't fail the perf test on JSONL append issues — the
                // measurement itself is the gate; history is bookkeeping.
            }
        }

        /// <summary>
        /// Mixed MOV/ADD/JMP loop — exercises ModR/M-less immediate paths, register-file
        /// write-back, and the JMP-rel8 taken-branch path. Inner-dispatch optimisations
        /// that the tight-NOP benchmark cannot see (handler-body cost, prefix-loop
        /// short-circuit, taken-branch IP fix-up) show up here.
        /// </summary>
        [Test]
        [Category("Performance")]
        public void MixedMovAddJmpLoop_MeetsFloor_AndAppendsHistory()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x0000;
            cpu.Registers.IP = 0x0000;

            // 8-byte loop body that wraps via short JMP back to itself:
            //   B8 34 12   MOV  AX, 0x1234     (3 bytes)
            //   05 78 56   ADD  AX, 0x5678     (3 bytes)
            //   EB F8      JMP  short -8       (2 bytes — back to offset 0)
            // Three instructions per loop iteration; perf harness counts each
            // as one retired instruction (cpu.ExecuteOne returns after one).
            bus.Memory[0] = 0xB8; bus.Memory[1] = 0x34; bus.Memory[2] = 0x12;
            bus.Memory[3] = 0x05; bus.Memory[4] = 0x78; bus.Memory[5] = 0x56;
            bus.Memory[6] = 0xEB; bus.Memory[7] = 0xF8;

            for (int i = 0; i < WarmupIterations; i++) cpu.ExecuteOne();
            cpu.Registers.IP = 0x0000;

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < InstructionCount; i++) cpu.ExecuteOne();
            sw.Stop();

            double ips = InstructionCount / sw.Elapsed.TotalSeconds;
            TestContext.Out.WriteLine($"Cpu8086 mixed-MOV/ADD/JMP throughput: {ips:N0} instr/sec ({sw.ElapsedMilliseconds} ms)");

            Assert.That(ips, Is.GreaterThan(1_000_000.0),
                "Cpu8086 floor: > 1 M instr/sec on mixed loop");

            try
            {
                cpu.Registers.IP = 0x0000;
                string perfFolder = ResolvePerfFolder();
                PerfHarness.RunAndRecord(
                    cpuPackage: "RetroCore.CPU.Intelx86",
                    cpuLevel: "Intel8086",
                    benchmarkName: "MixedMovAddJmp",
                    perfFolder: perfFolder,
                    runner: new Cpu8086Runner(cpu),
                    instructionCount: InstructionCount,
                    warmupIterations: WarmupIterations);
            }
            catch
            {
                // History append failures are non-fatal — gate is the assertion above.
            }
        }

        /// <summary>
        /// Struct runner for <see cref="PerfHarness.RunAndRecord{TRunner}"/>. Holds a
        /// reference to the concrete <see cref="Cpu8086"/> so <c>Step()</c> is a direct
        /// (non-virtual) method call after JIT generic specialisation — no delegate
        /// indirection.
        /// </summary>
        private readonly struct Cpu8086Runner : IPerfRunner
        {
            private readonly Cpu8086 _cpu;

            public Cpu8086Runner(Cpu8086 cpu) { _cpu = cpu; }

            public void Step() => _cpu.ExecuteOne();
        }

        /// <summary>
        /// Resolve the package's <c>perf/</c> folder by walking up from the
        /// test binary's location. Mirrors the lookup
        /// <c>Cpu8080PerfTests.ResolvePerfFolder</c> uses so the JSONL
        /// history lives in the repo source tree, not the build output.
        /// </summary>
        private static string ResolvePerfFolder()
        {
            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "perf");
                string marker = Path.Combine(dir.FullName, "src",
                    "RetroCore.CPU.Intelx86.csproj");
                if (File.Exists(marker))
                {
                    Directory.CreateDirectory(candidate);
                    return candidate;
                }
                dir = dir.Parent;
            }
            // Fallback: working directory.
            return Directory.GetCurrentDirectory();
        }
    }
}
