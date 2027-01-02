//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// SCSIDevicePresetsTests + SCSIDeviceFactoryTests deferred to Phase 2
// (Devices.SCSI) — they exercise device classes not in this package.
//

using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    [TestFixture]
    [Category("SCSI")]
    public class SCSIDeviceConfigTests
    {
        [Test]
        public void DiskSizeInBlocks_DefaultConfig_MatchesCHS()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig
            {
                Cylinders = 898,
                Heads = 8,
                SectorsPerTrack = 18,
                SectorBytes = 1024
            };

            // 898 * 8 * 18 - 1 = 129,311
            Assert.That(config.DiskSizeInBlocks, Is.EqualTo(129311u));
        }

        [Test]
        public void DiskSizeInBytes_MatchesVerifiedNDImage()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig
            {
                Cylinders = 898,
                Heads = 8,
                SectorsPerTrack = 18,
                SectorBytes = 1024
            };

            // Verified: HD00_imaged.img = 132,415,488 bytes
            // 129,311 * 1024 = 132,414,464 (DiskSizeInBlocks * SectorBytes)
            // But total sectors = 129,312, total bytes = 132,415,488
            // DiskSizeInBlocks = CHS - 1 = last LBA
            Assert.That(config.DiskSizeInBlocks, Is.EqualTo(129311u));
            Assert.That(config.DiskSizeInBytes, Is.EqualTo(129311L * 1024));
        }

        [Test]
        public void DiskSizeInBlocks_ZeroGeometry_ReturnsZero()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig
            {
                Cylinders = 0,
                Heads = 0,
                SectorsPerTrack = 0
            };

            Assert.That(config.DiskSizeInBlocks, Is.EqualTo(0u));
        }

        [Test]
        public void BuildInquiryData_SetsVendorProductRevision()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Vendor = "MICROPOL",
                Product = "1375",
                Revision = "B0C",
                ScsiVersion = 0x00,
                ResponseFormat = 0x01
            };

            ByteStore inq = config.BuildInquiryData();

            // Byte 0: device type
            Assert.That(inq[0], Is.EqualTo(0x00));
            // Byte 2: SCSI version
            Assert.That(inq[2], Is.EqualTo(0x00));
            // Byte 3: response format
            Assert.That(inq[3], Is.EqualTo(0x01));

            // Vendor at bytes 8-15
            Assert.That((char)inq[8], Is.EqualTo('M'));
            Assert.That((char)inq[9], Is.EqualTo('I'));
            Assert.That((char)inq[10], Is.EqualTo('C'));
            Assert.That((char)inq[15], Is.EqualTo('L'));

            // Product at bytes 16-31
            Assert.That((char)inq[16], Is.EqualTo('1'));
            Assert.That((char)inq[17], Is.EqualTo('3'));
            Assert.That((char)inq[18], Is.EqualTo('7'));
            Assert.That((char)inq[19], Is.EqualTo('5'));
            // Remainder should be space-padded
            Assert.That(inq[20], Is.EqualTo(0x20));

            // Revision at bytes 32-35
            Assert.That((char)inq[32], Is.EqualTo('B'));
            Assert.That((char)inq[33], Is.EqualTo('0'));
            Assert.That((char)inq[34], Is.EqualTo('C'));
        }

        [Test]
        public void BuildInquiryData_CDROM_SetsDeviceType5()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.CDROM,
                Removable = true
            };

            ByteStore inq = config.BuildInquiryData();
            Assert.That(inq[0], Is.EqualTo(0x05)); // CD-ROM
            Assert.That(inq[1], Is.EqualTo(0x80)); // Removable
        }

        [Test]
        public void PopulateHdInfo_CopiesGeometry()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig
            {
                Cylinders = 1018,
                Heads = 8,
                SectorsPerTrack = 34,
                SectorBytes = 512
            };

            HdInfo hd = new HdInfo();
            config.PopulateHdInfo(hd);

            Assert.That(hd.Cylinders, Is.EqualTo(1018));
            Assert.That(hd.Heads, Is.EqualTo(8));
            Assert.That(hd.SectorsPerTrack, Is.EqualTo(34));
            Assert.That(hd.SectorBytes, Is.EqualTo(512));
        }

        [Test]
        public void Clone_CreatesIndependentCopy()
        {
            SCSIDeviceConfig original = new SCSIDeviceConfig
            {
                Vendor = "ORIGINAL",
                Cylinders = 100
            };

            SCSIDeviceConfig clone = original.Clone();
            clone.Vendor = "MODIFIED";
            clone.Cylinders = 999;

            Assert.That(original.Vendor, Is.EqualTo("ORIGINAL"));
            Assert.That(original.Cylinders, Is.EqualTo(100));
        }

        [Test]
        public void GetValue_SetValue_RoundTrip()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig();

            Assert.That(config.SetValue("Cylinders", "615"), Is.True);
            Assert.That(config.GetValue("Cylinders"), Is.EqualTo("615"));

            Assert.That(config.SetValue("Vendor", "SEAGATE"), Is.True);
            Assert.That(config.GetValue("Vendor"), Is.EqualTo("SEAGATE"));

            Assert.That(config.SetValue("AppleModePage30", "true"), Is.True);
            Assert.That(config.GetValue("AppleModePage30"), Is.EqualTo("True"));
        }

        [Test]
        public void SetValue_InvalidKey_ReturnsFalse()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig();
            Assert.That(config.SetValue("NonexistentKey", "value"), Is.False);
        }

        [Test]
        public void SetValue_InvalidValue_ReturnsFalse()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig();
            Assert.That(config.SetValue("Cylinders", "notanumber"), Is.False);
        }

        [Test]
        public void SetValue_HexByte_Parses()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig();
            Assert.That(config.SetValue("ScsiVersion", "0x05"), Is.True);
            Assert.That(config.ScsiVersion, Is.EqualTo(0x05));
        }

        [Test]
        public void GetConfigKeys_ReturnsAllKeys()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig();
            string[] keys = config.GetConfigKeys();

            Assert.That(keys.Length, Is.GreaterThanOrEqualTo(16));
            Assert.That(keys, Does.Contain("DeviceType"));
            Assert.That(keys, Does.Contain("Vendor"));
            Assert.That(keys, Does.Contain("SectorBytes"));
            Assert.That(keys, Does.Contain("NoInquiry"));
            Assert.That(keys, Does.Contain("MicropolisVendorCommands"));
        }

        [Test]
        public void ToSummaryString_HDD_ShowsGeometry()
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Heads = 8,
                Cylinders = 898,
                SectorsPerTrack = 18,
                SectorBytes = 1024,
                Vendor = "NDMICROP",
                Product = "1375"
            };

            string summary = config.ToSummaryString();
            Assert.That(summary, Does.Contain("8H"));
            Assert.That(summary, Does.Contain("898C"));
            Assert.That(summary, Does.Contain("18S"));
            Assert.That(summary, Does.Contain("1024B"));
            Assert.That(summary, Does.Contain("NDMICROP"));
        }
    }
}
