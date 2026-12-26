//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

// Every expected position below is worked out from the numbers in the Epson FX-80 User's Manual
// (1983), not read back from the model: Pica 10, Elite 12 and Compressed 17.16 characters per
// inch (p.38-46), Expanded twice as wide (p.42), pins 1/72 inch apart (p.83), line spacing in
// 1/216 inch (p.83), graphics 60, 120, 240, 80, 72 and 90 dots per inch (Table 13-1 p.148).
// Column 0 at a quarter inch (18 points) and the text baseline 7 dots below the top pin are the
// model's stated values.

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers the Epson FX-80 printer model: one test per command, pages through the form length,
    /// a three-page job printed by Ghostscript, and the PDF of a mixed text and graphics job.
    /// </summary>
    [TestFixture]
    public sealed class EpsonFx80PrinterTests
    {
        // ── Constants ──

        private const int Esc = 0x1B;
        private const double Left = EpsonFx80Printer.ColumnZeroX;
        private const double Pica = 72.0 / 10.0;
        private const double Elite = 72.0 / 12.0;
        private const double Compressed = 72.0 / 17.16;
        private const double Baseline = 7.0;
        private const double Tolerance = 1e-6;

        // ── Pitch and print modes ──

        [Test]
        public void Pica_Text_Starts_At_Column_Zero_On_The_First_Line()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "AB");
            PrinterPageItem run = Text(p, 0);

            Assert.That(run.Text, Is.EqualTo("AB"));
            Assert.That(run.X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(run.Y, Is.EqualTo(Baseline).Within(Tolerance));
            // The stand-in advance is 0.6 of the size: 7.2 points needs size 12 (p.38).
            Assert.That(run.FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(Pica).Within(Tolerance));
            Assert.That(run.FontName, Is.EqualTo("FX-80 Pica"));
            Assert.That(run.Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void Text_Waits_In_The_Print_Buffer_Until_A_Line_Ending()
        {
            // p.29: characters are held in the buffer until CR, LF or a full line prints them.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "AB");
            Assert.That(p.PageInProgress, Is.Null);
            Feed(p, 13);
            Assert.That(p.PageInProgress, Is.Not.Null);
        }

        [Test]
        public void Elite_ESC_M_Is_Twelve_Per_Inch_And_ESC_P_Returns_To_Pica()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "M", "AB", Esc, "P", "C");
            PrinterPageItem elite = Text(p, 0);
            PrinterPageItem pica = Text(p, 1);

            Assert.That(elite.FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(Elite).Within(Tolerance));
            Assert.That(elite.FontName, Is.EqualTo("FX-80 Elite"));
            Assert.That(pica.X, Is.EqualTo(Left + 2 * Elite).Within(Tolerance));
            Assert.That(pica.FontName, Is.EqualTo("FX-80 Pica"));
        }

        [Test]
        public void Compressed_SI_Is_17_16_Per_Inch_And_DC2_Ends_It()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, 0x0F, "AB", 0x12, "C");

            Assert.That(Text(p, 0).FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(Compressed).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 2 * Compressed).Within(Tolerance));
            Assert.That(Text(p, 1).FontName, Is.EqualTo("FX-80 Pica"));
        }

        [Test]
        public void ESC_SI_Also_Turns_Compressed_On()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, 0x0F, "A");
            Assert.That(Text(p, 0).FontName, Is.EqualTo("FX-80 Compressed"));
        }

        [Test]
        public void Expanded_SO_Doubles_The_Width_For_One_Line_Only()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, 0x0E, "AB", 13, 10, "C");
            PrinterPageItem expanded = Text(p, 0);
            PrinterPageItem next = Text(p, 1);

            Assert.That(expanded.FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(2 * Pica).Within(Tolerance));
            Assert.That(expanded.FontName, Is.EqualTo("FX-80 Pica Expanded"));
            // p.43: SO lasts to the end of the line.
            Assert.That(next.FontName, Is.EqualTo("FX-80 Pica"));
        }

        [Test]
        public void ESC_SO_Is_The_Same_As_SO()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, 0x0E, "A");
            Assert.That(Text(p, 0).FontName, Is.EqualTo("FX-80 Pica Expanded"));
        }

        [Test]
        public void DC4_Ends_The_Expanded_Of_SO()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, 0x0E, "A", 0x14, "B");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 2 * Pica).Within(Tolerance));
            Assert.That(Text(p, 1).FontName, Is.EqualTo("FX-80 Pica"));
        }

        [Test]
        public void ESC_W_Keeps_Expanded_Past_The_Line_End_Until_ESC_W_0()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "W", 1, "A", 13, 10, "B", Esc, "W", 0, "C");
            Assert.That(Text(p, 1).FontName, Is.EqualTo("FX-80 Pica Expanded"));
            Assert.That(Text(p, 2).X, Is.EqualTo(Left + 2 * Pica).Within(Tolerance));
            Assert.That(Text(p, 2).FontName, Is.EqualTo("FX-80 Pica"));
        }

        [Test]
        public void Emphasized_ESC_E_Is_Bold_And_ESC_F_Ends_It()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "E", "A", Esc, "F", "B");
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Bold));
            Assert.That(Text(p, 1).Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void Emphasized_Wins_Over_Compressed_And_Prints_Pica()
        {
            // Table 4-2 (p.53): Emphasized has priority over Compressed.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, 0x0F, Esc, "E", "AB");
            Assert.That(Text(p, 0).FontName, Is.EqualTo("FX-80 Pica"));
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Bold));
        }

        [Test]
        public void Elite_Wins_Over_Emphasized()
        {
            // Table 4-2 (p.53): Elite has priority over Emphasized, which is a Pica mode.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "M", Esc, "E", "A");
            Assert.That(Text(p, 0).FontName, Is.EqualTo("FX-80 Elite"));
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void DoubleStrike_ESC_G_Prints_A_Second_Pass_One_216th_Inch_Lower()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "G", "A", Esc, "H", "B");
            PrinterPage page = Page(p);

            Assert.That(page.Items.Count, Is.EqualTo(3));
            Assert.That(page.Items[0].Y, Is.EqualTo(Baseline).Within(Tolerance));
            Assert.That(page.Items[1].Y, Is.EqualTo(Baseline + 72.0 / 216.0).Within(Tolerance));
            Assert.That(page.Items[1].X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(page.Items[2].Text, Is.EqualTo("B"));
        }

        [Test]
        public void Italic_ESC_4_Prints_Italic_And_ESC_5_Ends_It()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "4", "A", Esc, "5", "B");
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Italic));
            Assert.That(Text(p, 1).Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void Codes_160_To_254_Print_The_Italic_Characters()
        {
            // p.26: the codes 160-254 are the italic set.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, 0xC1);
            Assert.That(Text(p, 0).Text, Is.EqualTo("A"));
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Italic));
        }

        [Test]
        public void Underline_ESC_Minus_Accepts_Both_Number_And_Digit()
        {
            // p.55 and p.276: 1 or "1" turns it on, 0 or "0" off.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "-", 1, "A", Esc, "-", "0", "B", Esc, "-", "1", "C");
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Underline));
            Assert.That(Text(p, 1).Style, Is.EqualTo(PrinterTextStyle.None));
            Assert.That(Text(p, 2).Style, Is.EqualTo(PrinterTextStyle.Underline));
        }

        [Test]
        public void Underline_With_A_Value_The_Manual_Does_Not_Give_Fails_Loudly()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "-", 2));
        }

        [Test]
        public void Superscript_Sits_At_The_Top_Of_The_Line_And_Is_Double_Struck()
        {
            // p.56-57: scripts are half height and printed in double-strike; Appendix N p.303 gives
            // 1.6 mm.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "S", 0, "2");
            PrinterPage page = Page(p);

            Assert.That(page.Items.Count, Is.EqualTo(2));
            Assert.That(page.Items[0].Y, Is.EqualTo(1.6 / 25.4 * 72.0).Within(Tolerance));
            Assert.That(page.Items[0].FontName, Is.EqualTo("FX-80 Pica Superscript"));
            Assert.That(page.Items[1].Y, Is.EqualTo(1.6 / 25.4 * 72.0 + 72.0 / 216.0).Within(Tolerance));
        }

        [Test]
        public void Subscript_Ends_On_The_Baseline_And_ESC_T_Ends_Scripts()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "S", 1, "2", Esc, "T", "B");
            PrinterPage page = Page(p);

            Assert.That(page.Items[0].Y, Is.EqualTo(Baseline).Within(Tolerance));
            Assert.That(page.Items[0].FontName, Is.EqualTo("FX-80 Pica Subscript"));
            Assert.That(page.Items[2].FontName, Is.EqualTo("FX-80 Pica"));
            Assert.That(page.Items[2].X, Is.EqualTo(Left + Pica).Within(Tolerance));
        }

        [Test]
        public void Proportional_ESC_p_Uses_The_Appendix_C_Widths()
        {
            // Appendix C (p.251): "i" (105) is 8 units and "M" (77) 12 units of 1/120 inch; proportional is emphasized
            // (p.50).
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "p", 1, "iMi", Esc, "p", 0, "A");
            PrinterPage page = Page(p);

            Assert.That(page.Items[0].Text, Is.EqualTo("i"));
            Assert.That(page.Items[0].FontName, Is.EqualTo("FX-80 Proportional"));
            Assert.That(page.Items[0].Style, Is.EqualTo(PrinterTextStyle.Bold));
            Assert.That(page.Items[1].X, Is.EqualTo(Left + 8 * 0.6).Within(Tolerance));
            Assert.That(page.Items[2].X, Is.EqualTo(Left + 20 * 0.6).Within(Tolerance));
            Assert.That(page.Items[3].X, Is.EqualTo(Left + 28 * 0.6).Within(Tolerance));
        }

        [Test]
        public void Proportional_With_Expanded_Fails_Loudly()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "p", 1, 0x0E, "A"));
        }

        [Test]
        public void Master_Select_ESC_Bang_Sets_The_Combination_And_Resets_The_Rest()
        {
            // p.58-65: 1 Elite + 32 Expanded = 33; a new value replaces the whole combination.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "!", 33, "A", Esc, "!", 8, "B");
            Assert.That(Text(p, 0).FontName, Is.EqualTo("FX-80 Elite Expanded"));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 2 * Elite).Within(Tolerance));
            Assert.That(Text(p, 1).FontName, Is.EqualTo("FX-80 Pica"));
            Assert.That(Text(p, 1).Style, Is.EqualTo(PrinterTextStyle.Bold));
        }

        // ── Line spacing ──

        [Test]
        public void LF_Feeds_One_Sixth_Inch_By_Default()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "A", 13, 10, "B");
            Assert.That(Text(p, 1).Y, Is.EqualTo(12 + Baseline).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void LF_Alone_Returns_The_Head_To_The_Left_Margin()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "AB", 10, "C");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [TestCase("0", 9.0)]
        [TestCase("1", 7.0)]
        [TestCase("2", 12.0)]
        public void ESC_0_1_2_Set_The_Fixed_Line_Spacings(string command, double points)
        {
            // p.81: 1/8 inch, 7/72 inch, 1/6 inch.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "0", Esc, command, "A", 10, "B");
            Assert.That(Text(p, 1).Y, Is.EqualTo(points + Baseline).Within(Tolerance));
        }

        [Test]
        public void ESC_A_Sets_n_72nds_Of_An_Inch()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "A", 10, "A", 10, "B");
            Assert.That(Text(p, 1).Y, Is.EqualTo(10 + Baseline).Within(Tolerance));
        }

        [Test]
        public void ESC_A_Above_85_Fails_Loudly()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "A", 86));
        }

        [Test]
        public void ESC_3_Sets_n_216ths_Of_An_Inch()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "3", 30, "A", 10, "B");
            Assert.That(Text(p, 1).Y, Is.EqualTo(10 + Baseline).Within(Tolerance));
        }

        [Test]
        public void ESC_J_Feeds_At_Once_Without_A_Carriage_Return()
        {
            // p.84-85: the paper moves n/216 inch; the head stays where it is.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "A", Esc, "J", 108, "B");
            Assert.That(Text(p, 1).Y, Is.EqualTo(36 + Baseline).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + Pica).Within(Tolerance));
        }

        [Test]
        public void ESC_j_Feeds_Back_And_Fails_Loudly_Above_The_Top_Of_Form()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "J", 108, Esc, "j", 54, "A");
            Assert.That(Text(p, 0).Y, Is.EqualTo(18 + Baseline).Within(Tolerance));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "j", 60));
        }

        // ── Forms and pages ──

        [Test]
        public void The_Default_Form_Is_Eleven_Inches_And_66_Lines_Fill_It()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, "A");
            for (int i = 0; i < 65; i++)
            {
                Feed(p, 10);
            }
            Assert.That(pages.Count, Is.EqualTo(0));
            Feed(p, 10);
            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(pages[0].Height, Is.EqualTo(792).Within(Tolerance));
            Assert.That(pages[0].Width, Is.EqualTo(612).Within(Tolerance));
        }

        [Test]
        public void ESC_C_In_Lines_Makes_Several_Pages_Of_That_Length()
        {
            // p.93-94: ten lines of 1/6 inch is a form 120 points long.
            EpsonFx80Printer p = new EpsonFx80Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, Esc, "C", 10);
            for (int i = 0; i < 25; i++)
            {
                Feed(p, "L", i.ToString("00"), 13, 10);
            }
            p.EndJob();

            Assert.That(pages.Count, Is.EqualTo(3));
            Assert.That(pages[0].Height, Is.EqualTo(120).Within(Tolerance));
            Assert.That(pages[0].Number, Is.EqualTo(1));
            Assert.That(pages[2].Number, Is.EqualTo(3));
            Assert.That(pages[1].Items[0].Text, Is.EqualTo("L10"));
            Assert.That(pages[1].Items[0].Y, Is.EqualTo(Baseline).Within(Tolerance));
            Assert.That(pages[2].Items.Count, Is.EqualTo(5));
        }

        [Test]
        public void ESC_C_0_Sets_The_Form_In_Inches()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "C", 0, 3);
            Assert.That(p.FormLength216, Is.EqualTo(3 * 216));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "C", 0, 23));
        }

        [Test]
        public void ESC_C_Makes_The_Current_Line_The_Top_Of_Form()
        {
            // p.93: the setting starts at the current print position.
            EpsonFx80Printer p = new EpsonFx80Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, "A", 10, 10, Esc, "C", 2, "B", 10, 10, "C");

            Assert.That(pages.Count, Is.EqualTo(2));
            Assert.That(pages[0].Height, Is.EqualTo(24).Within(Tolerance));
            Assert.That(pages[1].Height, Is.EqualTo(24).Within(Tolerance));
            Assert.That(pages[1].Items[0].Text, Is.EqualTo("B"));
        }

        [Test]
        public void FF_Ends_The_Page_And_The_Next_Text_Is_At_The_Top()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, "A", 12, "B");

            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(pages[0].Items[0].Text, Is.EqualTo("A"));
            Assert.That(Text(p, 0).Y, Is.EqualTo(Baseline).Within(Tolerance));
            Assert.That(p.PageInProgress!.Number, Is.EqualTo(2));
        }

        [Test]
        public void ESC_N_Skips_The_Lines_At_The_Bottom_And_ESC_O_Ends_It()
        {
            // p.96-97: with a 10-line form and ESC N 3, the seventh line feed goes on to the next form.
            EpsonFx80Printer p = new EpsonFx80Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, Esc, "C", 10, Esc, "N", 3);
            for (int i = 0; i < 7; i++)
            {
                Feed(p, "X", 10);
            }
            Assert.That(pages.Count, Is.EqualTo(1));
            Feed(p, Esc, "O");
            for (int i = 0; i < 7; i++)
            {
                Feed(p, "X", 10);
            }
            Assert.That(pages.Count, Is.EqualTo(1));
        }

        [Test]
        public void EndJob_Sends_The_Last_Page_And_Raises_JobDone_Once()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            List<PrinterPage> pages = Collect(p);
            int jobs = 0;
            p.JobDone += () => jobs++;
            Feed(p, "A", 12, "B");
            Assert.That(jobs, Is.EqualTo(0));
            p.EndJob();
            Assert.That(pages.Count, Is.EqualTo(2));
            Assert.That(jobs, Is.EqualTo(1));
        }

        // ── Margins and tabs ──

        [Test]
        public void ESC_l_Sets_The_Left_Margin_From_The_Next_Line()
        {
            // p.113-114: column 10 in Pica is one inch in.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "l", 10, 13, "A", 13, 10, "B");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 10 * Pica).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 10 * Pica).Within(Tolerance));
        }

        [Test]
        public void ESC_l_Out_Of_Range_Is_Ignored()
        {
            // p.114: Pica allows 0-78.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "l", 79, 13, "A");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void ESC_Q_Sets_The_Right_Margin_And_Text_Past_It_Fails_Loudly()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "Q", 10, "0123456789");
            Assert.Throws<NotSupportedException>(() => Feed(p, "X"));
        }

        [Test]
        public void ESC_Q_Out_Of_Range_Is_Ignored()
        {
            // p.115: Pica allows 2-80, so 84 leaves the full 80-column line.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "Q", 84);
            for (int i = 0; i < 80; i++)
            {
                Feed(p, "X");
            }
            Assert.Throws<NotSupportedException>(() => Feed(p, "X"));
        }

        [Test]
        public void HT_Uses_The_Default_Stops_Every_Eight_Columns()
        {
            // p.112: the default tabs are every 8 characters.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "A", 9, "B", 9, "C");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 8 * Pica).Within(Tolerance));
            Assert.That(Text(p, 2).X, Is.EqualTo(Left + 16 * Pica).Within(Tolerance));
        }

        [Test]
        public void ESC_D_Sets_The_Tab_Stops_In_The_Current_Pitch()
        {
            // p.108-110: stops set in Elite stay where they are after a change to Pica.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "M", Esc, "D", 5, 20, 0, Esc, "P", 9, "A", 9, "B");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 5 * Elite).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 20 * Elite).Within(Tolerance));
        }

        [Test]
        public void HT_Past_The_Last_Stop_Fails_Loudly()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "D", 5, 0, 9);
            Assert.Throws<NotSupportedException>(() => Feed(p, 9));
        }

        [Test]
        public void VT_Feeds_To_The_ESC_B_Stops_Then_To_The_Next_Form()
        {
            // p.101-103: stops in lines of the current spacing; past the last, the next top of form.
            EpsonFx80Printer p = new EpsonFx80Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, Esc, "B", 3, 6, 0, 11, "A", 11, "B", 11, "C");

            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(pages[0].Items[0].Y, Is.EqualTo(36 + Baseline).Within(Tolerance));
            Assert.That(pages[0].Items[1].Y, Is.EqualTo(72 + Baseline).Within(Tolerance));
            Assert.That(Text(p, 0).Y, Is.EqualTo(Baseline).Within(Tolerance));
        }

        [Test]
        public void ESC_b_Sets_A_Channel_And_ESC_Slash_Picks_It()
        {
            // p.119: channel 1 holds its own stops; ESC / 1 makes VT use them.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "B", 2, 0, Esc, "b", 1, 5, 0, Esc, "/", 1, 11, "A");
            Assert.That(Text(p, 0).Y, Is.EqualTo(60 + Baseline).Within(Tolerance));
        }

        [Test]
        public void VT_With_No_Stops_Fails_Loudly()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Assert.Throws<NotSupportedException>(() => Feed(p, 11));
        }

        // ── Graphics ──

        [Test]
        public void ESC_K_Places_Single_Density_Dots_At_60_Per_Inch()
        {
            // p.132-137: bit 7 fires the top pin; one column per byte.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "A", Esc, "K", 2, 0, 0x80, 0x01, "B");
            PrinterPage page = Page(p);
            PrinterPageItem image = page.Items[1];

            Assert.That(image.Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
            Assert.That(image.X, Is.EqualTo(Left + Pica).Within(Tolerance));
            Assert.That(image.Y, Is.EqualTo(0).Within(Tolerance));
            Assert.That(image.DotColumns, Is.EqualTo(2));
            Assert.That(image.DotRows, Is.EqualTo(8));
            Assert.That(image.Width, Is.EqualTo(2 * 72.0 / 60.0).Within(Tolerance));
            Assert.That(image.Height, Is.EqualTo(8).Within(Tolerance));
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(0, 1), Is.False);
            Assert.That(image.DotAt(1, 7), Is.True);
            // The text after the graphics continues where they end.
            Assert.That(page.Items[2].X, Is.EqualTo(Left + Pica + 2 * 72.0 / 60.0).Within(Tolerance));
        }

        [TestCase("L", 120.0)]
        [TestCase("Y", 120.0)]
        [TestCase("Z", 240.0)]
        public void ESC_L_Y_Z_Use_Their_Densities(string command, double dotsPerInch)
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, command, 3, 0, 0x80, 0x00, 0x80);
            PrinterPageItem image = Page(p).Items[0];
            Assert.That(image.Width, Is.EqualTo(3 * 72.0 / dotsPerInch).Within(Tolerance));
            Assert.That(image.DotAt(2, 0), Is.True);
        }

        [TestCase(0, 60.0)]
        [TestCase(1, 120.0)]
        [TestCase(2, 120.0)]
        [TestCase(3, 240.0)]
        [TestCase(4, 80.0)]
        [TestCase(5, 72.0)]
        [TestCase(6, 90.0)]
        public void ESC_Star_Uses_The_Table_13_1_Densities(int mode, double dotsPerInch)
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "*", mode, 2, 0, 0xFF, 0x00);
            PrinterPageItem image = Page(p).Items[0];
            Assert.That(image.Width, Is.EqualTo(2 * 72.0 / dotsPerInch).Within(Tolerance));
        }

        [Test]
        public void ESC_Star_Mode_7_Fails_Loudly()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "*", 7, 1, 0));
        }

        [Test]
        public void High_Speed_Double_Density_Drops_The_Second_Of_Two_Side_By_Side_Dots()
        {
            // Figure 13-1 p.144: in ESC Y two dots in a row cannot be printed.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "Y", 3, 0, 0x80, 0x80, 0x80);
            PrinterPageItem image = Page(p).Items[0];
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(1, 0), Is.False);
            Assert.That(image.DotAt(2, 0), Is.True);
        }

        [Test]
        public void Low_Speed_Double_Density_Keeps_Side_By_Side_Dots()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "L", 2, 0, 0x80, 0x80);
            PrinterPageItem image = Page(p).Items[0];
            Assert.That(image.DotAt(1, 0), Is.True);
        }

        [Test]
        public void ESC_Caret_Prints_Nine_Pin_Graphics()
        {
            // p.150: two bytes per column; bit 7 of the second fires pin 9.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "^", 0, 2, 0, 0x80, 0x00, 0x00, 0x80);
            PrinterPageItem image = Page(p).Items[0];
            Assert.That(image.DotRows, Is.EqualTo(9));
            Assert.That(image.Width, Is.EqualTo(2 * 72.0 / 60.0).Within(Tolerance));
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(1, 8), Is.True);
            Assert.That(image.DotAt(1, 0), Is.False);
        }

        [Test]
        public void Graphics_Past_The_Eight_Inch_Line_Fail_Loudly()
        {
            // p.127: 480 single density dots fill the line.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Assert.DoesNotThrow(() => Feed(p, Esc, "K", 224, 1));
            for (int i = 0; i < 480; i++)
            {
                Feed(p, 0);
            }
            Feed(p, 13);
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "K", 225, 1));
        }

        // ── Characters ──

        [Test]
        public void ESC_R_Picks_The_International_Characters()
        {
            // Table 17-1 p.208: Germany puts the A umlaut at 91, England the pound at 35.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "R", 2, "[", Esc, "R", 3, "#", Esc, "R", 0, "#", 13);
            Assert.That(p.GetText(), Is.EqualTo("Ä£#"));
        }

        [Test]
        public void The_Country_Switches_Set_The_Power_Up_Set()
        {
            EpsonFx80Switches switches = new EpsonFx80Switches();
            switches.Country = EpsonFx80Country.Denmark;
            EpsonFx80Printer p = new EpsonFx80Printer(switches);
            Feed(p, "[\\]", 13);
            Assert.That(p.GetText(), Is.EqualTo("ÆØÅ"));
        }

        [Test]
        public void The_Slashed_Zero_Switch_Prints_A_Slashed_Zero()
        {
            EpsonFx80Switches switches = new EpsonFx80Switches();
            switches.SlashedZero = true;
            EpsonFx80Printer p = new EpsonFx80Printer(switches);
            Feed(p, "0", 13);
            Assert.That(p.GetText(), Is.EqualTo("Ø"));
        }

        [Test]
        public void ESC_I_1_Prints_The_International_Characters_At_The_Low_Codes()
        {
            // p.207: code 1 prints ROM location 1, the e grave of Appendix A p.241.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "I", 1, 1, 13);
            Assert.That(p.GetText(), Is.EqualTo("è"));
        }

        [Test]
        public void Undefined_Low_Codes_Are_Ignored_Without_ESC_I()
        {
            // Operation Manual P8294010-3 p.3-72: with ESC I 0 (power-up), "Undefined codes are
            // ignored" in 0-31. The codes Appendix D p.255-256 gives no meaning print nothing and
            // do not move the head.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "A", 1, 2, 3, 4, 5, 6, 16, 21, 22, 23, 25, 26, 28, 29, 30, 31, "B", 13);
            Assert.That(p.GetText(), Is.EqualTo("AB"));
            Assert.That(Text(p, 0).Text, Is.EqualTo("AB"));
            Assert.That(Text(p, 0).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void Undefined_High_Codes_Are_Ignored_Without_ESC_6()
        {
            // Operation Manual p.3-72: the same for 128-159, which mirror 0-31 (User's Manual p.263).
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "A", 0x80, 0x81, 0x86, 0x90, 0x95, 0x99, 0x9C, 0x9F, "B", 13);
            Assert.That(p.GetText(), Is.EqualTo("AB"));
        }

        [Test]
        public void The_Operation_Manual_ESC_I_Example_Prints_Only_The_Code_After_ESC_I_1()
        {
            // Operation Manual p.3-72, Example 1: BEL and NUL under ESC I 0, then ESC I 1, BEL and
            // NUL, then ESC I 0. The printout is a single a grave: NUL prints only after ESC I 1
            // (ROM location 0, Appendix A of the User's Manual p.241), BEL stays a buzz (p.207).
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, 7, 0, Esc, "I", 1, 7, 0, Esc, "I", 0, 13);
            Assert.That(p.GetText(), Is.EqualTo("à"));
        }

        [Test]
        public void ESC_6_Prints_The_Codes_128_To_159()
        {
            // p.206: with ESC 6 they print the italic international characters.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "6", 0x81);
            Assert.That(Text(p, 0).Text, Is.EqualTo("è"));
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Italic));
        }

        [Test]
        public void Codes_128_To_159_Act_As_Controls_By_Default()
        {
            // p.263: 141 is a carriage return.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "AB", 0x8D, "C");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void ESC_Greater_Sets_The_Eighth_Bit_And_ESC_Hash_Clears_The_Rule()
        {
            // p.76-77: with the 8th bit forced on, "A" prints as the italic A.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, ">", "A", Esc, "#", "B");
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Italic));
            Assert.That(Text(p, 1).Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void ESC_Equals_Clears_The_Eighth_Bit()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "=", 0xC1);
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void ESC_Ampersand_Defines_A_Character_Printed_As_Dots_After_ESC_Percent()
        {
            // p.196-201: attribute 0x8B (pins 1-8, columns 0 to 11), then 11 column bytes.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, ":", 0, 0, 0);
            Feed(p, Esc, "&", 0, "A", "A", 0x8B, 0x80, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x01);
            Feed(p, Esc, "%", 1, 0, "AB");
            PrinterPage page = Page(p);
            PrinterPageItem image = page.Items[0];

            Assert.That(image.Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
            Assert.That(image.X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(image.DotRows, Is.EqualTo(9));
            // 12 half-dot columns across the 7.2 point character (p.35-37).
            Assert.That(image.DotColumns, Is.EqualTo(12));
            Assert.That(image.Width, Is.EqualTo(Pica).Within(Tolerance));
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(10, 7), Is.True);
            Assert.That(image.DotAt(10, 8), Is.False);
            // "B" was copied from the ROM by ESC : and prints as text.
            Assert.That(page.Items[1].Text, Is.EqualTo("B"));
            Assert.That(page.Items[1].X, Is.EqualTo(Left + Pica).Within(Tolerance));
        }

        [Test]
        public void A_User_Character_With_Bit_7_Off_Uses_The_Bottom_Eight_Pins()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "&", 0, "A", "A", 0x0B, 0x80, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x01);
            Feed(p, Esc, "%", 1, 0, "A");
            PrinterPageItem image = Page(p).Items[0];
            Assert.That(image.DotAt(0, 1), Is.True);
            Assert.That(image.DotAt(10, 8), Is.True);
        }

        [Test]
        public void An_Undefined_User_Character_Prints_Blank()
        {
            // p.204: without ESC : the other RAM characters are blank.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "%", 1, 0, "AB", 13);
            Assert.That(p.PageInProgress, Is.Not.Null);
            Assert.That(Text(p, 0).Text, Is.EqualTo("  "));
        }

        [Test]
        public void ESC_At_Wipes_The_User_Characters()
        {
            // p.29 and p.204: the Master Reset clears the RAM.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "&", 0, "A", "A", 0x8B, 0x80, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            Feed(p, Esc, "@", Esc, "%", 1, 0, "A", 13);
            Assert.That(Text(p, 0).Text, Is.EqualTo(" "));
        }

        // ── The print buffer and reset ──

        [Test]
        public void CAN_Drops_The_Buffered_Text()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "AB", 0x18, "C");
            Assert.That(Text(p, 0).Text, Is.EqualTo("C"));
            Assert.That(Text(p, 0).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void DEL_Drops_The_Last_Character()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "AB", 0x7F, "C");
            Assert.That(Text(p, 0).Text, Is.EqualTo("AC"));
        }

        [Test]
        public void BS_Moves_Back_One_Character_Width()
        {
            // p.69: the next character prints over the one before.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "AB", 8, "_");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + Pica).Within(Tolerance));
        }

        [Test]
        public void BS_In_Expanded_Moves_Back_A_Double_Width()
        {
            // p.276: backspace works in every pitch, Expanded included.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, 0x0E, "AB", 8, "_");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 2 * Pica).Within(Tolerance));
        }

        [Test]
        public void ESC_At_Returns_Every_Mode_To_Its_Power_Up_State()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, Esc, "M", Esc, "E", Esc, "3", 10, Esc, "R", 2, Esc, "@", "[", 10, "A");
            Assert.That(Text(p, 0).FontName, Is.EqualTo("FX-80 Pica"));
            Assert.That(Text(p, 0).Text, Is.EqualTo("["));
            Assert.That(Text(p, 1).Y, Is.EqualTo(12 + Baseline).Within(Tolerance));
            Assert.That(p.FormLength216, Is.EqualTo(11 * 216));
        }

        [Test]
        public void An_ESC_Letter_The_FX_80_Lacks_Fails_Loudly()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "("));
        }

        [Test]
        public void NUL_Outside_A_Tab_List_Is_Ignored()
        {
            // Operation Manual P8294010-3 p.3-72: an undefined code is ignored under ESC I 0.
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "A", 0, "B", 13);
            Assert.That(p.GetText(), Is.EqualTo("AB"));
            Assert.That(Text(p, 0).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void BEL_And_The_Commands_With_No_Page_Effect_Leave_The_Page_Alone()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, 7, Esc, "8", Esc, "9", Esc, "<", Esc, "U", 1, Esc, "s", 0, Esc, "i", 1, "A");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void The_Auto_Line_Feed_Switch_Adds_A_Line_Feed_To_CR()
        {
            EpsonFx80Switches switches = new EpsonFx80Switches();
            switches.AutoLineFeed = true;
            EpsonFx80Printer p = new EpsonFx80Printer(switches);
            Feed(p, "A", 13, "B");
            Assert.That(Text(p, 1).Y, Is.EqualTo(12 + Baseline).Within(Tolerance));
        }

        [Test]
        public void DC3_Deselects_Until_DC1_When_Switch_2_1_Is_Off()
        {
            EpsonFx80Switches switches = new EpsonFx80Switches();
            switches.AlwaysSelected = false;
            EpsonFx80Printer p = new EpsonFx80Printer(switches);
            Feed(p, "A", 0x13, "B", 0x11, "C");
            Assert.That(Text(p, 0).Text, Is.EqualTo("AC"));
        }

        [Test]
        public void The_Emphasized_And_Compressed_Switches_Set_The_Power_Up_Modes()
        {
            EpsonFx80Switches switches = new EpsonFx80Switches();
            switches.CompressedDefault = true;
            EpsonFx80Printer p = new EpsonFx80Printer(switches);
            Feed(p, "A");
            Assert.That(Text(p, 0).FontName, Is.EqualTo("FX-80 Compressed"));

            switches = new EpsonFx80Switches();
            switches.EmphasizedDefault = true;
            p = new EpsonFx80Printer(switches);
            Feed(p, "A");
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Bold));
        }

        [Test]
        public void The_Model_Is_In_The_Printer_Catalogue()
        {
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            PrinterModelInfo? info = catalogue.Find(EpsonFx80Printer.ModelId);
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Identity.Name, Is.EqualTo("Epson FX-80"));
            Assert.That(info.ModelType, Is.EqualTo(typeof(EpsonFx80Printer)));
        }

        [Test]
        public void The_Page_Says_The_Text_Is_A_Stand_In()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "A", 13);
            Assert.That(PrinterPageDrawing.StandInNote(p.PageInProgress), Does.Contain("FX-80 Pica"));
        }

        // ── Whole jobs ──

        [Test]
        public void Ghostscript_Three_Page_Job_Gives_Three_Pages_Of_Graphics()
        {
            // The file uses ESC @, ESC P, ESC l, ESC Q, ESC J, ESC L, ESC D, HT, CR and FF. ESC Q 84
            // is outside the Pica range 2-80 and so is ignored (p.115). Each page is ESC L
            // 120-per-inch graphics only.
            EpsonFx80Printer p = new EpsonFx80Printer();
            List<PrinterPage> pages = Collect(p);
            byte[] job = File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", "gs-epson-3page.prn"));
            for (int i = 0; i < job.Length; i++)
            {
                p.Receive(job[i]);
            }
            p.EndJob();

            Assert.That(pages.Count, Is.EqualTo(3));
            for (int n = 0; n < 3; n++)
            {
                PrinterPage page = pages[n];
                Assert.That(page.Number, Is.EqualTo(n + 1));
                Assert.That(page.Height, Is.EqualTo(792).Within(Tolerance));
                Assert.That(page.Items.Count, Is.GreaterThan(0));
                double top = double.MaxValue;
                for (int i = 0; i < page.Items.Count; i++)
                {
                    PrinterPageItem item = page.Items[i];
                    Assert.That(item.Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
                    Assert.That(item.Width / item.DotColumns, Is.EqualTo(72.0 / 120.0).Within(Tolerance));
                    Assert.That(item.X, Is.GreaterThanOrEqualTo(Left - Tolerance));
                    Assert.That(item.X + item.Width, Is.LessThanOrEqualTo(Left + 576 + Tolerance));
                    Assert.That(item.Y + item.Height, Is.LessThanOrEqualTo(792 + Tolerance));
                    if (item.Y < top) top = item.Y;
                }
                // The first band of ink: page 1 after 258/216 inch of ESC J feeds, pages 2 and 3
                // after 345/216 inch (counted from the file's ESC J bytes).
                double expectedTop = (n == 0 ? 258 : 345) * 72.0 / 216.0;
                Assert.That(top, Is.EqualTo(expectedTop).Within(Tolerance));
            }
        }

        [Test]
        public void Mixed_Text_And_Graphics_Job_Reads_Back_From_The_PDF()
        {
            EpsonFx80Printer p = new EpsonFx80Printer();
            Feed(p, "HELLO", 13, 10, Esc, "K", 3, 0, 0xFF, 0x81, 0xFF, 13, 10, Esc, "R", 2, "[", 12, "PAGE2", 13);
            p.EndJob();
            string pdf = Encoding.Latin1.GetString(p.ToPdf());

            Assert.That(pdf, Does.StartWith("%PDF-1.4"));
            Assert.That(CountOf(pdf, "/Type /Page "), Is.EqualTo(2));
            Assert.That(pdf, Does.Contain("/MediaBox [0 0 612 792]"));
            // HELLO at x 18, baseline 7 points below the top: 785 from the bottom.
            Assert.That(pdf, Does.Contain("18 785 Td (HELLO) Tj"));
            // The A umlaut of the German set goes out as WinAnsi 0xC4.
            Assert.That(pdf, Does.Contain("(\\304) Tj"));
            Assert.That(pdf, Does.Contain("(PAGE2) Tj"));
            // The graphics: 3 columns, 8 rows, 3.6 by 8 points, top 12 points down (792 - 12 - 8).
            Assert.That(pdf, Does.Contain("/Subtype /Image /Width 3 /Height 8"));
            Assert.That(pdf, Does.Contain("3.6 0 0 8 18 772 cm"));
            Assert.That(pdf.TrimEnd(), Does.EndWith("%%EOF"));
        }

        // ── Private methods ──

        // Sends strings (one byte per character) and numbers (one byte each) to the printer.
        private static void Feed(EpsonFx80Printer printer, params object[] parts)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] is string text)
                {
                    for (int c = 0; c < text.Length; c++)
                    {
                        printer.Receive((byte)text[c]);
                    }
                }
                else
                {
                    printer.Receive((byte)(int)parts[i]);
                }
            }
        }

        // The pages the printer finishes.
        private static List<PrinterPage> Collect(EpsonFx80Printer printer)
        {
            List<PrinterPage> pages = new List<PrinterPage>();
            printer.PageDone += pages.Add;
            return pages;
        }

        // The page in progress after the buffer is printed by a CR (which leaves the line alone).
        private static PrinterPage Page(EpsonFx80Printer printer)
        {
            printer.Receive(13);
            PrinterPage? page = printer.PageInProgress;
            Assert.That(page, Is.Not.Null);
            return page!;
        }

        // The text run at a position among the text runs of the page in progress.
        private static PrinterPageItem Text(EpsonFx80Printer printer, int index)
        {
            PrinterPage page = Page(printer);
            int seen = 0;
            for (int i = 0; i < page.Items.Count; i++)
            {
                if (page.Items[i].Kind != PrinterPageItemKind.Text) continue;
                if (seen == index) return page.Items[i];
                seen++;
            }
            Assert.Fail("no text run " + index + " on the page");
            return page.Items[0];
        }

        private static int CountOf(string text, string part)
        {
            int count = 0;
            int at = text.IndexOf(part, StringComparison.Ordinal);
            while (at >= 0)
            {
                count++;
                at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal);
            }
            return count;
        }
    }
}
