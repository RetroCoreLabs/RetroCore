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
    /// Exercises <see cref="AtaHardDisk"/> through an <see cref="AtaBus"/> with an
    /// in-memory backing store standing in for the machine's StorageManager — the
    /// sector path flows through the <see cref="IStorageCallbackReceiver"/>
    /// callbacks just as it would in a real machine.
    /// </summary>
    [TestFixture]
    [Category("ATA")]
    public class AtaHardDiskTests
    {
        // A drive is busy for AtaDevice.CommandBusyClocks channel clocks after a command is
        // written and carries it out only then (X3T10 791D Revision 4c, §7.2.13 and §9: BSY
        // is set within 400 ns of the Command-register write). Each command write below is
        // therefore followed by the clocks that let the busy time pass. Until 2026-11-08 the
        // model ran the command inside the write and these tests read the result at once.
        // A trivial StorageManager stand-in: a flat byte array addressed by the
        // (controllerId, unit, position) the device passes in.
        private sealed class FakeStorage
        {
            public readonly byte[] Data;
            public bool Mounted = true;

            public FakeStorage(int sectors) => Data = new byte[sectors * AtaDevice.SectorSize];

            public byte[] ReadBlock(string controllerId, int unit, long position, int count)
            {
                byte[] buf = new byte[count];
                System.Array.Copy(Data, (int)position, buf, 0, count);
                return buf;
            }

            public void WriteBlock(string controllerId, int unit, long position, byte[] data)
                => System.Array.Copy(data, 0, Data, (int)position, data.Length);

            public bool IsMounted(string controllerId, int unit) => Mounted;
            public DeviceInfo? DeviceInfo(string controllerId, int unit) => null;
        }

        private AtaBus _bus = null!;
        private AtaHardDisk _disk = null!;
        private FakeStorage _storage = null!;

        [SetUp]
        public void SetUp()
        {
            _storage = new FakeStorage(256); // 128 KB
            AtaDiskConfig config = AtaDiskConfig.FromSectors(256, model: "RC HDD");
            _disk = new AtaHardDisk(config, deviceId: 0);
            _disk.WireStorageCallbacks("ata0",
                _storage.ReadBlock, _storage.WriteBlock, _storage.IsMounted, _storage.DeviceInfo);

            _bus = new AtaBus();
            _bus.AttachDevice(_disk, 0);
            _bus.Reset();
        }

        private void IssueLbaCommand(AtaCommand command, uint lba, byte sectorCount)
        {
            _bus.WriteRegister(AtaRegister.SectorCount, sectorCount);
            _bus.WriteRegister(AtaRegister.LbaLow, (byte)(lba & 0xFF));
            _bus.WriteRegister(AtaRegister.LbaMid, (byte)((lba >> 8) & 0xFF));
            _bus.WriteRegister(AtaRegister.LbaHigh, (byte)((lba >> 16) & 0xFF));
            _bus.WriteRegister(AtaRegister.DriveHead, (byte)(0x40 | (int)((lba >> 24) & 0x0F)));
            _bus.WriteRegister(AtaRegister.Command, (byte)command);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
        }

        [Test]
        public void ReadSectors_PullsThroughStorageCallback()
        {
            // Prefill LBA 7 in the backing store.
            int baseOffset = 7 * AtaDevice.SectorSize;
            for (int b = 0; b < AtaDevice.SectorSize; b++)
                _storage.Data[baseOffset + b] = (byte)((b * 3 + 1) & 0xFF);

            IssueLbaCommand(AtaCommand.ReadSectors, lba: 7, sectorCount: 1);

            for (int i = 0; i < 256; i++)
            {
                ushort expected = (ushort)(_storage.Data[baseOffset + i * 2]
                                           | (_storage.Data[baseOffset + i * 2 + 1] << 8));
                Assert.That(_bus.ReadData(), Is.EqualTo(expected), $"word {i}");
            }
        }

        [Test]
        public void WriteSectors_PushesThroughStorageCallback()
        {
            IssueLbaCommand(AtaCommand.WriteSectors, lba: 4, sectorCount: 1);

            for (int i = 0; i < 256; i++)
                _bus.WriteData((ushort)(0x4000 + i));

            int baseOffset = 4 * AtaDevice.SectorSize;
            for (int i = 0; i < 256; i++)
            {
                ushort word = (ushort)(0x4000 + i);
                Assert.That(_storage.Data[baseOffset + i * 2], Is.EqualTo((byte)(word & 0xFF)), $"low byte {i}");
                Assert.That(_storage.Data[baseOffset + i * 2 + 1], Is.EqualTo((byte)(word >> 8)), $"high byte {i}");
            }
        }

        [Test]
        public void IdentifyDevice_ReportsConfiguredCapacity()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0x40);
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.IdentifyDevice);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));

            ushort[] id = new ushort[256];
            for (int i = 0; i < 256; i++) id[i] = _bus.ReadData();

            uint totalSectors = (uint)(id[60] | (id[61] << 16));
            Assert.That(totalSectors, Is.EqualTo(256u));
        }

        [Test]
        public void IsMounted_ReflectsStorageCallback()
        {
            Assert.That(_disk.IsMounted, Is.True);
            _storage.Mounted = false;
            Assert.That(_disk.IsMounted, Is.False);
        }

        [Test]
        public void UnmountedDrive_ReadsZeroFilled_WithoutCallback()
        {
            // A fresh disk with no callbacks wired must be inert (zeros), not fault.
            AtaHardDisk bare = new AtaHardDisk(AtaDiskConfig.FromSectors(64), deviceId: 0);
            AtaBus bus = new AtaBus();
            bus.AttachDevice(bare, 0);
            bus.Reset();

            bus.WriteRegister(AtaRegister.SectorCount, 1);
            bus.WriteRegister(AtaRegister.LbaLow, 0);
            bus.WriteRegister(AtaRegister.LbaMid, 0);
            bus.WriteRegister(AtaRegister.LbaHigh, 0);
            bus.WriteRegister(AtaRegister.DriveHead, 0x40);
            bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.ReadSectors);
            bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));

            Assert.That(bus.ReadData(), Is.EqualTo((ushort)0), "an unmounted drive should read zeros");
        }

        [Test]
        public void CompactFlash_IsAnAtaHardDisk_WithRemovableIdentity()
        {
            AtaDiskConfig cf = AtaDiskConfig.FromSectors(128, model: "RC CF CARD", removable: true);
            AtaCompactFlash card = new AtaCompactFlash(cf, deviceId: 0);
            Assert.That(card, Is.InstanceOf<AtaHardDisk>());
            Assert.That(card.Configuration.Removable, Is.True);
        }

        [Test]
        public void FromSectors_DerivesConventionalGeometry()
        {
            AtaDiskConfig cfg = AtaDiskConfig.FromSectors(16 * 63 * 100); // exactly 100 cylinders
            Assert.That(cfg.Heads, Is.EqualTo((ushort)16));
            Assert.That(cfg.SectorsPerTrack, Is.EqualTo((ushort)63));
            Assert.That(cfg.Cylinders, Is.EqualTo((ushort)100));
        }
    }
}
