//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Net.Sockets;
using System.Threading;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Protocol.Transport;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;

namespace RetroCore.Debugger.Dap.Server.Tests.Lifecycle
{
    /// <summary>
    /// The program attaches a session to every machine, so the CPU leaves out what the debugger does
    /// before each instruction until somebody needs it.
    /// </summary>
    [TestFixture]
    public class WhatTheCpuIsAskedForTests
    {
        private const uint First = 0x100;
        private const uint Second = 0x200;

        private MockMachine _machine = null!;
        private MockCpu _cpu = null!;
        private DapDebugSession _session = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = MockMachine.Create();
            _cpu = _machine.MockCpu;
            _session = new DapDebugSession();
            _session.Attach(_machine);
        }

        [TearDown]
        public void TearDown()
        {
            _session.Dispose();
        }

        [Test]
        public void AnAttachedSession_AloneWantsNothing()
        {
            Assert.That(Reach(First), Is.False);
            Assert.That(_cpu.CopyRecentPcs(new uint[4]), Is.Zero);
        }

        [Test]
        public void AListenerInThisProcess_WantsTheRecentAddresses_UntilItLeaves()
        {
            DapEventEmittedHandler listener = _ => { };
            _session.EventEmitted += listener;
            Reach(First);
            Assert.That(Recent(), Is.EqualTo(new[] { First }));

            _session.EventEmitted -= listener;
            Reach(Second);
            Assert.That(Recent(), Is.EqualTo(new[] { First }), "kept, and nothing added");
        }

        [Test]
        public void ATcpListener_WantsNothing_AndItsClientTheRecentAddresses()
        {
            _session.StartTcp(0);
            Reach(First);
            Assert.That(Recent(), Is.Empty);

            using (TcpClient client = new TcpClient())
            {
                client.Connect("127.0.0.1", _session.TcpPort);
                Assert.That(SpinWait.SpinUntil(() => _session.HasClient, 30_000), Is.True, "connected");
                // The count is raised in front of the word to the CPU.
                Assert.That(SpinWait.SpinUntil(() => { Reach(Second); return Recent().Length != 0; }, 30_000), Is.True);
            }

            Assert.That(SpinWait.SpinUntil(() => !_session.HasClient, 30_000), Is.True, "gone");
        }

        [Test]
        public void ABreakpoint_IsAskedFor_FromItsComingToItsGoing()
        {
            int id = _session.Breakpoints.Add(Second);
            Assert.That(Reach(First), Is.False);
            Assert.That(Reach(Second), Is.True);
            Assert.That(Recent(), Is.EqualTo(new[] { First, Second }));

            _cpu.TriggerResume();
            _session.Breakpoints.Remove(id);
            Assert.That(Reach(Second), Is.False);
            Assert.That(Reach(First), Is.False);
            Assert.That(Recent(), Has.Length.LessThanOrEqualTo(2), "the CPU asks no more");
        }

        [Test]
        public void AOneTimeStop_IsAskedFor_AndClearedWithTheOthers()
        {
            _session.Breakpoints.AddOneShot(First);
            Assert.That(Reach(First), Is.True);
            _cpu.TriggerResume();
            Reach(First);
            _session.Breakpoints.ClearOneShots();
            Assert.That(Reach(First), Is.False);
        }

        // The stop at a breakpoint lets its instruction run once after the resume. When the breakpoint is
        // gone by then, that must not be left over for one set there later.
        [Test]
        public void ABreakpointSetAgainAtTheAddressOfTheLastStop_StopsTheFirstTime()
        {
            int id = _session.Breakpoints.Add(First);
            Assert.That(Reach(First), Is.True);
            _session.Breakpoints.Remove(id);
            _cpu.TriggerResume();
            Reach(First);
            Reach(Second);

            _session.Breakpoints.Add(First);
            Assert.That(Reach(First), Is.True);
        }

        [Test]
        public void ARebindToAnotherCpu_TakesTheNeedsAlong()
        {
            MockCpu other = new MockCpu(_machine.Bus);
            _session.Breakpoints.Add(First);
            _session.RebindCpu(other);

            other.CpuRegisters.PC = First;
            Assert.That(other.CheckBreakpointAndHaltIfHit(), Is.True);
            Assert.That(Reach(First), Is.False, "the CPU left behind");
        }

        [Test]
        public void TheRecentAddresses_AreTheNewest_EachRepeatOnce_AndCanBeForgotten()
        {
            DapEventEmittedHandler listener = _ => { };
            _session.EventEmitted += listener;
            const uint Count = CpuBase.PcHistoryCapacity + 44;
            for (uint i = 0; i < Count; i++)
            {
                Reach(i);
                Reach(i);
            }

            uint[] recent = Recent();
            Assert.That(recent, Has.Length.EqualTo(CpuBase.PcHistoryCapacity));
            Assert.That(recent[0], Is.EqualTo(Count - CpuBase.PcHistoryCapacity));
            Assert.That(recent[^1], Is.EqualTo(Count - 1));
            Assert.That(_cpu.CopyRecentPcs(new uint[CpuBase.PcHistoryCapacity + 1]), Is.EqualTo(CpuBase.PcHistoryCapacity));
            uint[] three = new uint[3];
            Assert.That(_cpu.CopyRecentPcs(three), Is.EqualTo(3));
            Assert.That(three, Is.EqualTo(new[] { Count - 3, Count - 2, Count - 1 }));

            _cpu.ClearRecentPcs();
            Assert.That(Recent(), Is.Empty);
            Reach(0);
            Assert.That(Recent(), Is.EqualTo(new uint[] { 0 }), "address 0 is an address");
        }

        // What a run loop does in front of the instruction at the address.
        private bool Reach(uint address)
        {
            _cpu.CpuRegisters.PC = address;
            return _cpu.CheckBreakpointAndHaltIfHit();
        }

        private uint[] Recent()
        {
            uint[] all = new uint[CpuBase.PcHistoryCapacity];
            return all[.._cpu.CopyRecentPcs(all)];
        }
    }
}
