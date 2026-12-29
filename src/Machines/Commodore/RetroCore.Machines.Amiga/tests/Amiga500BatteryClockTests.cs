//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The battery clock at $DC0000: A500/A2000 Technical Reference Manual, "Clock/Calendar Information".
    /// </summary>
    [TestFixture]
    public class Amiga500BatteryClockTests
    {
        private const uint Clock = 0xDC0000;
        private const uint ControlD = Clock + 0x37;

        // Tuesday 29 December 2026, 14:25:36.
        private static readonly DateTime s_start = new DateTime(2026, 12, 29, 14, 25, 36);

        private static Amiga500Machine Machine(DateTime hostTime)
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x60FE));
            machine.SetHostTime(() => hostTime);
            machine.ColdReset();
            return machine;
        }

        private static string Digits(Amiga500Machine machine)
        {
            string digits = "";
            for (int register = 12; register >= 0; register--)
            {
                digits += machine.Bus.ReadMemory(Clock + 3 + (uint)(register * 4)).ToString("X");
            }
            return digits;
        }

        [Test]
        public void Registers_GiveTheTimeOfThePowerOn()
        {
            // Day of the week, year since 1900 (126, tens 12), month, day, hour, minute, second.
            Assert.That(Digits(Machine(s_start)), Is.EqualTo("2C61229142536"));
        }

        [Test]
        public void Registers_AreOnBothOddBytes_AndRepeatEvery64Bytes()
        {
            Amiga500Machine machine = Machine(s_start);
            Assert.That(machine.Bus.ReadMemory(Clock + 1), Is.EqualTo(6), "seconds");
            Assert.That(machine.Bus.ReadMemory(Clock + 3), Is.EqualTo(6));
            Assert.That(machine.Bus.ReadMemory(Clock + 0xFFC3), Is.EqualTo(6), "last 64 bytes");
            Assert.That(machine.Bus.ReadMemory(Clock + 2), Is.Zero, "even byte: nothing answers");
            Assert.That(machine.Bus.ReadMemory16(Clock + 2), Is.EqualTo(6), "word");
            Assert.That(machine.Bus.ReadMemory32(Clock), Is.EqualTo(0x00060006u), "long word");
        }

        [Test]
        public void Clock_CountsEmulatedTime()
        {
            Amiga500Machine machine = Machine(s_start);
            TestRom.RunClocks(machine, 7_093_790 * 5 / 2);
            Assert.That(Digits(machine), Is.EqualTo("2C61229142538"));
        }

        [Test]
        public void Reset_DoesNotTouchTheClock()
        {
            Amiga500Machine machine = Machine(s_start);
            SetMinutes(machine, 5, 9);
            machine.Reset();
            Assert.That(Digits(machine), Is.EqualTo("2C61229145936"));
        }

        [Test]
        public void WrittenTime_IsKeptWhileTheMachineIsOff()
        {
            string folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "clock-" + Guid.NewGuid().ToString("N"));
            try
            {
                Amiga500Machine first = Machine(s_start);
                first.NvramDirectoryOverride = folder;
                SetMinutes(first, 5, 9);
                Assert.That(first.SaveNonVolatileMemory(), Is.EqualTo(1));

                // One day and ten seconds later.
                Amiga500Machine second = Machine(s_start.AddDays(1).AddSeconds(10));
                second.NvramDirectoryOverride = folder;
                Assert.That(second.LoadNonVolatileMemory(), Is.EqualTo(1));
                Assert.That(Digits(second), Is.EqualTo("3C61230145946"));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Test]
        public void ReadingTheTime_LeavesNothingToSave()
        {
            Amiga500Machine machine = Machine(s_start);
            machine.Bus.WriteMemory(ControlD, 1);
            Digits(machine);
            machine.Bus.WriteMemory(ControlD, 0);
            Assert.That(machine.BatteryClock.NvramDirty, Is.False);
        }

        [Test]
        public void Option_LeavesTheClockOut()
        {
            Amiga500Machine machine = Machine(s_start);
            machine.ConfigureFromArgs(new[] { "--clock=off" });
            Assert.That(machine.Bus.ReadMemory(Clock + 3), Is.Zero);
            machine.ConfigureFromArgs(new[] { "--clock=on" });
            Assert.That(machine.Bus.ReadMemory(Clock + 3), Is.EqualTo(6));
        }

        // As a program does it: HOLD, the digits, HOLD off.
        private static void SetMinutes(Amiga500Machine machine, byte tens, byte ones)
        {
            machine.Bus.WriteMemory(ControlD, 1);
            machine.Bus.WriteMemory(Clock + 0x0F, tens);
            machine.Bus.WriteMemory(Clock + 0x0B, ones);
            machine.Bus.WriteMemory(ControlD, 0);
        }
    }
}
