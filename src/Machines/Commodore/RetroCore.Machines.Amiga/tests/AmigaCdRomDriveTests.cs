//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.ATA;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The CD drive on the IDE cable of the Amiga 1200 and 4000, reached as a program reaches it: through
    /// the addresses of the port. Register numbers and packets: ATA/ATAPI-4 and SFF-8020i.
    /// </summary>
    [TestFixture(1200, 0xDA0000u)]
    [TestFixture(4000, 0xDD2020u)]
    public class AmigaCdRomDriveTests
    {
        private const byte Slave = 0xB0;
        private const int BlockBytes = 2048;

        private readonly int _model;
        private readonly uint _port;
        private AmigaMachineBase _machine = null!;

        public AmigaCdRomDriveTests(int model, uint port)
        {
            _model = model;
            _port = port;
        }

        [SetUp]
        public void SetUp() => _machine = _model == 1200 ? new Amiga1200Machine(TestRom.With(0x60FE)) : new Amiga4000Machine(TestRom.With(0x60FE));

        [Test]
        public void Option_FitsTheDriveAsSlave_WithTheAtapiSignature()
        {
            _machine.ConfigureFromArgs(new[] { "--cdrom=on" });

            Put(6, Slave);
            Assert.That(Register(2), Is.EqualTo(0x01));
            Assert.That(Register(3), Is.EqualTo(0x01));
            Assert.That(Register(4), Is.EqualTo(0x14));
            Assert.That(Register(5), Is.EqualTo(0xEB));
        }

        // The first bytes of block 16 of a CD are 1, "CD001" (ISO 9660, volume descriptor).
        [Test]
        public void Block_ComesInTheOrderItHasOnTheDisc()
        {
            byte[] disc = new byte[20 * BlockBytes];
            for (int i = 0; i < BlockBytes; i++) disc[16 * BlockBytes + i] = (byte)(i * 7 + 1);
            _machine.ConfigureFromArgs(new[] { "--cdrom=on" });
            Assert.That(_machine.Storage.Mount("cdrom", 0, new MemoryStream(disc), "test.iso", readOnly: true), Is.True);
            Put(6, Slave);
            Packet(0x00);  // TEST UNIT READY: takes the notice of the reset
            Packet(0x00);  // and the notice of the new disc

            Packet(0x28, 0, 0, 0, 0, 16, 0, 0, 1);

            for (int i = 0; i < BlockBytes; i += 2)
            {
                int want = (disc[16 * BlockBytes + i] << 8) | disc[16 * BlockBytes + i + 1];
                Assert.That(_machine.Bus.ReadMemory16(_port), Is.EqualTo(want), "byte " + i);
            }
        }

        [Test]
        public void HardDisk_StaysMaster_BesideTheDrive()
        {
            _machine.ConfigureFromArgs(new[] { "--cdrom=on" });
            Assert.That(_machine.Storage.Mount("ide", 0, new MemoryStream(new byte[1024 * 512]), "test.hdf", readOnly: false), Is.True);
            Assert.That(_machine.Ide.Bus.HasDevice(0), Is.True);
            Assert.That(_machine.CdRomDrive, Is.Not.Null);
        }

        [Test]
        public void Option_WithADiskInThatPlace_SaysSo_AndKeepsTheDisk()
        {
            Assert.That(_machine.Storage.Mount("ide", 1, new MemoryStream(new byte[1024 * 512]), "test.hdf", readOnly: false), Is.True);
            Assert.That(() => _machine.ConfigureFromArgs(new[] { "--cdrom=on" }), Throws.ArgumentException.With.Message.Contains("second IDE hard disk"));
            Assert.That(_machine.Storage.IsMounted("ide", 1), Is.True);
        }

        [Test]
        public void Option_Off_GivesThePlaceBack()
        {
            _machine.ConfigureFromArgs(new[] { "--cdrom=on" });
            _machine.ConfigureFromArgs(new[] { "--cdrom=off" });
            Assert.That(_machine.Ide.Bus.HasDevice(1), Is.False);
            Assert.That(_machine.Storage.Mount("ide", 1, new MemoryStream(new byte[1024 * 512]), "test.hdf", readOnly: false), Is.True);
        }

        [Test]
        public void Option_AnotherWord_IsRefused() =>
            Assert.That(() => _machine.ConfigureFromArgs(new[] { "--cdrom=maybe" }), Throws.ArgumentException);

        private void Packet(params byte[] bytes)
        {
            Put(1, 0);
            Put(4, BlockBytes & 0xFF);
            Put(5, BlockBytes >> 8);
            Put(7, 0xA0);  // PACKET
            LetItWork();
            byte[] packet = new byte[12];
            bytes.CopyTo(packet, 0);
            for (int i = 0; i < 12; i += 2) _machine.Bus.WriteMemory16(_port, (ushort)((packet[i] << 8) | packet[i + 1]));
            LetItWork();
        }

        private void LetItWork() => _machine.Ide.Bus.Clock(new SchedulerTick(0, 0, 10 * AtaDevice.CommandBusyClocks));

        private byte Register(uint number) => _machine.Bus.ReadMemory(_port + 4 * number + 2);

        private void Put(uint number, byte value) => _machine.Bus.WriteMemory(_port + 4 * number + 2, value);
    }
}
