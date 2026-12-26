//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Smoke test for the canonical <see cref="ICpuTracer"/> wiring inside
    /// <see cref="MC68KCpu.ExecuteOne"/>. Confirms two things:
    /// <list type="number">
    ///   <item><description>When <see cref="CpuBase.TracingEnabled"/> is true and a tracer is attached, <see cref="ICpuTracer.Trace"/> is invoked with <see cref="CpuTraceStage.BeforeExecution"/> immediately before dispatch and <see cref="CpuTraceStage.AfterExecution"/> immediately after — once per retired instruction.</description></item>
    ///   <item><description>When tracing is disabled, the tracer is NOT invoked (zero overhead on the hot path).</description></item>
    /// </list>
    /// </summary>
    [TestFixture]
    public class TraceTests
    {
        /// <summary>Capturing tracer — records every (stage, pc, opcode) call so the test can assert ordering and count.</summary>
        private sealed class CapturingTracer : ICpuTracer
        {
            public List<(CpuTraceStage Stage, uint Pc, uint OpCode)> Calls = new List<(CpuTraceStage, uint, uint)>();

            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                Calls.Add((stage, evt.Pc, evt.OpCode));
                // Emit something on the After stage so CpuBase routes it through to
                // the (currently inactive) ring buffer / file / Opcodes log path —
                // exercises the slow-path branch in TraceInstruction too.
                if (stage == CpuTraceStage.AfterExecution)
                {
                    output.Append("MC68K trace @").Append(evt.Pc.ToString("X8"));
                }
            }
        }

        private static MC68KCpu BuildCpuRunningNops(int instructionCount)
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x000000, 0x00010000);
            bus.WriteLong(0x000004, 0x00001000);
            // Fill NOP ($4E71) window.
            for (uint addr = 0x1000; addr < 0x1000 + (uint)instructionCount * 2; addr += 2)
            {
                bus.WriteWord(addr, 0x4E71);
            }

            MC68KCpu cpu = new MC68KCpu(bus);
            cpu.Reset();
            return cpu;
        }

        [Test]
        public void Tracer_AttachedAndEnabled_ReceivesBeforeAndAfterPerInstruction()
        {
            MC68KCpu cpu = BuildCpuRunningNops(5);
            CapturingTracer tracer = new CapturingTracer();
            cpu.Tracer = tracer;
            cpu.TracingEnabled = true;

            for (int i = 0; i < 5; i++)
            {
                cpu.ExecuteOne();
            }

            // 5 instructions × {Before, After} = 10 calls in strict order.
            Assert.That(tracer.Calls, Has.Count.EqualTo(10));
            for (int i = 0; i < 5; i++)
            {
                Assert.That(tracer.Calls[i * 2].Stage, Is.EqualTo(CpuTraceStage.BeforeExecution));
                Assert.That(tracer.Calls[i * 2 + 1].Stage, Is.EqualTo(CpuTraceStage.AfterExecution));
                // Both stages must report the same PC and opcode for one instruction.
                Assert.That(tracer.Calls[i * 2].Pc, Is.EqualTo(tracer.Calls[i * 2 + 1].Pc));
                Assert.That(tracer.Calls[i * 2].OpCode, Is.EqualTo(0x4E71u), "NOP opcode must be reported as $4E71");
            }
        }

        [Test]
        public void Tracer_Disabled_NeverInvoked()
        {
            MC68KCpu cpu = BuildCpuRunningNops(10);
            CapturingTracer tracer = new CapturingTracer();
            cpu.Tracer = tracer;
            cpu.TracingEnabled = false;

            for (int i = 0; i < 10; i++)
            {
                cpu.ExecuteOne();
            }

            Assert.That(tracer.Calls, Is.Empty, "TracingEnabled=false must short-circuit the tracer entirely");
        }

        [Test]
        public void Tracer_PcMatchesPreFetchAddress()
        {
            MC68KCpu cpu = BuildCpuRunningNops(3);
            CapturingTracer tracer = new CapturingTracer();
            cpu.Tracer = tracer;
            cpu.TracingEnabled = true;

            // PC starts at 0x1000 after Reset(); each NOP advances PC by 2.
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            cpu.ExecuteOne();

            // The event PC is the PRE-fetch PC (PPC), matching what a debugger would
            // present as "the instruction at this address". Sequential NOPs should
            // produce PC = 0x1000, 0x1002, 0x1004.
            Assert.That(tracer.Calls[0].Pc, Is.EqualTo(0x1000u));
            Assert.That(tracer.Calls[2].Pc, Is.EqualTo(0x1002u));
            Assert.That(tracer.Calls[4].Pc, Is.EqualTo(0x1004u));
        }

        [Test]
        public void Tracer_RingBuffer_CapturesFormattedLines()
        {
            MC68KCpu cpu = BuildCpuRunningNops(4);
            cpu.Tracer = new CapturingTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(capacity: 16);

            for (int i = 0; i < 4; i++)
            {
                cpu.ExecuteOne();
            }

            IReadOnlyList<ExecutionTrace> snapshot = cpu.GetTraceRingSnapshot();
            Assert.That(snapshot, Has.Count.EqualTo(4));
            for (int i = 0; i < snapshot.Count; i++)
            {
                Assert.That(snapshot[i].Text, Does.StartWith("MC68K trace @"));
            }
        }
    }
}
