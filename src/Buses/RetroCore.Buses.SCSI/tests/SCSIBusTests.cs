//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// Smoke tests for the SCSIBus device table and the SCSIDevice abstract
    /// surface. Bus protocol behaviour (REQ/ACK handshake, phase transitions,
    /// wired-OR control) lives in BusProtocolTests.cs.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class SCSIBusTests
    {
        [Test]
        public void AddDevice_ReturnsZeroBasedRefId()
        {
            SCSIBus bus = new();
            FakeDevice a = new(bus, scsiId: 0);
            FakeDevice b = new(bus, scsiId: 1);
            Assert.That(a.BusSlot, Is.EqualTo(0));
            Assert.That(b.BusSlot, Is.EqualTo(1));
        }

        [Test]
        public void AddDevice_BeyondMax_ReturnsMinusOne()
        {
            SCSIBus bus = new();
            // The bus has 16 slots; create 16 then attempt one more.
            FakeDevice[] devs = new FakeDevice[16];
            for (int i = 0; i < 16; i++)
                devs[i] = new FakeDevice(bus, scsiId: 0);
            int over = bus.AddDevice(new FakeDevice(noConnect: true));
            Assert.That(over, Is.EqualTo(-1));
        }

        [Test]
        public void Clock_FansOutToAllDevices()
        {
            SCSIBus bus = new();
            FakeDevice a = new(bus, scsiId: 0);
            FakeDevice b = new(bus, scsiId: 1);
            bus.Clock();
            bus.Clock();
            Assert.That(a.ClockCalls, Is.EqualTo(2));
            Assert.That(b.ClockCalls, Is.EqualTo(2));
        }

        [Test]
        public void SCSIDevice_AbstractDispatch_InvokesOverrides()
        {
            SCSIBus bus = new();
            FakeDevice dev = new(bus, scsiId: 2);
            dev.DeviceStart();
            dev.DeviceReset();
            dev.ControlLinesChanged();
            Assert.That(dev.StartCalls, Is.EqualTo(1));
            Assert.That(dev.ResetCalls, Is.EqualTo(1));
            Assert.That(dev.CtrlChangedCalls, Is.EqualTo(1));
        }

        [Test]
        public void RemoveDevice_ClearsRefId()
        {
            SCSIBus bus = new();
            FakeDevice dev = new(bus, scsiId: 3);
            Assert.That(dev.BusSlot, Is.GreaterThanOrEqualTo(0));
            TestHelpers.InvokeRemoveDevice(bus, dev);
            Assert.That(dev.BusSlot, Is.EqualTo(-1));
        }

        // Minimal concrete SCSIDevice for table-membership / dispatch testing.
        private sealed class FakeDevice : SCSIDevice
        {
            public int StartCalls;
            public int ResetCalls;
            public int CtrlChangedCalls;
            public int ClockCalls;

            public FakeDevice(SCSIBus bus, byte scsiId) : base(bus, scsiId) { DeviceName = "FAKE"; }

            // Constructor used only to push past the bus' 16-slot limit; never
            // connects to a real bus, so the abstract overrides are unused.
            public FakeDevice(bool noConnect) : base(new SCSIBus(), 0) { DeviceName = "FAKE"; }

            public override void DeviceStart() { StartCalls++; }
            public override void DeviceReset() { ResetCalls++; }
            public override void ControlLinesChanged() { CtrlChangedCalls++; }
            internal override void Clock() { ClockCalls++; }
        }

        private static class TestHelpers
        {
            public static void InvokeRemoveDevice(SCSIBus bus, SCSIDevice dev)
            {
                // Internal method on SCSIBus — accessible via InternalsVisibleTo.
                typeof(SCSIBus).GetMethod(
                    "RemoveDevice",
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(bus, new object[] { dev });
            }
        }
    }
}
