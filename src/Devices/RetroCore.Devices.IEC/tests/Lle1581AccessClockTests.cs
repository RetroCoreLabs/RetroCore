//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The chips of the 1581 get their clocks inside an instruction of the drive's CPU: a chip register is read in
    /// the clock in which the 6502 reads it, not as the chip was when the instruction began.
    /// </summary>
    /// <remarks>
    /// The drive runs a ROM of the test's own, which only jumps to a program in the RAM. Timer A of the CIA counts
    /// the clocks of the board (6526 data sheet, "Interval Timers": the timer counts down on each clock while it
    /// runs), so reading it twice tells how many clocks lie between the two reads.
    /// </remarks>
    [TestFixture]
    public class Lle1581AccessClockTests
    {
        private const uint Program = 0x0300;
        private const uint CiaTimerALow = 0x4004;
        private const uint CiaTimerAHigh = 0x4005;
        private const uint CiaControlA = 0x400E;
        private const int StartAndLoad = 0x11;

        /// <summary>
        /// LDA abs reads its data in its fourth and last clock, LDA (zp,X) in its sixth and last (MCS6500 Hardware
        /// Manual, appendix A). Between the two reads of the timer lie the six clocks of the second instruction. With
        /// the chips clocked after each instruction the second read would see the timer as it was after the first
        /// instruction: four clocks on, not six.
        /// </summary>
        [Test]
        public void TimerReadByTwoInstructions_ShowsTheClocksBetweenTheTwoReads()
        {
            Lle1581Drive drive = DriveThatRuns(
                0xAD, 0x04, 0x40,       // LDA $4004
                0x85, 0x20,             // STA $20
                0xA1, 0x10,             // LDA ($10,X)  with X = 0 and $10/$11 = $4004
                0x85, 0x21,             // STA $21
                0x4C, 0x09, 0x03);      // JMP to itself
            drive.Poke(0x10, 0x04);
            drive.Poke(0x11, 0x40);
            drive.Poke(CiaTimerALow, 0xFF);
            drive.Poke(CiaTimerAHigh, 0xFF);
            drive.Poke(CiaControlA, StartAndLoad);

            for (int i = 0; i < 6; i++)
            {
                drive.Step();
            }

            int first = drive.Peek(0x20);
            int second = drive.Peek(0x21);
            // STA $20 takes three clocks, LDA ($10,X) six, and its read is in the sixth.
            Assert.That((first - second) & 0xFF, Is.EqualTo(3 + 6));
        }

        // A 1581 whose ROM jumps to the given program in the RAM, run until it is there.
        private static Lle1581Drive DriveThatRuns(params byte[] program)
        {
            byte[] rom = new byte[Lle1581Drive.RomImageSize];
            for (int i = 0; i < rom.Length; i++)
            {
                rom[i] = 0xEA;
            }
            // The ROM is at $8000-$FFFF. At $8000: LDX #0, JMP Program. The reset vector points there.
            rom[0] = 0xA2;
            rom[1] = 0x00;
            rom[2] = 0x4C;
            rom[3] = (byte)(Program & 0xFF);
            rom[4] = (byte)(Program >> 8);
            rom[0x7FFC] = 0x00;
            rom[0x7FFD] = 0x80;

            Lle1581Drive drive = new Lle1581Drive(rom, 8);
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
