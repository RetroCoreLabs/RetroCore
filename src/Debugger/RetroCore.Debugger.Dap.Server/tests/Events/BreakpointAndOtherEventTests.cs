//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Events
{
    /// <summary>
    /// End-to-end coverage for event emission paths: breakpoint events on
    /// setInstructionBreakpoints mutations, output events from the
    /// ICpuTracer pipeline, process/continued ordering, etc.
    /// </summary>
    [TestFixture]
    public class BreakpointAndOtherEventTests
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

        // ── breakpoint event — added ─────────────────────────────────────
        [Test]
        public void SetInstructionBreakpoints_FiresBreakpointNewEvent_PerAddress()
        {
            List<BreakpointEventBody> captured = new List<BreakpointEventBody>();
            _client.BreakpointChanged += body => captured.Add(body);

            _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "0x100" },
                new InstructionBreakpoint { InstructionReference = "0x200" });
            System.Threading.Thread.Sleep(50);

            Assert.That(captured, Has.Count.EqualTo(2));
            Assert.That(captured[0].Reason, Is.EqualTo(DapBreakpointEventReason.New));
            Assert.That(captured[1].Reason, Is.EqualTo(DapBreakpointEventReason.New));
        }

        // ── breakpoint event — removed ───────────────────────────────────
        [Test]
        public void SetInstructionBreakpoints_FiresRemovedEvent_ForPreviouslyRegistered()
        {
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x100" });
            System.Threading.Thread.Sleep(50);

            List<BreakpointEventBody> captured = new List<BreakpointEventBody>();
            _client.BreakpointChanged += body => captured.Add(body);

            // Replace with a different set — the 0x100 bp must emit a `removed` event.
            _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x200" });
            System.Threading.Thread.Sleep(50);

            bool sawNew = false, sawRemoved = false;
            for (int i = 0; i < captured.Count; i++)
            {
                if (captured[i].Reason == DapBreakpointEventReason.New) sawNew = true;
                if (captured[i].Reason == DapBreakpointEventReason.Removed) sawRemoved = true;
            }
            Assert.That(sawNew, Is.True);
            Assert.That(sawRemoved, Is.True);
        }

        // ── output event — via the unified trace pipeline ────────────────
        [Test]
        public void CpuTracerPipeline_RoutesTraceLineToOutputEvent()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            OutputEventBody? captured = null;
            _client.Output += body => { captured = body; gate.Set(); };

            // Enable tracing: the shared GenericDisassemblyTracer formats each retired
            // instruction; the session forwards the line (via CpuBase.OnTraceLine) as an
            // output event. The formatted line carries the PC, so assert on that.
            _machine.MockCpu.Tracer = _machine.MockCpu.CreateDisassemblyTracer();
            _machine.MockCpu.TracingEnabled = true;
            _machine.MockCpu.PulseTrace(0x100, 0x00);

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Output, Does.Contain("0100"));
            Assert.That(captured.Category, Is.EqualTo(DapOutputCategory.Stdout));
        }

        [Test]
        public void CpuTracerPipeline_EmitsOneOutputEventPerInstruction()
        {
            int fireCount = 0;
            _client.Output += _ => Interlocked.Increment(ref fireCount);

            _machine.MockCpu.Tracer = _machine.MockCpu.CreateDisassemblyTracer();
            _machine.MockCpu.TracingEnabled = true;
            // PulseTrace drives both the Before and After stages; only the After stage
            // emits a formatted line, so exactly one output event must fire (not two).
            _machine.MockCpu.PulseTrace(0x100, 0x00);

            System.Threading.Thread.Sleep(50);
            Assert.That(fireCount, Is.EqualTo(1));
        }

        // ── capabilities event ───────────────────────────────────────────
        [Test]
        public void EmitEvent_FiresCapabilitiesEvent_RoundTripThroughClient()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            CapabilitiesEventBody? captured = null;
            _client.CapabilitiesChanged += body => { captured = body; gate.Set(); };

            _session.EmitEvent(new Protocol.Messages.DapEvent
            {
                Event = Protocol.Constants.DapEventNames.Capabilities,
                Body = new CapabilitiesEventBody
                {
                    Capabilities = new Capabilities { SupportsRestartRequest = true }
                }
            });

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Capabilities.SupportsRestartRequest, Is.True);
        }

        // ── progress events ──────────────────────────────────────────────
        [Test]
        public void ProgressEvents_StartUpdateEnd_InOrder()
        {
            List<string> order = new List<string>();
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);

            _client.ProgressStart += _ => order.Add("start");
            _client.ProgressUpdate += _ => order.Add("update");
            _client.ProgressEnd += _ => { order.Add("end"); gate.Set(); };

            _session.EmitEvent(new Protocol.Messages.DapEvent
            {
                Event = Protocol.Constants.DapEventNames.ProgressStart,
                Body = new ProgressStartEventBody { ProgressId = "p1", Title = "Loading" }
            });
            _session.EmitEvent(new Protocol.Messages.DapEvent
            {
                Event = Protocol.Constants.DapEventNames.ProgressUpdate,
                Body = new ProgressUpdateEventBody { ProgressId = "p1", Percentage = 50 }
            });
            _session.EmitEvent(new Protocol.Messages.DapEvent
            {
                Event = Protocol.Constants.DapEventNames.ProgressEnd,
                Body = new ProgressEndEventBody { ProgressId = "p1", Message = "done" }
            });

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(order, Is.EqualTo(new[] { "start", "update", "end" }));
        }

        // ── invalidated event ────────────────────────────────────────────
        [Test]
        public void InvalidatedEvent_DeliversAreas()
        {
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            InvalidatedEventBody? captured = null;
            _client.Invalidated += body => { captured = body; gate.Set(); };

            _session.EmitEvent(new Protocol.Messages.DapEvent
            {
                Event = Protocol.Constants.DapEventNames.Invalidated,
                Body = new InvalidatedEventBody
                {
                    Areas = new List<DapInvalidatedArea> { DapInvalidatedArea.Variables, DapInvalidatedArea.Stacks },
                    ThreadId = 1,
                }
            });

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.Areas, Contains.Item(DapInvalidatedArea.Variables));
            Assert.That(captured.Areas, Contains.Item(DapInvalidatedArea.Stacks));
        }
    }
}
