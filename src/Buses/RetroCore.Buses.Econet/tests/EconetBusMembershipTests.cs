//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.Econet.Aun;
using NUnit.Framework;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// Which bus a station is on: joining and leaving raise <see cref="EconetDevice.BusChanged"/>
    /// (the machine keeps its debug bus list from it), a removed station no longer sends on the bus
    /// it left, and a disposed <see cref="EconetUdpLink"/> takes its station off its bus.
    /// </summary>
    [TestFixture]
    public class EconetBusMembershipTests
    {
        /// <summary>
        /// A station that records the bus changes it is told about.
        /// </summary>
        private sealed class TestStation : EconetDevice
        {
            public readonly List<EconetBus?> Previous = new List<EconetBus?>();
            public readonly List<EconetBus?> Current = new List<EconetBus?>();

            public TestStation(int stationNumber) : base(stationNumber)
            {
                BusChanged += OnBusChanged;
            }

            public void Send(byte[] frame) => SendFrame(frame);

            protected override void OnFrameReceived(ReadOnlySpan<byte> frame)
            {
            }

            private void OnBusChanged(EconetBus? previous, EconetBus? current)
            {
                Previous.Add(previous);
                Current.Add(current);
            }
        }

        [Test]
        public void AddDevice_RaisesBusChanged_FromNoneToTheBus()
        {
            EconetBus bus = new EconetBus();
            TestStation station = new TestStation(1);

            bus.AddDevice(station);

            Assert.That(station.Current.Count, Is.EqualTo(1));
            Assert.That(station.Previous[0], Is.Null);
            Assert.That(station.Current[0], Is.SameAs(bus));
        }

        [Test]
        public void RemoveDevice_RaisesBusChanged_FromTheBusToNone()
        {
            EconetBus bus = new EconetBus();
            TestStation station = new TestStation(1);
            bus.AddDevice(station);

            bool removed = bus.RemoveDevice(station);

            Assert.That(removed, Is.True);
            Assert.That(station.Current.Count, Is.EqualTo(2));
            Assert.That(station.Previous[1], Is.SameAs(bus));
            Assert.That(station.Current[1], Is.Null);
        }

        [Test]
        public void RemoveDevice_StationNoLongerSendsOnTheBusItLeft()
        {
            // Before, RemoveDevice took the station out of the list but the station kept its
            // reference, so its next transmit was still routed on the old bus.
            EconetBus bus = new EconetBus();
            TestStation station = new TestStation(1);
            bus.AddDevice(station);
            int routed = 0;
            bus.OnFrameRouted += (src, dest, frame) => routed++;

            bus.RemoveDevice(station);
            station.Send(new byte[] { 2, 0, 1, 0, 0x80, 0x99 });

            Assert.That(routed, Is.EqualTo(0));
        }

        [Test]
        public void RemoveDevice_FromAnOldBus_LeavesTheStationOnItsNewBus()
        {
            EconetBus first = new EconetBus();
            EconetBus second = new EconetBus();
            TestStation station = new TestStation(1);
            first.AddDevice(station);
            second.AddDevice(station);
            int routedOnSecond = 0;
            second.OnFrameRouted += (src, dest, frame) => routedOnSecond++;

            first.RemoveDevice(station);
            station.Send(new byte[] { 2, 0, 1, 0, 0x80, 0x99 });

            Assert.That(station.Current.Count, Is.EqualTo(2), "only the two joins; leaving the old bus is no change");
            Assert.That(routedOnSecond, Is.EqualTo(1));
        }

        [Test]
        public void RemoveDevice_OfAStationNeverAdded_RaisesNothing()
        {
            EconetBus bus = new EconetBus();
            TestStation station = new TestStation(1);

            Assert.That(bus.RemoveDevice(station), Is.False);
            Assert.That(station.Current.Count, Is.EqualTo(0));
        }

        [Test]
        public void UdpLink_JoinsTheStation_AndDisposeTakesItOff()
        {
            EconetController station = new EconetController(5);
            List<EconetBus?> current = new List<EconetBus?>();
            station.BusChanged += (previous, now) => current.Add(now);

            EconetUdpLink link = new EconetUdpLink(station, 0, EconetWireFormat.Aun);
            EconetBus bus = link.Bus;
            link.Dispose();

            Assert.That(current.Count, Is.EqualTo(2));
            Assert.That(current[0], Is.SameAs(bus));
            Assert.That(current[1], Is.Null);
        }
    }
}
