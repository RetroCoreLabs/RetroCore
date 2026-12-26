//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

// Every expected value below is worked out from the Epson ESC/P Reference Manual (1997), not read
// back from the model: the 9-pin command pages (C-nn), the FX-850 column of the 9-pin Command
// Table (T-22 to T-35), the FX-850 Feature Summary (F-99) and the character tables (A-2). What the
// FX-850 shares with the FX-80 is covered by EpsonFx80PrinterTests; here are the differences.
// Pica is 10 characters per inch (p.C-101), so 7.2 points; column 0 at a quarter inch (18 points)
// and the baseline 7 dots below the top pin are the shared model's stated values.

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers the Epson FX-850 printer model: the commands it adds to the FX-80, the ones it does
    /// differently, and the ones it does not have.
    /// </summary>
    [TestFixture]
    public sealed class EpsonFx850PrinterTests
    {
        // ── Constants ──

        private const int Esc = 0x1B;
        private const double Left = EpsonFx850Printer.ColumnZeroX;
        private const double Pica = 72.0 / 10.0;
        private const double Tolerance = 1e-6;

        // ── The model ──

        [Test]
        public void The_Model_Is_In_The_Printer_Catalogue()
        {
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            PrinterModelInfo? info = catalogue.Find(EpsonFx850Printer.ModelId);
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Identity.Name, Is.EqualTo("Epson FX-850"));
            Assert.That(info.ModelType, Is.EqualTo(typeof(EpsonFx850Printer)));
        }

        [Test]
        public void Text_Asks_For_FX_850_Fonts()
        {
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, "AB");
            PrinterPageItem run = Text(p, 0);
            Assert.That(run.Text, Is.EqualTo("AB"));
            Assert.That(run.FontName, Is.EqualTo("FX-850 Pica"));
            Assert.That(run.X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void Twelve_Inch_Switch_Sets_The_Form_Length()
        {
            // Switch 2-1 ON: 12-inch page length (p.F-99).
            EpsonFx850Switches switches = new EpsonFx850Switches();
            switches.TwelveInchPage = true;
            EpsonFx850Printer p = new EpsonFx850Printer(switches);
            Assert.That(p.FormLength216, Is.EqualTo(12 * 216));
            Assert.That(new EpsonFx850Printer().FormLength216, Is.EqualTo(11 * 216));
        }

        [Test]
        public void IBM_Mode_Switch_Fails_Loudly()
        {
            EpsonFx850Switches switches = new EpsonFx850Switches();
            switches.IbmMode = true;
            NotSupportedException? error = Assert.Throws<NotSupportedException>(() => new EpsonFx850Printer(switches));
            Assert.That(error!.Message, Does.Contain("switch 1-4"));
        }

        // ── Character tables ──

        [Test]
        public void ESC_t_1_Selects_The_Graphic_Table()
        {
            // p.C-79: ESC t 1 selects the graphic character table; p.A-2: code 130 is e acute and
            // 196 a horizontal line; 160-255 print without ESC 6.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Assert.That(p.GraphicTable, Is.False);
            Feed(p, Esc, "t", 1);
            Assert.That(p.GraphicTable, Is.True);
            Feed(p, "A", 0xC4, 0xE1);
            PrinterPageItem run = Text(p, 0);
            Assert.That(run.Text, Is.EqualTo("A─ß"));
            Assert.That(run.Style, Is.EqualTo(PrinterTextStyle.None), "the graphic table is upright");
        }

        [Test]
        public void ESC_t_Takes_The_Character_Zero_And_One_Too()
        {
            // p.C-79: n = 0, 1, 48, 49.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "t1");
            Assert.That(p.GraphicTable, Is.True);
            Feed(p, Esc, "t0");
            Assert.That(p.GraphicTable, Is.False);
        }

        [Test]
        public void Graphics_Table_Switch_Selects_It_At_Power_Up_And_ESC_At()
        {
            // Switch 1-3 ON: graphics character table (p.F-99); ESC @ returns to the default
            // settings (p.C-199).
            EpsonFx850Switches switches = new EpsonFx850Switches();
            switches.GraphicCharacterTable = true;
            EpsonFx850Printer p = new EpsonFx850Printer(switches);
            Assert.That(p.GraphicTable, Is.True);
            Feed(p, Esc, "t", 0, Esc, "@");
            Assert.That(p.GraphicTable, Is.True);
        }

        [Test]
        public void Italic_Table_Prints_The_Upper_Half_In_Italic()
        {
            // p.A-2, Italic table: 160-255 are the italic versions of 32-127.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, 0xC1);
            PrinterPageItem run = Text(p, 0);
            Assert.That(run.Text, Is.EqualTo("A"));
            Assert.That(run.Style, Is.EqualTo(PrinterTextStyle.Italic));
        }

        [Test]
        public void ESC_6_Prints_128_To_159_From_The_Graphic_Table()
        {
            // p.C-152: ESC 6 makes 128-159 printable; p.A-2: 128 is C cedilla, 130 e acute.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "t", 1, Esc, "6", 0x80, 0x82);
            Assert.That(Text(p, 0).Text, Is.EqualTo("Çé"));
        }

        [Test]
        public void ESC_6_Has_No_Effect_With_The_Italic_Table()
        {
            // p.C-152: no effect with the italic table, so 138 stays a control code: the mirror
            // of LF, a 1/6 inch feed (p.C-28 default spacing).
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "6", "A", 0x8A);
            Assert.That(p.PaperPosition216, Is.EqualTo(36));
        }

        [Test]
        public void Codes_128_To_159_Are_Control_Codes_Without_ESC_6()
        {
            // p.C-152 / C-154: by default 128-159 are control codes, with either table.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "t", 1, "A", 0x8A);
            Assert.That(p.PaperPosition216, Is.EqualTo(36));
        }

        [Test]
        public void ESC_I_1_Prints_The_Listed_Low_Codes_Only()
        {
            // p.C-155: ESC I 1 makes 0-6, 16, 17, 21-23, 25, 26, 28-31 and 128-159 printable;
            // p.A-2: 3 is a heart, 17 a left triangle. 7 (BEL) stays a control code.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "t", 1, Esc, "I", 1, 3, 17, 7, 0x81);
            Assert.That(Text(p, 0).Text, Is.EqualTo("♥◄ü"));
        }

        [Test]
        public void ESC_I_Has_No_Effect_With_The_Italic_Table()
        {
            // p.C-155: no effect with the italic table; 13 stays CR... and 3 stays an undefined
            // control code that prints nothing.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "I", 1, "A", 3, "B");
            Assert.That(Text(p, 0).Text, Is.EqualTo("AB"));
        }

        [Test]
        public void Code_255_Is_A_Space_In_The_Graphic_Table()
        {
            // p.A-27: code 255 is SP in the width table; DEL is only 127 (p.C-203).
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "t", 1, "A", 0xFF, "B");
            Assert.That(Text(p, 0).Text, Is.EqualTo("A B"));
        }

        [Test]
        public void Code_255_Fails_Loudly_In_The_Italic_Table()
        {
            EpsonFx850Printer p = new EpsonFx850Printer();
            NotSupportedException? error = Assert.Throws<NotSupportedException>(() => p.Receive(0xFF));
            Assert.That(error!.Message, Does.StartWith("Epson FX-850:"));
        }

        [TestCase(9, "[$", "Æ¤")]
        [TestCase(10, "[@", "ÆÉ")]
        [TestCase(11, "@~", "áú")]
        [TestCase(12, "`@", "üá")]
        public void ESC_R_Selects_The_Later_International_Sets(int set, string sent, string printed)
        {
            // p.C-82: Norway, Denmark II, Spain II and Latin America.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "R", set, sent);
            Assert.That(p.InternationalSet, Is.EqualTo(set));
            Assert.That(Text(p, 0).Text, Is.EqualTo(printed));
        }

        [Test]
        public void ESC_R_13_Fails_Loudly()
        {
            // p.C-82: the 9-pin range is 0-12.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "R", 13));
        }

        // ── Print quality ──

        [Test]
        public void ESC_x_1_Prints_NLQ_And_ESC_k_Picks_The_Typeface()
        {
            // p.C-94: ESC x 1 NLQ; p.C-96: ESC k 1 Sans Serif.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "x", 1, "A", Esc, "k", 1, "B", Esc, "x", 0, "C");
            Assert.That(Text(p, 0).FontName, Is.EqualTo("FX-850 NLQ Roman Pica"));
            Assert.That(Text(p, 1).FontName, Is.EqualTo("FX-850 NLQ Sans Serif Pica"));
            Assert.That(Text(p, 2).FontName, Is.EqualTo("FX-850 Pica"));
        }

        [Test]
        public void NLQ_Overrides_Double_Strike_Until_Draft_Returns()
        {
            // p.R-51: NLQ overrides double-strike; double-strike resumes with draft printing.
            // A double-strike run is two passes, two text runs (FX-80 p.48).
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "G", Esc, "x", 1, "A", 13);
            Assert.That(CountKind(p.PageInProgress!, PrinterPageItemKind.Text), Is.EqualTo(1));
            Feed(p, Esc, "x", 0, "B", 13);
            Assert.That(CountKind(p.PageInProgress!, PrinterPageItemKind.Text), Is.EqualTo(3));
        }

        // ── Spacing and position ──

        [Test]
        public void ESC_SP_Adds_Space_After_Every_Character()
        {
            // p.C-109: n/120 inch more; 12/120 inch = 7.2 points.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, " ", 12, "AB");
            // Read before the CR of Text(), which returns the head to column 0.
            Assert.That(p.HeadX, Is.EqualTo(2 * (Pica + 7.2)).Within(Tolerance));
            Assert.That(Text(p, 0).Text, Is.EqualTo("A"));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + Pica + 7.2).Within(Tolerance));
        }

        [Test]
        public void ESC_SP_Space_Doubles_In_Double_Width()
        {
            // p.C-109: the extra space doubles during double-width mode.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, " ", 6, Esc, "W", 1, "AB");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 2 * Pica + 2 * 3.6).Within(Tolerance));
        }

        [Test]
        public void ESC_SP_With_A_Tab_Fails_Loudly()
        {
            EpsonFx850Printer p = new EpsonFx850Printer();
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, " ", 1, 9));
        }

        [Test]
        public void ESC_Dollar_Moves_To_An_Absolute_Position()
        {
            // p.C-32: (nH * 256 + nL) / 60 inch from the left margin; 120 / 60 = 2 inches.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, "A", Esc, "$", 120, 0, "B");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 144).Within(Tolerance));
        }

        [Test]
        public void ESC_Dollar_Right_Of_The_Right_Margin_Is_Ignored()
        {
            // p.C-32: ignored right of the right margin; 510 / 60 = 8.5 inches, past the 8-inch
            // line (p.F-99).
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "$", 254, 1, "A");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void ESC_Backslash_Moves_Right_From_The_Head()
        {
            // p.C-35: (nH * 256 + nL) / 120 inch from the current position; 120 / 120 = 1 inch.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, "A", Esc, "\\", 120, 0, "B");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + Pica + 72).Within(Tolerance));
        }

        [Test]
        public void ESC_Backslash_To_The_Left_Fails_Loudly()
        {
            EpsonFx850Printer p = new EpsonFx850Printer();
            Assert.Throws<NotSupportedException>(() => Feed(p, "AB", Esc, "\\", 0xFF, 0xFF));
        }

        // ── Graphics ──

        [Test]
        public void ESC_Question_Gives_ESC_L_Another_Density()
        {
            // p.C-182: ESC ? L 0 makes ESC L print in ESC * density 0, 60 dots per inch (p.C-179).
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "?", "L", 0, Esc, "L", 2, 0, 0x80, 0x80);
            PrinterPageItem image = Image(p, 0);
            Assert.That(image.Width, Is.EqualTo(2 * 72.0 / 60.0).Within(Tolerance));
        }

        [Test]
        public void ESC_Star_7_Is_144_Dots_Per_Inch()
        {
            // p.C-179: density 7, 144 dots per inch; the FX-850 has it (p.T-26/T-27).
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "*", 7, 3, 0, 1, 2, 3);
            Assert.That(Image(p, 0).Width, Is.EqualTo(3 * 72.0 / 144.0).Within(Tolerance));
        }

        [Test]
        public void ESC_At_Returns_ESC_L_To_Its_Density()
        {
            // p.C-182: ESC L is assigned density 1 by default; ESC @ restores the defaults (p.C-199).
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "?", "L", 0, Esc, "@", Esc, "L", 2, 0, 0x80, 0x80);
            Assert.That(Image(p, 0).Width, Is.EqualTo(2 * 72.0 / 120.0).Within(Tolerance));
        }

        // ── Commands that work differently from the FX-80 ──

        [Test]
        public void ESC_Exclamation_Also_Sets_Italic_And_Underline()
        {
            // p.C-120: bit 6 italic, bit 7 underline.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "!", 64 + 128, "A");
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Italic | PrinterTextStyle.Underline));
        }

        [Test]
        public void ESC_Percent_Takes_One_Argument()
        {
            // p.C-92: ESC % n; the FX-80's form had two bytes, so "A" would have been eaten.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "%", 0, "AB");
            Assert.That(Text(p, 0).Text, Is.EqualTo("AB"));
        }

        [Test]
        public void ESC_At_Keeps_The_User_Defined_Characters()
        {
            // p.C-199: ESC @ does not affect user-defined characters. ESC & NUL n m [a d1..d11]
            // (p.C-86) defines "A"; after ESC @, ESC % 1 prints it as dots.
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "&", 0, 65, 65, 0x8B, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            Feed(p, Esc, "@", Esc, "%", 1, "A");
            Assert.That(Image(p, 0).Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
        }

        [Test]
        public void Proportional_Text_Fails_Loudly()
        {
            // The 9-pin widths (p.A-26 to A-29) are not built in.
            EpsonFx850Printer p = new EpsonFx850Printer();
            NotSupportedException? error = Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "p", 1, "A"));
            Assert.That(error!.Message, Does.Contain("Proportional"));
        }

        // ── Commands the FX-850 does not have, or that are not modeled ──

        [TestCase("j")]
        [TestCase("i")]
        [TestCase("g")]
        [TestCase("m")]
        [TestCase("(")]
        public void Commands_Missing_From_The_FX_850_Column_Fail_Loudly(string letter)
        {
            // p.T-22 to T-35: blank in the FX-850 column.
            EpsonFx850Printer p = new EpsonFx850Printer();
            NotSupportedException? error = Assert.Throws<NotSupportedException>(() => Feed(p, Esc, letter));
            Assert.That(error!.Message, Does.Contain("FX-850 column"));
        }

        [Test]
        public void DC3_Fails_Loudly()
        {
            EpsonFx850Printer p = new EpsonFx850Printer();
            Assert.Throws<NotSupportedException>(() => p.Receive(0x13));
        }

        [Test]
        public void Justification_And_Double_Height_Fail_Loudly_But_Their_Off_Values_Pass()
        {
            EpsonFx850Printer p = new EpsonFx850Printer();
            Feed(p, Esc, "a", 0, Esc, "w", 0, Esc, 0x19, "0", "A");
            Assert.That(Text(p, 0).Text, Is.EqualTo("A"));
            Assert.Throws<NotSupportedException>(() => Feed(new EpsonFx850Printer(), Esc, "a", 1));
            Assert.Throws<NotSupportedException>(() => Feed(new EpsonFx850Printer(), Esc, "w", 1));
            Assert.Throws<NotSupportedException>(() => Feed(new EpsonFx850Printer(), Esc, 0x19, "R"));
        }

        // ── Helpers ──

        // Feeds strings (as ASCII bytes) and numbers (as single bytes).
        private static void Feed(EpsonFx850Printer printer, params object[] parts)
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

        // The page in progress after the buffer is printed by a CR (which leaves the line alone).
        private static PrinterPage Page(EpsonFx850Printer printer)
        {
            printer.Receive(13);
            PrinterPage? page = printer.PageInProgress;
            Assert.That(page, Is.Not.Null);
            return page!;
        }

        // The text run at a position among the text runs of the page in progress.
        private static PrinterPageItem Text(EpsonFx850Printer printer, int index)
        {
            return Nth(Page(printer), PrinterPageItemKind.Text, index);
        }

        // The bit image at a position among the bit images of the page in progress.
        private static PrinterPageItem Image(EpsonFx850Printer printer, int index)
        {
            return Nth(Page(printer), PrinterPageItemKind.BitImage, index);
        }

        // The index-th item of one kind.
        private static PrinterPageItem Nth(PrinterPage page, PrinterPageItemKind kind, int index)
        {
            int seen = 0;
            for (int i = 0; i < page.Items.Count; i++)
            {
                if (page.Items[i].Kind != kind) continue;
                if (seen == index) return page.Items[i];
                seen++;
            }
            Assert.Fail("no " + kind + " item " + index + " on the page");
            return page.Items[0];
        }

        // How many items of one kind a page has.
        private static int CountKind(PrinterPage page, PrinterPageItemKind kind)
        {
            int count = 0;
            for (int i = 0; i < page.Items.Count; i++)
            {
                if (page.Items[i].Kind == kind) count++;
            }
            return count;
        }
    }
}
