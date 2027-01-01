//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.Machines.Tiki100.Keyboard;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// The disk ports and the keyboard circuit of the TIKI-100 against "KONTIKI-100 teknisk beskrivelse", revision C: table 2
    /// on page 1.5, table 5 on page 1.9, page 1.22, section 3.1 on page 1.8, and the circuit diagram on pages 2.7 and 2.15.
    /// </summary>
    [TestFixture]
    public class TikiBoardCircuitTests
    {
        private const ushort StatusPort = 0x10;
        private const ushort TrackPort = 0x11;
        private const ushort SectorPort = 0x12;
        private const ushort DataPort = 0x13;
        private const ushort SystemPort = 0x1C;

        private const byte Drive0 = 0x01;
        private const byte Drive1 = 0x02;
        private const byte RomOff = 0x04;
        private const byte SingleDensity = 0x10;
        private const byte MotorOn = 0x40;

        private const int SectorSize = 512;
        private const int Sectors = 10;
        private const int Tracks = 40;

        private static WD17XXFDC Chip(Tiki100Machine machine, int drive) => (WD17XXFDC)machine.GetController("floppy" + drive)!;

        private static void RunFor(Tiki100Machine machine, ref long now, long nanoseconds)
        {
            now += nanoseconds;
            SchedulerTick tick = new SchedulerTick(now, 0);
            Chip(machine, 0).Clock(in tick);
            Chip(machine, 1).Clock(in tick);
        }

        // A disk with one side, 40 tracks and 10 sectors, each byte the number of its sector, and of its drive in bit 7.
        private static void InsertDisk(Tiki100Machine machine, int drive)
        {
            byte[] image = new byte[Tracks * Sectors * SectorSize];
            for (int i = 0; i < image.Length; i++) image[i] = (byte)((drive << 7) | ((i / SectorSize % Sectors) + 1));
            DeviceInfo info = new DeviceInfo { FilePath = "disk.dsk", Size = image.Length };
            WD17XXFDC chip = Chip(machine, drive);
            chip.WireStorageCallbacks("floppy" + drive, (_, _, position, count) => image.AsSpan((int)position, count).ToArray(),
                (_, _, position, data) => data.CopyTo(image, (int)position), (_, _) => true, (_, _) => info);
            Assert.That(chip.InsertMountedFloppy(), Is.True, "the disk is in");
        }

        // Reads one sector as a program does, by the status register, and gives the time from first to last byte.
        private static long ReadSector(Tiki100Machine machine, ref long now, byte sector, byte expected)
        {
            machine.Bus.WriteIO(SectorPort, sector);
            machine.Bus.WriteIO(StatusPort, 0x80);
            int count = 0;
            long first = 0;
            long last = 0;
            for (int i = 0; i < 2_000_000; i++)
            {
                RunFor(machine, ref now, 1_000);
                byte status = machine.Bus.ReadIO(StatusPort);
                if ((status & 0x02) != 0)
                {
                    if (count == 0) first = now;
                    last = now;
                    count++;
                    Assert.That(machine.Bus.ReadIO(DataPort), Is.EqualTo(expected));
                }
                else if ((status & 0x01) == 0)
                {
                    Assert.That(status, Is.EqualTo(0), "the command ends without an error");
                    break;
                }
            }
            Assert.That(count, Is.EqualTo(SectorSize));
            return last - first;
        }

        /// <summary>
        /// Bits 0 and 1 of the system register select the drive whose sector comes in at port 0x13.
        /// </summary>
        [Test]
        public void SystemRegister_SelectsTheDrive()
        {
            Tiki100Machine machine = new Tiki100Machine();
            InsertDisk(machine, 0);
            InsertDisk(machine, 1);
            long now = 0;
            machine.Bus.WriteIO(SystemPort, Drive0 | RomOff | MotorOn);
            ReadSector(machine, ref now, 3, 0x03);
            machine.Bus.WriteIO(SystemPort, Drive1 | RomOff | MotorOn);
            ReadSector(machine, ref now, 4, 0x84);
        }

        /// <summary>
        /// Bit 4, SDEN, high selects single density: a byte takes 64 microseconds and not 32.
        /// </summary>
        [Test]
        public void SystemRegister_SelectsTheDensity()
        {
            Tiki100Machine machine = new Tiki100Machine();
            InsertDisk(machine, 0);
            long now = 0;
            machine.Bus.WriteIO(SystemPort, Drive0 | RomOff | MotorOn);
            Assert.That(ReadSector(machine, ref now, 1, 1), Is.EqualTo(511L * 32_000).Within(60_000));
            machine.Bus.WriteIO(SystemPort, Drive0 | RomOff | MotorOn | SingleDensity);
            Assert.That(ReadSector(machine, ref now, 1, 1), Is.EqualTo(511L * 64_000).Within(120_000));
        }

        /// <summary>
        /// The board has one controller: its track, sector and data registers stay when the other drive is selected.
        /// </summary>
        [Test]
        public void Registers_StayWhenTheDriveChanges()
        {
            Tiki100Machine machine = new Tiki100Machine();
            machine.Bus.WriteIO(SystemPort, Drive0);
            machine.Bus.WriteIO(TrackPort, 0x21);
            machine.Bus.WriteIO(SectorPort, 0x07);
            machine.Bus.WriteIO(DataPort, 0x5A);
            machine.Bus.WriteIO(SystemPort, Drive1);
            Assert.That(machine.Bus.ReadIO(TrackPort), Is.EqualTo(0x21));
            Assert.That(machine.Bus.ReadIO(SectorPort), Is.EqualTo(0x07));
            Assert.That(machine.Bus.ReadIO(DataPort), Is.EqualTo(0x5A));
        }

        /// <summary>
        /// The disk does not wait: a sector whose bytes nobody takes still ends, with LOST DATA (bit 2) in the status (WD179X
        /// data sheet, READ SECTOR).
        /// </summary>
        [Test]
        public void ReadSector_WithNobodyTakingTheBytes_EndsWithLostData()
        {
            Tiki100Machine machine = new Tiki100Machine();
            InsertDisk(machine, 0);
            long now = 0;
            machine.Bus.WriteIO(SystemPort, Drive0 | RomOff | MotorOn);
            machine.Bus.WriteIO(SectorPort, 1);
            machine.Bus.WriteIO(StatusPort, 0x80);
            for (int i = 0; i < 2_000_000 && (machine.Bus.ReadIO(StatusPort) & 0x01) != 0; i++) RunFor(machine, ref now, 1_000);
            Assert.That(machine.Bus.ReadIO(StatusPort) & 0x05, Is.EqualTo(0x04));
        }

        /// <summary>
        /// With no drive selected no drive answers: a Restore does not find track 0. The controller is ready all the same.
        /// </summary>
        [Test]
        public void WithNoDriveSelected_RestoreFails()
        {
            Tiki100Machine machine = new Tiki100Machine();
            InsertDisk(machine, 0);
            long now = 0;
            machine.Bus.WriteIO(SystemPort, Drive0);
            machine.Bus.WriteIO(StatusPort, 0x00);
            RunFor(machine, ref now, 5_000_000_000);
            Assert.That(machine.Bus.ReadIO(StatusPort) & 0x94, Is.EqualTo(0x04));
            machine.Bus.WriteIO(SystemPort, 0);
            machine.Bus.WriteIO(StatusPort, 0x00);
            RunFor(machine, ref now, 5_000_000_000);
            Assert.That(machine.Bus.ReadIO(StatusPort) & 0x94, Is.EqualTo(0x10));
        }

        /// <summary>
        /// A write to the keyboard port clears the column counter; the reads after it give the columns with keys in order,
        /// then the outputs of the decoder with no keys, and the four bit counter starts over after sixteen reads.
        /// </summary>
        [Test]
        public void Keyboard_ReadsStepThroughTheColumns()
        {
            TikiKeyboard keyboard = new TikiKeyboard();
            keyboard.SetKey(1, 1, true);
            keyboard.SetKey(1, 7, true);
            keyboard.SetKey(12, 0, true);
            keyboard.readKeyboard();
            keyboard.resetKeyboard();
            for (int round = 0; round < 2; round++)
            {
                for (int column = 1; column <= 16; column++)
                {
                    byte expected = column == 1 ? (byte)0x7D : column == 12 ? (byte)0xFE : (byte)0xFF;
                    Assert.That(keyboard.readKeyboard(), Is.EqualTo(expected), "round " + round + ", column " + column);
                }
            }

            keyboard.resetKeyboard();
            keyboard.SetKey(1, 1, false);
            Assert.That(keyboard.readKeyboard(), Is.EqualTo(0x7F), "a key let go reads high");
        }

        /// <summary>
        /// The keyboard has keys on columns 1 to 12 and rows 0 to 7.
        /// </summary>
        [TestCase(0, 0)]
        [TestCase(13, 0)]
        [TestCase(1, 8)]
        [TestCase(1, -1)]
        public void Keyboard_RefusesAPlaceOutsideTheMatrix(int column, int row)
        {
            Assert.That(() => new TikiKeyboard().SetKey(column, row, true), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }
    }
}
