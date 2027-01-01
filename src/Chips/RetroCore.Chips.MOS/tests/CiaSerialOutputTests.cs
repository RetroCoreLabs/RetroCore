//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The serial port as an output. Sources: MOS 6526 data sheet, section Serial port (two underflows of timer A
    /// for a bit, bit 7 first, SP changes when CNT falls and keeps the last bit); the cia-sdr-init, cia-sdr-delay,
    /// cia-sdr-load and cia-sdr-icr programs of the C64 test programs, recorded on a C64C and a C128D; the
    /// transistor-level study of the 8521, sections 5d, 5e, 11a and 11b.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaSerialOutputTests
    {
        /// <summary>
        /// Notes what the two serial pins do.
        /// </summary>
        private sealed class PinLog
        {
            private readonly CiaTestChip _cia;

            public PinLog(CiaTestChip cia)
            {
                _cia = cia;
                cia.Chip.OnCntOutput += level =>
                {
                    if (level != Cnt)
                    {
                        Cnt = level;
                        Edges.Add(cia.Now);
                        if (level)
                        {
                            Bits.Add(Sp);
                        }
                    }
                };
                cia.Chip.OnSpOutput += level =>
                {
                    if (level != Sp)
                    {
                        Sp = level;
                        SpChanges.Add(cia.Now);
                    }
                };
            }

            /// <summary>
            /// Level of CNT.
            /// </summary>
            public bool Cnt { get; private set; } = true;

            /// <summary>
            /// Level of SP.
            /// </summary>
            public bool Sp { get; private set; } = true;

            /// <summary>
            /// Clocks in which CNT changed: fall, rise, fall and so on.
            /// </summary>
            public List<long> Edges { get; } = new List<long>();

            /// <summary>
            /// SP at each rising edge of CNT.
            /// </summary>
            public List<bool> Bits { get; } = new List<bool>();

            /// <summary>
            /// Clocks in which SP changed.
            /// </summary>
            public List<long> SpChanges { get; } = new List<long>();

            /// <summary>
            /// Eight bits put together, bit 7 first.
            /// </summary>
            public int Byte(int index)
            {
                int value = 0;
                for (int i = 0; i < 8; i++)
                {
                    value = value << 1 | (Bits[8 * index + i] ? 1 : 0);
                }
                return value;
            }

            /// <summary>
            /// Starts again with an empty log.
            /// </summary>
            public void Clear()
            {
                Assert.That(_cia.Now, Is.GreaterThanOrEqualTo(0));
                Edges.Clear();
                Bits.Clear();
                SpChanges.Clear();
            }
        }

        // Output mode, timer A running since a load and start. Gives the clock of the first underflow.
        private static CiaTestChip Sender(int latch, out PinLog pins, out long underflow, DeviceType part = DeviceType.CIA6526R1)
        {
            CiaTestChip cia = new CiaTestChip(part);
            pins = new PinLog(cia);
            cia.SetLatch(TimerA, latch);
            cia.Write(ControlA, 0x40);
            cia.Run(Settle);
            pins.Clear();
            cia.Write(ControlA, 0x51);
            underflow = cia.Now + 3 + latch;
            return cia;
        }

        // Goes on until CNT has changed so often.
        private static void RunToEdge(CiaTestChip cia, PinLog pins, int edges)
        {
            for (int i = 0; i < 1000 && pins.Edges.Count < edges; i++)
            {
                cia.Run(1);
            }
            Assert.That(pins.Edges, Has.Count.EqualTo(edges));
        }

        // The first underflow at a clock or later.
        private static long UnderflowFrom(long clock, long first, int period)
        {
            while (first < clock)
            {
                first += period;
            }
            return first;
        }

        /// <summary>
        /// The flag can first be read four clocks after the 15th underflow that counts (measured by cia-sdr-init and
        /// cia-sdr-delay). The first one that counts is the first at W+2 or later, W being the clock of the write to
        /// register C (study, section 11b). Every phase of the write against the timer.
        /// </summary>
        /// <param name="latch">
        /// Latch of timer A.
        /// </param>
        [Test]
        public void Flag_ComesFourClocksAfterTheFifteenthUnderflow([Range(2, 24)] int latch)
        {
            for (int phase = 0; phase <= latch; phase++)
            {
                CiaTestChip cia = Sender(latch, out _, out long underflow);
                cia.Run(2 * latch + phase);
                cia.Write(SerialData, 0x5A);
                long first = UnderflowFrom(cia.Now + 2, underflow, latch + 1);
                long flag = first + 14 * (latch + 1) + 4;
                cia.RunTo(flag - 1);
                Assert.That(cia.Peek(Interrupt) & FromSerial, Is.Zero, $"phase {phase}, one clock early");
                cia.Run(1);
                Assert.That(cia.Peek(Interrupt) & FromSerial, Is.EqualTo(FromSerial), $"phase {phase}");
            }
        }

        /// <summary>
        /// CNT falls after the first counted underflow, rises after the second and so on, sixteen edges in all, each the
        /// same time after its underflow; that time is one to three clocks, and no document gives it exactly (data sheet,
        /// Serial port). Then CNT stays high.
        /// </summary>
        /// <param name="latch">
        /// Latch of timer A.
        /// </param>
        [Test]
        public void Cnt_HasOneEdgeForEachUnderflow([Range(1, 20)] int latch)
        {
            CiaTestChip cia = Sender(latch, out PinLog pins, out long underflow);
            cia.Run(17);
            cia.Write(SerialData, 0xC3);
            long first = UnderflowFrom(cia.Now + 2, underflow, latch + 1);
            cia.RunTo(first + 30 * (latch + 1));
            Assert.That(pins.Edges, Has.Count.EqualTo(16));
            long delay = pins.Edges[0] - first;
            Assert.That(delay, Is.InRange(1, 3));
            for (int i = 0; i < 16; i++)
            {
                Assert.That(pins.Edges[i], Is.EqualTo(first + i * (latch + 1) + delay), $"edge {i + 1}");
            }
            Assert.That(pins.Cnt, Is.True);
        }

        /// <summary>
        /// All 256 bytes: bit 7 first, SP changes only in the clock in which CNT falls and keeps the last bit at the end
        /// (data sheet, Serial port).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        [Test]
        public void Bits_ComeOutBitSevenFirst_AndChangeWhenCntFalls(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA6526R2, DeviceType.CIA8520)] DeviceType part)
        {
            CiaTestChip cia = Sender(5, out PinLog pins, out _, part);
            cia.Write(SerialData, 0x00);
            cia.Run(200);
            for (int value = 0; value < 256; value++)
            {
                pins.Clear();
                cia.Write(SerialData, value);
                cia.Run(17 * 6 + value % 6 + 6);
                Assert.That(pins.Bits, Has.Count.EqualTo(8));
                Assert.That(pins.Byte(0), Is.EqualTo(value));
                for (int i = 0; i < pins.SpChanges.Count; i++)
                {
                    int edge = pins.Edges.IndexOf(pins.SpChanges[i]);
                    Assert.That(edge, Is.GreaterThanOrEqualTo(0).And.Matches<int>(at => at % 2 == 0), $"${value:X2}: SP moves with a fall");
                }
                Assert.That(pins.Sp, Is.EqualTo((value & 1) != 0), "SP keeps the last bit");
                Assert.That(cia.Read(SerialData), Is.EqualTo(value), "register C keeps the byte");
            }
        }

        /// <summary>
        /// A byte written while another is sent waits and follows without a gap (data sheet, Serial port; cia-sdr-load):
        /// 32 edges, one for each underflow. All 65536 pairs.
        /// </summary>
        /// <param name="high">
        /// Upper half of the first byte.
        /// </param>
        [Test]
        public void SecondByte_FollowsWithoutAGap([Range(0, 15)] int high)
        {
            const int Latch = 1;
            CiaTestChip cia = Sender(Latch, out PinLog pins, out _);
            for (int pair = high << 12; pair < (high + 1) << 12; pair++)
            {
                pins.Clear();
                cia.Write(SerialData, pair >> 8);
                cia.Run(8);
                cia.Write(SerialData, pair);
                cia.Run(34 * (Latch + 1) + 8);
                if (pins.Edges.Count != 32 || pins.Edges[31] - pins.Edges[0] != 31 * (Latch + 1))
                {
                    Assert.That(pins.Edges, Has.Count.EqualTo(32), $"${pair:X4}");
                    Assert.That(pins.Edges[31] - pins.Edges[0], Is.EqualTo(31 * (Latch + 1)), $"${pair:X4}");
                }
                if ((pins.Byte(0) << 8 | pins.Byte(1)) != pair)
                {
                    Assert.That(pins.Byte(0) << 8 | pins.Byte(1), Is.EqualTo(pair));
                }
            }
        }

        /// <summary>
        /// The flag comes for each byte, 16 underflows apart (data sheet, Serial port).
        /// </summary>
        [Test]
        public void SecondByte_GivesItsOwnFlag()
        {
            CiaTestChip cia = Sender(9, out _, out long underflow);
            cia.Write(SerialData, 0x12);
            long first = UnderflowFrom(cia.Now + 2, underflow, 10) + 140 + 4;
            cia.Run(30);
            cia.Write(SerialData, 0x34);
            for (int i = 0; i < 2; i++)
            {
                cia.RunTo(first + 160 * i - 1);
                Assert.That(cia.Peek(Interrupt) & FromSerial, Is.Zero, $"byte {i + 1}, one clock early");
                cia.Run(1);
                Assert.That(cia.Read(Interrupt) & FromSerial, Is.EqualTo(FromSerial), $"byte {i + 1}");
            }
            cia.Run(400);
            Assert.That(cia.Read(Interrupt) & FromSerial, Is.Zero, "two bytes, two flags");
        }

        /// <summary>
        /// A byte that waits is replaced by a further write (study, section 11b): of three bytes the first and the last
        /// go out.
        /// </summary>
        [Test]
        public void WaitingByte_IsReplacedByAFurtherWrite()
        {
            CiaTestChip cia = Sender(9, out PinLog pins, out _);
            cia.Write(SerialData, 0x81);
            cia.Run(40);
            cia.Write(SerialData, 0x55);
            cia.Run(40);
            Assert.That(cia.Read(SerialData), Is.EqualTo(0x55), "register C gives the last byte written");
            cia.Write(SerialData, 0x3C);
            cia.Run(1000);
            Assert.That(pins.Bits, Has.Count.EqualTo(16));
            Assert.That(pins.Byte(0), Is.EqualTo(0x81));
            Assert.That(pins.Byte(1), Is.EqualTo(0x3C));
        }

        /// <summary>
        /// Nothing is sent while timer A stands, and nothing is lost when it starts again (data sheet).
        /// </summary>
        [Test]
        public void StoppedTimer_HoldsTheTransfer()
        {
            CiaTestChip cia = Sender(9, out PinLog pins, out _);
            cia.Write(SerialData, 0xB4);
            for (int i = 0; i < 40; i++)
            {
                cia.Run(7);
                cia.Write(ControlA, 0x40);
                cia.Run(Settle);
                int edges = pins.Edges.Count;
                cia.Run(100);
                Assert.That(pins.Edges, Has.Count.EqualTo(edges), "timer A stands");
                cia.Write(ControlA, 0x41);
            }
            cia.Run(300);
            Assert.That(pins.Bits, Has.Count.EqualTo(8));
            Assert.That(pins.Byte(0), Is.EqualTo(0xB4));
        }

        /// <summary>
        /// The two underflows of a bit come from timer A in continuous mode; in one-shot mode each run gives one edge
        /// (data sheet, Serial port).
        /// </summary>
        [Test]
        public void OneShotTimer_GivesOneEdgeForEachRun()
        {
            CiaTestChip cia = new CiaTestChip();
            PinLog pins = new PinLog(cia);
            cia.SetLatch(TimerA, 5);
            cia.Write(ControlA, 0x48);
            cia.Run(Settle);
            pins.Clear();
            cia.Write(SerialData, 0x69);
            for (int run = 1; run <= 16; run++)
            {
                cia.Write(ControlA, 0x59);
                cia.Run(40);
                Assert.That(pins.Edges, Has.Count.EqualTo(run));
                Assert.That(cia.Peek(Interrupt) & FromSerial, Is.EqualTo(run >= 15 ? FromSerial : 0), $"run {run}");
            }
            Assert.That(pins.Byte(0), Is.EqualTo(0x69));
        }

        /// <summary>
        /// With latch 0 timer A underflows in every clock and the serial port sees no more than the first of them: it
        /// needs a clock without an underflow in between (study, section 11b; cia-sdr-icr). So nothing is sent until the
        /// latch is changed.
        /// </summary>
        [Test]
        public void LatchZero_SendsNothing()
        {
            CiaTestChip cia = Sender(0, out PinLog pins, out _);
            cia.Run(20);
            cia.Write(SerialData, 0x55);
            cia.Run(200);
            Assert.That(pins.Edges, Has.Count.LessThanOrEqualTo(1));
            Assert.That(cia.Peek(Interrupt) & FromSerial, Is.Zero);
            cia.Write(TimerA, 7);
            cia.Run(200);
            Assert.That(cia.Peek(Interrupt) & FromSerial, Is.EqualTo(FromSerial), "then the byte goes out");
            Assert.That(pins.Byte(0), Is.EqualTo(0x55));
        }

        /// <summary>
        /// A byte written in input mode starts nothing, also not when the port becomes an output later (study, section
        /// 11b).
        /// </summary>
        [Test]
        public void ByteWrittenInInputMode_IsNeverSent()
        {
            CiaTestChip cia = new CiaTestChip();
            PinLog pins = new PinLog(cia);
            cia.SetLatch(TimerA, 5);
            cia.Write(ControlA, 0x11);
            cia.Write(SerialData, 0x55);
            cia.Run(200);
            cia.Write(ControlA, 0x41);
            cia.Run(400);
            Assert.That(pins.Edges, Is.Empty);
            Assert.That(cia.Read(Interrupt) & FromSerial, Is.Zero);
            Assert.That(cia.Read(SerialData), Is.EqualTo(0x55), "stored all the same");
            cia.Write(SerialData, 0x99);
            cia.Run(200);
            Assert.That(pins.Byte(0), Is.EqualTo(0x99));
        }

        /// <summary>
        /// Edges on CNT and SP from outside put nothing into a byte that is being sent.
        /// </summary>
        [Test]
        public void OutsideEdges_DoNothingInOutputMode()
        {
            CiaTestChip cia = Sender(200, out _, out _);
            _ = cia.ReceiveBits(0x77, 8);
            _ = cia.ReceiveBits(0x77, 8);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt) & FromSerial, Is.Zero);
            Assert.That(cia.Read(SerialData), Is.Zero);
        }

        /// <summary>
        /// SP is low from the change to output until the first byte: in input mode the store of the last bit is held at 0
        /// (study, section 11a).
        /// </summary>
        [Test]
        public void Sp_IsLowBeforeTheFirstByte()
        {
            CiaTestChip cia = new CiaTestChip();
            PinLog pins = new PinLog(cia);
            Assert.That(pins.Sp, Is.True, "an input: the pin is let go");
            cia.Write(ControlA, 0x40);
            cia.Run(4);
            Assert.That(pins.Sp, Is.False);
            Assert.That(pins.Cnt, Is.True);
        }

        /// <summary>
        /// In input mode SP is let go (data sheet, Serial port; study, section 5d), whatever the last bit was. The board's
        /// pull-up then makes it high.
        /// </summary>
        /// <param name="underflows">
        /// Underflows counted before the change to input.
        /// </param>
        [Test]
        public void Sp_IsLetGoInInputMode([Values(1, 2, 9, 16)] int underflows)
        {
            const int Latch = 40;
            CiaTestChip cia = Sender(Latch, out PinLog pins, out long underflow);
            cia.Write(SerialData, 0x00);
            cia.RunTo(underflow + (underflows - 1) * (Latch + 1) + 20);
            Assert.That(pins.Sp, Is.False, "a bit of the byte");
            cia.Write(ControlA, 0x01);
            cia.Run(Settle);
            Assert.That(pins.Sp, Is.True);
        }

        /// <summary>
        /// A reset lets both pins go (data sheet, Reset; study, section 11b).
        /// </summary>
        /// <param name="edges">
        /// Edges of CNT before the reset.
        /// </param>
        [Test]
        public void Reset_LetsBothPinsGo([Values(1, 7, 15)] int edges)
        {
            CiaTestChip cia = Sender(19, out PinLog pins, out _);
            cia.Write(SerialData, 0x00);
            RunToEdge(cia, pins, edges);
            cia.Run(6);
            Assert.That(pins.Cnt || pins.Sp, Is.False, "both low before it");
            cia.Chip.Reset();
            cia.Run(1);
            Assert.That(pins.Cnt, Is.True, "CNT");
            Assert.That(pins.Sp, Is.True, "SP");
        }

        /// <summary>
        /// A reset ends the transfer: no more edges, no flag (study, section 11b).
        /// </summary>
        /// <param name="edges">
        /// Edges of CNT before the reset.
        /// </param>
        [Test]
        public void Reset_StopsTheTransfer([Values(1, 2, 7, 15)] int edges)
        {
            CiaTestChip cia = Sender(19, out PinLog pins, out _);
            cia.Write(SerialData, 0x00);
            RunToEdge(cia, pins, edges);
            cia.Run(6);
            cia.Chip.Reset();
            cia.SetLatch(TimerA, 5);
            cia.Write(ControlA, 0x11);
            cia.Run(400);
            cia.Write(ControlA, 0x51);
            cia.Run(4);
            pins.Clear();
            cia.Run(400);
            Assert.That(pins.Edges, Is.Empty);
            Assert.That(cia.Read(Interrupt) & FromSerial, Is.Zero);
        }

        /// <summary>
        /// The direction changed to input after each number of underflows, the wait before it long enough for everything to
        /// go through. With 1 to 7 bits shifted the flag comes as if the byte were finished; before the first bit and
        /// after the eighth it does not (study, section 11b; cia-sdr-icr). The transfer is gone, the byte that waits too,
        /// and CNT is high.
        /// </summary>
        /// <param name="underflows">
        /// Underflows counted before the change; a bit is shifted by the odd ones.
        /// </param>
        [Test]
        public void ChangeToInput_AfterEachBit([Range(0, 17)] int underflows)
        {
            const int Latch = 40;
            CiaTestChip cia = Sender(Latch, out PinLog pins, out long underflow);
            cia.Write(SerialData, 0x00);
            if (underflows < 15)
            {
                cia.Run(8);
                cia.Write(SerialData, 0x00);        // one more byte waits
            }
            cia.RunTo(underflow + (underflows - 1) * (Latch + 1) + 20);
            Assert.That(pins.Edges, Has.Count.EqualTo(Math.Min(underflows, 16)));
            Assert.That(cia.Read(Interrupt) & FromSerial, Is.EqualTo(underflows >= 15 ? FromSerial : 0), "the byte's own flag");

            cia.Write(ControlA, 0x01);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt) & FromSerial, Is.EqualTo(underflows is >= 1 and <= 14 ? FromSerial : 0), "flag of the change");
            Assert.That(pins.Cnt, Is.True, "CNT is let go");

            pins.Clear();
            cia.Run(1000);
            Assert.That(pins.Edges, Is.Empty, "nothing goes on");
            Assert.That(cia.Read(Interrupt) & FromSerial, Is.Zero);
        }

        /// <summary>
        /// Back to output after the change of the test before. When CNT was low at the change to input, its rise counted as
        /// a bit, so this change gives a flag though nothing was sent; when it was high for long, it gives none (measured by
        /// cia-sdr-icr-test2 on a real machine). The waiting byte does not come back.
        /// </summary>
        /// <param name="underflows">
        /// Underflows counted before the first change.
        /// </param>
        [Test]
        public void ChangeToInputAndBack_CountsTheRiseOfCnt([Range(0, 14)] int underflows)
        {
            const int Latch = 40;
            CiaTestChip cia = Sender(Latch, out PinLog pins, out long underflow);
            cia.Write(SerialData, 0x00);
            cia.Run(8);
            cia.Write(SerialData, 0x00);
            cia.RunTo(underflow + (underflows - 1) * (Latch + 1) + 20);
            cia.Write(ControlA, 0x01);
            cia.Run(100);
            _ = cia.Read(Interrupt);
            pins.Clear();

            cia.Write(ControlA, 0x41);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt) & FromSerial, Is.EqualTo(underflows % 2 == 1 ? FromSerial : 0));
            cia.Run(1000);
            Assert.That(pins.Edges, Is.Empty, "the waiting byte is gone");
            Assert.That(cia.Read(Interrupt) & FromSerial, Is.Zero);
        }

        /// <summary>
        /// A write to control A that keeps bit 6 does not disturb a transfer.
        /// </summary>
        [Test]
        public void ControlWrite_ThatKeepsTheDirection_ChangesNothing()
        {
            CiaTestChip cia = Sender(12, out PinLog pins, out _);
            cia.Write(SerialData, 0x9D);
            for (int i = 0; i < 100; i++)
            {
                cia.Run(3);
                cia.Write(ControlA, i % 2 == 0 ? 0xC7 : 0x41);
            }
            Assert.That(pins.Bits, Has.Count.EqualTo(8));
            Assert.That(pins.Byte(0), Is.EqualTo(0x9D));
        }

        /// <summary>
        /// Timer B has nothing to do with the serial port.
        /// </summary>
        [Test]
        public void TimerB_DoesNotClockTheSerialPort()
        {
            CiaTestChip cia = new CiaTestChip();
            PinLog pins = new PinLog(cia);
            cia.SetLatch(TimerB, 5);
            cia.Write(ControlB, 0x11);
            cia.Write(ControlA, 0x40);
            cia.Write(SerialData, 0x00);
            cia.Run(500);
            Assert.That(pins.Edges, Is.Empty);
        }
    }
}
