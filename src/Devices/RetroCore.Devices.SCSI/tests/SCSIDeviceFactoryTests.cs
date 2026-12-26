//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported verbatim from Emulated.Tests\SCSI\SCSIDeviceConfigTests.cs
// (SCSIDeviceFactoryTests fixture, lines 376-448). Branches that touch
// SCSIFloppy / SCSICDROM / SCSITape / SCSIHDDMicropolis are temporarily
// disabled because those device classes land in subsequent Phase 2 steps
// (step 2: Floppy + HDD+Micropolis, step 3: CDROM, step 4: Tape+TapeFile).
// They will be re-enabled when each device class lands.
//

using RetroCore.Buses.SCSI;
using NUnit.Framework;

namespace RetroCore.Devices.SCSI.Tests
{
    [TestFixture]
    [Category("SCSI")]
    public class SCSIDeviceFactoryTests
    {
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            SCSIConfigurableHDDRegistration.Register();
            SCSIFloppyRegistration.Register();
            SCSICDROMRegistration.Register();
            SCSITapeRegistration.Register();
        }

        SCSIBus CreateBus() => new SCSIBus();

        [Test]
        public void Create_HDD_ReturnsSCSIConfigurableHDD()
        {
            var bus = CreateBus();
            var config = new SCSIDeviceConfig { DeviceType = SCSIDeviceType.HardDisk };
            var device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<SCSIConfigurableHDD>());
        }

        [Test]
        public void Create_RemovableHDD_ReturnsSCSIFloppy()
        {
            var bus = CreateBus();
            var config = new SCSIDeviceConfig { DeviceType = SCSIDeviceType.HardDisk, Removable = true };
            var device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<SCSIFloppy>());
        }

        [Test]
        public void Create_CDROM_ReturnsSCSICDROM()
        {
            var bus = CreateBus();
            var config = SCSIDevicePresets.GenericCDROM;
            var device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<SCSICDROM>());
        }

        [Test]
        public void Create_Tape_ReturnsSCSITape()
        {
            var bus = CreateBus();
            var config = SCSIDevicePresets.GenericTape;
            var device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<SCSITape>());
        }

        [Test]
#pragma warning disable CS0618
        public void CreateFromMicropolisType_CreatesConfigurableHDD()
        {
            var bus = CreateBus();
            var device = SCSIHDDMicropolisPresets.CreateFromMicropolisType(
                bus, 0, 0, SCSIHDDMicropolis.MicropolisType.MICORPOL_1355);
            Assert.That(device, Is.InstanceOf<SCSIConfigurableHDD>());

            var cfg = device as ISCSIConfigurable;
            Assert.That(cfg, Is.Not.Null);
            Assert.That(cfg!.Config.Cylinders, Is.EqualTo(1018));
        }
#pragma warning restore CS0618

        [Test]
        public void Create_DeviceImplementsISCSIConfigurable()
        {
            var bus = CreateBus();
            var config = SCSIDevicePresets.Micropolis1375_ND;
            var device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<ISCSIConfigurable>());
        }

        [Test]
        public void Create_CDROM_ImplementsISCSIConfigurable()
        {
            var bus = CreateBus();
            var config = SCSIDevicePresets.GenericCDROM;
            var device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<ISCSIConfigurable>());
        }
    }
}
