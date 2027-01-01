//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The serial port when a byte that is being sent is broken off by a change to input, for each clock of the change
    /// against the underflows of timer A.
    /// </summary>
    /// <remarks>
    /// Source: the cia-sdr-icr programs of the C64 test programs, recorded on real machines. A round of theirs starts
    /// timer A and the output with $51 in control register A, writes a byte, waits, and writes 0 to the control
    /// register: timer stopped, port an input. The wait is one clock longer in each of 1000 rounds, and the programs
    /// hold a table of the interrupt register for every round and for the timer values 0 to 127: read after the stop
    /// (cia-sdr-icr-test2) and read eight clocks after the next start (all of them). The bits 1 to 7 of a byte are
    /// alike in those tables, the eighth differs.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaSerialDirectionChangeTests
    {
        private const int Latch = 19;
        private const int Period = Latch + 1;

        // One round. The underflow with the given number (1 makes CNT fall for the first bit, 2 makes it rise, and so
        // on) comes in clock U, and the control register is written in clock U + distance - 1, so that the first
        // clock in which the port is an input is U + distance.
        private static void Round(int latch, int underflowNumber, int distance, out int afterStop, out int afterStart)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(TimerA, latch);
            cia.Write(ControlA, 0x00);
            cia.Run(Settle);
            cia.Write(ControlA, 0x51);
            long underflow = cia.Now + 3 + latch;
            cia.Run(4);
            cia.Write(SerialData, 0x55);
            while (underflow < cia.Now + 2)
            {
                underflow += latch + 1;             // the first underflow that counts (CiaSerialOutputTests)
            }
            underflow += (underflowNumber - 1) * (latch + 1);

            cia.RunTo(underflow + distance - 1 - 8);
            _ = cia.Read(Interrupt);
            cia.Run(8);
            cia.Write(ControlA, 0x00);
            cia.Run(40);
            afterStop = cia.Read(Interrupt) & FromSerial;

            cia.Write(ControlA, 0x51);
            cia.Run(4);
            cia.Write(SerialData, 0x55);
            cia.Run(4);
            afterStart = cia.Read(Interrupt) & FromSerial;
        }

        /// <summary>
        /// The change comes so many clocks after an underflow that makes CNT fall, in the bits 1 to 7. The next start
        /// gives the flag when CNT was low at the change (4 clocks and more), and also for 2 clocks, but not for 3
        /// (cia-sdr-icr, timer values 6 to 127: the table reads nothing, nothing, flag, nothing, flag from the
        /// underflow on). The stop itself gives the flag when a bit of the byte has been counted (cia-sdr-icr-test2).
        /// </summary>
        /// <param name="bit">
        /// Which bit of the byte, 1 to 7.
        /// </param>
        /// <param name="distance">
        /// Clocks from the underflow to the first clock as an input.
        /// </param>
        [Test]
        public void ChangeToInput_AfterAFall_BitsOneToSeven([Values(1, 2, 5, 7)] int bit, [Range(0, 9)] int distance)
        {
            Round(Latch, 2 * bit - 1, distance, out int afterStop, out int afterStart);
            Assert.That(afterStart, Is.EqualTo(distance == 2 || distance >= 4 ? FromSerial : 0), "after the next start");
            Assert.That(afterStop, Is.EqualTo(bit > 1 || distance >= 5 ? FromSerial : 0), "after the stop");
        }

        /// <summary>
        /// The same in the eighth bit: the flag for 2 clocks is not there (cia-sdr-icr: the last row of each table).
        /// </summary>
        /// <param name="distance">
        /// Clocks from the underflow to the first clock as an input.
        /// </param>
        [Test]
        public void ChangeToInput_AfterTheEighthFall([Range(0, 9)] int distance)
        {
            Round(Latch, 15, distance, out int afterStop, out int afterStart);
            Assert.That(afterStart, Is.EqualTo(distance >= 4 ? FromSerial : 0), "after the next start");
            if (distance <= 4)
            {
                // Later than that the flag of the finished byte is there as well.
                Assert.That(afterStop, Is.EqualTo(FromSerial), "after the stop: seven bits were counted");
            }
        }

        /// <summary>
        /// The change comes so many clocks after an underflow that makes CNT rise. Up to 4 clocks the next start gives
        /// the flag as if CNT were still low, from 5 clocks on it gives none (cia-sdr-icr, timer values 6 to 127: five
        /// entries with the flag from the underflow on, then none). The eighth rise is the one after the byte's own
        /// flag.
        /// </summary>
        /// <param name="bit">
        /// Which bit of the byte.
        /// </param>
        /// <param name="distance">
        /// Clocks from the underflow to the first clock as an input.
        /// </param>
        [Test]
        public void ChangeToInput_AfterARise([Values(1, 4, 7, 8)] int bit, [Range(0, 9)] int distance)
        {
            Round(Latch, 2 * bit, distance, out _, out int afterStart);
            Assert.That(afterStart, Is.EqualTo(distance <= 4 ? FromSerial : 0));
        }

        /// <summary>
        /// The middle of each half of a bit: CNT low gives the flag after the next start, CNT high gives none
        /// (cia-sdr-icr).
        /// </summary>
        /// <param name="underflowNumber">
        /// The underflow before the change: the odd ones make CNT fall.
        /// </param>
        [Test]
        public void ChangeToInput_InTheMiddleOfAHalfBit([Range(1, 16)] int underflowNumber)
        {
            Round(Latch, underflowNumber, Period / 2, out _, out int afterStart);
            Assert.That(afterStart, Is.EqualTo(underflowNumber % 2 == 1 ? FromSerial : 0));
        }

        /// <summary>
        /// With 0 in timer A there is an underflow in every clock. The byte never ends, yet the stop gives the flag and
        /// the next start gives it again, for every length of the wait: all 1000 entries of the tables for timer value
        /// 0 are $09 (cia-sdr-icr-0 and cia-sdr-icr-test2). So one bit has been counted and CNT is low.
        /// </summary>
        /// <param name="wait">
        /// Clocks from the write of the byte to the stop.
        /// </param>
        [Test]
        public void LatchZero_BothChangesOfDirectionGiveTheFlag([Values(20, 21, 22, 23, 50, 400, 1200)] int wait)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(TimerA, 0);
            cia.Write(ControlA, 0x00);
            cia.Run(Settle);
            for (int round = 0; round < 3; round++)
            {
                _ = cia.Read(Interrupt);
                cia.Write(ControlA, 0x51);
                cia.Run(4);
                cia.Write(SerialData, 0x55);
                cia.Run(4);
                int afterStart = cia.Read(Interrupt);
                if (round > 0)
                {
                    Assert.That(afterStart, Is.EqualTo(FromTimerA | FromSerial), $"round {round}, after the start");
                }
                cia.Run(wait - 4);
                Assert.That(cia.Read(Interrupt), Is.EqualTo(FromTimerA), $"round {round}: the byte does not end");
                cia.Run(8);
                cia.Write(ControlA, 0x00);
                cia.Run(40);
                Assert.That(cia.Read(Interrupt), Is.EqualTo(FromTimerA | FromSerial), $"round {round}, after the stop");
            }
        }
    }
}
