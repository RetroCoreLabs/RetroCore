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

// Every expected position below is worked out from the numbers in the HP LaserJet series II
// Technical Reference Manual (33440-90905), not read back from the model: a dot is 1/300 inch
// (p.2-4), a decipoint 1/720 inch, HMI in 1/120 inch (p.5-15), VMI in 1/48 inch (p.5-16). US
// Letter portrait (Figure 2-2 p.2-5): the logical page starts E = 50 dots from the left edge, the
// printable area runs from G = 60 to 3300 - 60 dots down. The factory top margin is 150 dots and
// the VMI 8/48 inch = 50 dots (Table 3-1 p.3-2), so the first line is 150 + 0.72 x 50 = 186 dots
// down (p.5-12). One dot is 0.24 point.

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers the HP LaserJet II printer model: one test per command, pages through the text
    /// length, the Ghostscript jobs, the sample files kept outside the repository, and the PDF of a
    /// mixed text, raster and rule job.
    /// </summary>
    [TestFixture]
    public sealed class LaserJet2PrinterTests
    {
        // ── Constants ──

        private const int Esc = 0x1B;
        private const double Dot = 0.24;
        private const double Left = 50 * Dot;
        private const int FirstLine = 186;
        private const double Tolerance = 1e-6;

        // ── Text and the default font ──

        [Test]
        public void Default_Text_Is_Courier_10_At_The_First_Line()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, "AB");
            PrinterPage page = Page(p);
            PrinterPageItem run = Text(p, 0);

            Assert.That(page.Width, Is.EqualTo(2550 * Dot).Within(Tolerance));
            Assert.That(page.Height, Is.EqualTo(3300 * Dot).Within(Tolerance));
            Assert.That(run.Text, Is.EqualTo("AB"));
            Assert.That(run.X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(run.Y, Is.EqualTo(FirstLine * Dot).Within(Tolerance));
            // 10 characters per inch = 30 dots = 7.2 points; the stand-in advance is 0.6 of the size.
            Assert.That(run.FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(30 * Dot).Within(Tolerance));
            Assert.That(run.FontName, Is.EqualTo("LaserJet II Courier 10"));
            Assert.That(run.Style, Is.EqualTo(PrinterTextStyle.None));
        }

        [Test]
        public void Spaces_Between_Words_Stay_In_One_Run()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, "All work");
            Assert.That(Text(p, 0).Text, Is.EqualTo("All work"));
            Assert.That(Count(p, PrinterPageItemKind.Text), Is.EqualTo(1));
        }

        // ── Job control ──

        [Test]
        public void ESC_E_Prints_The_Partial_Page_And_Restores_The_Defaults()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, Esc, "&l3X", Esc, "&k6H", "A", Esc, "E");

            Assert.That(pages.Count, Is.EqualTo(3));
            Assert.That(p.Copies, Is.EqualTo(1));
            Assert.That(p.Hmi, Is.EqualTo(360).Within(Tolerance));
            Assert.That(p.CursorY, Is.EqualTo(FirstLine * 12).Within(Tolerance));
        }

        [Test]
        public void Copies_Print_Each_Page_That_Many_Times()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, Esc, "&l2X", "A", 12);

            Assert.That(pages.Count, Is.EqualTo(2));
            Assert.That(pages[0].Number, Is.EqualTo(1));
            Assert.That(pages[1].Number, Is.EqualTo(2));
            Assert.That(pages[1].Items[0].Text, Is.EqualTo("A"));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "&l100X"));
        }

        // ── Page control ──

        [Test]
        public void Paper_Source_0_Ejects_The_Page()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, "A", Esc, "&l0H", "B");

            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(Text(p, 0).Text, Is.EqualTo("B"));
            Assert.That(Text(p, 0).Y, Is.EqualTo(FirstLine * Dot).Within(Tolerance));
        }

        [Test]
        public void Page_Size_A4_Changes_The_Sheet_And_The_Logical_Page()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&l26A", "A");
            PrinterPage page = Page(p);

            // Figure 2-2: A4 is 2480 x 3507 dots, logical page 2338 wide starting 50 dots in.
            Assert.That(page.Width, Is.EqualTo(2480 * Dot).Within(Tolerance));
            Assert.That(page.Height, Is.EqualTo(3507 * Dot).Within(Tolerance));
            Assert.That(p.LogicalWidthDots, Is.EqualTo(2338));
            Assert.That(p.PageSize, Is.EqualTo(26));
            Assert.That(Text(p, 0).X, Is.EqualTo(Left).Within(Tolerance));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "&l4A"));
        }

        [Test]
        public void Page_Length_In_Lines_Picks_The_Paper_From_Table_5_1()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&l84P");
            Assert.That(p.PageSize, Is.EqualTo(3));
            Assert.That(p.LogicalLengthDots, Is.EqualTo(4200));

            Feed(p, Esc, "&l6C", Esc, "&l84P");
            Assert.That(p.PageSize, Is.EqualTo(1));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "&l67P"));
        }

        [Test]
        public void Landscape_Turns_The_Sheet_And_Uses_Figure_2_3()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&l1O", "A");
            PrinterPage page = Page(p);

            Assert.That(page.Width, Is.EqualTo(3300 * Dot).Within(Tolerance));
            Assert.That(page.Height, Is.EqualTo(2550 * Dot).Within(Tolerance));
            Assert.That(p.LogicalWidthDots, Is.EqualTo(3180));
            Assert.That(Text(p, 0).X, Is.EqualTo(60 * Dot).Within(Tolerance));
            Assert.That(Text(p, 0).Y, Is.EqualTo(FirstLine * Dot).Within(Tolerance));
            // Text length: (8.5 - 0.5 - 0.5) inch at 6 lines per inch.
            Assert.That(p.TextLength, Is.EqualTo(45));
        }

        [Test]
        public void Left_Margin_Moves_The_Cursor_And_CR_Returns_To_It()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&a10L", "A", 13, "B");

            Assert.That(p.LeftMargin, Is.EqualTo(10 * 360).Within(Tolerance));
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 300 * Dot).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 300 * Dot).Within(Tolerance));
        }

        [Test]
        public void Right_Margin_Clips_Characters_When_Wrap_Is_Off()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&a1M", "ABC");

            // The right edge of column 1 is 2 columns in; C would cross it and is clipped.
            Assert.That(Text(p, 0).Text, Is.EqualTo("AB"));
            Assert.That(p.CursorX, Is.EqualTo(2 * 360).Within(Tolerance));
        }

        [Test]
        public void ESC_9_Clears_The_Margins()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&a5L", Esc, "&a20M", Esc, "9");
            Assert.That(p.LeftMargin, Is.EqualTo(0).Within(Tolerance));
            Assert.That(p.RightMargin, Is.EqualTo(2400 * 12).Within(Tolerance));
        }

        [Test]
        public void Top_Margin_Moves_The_First_Line_And_Resets_The_Text_Length()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&l5E", 12, "A");

            // 5 lines of 50 dots; first line 250 + 36 dots; text length (11 - 5/6 - 1/2) x 6.
            Assert.That(p.TopMargin, Is.EqualTo(250 * 12).Within(Tolerance));
            Assert.That(p.TextLength, Is.EqualTo(58));
            Assert.That(Text(p, 0).Y, Is.EqualTo(286 * Dot).Within(Tolerance));
        }

        [Test]
        public void Text_Length_Ends_The_Page_With_Perforation_Skip()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, Esc, "&l2F", "A\r\nB\r\nC");

            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(pages[0].Items[0].Y, Is.EqualTo(FirstLine * Dot).Within(Tolerance));
            Assert.That(pages[0].Items[1].Y, Is.EqualTo((FirstLine + 50) * Dot).Within(Tolerance));
            Assert.That(Text(p, 0).Text, Is.EqualTo("C"));
            Assert.That(Text(p, 0).Y, Is.EqualTo(FirstLine * Dot).Within(Tolerance));
        }

        [Test]
        public void Perforation_Skip_Off_Keeps_Printing_Below_The_Text_Area()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&l0L", Esc, "&l2F", "A\r\nB\r\nC");

            Assert.That(Text(p, 2).Y, Is.EqualTo((FirstLine + 100) * Dot).Within(Tolerance));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "&a65R", "\n\n"));
        }

        [Test]
        public void HMI_Sets_The_Character_Spacing()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&k6H", "AB");

            // 6/120 inch = 15 dots.
            Assert.That(p.Hmi, Is.EqualTo(180).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 15 * Dot).Within(Tolerance));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "&k841H"));
        }

        [Test]
        public void VMI_Sets_The_Line_Distance()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&l12C", "A\r\nB");

            // 12/48 inch = 75 dots.
            Assert.That(Text(p, 1).Y, Is.EqualTo((FirstLine + 75) * Dot).Within(Tolerance));
        }

        [Test]
        public void Lines_Per_Inch_Sets_The_VMI()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&l8D", "\nA");

            // 1/8 inch = 37.5 dots; 186 + 37.5 truncates to 223.
            Assert.That(p.Vmi, Is.EqualTo(450).Within(Tolerance));
            Assert.That(Text(p, 0).Y, Is.EqualTo(223 * Dot).Within(Tolerance));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "&l5D"));
        }

        // ── Cursor positioning ──

        [Test]
        public void Columns_Move_By_The_HMI()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&a10C", "A", Esc, "&a+2C", "B");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 300 * Dot).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 390 * Dot).Within(Tolerance));
        }

        [Test]
        public void Decipoints_Across()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&a720H", "A");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 300 * Dot).Within(Tolerance));
        }

        [Test]
        public void Dots_Across_Are_Held_To_The_Logical_Page()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "*p300X", "A", Esc, "*p-9999X");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 300 * Dot).Within(Tolerance));
            Assert.That(p.CursorX, Is.EqualTo(0).Within(Tolerance));
            Feed(p, Esc, "*p9999X");
            Assert.That(p.CursorX, Is.EqualTo(2400 * 12).Within(Tolerance));
        }

        [Test]
        public void Rows_Count_From_The_Top_Margin()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&a2R", "A");
            Assert.That(Text(p, 0).Y, Is.EqualTo((150 + 100) * Dot).Within(Tolerance));
        }

        [Test]
        public void Decipoints_Down_From_The_Top_Margin()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&a720V", "A");
            Assert.That(Text(p, 0).Y, Is.EqualTo((150 + 300) * Dot).Within(Tolerance));
        }

        [Test]
        public void Dots_Down_From_The_Top_Margin_And_Relative()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "*p100Y", "A", Esc, "*p+50Y", "B");
            Assert.That(Text(p, 0).Y, Is.EqualTo(250 * Dot).Within(Tolerance));
            Assert.That(Text(p, 1).Y, Is.EqualTo(300 * Dot).Within(Tolerance));
        }

        [Test]
        public void Half_Line_Feed_Moves_Half_The_VMI()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "=", "A");
            Assert.That(Text(p, 0).Y, Is.EqualTo((FirstLine + 25) * Dot).Within(Tolerance));
        }

        [Test]
        public void Carriage_Return_Goes_To_The_Left_Margin()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, "AB\rC");
            Assert.That(Text(p, 1).Text, Is.EqualTo("C"));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left).Within(Tolerance));
        }

        [Test]
        public void Backspace_Moves_Back_One_Column()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, "\bAB\bC");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 30 * Dot).Within(Tolerance));
            Feed(p, Esc, "&a5L", Esc, "*p0X");
            Assert.Throws<NotSupportedException>(() => Feed(p, "\b"));
        }

        [Test]
        public void Tab_Goes_To_Every_Eighth_Column()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, "\tA\tB");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 240 * Dot).Within(Tolerance));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + 480 * Dot).Within(Tolerance));
        }

        [Test]
        public void Form_Feed_Prints_The_Page_And_An_Empty_Page_Gives_No_Sheet()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, 12, 12, "A", 12, "B");

            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(Text(p, 0).Y, Is.EqualTo(FirstLine * Dot).Within(Tolerance));
            // The form feed keeps the cursor across (our reading of p.6-12).
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 30 * Dot).Within(Tolerance));
        }

        [Test]
        public void Line_Termination_Adds_LF_To_CR_And_CR_To_LF()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&k1G", "A\rB");
            Assert.That(Text(p, 1).X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(Text(p, 1).Y, Is.EqualTo((FirstLine + 50) * Dot).Within(Tolerance));

            LaserJet2Printer q = new LaserJet2Printer();
            Feed(q, Esc, "&k2G", "A\nB");
            Assert.That(Text(q, 1).X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(Text(q, 1).Y, Is.EqualTo((FirstLine + 50) * Dot).Within(Tolerance));
        }

        [Test]
        public void Push_And_Pop_The_Cursor()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "*p300x400Y", Esc, "&f0S", Esc, "*p0x0Y", Esc, "&f1S", "A");
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 300 * Dot).Within(Tolerance));
            Assert.That(Text(p, 0).Y, Is.EqualTo(550 * Dot).Within(Tolerance));
        }

        // ── Fonts ──

        [Test]
        public void Pitch_16_66_Selects_Line_Printer()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "(s16.66H", "AB");
            PrinterPageItem run = Text(p, 0);

            Assert.That(run.FontName, Is.EqualTo("LaserJet II Line Printer 16.66"));
            Assert.That(p.Hmi, Is.EqualTo(3600 / 16.66).Within(Tolerance));
            Assert.That(run.FontSize * PrinterPageDrawing.CourierAdvance, Is.EqualTo(72 / 16.66).Within(Tolerance));
        }

        [Test]
        public void Pitch_12_Takes_The_Next_Greater_Pitch()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "(s12H");
            Assert.That(p.ActiveFontName, Is.EqualTo("LaserJet II Line Printer 16.66"));
        }

        [Test]
        public void Bold_Stroke_Weight_Selects_Courier_Bold_Without_Changing_HMI()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&k6H", Esc, "(s3B", "A");

            Assert.That(Text(p, 0).FontName, Is.EqualTo("LaserJet II Courier Bold 10"));
            Assert.That(Text(p, 0).Style, Is.EqualTo(PrinterTextStyle.Bold));
            Assert.That(p.Hmi, Is.EqualTo(180).Within(Tolerance));
        }

        [Test]
        public void Proportional_Request_Falls_Back_To_Fixed_And_A_Big_Typeface_Is_Ignored()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "(s4148t3b0s20.0v1P");
            Assert.That(p.ActiveFontName, Is.EqualTo("LaserJet II Courier Bold 10"));
        }

        [Test]
        public void Default_Font_Command_Restores_Courier()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "(s3B", Esc, "(3@");
            Assert.That(p.ActiveFontName, Is.EqualTo("LaserJet II Courier 10"));
        }

        [Test]
        public void SO_And_SI_Switch_To_The_Secondary_Font_And_Back()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, ")s16.66H", 14, "A", 15, "B");

            Assert.That(Text(p, 0).FontName, Is.EqualTo("LaserJet II Line Printer 16.66"));
            Assert.That(Text(p, 1).FontName, Is.EqualTo("LaserJet II Courier 10"));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left + Math.Floor(3600 / 16.66 / 12) * Dot).Within(Tolerance));
        }

        [Test]
        public void ISO_Symbol_Sets_Change_The_Twelve_Codes_Of_Table_8_2()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "(0D", "[\\]", Esc, "(1F", "`");
            Assert.That(Text(p, 0).Text, Is.EqualTo("ÆØÅµ"));
        }

        [Test]
        public void Roman_8_Upper_Half_Prints_From_Table_A_3()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, 0xC5, 0xDE, 0xFE);
            Assert.That(Text(p, 0).Text, Is.EqualTo("éß±"));
        }

        [Test]
        public void A_Symbol_Set_No_Font_Has_Keeps_The_Previous_One()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "(9U", 0xC5);
            Assert.That(Text(p, 0).Text, Is.EqualTo("é"));
        }

        [Test]
        public void Undefined_Control_Codes_Fail_Loudly()
        {
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), 0x80));
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), 0x01));
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "(11U", "A"));
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "(10U", 0xC5));
        }

        [Test]
        public void Delete_In_Roman_8_Is_A_Control_Code_Space()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, "A", 0x7F, "B");
            Assert.That(Text(p, 0).Text, Is.EqualTo("A B"));
        }

        [Test]
        public void Transparent_Print_Data_Prints_Control_Codes_As_Spaces()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&p3X", Esc, "A", 13, "B");
            // ESC and CR have no character: each is a control code space, so B lands 3 columns in.
            Assert.That(Text(p, 0).Text, Is.EqualTo("A B"));
            Assert.That(Text(p, 0).X, Is.EqualTo(Left + 30 * Dot).Within(Tolerance));
        }

        [Test]
        public void Fixed_Underline_Is_3_Dots_Thick_5_Below_The_Baseline()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&d0D", "AB", Esc, "&d@", "C");
            PrinterPageItem line = Item(p, PrinterPageItemKind.FilledRectangle, 0);

            Assert.That(line.X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(line.Y, Is.EqualTo((FirstLine + 5) * Dot).Within(Tolerance));
            Assert.That(line.Width, Is.EqualTo(60 * Dot).Within(Tolerance));
            Assert.That(line.Height, Is.EqualTo(3 * Dot).Within(Tolerance));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "&d3D"));
        }

        // ── Soft fonts ──

        [Test]
        public void Soft_Font_Characters_Print_As_Their_Own_Dots()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            DownloadFont(p, 5, 0, 0);
            // An 'A' 10 dots wide, 2 high: left offset 2, top offset 20.
            DownloadChar(p, 'A', 0, 2, 20, 10, 2, 120, new byte[] { 0x80, 0x40, 0x00, 0xC0 });
            Feed(p, Esc, "(5X", "A");
            PrinterPageItem image = Item(p, PrinterPageItemKind.BitImage, 0);

            Assert.That(p.SoftFontCount, Is.EqualTo(1));
            Assert.That(image.X, Is.EqualTo(Left + 2 * Dot).Within(Tolerance));
            Assert.That(image.Y, Is.EqualTo((FirstLine - 20) * Dot).Within(Tolerance));
            Assert.That(image.DotColumns, Is.EqualTo(10));
            Assert.That(image.DotRows, Is.EqualTo(2));
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(9, 0), Is.True);
            Assert.That(image.DotAt(1, 0), Is.False);
            Assert.That(image.DotAt(8, 1), Is.True);
            Assert.That(image.DotAt(0, 1), Is.False);
            // Selection by ID sets HMI to the font's pitch: 120 quarter dots = 30 dots.
            Assert.That(p.CursorX, Is.EqualTo(30 * 12).Within(Tolerance));
        }

        [Test]
        public void Proportional_Soft_Font_Moves_By_Delta_X()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            DownloadFont(p, 7, 0, 1);
            DownloadChar(p, 'i', 0, 0, 10, 4, 1, 40, new byte[] { 0xF0 });
            Feed(p, Esc, "(7X", "ii");

            Assert.That(Item(p, PrinterPageItemKind.BitImage, 1).X, Is.EqualTo(Left + 10 * Dot).Within(Tolerance));
        }

        [Test]
        public void Soft_Font_Character_With_A_Negative_Left_Offset_Starts_Left_Of_The_Cursor()
        {
            // p.10-17: the left offset is the distance from the reference point to the pattern's
            // left side, legal from -4200 to 4200. PCL Implementor's Guide 6.0, section 8.1: the
            // image may start before the reference point (a negative side bearing), and the
            // LaserJet II discards a character only for a left offset outside -4200 to 4200.
            LaserJet2Printer p = new LaserJet2Printer();
            DownloadFont(p, 5, 0, 1);
            // A 'j' 12 dots wide, 1 high, 4 dots left of the reference point, as Windows 3.11's
            // HPPCL driver sends it; delta X 44 quarter dots = 11 dots.
            DownloadChar(p, 'j', 0, -4, 20, 12, 1, 44, new byte[] { 0x80, 0x10 });
            Feed(p, Esc, "(5X", Esc, "*p100X", "j");
            PrinterPageItem image = Item(p, PrinterPageItemKind.BitImage, 0);

            Assert.That(image.X, Is.EqualTo(Left + (100 - 4) * Dot).Within(Tolerance));
            Assert.That(image.Y, Is.EqualTo((FirstLine - 20) * Dot).Within(Tolerance));
            Assert.That(image.DotColumns, Is.EqualTo(12));
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(11, 0), Is.True);
            Assert.That(p.CursorX, Is.EqualTo((100 + 11) * 12).Within(Tolerance));
        }

        [Test]
        public void Soft_Font_Character_Left_Offset_Beyond_4200_Is_Discarded()
        {
            // p.10-17 and the Implementor's Guide's LaserJet II device note: a left offset outside
            // -4200 to 4200 discards the character; the font then has no 'k', which prints as a
            // space of one HMI (p.13-5): the font's pitch, 120 quarter dots = 30 dots.
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            DownloadFont(p, 5, 0, 1);
            DownloadChar(p, 'k', 0, -4201, 20, 8, 1, 40, new byte[] { 0xFF });
            Feed(p, Esc, "(5X", "k");
            Assert.That(p.CursorX, Is.EqualTo(30 * 12).Within(Tolerance));
            p.EndJob();

            Assert.That(pages, Is.Empty, "nothing was drawn, so no sheet is printed");
            Assert.That(p.SoftFontCount, Is.EqualTo(1));
        }

        [Test]
        public void Soft_Font_Character_Past_The_Right_Of_The_Cell_Fails_Loudly()
        {
            // p.10-17: a character that extends beyond the cell invalidates the download; where
            // the right side of the cell sits is still our reading, so this stays loud.
            LaserJet2Printer p = new LaserJet2Printer();
            DownloadFont(p, 5, 0, 1);
            Assert.Throws<NotSupportedException>(() => DownloadChar(p, 'm', 0, 25, 20, 8, 1, 40, new byte[] { 0xFF }));
        }

        [Test]
        public void Landscape_Soft_Font_Characters_Turn_With_The_Page()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&l1O");
            DownloadFont(p, 9, 1, 0);
            // 3 dots along the raster scan, 2 rows: left offset -1, top offset 5 (Figure 10-7).
            DownloadChar(p, 'L', 1, -1, 5, 3, 2, 120, new byte[] { 0xE0, 0x80 });
            Feed(p, Esc, "(9X", "L");
            PrinterPageItem image = Item(p, PrinterPageItemKind.BitImage, 0);

            // Across: from top - (height - 1) = 4 dots right of the cursor, 2 dots wide; down:
            // from left = -1 dot, 3 dots high.
            Assert.That(image.X, Is.EqualTo((60 + 4) * Dot).Within(Tolerance));
            Assert.That(image.Y, Is.EqualTo((FirstLine - 1) * Dot).Within(Tolerance));
            Assert.That(image.DotColumns, Is.EqualTo(2));
            Assert.That(image.DotRows, Is.EqualTo(3));
            // Data row 0 (all three dots) is the right column; data row 1 has only its first dot.
            Assert.That(image.DotAt(1, 0), Is.True);
            Assert.That(image.DotAt(1, 2), Is.True);
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(0, 1), Is.False);
        }

        [Test]
        public void Font_Control_Deletes_The_Soft_Font_And_Selects_Again()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            DownloadFont(p, 5, 0, 0);
            Feed(p, Esc, "(5X", Esc, "*c5d2F");

            Assert.That(p.SoftFontCount, Is.EqualTo(0));
            Assert.That(p.ActiveFontName, Is.EqualTo("LaserJet II Courier 10"));
        }

        [Test]
        public void ESC_E_Keeps_Permanent_Soft_Fonts_Only()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            DownloadFont(p, 1, 0, 0);
            DownloadFont(p, 2, 0, 0);
            Feed(p, Esc, "*c2d5F", Esc, "E");
            Assert.That(p.SoftFontCount, Is.EqualTo(1));
        }

        [Test]
        public void Character_Download_Without_A_Font_Fails_Loudly()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Assert.Throws<NotSupportedException>(() => DownloadChar(p, 'A', 0, 0, 10, 4, 1, 40, new byte[] { 0xF0 }));
        }

        // ── Raster graphics and rectangles ──

        [Test]
        public void Raster_Row_At_75_Dpi_Is_Four_Dots_Per_Bit()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "*p300x400Y", Esc, "*t75R", Esc, "*r1A", Esc, "*b2W", 0x80, 0x01, Esc, "*b1W", 0x80, Esc, "*rB");
            PrinterPageItem image = Item(p, PrinterPageItemKind.BitImage, 0);

            Assert.That(image.X, Is.EqualTo(Left + 300 * Dot).Within(Tolerance));
            Assert.That(image.Y, Is.EqualTo(550 * Dot).Within(Tolerance));
            Assert.That(image.DotColumns, Is.EqualTo(16));
            Assert.That(image.DotRows, Is.EqualTo(2));
            Assert.That(image.Width, Is.EqualTo(16 * 4 * Dot).Within(Tolerance));
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(15, 0), Is.True);
            Assert.That(image.DotAt(0, 1), Is.True);
            Assert.That(image.DotAt(15, 1), Is.False);
            // After each row the cursor is one raster row (4 dots) down at the raster margin.
            Assert.That(p.CursorY, Is.EqualTo((550 + 8) * 12).Within(Tolerance));
            Assert.That(p.CursorX, Is.EqualTo(300 * 12).Within(Tolerance));
        }

        [Test]
        public void Raster_Resolutions_100_150_300()
        {
            int[] resolution = { 100, 150, 300 };
            int[] scale = { 3, 2, 1 };
            for (int i = 0; i < resolution.Length; i++)
            {
                LaserJet2Printer p = new LaserJet2Printer();
                Feed(p, Esc, "*t" + resolution[i] + "R", Esc, "*r0A", Esc, "*b1W", 0xFF, Esc, "*rB");
                PrinterPageItem image = Item(p, PrinterPageItemKind.BitImage, 0);
                Assert.That(image.X, Is.EqualTo(Left).Within(Tolerance));
                Assert.That(image.Width, Is.EqualTo(8 * scale[i] * Dot).Within(Tolerance));
            }
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "*t200R"));
        }

        [Test]
        public void Raster_Row_Past_The_Logical_Page_Is_Clipped_In_Dots()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            // 2390 dots across, 75 dpi: the 4-dot bit straddles the right edge at 2400.
            Feed(p, Esc, "*p2390X", Esc, "*r1A", Esc, "*b1W", 0x60, Esc, "*rB");
            PrinterPageItem image = Item(p, PrinterPageItemKind.BitImage, 0);

            Assert.That(image.DotColumns, Is.EqualTo(10));
            Assert.That(image.DotRows, Is.EqualTo(4));
            Assert.That(image.DotAt(3, 0), Is.False);
            Assert.That(image.DotAt(4, 0), Is.True);
            Assert.That(image.DotAt(9, 3), Is.True);
        }

        [Test]
        public void Raster_Fails_Loudly_Where_The_Manual_Is_Silent()
        {
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "*b1W", 0xFF));
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "&l1O", Esc, "*r0A"));
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "*b2M"));
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "*p-150Y", Esc, "*r0A"));
        }

        [Test]
        public void Rule_Fills_The_Rectangle_At_The_Cursor()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "*p300x400Y", Esc, "*c300a150b0P", Esc, "*c720h360V", Esc, "*c0P");
            PrinterPageItem rule = Item(p, PrinterPageItemKind.FilledRectangle, 0);
            PrinterPageItem second = Item(p, PrinterPageItemKind.FilledRectangle, 1);

            Assert.That(rule.X, Is.EqualTo(Left + 300 * Dot).Within(Tolerance));
            Assert.That(rule.Y, Is.EqualTo(550 * Dot).Within(Tolerance));
            Assert.That(rule.Width, Is.EqualTo(300 * Dot).Within(Tolerance));
            Assert.That(rule.Height, Is.EqualTo(150 * Dot).Within(Tolerance));
            // Decipoints: 720 = 300 dots, 360 = 150 dots; the cursor did not move.
            Assert.That(second.X, Is.EqualTo(rule.X).Within(Tolerance));
            Assert.That(second.Width, Is.EqualTo(300 * Dot).Within(Tolerance));
            Assert.That(second.Height, Is.EqualTo(150 * Dot).Within(Tolerance));
        }

        [Test]
        public void Shaded_And_Pattern_Fills_Fail_Loudly()
        {
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "*p300x400Y", Esc, "*c10a10b25g2P"));
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "*p300x400Y", Esc, "*c10a10b99g2P"));
            Assert.Throws<NotSupportedException>(() => Feed(new LaserJet2Printer(), Esc, "*p300x400Y", Esc, "*c10a10b1g3P"));
        }

        [Test]
        public void Shaded_Fill_At_100_Percent_Is_A_Black_Rule()
        {
            // Figure 11-5 p.11-16 draws the 100% level solid black; p.11-18: the rectangle's top
            // left corner is the cursor, which does not move. The Windows 3.1 HPPCL driver sends
            // its underlines this way.
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "*p300x400Y", Esc, "*c237A", Esc, "*c4B", Esc, "*c100g2P");
            PrinterPageItem rule = Item(p, PrinterPageItemKind.FilledRectangle, 0);

            Assert.That(rule.X, Is.EqualTo(Left + 300 * Dot).Within(Tolerance));
            Assert.That(rule.Y, Is.EqualTo(550 * Dot).Within(Tolerance));
            Assert.That(rule.Width, Is.EqualTo(237 * Dot).Within(Tolerance));
            Assert.That(rule.Height, Is.EqualTo(4 * Dot).Within(Tolerance));
        }

        // ── Macros ──

        [Test]
        public void Macro_Definition_Stores_And_Execute_Runs_It()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&f1y0X", "AB", Esc, "&k6H", Esc, "&f1X");
            Assert.That(p.PageInProgress, Is.Null);
            Assert.That(p.MacroCount, Is.EqualTo(1));

            Feed(p, Esc, "&f1y2X");
            Assert.That(Text(p, 0).Text, Is.EqualTo("AB"));
            // Execute keeps the changes the macro made.
            Assert.That(p.Hmi, Is.EqualTo(180).Within(Tolerance));
        }

        [Test]
        public void Macro_Call_Restores_The_Environment()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&f2y0X", Esc, "&k6H", "A", Esc, "&f1X", Esc, "&f2y3X");
            Assert.That(Text(p, 0).Text, Is.EqualTo("A"));
            Assert.That(p.Hmi, Is.EqualTo(360).Within(Tolerance));
        }

        [Test]
        public void Overlay_Macro_Runs_On_Each_Page()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            Feed(p, Esc, "&f3y0X", Esc, "*p0x0Y", "O", Esc, "&f1X", Esc, "&f3y4X", "A", 12, "B", 12);

            Assert.That(pages.Count, Is.EqualTo(2));
            // The overlay environment has the default top margin of 150 dots.
            Assert.That(pages[0].Items[1].Text, Is.EqualTo("O"));
            Assert.That(pages[0].Items[1].Y, Is.EqualTo(150 * Dot).Within(Tolerance));
            Assert.That(pages[1].Items[1].Text, Is.EqualTo("O"));
        }

        [Test]
        public void Macro_Rules_Fail_Loudly()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&f4y0X", Esc, "E", Esc, "&f1X");
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "&f4y2X"));

            LaserJet2Printer q = new LaserJet2Printer();
            Feed(q, Esc, "&f5y0X", Esc, "&f5y2X", Esc, "&f1X");
            Assert.Throws<NotSupportedException>(() => Feed(q, Esc, "&f5y2X"));
        }

        [Test]
        public void Macro_Delete()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&f6y0X", "A", Esc, "&f1X", Esc, "&f6y8X");
            Assert.That(p.MacroCount, Is.EqualTo(0));
        }

        // ── Troubleshooting commands ──

        [Test]
        public void End_Of_Line_Wrap_Moves_The_81st_Character_To_The_Next_Line()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "&s0C", new string('x', 81));
            Assert.That(Text(p, 0).Text.Length, Is.EqualTo(80));
            Assert.That(Text(p, 1).X, Is.EqualTo(Left).Within(Tolerance));
            Assert.That(Text(p, 1).Y, Is.EqualTo((FirstLine + 50) * Dot).Within(Tolerance));
        }

        [Test]
        public void Display_Functions_Print_Escape_Sequences()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "Y", "A", Esc, "Z", "B");

            // ESC prints as a control code space, Z prints and ends the mode; B is then text.
            Assert.That(Text(p, 0).Text, Is.EqualTo("A ZB"));
        }

        [Test]
        public void Unknown_Commands_Are_Ignored_But_Unknown_Data_Commands_Fail()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, Esc, "*r0F", "A");
            Assert.That(p.IgnoredCommands, Does.Contain("*rF"));
            Assert.That(Text(p, 0).Text, Is.EqualTo("A"));
            Assert.Throws<NotSupportedException>(() => Feed(p, Esc, "*v2W"));
        }

        // ── Pages and jobs ──

        [Test]
        public void One_Hundred_And_Thirty_Lines_Make_Three_Pages_Of_60_60_10()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            for (int i = 1; i <= 130; i++)
            {
                Feed(p, "Line " + i + "\r\n");
            }
            p.EndJob();

            Assert.That(pages.Count, Is.EqualTo(3));
            Assert.That(pages[0].Items.Count, Is.EqualTo(60));
            Assert.That(pages[1].Items.Count, Is.EqualTo(60));
            Assert.That(pages[2].Items.Count, Is.EqualTo(10));
            Assert.That(pages[1].Items[0].Text, Is.EqualTo("Line 61"));
            Assert.That(pages[1].Items[0].Y, Is.EqualTo(FirstLine * Dot).Within(Tolerance));
            Assert.That(pages[0].Items[59].Y, Is.EqualTo((FirstLine + 59 * 50) * Dot).Within(Tolerance));
        }

        [Test]
        public void Ghostscript_Ljetplus_Job_Gives_Three_Pages_Of_150_Dpi_Raster()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            byte[] job = File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", "gs-ljetplus-3page.pcl"));
            for (int i = 0; i < job.Length; i++)
            {
                p.Receive(job[i]);
            }
            p.EndJob();

            Assert.That(pages.Count, Is.EqualTo(3));
            for (int i = 0; i < pages.Count; i++)
            {
                Assert.That(pages[i].Items.Count, Is.GreaterThan(0));
                for (int k = 0; k < pages[i].Items.Count; k++)
                {
                    PrinterPageItem item = pages[i].Items[k];
                    Assert.That(item.Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
                    // 150 dpi: every raster dot is 2 printer dots.
                    Assert.That(item.Width / item.DotColumns, Is.EqualTo(2 * Dot).Within(Tolerance));
                }
            }
            Assert.That(p.IgnoredCommands, Does.Contain("*bM"));
        }

        [Test]
        public void Ghostscript_Ljet2p_Job_Fails_Loudly_On_Compression_Mode_2()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            byte[] job = File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", "gs-ljet2p-3page.pcl"));
            NotSupportedException? error = Assert.Throws<NotSupportedException>(() =>
            {
                for (int i = 0; i < job.Length; i++)
                {
                    p.Receive(job[i]);
                }
            });
            Assert.That(error!.Message, Does.Contain("compression method 2"));
        }

        [Test]
        public void Mixed_Job_Reads_Back_From_The_PDF()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            Feed(p, "HELLO", Esc, "*p300x400Y", Esc, "*c300a150b0P", 12);
            Feed(p, Esc, "*p0x400Y", Esc, "*t300R", Esc, "*r0A", Esc, "*b1W", 0xA0, Esc, "*rB", "PAGE2");
            string pdf = Encoding.Latin1.GetString(p.ToPdf());

            Assert.That(pdf, Does.StartWith("%PDF-1.4"));
            Assert.That(CountOf(pdf, "/Type /Page "), Is.EqualTo(2));
            Assert.That(pdf, Does.Contain("/MediaBox [0 0 612 792]"));
            // Baseline 186 dots = 44.64 points from the top: 747.36 from the bottom.
            Assert.That(pdf, Does.Contain("12 747.36 Td (HELLO) Tj"));
            // Rule: 300 x 150 dots at (300, 550): bottom 792 - 132 - 36 = 624.
            Assert.That(pdf, Does.Contain("84 624 72 36 re f"));
            Assert.That(pdf, Does.Contain("/Subtype /Image /Width 8 /Height 1"));
            Assert.That(pdf, Does.Contain("(PAGE2) Tj"));
            Assert.That(pdf.TrimEnd(), Does.EndWith("%%EOF"));
        }

        [Test]
        public void Catalogue_Finds_The_LaserJet_II()
        {
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            PrinterModelInfo? info = catalogue.Find(LaserJet2Printer.ModelId);
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Identity.Name, Is.EqualTo("HP LaserJet II"));
            Assert.That(info.ModelType, Is.EqualTo(typeof(LaserJet2Printer)));
        }

        // ── Sample files kept outside the repository ──

        // The CJet samples are GPL version 2 and the cups test file has no licence stated, so they
        // are not in this MIT repository. These tests run only by name and fail when the files are
        // missing.
        private static readonly string s_samples = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RetroCore", "Machines", "Printers", "TestFiles", "PCL");

        [Test]
        [Explicit("Reads the CJet samples (GPL v2) from the media folder outside the repository.")]
        public void CJet_Legal_Sample_Prints_One_A4_Page_With_Four_Rules()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            FeedFile(p, Path.Combine(s_samples, "cjet", "legalp.pcl"));
            p.EndJob();

            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(pages[0].Width, Is.EqualTo(2480 * Dot).Within(Tolerance));
            int rules = 0;
            for (int i = 0; i < pages[0].Items.Count; i++)
            {
                if (pages[0].Items[i].Kind == PrinterPageItemKind.FilledRectangle) rules++;
            }
            Assert.That(rules, Is.EqualTo(4));
            Assert.That(pages[0].Items[0].Text, Is.EqualTo("CJet Test Page"));
            // A4, top margin 1 line at 4 lines per inch = 75 dots; *p736X *p116Y, then two
            // spaces of 30 dots before the text.
            Assert.That(pages[0].Items[0].X, Is.EqualTo((50 + 736 + 60) * Dot).Within(Tolerance));
            Assert.That(pages[0].Items[0].Y, Is.EqualTo((75 + 116) * Dot).Within(Tolerance));
        }

        [Test]
        [Explicit("Reads the CJet samples (GPL v2) from the media folder outside the repository.")]
        public void CJet_Eight_Bit_Samples_Fail_Loudly_At_Code_128()
        {
            string[] names = { "desktops", "latin1s", "legals", "mctexts", "roman8s", "vintls", "vmaths", "vuss" };
            for (int i = 0; i < names.Length; i++)
            {
                LaserJet2Printer p = new LaserJet2Printer();
                string file = Path.Combine(s_samples, "cjet", names[i] + ".pcl");
                NotSupportedException? error = Assert.Throws<NotSupportedException>(() => FeedFile(p, file), names[i]);
                Assert.That(error!.Message, Does.Contain("byte 128"), names[i]);
                Assert.That(Text(p, 0).Text, Is.EqualTo("CJet Test Page"), names[i]);
            }
        }

        [Test]
        [Explicit("Reads the cups test file (licence not checked) from the media folder outside the repository.")]
        public void Cups_Test_File_Prints_One_Page_Of_60_Lines()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = Collect(p);
            FeedFile(p, Path.Combine(s_samples, "cups", "testfile.pcl"));
            p.EndJob();

            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(pages[0].Items.Count, Is.EqualTo(60));
            Assert.That(pages[0].Items[0].Text, Does.StartWith("All work and no play"));
        }

        // ── Helpers ──

        // Sends strings and bytes to the printer.
        private static void Feed(LaserJet2Printer printer, params object[] parts)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] is string text)
                {
                    for (int k = 0; k < text.Length; k++)
                    {
                        printer.Receive((byte)text[k]);
                    }
                }
                else
                {
                    printer.Receive((byte)(int)parts[i]);
                }
            }
        }

        private static void FeedFile(LaserJet2Printer printer, string path)
        {
            Assert.That(File.Exists(path), Is.True, "Missing sample file " + path);
            byte[] job = File.ReadAllBytes(path);
            for (int i = 0; i < job.Length; i++)
            {
                printer.Receive(job[i]);
            }
        }

        // A font descriptor (Figure 10-2 p.10-4): Roman-8, 30 x 50 cell, baseline 35, pitch 120
        // quarter dots, 12 point, as in the manual's example (p.10-14).
        private static void DownloadFont(LaserJet2Printer printer, int id, int orientation, int spacing)
        {
            byte[] d = new byte[64];
            d[1] = 64;
            d[3] = 1;
            Word(d, 6, 35);
            Word(d, 8, 30);
            Word(d, 10, 50);
            d[12] = (byte)orientation;
            d[13] = (byte)spacing;
            Word(d, 14, 277);
            Word(d, 16, 120);
            Word(d, 18, 200);
            d[25] = 3;
            Feed(printer, Esc, "*c" + id + "D", Esc, ")s64W");
            for (int i = 0; i < d.Length; i++)
            {
                printer.Receive(d[i]);
            }
        }

        // A character descriptor and data (Figure 10-4 p.10-16).
        private static void DownloadChar(LaserJet2Printer printer, char code, int orientation, int left, int top, int width, int height, int deltaX, byte[] data)
        {
            byte[] d = new byte[16 + data.Length];
            d[0] = 4;
            d[2] = 14;
            d[3] = 1;
            d[4] = (byte)orientation;
            Word(d, 6, left);
            Word(d, 8, top);
            Word(d, 10, width);
            Word(d, 12, height);
            Word(d, 14, deltaX);
            Array.Copy(data, 0, d, 16, data.Length);
            Feed(printer, Esc, "*c" + (int)code + "E", Esc, "(s" + d.Length + "W");
            for (int i = 0; i < d.Length; i++)
            {
                printer.Receive(d[i]);
            }
        }

        private static void Word(byte[] d, int at, int value)
        {
            d[at] = (byte)(value >> 8);
            d[at + 1] = (byte)value;
        }

        private static List<PrinterPage> Collect(LaserJet2Printer printer)
        {
            List<PrinterPage> pages = new List<PrinterPage>();
            printer.PageDone += pages.Add;
            return pages;
        }

        private static PrinterPage Page(LaserJet2Printer printer)
        {
            PrinterPage? page = printer.PageInProgress;
            Assert.That(page, Is.Not.Null, "No page in progress.");
            return page!;
        }

        private static PrinterPageItem Text(LaserJet2Printer printer, int index)
        {
            return Item(printer, PrinterPageItemKind.Text, index);
        }

        private static PrinterPageItem Item(LaserJet2Printer printer, PrinterPageItemKind kind, int index)
        {
            PrinterPage page = Page(printer);
            int seen = 0;
            for (int i = 0; i < page.Items.Count; i++)
            {
                if (page.Items[i].Kind != kind)
                {
                    continue;
                }
                if (seen == index)
                {
                    return page.Items[i];
                }
                seen++;
            }
            Assert.Fail("No " + kind + " item " + index + " on the page.");
            return null!;
        }

        private static int Count(LaserJet2Printer printer, PrinterPageItemKind kind)
        {
            PrinterPage page = Page(printer);
            int n = 0;
            for (int i = 0; i < page.Items.Count; i++)
            {
                if (page.Items[i].Kind == kind) n++;
            }
            return n;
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
