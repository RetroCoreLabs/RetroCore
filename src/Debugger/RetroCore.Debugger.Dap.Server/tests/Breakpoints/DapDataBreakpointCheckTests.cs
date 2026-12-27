//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Breakpoints
{
    /// <summary>
    /// A break point on memory with a condition stops only on an access made while the
    /// condition holds; one with a hit count only on the accesses the rule names.
    /// </summary>
    [TestFixture]
    public class DapDataBreakpointCheckTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;
        private readonly List<StoppedEventBody> _stops = new List<StoppedEventBody>();

        [SetUp]
        public void SetUp()
        {
            _stops.Clear();
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _client.Stopped += body => { lock (_stops) _stops.Add(body); };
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

        private Breakpoint Watch(string? condition, string? hitCondition)
        {
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(new DataBreakpoint
            {
                DataId = "phys:0x2000",
                AccessType = DapDataAccessType.Write,
                AddressSpace = DapDataAddressSpace.Physical,
                Condition = condition,
                HitCondition = hitCondition,
            });
            Assert.That(body.Breakpoints, Has.Count.EqualTo(1));
            return body.Breakpoints[0];
        }

        /// <summary>
        /// One instruction that writes the watched address. Says whether the debugger stopped
        /// the CPU, and lets it run on.
        /// </summary>
        private bool InstructionThatWrites(uint address = 0x2000)
        {
            _machine.MockCpu.TriggerAccount(4);
            int before = Stops;
            ((IWatchpointManager)_session).OnPhysicalMemoryAccessed(address, 0, 0x5A, true, "test", MemoryAccessType.Write);
            bool stopped = Stops > before;
            if (stopped)
            {
                Assert.That(_machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
                _machine.MockCpu.TriggerResume();
            }
            return stopped;
        }

        private string TenWrites()
        {
            char[] answers = new char[10];
            for (int i = 0; i < 10; i++)
            {
                answers[i] = InstructionThatWrites() ? 'S' : '-';
            }
            return new string(answers);
        }

        [Test]
        public void NoConditionAndNoHitCount_StopsOnEveryWrite()
        {
            Assert.That(Watch(null, null).Verified, Is.True);

            Assert.That(TenWrites(), Is.EqualTo("SSSSSSSSSS"));
        }

        [Test]
        public void ACondition_StopsOnlyOnAWriteMadeWhileItHolds()
        {
            Assert.That(Watch("A == 8", null).Verified, Is.True);

            _machine.MockCpu.CpuRegisters.A = 7;
            Assert.That(InstructionThatWrites(), Is.False);
            _machine.MockCpu.CpuRegisters.A = 8;
            Assert.That(InstructionThatWrites(), Is.True);
            _machine.MockCpu.CpuRegisters.A = 9;
            Assert.That(InstructionThatWrites(), Is.False);
        }

        [TestCase("3", "--SSSSSSSS")]
        [TestCase("==3", "--S-------")]
        [TestCase("%4", "---S---S--")]
        public void AHitCount_StopsOnTheWritesTheRuleNames(string hitCondition, string expected)
        {
            Assert.That(Watch(null, hitCondition).Verified, Is.True);

            Assert.That(TenWrites(), Is.EqualTo(expected));
        }

        [Test]
        public void TwoByteAccessesOfOneInstruction_CountAsOneArrival()
        {
            _client.SetDataBreakpoints(new DataBreakpoint
            {
                DataId = "phys:0x2000",
                AccessType = DapDataAccessType.Write,
                AddressSpace = DapDataAddressSpace.Physical,
                HitCondition = "==2",
            }, new DataBreakpoint
            {
                DataId = "phys:0x2001",
                AccessType = DapDataAccessType.Write,
                AddressSpace = DapDataAddressSpace.Physical,
                HitCondition = "==2",
            });
            IWatchpointManager bus = _session;

            // First instruction: a 16-bit write, seen as two byte writes.
            _machine.MockCpu.TriggerAccount(4);
            bus.OnPhysicalMemoryAccessed(0x2000, 0, 0x12, true, "test", MemoryAccessType.Write);
            bus.OnPhysicalMemoryAccessed(0x2000, 0, 0x12, true, "test", MemoryAccessType.Write);
            Assert.That(Stops, Is.EqualTo(0), "the same address twice in one instruction is one arrival");

            // Second instruction: the second arrival.
            _machine.MockCpu.TriggerAccount(4);
            bus.OnPhysicalMemoryAccessed(0x2000, 0, 0x12, true, "test", MemoryAccessType.Write);
            Assert.That(Stops, Is.EqualTo(1));
        }

        [Test]
        public void AWriteToAnotherAddress_IsNotCounted()
        {
            Watch(null, "==2");

            Assert.That(InstructionThatWrites(0x2000), Is.False);
            Assert.That(InstructionThatWrites(0x3000), Is.False);
            Assert.That(InstructionThatWrites(0x2000), Is.True);
        }

        [Test]
        public void AConditionThatCannotBeRead_IsRefused_AndNothingIsWatched()
        {
            Breakpoint answer = Watch("A ==", null);

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.StartWith("Bad condition"));
            Assert.That(InstructionThatWrites(), Is.False);
        }

        [Test]
        public void AHitCountThatCannotBeRead_IsRefused()
        {
            Breakpoint answer = Watch(null, "often");

            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.StartWith("Bad hit count"));
        }

        [Test]
        public void AConditionThatCannotBeWorkedOut_Stops_AndTheStopSaysWhy()
        {
            Assert.That(Watch("10 / A == 2", null).Verified, Is.True);
            _machine.MockCpu.CpuRegisters.A = 0;

            Assert.That(InstructionThatWrites(), Is.True);

            StoppedEventBody stop;
            lock (_stops) stop = _stops[_stops.Count - 1];
            Assert.That(stop.Text, Does.Contain("Division by zero"));
        }

        [Test]
        public void SettingTheListAgainWithoutACondition_TakesTheConditionAway()
        {
            Watch("A == 8", null);
            _machine.MockCpu.CpuRegisters.A = 1;
            Assert.That(InstructionThatWrites(), Is.False);

            Watch(null, null);

            Assert.That(InstructionThatWrites(), Is.True);
        }
    }
}
