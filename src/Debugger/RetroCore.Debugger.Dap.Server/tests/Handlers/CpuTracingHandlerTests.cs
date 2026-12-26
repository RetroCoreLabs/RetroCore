//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// Handler tests for the RetroCore-custom <c>setCpuTracing</c> / <c>getCpuTraceRing</c>
    /// commands — covering the two bugs this work fixed: the response must echo the
    /// applied <c>pcFilter</c> (was hard-coded null), and ring entries must carry the
    /// bare-mnemonic <c>opCodeName</c> (was never populated).
    /// </summary>
    [TestFixture]
    public class CpuTracingHandlerTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        [Test]
        public void SetCpuTracing_EchoesAppliedPcFilter_AndRingState()
        {
            var resp = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true, RingCapacity = 16, PcFilter = 0x1234 });
            Assert.That(resp.Success, Is.True);

            SetCpuTracingResponseBody body = DapClient.DeserializeBody<SetCpuTracingResponseBody>(resp);
            Assert.That(body.Enabled, Is.True);
            Assert.That(body.RingEnabled, Is.True);
            Assert.That(body.RingCapacity, Is.EqualTo(16));
            Assert.That(body.PcFilter, Is.EqualTo(0x1234u), "pcFilter must echo the value actually applied, not null.");
            Assert.That(_machine.MockCpu.TracePcFilter, Is.EqualTo(0x1234u));
        }

        [Test]
        public void SetCpuTracing_OmittedPcFilter_ClearsTheFilter()
        {
            _machine.MockCpu.TracePcFilter = 0x4000;

            var resp = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true });
            Assert.That(resp.Success, Is.True);

            SetCpuTracingResponseBody body = DapClient.DeserializeBody<SetCpuTracingResponseBody>(resp);
            Assert.That(body.PcFilter, Is.Null);
            Assert.That(_machine.MockCpu.TracePcFilter, Is.Null);
        }

        [Test]
        public void GetCpuTraceRing_ReturnsEntriesWithMnemonic()
        {
            _machine.MockCpu.SetDisassembler(new StubDisassembler());
            _machine.MockCpu.Tracer = new LineTracer();

            var enable = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true, RingCapacity = 16 });
            Assert.That(enable.Success, Is.True);

            _machine.MockCpu.PulseTrace(0x1000, 0x3E);
            _machine.MockCpu.PulseTrace(0x1002, 0xC9);

            var resp = _client.SendRequest(DapCommands.GetCpuTraceRing,
                new GetCpuTraceRingRequest { MaxEntries = 0 });
            Assert.That(resp.Success, Is.True);

            GetCpuTraceRingResponseBody body = DapClient.DeserializeBody<GetCpuTraceRingResponseBody>(resp);
            Assert.That(body.RingCapacity, Is.EqualTo(16));
            Assert.That(body.Entries, Has.Count.EqualTo(2));
            // Oldest-first ordering.
            Assert.That(body.Entries[0].Pc, Is.EqualTo(0x1000u));
            Assert.That(body.Entries[0].OpCodeName, Is.EqualTo("STUB"), "opCodeName must carry the bare mnemonic from the disassembler.");
            Assert.That(body.Entries[1].Pc, Is.EqualTo(0x1002u));
            Assert.That(body.Entries[1].OpCodeName, Is.EqualTo("STUB"));
        }

        [Test]
        public void SetCpuTracing_Enable_BindsTracer_SoRingRecords_WithoutManualTracer()
        {
            // Regression for the trace-ring bug: enabling tracing through the DAP
            // handler must BIND a production tracer on its own. Previously the handler
            // allocated the ring but never set Cpu.Tracer, so TraceActive stayed false
            // and the ring never recorded — even while the CPU executed. Note we do NOT
            // assign Cpu.Tracer here; the handler must do it.
            _machine.MockCpu.SetDisassembler(new StubDisassembler());

            var enable = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true, RingCapacity = 16 });
            Assert.That(enable.Success, Is.True);
            Assert.That(_machine.MockCpu.Tracer, Is.Not.Null,
                "Enabling tracing must bind a production tracer so the ring records.");

            _machine.MockCpu.PulseTrace(0x1000, 0x3E);
            _machine.MockCpu.PulseTrace(0x1002, 0xC9);

            var resp = _client.SendRequest(DapCommands.GetCpuTraceRing,
                new GetCpuTraceRingRequest { MaxEntries = 0 });
            Assert.That(resp.Success, Is.True);

            GetCpuTraceRingResponseBody body = DapClient.DeserializeBody<GetCpuTraceRingResponseBody>(resp);
            Assert.That(body.Entries, Is.Not.Empty,
                "Ring must record after tracing is enabled via setCpuTracing (no manual tracer wiring).");
            Assert.That(body.Entries[0].Pc, Is.EqualTo(0x1000u));
            Assert.That(body.Entries[0].Text, Is.Not.Empty, "Each entry must carry a formatted trace line.");
        }

        [Test]
        public void SetCpuTracing_Disable_ClearsTracer_ForZeroCostHotPath()
        {
            _machine.MockCpu.SetDisassembler(new StubDisassembler());

            _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = true, RingCapacity = 8 });
            Assert.That(_machine.MockCpu.Tracer, Is.Not.Null);

            var disable = _client.SendRequest(DapCommands.SetCpuTracing,
                new SetCpuTracingRequest { Enabled = false });
            Assert.That(disable.Success, Is.True);
            Assert.That(_machine.MockCpu.Tracer, Is.Null,
                "Disabling tracing must clear the tracer so the execute-loop hot path stays free.");
        }

        // ── Test doubles ────────────────────────────────────────────────────

        /// <summary>Disassembler double — returns a fixed mnemonic for any address.</summary>
        private sealed class StubDisassembler : DisassemblerBase
        {
            public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress) => new Dictionary<uint, string>();
            public override string DisassembleSingleInstruction(uint address) => "STUB operand";
            public override string GetMnemonicOnly(uint address) => "STUB";
        }

        /// <summary>Tracer double — emits a non-empty line on the After stage so EmitTraceLine runs.</summary>
        private sealed class LineTracer : ICpuTracer
        {
            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                if (stage == CpuTraceStage.AfterExecution)
                {
                    output.Append("PC=").Append(evt.Pc.ToString("X4"));
                }
            }
        }
    }
}
