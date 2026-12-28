//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Holds the 68000, the vertical interrupt, the picture and the system timer of the Atari ST to
    /// one common time.
    /// </summary>
    /// <remarks>
    /// The run loop gave the chips one tick for each instruction while the chips' rates are set for
    /// clocks of the 68000, so the 68000 did 116 to 123 million clocks in a second of the chips and
    /// the vertical interrupt, which is counted in clocks, came that much too often (measured
    /// 2026-12-27). Each test counts one second of the scheduler while the operating system runs.
    /// </remarks>
    [TestFixture]
    public class AtariStSchedulerRateDiagTests
    {
        private const double CpuClockHz = 8_000_000.0;

        // One PAL picture: 313 lines of 512 clocks of the 68000 (Atari ST, 50 Hz).
        private const double PalPictureHz = CpuClockHz / (313 * 512);

        // And one of the monochrome monitor: "approximately 500 lines" of 28 microseconds (Alien,
        // "Overscan Techniques", ST Magazine 51, 1991). The chip has 501 lines, which is an assumption.
        private const double MonochromePictureHz = CpuClockHz / (501 * 224);

        // The channel of Timer C on the MC68901, and its rate as the operating system sets it:
        // 2.4576 MHz / 64 / 192.
        private const int TimerCChannel = 5;
        private const double SystemTimerHz = 2_457_600.0 / 64 / 192;

        [Test]
        public void OneSecond_Is8MillionClocksOfThe68000()
        {
            AtariSTMachine machine = BuildAndSettle();
            long clocks = machine.Cpu68000.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;

            RunSeconds(machine, 1.0);

            clocks = machine.Cpu68000.TotalCycles - clocks;
            ticks = machine.DeviceScheduler.CurrentTick - ticks;
            Assert.That(clocks, Is.EqualTo(ticks), "every clock of the 68000 is a clock for the chips");
            Assert.That(machine.DeviceScheduler.CpuClockSpeed, Is.EqualTo(CpuClockHz));
        }

        [TestCase(AtariSTMonitor.Color, PalPictureHz)]
        [TestCase(AtariSTMonitor.Monochrome, MonochromePictureHz)]
        public void VerticalInterruptAndPicture_ComeAtTheRateOfTheMonitor(AtariSTMonitor monitor, double rate)
        {
            AtariSTMachine machine = BuildAndSettle(monitor);
            int vertical = 0;
            machine.Cpu68000.OnInterruptAcknowledged += (level, vector) => { if (level == 4) vertical++; };
            int pictures = 0;
            machine.Shifter.PictureDone += () => pictures++;

            RunSeconds(machine, 4.0);

            Assert.That(vertical, Is.EqualTo(4 * rate).Within(1.0), "vertical interrupts in 4 seconds");
            Assert.That(pictures, Is.EqualTo(vertical).Within(1), "one picture for each vertical interrupt");
        }

        [Test]
        public void SystemTimer_Comes200TimesASecond()
        {
            AtariSTMachine machine = BuildAndSettle();
            int ticks = 0;
            machine.Cpu68000.OnInterruptAcknowledged += (level, vector) =>
            {
                if (level == 6 && (vector & 0x0F) == TimerCChannel) ticks++;
            };

            RunSeconds(machine, 2.0);

            Assert.That(ticks, Is.EqualTo(2 * SystemTimerHz).Within(1.0));
        }

        // The machine three seconds after power-on: the free operating system has set up its timers.
        private static AtariSTMachine BuildAndSettle(AtariSTMonitor monitor = AtariSTMonitor.Monochrome)
        {
            AtariSTMachine machine = new AtariSTMachine();
            if (machine.RomFamily != AtariSTRom.EmuTos)
            {
                Assert.Ignore("the EmuTOS image is not in the ROMs folder");
            }
            machine.Monitor = monitor;
            machine.Reset();
            RunSeconds(machine, 3.0);
            return machine;
        }

        // Runs until the scheduler has counted the given time.
        private static void RunSeconds(AtariSTMachine machine, double seconds)
        {
            long end = machine.DeviceScheduler!.CurrentTick + (long)(seconds * CpuClockHz);
            while (machine.DeviceScheduler.CurrentTick < end)
            {
                machine.Run(50);
            }
        }
    }
}
