//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.ATA;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Tests for the AT IDE/ATA hard-disk path: a created image attaches to the primary
    /// channel and answers ATA IDENTIFY through the real I/O ports (0x1F0-0x1F7),
    /// exercising the 16-bit data-port reassembly in the host adapter.
    /// </summary>
    [TestFixture]
    public class PcAtIdeTests
    {
        // A drive is busy for AtaDevice.CommandBusyClocks channel clocks after a command is
        // written and carries it out only then (X3T10 791D Revision 4c, §7.2.13 and §9: BSY
        // is set within 400 ns of the Command-register write). These tests drive the ports
        // without running the machine, so each command write is followed by the channel
        // clocks that let the busy time pass. Until 2026-11-08 the command ran inside the write.
        private const ushort Data = 0x1F0;
        private const ushort SectorCount = 0x1F2;
        private const ushort CylLow = 0x1F4;
        private const ushort CylHigh = 0x1F5;
        private const ushort DriveHead = 0x1F6;
        private const ushort Status = 0x1F7;
        private const ushort Command = 0x1F7;

        private const byte StatusBsy = 0x80;
        private const byte StatusDrq = 0x08;
        private const byte CmdIdentify = 0xEC;
        private const byte CmdReadSectors = 0x20;
        private const byte CmdWriteSectors = 0x30;

        /// <summary>A created IDE image answers IDENTIFY with the geometry the host derived from its size.</summary>
        [Test]
        public void Ide_Identify_ReturnsGeometryThroughPorts()
        {
            PcAt286Machine machine = new PcAt286Machine();
            byte[]? image = machine.CreateHardDiskImage(unit: 0, megabytes: 10);
            Assert.That(image, Is.Not.Null, "blank IDE image should create + mount");
            ISystemBus bus = machine.Bus;

            // Select master, issue IDENTIFY DEVICE.
            bus.WriteIO(DriveHead, 0xA0);
            bus.WriteIO(Command, CmdIdentify);
            machine.IdeChannel.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));

            // Poll status until the data is ready (DRQ set, BSY clear).
            byte st = WaitDrq(bus);
            Assert.That(st & StatusDrq, Is.EqualTo(StatusDrq), "IDENTIFY should raise DRQ");

            // Read the 256-word IDENTIFY block; words 1/3/6 are cylinders/heads/sectors.
            ushort[] id = new ushort[256];
            for (int i = 0; i < 256; i++) id[i] = bus.ReadIO16(Data);

            Assert.That(id[1], Is.GreaterThan(0), "cylinder count should be non-zero");
            Assert.That(id[3], Is.GreaterThan(0), "head count should be non-zero");
            Assert.That(id[6], Is.GreaterThan(0), "sectors-per-track should be non-zero");
            // 10 MB / 512 = 20480 sectors; C*H*S should be in that ballpark.
            int chs = id[1] * id[3] * id[6];
            Assert.That(chs, Is.GreaterThanOrEqualTo(20000), "C*H*S should cover ~10 MB");
        }

        /// <summary>A sector written through the ports reads back identically (write→read round-trip).</summary>
        [Test]
        public void Ide_WriteThenReadSector_RoundTrips()
        {
            PcAt286Machine machine = new PcAt286Machine();
            Assert.That(machine.CreateHardDiskImage(0, 10), Is.Not.Null);
            ISystemBus bus = machine.Bus;

            // Prepare a recognizable sector at CHS 0/0/1 (sector number 1).
            ushort[] pattern = new ushort[256];
            for (int i = 0; i < 256; i++) pattern[i] = (ushort)(0xAA00 | (i & 0xFF));

            // WRITE SECTORS: 1 sector, sector number 1, cyl 0, head 0, master.
            bus.WriteIO(DriveHead, 0xA0);
            bus.WriteIO(SectorCount, 1);
            bus.WriteIO(0x1F3, 1);          // sector number
            bus.WriteIO(CylLow, 0);
            bus.WriteIO(CylHigh, 0);
            bus.WriteIO(Command, CmdWriteSectors);
            machine.IdeChannel.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            WaitDrq(bus);
            for (int i = 0; i < 256; i++) bus.WriteIO16(Data, pattern[i]);

            // READ the same sector back.
            bus.WriteIO(DriveHead, 0xA0);
            bus.WriteIO(SectorCount, 1);
            bus.WriteIO(0x1F3, 1);
            bus.WriteIO(CylLow, 0);
            bus.WriteIO(CylHigh, 0);
            bus.WriteIO(Command, CmdReadSectors);
            machine.IdeChannel.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            WaitDrq(bus);
            for (int i = 0; i < 256; i++)
                Assert.That(bus.ReadIO16(Data), Is.EqualTo(pattern[i]), $"word {i} mismatch");
        }

        /// <summary>
        /// Both the floppy and the hard disk are attached through the machine's
        /// block-device manager (StorageManager). MountFloppy / CreateHardDiskImage both
        /// require AddController to have wired the StorageManager callbacks into the chip,
        /// so a successful mount proves the device is on the block manager.
        /// </summary>
        [Test]
        public void Floppy_And_Hdd_GoThroughTheBlockDeviceManager()
        {
            PcAt286Machine machine = new PcAt286Machine();

            // Floppy: a blank 1.44 MB image mounted via the block-device manager.
            Assert.That(machine.MountFloppy(0, new byte[1474560], "blank144.img"), Is.True,
                "floppy should mount through the StorageManager block-device manager");
            Assert.That(machine.Fdc.IsDriveReady(0), Is.True, "floppy drive A: should be ready after mounting");

            // Hard disk: a blank image created + mounted via the same manager.
            Assert.That(machine.CreateHardDiskImage(0, 10), Is.Not.Null,
                "hard disk should mount through the StorageManager block-device manager");
        }

        /// <summary>The machine exposes its memory bus AND its IDE channel through the DebugBuses registry.</summary>
        [Test]
        public void DebugBuses_Exposes_Memory_And_Ide()
        {
            PcAt286Machine machine = new PcAt286Machine();
            System.Collections.Generic.IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;

            bool hasMemory = false, hasAta = false;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Kind == BusKind.Memory) hasMemory = true;
                if (buses[i].Kind == BusKind.Ata) hasAta = true;
            }
            Assert.That(hasMemory, Is.True, "the memory bus should be auto-registered");
            Assert.That(hasAta, Is.True, "the IDE/ATA channel should be registered for bus-debug");
        }

        /// <summary>The AtaBusSniffer decodes the IDENTIFY command + its 256-word data-in transfer.</summary>
        [Test]
        public void AtaBusSniffer_DecodesIdentifyCommandAndData()
        {
            PcAt286Machine machine = new PcAt286Machine();
            Assert.That(machine.CreateHardDiskImage(0, 10), Is.Not.Null);
            ISystemBus bus = machine.Bus;

            string? decoded = null;
            int dataWords = 0;
            AtaBusSniffer sniffer = new AtaBusSniffer();
            sniffer.OnCommand += (cmd, name) => decoded = name;
            sniffer.OnData += (data, isWrite, idx) => { if (!isWrite) dataWords++; };
            machine.IdeChannel.AttachMonitor(sniffer);

            bus.WriteIO(DriveHead, 0xA0);
            bus.WriteIO(Command, CmdIdentify);
            machine.IdeChannel.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            WaitDrq(bus);
            for (int i = 0; i < 256; i++) bus.ReadIO16(Data);

            Assert.That(decoded, Is.EqualTo("IDENTIFY DEVICE"), "sniffer should decode the IDENTIFY command");
            Assert.That(dataWords, Is.EqualTo(256), "sniffer should observe all 256 IDENTIFY data words");
        }

        private static byte WaitDrq(ISystemBus bus)
        {
            byte st = 0;
            for (int i = 0; i < 100000; i++)
            {
                st = bus.ReadIO(Status);
                if ((st & StatusBsy) == 0 && (st & StatusDrq) != 0) break;
            }
            return st;
        }
    }
}
