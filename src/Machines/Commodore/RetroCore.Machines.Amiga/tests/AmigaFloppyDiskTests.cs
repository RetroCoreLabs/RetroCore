//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Amiga.Floppy;
using RetroIO.Storage.Core;
using RetroIO.Storage.Formats.Images;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// A drive with a disk: Amiga Hardware Reference Manual, chapter 8, table 8-5, and appendix E.
    /// </summary>
    [TestFixture]
    public class AmigaFloppyDiskTests
    {
        private const uint Control = 0xBFD100;
        private const uint Status = 0xBFE001;
        private const uint CiaBInterrupts = 0xBFDD00;

        private const int Step = 0x01, Inward = 0x02, UpperSide = 0x04, Select0 = 0x08, Select1 = 0x10, Motor = 0x80;
        private const int ChangedLow = 0x04, ProtectedLow = 0x08, TrackZeroLow = 0x10, ReadyLow = 0x20;

        private const int TrackBytes = 11 * 512;
        private const int DiskBytes = 160 * TrackBytes;
        private const long ClocksPerSecond = 7_093_790;

        private static Amiga500Machine NewMachine()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            Lines(machine, 0);
            machine.Bus.WriteMemory(0xBFD300, 0xFF);
            return machine;
        }

        // All lines high but the ones in "low".
        private static void Lines(Amiga500Machine machine, int low) => machine.Bus.WriteMemory(Control, (byte)(0xFF & ~low));

        // The status lines that are low.
        private static int Low(Amiga500Machine machine) => ~machine.Bus.ReadMemory(Status) & 0x3C;

        // Every track is filled with its own number.
        private static byte[] NewDisk()
        {
            byte[] disk = new byte[DiskBytes];
            for (int i = 0; i < disk.Length; i++) disk[i] = (byte)(i / TrackBytes);
            return disk;
        }

        private static bool Mount(Amiga500Machine machine, byte[] disk, bool readOnly = false, int unit = 0)
            => machine.Storage.Mount(AmigaMachineBase.FloppySlot, unit, new MemoryStream(disk), "test.adf", readOnly);

        private static AmigaFloppyDrive NewDrive() => new AmigaFloppyDrive(0, (drive, on) => { }, () => 0, false);

        private static byte[] ReadTurn(AmigaFloppyDrive drive, int cells)
        {
            byte[] bits = new byte[(cells + 7) / 8];
            for (int i = 0; i < cells; i++)
            {
                if (drive.ReadCell()) bits[i >> 3] |= (byte)(0x80 >> (i & 7));
                drive.NextCell();
            }
            return bits;
        }

        [Test]
        public void Changed_EndsWithAStepWhileADiskIsIn_AndComesBackWhenItIsTakenOut()
        {
            Amiga500Machine machine = NewMachine();
            Assert.That(Mount(machine, NewDisk()), Is.True);
            Lines(machine, Select0);
            Assert.That(Low(machine), Is.EqualTo(ChangedLow | TrackZeroLow), "a new disk, not protected");

            Lines(machine, Select0 | Inward | Step);
            Lines(machine, Select0 | Inward);
            Assert.That(Low(machine), Is.Zero);

            machine.Storage.Unmount(AmigaMachineBase.FloppySlot, 0);
            Assert.That(Low(machine), Is.EqualTo(ChangedLow | ProtectedLow));
        }

        [Test]
        public void ReadOnlyDisk_IsProtected()
        {
            Amiga500Machine machine = NewMachine();
            Mount(machine, NewDisk(), readOnly: true);
            Lines(machine, Select0);
            Assert.That(Low(machine) & ProtectedLow, Is.Not.Zero);
        }

        [Test]
        public void Motor_IsTakenWhenSelectGoesLow_AndReadyComesInsideHalfASecond()
        {
            Amiga500Machine machine = NewMachine();
            Mount(machine, NewDisk());
            Lines(machine, Select0);
            Lines(machine, Select0 | Motor);
            Assert.That(machine.Drive0.MotorOn, Is.False, "the motor line alone does nothing while the drive stays selected");

            Lines(machine, Motor);
            Lines(machine, Motor | Select0);
            Assert.That(machine.Drive0.MotorOn, Is.True);
            Assert.That(Low(machine) & ReadyLow, Is.Zero, "not up to speed yet");

            Lines(machine, 0);
            Assert.That(machine.Drive0.MotorOn, Is.True, "the drive keeps what it saw");
            // Not selected all this time: the drive sleeps, and the time still counts.
            TestRom.RunClocks(machine, ClocksPerSecond / 2);
            machine.Bus.WriteMemory(Control, 0x7F);
            Lines(machine, Motor | Select0);
            Assert.That(Low(machine) & ReadyLow, Is.Not.Zero, "ready within 500 ms");

            Lines(machine, 0);
            Lines(machine, Select0);
            Assert.That(machine.Drive0.MotorOn, Is.False);
            // READY is false within 0.3 ms (TEAC FD-35HFN specification, section 8.3.13).
            TestRom.RunClocks(machine, ClocksPerSecond * 3 / 10000);
            Assert.That(Low(machine) & ReadyLow, Is.Zero);
        }

        [Test]
        public void ReadyLineOfTheInsideDrive_StaysLowFor300Microseconds_AfterTheMotorStops()
        {
            Amiga500Machine machine = NewMachine();
            Assert.That(Mount(machine, NewDisk()), Is.True);
            Lines(machine, Motor | Select0);
            TestRom.RunClocks(machine, ClocksPerSecond / 2);
            Lines(machine, 0);
            long stopped = machine.DeviceScheduler!.CurrentTick;
            Lines(machine, Select0);
            Assert.That(Low(machine) & ReadyLow, Is.Not.Zero, "just stopped");
            while ((Low(machine) & ReadyLow) != 0 && machine.DeviceScheduler.CurrentTick < stopped + 10000) machine.Run(1);
            // 0.3 ms are 2128 processor clocks, and then the clocks of the instruction that goes over the end.
            Assert.That(machine.DeviceScheduler.CurrentTick - stopped, Is.InRange(2128, 2148));
        }

        [Test]
        public void EmptyDrive_IsNeverReady()
        {
            Amiga500Machine machine = NewMachine();
            Lines(machine, Motor);
            Lines(machine, Motor | Select0);
            TestRom.RunClocks(machine, ClocksPerSecond);
            Assert.That(Low(machine) & ReadyLow, Is.Zero);
        }

        [Test]
        public void Reset_StopsTheMotor_AndTheHeadStays()
        {
            Amiga500Machine machine = NewMachine();
            Mount(machine, NewDisk());
            Lines(machine, Motor);
            Lines(machine, Motor | Select0 | Inward | Step);
            Lines(machine, Motor | Select0 | Inward);
            Assert.That(machine.Drive0.MotorOn, Is.True);

            machine.Reset();

            Assert.That(machine.Drive0.MotorOn, Is.False);
            Assert.That(machine.Drive0.Cylinder, Is.EqualTo(1));
        }

        // 300 turns a minute, one pulse for each: appendix E and "Disk Interrupts" in chapter 8.
        [TestCase(Motor | Select0, 10)]
        [TestCase(Motor, 0)]
        public void IndexPulse_ComesFiveTimesASecond_WhileSelected(int low, int expected)
        {
            Amiga500Machine machine = NewMachine();
            Mount(machine, NewDisk());
            Lines(machine, Motor);
            Lines(machine, Motor | Select0);
            Lines(machine, low);
            machine.Bus.ReadMemory(CiaBInterrupts);
            int pulses = 0;
            // 40 looks a second for 2.1 seconds, 10.5 turns; reading the register clears it.
            for (int look = 0; look < 84; look++)
            {
                TestRom.RunClocks(machine, ClocksPerSecond / 40);
                if ((machine.Bus.ReadMemory(CiaBInterrupts) & 0x10) != 0) pulses++;
            }
            Assert.That(pulses, Is.EqualTo(expected));
        }

        [Test]
        public void Head_ReadsTheTrackOfItsCylinderAndSide()
        {
            using AdfTrackImage image = new AdfTrackImage(new MemoryStream(NewDisk()), true);
            AmigaFloppyDrive drive = NewDrive();
            drive.Insert(image);
            drive.SetControlLines(0xFF & ~(Select0 | Motor | Inward | Step));
            drive.SetControlLines(0xFF & ~(Select0 | Motor | Inward));

            byte[] side0 = ReadTurn(drive, 12668 * 8);
            drive.SetControlLines(0xFF & ~(Select0 | Motor | UpperSide));
            byte[] side1 = ReadTurn(drive, 12668 * 8);

            Assert.That(side0, Is.EqualTo(image.ReadTrack(1, 0).Bits));
            Assert.That(side1, Is.EqualTo(image.ReadTrack(1, 1).Bits));
            Assert.That(side1, Is.Not.EqualTo(side0));

            drive.SetControlLines(0xFF & ~(Select0 | Motor | UpperSide | Inward | Step));
            drive.SetControlLines(0xFF & ~(Select0 | Motor | UpperSide | Inward));
            Assert.That(ReadTurn(drive, 12668 * 8), Is.EqualTo(image.ReadTrack(2, 1).Bits), "a step brings the next track");
        }

        [Test]
        public void ADiskTurningAlone_KeepsTheSameAngleAsOneThatIsRead()
        {
            AmigaFloppyDrive alone = NewDrive();
            AmigaFloppyDrive read = NewDrive();
            alone.Insert(new AdfTrackImage(new MemoryStream(NewDisk()), true));
            read.Insert(new AdfTrackImage(new MemoryStream(NewDisk()), true));
            alone.SetControlLines(0xFF & ~(Select0 | Motor));
            read.SetControlLines(0xFF & ~(Select0 | Motor));

            const int cells = 2 * 12668 * 8 + 54321;
            alone.Turn(cells);
            for (int i = 0; i < cells; i++) read.NextCell();

            Assert.That(ReadTurn(alone, 4000), Is.EqualTo(ReadTurn(read, 4000)));
        }

        [TestCase(false, 0xA7)]
        [TestCase(true, 2)]
        public void WrittenTrack_GoesInTheImage_UnlessItIsProtected(bool readOnly, int expected)
        {
            byte[] disk = NewDisk();
            byte[] data = new byte[TrackBytes];
            Array.Fill(data, (byte)0xA7);
            FloppyTrack written = AmigaTrackCoder.Encode(data, 2);
            AmigaFloppyDrive drive = NewDrive();
            drive.Insert(new AdfTrackImage(new MemoryStream(disk), readOnly));
            drive.SetControlLines(0xFF & ~(Select0 | Motor | Inward | Step));
            drive.SetControlLines(0xFF & ~(Select0 | Motor | Inward));
            // A program writes wherever the disk happens to be.
            drive.Turn(33333);

            for (int i = 0; i < written.BitCount; i++)
            {
                drive.WriteCell((written.Bits[i >> 3] & (0x80 >> (i & 7))) != 0);
                drive.NextCell();
            }
            drive.StoreTrack();

            Assert.That(disk[2 * TrackBytes], Is.EqualTo(expected));
            Assert.That(disk[(3 * TrackBytes) - 1], Is.EqualTo(expected));
            Assert.That(disk[(2 * TrackBytes) - 1], Is.EqualTo(1), "the track before");
            Assert.That(disk[3 * TrackBytes], Is.EqualTo(3), "the track after");

            if (!readOnly) return;
            byte[] old = new byte[TrackBytes];
            Array.Fill(old, (byte)2);
            drive.Turn(written.BitCount - 33333);
            Assert.That(ReadTurn(drive, written.BitCount), Is.EqualTo(AmigaTrackCoder.Encode(old, 2).Bits), "the head still reads the old track");
        }

        /// <summary>
        /// The way a program does it, chapter 8 "DSKLEN": the track comes from chip memory through Agnus and
        /// Paula, goes in the image, and is read back into other memory.
        /// </summary>
        [Test]
        public void ATrackWrittenByDma_IsInTheImage_AndIsReadBack()
        {
            const uint registers = 0xDFF000, source = 0x10000, target = 0x20000;
            const int trackBytes = 12668, writeWords = (trackBytes / 2) + 4, readWords = 6400;
            byte[] disk = NewDisk();
            byte[] data = new byte[TrackBytes];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 7);
            byte[] track = AmigaTrackCoder.Encode(data, 0).Bits;
            Amiga500Machine machine = NewMachine();
            // Gives memory at address 0 instead of the ROM, so chip memory can be written and read.
            machine.Bus.WriteMemory(Status, 0);
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            Mount(machine, disk);
            Lines(machine, Motor);
            Lines(machine, Motor | Select0);
            TestRom.RunClocks(machine, ClocksPerSecond / 2);
            for (int i = 0; i < writeWords * 2; i += 2)
                machine.Bus.WriteMemory16(source + (uint)i, i < trackBytes ? (ushort)((track[i] << 8) | track[i + 1]) : (ushort)0xAAAA);
            machine.Bus.WriteMemory16(registers + 0x096, 0x8210);
            machine.Bus.WriteMemory16(registers + 0x09E, 0x7F00);
            machine.Bus.WriteMemory16(registers + 0x09E, 0x9100);

            Transfer(machine, registers, source, 0xC000 | writeWords);

            byte[] stored = new byte[TrackBytes];
            Array.Copy(disk, stored, TrackBytes);
            Assert.That(stored, Is.EqualTo(data));
            Assert.That(disk[TrackBytes], Is.EqualTo(1), "the other side");

            Transfer(machine, registers, target, 0x8000 | readWords);

            // One whole turn, from wherever the disk was.
            byte[] turn = new byte[trackBytes];
            for (int i = 0; i < trackBytes; i++) turn[i] = machine.Bus.ReadMemory(target + (uint)i);
            byte[] read = new byte[TrackBytes];
            Assert.That(AmigaTrackCoder.TryDecode(new FloppyTrack(turn, trackBytes * 8), 0, read), Is.True);
            Assert.That(read, Is.EqualTo(data));
        }

        // Starts a transfer and runs until the disk block interrupt is asked for, 0.5 seconds at most.
        private static void Transfer(Amiga500Machine machine, uint registers, uint address, int length)
        {
            const ushort diskBlock = 0x0002;
            machine.Bus.WriteMemory16(registers + 0x09C, diskBlock);
            machine.Bus.WriteMemory16(registers + 0x020, (ushort)(address >> 16));
            machine.Bus.WriteMemory16(registers + 0x022, (ushort)address);
            machine.Bus.WriteMemory16(registers + 0x024, 0x4000);
            machine.Bus.WriteMemory16(registers + 0x024, (ushort)length);
            machine.Bus.WriteMemory16(registers + 0x024, (ushort)length);
            for (int part = 0; part < 500 && (machine.Bus.ReadMemory16(registers + 0x01E) & diskBlock) == 0; part++)
                TestRom.RunClocks(machine, ClocksPerSecond / 1000);
            Assert.That(machine.Bus.ReadMemory16(registers + 0x01E) & diskBlock, Is.Not.Zero, "the transfer never ended");
            machine.Bus.WriteMemory16(registers + 0x024, 0x4000);
            // The drive sees at its next cell that the write has ended.
            TestRom.RunClocks(machine, 1000);
        }

        [TestCase(2 * DiskBytes, TestName = "HighDensityDisk_DoesNotFit")]
        [TestCase(100, TestName = "AFileOfTheWrongSize_DoesNotFit")]
        public void DoesNotFit(int bytes)
        {
            Amiga500Machine machine = NewMachine();
            Assert.That(Mount(machine, new byte[bytes]), Is.False);
            Assert.That(machine.Drive0.HasDisk, Is.False);

            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "amiga-floppy-" + Guid.NewGuid().ToString("N") + ".adf");
            try
            {
                File.WriteAllBytes(file, new byte[bytes]);
                Assert.That(machine.Storage.MediaProblem(AmigaMachineBase.FloppySlot, 0, file), Is.Not.Null.And.Not.Empty);
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Test]
        public void SecondDrive_IsThereOnlyWithTheOption_AndSaysWhatItIs()
        {
            Amiga500Machine machine = NewMachine();
            Lines(machine, Select1);
            Assert.That(Low(machine), Is.Zero, "no second drive");
            Assert.That(Mount(machine, NewDisk(), unit: 1), Is.False);

            machine.ConfigureFromArgs(new[] { "--floppy-drives=2" });
            Lines(machine, 0);
            machine.Bus.WriteMemory(0xBFD300, 0xFF);

            IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();
            int units = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].MediaCategory == MachineMediaType.Disks) units += slots[i].MaxUnits;
            }
            Assert.That(units, Is.EqualTo(2));
            Assert.That(Mount(machine, NewDisk(), unit: 1), Is.True);
            Lines(machine, Select1);
            // The identity of a 3.5 inch drive is the ready line low with the motor off.
            Assert.That(Low(machine), Is.EqualTo(ReadyLow | ChangedLow | TrackZeroLow));
            Lines(machine, Select0);
            Assert.That(Low(machine) & ReadyLow, Is.Zero, "the inside drive has no identity");
        }

        [TestCase("slowram", "0", "512", "1024", "1536")]
        [TestCase(AmigaMachineBase.FloppyDrivesOption, "1", "2", "3", "4")]
        public void Option_OffersEachValueByItself(string name, params string[] values)
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(Amiga500Machine));
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name != name) continue;
                Assert.That(options[i].Values, Is.EqualTo(values));
                Assert.That(options[i].ValueLabels[0], Is.Not.Empty.And.Not.EqualTo(values[0]));
                return;
            }
            Assert.Fail("no option " + name);
        }

        [TestCase("0")]
        [TestCase("5")]
        [TestCase("two")]
        public void DriveCount_IsOneToFour(string count)
            => Assert.Throws<ArgumentException>(() => NewMachine().ConfigureFromArgs(new[] { "--floppy-drives=" + count }));
    }
}
