//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.PhaseAB
{
    /// <summary>
    /// The session listens to the bus only while it holds a physical watchpoint.
    /// </summary>
    /// <remarks>
    /// A bus with a listener reports every byte of every access and cannot hand RAM to the CPU
    /// directly. The RetroCore app attaches this session to every machine it starts, so a session
    /// that listened from the moment it attached slowed every machine, with an empty watchpoint
    /// table: measured 2026-10-30, about a quarter of a RISC-V desktop boot went on byte-by-byte bus
    /// accesses that only fed that table.
    /// </remarks>
    [TestFixture]
    public class WatchpointBusSubscriptionTests
    {
        [Test]
        public void Attached_WithNoWatchpoints_TheBusIsNotWatched()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);

            Assert.That(s.WatchedBus, Is.Null);
            Assert.That(m.Bus.HasMemoryListeners, Is.False,
                "nothing may listen to the bus while there is nothing to watch");
        }

        [Test]
        public void APhysicalWatchpoint_WatchesTheMachineBus_AndFiresOnARealAccess()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            IWatchpointManager wm = s;

            wm.AddPhysical(0x1000, MemoryAccessType.Write);

            Assert.That(s.WatchedBus, Is.SameAs(m.Bus));
            m.Bus.WriteMemory(0x1000, 0xAB);
            Assert.That((m.Cpu.StopMode & StopMode.PAUSED) != 0, Is.True,
                "a write through the bus must hit the watchpoint");
        }

        [Test]
        public void RemovingTheLastPhysicalWatchpoint_StopsWatchingTheBus()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            IWatchpointManager wm = s;
            int first = wm.AddPhysical(0x1000, MemoryAccessType.Write);
            int second = wm.AddPhysicalRange(0x2000, 0x20FF, MemoryAccessType.Read);

            wm.Remove(first);
            Assert.That(s.WatchedBus, Is.SameAs(m.Bus), "one watchpoint is left");

            wm.Remove(second);
            Assert.That(s.WatchedBus, Is.Null);
            Assert.That(m.Bus.HasMemoryListeners, Is.False);
            m.Bus.WriteMemory(0x1000, 0xAB);
            Assert.That((m.Cpu.StopMode & StopMode.PAUSED) != 0, Is.False, "a removed watchpoint fired");
        }

        [Test]
        public void ClearingTheWatchpoints_StopsWatchingTheBus()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            IWatchpointManager wm = s;
            wm.AddPhysical(0x1000, MemoryAccessType.Write);

            wm.Clear();

            Assert.That(s.WatchedBus, Is.Null);
        }

        [Test]
        public void AVirtualWatchpointOnly_DoesNotWatchTheBus()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);

            ((IWatchpointManager)s).AddVirtual(0x4000, MemoryAccessType.Read);

            Assert.That(s.WatchedBus, Is.Null, "virtual watchpoints come from the MMU, not the bus");
        }

        [Test]
        public void Detaching_StopsWatchingTheBus()
        {
            MockMachine m = MockMachine.Create();
            using DapDebugSession s = new DapDebugSession();
            s.Attach(m);
            ((IWatchpointManager)s).AddPhysical(0x1000, MemoryAccessType.Write);

            s.Detach();

            Assert.That(s.WatchedBus, Is.Null);
            Assert.That(m.Bus.HasMemoryListeners, Is.False);
            m.Bus.WriteMemory(0x1000, 0xAB);
            Assert.That((m.Cpu.StopMode & StopMode.PAUSED) != 0, Is.False, "a detached session still fired");
        }

        [Test]
        public void ASecondaryCpuSession_WatchesThatCpusBus()
        {
            MockMachine m = MockMachine.Create();
            MockMemoryBus driveBus = new MockMemoryBus();
            MockCpu drive = new MockCpu(driveBus);
            using DapDebugSession s = new DapDebugSession();
            s.AttachToCpu(m, drive);

            ((IWatchpointManager)s).AddPhysical(0x0300, MemoryAccessType.Write);

            Assert.That(s.WatchedBus, Is.SameAs(driveBus));
        }
    }
}
