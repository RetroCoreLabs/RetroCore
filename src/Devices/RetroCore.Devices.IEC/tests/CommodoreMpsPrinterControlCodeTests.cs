//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Printing;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// One test for each control code of the MPS-803 (user's guide p.26, Table 1) and for the
    /// automatic printing of a full line (p.42). Page numbers are the guide's own.
    /// </summary>
    [TestFixture]
    public sealed class CommodoreMpsPrinterControlCodeTests
    {
        private const double Dot = CommodoreMpsPrinter.DotWidth;
        private const double Left = CommodoreMpsPrinter.LeftMargin;

        // ── CHR$(14) / CHR$(15): enhance ──

        [Test]
        public void Enhance_On_Prints_Characters_Twelve_Dots_Wide_Until_Enhance_Off()
        {
            // p.27: after CHR$(14) characters are "7 dots high and 12 dots wide"; CHR$(15) is
            // standard character mode, 6 dots wide.
            PrinterPage page = Print(0x0E, 'A', 'B', 0x0F, 'C', 'D', 0x0D);

            Assert.That(Columns(page), Is.EqualTo(new[] { 0, 12, 24 }), "A at 0, B at 12, CD from 24");
            Assert.That(page.Items[0].Text, Is.EqualTo("A"));
            Assert.That(page.Items[1].Text, Is.EqualTo("B"));
            Assert.That(page.Items[2].Text, Is.EqualTo("CD"));
        }

        [Test]
        public void Enhance_On_And_Off_Are_Reported_By_The_Model()
        {
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            model.Receive(0x0E);
            Assert.That(model.DoubleWidthActive, Is.True);
            model.Receive(0x0F);
            Assert.That(model.DoubleWidthActive, Is.False);
        }

        [Test]
        public void Enhance_On_And_Enhance_Off_Both_End_Bit_Image_Mode_And_Give_A_Sixth_Inch_Line_Feed()
        {
            // p.27: "CHR$(14) and CHR$(15) cancel ... bit image graphic printing code [CHR$(8)].
            // And these control codes give a 1/6 inch line feed."
            byte[] codes = { 0x0E, 0x0F };
            for (int i = 0; i < codes.Length; i++)
            {
                CommodoreMpsPrinter model = new CommodoreMpsPrinter();
                model.Receive(0x08);
                Assert.That(model.BitImageActive, Is.True);
                model.Receive(codes[i]);
                Assert.That(model.BitImageActive, Is.False);
                PrinterPage page = Finish(model, 'A', 0x0D, 'B', 0x0D);
                Assert.That(page.Items[1].Y - page.Items[0].Y, Is.EqualTo(CommodoreMpsPrinter.TextLineFeed));
            }
        }

        // ── CHR$(18) / CHR$(146): reverse ──

        [Test]
        public void Reverse_On_Lasts_Until_Reverse_Off()
        {
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            model.Receive(0x12);
            Assert.That(model.ReverseActive, Is.True);
            model.Receive((byte)'A');
            Assert.That(model.ReverseActive, Is.True);
            model.Receive(0x92);
            Assert.That(model.ReverseActive, Is.False);
            Assert.That(model.GetText(), Is.EqualTo("A"), "the codes themselves print nothing");
        }

        [Test]
        public void Carriage_Return_Turns_Reverse_Off_And_Line_Feed_Does_Not()
        {
            // p.41: "A Carriage Return turns off REVERSE FIELD and quote mode." The guide says
            // this of the carriage return only.
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            model.Receive(0x12);
            model.Receive(0x0A);
            Assert.That(model.ReverseActive, Is.True);
            model.Receive(0x0D);
            Assert.That(model.ReverseActive, Is.False);
        }

        // ── CHR$(16): print position ──

        [Test]
        public void Print_Position_Moves_The_Head_To_A_Character_Column()
        {
            // p.36: "assigning a 2-digit number following the CHR$(16)"; the example puts
            // COMMODORE at "08" and PRINTER at "30" under a ruler of digits.
            PrinterPage page = Print(0x10, '0', '8', 'A', 'B', 0x10, '3', '0', 'C', 0x0D);

            Assert.That(Columns(page), Is.EqualTo(new[] { 8 * 6, 30 * 6 }));
            Assert.That(page.Items[0].Text, Is.EqualTo("AB"));
            Assert.That(page.Items[1].Text, Is.EqualTo("C"));
        }

        [Test]
        public void Print_Position_Counts_Standard_Characters_Also_With_Enhance_On()
        {
            // p.36-37, example 2: with enhance on, "08" and "30" still start under ruler digits
            // 8 and 30: "the two numbers ... are the print start position of your standard
            // characters".
            PrinterPage page = Print(0x0E, 0x10, '0', '8', 'A', 0x0D);
            Assert.That(Columns(page), Is.EqualTo(new[] { 8 * 6 }));
        }

        [Test]
        public void The_Two_Digits_Of_A_Print_Position_Are_Not_Printed()
        {
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            Feed(model, 0x10, '1', '2', 'X', 0x0D);
            Assert.That(model.Lines[0].Trim(), Is.EqualTo("X"));
        }

        // ── CHR$(27) CHR$(16): dot address ──

        [Test]
        public void Dot_Address_Moves_The_Head_To_A_Dot_Column()
        {
            // p.38: CHR$(27);CHR$(16);CHR$(nH);CHR$(nL), nH the higher 2 bits, nL the lower 8.
            PrinterPage page = Print(0x1B, 0x10, 0x00, 100, 'A', 0x1B, 0x10, 0x01, 0x2C, 'B', 0x0D);
            Assert.That(Columns(page), Is.EqualTo(new[] { 100, 300 }));
        }

        [Test]
        public void Dot_Address_On_Printed_Dots_Prints_Over_Them()
        {
            // p.38: "If a print start position is specified at a dot where other data is to be
            // printed overstrike takes place."
            PrinterPage page = Print('A', 'B', 0x1B, 0x10, 0x00, 0x03, 'C', 0x0D);
            Assert.That(Columns(page), Is.EqualTo(new[] { 0, 3 }));
            Assert.That(page.Items[0].Y, Is.EqualTo(page.Items[1].Y), "on the same line");
        }

        [Test]
        public void Dot_Address_In_Bit_Image_Mode_Places_The_Next_Column()
        {
            PrinterPage page = Print(0x08, 0x81, 0x1B, 0x10, 0x00, 50, 0xC0, 0x0D);
            Assert.That(page.Items.Count, Is.EqualTo(2));
            Assert.That(Columns(page), Is.EqualTo(new[] { 0, 50 }));
            Assert.That(page.Items[1].DotAt(0, 6), Is.True);
        }

        [Test]
        public void Dot_Address_Past_The_End_Of_The_Line_Prints_From_The_Start_Of_The_Next_Line()
        {
            // p.38: "When a number greater than 639 is specified, the dot is printed from the
            // beginning of the next line." (The line has 480 dots, p.42; what 480-639 do is not in
            // the guide, they are treated the same: our choice.)
            PrinterPage page = Print('A', 0x1B, 0x10, 0x02, 0x80, 'B', 0x0D);
            Assert.That(Columns(page), Is.EqualTo(new[] { 0, 0 }));
            Assert.That(page.Items[1].Y - page.Items[0].Y, Is.EqualTo(CommodoreMpsPrinter.TextLineFeed));
        }

        // ── CHR$(26): repeat ──

        [Test]
        public void Repeat_Prints_The_Next_Bit_Image_Column_N_Times()
        {
            // p.37: CHR$(8) ... CHR$(26);CHR$(n);CHR$(bit image data).
            PrinterPage page = Print(0x08, 0x1A, 5, 0x81, 0xC0, 0x0D);
            PrinterPageItem strip = page.Items[0];
            Assert.That(strip.DotColumns, Is.EqualTo(6));
            for (int x = 0; x < 5; x++)
            {
                Assert.That(strip.DotAt(x, 0), Is.True);
                Assert.That(strip.DotAt(x, 6), Is.False);
            }
            Assert.That(strip.DotAt(5, 0), Is.False);
            Assert.That(strip.DotAt(5, 6), Is.True);
        }

        [Test]
        public void A_Repeat_Count_Equal_To_A_Control_Code_Is_Still_A_Count()
        {
            // The byte after CHR$(26) is "a binary number (0 through 255)" (p.37), so 13 is a
            // count of 13, not a carriage return.
            PrinterPage page = Print(0x08, 0x1A, 13, 0xFF, 0x0D);
            Assert.That(page.Items.Count, Is.EqualTo(1));
            Assert.That(page.Items[0].DotColumns, Is.EqualTo(13));
        }

        // ── CHR$(34): quote mode ──

        [Test]
        public void After_An_Odd_Number_Of_Quotes_Control_Codes_Are_Printed_Not_Obeyed()
        {
            // p.51: "When an odd number of CHR$(34) is detected in a line, the control codes
            // $00-$1F and $80-$9F will be made visible by printing a reverse character for each
            // of these controls ... until an even number of quotes has been received or until end
            // of this line." p.46's listing shows HOME (13h) as a reverse S, CRSR DOWN (11h) as a
            // reverse Q and RVS ON (12h) as a reverse R: the code + 40h.
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            Feed(model, 0x22, 0x12, 0x0E, 0x22);
            Assert.That(model.QuoteModeActive, Is.False, "the second quote ends it");
            Assert.That(model.ReverseActive, Is.False, "12h was printed, not obeyed");
            Assert.That(model.DoubleWidthActive, Is.False, "0Eh was printed, not obeyed");
            Feed(model, 0x12, 0x0D);
            Assert.That(model.Lines[0], Is.EqualTo("\"RN\""), "after the closing quote 12h is obeyed again and prints nothing");
        }

        [Test]
        public void Carriage_Return_Ends_Quote_Mode()
        {
            // p.41: "A Carriage Return turns off REVERSE FIELD and quote mode."
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            Feed(model, 0x22);
            Assert.That(model.QuoteModeActive, Is.True);
            Feed(model, 0x0D);
            Assert.That(model.QuoteModeActive, Is.False);
            Assert.That(model.Lines.Count, Is.EqualTo(1), "the carriage return is obeyed in quote mode");
        }

        // ── CHR$(17) / CHR$(145): character set for the line ──

        [Test]
        public void Cursor_Down_And_Cursor_Up_Pick_The_Character_Set_Until_The_Carriage_Return()
        {
            // p.34: CHR$(17) business mode, CHR$(145) graphic mode; each "functions until" the
            // other "or carriage return is detected". 41h is "a" in business mode and "A" in
            // graphic mode (p.51-52).
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();   // secondary address 0: graphic mode
            Feed(model, 0x11, 0x41, 0x91, 0x41, 0x11, 0x41, 0x0D, 0x41, 0x0D);
            Assert.That(model.Lines, Is.EqualTo(new[] { "aAa", "A" }));
        }

        // ── CHR$(8): bit image ──

        [Test]
        public void Bit_Image_Mode_Stays_On_After_A_Carriage_Return()
        {
            // p.30: the program sends CHR$(8) once, then three rows of columns each ended by a
            // carriage return, and gets three rows of graphics, "continuous print lines".
            PrinterPage page = Print(0x08, 0x81, 0x0D, 0x82, 0x0D, 0x84, 0x0D);

            Assert.That(page.Items.Count, Is.EqualTo(3));
            for (int i = 0; i < 3; i++)
            {
                Assert.That(page.Items[i].Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
                Assert.That(page.Items[i].Y, Is.EqualTo(i * CommodoreMpsPrinter.BitImageLineFeed), "the rows meet");
                Assert.That(page.Items[i].DotAt(0, i), Is.True);
            }
        }

        [Test]
        public void The_Pdf_Shows_Bit_Image_Rows_Where_The_Page_Has_Them_So_They_Meet()
        {
            // The bytes GEOS's MPS-803 driver sent for the two strips of one line of text
            // (measured 2026-12-26 in Geos128_GeoWrite_PrintsTheDocument_OnTheMps803): CHR$(8),
            // the columns, a carriage return still in bit image mode, CHR$(15). The paper moves
            // 7/72 inch per strip (p.49), so in the PDF the second strip must start 7 points
            // under the first and both must be 7 points high: no white between them.
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            Feed(model, 0x08, 0xFF, 0xFF, 0x0D, 0x0F, 0x08, 0xFF, 0xFF, 0x0D, 0x0F);

            string pdf = System.Text.Encoding.ASCII.GetString(model.ToPdf());
            List<double> bottoms = new List<double>();
            List<double> heights = new List<double>();
            string[] lines = pdf.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                // An image is placed by "q <width> 0 0 <height> <left> <bottom> cm /ImN Do Q".
                string[] parts = lines[i].Split(' ');
                if (parts.Length == 11 && parts[0] == "q" && parts[7] == "cm")
                {
                    heights.Add(double.Parse(parts[4], System.Globalization.CultureInfo.InvariantCulture));
                    bottoms.Add(double.Parse(parts[6], System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            Assert.That(bottoms.Count, Is.EqualTo(2), "two strips in the PDF");
            Assert.That(heights[0], Is.EqualTo(CommodoreMpsPrinter.BitImageLineFeed), "a strip is 7 points high");
            Assert.That(bottoms[0] - bottoms[1], Is.EqualTo(CommodoreMpsPrinter.BitImageLineFeed).Within(0.001), "the second strip starts where the first ends");
        }

        [Test]
        public void Text_Not_Yet_Ended_By_A_Carriage_Return_Is_In_The_Pdf()
        {
            // The PDF is asked for at any moment; what stands on the line being printed is on it.
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            Feed(model, 0x41, 0x42, 0x0D, 0x43, 0x44);

            string pdf = System.Text.Encoding.ASCII.GetString(model.ToPdf());

            Assert.That(pdf, Does.Contain("(AB)"));
            Assert.That(pdf, Does.Contain("(CD)"));
        }

        [Test]
        public void A_Line_Feed_In_Bit_Image_Mode_Moves_The_Paper_Seven_Dots_Each_Time()
        {
            // p.44: line feeds follow the print mode in effect. The GEOS driver ends a page with
            // CHR$(8) and a run of CHR$(10) and counts each as one 7-dot line.
            PrinterPage page = Print(0x08, 0x81, 0x0A, 0x0A, 0x0A, 0x81, 0x0D);
            Assert.That(page.Items[1].Y - page.Items[0].Y, Is.EqualTo(3 * CommodoreMpsPrinter.BitImageLineFeed));
        }

        [Test]
        public void The_Line_Feed_Follows_The_Mode_In_Effect_When_The_Line_Is_Printed()
        {
            // p.44, the example: CHR$(15), text, CHR$(8), carriage return gives the bit image
            // line feed, so box characters on the next line touch.
            PrinterPage page = Print(0x0F, 'A', 0x08, 0x0D, 0x0F, 'B', 0x0D, 'C', 0x0D);
            Assert.That(page.Items[1].Y - page.Items[0].Y, Is.EqualTo(CommodoreMpsPrinter.BitImageLineFeed));
            Assert.That(page.Items[2].Y - page.Items[1].Y, Is.EqualTo(CommodoreMpsPrinter.TextLineFeed));
        }

        // ── Codes that print nothing ──

        [Test]
        public void The_Bytes_The_Geos_Driver_Sends_That_Are_No_Printer_Code_Print_Nothing()
        {
            // 9Fh (StartPrint) and 1Fh (SetNLQ). p.22: "The ASCII $00-$1F and $80-$9F are special
            // control characters, so this code table won't print these codes"; neither is in
            // Table 1 (p.26).
            PrinterPage page = Print(0x9F, 0x1F, 'A', 0x0D);
            Assert.That(page.Items.Count, Is.EqualTo(1));
            Assert.That(Columns(page), Is.EqualTo(new[] { 0 }), "the head did not move");
            Assert.That(page.Items[0].Text, Is.EqualTo("A"));
        }

        // ── Automatic printing ──

        [Test]
        public void The_Eighty_First_Character_Prints_The_Line_And_Starts_The_Next()
        {
            // p.42: 80 characters, 480 dots a line; "When the printer uses up more than 480 dots,
            // then it prints out the line".
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            for (int i = 0; i < 80; i++)
            {
                model.Receive((byte)'A');
            }
            Assert.That(model.Lines.Count, Is.EqualTo(0), "80 characters fit");
            model.Receive((byte)'B');
            Assert.That(model.Lines.Count, Is.EqualTo(1));
            Assert.That(model.Lines[0].Length, Is.EqualTo(80));
            PrinterPage page = Finish(model, 0x0D);

            Assert.That(page.Items.Count, Is.EqualTo(2));
            Assert.That(page.Items[1].Text, Is.EqualTo("B"));
            Assert.That(page.Items[1].X, Is.EqualTo(Left));
            Assert.That(page.Items[1].Y - page.Items[0].Y, Is.EqualTo(CommodoreMpsPrinter.TextLineFeed));
        }

        [Test]
        public void A_Full_Line_Followed_By_A_Carriage_Return_Moves_The_Paper_Once()
        {
            // Exactly 480 dots are not "more than 480 dots" (p.42): the carriage return prints
            // the line. The GEOS driver sends 480 columns and a carriage return for every line.
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            model.Receive(0x08);
            for (int i = 0; i < CommodoreMpsPrinter.LineDots; i++)
            {
                model.Receive(0x81);
            }
            PrinterPage page = Finish(model, 0x0D, 0x82, 0x0D);

            Assert.That(page.Items.Count, Is.EqualTo(2));
            Assert.That(page.Items[0].DotColumns, Is.EqualTo(480));
            Assert.That(page.Items[1].Y - page.Items[0].Y, Is.EqualTo(CommodoreMpsPrinter.BitImageLineFeed));
        }

        [Test]
        public void The_481st_Bit_Image_Column_Prints_The_Line_And_Starts_The_Next()
        {
            // p.42 again, in bit image mode; a repeat (p.37) that runs over the end is cut in two.
            PrinterPage page = Print(0x08, 0x1A, 0, 0x81, 0x1A, 0, 0x82, 0x0D);   // 256 + 256 columns

            Assert.That(page.Items.Count, Is.EqualTo(2));
            Assert.That(page.Items[0].DotColumns, Is.EqualTo(480));
            Assert.That(page.Items[0].DotAt(255, 0), Is.True);
            Assert.That(page.Items[0].DotAt(256, 1), Is.True);
            Assert.That(page.Items[1].DotColumns, Is.EqualTo(32));
            Assert.That(page.Items[1].X, Is.EqualTo(Left));
            Assert.That(page.Items[1].Y, Is.EqualTo(CommodoreMpsPrinter.BitImageLineFeed));
            Assert.That(page.Items[1].DotAt(31, 1), Is.True);
        }

        // ── Helpers ──

        // Feeds the bytes (characters as their codes), ends the job and returns the one page.
        private static PrinterPage Print(params int[] bytes)
        {
            return Finish(new CommodoreMpsPrinter(), bytes);
        }

        private static PrinterPage Finish(CommodoreMpsPrinter model, params int[] bytes)
        {
            List<PrinterPage> pages = new List<PrinterPage>();
            model.PageDone += pages.Add;
            Feed(model, bytes);
            model.EndJob();
            Assert.That(pages.Count, Is.EqualTo(1), "one page");
            return pages[0];
        }

        private static void Feed(CommodoreMpsPrinter model, params int[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                model.Receive((byte)bytes[i]);
            }
        }

        // The dot column each item of the page starts at.
        private static int[] Columns(PrinterPage page)
        {
            int[] columns = new int[page.Items.Count];
            for (int i = 0; i < columns.Length; i++)
            {
                double column = (page.Items[i].X - Left) / Dot;
                columns[i] = (int)System.Math.Round(column);
                Assert.That(column, Is.EqualTo(columns[i]).Within(1e-9), "an item starts on a dot column");
            }
            return columns;
        }
    }
}
