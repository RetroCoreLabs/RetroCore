//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Timers that count the CNT pin, and timer B that looks at CNT while it counts timer A. Sources: MOS 6526
    /// data sheet, sections Interval timers and Control registers; W. Lorenz, A Software Model of the CIA6526 (a
    /// 0 is seen in this mode); the transistor-level study of the 8521, sections 5e, 8c, 9c and 12.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaCountPinTests
    {
        private static CiaTestChip Counting(uint timer, int latch, DeviceType part = DeviceType.CIA6526R1)
        {
            CiaTestChip cia = new CiaTestChip(part);
            cia.Chip.SetCntInput(false);
            cia.Run(Settle);
            cia.SetLatch(timer, latch);
            cia.Write(ControlOf(timer), 0x31);
            cia.Run(Settle);
            return cia;
        }

        /// <summary>
        /// A rising edge in clock E: the counter shows the count in E+3 and not before (study, sections 8c and 12). A
        /// falling edge does nothing (data sheet, Control registers).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void RisingEdge_IsCountedThreeClocksLater(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part, [Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = Counting(timer, 0x0103, part);
            Assert.That(cia.Counter(timer), Is.EqualTo(0x0103));
            for (int edge = 1; edge <= 20; edge++)
            {
                cia.Chip.SetCntInput(true);
                for (int since = 1; since <= 8; since++)
                {
                    cia.Run(1);
                    Assert.That(cia.Counter(timer), Is.EqualTo(0x0103 - (since < 3 ? edge - 1 : edge)), $"edge {edge}, E+{since}");
                }
                cia.Chip.SetCntInput(false);
                cia.Run(8);
                Assert.That(cia.Counter(timer), Is.EqualTo(0x0103 - edge), "a falling edge does not count");
            }
        }

        /// <summary>
        /// The counter stands at 0 until the next edge, and that one loads it: 2, 1, 0, 2 (Lorenz). The flag comes with
        /// the edge that loads, not with the one that gives the 0.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="latch">
        /// Latch value.
        /// </param>
        [Test]
        public void Zero_StandsUntilTheNextEdge([Values(TimerA, TimerB)] uint timer, [Range(0, 5)] int latch)
        {
            CiaTestChip cia = Counting(timer, latch);
            int value = latch;
            for (int edge = 0; edge < 30; edge++)
            {
                bool underflow = value == 0;
                value = underflow ? latch : value - 1;
                cia.Chip.SetCntInput(true);
                cia.Run(6);
                cia.Chip.SetCntInput(false);
                cia.Run(6);
                Assert.That(cia.Counter(timer), Is.EqualTo(value), $"edge {edge}");
                // Every eighth edge ends a byte of the serial port as well, which has a flag of its own.
                Assert.That(cia.Read(Interrupt) & FlagOf(timer), Is.EqualTo(underflow ? FlagOf(timer) : 0), $"flag, edge {edge}");
            }
        }

        /// <summary>
        /// A pin that does not move gives no counts, high or low.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="level">
        /// Level of CNT.
        /// </param>
        [Test]
        public void StandingPin_DoesNotCount([Values(TimerA, TimerB)] uint timer, [Values] bool level)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetCntInput(level);
            cia.SetLatch(timer, 3);
            cia.Run(Settle);
            cia.Write(ControlOf(timer), 0x31);
            cia.Run(100);
            Assert.That(cia.Counter(timer), Is.EqualTo(3));
            Assert.That(cia.Peek(Interrupt), Is.Zero);
        }

        /// <summary>
        /// Timer B with bits 6 and 5 both 1 counts timer A only while CNT is high (data sheet, Control registers); with
        /// bit 5 at 0 the pin does not matter.
        /// </summary>
        /// <param name="source">
        /// Bits 5 and 6 of control B.
        /// </param>
        /// <param name="level">
        /// Level of CNT.
        /// </param>
        [Test]
        public void TimerB_CountsTimerA_OnlyWhileCntIsHigh([Values(0x40, 0x60)] int source, [Values] bool level)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetCntInput(level);
            cia.SetLatch(TimerA, 9);
            cia.SetLatch(TimerB, 100);
            cia.Write(ControlB, source | 1);
            cia.Run(Settle);
            cia.Write(ControlA, 0x11);
            cia.Run(2 + 7 * 10 + 5);
            Assert.That(cia.Counter(TimerB), Is.EqualTo(source == 0x40 || level ? 93 : 100));
        }

        /// <summary>
        /// The level of CNT in the clock before the underflow decides (study, section 9c). The pin changes in the clock
        /// given; the clock before the underflow itself is left out, since the pin is in the middle of its change.
        /// </summary>
        /// <param name="offset">
        /// Clocks from the underflow to the change of the pin.
        /// </param>
        /// <param name="rises">
        /// The pin goes high.
        /// </param>
        [Test]
        public void TimerB_TakesTheLevelBeforeTheUnderflow([Values(-6, -4, -3, -2, 0, 1, 2, 4)] int offset, [Values] bool rises)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetCntInput(!rises);
            cia.SetLatch(TimerA, 20);
            cia.SetLatch(TimerB, 100);
            cia.Write(ControlB, 0x61);
            cia.Run(Settle);
            cia.Write(ControlA, 0x19);
            cia.Run(3 + 20 + offset);
            cia.Chip.SetCntInput(rises);
            cia.Run(20);
            bool counted = offset < 0 ? rises : !rises;
            Assert.That(cia.Counter(TimerB), Is.EqualTo(counted ? 99 : 100));
        }

        /// <summary>
        /// While the serial port sends, the chip's own clock is on the CNT pin and the inside looks at the pin (study,
        /// section 5e): timer B counts one edge for each bit sent.
        /// </summary>
        [Test]
        public void SerialOutput_ClocksTimerB()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(TimerA, 9);
            cia.SetLatch(TimerB, 100);
            cia.Write(ControlB, 0x21);
            cia.Write(ControlA, 0x51);
            cia.Run(Settle);
            for (int sent = 1; sent <= 3; sent++)
            {
                cia.Write(SerialData, 0x35);
                cia.Run(400);
                Assert.That(cia.Counter(TimerB), Is.EqualTo(100 - 8 * sent));
            }
        }
    }
}
