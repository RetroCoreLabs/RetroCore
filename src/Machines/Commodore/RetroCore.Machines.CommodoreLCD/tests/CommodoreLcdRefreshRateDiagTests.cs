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
    /// Diagnostic: how many panel refreshes and keyboard scans happen per second of emulated time.
    /// </summary>
    /// <remarks>
    /// <para><b>The report this comes from</b></para>
    /// 10 September 2026: the Commodore LCD reads about 20 fps in the desktop host while its CPU
    /// keeps up with its rated 1 MHz. The panel is registered with the scheduler at 80 Hz, so 20 is
    /// a quarter of what it should be — and a machine whose processor is at 100 percent has no
    /// business dropping frames.
    ///
    /// <para><b>What this separates</b></para>
    /// Whether the shortfall is real-time throughput or the scheduler's own arithmetic. Counting
    /// against the CPU's own CYCLE counter takes the host's speed out of the question entirely: at
    /// 1 MHz, one million cycles is one second of emulated time and the panel must refresh 80 times
    /// in it, however long the host takes to get there.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdRefreshRateDiagTests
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

        /// <summary>
        /// Counts panel refreshes across one emulated second and compares against the rating.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — reports panel refreshes and keyboard scans per emulated second.")]
        public void OneEmulatedSecond_ReportsRefreshesAndScans()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);

            // Count keyboard scans the same way, since it is registered by frequency too and would
            // be slowed by exactly the same arithmetic.
            machine.Keyboard.DbgCaptureCells = new StringBuilder();

            long cyclesBefore = machine.Cpu65C02.TotalCycles;
            long framesBefore = (long)machine.Lcd.GetDisplayStatistics().FrameCount;

            // Run until a full emulated second of CPU cycles has gone by, whatever that costs in
            // instructions — the machine's Run budget is spent in instructions, not cycles.
            while (machine.Cpu65C02.TotalCycles - cyclesBefore < 1_000_000)
            {
                machine.Run(50_000);
            }

            long cycles = machine.Cpu65C02.TotalCycles - cyclesBefore;
            long frames = (long)machine.Lcd.GetDisplayStatistics().FrameCount - framesBefore;

            string captured = machine.Keyboard.DbgCaptureCells.ToString();
            int scans = 0;
            for (int i = 0; i < captured.Length; i++)
            {
                if (captured[i] == '|') scans++;
            }

            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine)
                  .Append("emulated cycles run    = ").Append(cycles).Append(Environment.NewLine)
                  .Append("panel refreshes        = ").Append(frames)
                  .Append("   (registered at ").Append(CommodoreLcdDisplay.RefreshHz).Append(" Hz)")
                  .Append(Environment.NewLine)
                  .Append("keyboard scans         = ").Append(scans)
                  .Append("   (registered at 60 Hz)").Append(Environment.NewLine)
                  .Append(Environment.NewLine)
                  .Append("If these read about a third of their rating, the scheduler is being")
                  .Append(Environment.NewLine)
                  .Append("advanced once per INSTRUCTION while its intervals are counted in CYCLES.")
                  .Append(Environment.NewLine);

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }
    }
}
