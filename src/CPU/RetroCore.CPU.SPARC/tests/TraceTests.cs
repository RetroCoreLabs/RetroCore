// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class TraceTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.MB86900);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET;
    }

    /// <summary>
    /// Enable the unified trace ring on <paramref name="cpu"/>: bind the shared
    /// <see cref="GenericDisassemblyTracer"/> (via <see cref="CpuBase.CreateDisassemblyTracer"/>)
    /// and turn tracing on, matching how the debugger host enables tracing.
    /// </summary>
    /// <param name="cpu">
    /// The CPU to enable tracing on.
    /// </param>
    private static void EnableTracing(SPARCCpu cpu)
    {
        cpu.Tracer = cpu.CreateDisassemblyTracer();
        cpu.TracingEnabled = true;
    }

    [Test]
    public void Trace_ProducesOutput_WhenEnabled()
    {
        List<string> lines = new List<string>();
        _cpu.OnTraceLine += line => lines.Add(line);
        EnableTracing(_cpu);

        // NOP
        _bus.WriteInstruction(0x1000, 0x01000000);
        _cpu.ExecuteOne();

        Assert.That(lines.Count, Is.EqualTo(1));
        Assert.That(lines[0], Does.Contain("nop"));
    }

    [Test]
    public void Trace_NoOutput_WhenDisabled()
    {
        List<string> lines = new List<string>();
        _cpu.OnTraceLine += line => lines.Add(line);
        // Tracing left disabled (no tracer bound).

        _bus.WriteInstruction(0x1000, 0x01000000);
        _cpu.ExecuteOne();

        Assert.That(lines.Count, Is.EqualTo(0));
    }

    [Test]
    public void Trace_ShowsPC()
    {
        List<string> lines = new List<string>();
        _cpu.OnTraceLine += line => lines.Add(line);
        EnableTracing(_cpu);

        _bus.WriteInstruction(0x1000, 0x01000000);
        _cpu.ExecuteOne();

        Assert.That(lines[0], Does.Contain("00001000"));
    }

    [Test]
    public void Trace_ShowsFlagsRegister()
    {
        List<string> lines = new List<string>();
        _cpu.OnTraceLine += line => lines.Add(line);
        EnableTracing(_cpu);

        _bus.WriteInstruction(0x1000, 0x01000000);
        _cpu.ExecuteOne();

        // The generic tracer renders the flags register as a hex column; SPARC marks
        // PSR with ShowInTrace and TraceOrder = 0 so it is the first register column.
        Assert.That(lines[0], Does.Contain("PSR="));
    }

    [Test]
    public void Trace_ShowsRegisters()
    {
        List<string> lines = new List<string>();
        _cpu.OnTraceLine += line => lines.Add(line);
        EnableTracing(_cpu);

        RegisterAccess.WriteReg(ref _cpu.State, 1, 0xDEADBEEF);
        _bus.WriteInstruction(0x1000, 0x01000000);
        _cpu.ExecuteOne();

        Assert.That(lines[0], Does.Contain("g1=DEADBEEF"));
    }

    [Test]
    public void Trace_Header_ListsRegisterColumns()
    {
        // The header is built from the CPU's traced register set when the tracer is created.
        _cpu.Tracer = _cpu.CreateDisassemblyTracer();
        string header = _cpu.TraceHeader;
        Assert.That(header, Does.Contain("PSR"));
        Assert.That(header, Does.Contain("INSTRUCTION"));
    }

    [Test]
    public void Trace_V9_ProducesOutput()
    {
        var cpu9 = new SPARCCpu(_bus, CpuLevel.STP1030);
        cpu9.State.PC = 0x1000;
        cpu9.State.NPC = 0x1004;

        List<string> lines = new List<string>();
        cpu9.OnTraceLine += line => lines.Add(line);
        EnableTracing(cpu9);

        _bus.WriteInstruction(0x1000, 0x01000000);
        cpu9.ExecuteOne();

        Assert.That(lines.Count, Is.EqualTo(1));
        Assert.That(lines[0], Does.Contain("g1="));
    }

    /// <summary>
    /// Minimal <see cref="DisassemblyTracer"/> for the smoke test — emits
    /// "PC=xxxxxxxx OP=xxxxxxxx" on AfterExecution so the test can verify
    /// the CPU is invoking the ICpuTracer hook with the right values.
    /// </summary>
    private sealed class CapturingTracer : DisassemblyTracer
    {
        public readonly List<string> Captured = new();

        public CapturingTracer(CpuBase cpu) : base(cpu) { }

        protected override void FormatAfter(in CpuTraceEvent evt, StringBuilder output)
        {
            output.Append("PC=").Append(evt.Pc.ToString("X8"))
                  .Append(" OP=").Append(evt.OpCode.ToString("X8"));
            Captured.Add(output.ToString());
        }
    }

    [Test]
    public void ICpuTracer_Hook_FiresOnEachInstruction()
    {
        CapturingTracer tracer = new CapturingTracer(_cpu);
        _cpu.Tracer = tracer;
        _cpu.TracingEnabled = true;

        // Two NOPs at 0x1000 and 0x1004
        _bus.WriteInstruction(0x1000, 0x01000000);
        _bus.WriteInstruction(0x1004, 0x01000000);
        _cpu.ExecuteOne();
        _cpu.ExecuteOne();

        Assert.That(tracer.Captured.Count, Is.EqualTo(2));
        Assert.That(tracer.Captured[0], Does.Contain("PC=00001000"));
        Assert.That(tracer.Captured[0], Does.Contain("OP=01000000"));
        Assert.That(tracer.Captured[1], Does.Contain("PC=00001004"));
    }

    [Test]
    public void ICpuTracer_Hook_DoesNotFire_WhenTracingDisabled()
    {
        CapturingTracer tracer = new CapturingTracer(_cpu);
        _cpu.Tracer = tracer;
        _cpu.TracingEnabled = false;

        _bus.WriteInstruction(0x1000, 0x01000000);
        _cpu.ExecuteOne();

        Assert.That(tracer.Captured, Is.Empty);
    }
}
