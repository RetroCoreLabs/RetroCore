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
using RetroCore.Machines.Dragon.Floppy;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The DragonDOS cartridge as its circuit diagram has it ("Circuit diagram for Dragon disc controller", National
    /// Dragon User Group, after the original of 20 June 1983): the latch at $FF48, the decoder for the addresses, and the
    /// lines from the one WD2797 to the computer.
    /// </summary>
    [TestFixture]
    [Category("DragonDOS")]
    public class DragonDosFloppyControllerTests
    {
        private const uint Status = 0xFF40;
        private const uint Track = 0xFF41;
        private const uint Sector = 0xFF42;
        private const uint Data = 0xFF43;
        private const uint Latch = 0xFF48;

        private const byte Motor = 0x04;
        private const byte SingleDensity = 0x08;
        private const byte NmiOn = 0x20;

        private const int Tracks = 40;
        private const int Sectors = 18;
        private const int SectorSize = 256;

        private DragonDosFloppyController _controller = null!;
        private long _now;
        private bool _nmi;
        private bool _firq;

        /// <summary>
        /// A controller whose lines are watched.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _controller = new DragonDosFloppyController();
            _now = 0;
            _nmi = false;
            _firq = false;
            _controller.OnNmi += level => _nmi = level;
            _controller.OnFirq += level => _firq = level;
        }

        private void RunFor(long nanoseconds)
        {
            _now += nanoseconds;
            _controller.Clock(new SchedulerTick(_now, 0));
        }

        // A disk of 40 tracks with 18 sectors on one side; each byte of it is the number of its drive and sector.
        private void InsertDisk(byte drive)
        {
            byte[] image = new byte[Tracks * Sectors * SectorSize];
            for (int i = 0; i < image.Length; i++) image[i] = (byte)((drive << 6) | ((i / SectorSize % Sectors) + 1));
            WD17XXFDC chip = _controller.GetDrive(drive)!;
            DeviceInfo info = new DeviceInfo { FilePath = "disk.dsk", Size = image.Length };
            chip.WireStorageCallbacks("drive" + drive, (_, _, position, count) => image.AsSpan((int)position, count).ToArray(),
                (_, _, position, data) => data.CopyTo(image, (int)position), (_, _) => true, (_, _) => info);
            Assert.That(chip.InsertMountedFloppy(), Is.True, "the disk is in");
        }

        /// <summary>
        /// Bits 0 and 1 are the drive number, bit 2 the motor and bit 5 the gate for NMI.
        /// </summary>
        [Test]
        public void Latch_HoldsDriveMotorAndNmiGate([Range(0, 3)] int drive)
        {
            _controller.WriteByte(Latch, (byte)(drive | Motor));
            Assert.That(_controller.SelectedDrive, Is.EqualTo(drive));
            Assert.That(_controller.MotorEnabled, Is.True);
            Assert.That(_controller.NmiEnabled, Is.False);

            _controller.WriteByte(Latch, (byte)(drive | NmiOn));
            Assert.That(_controller.SelectedDrive, Is.EqualTo(drive));
            Assert.That(_controller.MotorEnabled, Is.False);
            Assert.That(_controller.NmiEnabled, Is.True);
        }

        /// <summary>
        /// The reset line clears all six outputs of the 74LS174 and lets the interrupt lines go.
        /// </summary>
        [Test]
        public void Reset_ClearsTheLatchAndTheLines()
        {
            _controller.WriteByte(Latch, 0x3F);
            _controller.WriteByte(Status, 0x00);
            RunFor(5_000_000_000);
            Assert.That(_nmi, Is.True);

            _controller.Reset();

            Assert.That(_controller.SelectedDrive, Is.EqualTo(0));
            Assert.That(_controller.MotorEnabled, Is.False);
            Assert.That(_controller.NmiEnabled, Is.False);
            Assert.That(_nmi, Is.False);
            _controller.WriteByte(Latch, NmiOn);
            Assert.That(_nmi, Is.False, "the chip's own interrupt is gone too");
        }

        /// <summary>
        /// A2 is the chip select of the WD2797, active low: nothing takes a write at $FF44 to $FF47.
        /// </summary>
        [Test]
        public void AddressesWithA2High_DoNotReachTheChip()
        {
            _controller.WriteByte(Track, 0x11);
            _controller.WriteByte(Sector, 0x22);
            _controller.WriteByte(0xFF45, 0x33);
            _controller.WriteByte(0xFF46, 0x44);
            Assert.That(_controller.ReadByte(Track), Is.EqualTo(0x11));
            Assert.That(_controller.ReadByte(Sector), Is.EqualTo(0x22));
            Assert.That(_controller.ReadByte(0xFF45), Is.EqualTo(0xFF));
            Assert.That(_controller.PeekByte(0xFF46), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// There is one floppy chip, so its registers are the same whichever drive is selected.
        /// </summary>
        [Test]
        public void TrackSectorAndDataRegisters_StayWhenTheDriveChanges()
        {
            _controller.WriteByte(Latch, Motor);
            _controller.WriteByte(Track, 0x12);
            _controller.WriteByte(Sector, 0x07);
            _controller.WriteByte(Data, 0x5A);

            _controller.WriteByte(Latch, Motor | 2);

            Assert.That(_controller.ReadByte(Track), Is.EqualTo(0x12));
            Assert.That(_controller.ReadByte(Sector), Is.EqualTo(0x07));
            Assert.That(_controller.ReadByte(Data), Is.EqualTo(0x5A));
        }

        /// <summary>
        /// The motor bit is also the enable of the drive decoder: with it low no drive answers, a Restore never sees track
        /// 0 and ends with a seek error, and there are no index pulses.
        /// </summary>
        [Test]
        public void WithTheMotorOff_NoDriveIsSelected()
        {
            // The seek error comes only when the V flag (bit 2) asks for a check.
            const byte RestoreAndVerify = 0x04;
            InsertDisk(0);
            _controller.WriteByte(Latch, Motor);
            _controller.WriteByte(Status, RestoreAndVerify);
            RunFor(5_000_000_000);
            Assert.That(_controller.ReadByte(Status) & 0x14, Is.EqualTo(0x04), "motor on: on track 0, no error");

            _controller.WriteByte(Latch, 0x00);
            _controller.WriteByte(Status, RestoreAndVerify);
            RunFor(5_000_000_000);
            byte status = _controller.ReadByte(Status);
            Assert.That(status & 0x14, Is.EqualTo(0x10), "motor off: seek error, track 0 not seen");
            Assert.That(status & 0x02, Is.EqualTo(0), "no index pulse");
            Assert.That(status & 0x80, Is.EqualTo(0), "READY is tied high on the board");
        }

        /// <summary>
        /// INTRQ and bit 5 go through a NAND gate to /NMI, so the line follows the bit while the chip still asks, and a read
        /// of the status register takes it down.
        /// </summary>
        [Test]
        public void Nmi_IsTheInterruptOfTheChipAndBit5()
        {
            _controller.WriteByte(Latch, Motor);
            _controller.WriteByte(Status, 0x00);
            RunFor(5_000_000_000);
            Assert.That(_nmi, Is.False, "bit 5 is low");

            _controller.WriteByte(Latch, Motor | NmiOn);
            Assert.That(_nmi, Is.True, "the chip still asks");
            _controller.WriteByte(Latch, Motor);
            Assert.That(_nmi, Is.False);
            _controller.WriteByte(Latch, Motor | NmiOn);
            Assert.That(_nmi, Is.True);
            _controller.ReadByte(Status);
            Assert.That(_nmi, Is.False, "reading the status clears INTRQ");
        }

        /// <summary>
        /// The interrupt is that of the one chip: after a change of drive a read of the status register, or a new command,
        /// still clears it.
        /// </summary>
        /// <param name="command">
        /// True for the command.
        /// </param>
        [Test]
        public void Nmi_IsClearedAfterAChangeOfDrive([Values(false, true)] bool command)
        {
            _controller.WriteByte(Latch, Motor | NmiOn);
            _controller.WriteByte(Status, 0x00);
            RunFor(5_000_000_000);
            _controller.WriteByte(Latch, Motor | NmiOn | 1);
            Assert.That(_nmi, Is.True);
            InsertDisk(1);
            if (command) _controller.WriteByte(Status, 0x80);
            else _controller.ReadByte(Status);
            Assert.That(_nmi, Is.False);
        }

        /// <summary>
        /// A command goes on and ends with its interrupt when the drive number is changed while it runs.
        /// </summary>
        [Test]
        public void Nmi_ComesAlsoWhenTheDriveIsChangedDuringACommand()
        {
            InsertDisk(0);
            _controller.WriteByte(Latch, Motor | NmiOn);
            _controller.WriteByte(Data, 30);
            _controller.WriteByte(Status, 0x10);   // Seek
            RunFor(1_000);
            _controller.WriteByte(Latch, Motor | NmiOn | 1);
            Assert.That(_nmi, Is.False, "still stepping");
            for (int i = 0; i < 5_000 && !_nmi; i++) RunFor(1_000_000);
            Assert.That(_nmi, Is.True);
        }

        /// <summary>
        /// The disk goes on turning while the chip is idle: the index bit of the status register comes once in the 200
        /// milliseconds of a turn at 300 turns a minute.
        /// </summary>
        [Test]
        public void IndexPulse_ComesOnceEachTurnOfTheDisk()
        {
            InsertDisk(0);
            _controller.WriteByte(Latch, Motor);
            _controller.WriteByte(Status, 0x00);
            RunFor(5_000_000_000);
            int pulses = 0;
            bool before = (_controller.ReadByte(Status) & 0x02) != 0;
            for (int i = 0; i < 10_000; i++)
            {
                RunFor(50_000);
                RunFor(50_000);
                bool index = (_controller.ReadByte(Status) & 0x02) != 0;
                if (index && !before) pulses++;
                before = index;
            }
            Assert.That(pulses, Is.EqualTo(5), "one second");
        }

        /// <summary>
        /// DRQ goes to the CART line for each byte of a sector, past the latch, and the sector comes from the drive the latch
        /// selects, also when that drive was left alone for a long time.
        /// </summary>
        /// <param name="drive">
        /// The drive.
        /// </param>
        [TestCase(0)]
        [TestCase(3)]
        public void ReadSector_GivesTheBytesOfTheSelectedDriveOverTheCartLine(int drive)
        {
            InsertDisk(0);
            InsertDisk(3);
            RunFor(10_000_000_000);
            _controller.ReadByte(Status);
            _controller.WriteByte(Latch, (byte)(Motor | NmiOn | drive));
            _controller.WriteByte(Sector, 5);
            _controller.WriteByte(Status, 0x80);   // Read Sector
            RunFor(1_000);
            Assert.That(_firq, Is.False, "a real disk does not have the first byte at once");

            int count = 0;
            for (int i = 0; i < 2_000_000 && !_nmi; i++)
            {
                RunFor(1_000);
                if (!_firq) continue;
                Assert.That(_controller.ReadByte(Data), Is.EqualTo((byte)((drive << 6) | 5)));
                count++;
            }

            Assert.That(count, Is.EqualTo(SectorSize));
            Assert.That(_nmi, Is.True, "the command ends with an interrupt");
            Assert.That(_firq, Is.False);
            Assert.That(_controller.ReadByte(Status), Is.EqualTo(0));
        }

        /// <summary>
        /// The disk does not wait: a sector whose bytes nobody takes still ends with an interrupt, with LOST DATA (bit 2) in
        /// the status (WD279X data sheet, READ SECTOR).
        /// </summary>
        [Test]
        public void ReadSector_WithNobodyTakingTheBytes_EndsWithLostData()
        {
            InsertDisk(0);
            _controller.WriteByte(Latch, Motor | NmiOn);
            _controller.WriteByte(Sector, 1);
            _controller.WriteByte(Status, 0x80);
            for (int i = 0; i < 2_000_000 && !_nmi; i++) RunFor(1_000);
            Assert.That(_nmi, Is.True);
            Assert.That(_controller.ReadByte(Status) & 0x05, Is.EqualTo(0x04));
        }

        /// <summary>
        /// Bit 3 is /DDEN: high is single density, where a byte takes twice as long (WD279X data sheet, /DDEN; 32 and 64
        /// microseconds with the 1 MHz clock of the cartridge).
        /// </summary>
        [Test]
        public void SingleDensity_TakesTwiceTheTimeOfDoubleDensity()
        {
            InsertDisk(0);
            long doubleDensity = TimeOfSectorData(Motor);
            long singleDensity = TimeOfSectorData(Motor | SingleDensity);
            Assert.That(doubleDensity, Is.EqualTo(255L * 32_000).Within(40_000));
            Assert.That(singleDensity, Is.EqualTo(255L * 64_000).Within(80_000));
        }

        // Nanoseconds from the first to the last byte of a sector.
        private long TimeOfSectorData(byte latch)
        {
            _controller.WriteByte(Latch, (byte)(latch | NmiOn));
            _controller.WriteByte(Sector, 1);
            _controller.WriteByte(Status, 0x80);
            long first = 0;
            long last = 0;
            for (int i = 0; i < 2_000_000 && !_nmi; i++)
            {
                RunFor(1_000);
                if (!_firq) continue;
                if (first == 0) first = _now;
                last = _now;
                _controller.ReadByte(Data);
            }
            _controller.ReadByte(Status);
            return last - first;
        }
    }
}
