//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Devices.SCSI;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The chips of the CMD hard disk get their clocks inside an instruction of the drive's CPU: a chip register is
    /// read in the clock in which the 65C02 reads it, not as the chip was when the instruction began.
    /// </summary>
    /// <remarks>
    /// The drive runs a ROM of the test's own, which only jumps to a program in the RAM. Timer 1 of VIA 1 counts
    /// the clocks of the board (6522 data sheet, "Timer 1 Operation": the counter goes down by one on each clock),
    /// so reading it twice tells how many clocks lie between the two reads.
    /// </remarks>
    [TestFixture]
    public class CmdHdAccessClockTests
    {
        private const uint Program = 0x0300;
        private const uint Via1Timer1Low = 0x8004;
        private const uint Via1Timer1High = 0x8005;
        private const int RomSize = 0x4000;

        /// <summary>
        /// LDA abs reads its data in its fourth and last clock, LDA (zp,X) in its sixth and last (MCS6500 Hardware
        /// Manual, appendix A; the same counts in the 65C02). Between the two reads of the timer lie the three
        /// clocks of STA zp and the six of LDA (zp,X). With the chips clocked after each instruction the second
        /// read would see the timer as it was when LDA (zp,X) began.
        /// </summary>
        [Test]
        public void TimerReadByTwoInstructions_ShowsTheClocksBetweenTheTwoReads()
        {
            CmdHdDrive drive = DriveThatRuns(
                0xAD, 0x04, 0x80,       // LDA $8004
                0x85, 0x20,             // STA $20
                0xA1, 0x10,             // LDA ($10,X)  with X = 0 and $10/$11 = $8004
                0x85, 0x21,             // STA $21
                0x4C, 0x09, 0x03);      // JMP to itself
            drive.Poke(0x10, 0x04);
            drive.Poke(0x11, 0x80);
            drive.Poke(Via1Timer1Low, 0xFF);
            drive.Poke(Via1Timer1High, 0xFF);

            for (int i = 0; i < 6; i++)
            {
                drive.Step();
            }

            int first = drive.Peek(0x20);
            int second = drive.Peek(0x21);
            Assert.That((first - second) & 0xFF, Is.EqualTo(3 + 6));
        }

        // A CMD hard disk whose ROM jumps to the given program in the RAM, run until it is there.
        private static CmdHdDrive DriveThatRuns(params byte[] program)
        {
            byte[] rom = new byte[RomSize];
            for (int i = 0; i < rom.Length; i++)
            {
                rom[i] = 0xEA;
            }
            // The ROM is at $C000-$FFFF. At $C000: LDX #0, JMP Program. The reset vector points there.
            rom[0] = 0xA2;
            rom[1] = 0x00;
            rom[2] = 0x4C;
            rom[3] = (byte)(Program & 0xFF);
            rom[4] = (byte)(Program >> 8);
            rom[0x3FFC] = 0x00;
            rom[0x3FFD] = 0xC0;

            SCSIConfigurableHDDRegistration.Register();
            CmdHdDrive drive = new CmdHdDrive(rom, CmdHdDiskImage.InMemory(CmdHdTestRig.SmallDiskSectors));
            drive.Reset();
            for (int i = 0; i < program.Length; i++)
            {
                drive.Poke(Program + (uint)i, program[i]);
            }
            for (int i = 0; i < 10 && drive.ProgramCounter != Program; i++)
            {
                drive.Step();
            }
            Assert.That(drive.ProgramCounter, Is.EqualTo(Program), "the ROM of the test reached the program");
            return drive;
        }
    }
}
