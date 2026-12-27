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
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// Break points on memory for a machine that knows its own (<see cref="IMachineDataBreakpoints"/>):
    /// the machine's address unit, its address spaces, a program level, a change of program level,
    /// and the question a CPU asks before an access by virtual address (<see cref="IVirtualAccessCheck"/>).
    /// </summary>
    [TestFixture]
    public class MachineDataBreakpointTests
    {
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;
        private readonly List<StoppedEventBody> _stops = new List<StoppedEventBody>();

        private void Start(MachineBase machine)
        {
            _stops.Clear();
            _session = new DapDebugSession();
            _session.Attach(machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _client.Stopped += body => { lock (_stops) _stops.Add(body); };
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        private int Stops { get { lock (_stops) return _stops.Count; } }

        private void BusAccess(uint address, bool isWrite = false)
        {
            ((IWatchpointManager)_session).OnPhysicalMemoryAccessed(address, 0, 0x5A, isWrite, "test", isWrite ? MemoryAccessType.Write : MemoryAccessType.Read);
        }

        private static DataBreakpoint Bp(string id, DapDataAccessType access = DapDataAccessType.ReadWrite)
        {
            return new DataBreakpoint { DataId = id, AccessType = access };
        }

        [Test]
        public void PhysicalWord_IsWatchedAsItsTwoBusBytes_AndOneWordAccessGivesOneStop()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(Bp("phys:0x100"));
            Assert.That(body.Breakpoints[0].Verified, Is.True);

            BusAccess(0x100);   // word 0x80: not watched
            BusAccess(0x1FF);
            BusAccess(0x202);
            Assert.That(Stops, Is.EqualTo(0));

            BusAccess(0x200);   // the two bytes of word 0x100, one access
            BusAccess(0x201);

            Assert.That(Stops, Is.EqualTo(1));
            Assert.That(_stops[0].Reason, Is.EqualTo(DapStopReason.DataBreakpoint));
            Assert.That(_stops[0].HitBreakpointIds, Is.EqualTo(new[] { body.Breakpoints[0].Id!.Value }));
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        [Test]
        public void AfterTheCpuRunsAgain_TheSameBreakPointStopsAgain()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);
            _client.SetDataBreakpoints(Bp("phys:0x100"));

            BusAccess(0x200);
            BusAccess(0x201);
            machine.MockCpu.TriggerResume();
            BusAccess(0x201);

            Assert.That(Stops, Is.EqualTo(2));
        }

        [Test]
        public void OnAFlatMachine_TwoHitsInOneStop_AreToldOnce()
        {
            MockMachine machine = MockMachine.Create();
            Start(machine);
            _client.SetDataBreakpoints(new DataBreakpoint { DataId = "0x3000", AccessType = DapDataAccessType.Read, AddressSpace = DapDataAddressSpace.Physical });

            BusAccess(0x3000);
            BusAccess(0x3000);

            Assert.That(Stops, Is.EqualTo(1));
        }

        [Test]
        public void VirtualBreakPointWithALevel_StopsOnThatLevelOnly_AndReportsNoValue()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);
            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(Bp("0x40@12"));
            Assert.That(body.Breakpoints[0].Verified, Is.True);

            Assert.That(_session.CheckVirtualAccess(0x40, 0, level: 5, isWrite: false), Is.False);
            Assert.That(_session.CheckVirtualAccess(0x41, 0, level: 12, isWrite: false), Is.False);
            Assert.That(Stops, Is.EqualTo(0));
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.NONE));

            Assert.That(_session.CheckVirtualAccess(0x40, 0, level: 12, isWrite: true), Is.True);

            Assert.That(Stops, Is.EqualTo(1));
            Assert.That(_stops[0].Description, Is.EqualTo("Watchpoint at 0x40: write"));
            Assert.That(machine.MockCpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        }

        [Test]
        public void VirtualBreakPoint_ReadOnly_DoesNotStopOnAWrite()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);
            _client.SetDataBreakpoints(Bp("0x40", DapDataAccessType.Read));

            Assert.That(_session.CheckVirtualAccess(0x40, 0, level: 1, isWrite: true), Is.False);
            Assert.That(_session.CheckVirtualAccess(0x40, 0, level: 1, isWrite: false), Is.True);
        }

        [Test]
        public void DataSideBreakPoint_StopsOnTheDataSideOnly_ABareAddressOnBoth()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);
            _client.SetDataBreakpoints(Bp("dspace:0x40"), Bp("0x50"));

            Assert.That(_session.CheckVirtualAccess(0x40, 0, level: 1, isWrite: false), Is.False);
            Assert.That(_session.CheckVirtualAccess(0x40, MockMachineWithSpaces.DataSideSpace, level: 1, isWrite: false), Is.True);
            machine.MockCpu.TriggerResume();
            Assert.That(_session.CheckVirtualAccess(0x50, 0, level: 1, isWrite: false), Is.True);
            machine.MockCpu.TriggerResume();
            Assert.That(_session.CheckVirtualAccess(0x50, MockMachineWithSpaces.DataSideSpace, level: 1, isWrite: false), Is.True);
        }

        [Test]
        public void PhysicalBreakPointWithALevel_AsksTheMachineWhichLevelItIsOn()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);
            _client.SetDataBreakpoints(Bp("phys:0x100@4"));

            machine.CurrentDebugLevel = 3;
            BusAccess(0x200);
            Assert.That(Stops, Is.EqualTo(0));

            machine.CurrentDebugLevel = 4;
            BusAccess(0x200);
            Assert.That(Stops, Is.EqualTo(1));
        }

        [Test]
        public void AnAddressTheMachineRefuses_IsNotVerified_WithTheMachinesReason()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);

            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(Bp("0xDEAD"));

            Assert.That(body.Breakpoints[0].Verified, Is.False);
            Assert.That(body.Breakpoints[0].Message, Is.EqualTo("The mock machine does not watch 0xDEAD"));
        }

        [Test]
        public void LevelChangeBreakPoints_GoToTheMachine_AndEveryRequestIsTheWholeList()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);

            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(Bp("level:12"), Bp("LEVEL:3"), Bp("level:99"), Bp("level:x"));

            Assert.That(machine.LevelChangeBreakpoints, Is.EqualTo(new[] { 12, 3 }));
            Assert.That(body.Breakpoints[0].Verified, Is.True);
            Assert.That(body.Breakpoints[1].Verified, Is.True);
            Assert.That(body.Breakpoints[0].Id, Is.Not.EqualTo(body.Breakpoints[1].Id));
            Assert.That(body.Breakpoints[2].Verified, Is.False);
            Assert.That(body.Breakpoints[2].Message, Is.EqualTo("The mock machine has the program levels 0 to 15"));
            Assert.That(body.Breakpoints[3].Verified, Is.False);
            Assert.That(body.Breakpoints[3].Message, Does.Contain("Expected level:N"));

            _client.SetDataBreakpoints();

            Assert.That(machine.LevelChangeBreakpoints, Is.Empty);
        }

        [Test]
        public void OnAFlatMachine_ALevelChangeBreakPoint_IsNotVerified()
        {
            Start(MockMachine.Create());

            SetBreakpointsResponseBody body = _client.SetDataBreakpoints(Bp("level:3"));

            Assert.That(body.Breakpoints[0].Verified, Is.False);
            Assert.That(body.Breakpoints[0].Message, Is.EqualTo("This machine has no break point on a change of program level"));
        }

        [Test]
        public void WithNoBreakPoints_TheVirtualCheckSaysNo()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);

            Assert.That(_session.CheckVirtualAccess(0x40, 0, level: 1, isWrite: false), Is.False);
            Assert.That(Stops, Is.EqualTo(0));
        }
    }
}
