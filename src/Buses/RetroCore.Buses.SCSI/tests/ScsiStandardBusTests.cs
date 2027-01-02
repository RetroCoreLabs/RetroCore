//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// The bus by itself: lines that several devices drive at once, who is told of a change and in
    /// what order, places on the bus, and bus clocks.
    /// </summary>
    /// <remarks>
    /// S1 is ANSI X3.131-1986 and S2 is ANSI X3.131-1994. Where a test holds a rule of this program and
    /// not of a standard, its comment says so.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class ScsiStandardBusTests
    {
        private const SCSIControl None = 0;

        /// <summary>
        /// S2 5.6, p.32 (BSY and RST are OR-tied); S1 4.6.2, p.28: a line is true while any device
        /// drives it.
        /// </summary>
        [Test]
        public void ControlLine_IsTrueWhileAnyDeviceDrivesIt()
        {
            SCSIBus bus = new();
            Watcher a = new(bus, 1, null, "a");
            Watcher b = new(bus, 2, null, "b");

            a.Drive(SCSIControl.Busy, SCSIControl.Busy);
            b.Drive(SCSIControl.Busy | SCSIControl.Select, SCSIControl.Busy | SCSIControl.Select);
            Assert.That((SCSIControl)bus.ControlRead(), Is.EqualTo(SCSIControl.Busy | SCSIControl.Select));

            a.Drive(None, SCSIControl.Busy);
            Assert.That((SCSIControl)bus.ControlRead(), Is.EqualTo(SCSIControl.Busy | SCSIControl.Select), "b still drives BSY");

            b.Drive(None, SCSIControl.All);
            Assert.That(bus.ControlRead(), Is.Zero);
        }

        /// <summary>
        /// A write changes only the lines its mask names; the other lines of the device stay
        /// (rule of this program).
        /// </summary>
        [Test]
        public void ControlWrite_ChangesOnlyTheLinesOfItsMask()
        {
            SCSIBus bus = new();
            Watcher a = new(bus, 1, null, "a");

            a.Drive(SCSIControl.Busy | SCSIControl.Message, SCSIControl.All);
            a.Drive(SCSIControl.Request, SCSIControl.Request | SCSIControl.Message);

            Assert.That((SCSIControl)bus.ControlRead(), Is.EqualTo(SCSIControl.Busy | SCSIControl.Request));
        }

        /// <summary>
        /// S1 5.1.2, p.32-33: in arbitration every device puts its own ID bit on the data lines and
        /// reads the others' bits from the same lines, so the data lines show the OR.
        /// </summary>
        [Test]
        public void DataLines_ShowTheOrOfAllDevices()
        {
            SCSIBus bus = new();
            Watcher a = new(bus, 1, null, "a");
            Watcher b = new(bus, 6, null, "b");

            bus.DataWrite(a.BusSlot, 0x02);
            bus.DataWrite(b.BusSlot, 0x40);
            Assert.That(bus.DataRead(), Is.EqualTo(0x42));

            bus.DataWrite(a.BusSlot, 0);
            Assert.That(bus.DataRead(), Is.EqualTo(0x40));
        }

        /// <summary>
        /// S1 4.6, p.27; S2 5.6, p.32: data parity is odd. The bus carries the parity line beside the
        /// eight data lines.
        /// </summary>
        /// <param name="data">
        /// The byte on the eight data lines.
        /// </param>
        /// <param name="parity">
        /// True when the parity line has to be true beside that byte.
        /// </param>
        [TestCase((byte)0x00, true)]
        [TestCase((byte)0x01, false)]
        [TestCase((byte)0x03, true)]
        [TestCase((byte)0xFE, false)]
        [TestCase((byte)0xFF, true)]
        public void ParityLine_MakesTheNumberOfTrueLinesOdd(byte data, bool parity)
        {
            SCSIBus bus = new();
            Watcher a = new(bus, 1, null, "a");

            Assert.That(SCSIBus.OddParity(data), Is.EqualTo(parity));

            bus.DataWriteWithParity(a.BusSlot, data, SCSIBus.OddParity(data));
            Assert.That(bus.DataRead(), Is.EqualTo(data));
            Assert.That(bus.ParityRead(), Is.EqualTo(parity));

            bus.DataWrite(a.BusSlot, data);
            Assert.That(bus.ParityRead(), Is.False, "a plain data write lets go of the parity line");
        }

        /// <summary>
        /// S1 4.6, p.27: the parity line is one more line of the data bus; it is true while any device
        /// drives it, and a device can drive it apart from its data lines.
        /// </summary>
        [Test]
        public void ParityLine_IsTrueWhileAnyDeviceDrivesIt()
        {
            SCSIBus bus = new();
            Watcher a = new(bus, 1, null, "a");
            Watcher b = new(bus, 2, null, "b");
            bus.DataWrite(a.BusSlot, 0x0F);

            bus.ParityWrite(a.BusSlot, true);
            bus.ParityWrite(b.BusSlot, true);
            bus.ParityWrite(a.BusSlot, false);
            Assert.That(bus.ParityRead(), Is.True);
            Assert.That(bus.DataRead(), Is.EqualTo(0x0F), "the data lines stay");
            Assert.That(bus.ParityIsGood(), Is.True, "four data lines and the parity line");

            bus.ParityWrite(b.BusSlot, false);
            Assert.That(bus.ParityRead(), Is.False);
            Assert.That(bus.ParityIsGood(), Is.False);
        }

        /// <summary>
        /// Who is told of a change, and in what order: first the listeners of the activity event, then
        /// the monitor, then every device but the one that made the change, in the order they were put
        /// on the bus, each only when a line it watches changed (rule of this program; chips and the
        /// trace rely on it).
        /// </summary>
        [Test]
        public void Change_IsToldToListenersThenMonitorThenTheWatchingDevicesInOrder()
        {
            SCSIBus bus = new();
            StringBuilder log = new();
            Watcher a = new(bus, 1, log, "a");
            Watcher b = new(bus, 2, log, "b");
            Watcher c = new(bus, 3, log, "c");
            Watcher d = new(bus, 4, log, "d");
            a.Watch(SCSIControl.Busy);
            b.Watch(SCSIControl.Busy);
            c.Watch(SCSIControl.Select);
            d.Watch(SCSIControl.All);
            Teller teller = new(log);
            bus.OnBusActivity += teller.OnActivity;
            bus.AttachMonitor(teller);

            b.Drive(SCSIControl.Busy, SCSIControl.Busy);

            Assert.That(log.ToString(), Is.EqualTo("event monitor a d "));
        }

        /// <summary>
        /// Nobody is told when the lines of the bus stay as they were, when only data lines change,
        /// or when a device changes what it watches (rule of this program).
        /// </summary>
        [Test]
        public void NoChangeOfTheControlLines_TellsNobody()
        {
            SCSIBus bus = new();
            StringBuilder log = new();
            Watcher a = new(bus, 1, log, "a");
            Watcher b = new(bus, 2, log, "b");
            a.Watch(SCSIControl.All);
            b.Drive(SCSIControl.Busy, SCSIControl.Busy);
            log.Clear();
            Teller teller = new(log);
            bus.OnBusActivity += teller.OnActivity;
            bus.AttachMonitor(teller);

            a.Drive(SCSIControl.Busy, SCSIControl.Busy);
            a.Drive(None, SCSIControl.Busy);
            bus.DataWrite(b.BusSlot, 0x55);
            a.Watch(SCSIControl.Select);

            Assert.That(log.ToString(), Is.Empty);
        }

        /// <summary>
        /// A device that answers a change with a change of its own: the second change is told in
        /// full, to everybody, before the first change is told to the next device (rule of this
        /// program).
        /// </summary>
        [Test]
        public void ChangeInsideAChange_IsToldInFullFirst()
        {
            SCSIBus bus = new();
            StringBuilder log = new();
            Watcher a = new(bus, 1, log, "a");
            Watcher b = new(bus, 2, log, "b");
            Watcher c = new(bus, 3, log, "c");
            a.Watch(SCSIControl.All);
            b.Watch(SCSIControl.All);
            c.Watch(SCSIControl.All);
            a.AnswerSelWith = SCSIControl.Busy;

            c.Drive(SCSIControl.Select, SCSIControl.Select);

            // c raises SEL: a is told and raises BSY; that is told to b and c; then b hears of SEL.
            Assert.That(log.ToString(), Is.EqualTo("a b c b "));
            Assert.That((SCSIControl)bus.ControlRead(), Is.EqualTo(SCSIControl.Select | SCSIControl.Busy));
        }

        /// <summary>
        /// The bus has 16 places. A place that a device left is given to the next device, and a
        /// 17th device gets no place (rule of this program).
        /// </summary>
        [Test]
        public void Place_ThatWasLeft_IsUsedAgain()
        {
            SCSIBus bus = new();
            Watcher[] all = new Watcher[16];
            for (int i = 0; i < 16; i++)
            {
                all[i] = new Watcher(bus, (byte)(i & 7), null, "w");
                Assert.That(all[i].BusSlot, Is.EqualTo(i));
            }

            Assert.That(bus.AddDevice(all[0]), Is.EqualTo(-1), "the bus is full");

            bus.RemoveDevice(all[5]);
            Assert.That(all[5].BusSlot, Is.EqualTo(-1));

            Watcher late = new(bus, 0, null, "late");
            Assert.That(late.BusSlot, Is.EqualTo(5));
        }

        /// <summary>
        /// A device that is taken off the bus drives nothing any more, and the others are told
        /// (S2 5.6, p.32: a line nobody drives is false).
        /// </summary>
        [Test]
        public void DeviceTakenOffTheBus_LetsGoOfItsLines()
        {
            SCSIBus bus = new();
            StringBuilder log = new();
            Watcher a = new(bus, 1, log, "a");
            Watcher b = new(bus, 2, log, "b");
            a.Watch(SCSIControl.All);
            b.Drive(SCSIControl.Busy | SCSIControl.Request, SCSIControl.All);
            bus.DataWrite(b.BusSlot, 0xAA);
            log.Clear();

            bus.RemoveDevice(b);

            Assert.That(bus.ControlRead(), Is.Zero);
            Assert.That(bus.DataRead(), Is.Zero);
            Assert.That(log.ToString(), Is.EqualTo("a "));
        }

        /// <summary>
        /// A device that came later into a place that was left is told after the devices that were
        /// there before it: the order is the order of coming, not the number of the place (rule of
        /// this program).
        /// </summary>
        [Test]
        public void DeviceInAPlaceThatWasLeft_IsToldLast()
        {
            SCSIBus bus = new();
            StringBuilder log = new();
            Watcher a = new(bus, 1, log, "a");
            Watcher b = new(bus, 2, log, "b");
            Watcher c = new(bus, 3, log, "c");
            bus.RemoveDevice(a);
            Watcher d = new(bus, 4, log, "d");
            b.Watch(SCSIControl.All);
            d.Watch(SCSIControl.All);
            Assert.That(d.BusSlot, Is.Zero);

            c.Drive(SCSIControl.Busy, SCSIControl.Busy);

            Assert.That(log.ToString(), Is.EqualTo("b d "));
        }

        /// <summary>
        /// One call for a number of clocks does what that number of single clocks does, for devices
        /// that count clocks down and for a device that wants every clock (rule of this program).
        /// </summary>
        /// <param name="clocks">
        /// The number of clocks gone through, once in one call and once one by one.
        /// </param>
        [TestCase(1)]
        [TestCase(7)]
        [TestCase(250)]
        public void Run_DoesWhatAsManySingleClocksDo(int clocks)
        {
            SCSIBus single = new();
            SCSIBus many = new();
            Counter s1 = new(single, 1, 5);
            Counter s2 = new(single, 2, 64);
            Counter m1 = new(many, 1, 5);
            Counter m2 = new(many, 2, 64);

            for (int i = 0; i < clocks; i++)
            {
                single.Clock();
            }

            many.Run(clocks);

            Assert.That(m1.Fired, Is.EqualTo(s1.Fired));
            Assert.That(m1.Left, Is.EqualTo(s1.Left));
            Assert.That(m2.Fired, Is.EqualTo(s2.Fired));
            Assert.That(m2.Left, Is.EqualTo(s2.Left));
            Assert.That(many.ClocksUntilWork(), Is.EqualTo(single.ClocksUntilWork()));
        }

        /// <summary>
        /// A bus whose devices all wait for a line has no work at any clock, and says so (rule of
        /// this program).
        /// </summary>
        [Test]
        public void ClocksUntilWork_OfABusOfWaitingTargets_IsNever()
        {
            SCSIBus bus = new();
            _ = new HandTarget(bus, 1);
            _ = new HandTarget(bus, 2);

            Assert.That(bus.ClocksUntilWork(), Is.EqualTo(long.MaxValue));
        }

        private sealed class Teller : IScsiBusMonitor
        {
            private readonly StringBuilder _log;

            internal Teller(StringBuilder log)
            {
                _log = log;
            }

            public void OnBusEdge(SCSIControl previous, SCSIControl current, byte data)
            {
                _log.Append("monitor ");
            }

            internal void OnActivity(SCSIControl previous, SCSIControl current, byte data)
            {
                _log.Append("event ");
            }
        }

        private sealed class Watcher : SCSIDevice
        {
            private readonly StringBuilder? _log;
            private readonly string _name;

            internal Watcher(SCSIBus bus, byte id, StringBuilder? log, string name)
                : base(bus, id)
            {
                _log = log;
                _name = name;
            }

            internal SCSIControl AnswerSelWith { get; set; }

            public override void DeviceStart()
            {
            }

            public override void DeviceReset()
            {
            }

            public override void ControlLinesChanged()
            {
                _log?.Append(_name).Append(' ');
                if (AnswerSelWith != 0 && (Bus.ControlRead() & (uint)SCSIControl.Select) != 0)
                {
                    SCSIControl answer = AnswerSelWith;
                    AnswerSelWith = 0;
                    Drive(answer, answer);
                }
            }

            internal void Drive(SCSIControl lines, SCSIControl mask)
            {
                Bus.ControlWrite(BusSlot, lines, mask);
            }

            internal void Watch(SCSIControl lines)
            {
                Bus.ControlWait(BusSlot, lines, SCSIControl.All);
            }
        }

        private sealed class Counter : SCSIDevice
        {
            private readonly long _period;

            internal Counter(SCSIBus bus, byte id, long period)
                : base(bus, id)
            {
                _period = period;
                Left = period;
            }

            internal long Left { get; private set; }

            internal int Fired { get; private set; }

            public override void DeviceStart()
            {
            }

            public override void DeviceReset()
            {
            }

            public override void ControlLinesChanged()
            {
            }

            internal override void Clock()
            {
                if (--Left == 0)
                {
                    Fired++;
                    Left = _period;
                }
            }

            internal override long ClocksUntilStep()
            {
                return Left;
            }

            internal override void SkipClocks(long clocks)
            {
                Left -= clocks;
            }
        }
    }
}
