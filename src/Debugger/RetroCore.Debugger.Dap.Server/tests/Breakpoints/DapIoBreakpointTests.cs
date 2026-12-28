//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Breakpoints
{
    /// <summary>
    /// Break points on I/O ports: a data break point with the id <c>io:PORT</c> stops the
    /// machine on a read of the port, a write to it, or both.
    /// </summary>
    [TestFixture]
    public class DapIoBreakpointTests
    {
        private MockMachine _machine = null!;
        private MockMemoryBus _bus = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;
        private readonly List<StoppedEventBody> _stops = new List<StoppedEventBody>();
        private readonly List<string> _lines = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _stops.Clear();
            _lines.Clear();
            _machine = MockMachine.Create();
            _bus = (MockMemoryBus)_machine.Bus;
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _client.Stopped += body => { lock (_stops) _stops.Add(body); };
            _client.Output += body => { lock (_lines) _lines.Add(body.Output ?? ""); };
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        private int Stops { get { lock (_stops) return _stops.Count; } }

        private Breakpoint Set(string dataId, DapDataAccessType access = DapDataAccessType.ReadWrite, string? condition = null, string? hitCondition = null, string? logMessage = null)
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(new DataBreakpoint
            {
                DataId = dataId,
                AccessType = access,
                Condition = condition,
                HitCondition = hitCondition,
                LogMessage = logMessage,
            });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            return body.Breakpoints[0];
        }

        /// <summary>One instruction that writes the port. Says whether the machine was stopped, and lets it run on.</summary>
        private bool InstructionThatWrites(ushort port, byte value)
        {
            _machine.MockCpu.TriggerAccount(4);
            int before = Stops;
            _bus.WriteIO(port, value);
            return Resume(before);
        }

        private bool InstructionThatReads(ushort port, byte value)
        {
            _machine.MockCpu.TriggerAccount(4);
            int before = Stops;
            _bus.IoReadValue = value;
            _bus.ReadIO(port);
            return Resume(before);
        }

        private bool Resume(int stopsBefore)
        {
            bool stopped = Stops > stopsBefore;
            if (stopped)
            {
                Assert.That(_machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
                _machine.MockCpu.TriggerResume();
            }
            return stopped;
        }

        [Test]
        public void WithoutAnIoBreakPoint_TheSessionDoesNotListenToTheBus_AndNothingStops()
        {
            Assert.That(_bus.HasIoListeners, Is.False);
            Assert.That(InstructionThatWrites(0x1C, 1), Is.False);
        }

        [Test]
        public void AWriteToThePort_Stops_AndTheMessageNamesPortAndValue()
        {
            Breakpoint answer = Set("io:0x1C");
            Assert.That(answer.Verified, Is.True, answer.Message);

            Assert.That(InstructionThatWrites(0x1C, 0x5A), Is.True);

            StoppedEventBody stop;
            lock (_stops) stop = _stops[0];
            Assert.That(stop.Reason, Is.EqualTo(DapStopReason.DataBreakpoint));
            Assert.That(stop.Description, Is.EqualTo("I/O port 0x1C: write 0x5A"));
            Assert.That(stop.HitBreakpointIds, Is.EqualTo(new[] { answer.Id!.Value }));
        }

        [Test]
        public void AReadOfThePort_Stops_WithTheValueRead()
        {
            Set("io:28");

            Assert.That(InstructionThatReads(0x1C, 0x77), Is.True);

            lock (_stops) Assert.That(_stops[0].Description, Is.EqualTo("I/O port 0x1C: read 0x77"));
        }

        [Test]
        public void AnotherPort_DoesNotStop()
        {
            Set("io:0x1C");

            Assert.That(InstructionThatWrites(0x1D, 1), Is.False);
            Assert.That(InstructionThatReads(0x1B, 1), Is.False);
        }

        [Test]
        public void AReadBreakPoint_DoesNotStopOnAWrite_AndAWriteBreakPointNotOnARead()
        {
            Set("io:0x1C", DapDataAccessType.Read);
            Assert.That(InstructionThatWrites(0x1C, 1), Is.False);
            Assert.That(InstructionThatReads(0x1C, 1), Is.True);

            Set("io:0x1C", DapDataAccessType.Write);
            Assert.That(InstructionThatReads(0x1C, 1), Is.False);
            Assert.That(InstructionThatWrites(0x1C, 1), Is.True);
        }

        [Test]
        public void ACondition_CanNameTheValueAndThePort()
        {
            Set("io:0x1C", condition: "VALUE == 3 && ADDRESS == 0x1C");

            Assert.That(InstructionThatWrites(0x1C, 2), Is.False);
            Assert.That(InstructionThatWrites(0x1C, 3), Is.True);
        }

        [Test]
        public void AHitCount_StopsOnTheAccessesTheRuleNames()
        {
            Set("io:0x1C", hitCondition: "==3");

            Assert.That(InstructionThatWrites(0x1C, 1), Is.False);
            Assert.That(InstructionThatWrites(0x1C, 1), Is.False);
            Assert.That(InstructionThatWrites(0x1C, 1), Is.True);
            Assert.That(InstructionThatWrites(0x1C, 1), Is.False);
        }

        [Test]
        public void ALogMessage_WritesALine_AndDoesNotStop()
        {
            Set("io:0x1C", logMessage: "port {ADDRESS} gets {VALUE}");

            Assert.That(InstructionThatWrites(0x1C, 0x12), Is.False);

            lock (_lines) Assert.That(_lines, Is.EqualTo(new[] { "port 0x1C gets 0x12\n" }));
        }

        [TestCase("io:", "Expected io:PORT")]
        [TestCase("io:xyz", "Expected io:PORT")]
        [TestCase("io:0x10000", "16 bits")]
        public void APortThatCannotBeRead_IsRefused_WithTheReason(string dataId, string expected)
        {
            Breakpoint answer = Set(dataId);

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.Contain(expected));
            Assert.That(_bus.HasIoListeners, Is.False);
        }

        [Test]
        public void SettingTheListAgainWithoutIt_TakesItAway_AndTheSessionStopsListening()
        {
            Set("io:0x1C");
            Assert.That(_bus.HasIoListeners, Is.True);

            _client.SetDataBreakpoints();

            Assert.That(_bus.HasIoListeners, Is.False);
            Assert.That(InstructionThatWrites(0x1C, 1), Is.False);
        }

        [Test]
        public void TheListOfDataBreakPoints_ShowsIt()
        {
            Breakpoint answer = Set("io:0x1C", DapDataAccessType.Write);

            var resp = _client.SendRequest(DapCommands.ListDataBreakpoints, new { });
            SetBreakpointsResponseBody list = DapClient.DeserializeBody<SetBreakpointsResponseBody>(resp);

            Assert.That(list.Breakpoints, Has.Count.EqualTo(1));
            Assert.That(list.Breakpoints[0].Id, Is.EqualTo(answer.Id));
            Assert.That(list.Breakpoints[0].InstructionReference, Is.EqualTo("io:0x1C"));
            Assert.That(list.Breakpoints[0].Message, Is.EqualTo("Write I/O port"));
        }

        [Test]
        public void AfterDetach_TheSessionDoesNotListenAnyMore()
        {
            Set("io:0x1C");

            _session.Detach();

            Assert.That(_bus.HasIoListeners, Is.False);
        }
    }
}
