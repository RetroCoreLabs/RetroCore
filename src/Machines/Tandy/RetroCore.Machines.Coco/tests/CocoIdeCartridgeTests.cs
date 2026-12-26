//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.ATA;
using RetroCore.Devices.ATA;
using RetroCore.Machines.Coco.Cartridge;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Verifies the Glenside CoCo IDE cartridge ($FF50-$FF58): the 8↔16-bit data
    /// latch, the task-file register passthrough, and a sector round-trip through
    /// an <see cref="AtaHardDisk"/> backed by an in-memory store.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("IDE")]
    public class CocoIdeCartridgeTests
    {
        // A drive is busy for AtaDevice.CommandBusyClocks channel clocks after a command is
        // written and carries it out only then (X3T10 791D Revision 4c, §7.2.13 and §9: BSY
        // is set within 400 ns of the Command-register write). These tests drive the ports
        // without running the machine, so each command write is followed by the channel
        // clocks that let the busy time pass. Until 2026-11-08 the command ran inside the write.
        // Glenside register addresses (base $FF50).
        private const uint Data = 0xFF50;
        private const uint SectorCount = 0xFF52; // task-file reg 2
        private const uint LbaLow = 0xFF53;      // reg 3
        private const uint LbaMid = 0xFF54;      // reg 4
        private const uint LbaHigh = 0xFF55;     // reg 5
        private const uint DriveHead = 0xFF56;   // reg 6
        private const uint Command = 0xFF57;     // reg 7
        private const uint HighLatch = 0xFF58;

        private sealed class FakeStore
        {
            public readonly byte[] Data;
            public FakeStore(int sectors) => Data = new byte[sectors * AtaDevice.SectorSize];
            public byte[] ReadBlock(string id, int unit, long pos, int count)
            {
                byte[] b = new byte[count];
                System.Array.Copy(Data, (int)pos, b, 0, count);
                return b;
            }
            public void WriteBlock(string id, int unit, long pos, byte[] data)
                => System.Array.Copy(data, 0, Data, (int)pos, data.Length);
            public bool IsMounted(string id, int unit) => true;
            public DeviceInfo? Info(string id, int unit) => null;
        }

        private CocoIdeCartridge _ide = null!;
        private FakeStore _store = null!;

        [SetUp]
        public void SetUp()
        {
            _store = new FakeStore(128);
            AtaHardDisk disk = new AtaHardDisk(AtaDiskConfig.FromSectors(128), deviceId: 0);
            disk.WireStorageCallbacks("ide0", _store.ReadBlock, _store.WriteBlock, _store.IsMounted, _store.Info);

            AtaBus bus = new AtaBus();
            bus.AttachDevice(disk, 0);
            _ide = new CocoIdeCartridge(bus);
            _ide.Reset();
        }

        private void IssueRead(uint lba, byte count)
        {
            _ide.WriteByte(SectorCount, count);
            _ide.WriteByte(LbaLow, (byte)(lba & 0xFF));
            _ide.WriteByte(LbaMid, (byte)((lba >> 8) & 0xFF));
            _ide.WriteByte(LbaHigh, (byte)((lba >> 16) & 0xFF));
            _ide.WriteByte(DriveHead, 0x40); // LBA, master
            _ide.WriteByte(Command, (byte)AtaCommand.ReadSectors);
            _ide.Bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
        }

        [Test]
        public void DataLatch_ReadsSectorThroughGlensideWindow()
        {
            // Prefill LBA 5.
            int baseOffset = 5 * AtaDevice.SectorSize;
            for (int b = 0; b < AtaDevice.SectorSize; b++)
                _store.Data[baseOffset + b] = (byte)((b * 5 + 9) & 0xFF);

            IssueRead(5, 1);

            // The driver reads the low byte at $FF50 (which latches the high byte),
            // then the high byte at $FF58 — reconstructing the sector byte stream.
            for (int i = 0; i < 256; i++)
            {
                byte lo = _ide.ReadByte(Data);
                byte hi = _ide.ReadByte(HighLatch);
                Assert.That(lo, Is.EqualTo(_store.Data[baseOffset + i * 2]), $"low byte word {i}");
                Assert.That(hi, Is.EqualTo(_store.Data[baseOffset + i * 2 + 1]), $"high byte word {i}");
            }
        }

        [Test]
        public void DataLatch_WritesSectorThroughGlensideWindow()
        {
            _ide.WriteByte(SectorCount, 1);
            _ide.WriteByte(LbaLow, 3);
            _ide.WriteByte(LbaMid, 0);
            _ide.WriteByte(LbaHigh, 0);
            _ide.WriteByte(DriveHead, 0x40);
            _ide.WriteByte(Command, (byte)AtaCommand.WriteSectors);
            _ide.Bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));

            // Stage the high byte at $FF58, then commit the word at $FF50.
            for (int i = 0; i < 256; i++)
            {
                byte lo = (byte)(i & 0xFF);
                byte hi = (byte)((i * 2 + 1) & 0xFF);
                _ide.WriteByte(HighLatch, hi);
                _ide.WriteByte(Data, lo);
            }

            int baseOffset = 3 * AtaDevice.SectorSize;
            for (int i = 0; i < 256; i++)
            {
                Assert.That(_store.Data[baseOffset + i * 2], Is.EqualTo((byte)(i & 0xFF)), $"low byte {i}");
                Assert.That(_store.Data[baseOffset + i * 2 + 1], Is.EqualTo((byte)((i * 2 + 1) & 0xFF)), $"high byte {i}");
            }
        }

        [Test]
        public void Peek_DoesNotAdvanceData_OrClearInterrupt()
        {
            // Prefill LBA 0 and start a read so DRQ + interrupt are asserted.
            for (int b = 0; b < AtaDevice.SectorSize; b++)
                _store.Data[b] = (byte)((b + 1) & 0xFF);
            IssueRead(0, 1);

            Assert.That(_ide.Bus.Interrupt, Is.True, "read command should raise the interrupt");

            // Peek the status ($FF57) — must see the value but NOT clear the interrupt.
            byte peekedStatus = _ide.PeekByte(Command);
            Assert.That(peekedStatus & (byte)AtaStatus.DataRequest, Is.Not.Zero, "peek sees DRQ");
            Assert.That(_ide.Bus.Interrupt, Is.True, "peeking status must NOT clear the interrupt");

            // Peek the data port ($FF50) twice — must return the same byte (no advance).
            byte p1 = _ide.PeekByte(Data);
            byte p2 = _ide.PeekByte(Data);
            Assert.That(p2, Is.EqualTo(p1), "peeking the data port must not advance the buffer");
            Assert.That(p1, Is.EqualTo(_store.Data[0]), "peek returns the first sector byte");

            // A live read advances and (for status) clears.
            byte liveLow = _ide.ReadByte(Data);
            Assert.That(liveLow, Is.EqualTo(_store.Data[0]));
            byte afterAdvance = _ide.PeekByte(Data);
            Assert.That(afterAdvance, Is.EqualTo(_store.Data[2]), "after a live word read, peek sees the next word's low byte");

            byte liveStatus = _ide.ReadByte(Command);
            Assert.That(liveStatus & (byte)AtaStatus.DataRequest, Is.Not.Zero);
            Assert.That(_ide.Bus.Interrupt, Is.False, "a live status read clears the interrupt");
        }

        [Test]
        public void Identify_ReportsCapacityThroughWindow()
        {
            _ide.WriteByte(DriveHead, 0x40);
            _ide.WriteByte(Command, (byte)AtaCommand.IdentifyDevice);
            _ide.Bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));

            ushort[] id = new ushort[256];
            for (int i = 0; i < 256; i++)
            {
                byte lo = _ide.ReadByte(Data);
                byte hi = _ide.ReadByte(HighLatch);
                id[i] = (ushort)(lo | (hi << 8));
            }

            uint totalSectors = (uint)(id[60] | (id[61] << 16));
            Assert.That(totalSectors, Is.EqualTo(128u));
        }
    }

    /// <summary>
    /// Machine-level smoke test for the CoCo 3 IDE path: an image mounts and the
    /// IDE channel reports it, and the Super ECB boot is not disturbed by the
    /// always-mapped (but inert) cartridge.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("IDE")]
    public class Coco3IdeMountTests
    {
        [Test]
        public void MountIdeDisk_AttachesDrive_AndIdentifyReportsCapacity()
        {
            Coco3Machine machine = new Coco3Machine();

            // 128-sector (64 KB) image with a recognisable first sector.
            byte[] image = new byte[128 * AtaDevice.SectorSize];
            for (int b = 0; b < AtaDevice.SectorSize; b++) image[b] = (byte)(b & 0xFF);

            bool mounted = machine.MountIdeDisk(0, "test.img", image);
            Assert.That(mounted, Is.True, "the IDE image should mount");

            // IDENTIFY through the Glenside window reports the mounted capacity.
            machine.Ide.WriteByte(0xFF56, 0x40);
            machine.Ide.WriteByte(0xFF57, (byte)AtaCommand.IdentifyDevice);
            machine.Ide.Bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            ushort[] id = new ushort[256];
            for (int i = 0; i < 256; i++)
            {
                byte lo = machine.Ide.ReadByte(0xFF50);
                byte hi = machine.Ide.ReadByte(0xFF58);
                id[i] = (ushort)(lo | (hi << 8));
            }
            uint totalSectors = (uint)(id[60] | (id[61] << 16));
            Assert.That(totalSectors, Is.EqualTo(128u));
        }
    }
}
