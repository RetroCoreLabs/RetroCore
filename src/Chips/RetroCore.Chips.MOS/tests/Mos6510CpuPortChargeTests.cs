//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.MMU.MOS6510;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Every value of the direction and data registers of the 6510 port, and the charge of the bits that
    /// nothing drives. What is expected comes from the folder CPU/cpuport of the C64 test collection: its
    /// notes and the results of real machines.
    /// </summary>
    [TestFixture]
    public class Mos6510CpuPortChargeTests
    {
        private const int ChargeBits = 0xC8;
        private const int BoardPins = 0x17;      // pull-ups on bits 0, 1, 2 and 4 (initvalue)

        private static void Run(Mos6510CpuPort port, long clocks) => port.Clock(new SchedulerTick(0, 0, clocks));

        // All pins outputs at a level, then the direction wanted.
        private static Mos6510CpuPort Driven(int latch, int direction)
        {
            Mos6510CpuPort port = new Mos6510CpuPort();
            port.WriteByte(0, 0xFF);
            port.WriteByte(1, (byte)latch);
            port.WriteByte(0, (byte)direction);
            return port;
        }

        /// <summary>
        /// All 65536 pairs of latch and direction: the direction reads back, an output reads its latch, an input
        /// its pin, bits 3, 6 and 7 first what they were driven to and later 0 (cpuport, test1 to test3).
        /// </summary>
        [Test]
        public void EveryLatchAndDirection_ReadsAsOnARealMachine()
        {
            List<string> wrong = new List<string>();
            for (int direction = 0; direction < 0x100; direction++)
            {
                for (int latch = 0; latch < 0x100; latch++)
                {
                    Mos6510CpuPort port = Driven(latch, direction);
                    int charged = 0;
                    int empty = 0;
                    int lines = 0;
                    for (int bit = 1; bit < 0x100; bit <<= 1)
                    {
                        bool isOutput = (direction & bit) != 0;
                        bool isSet = (latch & bit) != 0;
                        bool isPulledUp = (BoardPins & bit) != 0;
                        charged |= (isOutput || (ChargeBits & bit) != 0 ? isSet : isPulledUp) ? bit : 0;
                        empty |= (isOutput ? isSet : isPulledUp) ? bit : 0;
                        lines |= !isOutput || isSet ? bit : 0;
                    }
                    bool right = port.ReadByte(0) == direction && port.ReadByte(1) == charged
                        && port.PeekByte(1) == charged && port.PortOutput == lines
                        && port.Loram == ((lines & 1) != 0) && port.Hiram == ((lines & 2) != 0)
                        && port.Charen == ((lines & 4) != 0);
                    Run(port, Mos6510CpuPort.DefaultChargeClocks);
                    right &= port.ReadByte(1) == empty;
                    if (!right && wrong.Count < 10)
                    {
                        wrong.Add($"direction {direction:X2}, latch {latch:X2}");
                    }
                }
            }
            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The default time lies in the range delaytime measured on a real C64, and above what the cpuport program needs.
        /// </summary>
        [Test]
        public void DefaultTime_LiesInTheMeasuredRange()
        {
            Assert.That(Mos6510CpuPort.DefaultChargeClocks, Is.InRange(0x24000, 0x30000).And.GreaterThan(5984));
        }

        /// <summary>
        /// A charge lasts its time to the clock, for each bit by itself (delaytime, bitfade).
        /// </summary>
        /// <param name="bit">
        /// The bit.
        /// </param>
        [TestCase(3)]
        [TestCase(6)]
        [TestCase(7)]
        public void Charge_LastsItsOwnTime_ToTheClock(int bit)
        {
            Mos6510CpuPort port = new Mos6510CpuPort();
            port.SetChargeClocks(bit, 6000);
            port.WriteByte(0, 0xFF);
            port.WriteByte(1, 0xFF);
            Run(port, 1_000_000);
            port.WriteByte(0, 0x00);
            int all = BoardPins | ChargeBits;
            for (int clock = 1; clock < 6000; clock++)
            {
                port.Tick();
            }
            Assert.That(port.ReadByte(1), Is.EqualTo(all), "one clock before");
            port.Tick();
            Assert.That(port.ReadByte(1), Is.EqualTo(all & ~(1 << bit)), "this bit only");
            Run(port, Mos6510CpuPort.DefaultChargeClocks - 6001);
            Assert.That(port.ReadByte(1), Is.EqualTo(all & ~(1 << bit)), "the others, one clock before");
            port.Tick();
            Assert.That(port.ReadByte(1), Is.EqualTo(BoardPins));
        }

        /// <summary>
        /// A write to the latch does nothing to a bit that is an input, neither raising nor holding it (test1).
        /// </summary>
        [Test]
        public void LatchWrittenWhileInput_LeavesTheCharge()
        {
            Mos6510CpuPort high = Driven(0xFF, 0x00);
            Run(high, 1000);
            high.WriteByte(1, 0x00);
            Assert.That(high.ReadByte(1) & ChargeBits, Is.EqualTo(ChargeBits));
            high.WriteByte(1, 0xFF);
            high.WriteByte(0, 0x00);
            Run(high, Mos6510CpuPort.DefaultChargeClocks - 1000);
            Assert.That(high.ReadByte(1) & ChargeBits, Is.Zero, "the time went on");

            Mos6510CpuPort low = Driven(0x00, 0x00);
            low.WriteByte(1, 0xFF);
            Assert.That(low.ReadByte(1), Is.EqualTo(BoardPins));
        }

        /// <summary>
        /// An output charges the bit again, and the time starts when it becomes an input once more (delaytime).
        /// </summary>
        [Test]
        public void DrivenAgain_StartsTheTimeAgain()
        {
            Mos6510CpuPort port = Driven(0x80, 0x00);
            Run(port, 100_000);
            port.WriteByte(0, 0x80);
            Run(port, 500_000);
            port.WriteByte(0, 0x00);
            Run(port, Mos6510CpuPort.DefaultChargeClocks - 1);
            Assert.That(port.ReadByte(1) & 0x80, Is.EqualTo(0x80));
            Run(port, 1);
            Assert.That(port.ReadByte(1) & 0x80, Is.Zero);
        }

        /// <summary>
        /// After a reset nothing is driven, and $01 reads $17 (initvalue).
        /// </summary>
        [Test]
        public void Reset_ReadsTheBoard()
        {
            Mos6510CpuPort port = Driven(0xFF, 0x00);
            port.Reset();
            Assert.That(port.ReadByte(0), Is.Zero);
            Assert.That(port.ReadByte(1), Is.EqualTo(BoardPins));
            Assert.That(port.PortOutput, Is.EqualTo(0xFF));
        }

        /// <summary>
        /// The machine hears of each write before the port has the value, because the RAM below takes what is on the
        /// bus (CPU/ram0001 of the C64 test collection), and of the lines only when they change.
        /// </summary>
        [Test]
        public void Events_EveryWrite_AndEveryChangeOfTheLines()
        {
            Mos6510CpuPort port = new Mos6510CpuPort();
            List<string> seen = new List<string>();
            port.OnPortWritten += register => seen.Add($"{register} was {(register == 0 ? port.ReadByte(0) : port.PortOutput):X2}");
            port.OnPortOutputChanged += lines => seen.Add($"lines {lines:X2}");
            port.WriteByte(0, 0x2F);
            port.WriteByte(1, 0x37);
            port.WriteByte(1, 0x37);
            port.WriteByte(1, 0x77);     // bit 6 is an input
            port.Reset();
            Assert.That(seen, Is.EqualTo(new[]
            {
                "0 was 00", "lines D0", "1 was D0", "lines F7", "1 was F7", "1 was F7", "lines FF"
            }));
        }

        /// <summary>
        /// Bit 6 of a C128 is the CAPS LOCK key and keeps no charge ("Mapping the Commodore 128", location $01).
        /// </summary>
        [Test]
        public void Bit6WithAWire_KeepsNoCharge()
        {
            Mos6510CpuPort port = Driven(0xFF, 0x00);
            port.SetBit6Input(false);
            Assert.That(port.ReadByte(1), Is.EqualTo(BoardPins | 0x88));
            port.SetBit6Input(true);
            Run(port, 1_000_000);
            Assert.That(port.ReadByte(1), Is.EqualTo(BoardPins | 0x40));
        }

        /// <summary>
        /// Only the bits that nothing drives have a time (cpuport of the C64 test collection).
        /// </summary>
        /// <param name="bit">
        /// Another bit.
        /// </param>
        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(5)]
        [TestCase(8)]
        public void SetChargeClocks_AnotherBit_IsRefused(int bit)
        {
            Mos6510CpuPort port = new Mos6510CpuPort();
            Assert.That(() => port.SetChargeClocks(bit, 1), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        /// <summary>
        /// On the scheduler the port sleeps, and still loses its charge on the right clock (delaytime).
        /// </summary>
        [Test]
        public void OnTheScheduler_FadesOnTheRightClock()
        {
            const double ClockHz = 985248;
            Mos6510CpuPort port = new Mos6510CpuPort();
            DeviceScheduler scheduler = new DeviceScheduler(ClockHz);
            scheduler.RegisterDeviceByFrequency(port, ClockHz, "port");
            Clock(scheduler, 1234);
            port.WriteByte(0, 0xFF);
            port.WriteByte(1, 0x80);
            Clock(scheduler, 777);
            port.WriteByte(0, 0x00);
            Clock(scheduler, Mos6510CpuPort.DefaultChargeClocks - 1);
            Assert.That(port.ReadByte(1), Is.EqualTo(BoardPins | 0x80));
            Clock(scheduler, 1);
            Assert.That(port.ReadByte(1), Is.EqualTo(BoardPins));
        }

        private static void Clock(DeviceScheduler scheduler, int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                scheduler.ProcessTick();
            }
        }
    }
}
