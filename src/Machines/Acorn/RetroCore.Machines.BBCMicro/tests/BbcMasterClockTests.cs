//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The clock of the BBC Master: it has the time of the host at the start, runs with the machine, and can be set.
    /// </summary>
    [TestFixture]
    public sealed class BbcMasterClockTests
    {
        private const int Seconds = 0x00, Minutes = 0x02, Hours = 0x04, Weekday = 0x06, Day = 0x07, Month = 0x08, Year = 0x09;
        private const int RegisterA = 0x0A, RegisterB = 0x0B, RegisterD = 0x0D;

        private static int Bcd(int value) => ((value / 10) << 4) | (value % 10);

        /// <summary>A new clock has the time of the host, in BCD and with 24 hours.</summary>
        [Test]
        public void Start_IsTheTimeOfTheHost()
        {
            DateTime before = DateTime.Now;
            BbcMasterCmosRtc clock = new BbcMasterCmosRtc();
            DateTime after = DateTime.Now;
            // Two times when a minute or a day ends just now.
            Assert.That(clock.PeekRegister(Minutes), Is.EqualTo(Bcd(before.Minute)).Or.EqualTo(Bcd(after.Minute)));
            Assert.That(clock.PeekRegister(Hours), Is.EqualTo(Bcd(before.Hour)).Or.EqualTo(Bcd(after.Hour)));
            Assert.That(clock.PeekRegister(Day), Is.EqualTo(Bcd(before.Day)).Or.EqualTo(Bcd(after.Day)));
            Assert.That(clock.PeekRegister(RegisterB) & 0x06, Is.EqualTo(0x02));
            Assert.That(clock.PeekRegister(RegisterD), Is.EqualTo(0x80), "the battery is good");
        }

        /// <summary>A second of the machine is a second of the clock, and it carries into the next year.</summary>
        [Test]
        public void Clock_RunsIntoTheNewYear()
        {
            BbcMasterCmosRtc clock = new BbcMasterCmosRtc();
            clock.SetTime(new DateTime(1999, 12, 31, 23, 59, 58));
            Assert.That(clock.PeekRegister(Weekday), Is.EqualTo(6), "a Friday");
            SchedulerTick start = new SchedulerTick(5, 0);
            clock.Clock(in start);
            SchedulerTick almost = new SchedulerTick(1_000_000_004, 0);
            clock.Clock(in almost);
            Assert.That(clock.PeekRegister(Seconds), Is.EqualTo(0x58));
            SchedulerTick later = new SchedulerTick(2_000_000_005, 0);
            clock.Clock(in later);
            int[] registers = { Seconds, Minutes, Hours, Weekday, Day, Month, Year };
            int[] expected = { 0x00, 0x00, 0x00, 7, 0x01, 0x01, 0x00 };
            for (int i = 0; i < registers.Length; i++)
            {
                Assert.That(clock.PeekRegister(registers[i]), Is.EqualTo(expected[i]), "register " + registers[i]);
            }

            Assert.That(clock.NvramDirty, Is.False, "the running clock is not a changed setting");
        }

        /// <summary>A reset of the machine leaves the time alone.</summary>
        [Test]
        public void Reset_KeepsTheTime()
        {
            BbcMasterCmosRtc clock = new BbcMasterCmosRtc();
            clock.SetTime(new DateTime(1988, 7, 6, 5, 4, 3));
            clock.Reset();
            Assert.That(clock.PeekRegister(Hours), Is.EqualTo(0x05));
            Assert.That(clock.PeekRegister(Year), Is.EqualTo(0x88));
        }

        /// <summary>
        /// The operating system of the machine: TIME$ shows the clock, the clock goes on, and a new TIME$ sets it.
        /// </summary>
        [Test]
        public void TimeString_ShowsAndSetsTheClock()
        {
            RetroCore.Testing.TestRoms.Require(typeof(BbcMaster128Machine));
            BbcMaster128Machine machine = new BbcMaster128Machine();
            Frames(machine, 300);
            machine.Rtc!.SetTime(new DateTime(1986, 2, 1, 10, 20, 30));
            Type(machine, "PRINT TIME$\r");
            Assert.That(Screen(machine), Does.Match("Sat,01 Feb 1986.10:20:3[1-9]"));

            Type(machine, "TIME$=\"Thu,05 Mar 1987.11:58:57\"\r");
            Frames(machine, 250);
            Assert.That(machine.Rtc!.PeekRegister(Year), Is.EqualTo(0x87));
            Assert.That(machine.Rtc!.PeekRegister(Month), Is.EqualTo(0x03));
            Assert.That(machine.Rtc!.PeekRegister(Day), Is.EqualTo(0x05));
            Assert.That(machine.Rtc!.PeekRegister(Hours), Is.EqualTo(0x11));
            Assert.That(machine.Rtc!.PeekRegister(Minutes), Is.EqualTo(0x59), "5 seconds later");
        }

        private static void Frames(BbcMaster128Machine machine, int count)
        {
            for (int i = 0; i < count; i++) machine.Run(40_000);
        }

        private static void Type(BbcMaster128Machine machine, string line)
        {
            for (int i = 0; i < line.Length; i++) ((RetroCore.Machines.Base.IMatrixKeyboardMachine)machine).QueueChar(line[i]);
            Frames(machine, 12 * line.Length);
        }

        private static string Screen(BbcMaster128Machine machine)
        {
            StringBuilder text = new StringBuilder();
            for (uint address = 0x7C00; address < 0x7FE8; address++)
            {
                byte code = (byte)(machine.MasterMemory!.ReadDisplayByte(address) & 0x7F);
                text.Append(code >= 0x20 ? (char)code : ' ');
            }

            return text.ToString();
        }
    }
}
