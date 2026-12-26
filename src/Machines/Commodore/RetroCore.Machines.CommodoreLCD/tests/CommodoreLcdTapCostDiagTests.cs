//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Text;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: how long a click inside the LCD blocks, in real milliseconds.
    /// </summary>
    /// <remarks>
    /// <para><b>The report this comes from</b></para>
    /// 11 September 2026: "MACHINE STOPPED: IT STOPPED RESPONDING", possibly after clicking in the
    /// main LCD area.
    ///
    /// <para><b>Why that is plausible</b></para>
    /// A tap is delivered on the emulation thread and runs the machine SYNCHRONOUSLY inside one
    /// tick, while the engine lock is held: a soft-key tap is two Run calls of 700 000
    /// instructions each, and walking a menu highlight is up to fifteen taps of 2.3 million. The
    /// host's watchdog stops a machine that stays inside one tick phase for 2000 ms. So the
    /// question is simply whether a tap costs more than two seconds of real time.
    ///
    /// <para>This measures wall-clock deliberately, unlike the rate tests which measure against
    /// the cycle counter — the watchdog is a real-time limit, so real time is the right unit here
    /// even though it makes the number machine-dependent.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class CommodoreLcdTapCostDiagTests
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

        /// <summary>The host watchdog's limit for one tick phase, in milliseconds.</summary>
        private const int WatchdogLimitMs = 2000;

        /// <summary>
        /// Reports the real time taken by each kind of click the LCD accepts.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — times a soft-key tap and an app-name tap against the 2000 ms watchdog.")]
        public void ClickCost_IsReportedAgainstTheWatchdogLimit()
        {
            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine)
                  .Append("Watchdog stops a machine after ").Append(WatchdogLimitMs)
                  .Append(" ms inside ONE tick phase.").Append(Environment.NewLine)
                  .Append(Environment.NewLine);

            int charWidth = CommodoreLcdDisplay.ScreenWidth / 80;
            int charHeight = CommodoreLcdDisplay.ScreenHeight / 16;

            // 1) A soft-key tap on the bottom bar — two Run calls of 700 000 instructions.
            CommodoreLcdMachine softKeyMachine = new CommodoreLcdMachine();
            softKeyMachine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            softKeyMachine.BootToApp(CommodoreLcdApp.Terminal);

            Stopwatch clock = Stopwatch.StartNew();
            softKeyMachine.MovePointerAbsolute(65 * charWidth, 15 * charHeight + 4, true, false);
            long softKeyMs = clock.ElapsedMilliseconds;

            report.Append("soft-key tap (OTHER APP) = ").Append(softKeyMs).Append(" ms")
                  .Append(softKeyMs >= WatchdogLimitMs ? "   OVER THE LIMIT" : "   under")
                  .Append(Environment.NewLine);

            // How long the tap costs in EMULATED time - which is what the user actually waits,
            // once the host is pacing the machine to real time. Wall-clock in a test says nothing
            // about that, because a test runs the machine as fast as it can.
            long cyclesBefore = softKeyMachine.Cpu65C02.TotalCycles;
            int frames = 0;
            while (softKeyMachine.KeyTapsPending && frames < 4000)
            {
                softKeyMachine.Run(16_666);
                frames++;
            }

            double emulatedMs =
                (softKeyMachine.Cpu65C02.TotalCycles - cyclesBefore) * 1000.0
                / CommodoreLcdMachine.BusClockHz;

            report.Append("  tap costs              = ").Append(emulatedMs.ToString("0"))
                  .Append(" ms of EMULATED time (what the user waits)")
                  .Append(Environment.NewLine);

            // 2) A tap on an app name in the picker — a full relaunch through BootToApp.
            CommodoreLcdMachine appMachine = new CommodoreLcdMachine();
            appMachine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            appMachine.BootToApp(CommodoreLcdApp.Menu);

            int row;
            int column;
            bool found = TryFindWord(appMachine, "BASIC", out row, out column);
            if (found)
            {
                clock.Restart();
                appMachine.MovePointerAbsolute(column * charWidth + 2, row * charHeight + 4, true, false);
                long appMs = clock.ElapsedMilliseconds;

                report.Append("app-name tap (BASIC)     = ").Append(appMs).Append(" ms")
                      .Append(appMs >= WatchdogLimitMs ? "   OVER THE LIMIT" : "   under")
                      .Append(Environment.NewLine);

                // The launch now happens across ticks, so measure the WORST single tick as well:
                // that, not the click, is what the watchdog actually judges.
                long worstTickMs = 0;
                int ticks = 0;
                while (appMachine.AppLaunchPending && ticks < 5000)
                {
                    clock.Restart();
                    appMachine.Run(16_666);          // one tick's budget at 60 fps
                    long tickMs = clock.ElapsedMilliseconds;
                    if (tickMs > worstTickMs) worstTickMs = tickMs;
                    ticks++;
                }

                report.Append("  worst single tick      = ").Append(worstTickMs).Append(" ms over ")
                      .Append(ticks).Append(" ticks")
                      .Append(worstTickMs >= WatchdogLimitMs ? "   OVER THE LIMIT" : "   under")
                      .Append(Environment.NewLine);
            }
            else
            {
                report.Append("app-name tap: BASIC not found on the picker").Append(Environment.NewLine);
            }

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }

        /// <summary>
        /// Finds a word drawn on the screen.
        /// </summary>
        /// <param name="machine">The machine to read.</param>
        /// <param name="word">The word to look for.</param>
        /// <param name="row">Receives the text row it was found on.</param>
        /// <param name="column">Receives the starting column.</param>
        /// <returns><see langword="true"/> when the word is on screen.</returns>
        private static bool TryFindWord(CommodoreLcdMachine machine, string word, out int row, out int column)
        {
            byte[] ram = machine.Mmu.Ram;
            int mask = ram.Length - 1;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);

            for (int r = 0; r < 16; r++)
            {
                StringBuilder line = new StringBuilder(80);
                for (int c = 0; c < 80; c++)
                {
                    byte code = (byte)(ram[(scanBase + r * 128 + c) & mask] & 0x7F);
                    line.Append(code >= 1 && code <= 26 ? (char)('A' + code - 1) : ' ');
                }

                int at = line.ToString().IndexOf(word, StringComparison.Ordinal);
                if (at >= 0)
                {
                    row = r;
                    column = at;
                    return true;
                }
            }

            row = -1;
            column = -1;
            return false;
        }
    }
}
