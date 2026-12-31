//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.ATA;
using RetroCore.Devices.ATA;
using RetroCore.Machines.Amiga.Ide;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The IDE ports of the A600 and A1200 (Gayle) and of the A4000, each on its own with the shared ATA
    /// disk. Addresses and bits: amiga-internals, components/hard-disk-ide.md and chips/gayle/index.md.
    /// </summary>
    [TestFixture]
    public class AmigaIdePortTests
    {
        private const int Sectors = 64;
        private const uint GayleBase = 0xDA0000;
        private const uint A4000Base = 0xDD2020;

        private AtaBus _bus = null!;
        private GayleIdePort _gayle = null!;
        private A4000IdePort _a4000 = null!;
        private byte[] _master = null!;
        private byte[] _slave = null!;
        private bool _int2;

        [SetUp]
        public void SetUp()
        {
            _master = new byte[Sectors * 512];
            _slave = new byte[Sectors * 512];
            for (int i = 0; i < _master.Length; i++)
            {
                _master[i] = (byte)(i * 7);
                _slave[i] = (byte)(i * 5 + 1);
            }
            _int2 = false;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Sector_FirstByteOnDisk_IsAtTheEvenAddress(bool a4000)
        {
            uint port = Fit(a4000, master: true, slave: false);
            Command(port, 0xE0, 3, AtaCommand.ReadSectors);

            for (int i = 0; i < 512; i += 2)
            {
                int want = (_master[3 * 512 + i] << 8) | _master[3 * 512 + i + 1];
                Assert.That(Word(port), Is.EqualTo(want), "byte " + i);
            }
            Assert.That(Byte(port + 0x1E) & 0x08, Is.EqualTo(0), "DRQ is gone after 256 words");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WrittenSector_IsOnTheDiskInMemoryOrder(bool a4000)
        {
            uint port = Fit(a4000, master: true, slave: false);
            Command(port, 0xE0, 5, AtaCommand.WriteSectors);

            for (int i = 0; i < 512; i += 2) Put(port, (ushort)((0x41 + (i & 15)) << 8 | (0x61 + (i & 15))));

            Assert.That(_master[5 * 512], Is.EqualTo(0x41));
            Assert.That(_master[5 * 512 + 1], Is.EqualTo(0x61));
            Assert.That(_master[5 * 512 + 510], Is.EqualTo(0x4F));
        }

        // The eight registers stand at base + 2 + 4 x n; Kickstart reads them at base + 4 x n.
        [TestCase(false)]
        [TestCase(true)]
        public void TaskFile_EachRegisterAtItsOwnAddress(bool a4000)
        {
            uint port = Fit(a4000, master: true, slave: false);
            PutByte(port + 0x0A, 0x12);
            PutByte(port + 0x0E, 0x34);
            PutByte(port + 0x12, 0x56);
            PutByte(port + 0x16, 0x78);
            PutByte(port + 0x1A, 0xA5);

            Assert.That(_bus.PeekRegister(AtaRegister.SectorCount), Is.EqualTo(0x12));
            Assert.That(_bus.PeekRegister(AtaRegister.LbaLow), Is.EqualTo(0x34));
            Assert.That(_bus.PeekRegister(AtaRegister.LbaMid), Is.EqualTo(0x56));
            Assert.That(_bus.PeekRegister(AtaRegister.LbaHigh), Is.EqualTo(0x78));
            Assert.That(_bus.PeekRegister(AtaRegister.DriveHead), Is.EqualTo(0xA5));
            Assert.That(Byte(port + 0x08), Is.EqualTo(0x12), "the first of the four addresses");
            Assert.That(Byte(port + 0x0B), Is.EqualTo(0x12), "the last of the four addresses");
            Assert.That(Byte(port + 0x101E), Is.EqualTo(0xEA), "drive address: bits 5-2 head 5 inverted (1010), bit 0 low for drive 0");
        }

        [Test]
        public void Gayle_AnswersAlsoWithAddressBit13Set()
        {
            Fit(a4000: false, master: true, slave: false);
            PutByte(0xDA2008, 0x2A);
            Assert.That(Byte(0xDA000A), Is.EqualTo(0x2A));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DriveBit_SelectsTheSlave(bool a4000)
        {
            uint port = Fit(a4000, master: true, slave: true);
            Command(port, 0xF0, 2, AtaCommand.ReadSectors);
            Assert.That(Word(port), Is.EqualTo((_slave[1024] << 8) | _slave[1025]));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EmptyCable_ReadsAllOnes(bool a4000)
        {
            uint port = Fit(a4000, master: false, slave: false);
            Assert.That(Byte(port + 0x1E), Is.EqualTo(0xFF));
            Assert.That(Byte(port + 0x101A), Is.EqualTo(0xFF));
            Assert.That(Word(port), Is.EqualTo(0xFFFF));
        }

        [Test]
        public void Gayle_Interrupt_FlagEnableAndClear()
        {
            uint port = Fit(a4000: false, master: true, slave: false);
            Command(port, 0xE0, 0, AtaCommand.ReadSectors);
            Assert.That(Byte(0xDA8000), Is.EqualTo(0x80), "the drive's line");
            Assert.That(Byte(0xDA9000), Is.EqualTo(0x80), "the flag");
            Assert.That(_int2, Is.False, "not enabled yet");

            PutByte(0xDAA000, 0x80);
            Assert.That(_int2, Is.True, "enabled");

            PutByte(0xDA9000, 0x7C);
            Assert.That(_int2, Is.True, "the drive still holds its line");

            Assert.That(Byte(port + 0x101A) & 0x08, Is.EqualTo(0x08), "alternate status: DRQ");
            Assert.That(Byte(0xDA8000), Is.EqualTo(0x80), "alternate status leaves the line");
            Byte(port + 0x1E);
            Assert.That(Byte(0xDA8000), Is.EqualTo(0x00), "status lets the line go");
            Assert.That(_int2, Is.True, "the flag stays");

            PutByte(0xDA9000, 0x7C);
            Assert.That(Byte(0xDA9000), Is.EqualTo(0x00));
            Assert.That(_int2, Is.False);
        }

        [Test]
        public void Gayle_InterruptOffInTheDrive_GivesNoFlag()
        {
            uint port = Fit(a4000: false, master: true, slave: false);
            PutByte(0xDAA000, 0x80);
            PutByte(port + 0x101A, 0x02);
            Command(port, 0xE0, 0, AtaCommand.ReadSectors);
            Assert.That(Byte(0xDA9000), Is.EqualTo(0));
            Assert.That(_int2, Is.False);
        }

        [Test]
        public void Gayle_LowBitsOfTheRequestRegister_AreStored_AndResetClears()
        {
            Fit(a4000: false, master: true, slave: false);
            PutByte(0xDA9000, 0xFF);
            Assert.That(Byte(0xDA9000), Is.EqualTo(0x03), "a 1 sets no flag");
            PutByte(0xDAA000, 0x80);
            _gayle.Reset();
            Assert.That(Byte(0xDA9000), Is.EqualTo(0));
            Assert.That(Byte(0xDAA000), Is.EqualTo(0));
        }

        [TestCase(GayleIdePort.Gayle)]
        [TestCase(GayleIdePort.AaGayle)]
        public void Gayle_Identity_ComesOneBitPerRead(int code)
        {
            _gayle = new GayleIdePort(new AtaBus(), (byte)code);
            for (int turn = 0; turn < 2; turn++)
            {
                _gayle.WriteByte(0xDE1000, 0);
                int read = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    Assert.That(_gayle.PeekByte(0xDE1000) & 0x7F, Is.EqualTo(0));
                    read = (read << 1) | (_gayle.ReadByte(0xDE1000) >> 7);
                }
                Assert.That(read, Is.EqualTo(code));
                Assert.That(_gayle.ReadByte(0xDE1000), Is.EqualTo(0), "after the eighth");
            }
        }

        [Test]
        public void A4000_Interrupt_AReadOfTheFlagClearsIt()
        {
            uint port = Fit(a4000: true, master: true, slave: false);
            Assert.That(_a4000.Read16(0xDD3020, true), Is.EqualTo(0));
            Command(port, 0xE0, 0, AtaCommand.ReadSectors);
            Assert.That(_int2, Is.True);
            Assert.That(_a4000.PeekByte(0xDD3020), Is.EqualTo(0x80));

            Byte(port + 0x1E);
            Assert.That(_int2, Is.True, "status alone does not clear the flag");
            Assert.That(_a4000.Read16(0xDD3020, true), Is.EqualTo(0x8000));
            Assert.That(_int2, Is.False);
            Assert.That(_a4000.Read16(0xDD3020, true), Is.EqualTo(0));
        }

        [Test]
        public void A4000_ALookWithTheChipTools_LeavesTheFlagAndTheInterrupt()
        {
            uint port = Fit(a4000: true, master: true, slave: false);
            Command(port, 0xE0, 0, AtaCommand.ReadSectors);
            _a4000.PeekByte(port + 0x1E);
            Assert.That(_bus.Interrupt, Is.True, "a look at the status of the drive leaves the line of the drive");
            Byte(port + 0x1E);
            Assert.That(_bus.Interrupt, Is.False, "a read takes it back");
            Assert.That(Look(_a4000, "InterruptFlag"), Is.EqualTo(0x80));
            Assert.That(_a4000.Peek16(0xDD3020, true), Is.EqualTo(0x8000), "the word a program would read");
            Assert.That(_int2, Is.True, "still asking");
            Assert.That(_a4000.Read16(0xDD3020, true), Is.EqualTo(0x8000));
            Assert.That(Look(_a4000, "InterruptFlag"), Is.Zero, "the read clears it");
        }

        [Test]
        public void Gayle_TheChipToolsShowTheRegisters_AndLeaveTheIdentityWhereItWas()
        {
            uint port = Fit(a4000: false, master: true, slave: false);
            PutByte(0xDAA000, 0x80);
            PutByte(0xDAB000, 0x05);
            Command(port, 0xE0, 0, AtaCommand.ReadSectors);
            Assert.That(Look(_gayle, "CardStatus"), Is.EqualTo(0x80));
            Assert.That(Look(_gayle, "InterruptRequest"), Is.EqualTo(0x80));
            Assert.That(Look(_gayle, "InterruptEnable"), Is.EqualTo(0x80));
            Assert.That(Look(_gayle, "CardControl"), Is.EqualTo(0x05));

            _gayle.WriteByte(0xDE1000, 0);
            _gayle.Peek16(0xDE1000, true);
            Assert.That(_gayle.IdentityCode, Is.EqualTo(GayleIdePort.Gayle));
            Assert.That(_gayle.ReadByte(0xDE1000), Is.EqualTo(0x80), "the first bit of $D0 is still to come");
        }

        private static ulong Look(object chip, string register)
        {
            bool found = ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? descriptor);
            Assert.That(found, Is.True, register);
            return ChipRegisterInspection.ReadRegister(chip, descriptor!, 0, live: false);
        }

        private uint Fit(bool a4000, bool master, bool slave)
        {
            _bus = new AtaBus();
            if (master) _bus.AttachDevice(Disk(_master, 0), 0);
            if (slave) _bus.AttachDevice(Disk(_slave, 1), 1);
            if (a4000)
            {
                _a4000 = new A4000IdePort(_bus);
                _a4000.OnInterruptChanged += on => _int2 = on;
                return A4000Base;
            }
            _gayle = new GayleIdePort(_bus, GayleIdePort.Gayle);
            _gayle.OnInterruptChanged += on => _int2 = on;
            return GayleBase;
        }

        private static AtaHardDisk Disk(byte[] data, int id)
        {
            AtaHardDisk disk = new AtaHardDisk(AtaDiskConfig.FromSectors(Sectors), id);
            disk.WireStorageCallbacks(
                "ide" + id,
                (controller, unit, position, length) => data.AsSpan((int)position, length).ToArray(),
                (controller, unit, position, block) => block.CopyTo(data, position),
                (controller, unit) => true,
                (controller, unit) => null);
            return disk;
        }

        // Sets up one sector, writes the command and lets the drive's busy time pass.
        private void Command(uint port, byte driveHead, byte sector, AtaCommand command)
        {
            PutByte(port + 0x1A, driveHead);
            PutByte(port + 0x0A, 1);
            PutByte(port + 0x0E, sector);
            PutByte(port + 0x12, 0);
            PutByte(port + 0x16, 0);
            PutByte(port + 0x1E, (byte)command);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
        }

        private static bool IsA4000(uint address) => address >= 0xDD0000;

        private byte Byte(uint address) => IsA4000(address) ? _a4000.ReadByte(address) : _gayle.ReadByte(address);

        private int Word(uint address) => IsA4000(address) ? _a4000.Read16(address, true) : _gayle.Read16(address, true);

        private void PutByte(uint address, byte value)
        {
            if (IsA4000(address)) _a4000.WriteByte(address, value);
            else _gayle.WriteByte(address, value);
        }

        private void Put(uint address, ushort value)
        {
            if (IsA4000(address)) _a4000.Write16(address, value, true);
            else _gayle.Write16(address, value, true);
        }
    }
}
