//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Every scheduled device runs at the rate it is registered at.
    /// </summary>
    /// <remarks>
    /// <para><b>The report these come from</b></para>
    /// 10 September 2026: the desktop host showed the Commodore LCD at about 20 fps while its
    /// processor kept up with its rated 1 MHz. A machine whose CPU is at 100 percent has no
    /// business dropping three quarters of its frames.
    ///
    /// <para><b>What was wrong</b></para>
    /// The run loop advanced the scheduler once per retired INSTRUCTION. Devices are registered by
    /// FREQUENCY, and a frequency becomes an interval measured in CPU CYCLES — so every timed
    /// device in the machine ran slow by the average cycles per instruction. Measured at 24 panel
    /// refreshes against a rated 80, and 18 keyboard scans against 60: both short by the same
    /// 3.97x, which is this ROM's average instruction length. The fix is one line, calling
    /// <c>ProcessTicks(cycles)</c> instead of <c>ProcessTick()</c>.
    ///
    /// <para><b>Why measured against cycles, not the wall clock</b></para>
    /// Counting against the processor's own cycle counter takes the host's speed out of the
    /// question: at 1 MHz, a million cycles is one second of emulated time and the panel owes 80
    /// refreshes in it however long the host machine takes to get there. A test against real
    /// elapsed time would be a test of whatever else this computer is doing.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdSchedulerRateTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        /// <summary>How many emulated cycles to measure over: about one and a fifth seconds.</summary>
        private const long MeasuredCycles = 1_000_000;

        /// <summary>
        /// Runs the machine until a whole emulated second of cycles has gone by.
        /// </summary>
        /// <param name="machine">
        /// The machine to run.
        /// </param>
        /// <returns>
        /// The number of CPU cycles actually consumed, which slightly overshoots the target
        /// because a run is spent in whole instructions.
        /// </returns>
        private static long RunOneEmulatedSecond(CommodoreLcdMachine machine)
        {
            long before = machine.Cpu65C02.TotalCycles;
            while (machine.Cpu65C02.TotalCycles - before < MeasuredCycles)
            {
                machine.Run(50_000);
            }
            return machine.Cpu65C02.TotalCycles - before;
        }

        /// <summary>
        /// The panel refreshes at its rated rate per second of emulated time.
        /// </summary>
        [Test]
        public void ThePanelRefreshesAtItsRatedRate()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);

            long framesBefore = machine.Lcd.GetDisplayStatistics().FrameCount;
            long cycles = RunOneEmulatedSecond(machine);
            long frames = machine.Lcd.GetDisplayStatistics().FrameCount - framesBefore;

            double seconds = cycles / CommodoreLcdMachine.BusClockHz;
            double expected = CommodoreLcdDisplay.RefreshHz * seconds;

            Assert.That(frames, Is.EqualTo(expected).Within(expected * 0.05),
                "the panel is registered at " + CommodoreLcdDisplay.RefreshHz + " Hz, so "
                + seconds.ToString("0.00") + " emulated seconds owe about " + expected.ToString("0")
                + " refreshes, but it produced " + frames + ". A result near a quarter of the "
                + "rating means the scheduler is being advanced once per instruction while its "
                + "intervals are counted in cycles.");
        }

        /// <summary>
        /// The keyboard is scanned at its rated rate per second of emulated time.
        /// </summary>
        /// <remarks>
        /// The panel is the symptom a person sees, but the keyboard matters just as much: the
        /// KERNAL scans it from its 60 Hz interrupt, and a scan running at a quarter speed makes
        /// every key slower to register and paced text unreliable.
        /// </remarks>
        [Test]
        public void TheKeyboardIsScannedAtItsRatedRate()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);

            machine.Keyboard.DbgCaptureCells = new StringBuilder();
            long cycles = RunOneEmulatedSecond(machine);

            string captured = machine.Keyboard.DbgCaptureCells.ToString();
            int scans = 0;
            for (int i = 0; i < captured.Length; i++)
            {
                if (captured[i] == '|') scans++;
            }

            double seconds = cycles / CommodoreLcdMachine.BusClockHz;
            double expected = CommodoreLcdMachine.KeyboardScanHz * seconds;

            Assert.That(scans, Is.EqualTo(expected).Within(expected * 0.05),
                "the keyboard is registered at " + CommodoreLcdMachine.KeyboardScanHz + " Hz, so "
                + seconds.ToString("0.00") + " emulated seconds owe about " + expected.ToString("0")
                + " scans, but it made " + scans + ".");
        }
    }
}
