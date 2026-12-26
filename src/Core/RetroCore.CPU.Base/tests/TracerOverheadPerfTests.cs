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
using System.Runtime.CompilerServices;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.Common;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    /// <summary>
    /// Micro-benchmarks that quantify what the debugger + tracer subsystems cost
    /// on the hot path. We run the same 1M-iteration null-CPU loop under six
    /// scenarios and print iterations-per-second so the user can read off the
    /// overhead each feature adds.
    ///
    /// <para>The numbers are <b>relative comparisons</b>, not absolute CPU
    /// throughput — the "CPU" here is a stub that does nothing on execute, so
    /// the measured cost reflects the gate + tracer + routing path, not real
    /// instruction work.</para>
    ///
    /// <para>Gate-only (absolute floor): each scenario must sustain over 1M
    /// iter/sec on any modern hardware. Machine-local median comparisons happen
    /// per CPU package (not here) — this is the overhead micro-benchmark, not a
    /// production perf test.</para>
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    public class TracerOverheadPerfTests
    {
        private const int WarmupIterations = 200_000;
        private const int MeasureIterations = 1_000_000;

        [Test]
        public void Baseline_NoDebugger_NoTracer()
        {
            PerfCpu cpu = new PerfCpu(new NullBus());
            double ips = MeasureInstructionsPerSecond(cpu, scenario: nameof(Baseline_NoDebugger_NoTracer));
            Assert.That(ips, Is.GreaterThan(1_000_000), "Baseline loop must exceed 1M iter/sec.");
        }

        [Test]
        public void DebuggerAttached_ShouldBreakAlwaysFalse()
        {
            PerfCpu cpu = new PerfCpu(new NullBus());
            cpu.Debugger = new NoBreakHost();
            double ips = MeasureInstructionsPerSecond(cpu, scenario: nameof(DebuggerAttached_ShouldBreakAlwaysFalse));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void TracerAttached_Disabled_ZeroOverheadGate()
        {
            PerfCpu cpu = new PerfCpu(new NullBus());
            cpu.Tracer = new NoOpTracer();
            cpu.TracingEnabled = false;
            double ips = MeasureInstructionsPerSecond(cpu, scenario: nameof(TracerAttached_Disabled_ZeroOverheadGate));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void TracerAttached_Enabled_EmptyFormatter()
        {
            PerfCpu cpu = new PerfCpu(new NullBus());
            cpu.Tracer = new NoOpTracer();
            cpu.TracingEnabled = true;
            double ips = MeasureInstructionsPerSecond(cpu, scenario: nameof(TracerAttached_Enabled_EmptyFormatter));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void TracerAttached_Enabled_FormatsButNoRouting()
        {
            PerfCpu cpu = new PerfCpu(new NullBus());
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            double ips = MeasureInstructionsPerSecond(cpu, scenario: nameof(TracerAttached_Enabled_FormatsButNoRouting));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void TracerAttached_Enabled_RingBufferRouting()
        {
            PerfCpu cpu = new PerfCpu(new NullBus());
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 256);
            double ips = MeasureInstructionsPerSecond(cpu, scenario: nameof(TracerAttached_Enabled_RingBufferRouting));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        [Test]
        public void TracerAttached_Enabled_FullRouting_RingBufferPlusFile()
        {
            PerfCpu cpu = new PerfCpu(new NullBus());
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 256);
            string tempFile = Path.Combine(Path.GetTempPath(), $"retrocore-trace-overhead-{Guid.NewGuid():N}.log");
            cpu.EnableTraceFile(tempFile);
            try
            {
                double ips = MeasureInstructionsPerSecond(cpu, scenario: nameof(TracerAttached_Enabled_FullRouting_RingBufferPlusFile));
                // File I/O is disk-bound — 100K/sec is a sane floor that still catches catastrophic regressions
                // (e.g., someone accidentally reopening the file per line). The in-memory scenarios gate at 1M/sec.
                Assert.That(ips, Is.GreaterThan(100_000),
                    "Trace-file routing is disk-bound — expect 100K–1M lines/sec. Below 100K/sec indicates a regression.");
            }
            finally
            {
                cpu.DisableTraceFile();
                try { File.Delete(tempFile); } catch { /* best effort */ }
            }
        }

        [Test]
        public void DebuggerAndTracer_BothAttached_FullPipeline()
        {
            PerfCpu cpu = new PerfCpu(new NullBus());
            cpu.Debugger = new NoBreakHost();
            cpu.Tracer = new FormattingTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 256);
            double ips = MeasureInstructionsPerSecond(cpu, scenario: nameof(DebuggerAndTracer_BothAttached_FullPipeline));
            Assert.That(ips, Is.GreaterThan(1_000_000));
        }

        private static double MeasureInstructionsPerSecond(PerfCpu cpu, string scenario)
        {
            // Warm-up — let the JIT tier up and the branch predictor settle.
            for (int i = 0; i < WarmupIterations; i++) cpu.Step();

            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < MeasureIterations; i++) cpu.Step();
            sw.Stop();

            double seconds = sw.Elapsed.TotalSeconds;
            double ips = MeasureIterations / seconds;
            double nsPerIter = sw.Elapsed.TotalMilliseconds * 1_000_000.0 / MeasureIterations;
            TestContext.Out.WriteLine($"[{scenario}] {MeasureIterations:N0} iters in {sw.Elapsed.TotalMilliseconds:F2} ms = {ips:N0} iter/sec ({nsPerIter:F2} ns/iter)");
            return ips;
        }

        // ── Test doubles ────────────────────────────────────────────────────

        /// <summary>
        /// Minimal CPU that represents what a real CPU's ExecuteOne would do
        /// <i>around</i> the instruction dispatch — fetch PC, optional debugger
        /// break check, optional tracer pre/post, "dispatch" (here: nothing),
        /// counter update. The non-virtual <see cref="Step"/> mirrors how a
        /// real concrete CPU keeps its hot loop non-virtual per §6.9 of the
        /// package standard.
        /// </summary>
        [CpuDescription(endian: "LittleEndian", addressBits: 16, numericPresentation: "Hex", callStackConvention: "StackBased")]
        private sealed class PerfCpu : CpuBase
        {
            private uint _pc;

            public PerfCpu(ISystemBus bus) : base(bus) { }

            public override void Reset()
            {
                base.Reset();
                _pc = 0;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Step()
            {
                // Debugger fast gate — matches the shape a real CPU uses.
                if (Debugger != null && Debugger.ShouldBreak(_pc)) return;

                bool trace = TraceActive;
                CpuTraceEvent evt = default;
                if (trace)
                {
                    evt = new CpuTraceEvent(_pc, opCode: 0x00, instructionSize: 1, flags: InstructionFlags.None, cpu: this);
                    TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
                }

                // "dispatch" — in a real CPU this would be the opcode handler call.
                _pc++;

                if (trace)
                {
                    TraceInstruction(in evt, CpuTraceStage.AfterExecution);
                }
            }
        }

        private sealed class NoBreakHost : IDebuggerHost
        {
            public bool ShouldBreak(uint pc) => false;
            public void OnInstructionExecuted(uint pc, InstructionFlags flags) { }
        }

        /// <summary>Empty-output tracer — measures the formatter dispatch overhead without the routing cost.</summary>
        private sealed class NoOpTracer : ICpuTracer
        {
            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                // Intentionally empty — returns without touching the builder.
            }
        }

        /// <summary>Minimal formatter — appends a short line on After, nothing on Before.</summary>
        private sealed class FormattingTracer : ICpuTracer
        {
            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                if (stage == CpuTraceStage.BeforeExecution) return;
                output.Append("PC=").Append(evt.Pc.ToString("X4"));
            }
        }

        private sealed class NullBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public byte ReadMemory(uint address) => 0;
            public void WriteMemory(uint address, byte value) { }
            public ushort ReadMemory16(uint address) => 0;
            public void WriteMemory16(uint address, ushort value) { }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { }
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => 0;
            public ushort ReadMemory16(uint address, ReadFlags flags) => 0;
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
