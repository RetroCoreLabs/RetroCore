//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Storage;
using RetroCore.Buses.ATA;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Devices.ATA.Tests
{
    /// <summary>
    /// A drive whose geometry is bigger than its image file (the PC/AT snaps a disk to a BIOS drive type
    /// and never grows the file): sectors past the end of the file read as zeros, a write there fails as
    /// a disk error, and a write to a read-only image fails as well. The backing is never written past
    /// its end.
    /// </summary>
    [TestFixture]
    [Category("ATA")]
    public class AtaHardDiskShortImageTests
    {
        // A drive is busy for AtaDevice.CommandBusyClocks channel clocks after a command is
        // written and carries it out only then (X3T10 791D Revision 4c, §7.2.13 and §9: BSY
        // is set within 400 ns of the Command-register write). Each command write below is
        // therefore followed by the clocks that let the busy time pass. Until 2026-11-08 the
        // model ran the command inside the write and these tests read the result at once.
        private const int DriveSectors = 256;
        private const int ImageSectors = 100;

        private AtaBus _bus = null!;
        private ShortStorage _storage = null!;

        /// <summary>
        /// A 256-sector drive over a 100-sector image.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _storage = new ShortStorage(ImageSectors);
            AtaHardDisk disk = new AtaHardDisk(AtaDiskConfig.FromSectors(DriveSectors, model: "RC HDD"), deviceId: 0);
            disk.WireStorageCallbacks("ata0", _storage.ReadBlock, _storage.WriteBlock, _storage.IsMounted, _storage.Info);
            _bus = new AtaBus();
            _bus.AttachDevice(disk, 0);
            _bus.Reset();
        }

        /// <summary>
        /// A sector inside the image reads its bytes.
        /// </summary>
        [Test]
        public void SectorInsideTheImage_ReadsItsBytes()
        {
            _storage.Data[50 * 512] = 0x34;
            _storage.Data[50 * 512 + 1] = 0x12;

            Issue(AtaCommand.ReadSectors, 50);

            Assert.That(_bus.ReadData(), Is.EqualTo((ushort)0x1234));
            Assert.That(Status() & AtaStatus.Error, Is.EqualTo(AtaStatus.None));
        }

        /// <summary>
        /// A sector of the drive past the end of the image reads as zeros, without an error, and the
        /// storage is never asked for bytes it does not have.
        /// </summary>
        [Test]
        public void SectorPastTheImage_ReadsZeros()
        {
            Issue(AtaCommand.ReadSectors, 150);

            Assert.That(Status() & AtaStatus.Error, Is.EqualTo(AtaStatus.None));
            for (int i = 0; i < 256; i++)
            {
                Assert.That(_bus.ReadData(), Is.EqualTo((ushort)0), "word " + i);
            }
            Assert.That(_storage.ReadsPastEnd, Is.EqualTo(0));
        }

        /// <summary>
        /// A write to a sector past the end of the image fails with "ID not found", and nothing is
        /// written to the storage.
        /// </summary>
        [Test]
        public void WritePastTheImage_IsADiskError()
        {
            Issue(AtaCommand.WriteSectors, 150);
            for (int i = 0; i < 256; i++) _bus.WriteData(0xBEEF);

            Assert.That(Status() & AtaStatus.Error, Is.EqualTo(AtaStatus.Error));
            Assert.That((AtaError)_bus.ReadRegister(AtaRegister.Error) & AtaError.IdNotFound, Is.EqualTo(AtaError.IdNotFound));
            Assert.That(_storage.Writes, Is.EqualTo(0));
        }

        /// <summary>
        /// A write inside the image still works.
        /// </summary>
        [Test]
        public void WriteInsideTheImage_IsStored()
        {
            Issue(AtaCommand.WriteSectors, 99);
            for (int i = 0; i < 256; i++) _bus.WriteData(0xBEEF);

            Assert.That(Status() & AtaStatus.Error, Is.EqualTo(AtaStatus.None));
            Assert.That(_storage.Data[99 * 512], Is.EqualTo(0xEF));
        }

        /// <summary>
        /// A write to a read-only image is aborted instead of throwing out of the drive.
        /// </summary>
        [Test]
        public void WriteToAReadOnlyImage_IsAborted()
        {
            _storage.ReadOnly = true;

            Issue(AtaCommand.WriteSectors, 10);
            for (int i = 0; i < 256; i++) _bus.WriteData(0xBEEF);

            Assert.That(Status() & AtaStatus.Error, Is.EqualTo(AtaStatus.Error));
            Assert.That((AtaError)_bus.ReadRegister(AtaRegister.Error) & AtaError.Aborted, Is.EqualTo(AtaError.Aborted));
            Assert.That(_storage.Writes, Is.EqualTo(0));
        }

        private AtaStatus Status() => (AtaStatus)_bus.ReadAltStatus();

        private void Issue(AtaCommand command, uint lba)
        {
            _bus.WriteRegister(AtaRegister.SectorCount, 1);
            _bus.WriteRegister(AtaRegister.LbaLow, (byte)(lba & 0xFF));
            _bus.WriteRegister(AtaRegister.LbaMid, (byte)((lba >> 8) & 0xFF));
            _bus.WriteRegister(AtaRegister.LbaHigh, (byte)((lba >> 16) & 0xFF));
            _bus.WriteRegister(AtaRegister.DriveHead, (byte)(0x40 | (int)((lba >> 24) & 0x0F)));
            _bus.WriteRegister(AtaRegister.Command, (byte)command);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
        }

        /// <summary>A storage stand-in that holds fewer sectors than the drive and refuses reads past its end, as a file does.</summary>
        private sealed class ShortStorage
        {
            public readonly byte[] Data;
            public bool ReadOnly;
            public int ReadsPastEnd;
            public int Writes;

            public ShortStorage(int sectors) => Data = new byte[sectors * 512];

            public byte[] ReadBlock(string controllerId, int unit, long position, int count)
            {
                if (position + count > Data.Length)
                {
                    ReadsPastEnd++;
                    throw new System.ArgumentOutOfRangeException(nameof(count), "read past the end of the image");
                }
                byte[] buf = new byte[count];
                System.Array.Copy(Data, (int)position, buf, 0, count);
                return buf;
            }

            public void WriteBlock(string controllerId, int unit, long position, byte[] data)
            {
                Writes++;
                System.Array.Copy(data, 0, Data, (int)position, data.Length);
            }

            public bool IsMounted(string controllerId, int unit) => true;

            public DeviceInfo? Info(string controllerId, int unit)
                => new DeviceInfo { Size = Data.Length, IsReadOnly = ReadOnly };
        }
    }
}
