//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Buses.IEC.Tests
{
    /// <summary>
    /// Validation of the signal-level IEC bus: wired-OR line merging, edge
    /// notification, the controller line driver, handshake convergence, reset, and
    /// the ATN command-byte decoder.
    /// </summary>
    [TestFixture]
    public class IecBusTests
    {
        // A peripheral that exposes line driving + records the bus edges it saw.
        private sealed class TestPeripheral : IECDevice
        {
            public readonly List<IECLine> Edges = new List<IECLine>();

            public TestPeripheral(int deviceNumber) : base(deviceNumber) { }

            public void Pull(IECLine line) => Assert(line);
            public void Let(IECLine line) => Release(line);

            protected override void OnBusChanged(IECLine busState) => Edges.Add(busState);
        }

        // A peripheral that mirrors the controller's ATN onto DATA (a stand-in for
        // the real "I am here" handshake) — used to prove the bus settles.
        private sealed class AutoResponder : IECDevice
        {
            public AutoResponder(int deviceNumber) : base(deviceNumber) { }

            protected override void OnBusChanged(IECLine busState)
            {
                if ((busState & IECLine.Atn) != 0)
                {
                    Assert(IECLine.Data);
                }
                else
                {
                    Release(IECLine.Data);
                }
            }
        }

        // ── Wired-OR ──

        /// <summary>A line stays asserted while any device pulls it; releases only when all do.</summary>
        [Test]
        public void WiredOr_AnyDeviceHoldsLine()
        {
            IECBus bus = new IECBus();
            TestPeripheral a = new TestPeripheral(8);
            TestPeripheral b = new TestPeripheral(9);
            bus.AddDevice(a);
            bus.AddDevice(b);

            a.Pull(IECLine.Data);
            Assert.That(bus.IsAsserted(IECLine.Data), Is.True, "A pulls DATA");

            b.Pull(IECLine.Data);
            a.Let(IECLine.Data);
            Assert.That(bus.IsAsserted(IECLine.Data), Is.True, "B still pulls DATA");

            b.Let(IECLine.Data);
            Assert.That(bus.IsAsserted(IECLine.Data), Is.False, "all released → line high");
        }

        /// <summary>
        /// The low-level <see cref="IECBus.OnBusActivity"/> hook reports every settled edge with both
        /// the previous and the new state, so a debugger / UI / test sees exactly which line changed.
        /// </summary>
        [Test]
        public void OnBusActivity_ReportsPreviousAndCurrentEdge()
        {
            IECBus bus = new IECBus();
            TestPeripheral a = new TestPeripheral(8);
            bus.AddDevice(a);

            List<IECLine> previous = new List<IECLine>();
            List<IECLine> current = new List<IECLine>();
            bus.OnBusActivity += (prev, cur) => { previous.Add(prev); current.Add(cur); };

            a.Pull(IECLine.Data);                 // None -> Data
            a.Pull(IECLine.Clk);                  // Data -> Data|Clk
            a.Let(IECLine.Data);                  // Data|Clk -> Clk

            Assert.That(current.Count, Is.EqualTo(3), "one activity callback per settled edge");
            Assert.That(previous[0], Is.EqualTo(IECLine.None));
            Assert.That(current[0], Is.EqualTo(IECLine.Data));
            Assert.That(current[1], Is.EqualTo(IECLine.Data | IECLine.Clk));
            Assert.That(previous[2], Is.EqualTo(IECLine.Data | IECLine.Clk));
            Assert.That(current[2], Is.EqualTo(IECLine.Clk));
        }

        /// <summary>Different lines OR independently into the bus state.</summary>
        [Test]
        public void WiredOr_LinesIndependent()
        {
            IECBus bus = new IECBus();
            TestPeripheral a = new TestPeripheral(8);
            TestPeripheral b = new TestPeripheral(9);
            bus.AddDevice(a);
            bus.AddDevice(b);

            a.Pull(IECLine.Clk);
            b.Pull(IECLine.Data);
            Assert.That(bus.BusState, Is.EqualTo(IECLine.Clk | IECLine.Data));
        }

        // ── Edge notification ──

        /// <summary>Every device is notified when the bus state changes.</summary>
        [Test]
        public void Notification_AllDevicesSeeEdges()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            TestPeripheral probe = new TestPeripheral(8);
            bus.AddDevice(controller);
            bus.AddDevice(probe);
            probe.Edges.Clear();

            controller.SetAtn(true);
            Assert.That(probe.Edges, Has.Count.GreaterThanOrEqualTo(1));
            Assert.That(probe.Edges[probe.Edges.Count - 1] & IECLine.Atn, Is.EqualTo(IECLine.Atn));
        }

        /// <summary>An unchanged state does not re-notify.</summary>
        [Test]
        public void Notification_NoEdgeWhenUnchanged()
        {
            IECBus bus = new IECBus();
            TestPeripheral a = new TestPeripheral(8);
            bus.AddDevice(a);

            a.Pull(IECLine.Clk);
            a.Edges.Clear();
            a.Pull(IECLine.Clk); // already asserted → no change
            Assert.That(a.Edges, Is.Empty);
        }

        // ── Controller driver ──

        /// <summary>The controller pulls lines low and reads the wired-OR inputs.</summary>
        [Test]
        public void Controller_DrivesAndReads()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            TestPeripheral drive = new TestPeripheral(8);
            bus.AddDevice(controller);
            bus.AddDevice(drive);

            controller.SetClockOut(true);
            Assert.That(bus.IsAsserted(IECLine.Clk), Is.True);

            // The drive pulls DATA; the controller reads it as DataIn.
            drive.Pull(IECLine.Data);
            Assert.That(controller.DataIn, Is.True);
            Assert.That(controller.ClockIn, Is.True, "controller reads its own CLK on the wired-OR bus");
        }

        // ── Handshake convergence ──

        /// <summary>
        /// A peripheral that responds to ATN by pulling DATA settles the bus to a
        /// stable state without runaway recursion.
        /// </summary>
        [Test]
        public void Handshake_BusSettles()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            AutoResponder drive = new AutoResponder(8);
            bus.AddDevice(controller);
            bus.AddDevice(drive);

            controller.SetAtn(true);
            Assert.That(bus.IsAsserted(IECLine.Atn), Is.True);
            Assert.That(bus.IsAsserted(IECLine.Data), Is.True, "responder pulled DATA in response to ATN");

            controller.SetAtn(false);
            Assert.That(bus.IsAsserted(IECLine.Data), Is.False, "responder released DATA when ATN lifted");
        }

        // ── Reset ──

        /// <summary>Bus reset releases every device's lines.</summary>
        [Test]
        public void Reset_ReleasesAllLines()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            TestPeripheral drive = new TestPeripheral(8);
            bus.AddDevice(controller);
            bus.AddDevice(drive);

            controller.SetAtn(true);
            drive.Pull(IECLine.Data);
            Assert.That(bus.BusState, Is.Not.EqualTo(IECLine.None));

            bus.Reset();
            Assert.That(bus.BusState, Is.EqualTo(IECLine.None));
        }

        // ── Machine-clock ticks (LLE drive support) ──

        // An LLE-style device that needs machine-clock ticks (stands in for a real
        // drive's 6502 + ROM stepping each cycle).
        private sealed class ClockedDevice : IECDevice
        {
            public int Ticks;
            public ClockedDevice(int deviceNumber) : base(deviceNumber) { }
            public override bool NeedsClock => true;
            public override void Tick() => Ticks++;
            protected override void OnBusChanged(IECLine busState) { }
        }

        /// <summary>The bus clocks only devices that need ticking (LLE drives), not HLE ones.</summary>
        [Test]
        public void Clock_TicksOnlyClockedDevices()
        {
            IECBus bus = new IECBus();
            TestPeripheral hle = new TestPeripheral(8);
            ClockedDevice lle = new ClockedDevice(9);
            bus.AddDevice(hle);
            bus.AddDevice(lle);

            Assert.That(bus.HasClockedDevices, Is.True);
            for (int i = 0; i < 100; i++)
            {
                bus.Clock();
            }
            Assert.That(lle.Ticks, Is.EqualTo(100), "LLE device stepped each clock");
        }

        /// <summary>A bus with only HLE devices reports no clocked devices.</summary>
        [Test]
        public void Clock_NoClockedDevices_WhenAllHle()
        {
            IECBus bus = new IECBus();
            bus.AddDevice(new TestPeripheral(8));
            Assert.That(bus.HasClockedDevices, Is.False);
        }

        // ── Controller atomic line drive ──

        /// <summary>
        /// <see cref="IecController.SetLines"/> changes ATN/CLK/DATA in a single bus
        /// update, so a peripheral sees exactly one edge with the combined state — not
        /// the fake intermediate states three separate setters would expose. This is
        /// the behaviour the C64 port-write relies on.
        /// </summary>
        [Test]
        public void SetLines_DrivesAllThreeInOneEdge()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            TestPeripheral probe = new TestPeripheral(8);
            bus.AddDevice(controller);
            bus.AddDevice(probe);
            probe.Edges.Clear();

            controller.SetLines(atn: true, clk: true, data: true);

            Assert.That(probe.Edges, Has.Count.EqualTo(1), "exactly one combined edge, no intermediate states");
            Assert.That(probe.Edges[0], Is.EqualTo(IECLine.Atn | IECLine.Clk | IECLine.Data));
        }

        /// <summary>Lowering only some lines via <see cref="IecController.SetLines"/> releases the rest.</summary>
        [Test]
        public void SetLines_ReleasesUnsetLines()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            bus.AddDevice(controller);

            controller.SetLines(atn: true, clk: true, data: true);
            controller.SetLines(atn: false, clk: true, data: false);

            Assert.Multiple(() =>
            {
                Assert.That(bus.IsAsserted(IECLine.Atn), Is.False, "ATN released");
                Assert.That(bus.IsAsserted(IECLine.Clk), Is.True, "CLK still held");
                Assert.That(bus.IsAsserted(IECLine.Data), Is.False, "DATA released");
            });
        }

        // ── Fast-serial (C128 burst) SRQ line ──

        /// <summary>The controller can drive and read back the SRQ burst clock (C128 fast serial).</summary>
        [Test]
        public void Srq_ControllerDrivesAndReads()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            bus.AddDevice(controller);

            Assert.That(controller.SrqIn, Is.False, "SRQ idle on the standard bus");

            controller.SetSrq(true);
            Assert.Multiple(() =>
            {
                Assert.That(bus.IsAsserted(IECLine.Srq), Is.True, "SRQ pulled low");
                Assert.That(controller.SrqIn, Is.True, "controller reads SRQ back");
            });

            controller.SetSrq(false);
            Assert.That(bus.IsAsserted(IECLine.Srq), Is.False, "SRQ released");
        }

        /// <summary>SRQ is wired-OR like the other lines: a peripheral can also drive the burst clock (the 1571 side).</summary>
        [Test]
        public void Srq_IsWiredOrAcrossDevices()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            TestPeripheral drive = new TestPeripheral(8);
            bus.AddDevice(controller);
            bus.AddDevice(drive);

            drive.Pull(IECLine.Srq);
            Assert.That(controller.SrqIn, Is.True, "host reads the peripheral's SRQ pulse");

            drive.Let(IECLine.Srq);
            Assert.That(bus.IsAsserted(IECLine.Srq), Is.False);
        }

        // ── Command decode ──

        /// <summary>The ATN command decoder classifies the protocol bytes correctly.</summary>
        [Test]
        public void CommandDecode_ClassesAndAddresses()
        {
            Assert.That(IECCommandInfo.Decode(0x28).Command, Is.EqualTo(IECCommand.Listen));
            Assert.That(IECCommandInfo.Decode(0x28).Address, Is.EqualTo(8), "LISTEN device 8");

            Assert.That(IECCommandInfo.Decode(0x49).Command, Is.EqualTo(IECCommand.Talk));
            Assert.That(IECCommandInfo.Decode(0x49).Address, Is.EqualTo(9), "TALK device 9");

            Assert.That(IECCommandInfo.Decode(0x3F).Command, Is.EqualTo(IECCommand.Unlisten));
            Assert.That(IECCommandInfo.Decode(0x5F).Command, Is.EqualTo(IECCommand.Untalk));

            Assert.That(IECCommandInfo.Decode(0xF2).Command, Is.EqualTo(IECCommand.Open));
            Assert.That(IECCommandInfo.Decode(0xF2).Address, Is.EqualTo(2), "OPEN channel 2");

            Assert.That(IECCommandInfo.Decode(0xE2).Command, Is.EqualTo(IECCommand.Close));
            Assert.That(IECCommandInfo.Decode(0x62).Command, Is.EqualTo(IECCommand.Secondary));
            Assert.That(IECCommandInfo.Decode(0x62).Address, Is.EqualTo(2), "secondary channel 2");
        }
    }
}
