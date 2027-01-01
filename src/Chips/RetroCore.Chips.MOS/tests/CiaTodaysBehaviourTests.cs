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
    /// What no document says. These tests hold what the emulated chip does today, so that a change is seen; they do not
    /// show that a real chip does the same. Where a document or a measurement turns up that says otherwise, the test
    /// is wrong and not the chip. The last tests are about members that no real chip has: whole bytes given to and taken
    /// from the serial port, and events for a watcher.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaTodaysBehaviourTests
    {
        /// <summary>
        /// CNT changes three clocks after its underflow, as a logic design of the chip has it. Nobody has measured the pin.
        /// </summary>
        [Test]
        public void SerialOutput_CntChangesThreeClocksAfterTheUnderflow()
        {
            CiaTestChip cia = new CiaTestChip();
            List<long> edges = new List<long>();
            cia.Chip.OnCntOutput += _ => edges.Add(cia.Now);
            cia.SetLatch(TimerA, 20);
            cia.Write(ControlA, 0x51);
            long underflow = cia.Now + 23;
            cia.Write(SerialData, 0x55);
            cia.Run(500);
            Assert.That(edges, Has.Count.EqualTo(16));
            Assert.That(edges[0], Is.EqualTo(underflow + 3));
        }

        /// <summary>
        /// The flag of a change of direction in the middle of a byte comes in the first clock after the write, as a logic
        /// design of the chip has it. Nobody has measured the clock.
        /// </summary>
        /// <param name="underflows">
        /// Underflows before the change.
        /// </param>
        [Test]
        public void DirectionChange_TheFlagComesInTheNextClock([Range(1, 14)] int underflows)
        {
            CiaTestChip cia = Sending(underflows, 10);
            cia.Write(ControlA, 0x01);
            Assert.That(cia.Peek(Interrupt) & FromSerial, Is.Zero);
            cia.Run(1);
            Assert.That(cia.Peek(Interrupt) & FromSerial, Is.EqualTo(FromSerial));
        }

        /// <summary>
        /// A change of direction just after the first underflow of a byte: from the fourth clock on the bit has been counted
        /// and the flag comes.
        /// </summary>
        /// <param name="late">
        /// Clocks from the underflow to the change.
        /// </param>
        [Test]
        public void DirectionChange_JustAfterTheFirstFall([Range(0, 8)] int late)
        {
            CiaTestChip cia = Sending(1, late);
            cia.Write(ControlA, 0x01);
            cia.Run(Settle);
            Assert.That(cia.Peek(Interrupt) & FromSerial, Is.EqualTo(late >= 4 ? FromSerial : 0));
        }

        /// <summary>
        /// A byte written after the flag of the one before it, while the last bit is still on its way, goes out too.
        /// </summary>
        /// <param name="late">
        /// Clocks from the 15th underflow to the write.
        /// </param>
        [Test]
        public void SerialOutput_ByteWrittenDuringTheLastBit([Range(0, 45)] int late)
        {
            CiaTestChip cia = Sending(15, 0);
            int rises = 0;
            int bits = 0;
            bool sp = false;
            cia.Chip.OnSpOutput += level => sp = level;
            cia.Chip.OnCntOutput += level =>
            {
                if (level)
                {
                    rises++;
                    bits = bits << 1 | (sp ? 1 : 0);
                }
            };
            cia.Run(late);
            rises = 0;
            cia.Write(SerialData, 0xA6);
            cia.Run(1000);
            Assert.That(rises, Is.EqualTo(8).Or.EqualTo(9), "eight bits, and the last rise of the byte before");
            Assert.That(bits & 0xFF, Is.EqualTo(0xA6));
        }

        /// <summary>
        /// A start with 0 in the counter, without a load, underflows two clocks after the write.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void Start_FromZero([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(timer, 0);
            cia.Run(Settle);
            cia.Write(ControlOf(timer), 0x01);
            cia.Run(1);
            Assert.That(cia.Peek(Interrupt), Is.Zero);
            cia.Run(1);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FlagOf(timer)));
        }

        /// <summary>
        /// A stop whose last count brings the counter to 0: it stands at 0 without a flag, and the next start underflows two
        /// clocks after its write.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void Stop_WithTheLastCountToZero([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(timer, 10);
            cia.Write(ControlOf(timer), 0x11);
            cia.Run(3 + 10 - 2);
            cia.Write(ControlOf(timer), 0x00);
            cia.Run(Settle);
            Assert.That(cia.Counter(timer), Is.Zero);
            Assert.That(cia.Peek(Interrupt), Is.Zero);
            cia.Write(ControlOf(timer), 0x01);
            cia.Run(2);
            Assert.That(cia.Counter(timer), Is.EqualTo(10));
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FlagOf(timer)));
        }

        /// <summary>
        /// On the first 6526 a mask bit cleared one clock before the flag holds the interrupt back.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void MaskClearedInTheClockBeforeTheFlag([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Write(Interrupt, 0x9F);
            cia.SetLatch(timer, 9);
            cia.Write(ControlOf(timer), 0x19);
            cia.Run(3 + 9 - 1);
            cia.Write(Interrupt, 0x1F);
            cia.Run(20);
            Assert.That(cia.LineChanges, Is.Zero);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FlagOf(timer)));
        }

        /// <summary>
        /// The alarm and the serial port do not have the fault of timer B: a read in the clock before the flag leaves it.
        /// </summary>
        /// <param name="source">
        /// Interrupt bit.
        /// </param>
        [Test]
        public void ReadBeforeTheFlag_OfAlarmAndSerialPort([Values(FromAlarm, FromSerial)] byte source)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Write(Interrupt, 0x9F);
            cia.Prepare(source);
            long flag = cia.FireLater(source, 10);
            cia.RunTo(flag - 1);
            Assert.That(cia.Read(Interrupt), Is.Zero);
            cia.RunTo(flag + 1);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(0x80 | source));
        }

        /// <summary>
        /// Register B of the 8520 is not connected and reads $FF, whatever is written to it.
        /// </summary>
        [Test]
        public void Cia8520_RegisterBReadsAllOnes()
        {
            CiaTestChip cia = new CiaTestChip(DeviceType.CIA8520);
            for (int value = 0; value < 256; value++)
            {
                cia.Write(Hours, value);
                Assert.That(cia.Read(Hours), Is.EqualTo(0xFF));
                Assert.That(cia.Peek(Hours), Is.EqualTo(0xFF));
                Assert.That(cia.ReadCount(), Is.Zero, "and changes nothing else");
            }
        }

        /// <summary>
        /// The carry fault of the 8520, when it is switched on: as the lower twelve bits run over, an alarm at the old upper
        /// half with twelve zeros comes. All 4096 upper halves; any other alarm of that half does not come.
        /// </summary>
        /// <param name="fault">
        /// Whether it is switched on.
        /// </param>
        [Test]
        public void Cia8520_CarryFault([Values] bool fault)
        {
            CiaTestChip cia = new CiaTestChip(DeviceType.CIA8520);
            cia.Chip.TodRollOverFault = fault;
            for (int upper = 0; upper < 4096; upper++)
            {
                for (int lower = 0; lower < 2; lower++)
                {
                    cia.SetAlarm((uint)(upper << 12 | lower));
                    cia.SetCount(upper << 12 | 0xFFF);
                    cia.Run(Settle);
                    _ = cia.Read(Interrupt);
                    cia.PulseTod(1);
                    int flags = cia.Read(Interrupt);
                    if (flags != (fault && lower == 0 ? FromAlarm : 0))
                    {
                        Assert.That(flags, Is.EqualTo(fault && lower == 0 ? FromAlarm : 0), $"alarm ${upper << 12 | lower:X6}");
                    }
                    Assert.That(cia.ReadCount(), Is.EqualTo(upper + 1 << 12 & 0xFFFFFF));
                }
            }
        }

        /// <summary>
        /// A whole byte given to the serial port is in register C with its flag, for all 256 values.
        /// </summary>
        [Test]
        public void QueueSerialInput_PutsAWholeByteIn()
        {
            CiaTestChip cia = new CiaTestChip();
            List<int> received = new List<int>();
            cia.Chip.OnSerialInput += value => received.Add(value);
            for (int value = 0; value < 256; value++)
            {
                cia.Chip.QueueSerialInput((byte)value);
                cia.Run(4);
                Assert.That(cia.Read(SerialData), Is.EqualTo(value));
                Assert.That(cia.Read(Interrupt), Is.EqualTo(FromSerial));
                Assert.That(received, Has.Count.EqualTo(value + 1));
                Assert.That(received[value], Is.EqualTo(value));
            }
        }

        /// <summary>
        /// A fast serial byte is taken in input mode only, and the answer says whether it was.
        /// </summary>
        [Test]
        public void DeliverFastSerialByte_IsTakenInInputModeOnly()
        {
            CiaTestChip cia = new CiaTestChip();
            Assert.That(cia.Chip.SerialInputMode, Is.True);
            Assert.That(cia.Chip.DeliverFastSerialByte(0x6E), Is.True);
            cia.Run(4);
            Assert.That(cia.Read(SerialData), Is.EqualTo(0x6E));
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromSerial));

            cia.Write(ControlA, 0x40);
            Assert.That(cia.Chip.SerialInputMode, Is.False);
            Assert.That(cia.Chip.DeliverFastSerialByte(0x11), Is.False);
            cia.Run(4);
            Assert.That(cia.Read(SerialData), Is.EqualTo(0x6E));
            Assert.That(cia.Read(Interrupt), Is.Zero);
        }

        /// <summary>
        /// The mask bit of the serial port can be asked for.
        /// </summary>
        [Test]
        public void SerialInterruptEnabled_FollowsTheMask()
        {
            CiaTestChip cia = new CiaTestChip();
            Assert.That(cia.Chip.SerialInterruptEnabled, Is.False);
            cia.Write(Interrupt, 0x88);
            cia.Run(4);
            Assert.That(cia.Chip.SerialInterruptEnabled, Is.True);
            cia.Write(Interrupt, 0x17);
            cia.Run(4);
            Assert.That(cia.Chip.SerialInterruptEnabled, Is.True);
            cia.Write(Interrupt, 0x08);
            cia.Run(4);
            Assert.That(cia.Chip.SerialInterruptEnabled, Is.False);
        }

        /// <summary>
        /// Writes to register C in output mode are told at once, a sent byte when it is out, and every bit and byte that comes
        /// in.
        /// </summary>
        [Test]
        public void SerialEvents_AreTold()
        {
            CiaTestChip cia = new CiaTestChip();
            List<string> told = new List<string>();
            cia.Chip.OnSdrWrite += value => told.Add($"written {value:X2}");
            cia.Chip.OnSerialOutput += value => told.Add($"sent {value:X2}");
            cia.Chip.OnSerialBitInput += level => told.Add(level ? "1" : "0");
            cia.Chip.OnSerialInput += value => told.Add($"received {value:X2}");
            cia.SetLatch(TimerA, 3);
            cia.Write(ControlA, 0x51);
            cia.Write(SerialData, 0x99);
            cia.Run(200);
            Assert.That(told, Is.EqualTo(new[] { "written 99", "sent 99" }));

            told.Clear();
            cia.Write(ControlA, 0x00);
            cia.Run(100);
            _ = cia.ReceiveBits(0xA1, 8);
            cia.Run(8);
            Assert.That(told, Is.EqualTo(new[] { "1", "0", "1", "0", "0", "0", "0", "1", "received A1" }));
        }

        /// <summary>
        /// A register read is told with its number and value. A look with <c>PeekByte</c> is not.
        /// </summary>
        [Test]
        public void OnRegisterRead_TellsReadsOnly()
        {
            CiaTestChip cia = new CiaTestChip();
            List<int> told = new List<int>();
            cia.Write(DirectionA, 0x3C);
            cia.Chip.OnRegisterRead += (register, value) => told.Add(register << 8 | value);
            _ = cia.Peek(DirectionA);
            Assert.That(told, Is.Empty);
            _ = cia.Read(DirectionA);
            Assert.That(told, Is.EqualTo(new[] { 0x023C }));
        }

        // A byte on its way, some clocks after one of its underflows, timer A with latch 20.
        private static CiaTestChip Sending(int underflows, int late)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(TimerA, 20);
            cia.Write(ControlA, 0x51);
            cia.Write(SerialData, 0x55);
            cia.Run(23 + 21 * (underflows - 1) + late);
            return cia;
        }
    }
}
