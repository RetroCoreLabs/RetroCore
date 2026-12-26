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
    /// Diagnostic: where TERMINAL draws its soft-key bar, and whether a tap on it presses a key.
    /// </summary>
    /// <remarks>
    /// <para><b>The report this comes from</b></para>
    /// 10 September 2026: the machine came up in TERMINAL and the soft-key buttons could not be
    /// clicked, and no host key combination pressed them either.
    ///
    /// <para>The hit test only presses a function key when the tap lands on one exact text row,
    /// which is where the SHELL and BASIC draw their bar. Nothing checks that TERMINAL draws its
    /// bar in the same place, so the first thing to establish is what row it is really on — read
    /// out of screen RAM, not assumed.</para>
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdTerminalSoftKeyDiagTests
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

        /// <summary>Text columns across the LCD.</summary>
        private const int Columns = 80;

        /// <summary>Text rows down the LCD.</summary>
        private const int Rows = 16;

        /// <summary>
        /// Reads one text row out of screen RAM, honouring the display's scroll registers.
        /// </summary>
        /// <param name="machine">
        /// The machine to read.
        /// </param>
        /// <param name="row">
        /// The text row, zero at the top.
        /// </param>
        /// <returns>
        /// The row as readable text, with a marker for each reverse-video cell stripped off.
        /// </returns>
        private static string ReadRow(CommodoreLcdMachine machine, int row)
        {
            byte[] ram = machine.Mmu.Ram;
            int mask = ram.Length - 1;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);

            StringBuilder text = new StringBuilder(Columns);
            for (int col = 0; col < Columns; col++)
            {
                byte raw = ram[(scanBase + row * 128 + col) & mask];
                byte code = (byte)(raw & 0x7F);
                char ch;
                if (code == 0x20) ch = ' ';
                else if (code >= 1 && code <= 26) ch = (char)('A' + code - 1);
                else if (code >= 0x30 && code < 0x7F) ch = (char)code;
                else ch = '.';
                text.Append(ch);
            }
            return text.ToString();
        }

        /// <summary>
        /// How many cells in a row carry the reverse-video bit.
        /// </summary>
        /// <param name="machine">
        /// The machine to read.
        /// </param>
        /// <param name="row">
        /// The text row.
        /// </param>
        /// <returns>
        /// The count of reverse-video cells on that row.
        /// </returns>
        private static int CountReverse(CommodoreLcdMachine machine, int row)
        {
            byte[] ram = machine.Mmu.Ram;
            int mask = ram.Length - 1;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);

            int count = 0;
            for (int col = 0; col < Columns; col++)
            {
                if ((ram[(scanBase + row * 128 + col) & mask] & 0x80) != 0) count++;
            }
            return count;
        }

        /// <summary>
        /// Dumps every text row of TERMINAL, so the soft-key bar's real row can be read off.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — prints TERMINAL's 16 text rows with their row numbers.")]
        public void Terminal_ReportsEveryTextRow()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Terminal);

            StringBuilder report = new StringBuilder();
            report.Append("\nTERMINAL screen, ScrollY=").Append(machine.Lcd.ScrollY)
                  .Append(" ScrollX=").Append(machine.Lcd.ScrollX).Append('\n');

            for (int row = 0; row < Rows; row++)
            {
                report.Append("row ").Append(row.ToString("00"))
                      .Append(" rev=").Append(CountReverse(machine, row).ToString("00"))
                      .Append(" |").Append(ReadRow(machine, row)).Append("|\n");
            }

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }


        /// <summary>
        /// Taps each of TERMINAL's eight soft-key fields and reports what the screen did.
        /// </summary>
        /// <remarks>
        /// The tap goes in through <c>MovePointerAbsolute</c> — the same entry point the desktop
        /// host uses — as a press followed by a release, so the press EDGE the machine acts on is
        /// produced the way a real click produces it.
        /// </remarks>
        [Test]
        [Explicit("Diagnostic — taps each TERMINAL soft key and prints the resulting screen.")]
        public void Terminal_TappingEachSoftKey_ReportsWhatHappened()
        {
            StringBuilder report = new StringBuilder();

            for (int field = 0; field < 8; field++)
            {
                CommodoreLcdMachine machine = new CommodoreLcdMachine();
                machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
                machine.BootToApp(CommodoreLcdApp.Terminal);

                string before = ReadRow(machine, 15);

                // Centre of this field: eight ten-column fields across an 80-column bar.
                int charW = CommodoreLcdDisplay.ScreenWidth / Columns;
                int charH = CommodoreLcdDisplay.ScreenHeight / Rows;
                int pixelX = (field * 10 + 5) * charW;
                int pixelY = 15 * charH + charH / 2;

                machine.MovePointerAbsolute(pixelX, pixelY, true, false);
                machine.MovePointerAbsolute(pixelX, pixelY, false, false);
                machine.Run(6_000_000);

                string after = ReadRow(machine, 15);
                string top = ReadRow(machine, 1).TrimEnd();

                report.Append("field ").Append(field)
                      .Append(" (px ").Append(pixelX).Append(',').Append(pixelY).Append(')')
                      .Append(before == after ? "  BAR UNCHANGED  " : "  BAR CHANGED    ")
                      .Append("row1=|").Append(top).Append("|")
                      .Append(Environment.NewLine)
                      .Append("        bar now |").Append(after).Append("|")
                      .Append(Environment.NewLine);
            }

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }

        /// <summary>
        /// Dumps the same rows for BASIC, whose soft-key bar is known to be clickable.
        /// </summary>
        /// <remarks>
        /// The comparison is the point. BASIC works and TERMINAL does not, so the difference
        /// between the two screens is where the cause is.
        /// </remarks>
        [Test]
        [Explicit("Diagnostic — prints BASIC's 16 text rows for comparison with TERMINAL.")]
        public void Basic_ReportsEveryTextRow()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);

            StringBuilder report = new StringBuilder();
            report.Append("\nBASIC screen, ScrollY=").Append(machine.Lcd.ScrollY)
                  .Append(" ScrollX=").Append(machine.Lcd.ScrollX).Append('\n');

            for (int row = 0; row < Rows; row++)
            {
                report.Append("row ").Append(row.ToString("00"))
                      .Append(" rev=").Append(CountReverse(machine, row).ToString("00"))
                      .Append(" |").Append(ReadRow(machine, row)).Append("|\n");
            }

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }
    }
}
