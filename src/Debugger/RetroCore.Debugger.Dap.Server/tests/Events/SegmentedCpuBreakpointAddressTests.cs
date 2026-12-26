//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Events
{
    /// <summary>
    /// A CPU whose program counter is an offset in a segment (the x86: PC is the 16-bit IP)
    /// names its breakpoints by <see cref="CpuBase.BreakpointAddress"/>, the linear address of
    /// CS:IP. The session must report a stop and frame 0 by that address, not by PC.
    /// </summary>
    /// <remarks>
    /// The mock CPU stands at IP 0010 with a breakpoint address of 12350 (as CS = 1234 gives
    /// on an 8086: 1234 shifted left 4, plus 0010), and the breakpoint is set at 12350.
    /// </remarks>
    [TestFixture]
    public class SegmentedCpuBreakpointAddressTests
    {
        private const uint Ip = 0x0010u;
        private const uint Linear = 0x00012350u;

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
            _machine.MockCpu.CpuRegisters.PC = Ip;
            _machine.MockCpu.SetBreakpointAddress(Linear);
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        /// <summary>
        /// The stop at the breakpoint carries the breakpoint's id, found by the linear address.
        /// </summary>
        [Test]
        public void StopAtALinearBreakpoint_CarriesItsId()
        {
            int bpId = _session.Breakpoints.Add(Linear, null, null);
            using ManualResetEventSlim gate = new ManualResetEventSlim(false);
            StoppedEventBody? captured = null;
            _client.Stopped += body => { captured = body; gate.Set(); };

            _machine.MockCpu.TriggerStop(StopMode.STOP, "bp hit");

            Assert.That(gate.Wait(500), Is.True);
            Assert.That(captured!.HitBreakpointIds, Is.Not.Null, "the stop names no breakpoint");
            Assert.That(captured.HitBreakpointIds, Contains.Item(bpId));
        }

        /// <summary>
        /// Frame 0 is the linear address of the current instruction, not the IP.
        /// </summary>
        [Test]
        public void StackTrace_FrameZero_IsTheLinearAddress()
        {
            StackTraceResponseBody body = _client.StackTrace();

            Assert.That(body.StackFrames[0].InstructionPointerReference, Is.EqualTo("0x12350"));
        }
    }
}
