//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

// Every expected position below is worked out from the numbers in the Apple ImageWriter II
// Technical Reference Manual (1986), not read back from the model: a character is 8 dot columns
// (p.92) at 72, 80, 96, 107, 120, 136, 144 or 160 dots per inch (Table 8-2 p.106), wires 1/72
// inch apart (p.104), line spacing in 1/144 inch (p.72), the factory pitch 12 cpi (p.26), the
// language groups of Figure 2-2 (p.24). Column 0 a quarter inch (18 points) from the paper edge
// and the baseline at wire 7 (7 points below the top wire) are the model's stated values.

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers the Apple ImageWriter II printer model: one or more tests per command of Appendix A,
    /// the page geometry, the print line and CTRL-X, the handshake, and the PDF of a job.
    /// </summary>
    [TestFixture]
    public sealed class ImageWriter2PrinterTests
    {
        // ── Constants ──

        private const int Esc = 0x1B;
        private const int Nul = 0x00;
        private const double Left = ImageWriter2Printer.ColumnZeroX;
        private const double Elite = 72.0 / 12.0;
        private const double Baseline = 7.0;
        private const double Tolerance = 1e-6;

        // ── Text, pitch and fonts ──

        [Test]
        public void Factory_Text_Is_Draft_Elite_At_Column_Zero()
        {
            // Switch 1-6 closed at the factory: 12 cpi (p.26); the draft font at power-on (Table A-1).
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, "AB");
            PrinterPageItem run = Text(p, 0);

            Assert.That(run.Text, Is.EqualTo("AB"));
            Assert.That(run.X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(run.Y, Is.EqualTo(Baseline).Within(Tolerance));
            Assert.That(run.FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(Elite).Within(Tolerance));
            Assert.That(run.FontName, Is.EqualTo("ImageWriter II Draft Elite"));
            Assert.That(run.Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void Text_Waits_On_The_Print_Line_Until_A_Print_Command()
        {
            // p.62: nothing prints until a print command or a full line.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, "AB");
            Assert.That(p.PageInProgress, Is.Null);
            Feed(p, 13);
            Assert.That(p.PageInProgress, Is.Not.Null);
        }

        [TestCase('n', 72, "Extended")]
        [TestCase('N', 80, "Pica")]
        [TestCase('E', 96, "Elite")]
        [TestCase('e', 107, "Semicondensed")]
        [TestCase('q', 120, "Condensed")]
        [TestCase('Q', 136, "Ultracondensed")]
        public void Pitch_Command_Sets_Eight_Dots_At_Its_Density(char letter, int dotsPerInch, string name)
        {
            // Table 4-5 p.47 and Table 8-2 p.106.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, letter.ToString(), "AB");
            PrinterPageItem run = Text(p, 0);
            Assert.That(p.DotsPerInch, Is.EqualTo(dotsPerInch));
            Assert.That(run.FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(8 * 72.0 / dotsPerInch).Within(Tolerance));
            Assert.That(run.FontName, Is.EqualTo("ImageWriter II Draft " + name));
            Assert.That(p.HeadX, Is.EqualTo(0).Within(Tolerance), "CR returns to the margin");
        }

        [TestCase('p', 144)]
        [TestCase('P', 160)]
        public void Proportional_Pitch_Text_Fails_Loudly(char letter, int dotsPerInch)
        {
            // The proportional widths are the Appendix C drawings, not built in.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, letter.ToString());
            Assert.That(p.DotsPerInch, Is.EqualTo(dotsPerInch));
            Assert.Throws<NotSupportedException>(() => Feed(p, "A"));
        }

        [Test]
        public void Double_Width_SO_Doubles_The_Cell_And_SI_Ends_It()
        {
            // p.50-51: two dots for every one; draft changes to correspondence.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, 0x0E, "A", 0x0F, "B");
            PrinterPageItem wide = Text(p, 0);
            PrinterPageItem normal = Text(p, 1);
            Assert.That(wide.FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(2 * Elite).Within(Tolerance));
            Assert.That(wide.FontName, Is.EqualTo("ImageWriter II Correspondence Elite Double Width"));
            Assert.That(normal.X, Is.EqualTo(Left + 2 * Elite).Within(Tolerance));
            Assert.That(normal.FontName, Is.EqualTo("ImageWriter II Draft Elite"));
        }

        [Test]
        public void Underline_ESC_X_And_ESC_Y()
        {
            // Table 4-8 p.51.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "X", "A", Esc, "Y", "B");
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Underline));
            Assert.That(Text(p, 1).Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void Bold_ESC_Bang_And_ESC_Quote_In_Correspondence()
        {
            // Table 4-9 p.52: draft has no bold, so it prints in correspondence.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "!", "A", Esc, "\"", "B");
            PrinterPageItem bold = Text(p, 0);
            Assert.That(bold.Style, Is.EqualTo(PrinterTextStyle.Bold));
            Assert.That(bold.FontName, Is.EqualTo("ImageWriter II Correspondence Elite"));
            Assert.That(Text(p, 1).Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void Half_Height_Superscript_And_Subscript_Sit_On_Their_Wires()
        {
            // p.52-54: half height on wires 4-7 (baseline 7), superscript the top five wires,
            // subscript the bottom five; drawn at half the size, each in its own cell.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "w", "A", Esc, "W", Esc, "x", "B", Esc, "y", "C", Esc, "z", "D");
            PrinterPageItem half = Text(p, 0);
            PrinterPageItem super = Text(p, 1);
            PrinterPageItem sub = Text(p, 2);
            PrinterPageItem normal = Text(p, 3);
            Assert.That(half.Y, Is.EqualTo(7.0).Within(Tolerance));
            Assert.That(half.FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(Elite / 2).Within(Tolerance));
            Assert.That(half.FontName, Does.Contain("Correspondence").And.Contain("Half Height"));
            Assert.That(super.Y, Is.EqualTo(5.0).Within(Tolerance));
            Assert.That(super.X, Is.EqualTo(Left + Elite).Within(Tolerance));
            Assert.That(sub.Y, Is.EqualTo(9.0).Within(Tolerance));
            Assert.That(sub.X, Is.EqualTo(Left + 2 * Elite).Within(Tolerance));
            Assert.That(normal.Y, Is.EqualTo(Baseline).Within(Tolerance));
            Assert.That(normal.FontName, Is.EqualTo("ImageWriter II Draft Elite"));
        }

        [TestCase("a0", "Correspondence")]
        [TestCase("a1", "Draft")]
        [TestCase("a2", "NLQ")]
        [TestCase("m", "Correspondence")]
        [TestCase("M", "NLQ")]
        public void Font_Commands_Select_The_Quality(string command, string quality)
        {
            // Table 4-1 p.39.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "a2", Esc, command, "A");
            Assert.That(Text(p, 0).FontName, Is.EqualTo("ImageWriter II " + quality + " Elite"));
        }

        [Test]
        public void Slashed_Zero_Through_Software_Switch_B1()
        {
            // Table 4-12 p.56: ESC D NUL CTRL-A slashes, ESC Z NUL CTRL-A does not.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, "0", Esc, "D", Nul, 1, "0", Esc, "Z", Nul, 1, "0");
            Assert.That(Text(p, 0).Text, Is.EqualTo("0Ø0"));
        }

        [TestCase(ImageWriter2Language.British, '#', '£')]
        [TestCase(ImageWriter2Language.German, '[', 'Ä')]
        [TestCase(ImageWriter2Language.German, '~', 'ß')]
        [TestCase(ImageWriter2Language.French, '@', 'à')]
        [TestCase(ImageWriter2Language.Swedish, ']', 'Å')]
        [TestCase(ImageWriter2Language.Italian, '`', 'ù')]
        [TestCase(ImageWriter2Language.Spanish, '\\', 'Ñ')]
        [TestCase(ImageWriter2Language.Danish, '|', 'ø')]
        [TestCase(ImageWriter2Language.American, '#', '#')]
        public void Language_Switches_Replace_The_Twelve_Codes(ImageWriter2Language language, char sent, char printed)
        {
            // Figure 2-2 p.24 and switches 1-1 to 1-3.
            ImageWriter2Printer p = new ImageWriter2Printer(new ImageWriter2Switches { Language = language });
            Feed(p, sent.ToString());
            Assert.That(Text(p, 0).Text, Is.EqualTo(printed.ToString()));
        }

        [Test]
        public void Language_Commands_Set_Switches_A1_To_A3()
        {
            // Table 4-3 p.43: British is ESC Z CTRL-D NUL then ESC D CTRL-C NUL.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "Z", 4, Nul, Esc, "D", 3, Nul);
            Assert.That(p.Language, Is.EqualTo(ImageWriter2Language.British));
            Feed(p, Esc, "Z", 7, Nul);
            Assert.That(p.Language, Is.EqualTo(ImageWriter2Language.American));
        }

        // ── Line feeds and carriage returns ──

        [Test]
        public void CR_Alone_Overprints_The_Same_Line()
        {
            // p.63: the carriage return does not feed the paper.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, "AB", 13, "CD", 13);
            PrinterPage page = p.PageInProgress!;
            Assert.That(page.Items[0].Y, Is.EqualTo(page.Items[1].Y).Within(Tolerance));
            Assert.That(page.Items[1].X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(p.PaperPosition144, Is.EqualTo(0));
        }

        [Test]
        public void LF_With_CR_Insertion_Starts_The_Next_Line_At_The_Margin()
        {
            // p.75-76: CR insertion is on at power-on; 6 lines per inch is 24/144 inch.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, "AB", 10, "C");
            PrinterPageItem c = Text(p, 1);
            Assert.That(c.X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(c.Y, Is.EqualTo(Baseline + 12.0).Within(Tolerance));
        }

        [Test]
        public void LF_Without_CR_Insertion_Keeps_The_Head_Where_It_Is()
        {
            // ESC l 1 (Table 5-14 p.75).
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "l1", "AB", 10, "C");
            PrinterPageItem c = Text(p, 1);
            Assert.That(c.X, Is.EqualTo(Left + 2 * Elite).Within(Tolerance));
            Assert.That(c.Y, Is.EqualTo(Baseline + 12.0).Within(Tolerance));
        }

        [Test]
        public void Software_Switch_A8_Adds_A_Line_Feed_After_CR()
        {
            // Table 5-15 p.78: ESC D {@} NUL adds it, ESC Z {@} NUL takes it away.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "D", 0x80, Nul, "A", 13);
            Assert.That(p.PaperPosition144, Is.EqualTo(24));
            Feed(p, Esc, "Z", 0x80, Nul, "B", 13);
            Assert.That(p.PaperPosition144, Is.EqualTo(24));
        }

        [Test]
        public void Switch_1_8_Adds_The_Line_Feed_At_Power_On()
        {
            // p.26.
            ImageWriter2Printer p = new ImageWriter2Printer(new ImageWriter2Switches { LineFeedAfterCarriageReturn = true });
            Feed(p, "A", 13);
            Assert.That(p.PaperPosition144, Is.EqualTo(24));
        }

        [Test]
        public void Software_Switch_A7_Lets_Only_CR_Print()
        {
            // Table 6-1 p.82: with only CR printing, an LF not right after a CR does nothing.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "Z", 0x40, Nul, "AB", 10, "C");
            Assert.That(p.PageInProgress, Is.Null, "the LF did not print the line");
            Assert.That(p.PaperPosition144, Is.EqualTo(0));
            Feed(p, 13, 10);
            Assert.That(p.PaperPosition144, Is.EqualTo(24), "an LF right after the CR feeds");
            Assert.That(p.PageInProgress!.Items[0].Text, Is.EqualTo("ABC"));
        }

        [TestCase("A", 24)]
        [TestCase("B", 18)]
        [TestCase("T16", 16)]
        [TestCase("T01", 1)]
        public void Line_Spacing_Commands(string command, int spacing144)
        {
            // Table 5-11 p.71 and p.72.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, command, 10);
            Assert.That(p.LineSpacing144, Is.EqualTo(spacing144));
            Assert.That(p.PaperPosition144, Is.EqualTo(spacing144));
        }

        [Test]
        public void US_n_Feeds_Several_Lines()
        {
            // Table 5-11 p.71: '?' is 15 lines.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, 0x1F, "3");
            Assert.That(p.PaperPosition144, Is.EqualTo(3 * 24));
            Feed(p, 0x1F, "?");
            Assert.That(p.PaperPosition144, Is.EqualTo(18 * 24));
        }

        [Test]
        public void Reverse_Feeding_ESC_r_And_Forward_ESC_f()
        {
            // p.73; above the top of form fails loudly.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, 10, 10, Esc, "r", 10);
            Assert.That(p.PaperPosition144, Is.EqualTo(24));
            Feed(p, Esc, "f", 10);
            Assert.That(p.PaperPosition144, Is.EqualTo(48));
            Feed(p, Esc, "r", 10, 10);
            Assert.Throws<NotSupportedException>(() => Feed(p, 10));
        }

        // ── Pages ──

        [Test]
        public void Form_Feed_Finishes_The_Page_And_Starts_At_The_Top()
        {
            // p.69: FF to the next top of form; 11 inches by switch 1-4 open.
            ImageWriter2Printer p = new ImageWriter2Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, 10, 10, "A", 12, "B");
            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(pages[0].Height, Is.EqualTo(792.0).Within(Tolerance));
            Assert.That(pages[0].Width, Is.EqualTo(PrinterPage.LetterWidth).Within(Tolerance));
            Assert.That(pages[0].Items[0].Y, Is.EqualTo(Baseline + 24.0).Within(Tolerance));
            Assert.That(Text(p, 0).Y, Is.EqualTo(Baseline).Within(Tolerance));
        }

        [Test]
        public void Twelve_Inch_Switch_And_ESC_H_Set_The_Page_Length()
        {
            // Switch 1-4 (p.25) and ESC H nnnn in 1/144 inch (p.61).
            ImageWriter2Printer twelve = new ImageWriter2Printer(new ImageWriter2Switches { TwelveInchForm = true });
            Assert.That(twelve.FormLength144, Is.EqualTo(12 * 144));

            ImageWriter2Printer p = new ImageWriter2Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, Esc, "H1440", "A", 12);
            Assert.That(p.FormLength144, Is.EqualTo(1440));
            Assert.That(pages[0].Height, Is.EqualTo(720.0).Within(Tolerance));
            Feed(p, Esc, "H 144");
            Assert.That(p.FormLength144, Is.EqualTo(144), "a leading zero may be a space");
        }

        [Test]
        public void Line_Feeds_Past_The_Form_Start_The_Next_Page()
        {
            // 66 lines at 6 per inch fill 11 inches.
            ImageWriter2Printer p = new ImageWriter2Printer();
            List<PrinterPage> pages = Collect(p);
            for (int i = 0; i < 65; i++)
            {
                Feed(p, 10);
            }
            Assert.That(pages.Count, Is.EqualTo(0));
            Feed(p, 10);
            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(p.PaperPosition144, Is.EqualTo(0));
        }

        [Test]
        public void Perforation_Skip_Jumps_The_Last_Inch_Before_The_Next_Top_Of_Form()
        {
            // p.25-26 and Table 5-12 p.73: ESC Z NUL CTRL-D enables it.
            ImageWriter2Printer p = new ImageWriter2Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, Esc, "Z", Nul, 4);
            for (int i = 0; i < 59; i++)
            {
                Feed(p, 10);
            }
            Assert.That(pages.Count, Is.EqualTo(0), "line 59 is 59/6 inch, above the last inch");
            Feed(p, 10);
            Assert.That(pages.Count, Is.EqualTo(1), "line 60 lands 10 inches down, in the skip");
            Assert.That(p.PaperPosition144, Is.EqualTo(0));
        }

        [Test]
        public void ESC_v_Sets_The_Top_Of_Form_Here()
        {
            // p.69.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, 10, 10, Esc, "v");
            Assert.That(p.PaperPosition144, Is.EqualTo(0));
            Feed(p, "A", 10);
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "v"), "that page has print on it");
        }

        // ── Head motion ──

        [Test]
        public void Left_Margin_ESC_L_Counts_Columns_Of_The_Pitch()
        {
            // p.59-60: column 10 at 12 cpi is 60 points; past the last column fails loudly.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "L 10", "A", 10, "B");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 60).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 60).Within(Tolerance));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "L096"));
        }

        [Test]
        public void Tabs_Set_Add_Clear_And_Move_The_Head()
        {
            // p.65-68: the left margin is tab column 1.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "(  5, 23.", 9, "A");
            Assert.That(p.HeadX, Is.EqualTo(5 * Elite).Within(Tolerance));
            Feed(p, 9, "B");
            Assert.That(p.HeadX, Is.EqualTo(23 * Elite).Within(Tolerance));
            Feed(p, 9, "C");
            Assert.That(p.HeadX, Is.EqualTo(24 * Elite).Within(Tolerance), "past the last stop HT is ignored");
            Feed(p, 13, Esc, "u010", 9, "D");
            Assert.That(p.HeadX, Is.EqualTo(5 * Elite).Within(Tolerance));
            Feed(p, 13, Esc, ")005.", 9, "E");
            Assert.That(p.HeadX, Is.EqualTo(10 * Elite).Within(Tolerance), "stop 5 is cleared");
            Feed(p, 13, Esc, "0", 9, "F");
            Assert.That(p.HeadX, Is.EqualTo(Elite).Within(Tolerance), "no stops left");
        }

        [Test]
        public void Tab_Clear_With_Bad_Syntax_Is_Ignored()
        {
            // p.68.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "(005.", Esc, ")5.", 9, "A");
            Assert.That(p.HeadX, Is.EqualTo(5 * Elite).Within(Tolerance));
        }

        [Test]
        public void ESC_F_Places_The_Head_In_Dot_Columns_From_The_Margin()
        {
            // p.121: at 12 cpi a dot column is 1/96 inch.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "F  27", "A");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 27 * 0.75).Within(Tolerance));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "F0100", Esc, "F0050"));
        }

        [Test]
        public void Backspace_Overprints_The_Character_Before()
        {
            // p.64: c BS | prints a cent sign.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, "c", 8, "|");
            Assert.That(Text(p, 1).X, Is.EqualTo(Text(p, 0).X).Within(Tolerance));
            Assert.Throws<NotSupportedException>(() => Feed(p, "a", 8, 13), "a control code after BS");
        }

        [Test]
        public void A_Full_Line_Prints_With_A_Carriage_Return_And_A6_Adds_A_Feed()
        {
            // p.63 and p.79: 96 characters at 12 cpi fill the 8-inch line.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, new string('x', 96));
            Assert.That(p.PageInProgress, Is.Not.Null, "the full line printed");
            Assert.That(p.HeadX, Is.EqualTo(0).Within(Tolerance));
            Assert.That(p.PaperPosition144, Is.EqualTo(0), "no line feed by default");
            Feed(p, Esc, "D ", Nul, new string('y', 96));
            Assert.That(p.PaperPosition144, Is.EqualTo(24), "switch A-6 adds one");
        }

        [Test]
        public void ESC_R_Repeats_A_Character()
        {
            // p.83-84.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "R  5-");
            Assert.That(Text(p, 0).Text, Is.EqualTo("-----"));
        }

        [Test]
        public void CTRL_X_Drops_The_Line_And_Its_Commands()
        {
            // p.85: the text and the unexecuted commands of the current line are cancelled.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, "AB", Esc, "X", Esc, "n", 0x18, "C", 13);
            PrinterPageItem run = Text(p, 0);
            Assert.That(run.Text, Is.EqualTo("C"));
            Assert.That(run.X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(run.Style, Is.EqualTo(PrinterTextStyle.None));
            Assert.That(p.DotsPerInch, Is.EqualTo(96));
        }

        [Test]
        public void ESC_c_Resets_The_Modes()
        {
            // p.87 and Table A-2 p.135.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "n", Esc, "L005", Esc, "(010.", Esc, "B", "A", Esc, "c");
            Assert.That(p.PageInProgress!.Items[0].Text, Is.EqualTo("A"), "the line before ESC c printed");
            Assert.That(p.DotsPerInch, Is.EqualTo(96));
            Assert.That(p.LeftMarginX, Is.EqualTo(0));
            Assert.That(p.LineSpacing144, Is.EqualTo(24));
            Feed(p, 9, "B");
            Assert.That(p.HeadX, Is.EqualTo(Elite).Within(Tolerance), "tabs cleared");
        }

        // ── Graphics ──

        [Test]
        public void ESC_G_Prints_Columns_Bit_0_At_The_Top()
        {
            // p.107-108: each byte one column of the top eight wires, bit 0 at the top; 72 dpi.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "n", Esc, "G0003", 0x01, 0x80, 0xFF, 13);
            PrinterPageItem image = Image(p, 0);
            Assert.That(image.DotColumns, Is.EqualTo(3));
            Assert.That(image.DotRows, Is.EqualTo(8));
            Assert.That(image.X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(image.Y, Is.EqualTo(0).Within(Tolerance));
            Assert.That(image.Width, Is.EqualTo(3.0).Within(Tolerance));
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(0, 1), Is.False);
            Assert.That(image.DotAt(1, 7), Is.True);
            Assert.That(image.DotAt(1, 6), Is.False);
            for (int r = 0; r < 8; r++)
            {
                Assert.That(image.DotAt(2, r), Is.True);
            }
        }

        [Test]
        public void ESC_S_Is_ESC_G_And_ESC_g_Counts_Groups_Of_Eight()
        {
            // Table 8-1 p.105.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "S0002", 0x01, 0x01, Esc, "g001", 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, "A", 13);
            Assert.That(Image(p, 0).DotColumns, Is.EqualTo(2));
            Assert.That(Image(p, 1).DotColumns, Is.EqualTo(8));
            Assert.That(Image(p, 1).X, Is.EqualTo(Left + 2 * 0.75).Within(Tolerance));
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 10 * 0.75).Within(Tolerance), "text goes on after the graphics");
        }

        [Test]
        public void ESC_V_Repeats_One_Column()
        {
            // p.119: ESC V nnnn K, K = 01001011.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "V   5K", 13);
            PrinterPageItem image = Image(p, 0);
            Assert.That(image.DotColumns, Is.EqualTo(5));
            for (int c = 0; c < 5; c++)
            {
                Assert.That(image.DotAt(c, 0) && image.DotAt(c, 1) && image.DotAt(c, 3) && image.DotAt(c, 6), Is.True);
                Assert.That(image.DotAt(c, 2) || image.DotAt(c, 4) || image.DotAt(c, 5) || image.DotAt(c, 7), Is.False);
            }
        }

        [TestCase('n', 72)]
        [TestCase('Q', 136)]
        [TestCase('p', 144)]
        [TestCase('P', 160)]
        public void Graphics_Dots_Are_As_Wide_As_The_Pitch_Says(char letter, int dotsPerInch)
        {
            // Table 8-2 p.106.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, letter.ToString(), Esc, "G0010", new string('\u0001', 10), 13);
            Assert.That(Image(p, 0).Width, Is.EqualTo(10 * 72.0 / dotsPerInch).Within(Tolerance));
        }

        [Test]
        public void Double_Width_Prints_Each_Graphics_Column_Twice()
        {
            // p.107.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, 0x0E, Esc, "G0002", 0x01, 0x02, 13);
            PrinterPageItem image = Image(p, 0);
            Assert.That(image.DotColumns, Is.EqualTo(4));
            Assert.That(image.DotAt(0, 0) && image.DotAt(1, 0) && image.DotAt(2, 1) && image.DotAt(3, 1), Is.True);
            Assert.That(image.DotAt(2, 0), Is.False);
        }

        [Test]
        public void A_Full_Graphics_Line_Ends_With_A_Carriage_Return()
        {
            // p.62: 576 dots at 72 dpi fill the line; one more fails loudly (Table 8-2).
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "n", Esc, "G0576", new string('ÿ', 576));
            Assert.That(p.PageInProgress, Is.Not.Null);
            Assert.That(p.HeadX, Is.EqualTo(0).Within(Tolerance));
            Feed(p, Esc, "G0577");
            Assert.Throws<NotSupportedException>(() => Feed(p, new string('ÿ', 577)));
        }

        [Test]
        public void Graphics_Read_All_Eight_Bits_While_Text_Drops_The_Eighth()
        {
            // p.85-86 and p.108.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, 0xC1, Esc, "G0001", 0x80, 13);
            Assert.That(Text(p, 0).Text, Is.EqualTo("A"));
            Assert.That(Image(p, 0).DotAt(0, 7), Is.True);
        }

        [Test]
        public void Proportional_Dot_Insert_ESC_1_To_6_Moves_The_Head()
        {
            // Table 4-6 p.49: ESC 3 inserts three dots in a proportional pitch, nothing elsewhere.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "3");
            Assert.That(p.HeadX, Is.EqualTo(0).Within(Tolerance));
            Feed(p, Esc, "P", Esc, "3");
            Assert.That(p.HeadX, Is.EqualTo(3 * 72.0 / 160).Within(Tolerance));
        }

        [Test]
        public void Bold_Graphics_Fail_Loudly()
        {
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "!", Esc, "G0001");
            Assert.Throws<NotSupportedException>(() => Feed(p, 0x01));
        }

        // ── Custom characters ──

        [Test]
        public void Custom_Character_Prints_Its_Own_Dots()
        {
            // The example of p.97-98: ESC - ESC I A E Z Z Z NUL NUL CTRL-D, five columns on the
            // top eight wires; Z = 01011010.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "-", Esc, "IAEZZZ", Nul, Nul, 4, Esc, "'", "A", Esc, "$", "A", 13);
            PrinterPageItem image = Image(p, 0);
            Assert.That(image.DotColumns, Is.EqualTo(5));
            Assert.That(image.DotRows, Is.EqualTo(9));
            Assert.That(image.DotAt(0, 1) && image.DotAt(0, 3) && image.DotAt(0, 4) && image.DotAt(0, 6), Is.True);
            Assert.That(image.DotAt(0, 0) || image.DotAt(0, 2) || image.DotAt(3, 1), Is.False);
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 5 * 0.75).Within(Tolerance), "ESC $ goes back to the normal font");
        }

        [Test]
        public void Custom_Character_On_The_Bottom_Wires_And_Through_ESC_Star()
        {
            // Width code a-p uses wires 2-9 (Table 7-2 p.97); ESC * fetches key + 128 (p.99).
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "I", 193, "a", 0x01, 4, Esc, "*", "A", 13);
            PrinterPageItem image = Image(p, 0);
            Assert.That(image.DotColumns, Is.EqualTo(1));
            Assert.That(image.DotAt(0, 1), Is.True);
            Assert.That(image.DotAt(0, 0), Is.False);
        }

        [Test]
        public void Custom_Width_Above_Eight_Needs_ESC_Plus()
        {
            // p.95-96.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "-", Esc, "IA");
            Assert.Throws<NotSupportedException>(() => Feed(p, "I"));
            ImageWriter2Printer wide = new ImageWriter2Printer();
            Feed(wide, Esc, "+", Esc, "IAP", new string('\u0001', 16), 4, Esc, "'A", 13);
            Assert.That(Image(wide, 0).DotColumns, Is.EqualTo(16));
        }

        // ── Select, handshake and what fails loudly ──

        [Test]
        public void CTRL_S_Deselects_Only_With_Switch_A5_And_CTRL_Q_Selects()
        {
            // p.87-88 and p.193.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, 0x13);
            Assert.That(p.OnLine, Is.True, "switch A-5 closed by default: no response");
            Feed(p, Esc, "Z", 0x10, Nul, 0x13);
            Assert.That(p.OnLine, Is.False);
            Assert.Throws<NotSupportedException>(() => Feed(p, "A"));
            Feed(p, 0x11);
            Assert.That(p.OnLine, Is.True);
        }

        [Test]
        public void PortPrinter_Is_Not_Ready_While_The_Model_Is_Deselected()
        {
            PortPrinter port = new PortPrinter("printer-port", "test", PrinterConnection.Serial, new ImageWriter2Printer());
            Assert.That(port.IsReady, Is.True);
            port.Receive(Esc);
            port.Receive((byte)'Z');
            port.Receive(0x10);
            port.Receive(Nul);
            port.Receive(0x13);
            Assert.That(port.IsReady, Is.False);
            port.Receive(0x11);
            Assert.That(port.IsReady, Is.True);
        }

        [TestCase(Esc, 'K', '1')]
        [TestCase(Esc, '?', -1)]
        [TestCase(Esc, 'k', -1)]
        [TestCase(0x07, -1, -1)]
        public void What_The_Manual_Leaves_Open_Fails_Loudly(int first, int second, int third)
        {
            ImageWriter2Printer p = new ImageWriter2Printer();
            Assert.Throws<NotSupportedException>(() =>
            {
                p.Receive((byte)first);
                if (second >= 0) p.Receive((byte)second);
                if (third >= 0) p.Receive((byte)third);
            });
        }

        [Test]
        public void Black_Ribbon_ESC_K_0_And_The_No_Effect_Commands_Are_Taken()
        {
            // Table 8-6 p.123; ESC > / < (p.64) and ESC O / o (p.74) change no dot on the page.
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "K0", Esc, ">", Esc, "<", Esc, "O", Esc, "o", Esc, "s5", Nul, "A");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void MouseText_Fails_Loudly()
        {
            // Appendix C p.157: not built in. High codes need the eighth bit (ESC Z NUL SPACE).
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, Esc, "&");
            Assert.Throws<NotSupportedException>(() => Feed(p, "A"));
            ImageWriter2Printer q = new ImageWriter2Printer();
            Feed(q, Esc, "Z", Nul, " ");
            Assert.Throws<NotSupportedException>(() => Feed(q, 0xC1));
        }

        // ── Jobs, text view and PDF ──

        [Test]
        public void The_Model_Is_A_Serial_Printer_In_The_Catalogue()
        {
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            PrinterModelInfo? info = catalogue.Find(ImageWriter2Printer.ModelId);
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Identity.Connections, Is.EqualTo(PrinterConnection.Serial));
            Assert.That(ListsModel(catalogue.ModelsFor(PrinterConnection.Serial)), Is.True);
            Assert.That(ListsModel(catalogue.ModelsFor(PrinterConnection.Parallel)), Is.False);
        }

        [Test]
        public void EndJob_Prints_The_Line_And_Finishes_The_Page()
        {
            ImageWriter2Printer p = new ImageWriter2Printer();
            List<PrinterPage> pages = Collect(p);
            bool done = false;
            p.JobDone += () => done = true;
            Feed(p, "HELLO");
            p.EndJob();
            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(pages[0].Items[0].Text, Is.EqualTo("HELLO"));
            Assert.That(done, Is.True);
        }

        [Test]
        public void Text_View_Has_One_Line_Per_Paper_Movement()
        {
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, "ONE", 13, 10, "TWO", 13, 10);
            Assert.That(p.GetText(), Is.EqualTo("ONE\nTWO\n"));
        }

        [Test]
        public void PDF_Of_A_Text_And_Graphics_Job_Has_The_Text_And_The_Image()
        {
            ImageWriter2Printer p = new ImageWriter2Printer();
            Feed(p, "IMAGEWRITER", 13, 10, Esc, "n", Esc, "G0008", new string('ÿ', 8), 13, 10);
            p.EndJob();
            string pdf = Encoding.ASCII.GetString(p.ToPdf());
            Assert.That(pdf, Does.StartWith("%PDF"));
            Assert.That(pdf, Does.Contain("(IMAGEWRITER) Tj"));
            Assert.That(pdf, Does.Contain("/Subtype /Image /Width 8 /Height 8"));
        }

        // ── Helpers ──

        // Sends strings (each character one byte) and numbers (one byte each) to the printer.
        private static void Feed(ImageWriter2Printer printer, params object[] parts)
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
        private static List<PrinterPage> Collect(ImageWriter2Printer printer)
        {
            List<PrinterPage> pages = new List<PrinterPage>();
            printer.PageDone += pages.Add;
            return pages;
        }

        // The page in progress after the line is printed by a CR (which leaves the paper alone).
        private static PrinterPage Page(ImageWriter2Printer printer)
        {
            printer.Receive(13);
            PrinterPage? page = printer.PageInProgress;
            Assert.That(page, Is.Not.Null);
            return page!;
        }

        // The item of a kind at a position among those items of the page in progress.
        private static PrinterPageItem Item(ImageWriter2Printer printer, PrinterPageItemKind kind, int index)
        {
            PrinterPage page = Page(printer);
            int seen = 0;
            for (int i = 0; i < page.Items.Count; i++)
            {
                if (page.Items[i].Kind != kind) continue;
                if (seen == index) return page.Items[i];
                seen++;
            }
            Assert.Fail("no " + kind + " " + index + " on the page");
            return page.Items[0];
        }

        private static PrinterPageItem Text(ImageWriter2Printer printer, int index)
        {
            return Item(printer, PrinterPageItemKind.Text, index);
        }

        private static PrinterPageItem Image(ImageWriter2Printer printer, int index)
        {
            return Item(printer, PrinterPageItemKind.BitImage, index);
        }

        private static bool ListsModel(List<PrinterModelInfo> models)
        {
            for (int i = 0; i < models.Count; i++)
            {
                if (models[i].Identity.Id == ImageWriter2Printer.ModelId) return true;
            }
            return false;
        }
    }
}
