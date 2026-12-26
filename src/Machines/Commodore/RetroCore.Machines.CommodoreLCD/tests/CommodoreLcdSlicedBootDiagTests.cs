//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Does the Commodore LCD still boot when it is run the way the HOST runs it?
    /// </summary>
    /// <remarks>
    /// The cold-boot test calls Run once with a 30 million instruction budget and reaches the app
    /// picker. The host does not do that: it calls Run about sixty times a second with roughly
    /// 16,666 instructions each, because the machine declares a 1 MHz clock. Reported 2026-09-09,
    /// the machine "doesn't start up as before" in the application while every machine-level test
    /// stays green — so the difference between one big slice and many small ones is worth
    /// measuring rather than assuming away.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdSlicedBootDiagTests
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

        /// <summary>Instructions the host hands the machine in one frame at its declared clock.</summary>
        private const int HostFrameBudget = 1_000_000 / 60;

        /// <summary>Total instructions the cold-boot test needs to reach the picker.</summary>
        private const int TotalInstructions = 30_000_000;

        /// <summary>Reads the LCD's visible text out of guest RAM.</summary>
        /// <param name="machine">Machine to read.</param>
        /// <param name="text">Uppercase text to look for.</param>
        /// <returns><see langword="true"/> when any row contains it.</returns>
        private static bool ScreenContains(CommodoreLcdMachine machine, string text)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            for (int r = 0; r < 16; r++)
            {
                StringBuilder line = new StringBuilder();
                for (int c = 0; c < 80; c++)
                {
                    byte code = (byte)(ram[(scanBase + r * 128 + c) & (ram.Length - 1)] & 0x7F);
                    char ch = code == 0x20 ? ' '
                        : (code >= 0x01 && code <= 0x1A ? (char)('A' + code - 1)
                        : (code >= 0x30 && code <= 0x3F ? (char)code
                        : (code >= 32 && code < 127 ? (char)code : ' ')));
                    line.Append(ch);
                }
                if (line.ToString().Contains(text)) return true;
            }
            return false;
        }

        /// <summary>Renders the visible screen as text.</summary>
        /// <param name="machine">Machine to read.</param>
        /// <returns>The sixteen rows.</returns>
        private static string Screen(CommodoreLcdMachine machine)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            StringBuilder all = new StringBuilder();
            for (int r = 0; r < 16; r++)
            {
                all.Append("  |");
                for (int c = 0; c < 80; c++)
                {
                    byte code = (byte)(ram[(scanBase + r * 128 + c) & (ram.Length - 1)] & 0x7F);
                    char ch = code == 0x20 ? ' '
                        : (code >= 0x01 && code <= 0x1A ? (char)('A' + code - 1)
                        : (code >= 0x30 && code <= 0x3F ? (char)code
                        : (code >= 32 && code < 127 ? (char)code : ' ')));
                    all.Append(ch);
                }
                all.Append('|').Append(System.Environment.NewLine);
            }
            return all.ToString();
        }


        /// <summary>
        /// Reports whether a Reset() after construction still reaches the picker.
        /// </summary>
        /// <param name="resetFirst">Whether to call Reset before running.</param>
        /// <remarks>
        /// This machine tells a COLD start from a warm one — it forces the format combo on a cold
        /// one, and there are tests pinning that difference. A host that resets the machine after
        /// building it would hand it a warm start, and the cold-boot test would never notice
        /// because it constructs and runs without resetting.
        /// </remarks>
        [TestCase(false)]
        [TestCase(true)]
        [Category("Diagnostic")]
        [Explicit("Boots the LCD with and without a reset; run by name.")]
        public void Report_DoesAResetBeforeRunningChangeTheBoot(bool resetFirst)
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            if (resetFirst) machine.Reset();

            machine.Run(TotalInstructions);

            bool picker = ScreenContains(machine, "BUILT IN APPLICATIONS");
            TestContext.Out.WriteLine("resetFirst = " + resetFirst + ", picker = " + picker);
            if (!picker)
            {
                TestContext.Out.WriteLine("screen:");
                TestContext.Out.Write(Screen(machine));
            }
            Assert.Pass("Reported.");
        }

        /// <summary>
        /// Reports whether a sliced boot reaches the picker, and what is on screen if not.
        /// </summary>
        /// <param name="sliceSize">Instructions per Run call.</param>
        [TestCase(30_000_000)]
        [TestCase(HostFrameBudget)]
        [Category("Diagnostic")]
        [Explicit("Boots the LCD twice over; run by name.")]
        public void Report_DoesASlicedBootReachThePicker(int sliceSize)
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            long done = 0;
            int slices = 0;
            while (done < TotalInstructions)
            {
                int take = (int)System.Math.Min(sliceSize, TotalInstructions - done);
                long ran = machine.Run(take);
                slices++;
                if (ran <= 0) break;
                done += ran;
            }

            bool picker = ScreenContains(machine, "BUILT IN APPLICATIONS");
            TestContext.Out.WriteLine("slice = " + sliceSize + ", slices run = " + slices
                + ", instructions retired = " + done + ", picker = " + picker);
            if (!picker)
            {
                TestContext.Out.WriteLine("screen:");
                TestContext.Out.Write(Screen(machine));
            }

            Assert.Pass("Reported.");
        }
    }
}
