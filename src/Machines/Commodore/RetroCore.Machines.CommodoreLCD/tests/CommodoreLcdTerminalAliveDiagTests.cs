//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using RetroCore.Abstractions.Input;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: is TERMINAL still executing, and is the keyboard still being scanned?
    /// </summary>
    /// <remarks>
    /// <para><b>What is already measured</b></para>
    /// BASIC answers its function keys (F3 lists the directory) and TERMINAL answers none of the
    /// eight, whether the key arrives from a tap on the soft-key bar or straight from the
    /// keyboard. So the host, the pointer path, the bar's row and the key mapping are all ruled
    /// out; whatever is wrong is inside the machine once TERMINAL is up.
    ///
    /// <para><b>What this asks next</b></para>
    /// A program that ignores every key is either choosing to, or is not running. Sampling the
    /// program counter answers that: a handful of addresses repeating is a spin, a wide spread is
    /// a program doing work. The keyboard scan is watched at the same time, because a live
    /// program that has stopped scanning the matrix would look identical from the screen.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdTerminalAliveDiagTests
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
        /// How many program-counter samples to take.
        /// </summary>
        private const int Samples = 40;

        /// <summary>
        /// Cycles to run between samples.
        /// </summary>
        private const int CyclesBetweenSamples = 20_000;

        /// <summary>
        /// Samples the program counter and the keyboard scan rate in a given application.
        /// </summary>
        /// <param name="app">
        /// The built-in application to boot into.
        /// </param>
        /// <param name="pressKey">
        /// A function key to hold across the sampling, or <see cref="HostKey.None"/> for none.
        /// </param>
        /// <returns>
        /// A readable report.
        /// </returns>
        private static string SampleApp(CommodoreLcdApp app, HostKey pressKey)
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(app);

            // Count keyboard scans while sampling: the machine registers its keyboard with the
            // scheduler at the 60 Hz scan rate, and every scan raises this.
            int scans = 0;
            machine.Keyboard.DbgCaptureCells = new StringBuilder();

            if (pressKey != HostKey.None) machine.Keyboard.KeyDown(pressKey);

            ushort lowest = ushort.MaxValue;
            ushort highest = 0;
            StringBuilder trace = new StringBuilder();
            for (int i = 0; i < Samples; i++)
            {
                machine.Run(CyclesBetweenSamples);
                ushort pc = (ushort)machine.Cpu65C02.Registers.PC;
                if (pc < lowest) lowest = pc;
                if (pc > highest) highest = pc;
                if (i < 16) trace.Append(pc.ToString("X4")).Append(' ');
            }

            if (pressKey != HostKey.None) machine.Keyboard.KeyUp(pressKey);

            // Each scheduled scan appends a '|' to the capture buffer, so its length in separators
            // is the number of scans that actually happened.
            string captured = machine.Keyboard.DbgCaptureCells.ToString();
            for (int i = 0; i < captured.Length; i++)
            {
                if (captured[i] == '|') scans++;
            }

            // What the matrix reported pressed, if anything — proves the key reached the hardware.
            string pressedCells = string.Empty;
            int firstCell = captured.IndexOf('(');
            if (firstCell >= 0)
            {
                int end = captured.IndexOf('|', firstCell);
                pressedCells = end > firstCell
                    ? captured.Substring(firstCell, end - firstCell)
                    : captured.Substring(firstCell);
            }

            StringBuilder report = new StringBuilder();
            report.Append(app.ToString())
                  .Append(pressKey == HostKey.None ? " (no key)" : " (holding " + pressKey + ")")
                  .Append(Environment.NewLine)
                  .Append("   PC range $").Append(lowest.ToString("X4"))
                  .Append("..$").Append(highest.ToString("X4"))
                  .Append("   keyboard scans=").Append(scans)
                  .Append("   matrix reported: ")
                  .Append(pressedCells.Length == 0 ? "nothing pressed" : pressedCells)
                  .Append(Environment.NewLine)
                  .Append("   first PCs: ").Append(trace.ToString())
                  .Append(Environment.NewLine);
            return report.ToString();
        }

        /// <summary>
        /// Compares TERMINAL against BASIC: still running, still scanning the keyboard?
        /// </summary>
        [Test]
        [Explicit("Diagnostic — samples the PC and keyboard scans in TERMINAL and BASIC.")]
        public void TerminalAndBasic_ReportWhetherTheyAreStillRunning()
        {
            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine);
            report.Append(SampleApp(CommodoreLcdApp.Basic, HostKey.None));
            report.Append(SampleApp(CommodoreLcdApp.Basic, HostKey.F3));
            report.Append(SampleApp(CommodoreLcdApp.Terminal, HostKey.None));
            report.Append(SampleApp(CommodoreLcdApp.Terminal, HostKey.F7));

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }
    }
}
