//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Atari.ACSI;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.ACSI
{
    /// <summary>
    /// Tests for <see cref="AtariSTAcsiController"/> — the ACSI hard-disk target's
    /// SCSI command decode + block-storage servicing, driven directly (no DMA) so
    /// the command layer is verified in isolation.
    /// </summary>
    [TestFixture]
    public class AtariSTAcsiControllerTests
    {
        private const int Sector = AtariSTAcsiController.SectorSize;

        private AtariSTAcsiController _acsi = null!;
        private byte[] _disk = null!;
        private bool _mounted;
        private bool _writeProtected;

        [SetUp]
        public void SetUp()
        {
            // 1 MB synthetic disk: each sector's first byte = its LBA (mod 256),
            // so a read-back is easy to verify.
            _disk = new byte[1024 * 1024];
            for (int lba = 0; lba < _disk.Length / Sector; lba++)
                _disk[lba * Sector] = (byte)lba;
            _mounted = true;
            _writeProtected = false;

            _acsi = new AtariSTAcsiController("TEST-ACSI");
            _acsi.WireStorageCallbacks(
                "acsi0",
                readBlock: (id, dev, pos, count) =>
                {
                    byte[] buf = new byte[count];
                    Array.Copy(_disk, pos, buf, 0, Math.Min(count, _disk.Length - pos));
                    return buf;
                },
                writeBlock: (id, dev, pos, data) => Array.Copy(data, 0, _disk, pos, data.Length),
                isMounted: (id, dev) => _mounted && dev == 0,
                deviceInfo: (id, dev) => new DeviceInfo { Size = _disk.Length, IsReadOnly = _writeProtected });
        }

        [Test]
        public void IsPresent_TrueForMountedTarget0_FalseOtherwise()
        {
            Assert.That(_acsi.IsPresent(0), Is.True, "target 0 with a mounted image is present");
            Assert.That(_acsi.IsPresent(1), Is.False, "only target 0 is populated");

            _mounted = false;
            Assert.That(_acsi.IsPresent(0), Is.False, "an unmounted target 0 is absent");
        }

        [Test]
        public void TestUnitReady_GoodWhenMounted()
        {
            byte status = _acsi.Execute(new byte[] { 0x00, 0, 0, 0, 0, 0 }, 6);
            Assert.That(status, Is.EqualTo(AtariSTAcsiController.StatusGood));
        }

        /// <summary>
        /// A write to a write-protected disk ends with sense key 7, data protect, and code 27h, write
        /// protected (SCSI-2), and changes nothing.
        /// </summary>
        [Test]
        public void Write6_OnAWriteProtectedDisk_IsRefused()
        {
            _writeProtected = true;
            byte[] before = (byte[])_disk.Clone();
            _acsi.LoadHostWriteData(new byte[Sector]);

            Assert.That(_acsi.Execute(new byte[] { 0x0A, 0x00, 0x00, 0x05, 0x01, 0x00 }, 6), Is.EqualTo(AtariSTAcsiController.StatusCheckCondition));
            Assert.That(_disk, Is.EqualTo(before));

            Assert.That(_acsi.Execute(new byte[] { 0x03, 0x00, 0x00, 0x00, 0x10, 0x00 }, 6), Is.EqualTo(AtariSTAcsiController.StatusGood));
            Assert.That(_acsi.ResponseData[2] & 0x0F, Is.EqualTo(0x07));
            Assert.That(_acsi.ResponseData[12], Is.EqualTo(0x27));
        }

        [Test]
        public void Read6_ReturnsRequestedSector()
        {
            // READ(6): opcode 0x08, LBA = 5, transfer length = 1 sector.
            byte[] cdb = { 0x08, 0x00, 0x00, 0x05, 0x01, 0x00 };
            byte status = _acsi.Execute(cdb, 6);

            Assert.That(status, Is.EqualTo(AtariSTAcsiController.StatusGood));
            Assert.That(_acsi.ResponseData.Length, Is.EqualTo(Sector), "one sector = 512 bytes");
            Assert.That(_acsi.ResponseData[0], Is.EqualTo((byte)5), "LBA 5's marker byte");
        }

        [Test]
        public void Read6_MultiSector_TransfersAllSectors()
        {
            // READ(6): LBA 10, 3 sectors.
            byte[] cdb = { 0x08, 0x00, 0x00, 0x0A, 0x03, 0x00 };
            byte status = _acsi.Execute(cdb, 6);

            Assert.That(status, Is.EqualTo(AtariSTAcsiController.StatusGood));
            Assert.That(_acsi.ResponseData.Length, Is.EqualTo(3 * Sector));
            Assert.That(_acsi.ResponseData[0], Is.EqualTo((byte)10));
            Assert.That(_acsi.ResponseData[Sector], Is.EqualTo((byte)11));
            Assert.That(_acsi.ResponseData[2 * Sector], Is.EqualTo((byte)12));
        }

        [Test]
        public void Read6_WhenAbsent_FailsWithCheckCondition()
        {
            _mounted = false;
            byte[] cdb = { 0x08, 0x00, 0x00, 0x00, 0x01, 0x00 };
            byte status = _acsi.Execute(cdb, 6);
            Assert.That(status, Is.EqualTo(AtariSTAcsiController.StatusCheckCondition));
        }

        [Test]
        public void Inquiry_ReportsDirectAccessDisk()
        {
            byte[] cdb = { 0x12, 0x00, 0x00, 0x00, 0x24, 0x00 }; // allocation length 36
            byte status = _acsi.Execute(cdb, 6);

            Assert.That(status, Is.EqualTo(AtariSTAcsiController.StatusGood));
            Assert.That(_acsi.ResponseData.Length, Is.EqualTo(36));
            Assert.That(_acsi.ResponseData[0], Is.EqualTo((byte)0x00), "peripheral device type 0 = direct-access disk");
            Assert.That(_acsi.ResponseData[1] & 0x80, Is.EqualTo(0), "RMB clear (fixed disk)");
        }

        [Test]
        public void ReadCapacity_ViaIcdPrefix_ReportsLastLbaAndBlockSize()
        {
            // READ CAPACITY (0x25) is a 10-byte command, so EmuTOS sends it with
            // the ICD 0x1f prefix: [0x1f][0x25][8 more CDB bytes].
            byte[] cdb = { 0x1F, 0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            byte status = _acsi.Execute(cdb, 11);

            Assert.That(status, Is.EqualTo(AtariSTAcsiController.StatusGood));
            Assert.That(_acsi.ResponseData.Length, Is.EqualTo(8));

            // Last LBA = totalSectors - 1. 1 MB / 512 = 2048 sectors → last = 2047.
            ReadOnlySpan<byte> r = _acsi.ResponseData;
            uint lastLba = (uint)((r[0] << 24) | (r[1] << 16) | (r[2] << 8) | r[3]);
            uint blockSize = (uint)((r[4] << 24) | (r[5] << 16) | (r[6] << 8) | r[7]);
            Assert.That(lastLba, Is.EqualTo(2047u));
            Assert.That(blockSize, Is.EqualTo((uint)Sector));
        }

        [Test]
        public void DeviceNumberInTopBits_DoesNotCorruptOpcode()
        {
            // CDB[0] carries the device number in its top 3 bits; opcode is the low
            // 5 bits. A READ(6) to device 0 is 0x08; the controller must mask it.
            byte[] cdb = { 0x08, 0x00, 0x00, 0x01, 0x01, 0x00 };
            byte status = _acsi.Execute(cdb, 6);
            Assert.That(status, Is.EqualTo(AtariSTAcsiController.StatusGood));
            Assert.That(_acsi.ResponseData[0], Is.EqualTo((byte)1), "LBA 1 marker");
        }
    }
}
