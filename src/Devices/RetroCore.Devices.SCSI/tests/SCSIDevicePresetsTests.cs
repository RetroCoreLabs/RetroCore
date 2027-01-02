//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported verbatim from Emulated.Tests\SCSI\SCSIDeviceConfigTests.cs
// (SCSIDevicePresetsTests fixture, lines 231-374). The two assertions
// that referenced SCSIHDDMicropolis.MicropolisType moved to use the
// SCSIHDDMicropolisPresets bridge that lives in Devices.SCSI.
//

using RetroCore.Buses.SCSI;
using NUnit.Framework;

namespace RetroCore.Devices.SCSI.Tests
{
    [TestFixture]
    [Category("SCSI")]
    public class SCSIDevicePresetsTests
    {
        [Test]
        public void Micropolis1375ND_MatchesVerifiedCapacity()
        {
            SCSIDeviceConfig config = SCSIDevicePresets.Micropolis1375NorskData;

            Assert.That(config.Cylinders, Is.EqualTo(898));
            Assert.That(config.Heads, Is.EqualTo(8));
            Assert.That(config.SectorsPerTrack, Is.EqualTo(18));
            Assert.That(config.SectorBytes, Is.EqualTo(1024));
            Assert.That(config.Vendor, Is.EqualTo("NDMICROP"));
            Assert.That(config.Product, Is.EqualTo("1375"));
            Assert.That(config.Revision, Is.EqualTo("B0C"));

            // Verified: 898 * 8 * 18 = 129,312 total sectors
            // Last LBA = 129,311
            Assert.That(config.DiskSizeInBlocks, Is.EqualTo(129311u));

            // Verified: image = 132,415,488 bytes = 129,312 * 1024
            // Note: DiskSizeInBytes = DiskSizeInBlocks * SectorBytes = 129,311 * 1024
            // The image includes the last sector (block 129,311), so total = 129,312 * 1024
        }

        [Test]
        public void Micropolis1375_StandardGeometry()
        {
            SCSIDeviceConfig config = SCSIDevicePresets.Micropolis1375;

            Assert.That(config.Cylinders, Is.EqualTo(898));
            Assert.That(config.Heads, Is.EqualTo(8));
            Assert.That(config.SectorsPerTrack, Is.EqualTo(36));
            Assert.That(config.SectorBytes, Is.EqualTo(512));
            Assert.That(config.Vendor, Is.EqualTo("MICROPOL"));
        }

        [Test]
        public void Micropolis1375_NDAndStandard_SameBytesPerTrack()
        {
            SCSIDeviceConfig nd = SCSIDevicePresets.Micropolis1375NorskData;
            SCSIDeviceConfig std = SCSIDevicePresets.Micropolis1375;

            int ndBytesPerTrack = nd.SectorsPerTrack * nd.SectorBytes;
            int stdBytesPerTrack = std.SectorsPerTrack * std.SectorBytes;

            // 18 * 1024 = 36 * 512 = 18,432
            Assert.That(ndBytesPerTrack, Is.EqualTo(stdBytesPerTrack));
            Assert.That(ndBytesPerTrack, Is.EqualTo(18432));
        }

        [Test]
        public void Micropolis1355_Sun2Geometry()
        {
            SCSIDeviceConfig config = SCSIDevicePresets.Micropolis1355;

            Assert.That(config.Cylinders, Is.EqualTo(1018));
            Assert.That(config.Heads, Is.EqualTo(8));
            Assert.That(config.SectorsPerTrack, Is.EqualTo(34));
            Assert.That(config.SectorBytes, Is.EqualTo(512));
            Assert.That(config.Revision, Is.EqualTo(""));
        }

        [Test]
        [Obsolete("Tests a class that is obsolete itself: SCSIHDDMicropolisPresets is obsolete")]
        public void FromMicropolisType_MapsAllVariants()
        {
            SCSIDeviceConfig m1375 = SCSIHDDMicropolisPresets.FromMicropolisType(SCSIHDDMicropolis.MicropolisType.Micropolis1375);
            Assert.That(m1375.SectorsPerTrack, Is.EqualTo(36));
            Assert.That(m1375.SectorBytes, Is.EqualTo(512));

            SCSIDeviceConfig m1375nd = SCSIHDDMicropolisPresets.FromMicropolisType(SCSIHDDMicropolis.MicropolisType.Micropolis1375NorskData);
            Assert.That(m1375nd.SectorsPerTrack, Is.EqualTo(18));
            Assert.That(m1375nd.SectorBytes, Is.EqualTo(1024));

            SCSIDeviceConfig m1355 = SCSIHDDMicropolisPresets.FromMicropolisType(SCSIHDDMicropolis.MicropolisType.Micropolis1355);
            Assert.That(m1355.Cylinders, Is.EqualTo(1018));
        }

        [Test]
        public void GetPreset_CaseInsensitive()
        {
            SCSIDeviceConfig? config = SCSIDevicePresets.GetPreset("micropolis1355");
            Assert.That(config, Is.Not.Null);
            Assert.That(config!.Cylinders, Is.EqualTo(1018));
        }

        [Test]
        public void GetPreset_Unknown_ReturnsNull()
        {
            SCSIDeviceConfig? config = SCSIDevicePresets.GetPreset("NoSuchDrive");
            Assert.That(config, Is.Null);
        }

        [Test]
        public void GetPresetNames_ReturnsAllPresets()
        {
            string[] names = SCSIDevicePresets.GetPresetNames();
            Assert.That(names.Length, Is.GreaterThanOrEqualTo(15));
            Assert.That(names, Does.Contain("Micropolis1375"));
            Assert.That(names, Does.Contain("Micropolis1375_ND"));
            Assert.That(names, Does.Contain("GenericCDROM"));
            Assert.That(names, Does.Contain("EmulexMT02"));
        }

        [Test]
        public void GetPreset_ReturnsClone_NotReference()
        {
            SCSIDeviceConfig? a = SCSIDevicePresets.GetPreset("Micropolis1375");
            SCSIDeviceConfig? b = SCSIDevicePresets.GetPreset("Micropolis1375");

            a!.Vendor = "MODIFIED";
            Assert.That(b!.Vendor, Is.EqualTo("MICROPOL"));
        }

        /// <summary>
        /// The plain disk has two names. A machine that is no Sun shows GenericDisk, and behaves the same.
        /// </summary>
        [Test]
        public void GenericDisk_IsThePlainDiskUnderANeutralName()
        {
            SCSIDeviceConfig? disk = SCSIDevicePresets.GetPreset("GenericDisk");
            Assert.That(disk, Is.Not.Null);
            Assert.That(disk!.CapacityFromImage, Is.True);
            Assert.That(disk.Vendor, Is.EqualTo(SCSIDevicePresets.Sun3Disk.Vendor));
            Assert.That(disk.Product, Is.EqualTo(SCSIDevicePresets.Sun3Disk.Product));
        }

        [Test]
        public void GenericCDROM_HasCorrectType()
        {
            SCSIDeviceConfig config = SCSIDevicePresets.GenericCDROM;
            Assert.That(config.DeviceType, Is.EqualTo(SCSIDeviceType.CDROM));
            Assert.That(config.Removable, Is.True);
            Assert.That(config.SectorBytes, Is.EqualTo(2048));
        }

        [Test]
        public void EmulexMT02_HasFixedBlocks()
        {
            SCSIDeviceConfig config = SCSIDevicePresets.EmulexMT02;
            Assert.That(config.DeviceType, Is.EqualTo(SCSIDeviceType.Tape));
            Assert.That(config.FixedBlockOnly, Is.True);
            Assert.That(config.WriteProtected, Is.True);
            Assert.That(config.DensityCode, Is.EqualTo(0x05)); // QIC-24
            Assert.That(config.SectorBytes, Is.EqualTo(512));
        }

        [Test]
        public void AdaptecACB4000_NoInquiry()
        {
            SCSIDeviceConfig config = SCSIDevicePresets.AdaptecACB4000;
            Assert.That(config.NoInquiry, Is.True);
            Assert.That(config.NonExtendedSense, Is.True);
            Assert.That(config.CapacityFromImage, Is.True);
        }
    }
}
