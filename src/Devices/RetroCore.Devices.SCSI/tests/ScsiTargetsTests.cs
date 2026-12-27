//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// <see cref="ScsiTargets"/>, the device handling every host adapter shares, with real disks.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class ScsiTargetsTests
    {
        private SCSIBus _bus = null!;
        private ScsiTargets _targets = null!;

        /// <summary>
        /// Makes the disks known; a test runner may not have loaded their package yet.
        /// </summary>
        [OneTimeSetUp]
        public void RegisterDisks() => SCSIConfigurableHDDRegistration.Register();

        /// <summary>
        /// Starts each test with an empty bus.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();
            _targets = new ScsiTargets(_bus, 7);
        }

        /// <summary>
        /// A device is there after Create and gone after Remove, and only at its own address.
        /// </summary>
        [Test]
        public void CreateAndRemove()
        {
            _targets.Create(6, SCSIDevicePresets.Sun3Disk);
            Assert.That(_targets.Get(6), Is.Not.Null);
            Assert.That(_targets.Get(5), Is.Null);
            _targets.Remove(6);
            Assert.That(_targets.Get(6), Is.Null);
        }

        /// <summary>
        /// A removed device no longer answers a selection.
        /// </summary>
        [Test]
        public void RemovedDevice_IsOffTheBus()
        {
            _targets.Create(6, SCSIDevicePresets.Sun3Disk);
            Assert.That(AnswersSelection(6), Is.True);
            _targets.Remove(6);
            Assert.That(AnswersSelection(6), Is.False);
        }

        /// <summary>
        /// A second Create at the same address leaves the first device.
        /// </summary>
        [Test]
        public void Create_AtATakenAddress_ChangesNothing()
        {
            _targets.Create(2, SCSIDevicePresets.Sun3Disk);
            SCSIFullDevice? first = _targets.Get(2);
            _targets.Create(2, SCSIDevicePresets.Sun3Disk);
            Assert.That(_targets.Get(2), Is.SameAs(first));
        }

        /// <summary>
        /// Addresses outside the adapter's range are ignored.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        [TestCase(-1)]
        [TestCase(7)]
        public void AddressOutOfRange_IsIgnored(int address)
        {
            _targets.Create(address, SCSIDevicePresets.Sun3Disk);
            _targets.Remove(address);
            Assert.That(_targets.Get(address), Is.Null);
        }

        /// <summary>
        /// The machine's storage calls, the controller name and the unit reach a device made before the
        /// calls were given and one made after.
        /// </summary>
        [Test]
        public void StorageCalls_ReachEveryDevice()
        {
            BlockReadDelegate read = (controller, unit, offset, length) => new byte[length];
            BlockWriteDelegate write = (controller, unit, offset, data) => { };
            IsMountedDelegate mounted = (controller, unit) => true;
            DeviceInfoDelegate info = (controller, unit) => null;
            _targets.Create(1, SCSIDevicePresets.Sun3Disk);
            _targets.WireStorageCallbacks("scsi9", read, write, mounted, info);
            _targets.Create(4, SCSIDevicePresets.Sun3Disk);

            for (int i = 1; i <= 4; i += 3)
            {
                SCSIFullDevice device = _targets.Get(i)!;
                Assert.That(device.ControllerId, Is.EqualTo("scsi9"));
                Assert.That(device.DeviceUnit, Is.EqualTo(i));
                Assert.That(device.BlockReadCallback, Is.SameAs(read));
                Assert.That(device.BlockWriteCallback, Is.SameAs(write));
                Assert.That(device.IsMountedCallback, Is.SameAs(mounted));
                Assert.That(device.DeviceInfoCallback, Is.SameAs(info));
            }
            _targets.ControllerId = "other";
            Assert.That(_targets.Get(4)!.ControllerId, Is.EqualTo("other"));
        }

        private bool AnswersSelection(int address)
        {
            Selector selector = new Selector(_bus);
            _bus.DataWrite(selector.scsi_refid, (byte)(1 << address));
            _bus.ControlWrite(selector.scsi_refid, SCSIControl.S_SEL, SCSIControl.S_SEL);
            _bus.Run(10);
            bool busy = ((SCSIControl)_bus.ControlRead() & SCSIControl.S_BSY) != 0;
            _bus.RemoveDevice(selector);
            return busy;
        }

        private sealed class Selector : SCSIDevice
        {
            public Selector(SCSIBus bus)
                : base(bus, 7)
            {
            }

            public override void DeviceStart()
            {
            }

            public override void DeviceReset()
            {
            }

            public override void scsi_ctrl_changed()
            {
            }
        }
    }
}
