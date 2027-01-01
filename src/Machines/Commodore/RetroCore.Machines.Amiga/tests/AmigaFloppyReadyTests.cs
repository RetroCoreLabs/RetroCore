//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Path: Machines/Commodore/RetroCore.Machines.Amiga/tests/AmigaFloppyReadyTests.cs

using System.IO;
using NUnit.Framework;
using RetroCore.Machines.Amiga.Floppy;
using RetroIO.Storage.Formats.Images;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The ready line of a drive, with the times from the data sheets of the drives.
    /// </summary>
    [TestFixture]
    public class AmigaFloppyReadyTests
    {
        private const int SelectOn = 0xF7;
        private const int SelectAndMotorOn = 0x77;
        private const int AllOff = 0xFF;
        private const int Ready = 0x20;

        // 7 colour clocks in a cell, 3,546,895 colour clocks a second.
        private const double CellsInMillisecond = 3546.895 / 7;

        private long _clock;

        private AmigaFloppyDrive Drive(bool withDisk, bool hasIdentity = false)
        {
            _clock = 1_000_000;
            AmigaFloppyDrive drive = new AmigaFloppyDrive(0, (_, _) => { }, () => _clock, hasIdentity);
            if (withDisk) drive.Insert(new AdfTrackImage(new MemoryStream(new byte[80 * 2 * 11 * 512]), true));
            return drive;
        }

        private static bool IsReady(AmigaFloppyDrive drive) => (drive.StatusLines() & Ready) == 0;

        private static void Motor(AmigaFloppyDrive drive, bool on)
        {
            drive.SetControlLines(on ? (byte)(AllOff & 0x7F) : (byte)AllOff);
            drive.SetControlLines(on ? (byte)SelectAndMotorOn : (byte)SelectOn);
        }

        /// <summary>
        /// Hardware Reference Manual, table 8-5: a program waits 500 ms or for the ready line. So the line may not
        /// be later than that, and the motor start time of the JU-253 and the F-354C is 500 ms.
        /// </summary>
        [Test]
        public void Ready_ComesHalfASecondAfterTheMotor_AndNotLater()
        {
            AmigaFloppyDrive drive = Drive(true);
            Motor(drive, true);
            long almost = (long)(499 * CellsInMillisecond);
            drive.Turn(almost);
            Assert.That(IsReady(drive), Is.False, "499 ms");
            drive.Turn((long)(500 * CellsInMillisecond) - almost);
            Assert.That(IsReady(drive), Is.True, "500 ms");
        }

        /// <summary>
        /// F-354C specification, section 5: READY tells that "the disk is inserted and the number of disk
        /// rotations is fixed".
        /// </summary>
        [Test]
        public void Ready_NeverComes_WithoutADisk()
        {
            AmigaFloppyDrive drive = Drive(false);
            Motor(drive, true);
            drive.Turn((long)(2000 * CellsInMillisecond));
            Assert.That(IsReady(drive), Is.False);
        }

        /// <summary>
        /// FD-35HFN specification, section 8.3.13: READY is false 0.3 ms after the motor is turned off.
        /// </summary>
        [Test]
        public void Ready_IsGone300MicrosecondsAfterTheMotor()
        {
            AmigaFloppyDrive drive = Drive(true);
            Motor(drive, true);
            drive.Turn((long)(600 * CellsInMillisecond));
            Motor(drive, false);
            Assert.That(IsReady(drive), Is.True, "at once");
            _clock += (long)(0.29 * 7093.79);
            Assert.That(IsReady(drive), Is.True, "0.29 ms");
            _clock += (long)(0.02 * 7093.79);
            Assert.That(IsReady(drive), Is.False, "0.31 ms");
        }

        /// <summary>
        /// A drive that was not ready yet has no ready line to hold.
        /// </summary>
        [Test]
        public void MotorOff_BeforeReady_HoldsNothing()
        {
            AmigaFloppyDrive drive = Drive(true);
            Motor(drive, true);
            drive.Turn((long)(100 * CellsInMillisecond));
            Motor(drive, false);
            Assert.That(IsReady(drive), Is.False);
        }

        /// <summary>
        /// Hardware Reference Manual, table 8-5: with the motor off "configuration information" is on the line of an
        /// outside drive.
        /// </summary>
        [Test]
        public void Identity_OfAnOutsideDrive_StaysLow()
        {
            AmigaFloppyDrive drive = Drive(true, hasIdentity: true);
            Motor(drive, true);
            Motor(drive, false);
            _clock += 7_000_000;
            Assert.That(IsReady(drive), Is.True);
        }
    }
}
