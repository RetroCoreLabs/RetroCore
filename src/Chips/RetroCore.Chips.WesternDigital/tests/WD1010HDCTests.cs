//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.WesternDigital.HardDrive.WD1010;
using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Smoke tests for <see cref="WD1010HDC"/> — attach, status register
    /// packing, and sector-size geometry. Full read/write state-machine
    /// coverage is a follow-up (see README).
    /// </summary>
    [TestFixture]
    public class WD1010HDCTests
    {
        [Test]
        public void Construct_ReadyAndNotBusy()
        {
            WD1010HDC hdc = new WD1010HDC();
            Assert.That(hdc.DriveReady, Is.True);
            Assert.That(hdc.DriveBusy, Is.False);
        }

        [Test]
        public void StatusRegister_ReflectsReadyFlag()
        {
            WD1010HDC hdc = new WD1010HDC();
            // DRDY bit = 0x40, DriveReady default = true
            byte status = hdc.StatusRegister();
            Assert.That((status & 0x40), Is.EqualTo(0x40));
        }

        [Test]
        public void WireStorageCallbacks_AssignsControllerId()
        {
            WD1010HDC hdc = new WD1010HDC();
            hdc.WireStorageCallbacks(
                "hdd0",
                (controllerId, unit, position, count) => new byte[count],
                (controllerId, unit, position, data) => { },
                (controllerId, unit) => false,
                (controllerId, unit) => null);
            Assert.That(hdc.ControllerId, Is.EqualTo("hdd0"));
        }

        /// <summary>A write to a write-protected disk fails; it does not stop the machine.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WriteSector_OnAWriteProtectedDisk_Fails(bool writeProtected)
        {
            int written = 0;
            WD1010HDC hdc = new WD1010HDC();
            hdc.WireStorageCallbacks(
                "hdd0",
                (controllerId, unit, position, count) => new byte[count],
                (controllerId, unit, position, data) => written++,
                (controllerId, unit) => true,
                (controllerId, unit) => new RetroCore.Abstractions.Storage.DeviceInfo { Size = 1 << 20, IsReadOnly = writeProtected });

            hdc.Sector = 1;
            hdc.Command = 0x30;
            hdc.Execute();
            for (int i = 0; i < 512; i++) hdc.writeNextByte(0x5A);

            Assert.That(written, Is.EqualTo(writeProtected ? 0 : 1));
            Assert.That(hdc.DriveReady, Is.EqualTo(!writeProtected));
        }

        [Test]
        public void StorageSlotCount_IsTwoPhysicalDrives()
        {
            WD1010HDC hdc = new WD1010HDC();
            Assert.That(hdc.StorageSlotCount, Is.EqualTo(2));
        }

        [Test]
        public void CalculateMaxDiscSize_ReturnsExpectedGeometry()
        {
            WD1010HDC hdc = new WD1010HDC();
            long size = hdc.CalculateMaxDiscSize();
            // TotalDiskTracks (256) * TotalDiskSectors (16) * SectorSize (512) * MaxHeads (4)
            Assert.That(size, Is.EqualTo(256L * 16 * 512 * 4));
        }

        [Test]
        public void DataBuffer_InitializedWithSequentialBytes()
        {
            WD1010HDC hdc = new WD1010HDC();
            Assert.That(hdc.Data[0], Is.EqualTo((byte)0));
            Assert.That(hdc.Data[1], Is.EqualTo((byte)1));
            Assert.That(hdc.Data[255], Is.EqualTo((byte)255));
        }
    }
}
