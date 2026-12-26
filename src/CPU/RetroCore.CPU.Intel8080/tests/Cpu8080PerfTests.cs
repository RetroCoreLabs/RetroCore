//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base.Perf;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Performance tests for the Intel 8080 — matches the shape required by
    /// PACKAGE-STANDARD.md §7.1 (1M-instruction absolute-floor gate) and §7.2
    /// (eight-scenario debugger/tracer overhead matrix).
    ///
    /// <para>The §7.1 test ticks a 1024-NOP loop 1,000,000 times and gates on the
    /// machine-agnostic over-1M-instr/sec floor. Any modern PC clears this
    /// threshold by an order of magnitude; the real machine-local median
    /// comparison will come once the shared <c>PerfHarness</c> is wired in. The
    /// §7.2 matrix matches the reference fixture in CPU.Base — same eight
    /// scenarios, same reporting shape, adapted to the 8080 fetch/decode/execute
    /// path.</para>
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    public class Cpu8080PerfTests
    {
        private const string CpuPackage = "RetroCore.CPU.Intel8080";
        private const string CpuLevelName = "Intel8080";
        private const int WarmupIterations = 200_000;
        private const int MeasureIterations = 1_000_000;
        private const double AbsoluteFloor = 1_000_000.0;

        [Test]
        public void Perf_OneMillionNOPs_MeetsFloorAndRecordsHistory()
        {
            MemoryBus bus = NewBusFilledWithNops();
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();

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
                "8080 CPU must sustain at least 1M instr/sec — machine-agnostic floor.");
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
                $"[8080 perf] {benchmark}: {MeasureIterations:N0} instr in {outcome.Result.ElapsedMilliseconds:F1} ms = " +
                $"{outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");
            TestContext.Out.WriteLine(
                $"[8080 perf] {benchmark}: outcome = {outcome.Outcome}  (baseline: {medianText})");
            TestContext.Out.WriteLine(
                $"[8080 perf] history: {Path.Combine(perfFolder, PerfRecorder.HistoryFileName)}");
        }

        // ── §7.2 overhead matrix (eight scenarios) ─────────────────────────

        [Test]
        public void Overhead_Baseline_NoDebugger_NoTracer()
        {
            Cpu8080 cpu = BuildCpu();
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_Baseline_NoDebugger_NoTracer));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_DebuggerAttached_ShouldBreakAlwaysFalse()
        {
            Cpu8080 cpu = BuildCpu();
            cpu.Debugger = new NoBreakHost();
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_DebuggerAttached_ShouldBreakAlwaysFalse));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_TracerAttached_Disabled_ZeroOverheadGate()
        {
            Cpu8080 cpu = BuildCpu();
            cpu.Tracer = new NoOpTracer();
            cpu.TracingEnabled = false;
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_TracerAttached_Disabled_ZeroOverheadGate));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_TracerEnabled_EmptyFormatter()
        {
            Cpu8080 cpu = BuildCpu();
            cpu.Tracer = new NoOpTracer();
            cpu.TracingEnabled = true;
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_TracerEnabled_EmptyFormatter));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_TracerEnabled_FormatsButNoRouting()
        {
            Cpu8080 cpu = BuildCpu();
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_TracerEnabled_FormatsButNoRouting));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_TracerEnabled_RingBufferRouting()
        {
            Cpu8080 cpu = BuildCpu();
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 256);
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_TracerEnabled_RingBufferRouting));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void Overhead_RealGenericTracer_Ring500()
        {
            // The production path: the shared GenericDisassemblyTracer (real disassembly +
            // GetRegisterInfo reflection per line) feeding a 500-entry ring — exactly what
            // the DAP server binds on setCpuTracing. This is the heavy debug path, NOT the
            // hot path; it quantifies the overhead a user pays WHILE tracing is on.
            Cpu8080 cpu = BuildCpu();
            cpu.Tracer = cpu.CreateDisassemblyTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 500);
            double ips = MeasureInstructionsPerSecond(cpu, nameof(Overhead_RealGenericTracer_Ring500));
            // Debug path: per-instruction disassembly + cached-getter register reads + ring
            // write. Measured ~2.4M instr/sec here (vs ~50M baseline) — about 20x, i.e. the
            // cost you pay only WHILE tracing is on. The 500K floor catches a catastrophic
            // regression such as reintroducing per-line GetRegisterInfo() reflection
            // (that drops it to ~38K/sec), while leaving headroom for slower CI hardware.
            Assert.That(ips, Is.GreaterThan(500_000),
                "Generic tracer + 500-ring is a debug path; must still clear 500K instr/sec.");
        }

        [Test]
        public void Overhead_DebuggerAndTracer_FullInMemoryPipeline()
        {
            Cpu8080 cpu = BuildCpu();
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
            Cpu8080 cpu = BuildCpu();
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 256);
            string tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"retrocore-8080-trace-{Guid.NewGuid():N}.log");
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

        // ── Helpers ─────────────────────────────────────────────────────────

        private static Cpu8080 BuildCpu()
        {
            MemoryBus bus = NewBusFilledWithNops();
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();
            return cpu;
        }

        private static MemoryBus NewBusFilledWithNops()
        {
            MemoryBus bus = new MemoryBus();
            // 0x0000..0xFFFF filled with NOP — PC wraps at 64K for long loops.
            Array.Clear(bus.Memory, 0, bus.Memory.Length);
            return bus;
        }

        private static double MeasureInstructionsPerSecond(Cpu8080 cpu, string scenario)
        {
            // Warmup
            for (int i = 0; i < WarmupIterations; i++) cpu.ExecuteOne();
            cpu.Reset();

            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < MeasureIterations; i++) cpu.ExecuteOne();
            sw.Stop();

            double ips = MeasureIterations / sw.Elapsed.TotalSeconds;
            double nsPer = sw.Elapsed.TotalMilliseconds * 1_000_000.0 / MeasureIterations;
            TestContext.Out.WriteLine($"[{scenario}] {MeasureIterations:N0} instr in {sw.Elapsed.TotalMilliseconds:F2} ms = {ips:N0} instr/sec ({nsPer:F2} ns/instr)");
            return ips;
        }

        // ── Test doubles ────────────────────────────────────────────────────

        private sealed class NoBreakHost : RetroCore.CPU.Base.IDebuggerHost
        {
            public bool ShouldBreak(uint pc) => false;
            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }
        }

        private sealed class NoOpTracer : RetroCore.CPU.Base.ICpuTracer
        {
            public void Trace(in RetroCore.CPU.Base.CpuTraceEvent evt, RetroCore.CPU.Base.CpuTraceStage stage, System.Text.StringBuilder output)
            {
            }
        }

        private sealed class FormattingTracer : RetroCore.CPU.Base.ICpuTracer
        {
            public void Trace(in RetroCore.CPU.Base.CpuTraceEvent evt, RetroCore.CPU.Base.CpuTraceStage stage, System.Text.StringBuilder output)
            {
                if (stage == RetroCore.CPU.Base.CpuTraceStage.BeforeExecution) return;
                output.Append("PC=").Append(evt.Pc.ToString("X4")).Append(" OP=").Append(evt.OpCode.ToString("X2"));
            }
        }

        private sealed class MemoryBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public readonly byte[] Memory = new byte[0x10000];

            public byte ReadMemory(uint address) => Memory[address & 0xFFFF];
            public void WriteMemory(uint address, byte value) => Memory[address & 0xFFFF] = value;
            public ushort ReadMemory16(uint address)
            {
                byte lo = Memory[address & 0xFFFF];
                byte hi = Memory[(address + 1) & 0xFFFF];
                return (ushort)((hi << 8) | lo);
            }
            public void WriteMemory16(uint address, ushort value)
            {
                Memory[address & 0xFFFF] = (byte)(value & 0xFF);
                Memory[(address + 1) & 0xFFFF] = (byte)(value >> 8);
            }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
            public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);
            public uint ReadMemory32(uint address, ReadFlags flags) => 0;
            public byte ReadIO(ushort port) => 0;
            public void WriteIO(ushort port, byte value) { }
            public ushort ReadIO16(ushort port) => 0;
            public void WriteIO16(ushort port, ushort value) { }
            public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
            public bool WriteIOWord(uint port, ushort value) => false;
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public string GetDeviceName(uint address) => "";
            public string GetIODeviceName(ushort port) => "";
            public bool IsROM(uint address) => false;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event MemoryAccessedHandler? MemoryAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }
    }
}
