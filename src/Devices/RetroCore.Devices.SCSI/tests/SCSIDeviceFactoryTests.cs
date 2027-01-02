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

        [Test]
        public void Create_HDD_ReturnsSCSIConfigurableHDD()
        {
            SCSIBus bus = CreateBus();
            SCSIDeviceConfig config = new SCSIDeviceConfig { DeviceType = SCSIDeviceType.HardDisk };
            SCSIFullDevice device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<SCSIConfigurableHDD>());
        }

        [Test]
        public void Create_RemovableHDD_ReturnsSCSIFloppy()
        {
            SCSIBus bus = CreateBus();
            SCSIDeviceConfig config = new SCSIDeviceConfig { DeviceType = SCSIDeviceType.HardDisk, Removable = true };
            SCSIFullDevice device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<SCSIFloppy>());
        }

        [Test]
        public void Create_CDROM_ReturnsSCSICDROM()
        {
            SCSIBus bus = CreateBus();
            SCSIDeviceConfig config = SCSIDevicePresets.GenericCDROM;
            SCSIFullDevice device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<SCSICDROM>());
        }

        [Test]
        public void Create_Tape_ReturnsSCSITape()
        {
            SCSIBus bus = CreateBus();
            SCSIDeviceConfig config = SCSIDevicePresets.GenericTape;
            SCSIFullDevice device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<SCSITape>());
        }

        [Test]
        [Obsolete("Tests a class that is obsolete itself: SCSIHDDMicropolisPresets is obsolete")]
        public void CreateFromMicropolisType_CreatesConfigurableHDD()
        {
            SCSIBus bus = CreateBus();
            SCSIFullDevice device = SCSIHDDMicropolisPresets.CreateFromMicropolisType(
                bus, 0, 0, SCSIHDDMicropolis.MicropolisType.Micropolis1355);
            Assert.That(device, Is.InstanceOf<SCSIConfigurableHDD>());

            ISCSIConfigurable? cfg = device as ISCSIConfigurable;
            Assert.That(cfg, Is.Not.Null);
            Assert.That(cfg!.Config.Cylinders, Is.EqualTo(1018));
        }

        [Test]
        public void Create_DeviceImplementsISCSIConfigurable()
        {
            SCSIBus bus = CreateBus();
            SCSIDeviceConfig config = SCSIDevicePresets.Micropolis1375NorskData;
            SCSIFullDevice device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<ISCSIConfigurable>());
        }

        [Test]
        public void Create_CDROM_ImplementsISCSIConfigurable()
        {
            SCSIBus bus = CreateBus();
            SCSIDeviceConfig config = SCSIDevicePresets.GenericCDROM;
            SCSIFullDevice device = SCSIDeviceFactory.Create(bus, 0, 0, config);
            Assert.That(device, Is.InstanceOf<ISCSIConfigurable>());
        }

        SCSIBus CreateBus() => new SCSIBus();
    }
}
