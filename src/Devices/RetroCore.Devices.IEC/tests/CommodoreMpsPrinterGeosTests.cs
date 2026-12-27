//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Printing;
using RetroCore.Buses.IEC;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Prints through the MPS-803 the way the GEOS printer driver "MPS-803" does
    /// (<see cref="GeosMps803Driver"/>), over the serial bus, and checks the dots on the page.
    /// </summary>
    /// <remarks>
    /// Page numbers are those of the MPS-803 user's guide (see <c>CommodoreMpsPrinter.cs</c>).
    /// </remarks>
    [TestFixture]
    public sealed class CommodoreMpsPrinterGeosTests
    {
        // The dot rows of the test picture: 8 PrintBuffer calls of 8 rows.
        private const int PictureBands = 8;
        private const int PictureRows = PictureBands * 8;

        /// <summary>
        /// The C# port of the driver must send, for the test picture, exactly the data bytes the
        /// driver's own 6502 code sent for it.
        /// </summary>
        [Test]
        public void The_Port_Of_The_Geos_Driver_Sends_The_Bytes_The_Real_Driver_Sent()
        {
            RecordingBus bus = new RecordingBus();
            new GeosMps803Driver(bus).PrintPage(TestPicture, PictureBands);

            // Measured 2026-12-26: the 817 bytes of the file MPS-803 on the GEOS 128 system disk,
            // run in a 6502 interpreter (InitForPrint, StartPrint, 8 PrintBuffer calls with this
            // picture, StopPrint), sent 3616 data bytes with this SHA-256.
            Assert.That(bus.Bytes.Count, Is.EqualTo(3616));
            string hash = Convert.ToHexString(SHA256.HashData(bus.Bytes.ToArray())).ToLowerInvariant();
            Assert.That(hash, Is.EqualTo("61fdf9eb836611862f6ca7204eefe94cfecffd370739d6055d16b201ad7140da"));
            Assert.That(bus.Actions.ToString(), Does.StartWith("L4 SF7 U L4 S67 D U L4 S67 D"), "StartPrint: open channel 7, then one data byte");
            Assert.That(bus.Actions.ToString(), Does.EndWith("U L4 SE7 U "), "StopPrint: close channel 7");
            Assert.That(bus.Bytes[0], Is.EqualTo(0x9F), "the byte StartPrint sends");
        }

        /// <summary>
        /// The whole picture must be on the page dot for dot: 480 dots across at 1/60 inch, the
        /// 7-dot strips one under the other with no gap and no overlap (p.30 "continuous print
        /// lines", p.49 "72/7 lines/inch in bit image printing").
        /// </summary>
        [Test]
        public void A_Geos_Picture_Is_On_The_Page_Dot_For_Dot_With_The_Strips_Meeting()
        {
            List<PrinterPage> pages = PrintOverTheBus(TestPicture, PictureBands, out List<PrintJob> jobs);

            Assert.That(pages.Count, Is.EqualTo(1), "one GEOS page is one sheet");
            Assert.That(jobs.Count, Is.EqualTo(1), "the driver closes channel 7 at the end of the page");
            Assert.That(jobs[0].EndedBy, Is.EqualTo(PrintJobEnd.PortClosed));

            PrinterPage page = pages[0];
            Assert.That(page.DotsPerInchX, Is.EqualTo(60));
            Assert.That(page.DotsPerInchY, Is.EqualTo(72));
            bool[,] dots = PageDots(page, out int textItems);
            Assert.That(textItems, Is.EqualTo(0), "the driver's 9Fh, 0Dh and 0Fh print no character");

            int wrong = 0;
            string first = string.Empty;
            for (int y = 0; y < dots.GetLength(1); y++)
            {
                for (int x = 0; x < GeosMps803Driver.LineDots; x++)
                {
                    bool expected = y < PictureRows && TestPicture(x, y);
                    if (dots[x, y] != expected)
                    {
                        if (wrong == 0)
                        {
                            first = "dot " + x + "," + y + " is " + dots[x, y] + ", the picture has " + expected;
                        }
                        wrong++;
                    }
                }
            }
            Assert.That(wrong, Is.EqualTo(0), first);
        }

        /// <summary>
        /// Each line the driver sends becomes one strip of 7 dot rows whose top is 7/72 inch below
        /// the one before, also for a line with no ink and for the two lines of one PrintBuffer
        /// call (p.44: the line feed follows the print mode in effect, here bit image).
        /// </summary>
        [Test]
        public void Each_Geos_Line_Is_A_Strip_Seven_Seventy_Seconds_Of_An_Inch_Below_The_Last()
        {
            List<PrinterPage> pages = PrintOverTheBus(TestPicture, PictureBands, out _);

            // Rows 40 to 49 of the picture are blank, so the line of rows 42 to 48 has no strip.
            double[] expectedTops = { 0, 7, 14, 21, 28, 35, 49, 56, 63 };
            int[] expectedWidths = { 480, 480, 480, 200, 200, 200, 480, 480, 480 };
            IReadOnlyList<PrinterPageItem> items = pages[0].Items;
            Assert.That(items.Count, Is.EqualTo(expectedTops.Length));
            for (int i = 0; i < items.Count; i++)
            {
                Assert.That(items[i].Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
                Assert.That(items[i].DotRows, Is.EqualTo(7));
                Assert.That(items[i].Y, Is.EqualTo(expectedTops[i]), "top of strip " + i);
                Assert.That(items[i].X, Is.EqualTo(CommodoreMpsPrinter.LeftMargin));
                Assert.That(items[i].DotColumns, Is.EqualTo(expectedWidths[i]), "the driver leaves out blank cards at the right end");
            }
        }

        /// <summary>
        /// The driver ends a page with one line feed for every line left of its 113, sent in bit
        /// image mode: 113 feeds of 7/72 inch are 791/72 inch, which must be one Letter sheet and
        /// not run into a second one.
        /// </summary>
        [Test]
        public void The_Line_Feeds_That_End_A_Geos_Page_Fill_One_Sheet_And_Start_No_Second()
        {
            List<PrinterPage> pages = PrintOverTheBus(TestPicture, PictureBands, out _);
            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(GeosMps803Driver.LinesPerPage * CommodoreMpsPrinter.BitImageLineFeed, Is.EqualTo(791.0));
            Assert.That(pages[0].Height, Is.EqualTo(PrinterPage.LetterHeight));
        }

        /// <summary>
        /// Two GEOS pages one after the other: each is opened and closed on its own, and the second
        /// starts at the top of a new sheet with its picture at the same place.
        /// </summary>
        [Test]
        public void A_Second_Geos_Page_Starts_At_The_Top_Of_A_New_Sheet()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            IECPrinter printer = new IECPrinter(GeosMps803Driver.Device);
            bus.AddDevice(controller);
            bus.AddDevice(printer);
            List<PrinterPage> pages = new List<PrinterPage>();
            printer.Printer.PageDone += pages.Add;
            GeosMps803Driver driver = new GeosMps803Driver(new PrinterBus(new IecSerialController(bus, controller)));

            driver.PrintPage(TestPicture, PictureBands);
            driver.PrintPage(TestPicture, PictureBands);

            Assert.That(pages.Count, Is.EqualTo(2));
            Assert.That(pages[1].Items[0].Y, Is.EqualTo(0.0));
            Assert.That(pages[1].Items.Count, Is.EqualTo(pages[0].Items.Count));
        }

        /// <summary>
        /// A full-width pattern printed the GEOS way and sent to the PDF folder output the
        /// application uses: one PDF file with one Letter page, and each strip an image of 480 by 7
        /// dots drawn 576 by 7 points (480 dots at 1/60 inch, 7 dots at 1/72 inch).
        /// </summary>
        [Test]
        public void A_Full_Width_Geos_Pattern_Goes_To_The_Pdf_Folder_At_The_Right_Size()
        {
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-mps803-" + Guid.NewGuid().ToString("N"));
            try
            {
                IECBus bus = new IECBus();
                IecController controller = new IecController();
                IECPrinter printer = new IECPrinter(GeosMps803Driver.Device);
                bus.AddDevice(controller);
                bus.AddDevice(printer);
                PdfFolderPrintOutput output = new PdfFolderPrintOutput(folder);
                printer.Printer.AddOutput(output);
                GeosMps803Driver driver = new GeosMps803Driver(new PrinterBus(new IecSerialController(bus, controller)));

                // Two bands (16 rows) of a checker pattern that reaches the last dot of the line.
                driver.PrintPage(Checker, 2);

                Assert.That(output.LastFile, Is.Not.Null, "the close of channel 7 ends the job and writes the file");
                Assert.That(File.Exists(output.LastFile), Is.True);
                string pdf = Encoding.ASCII.GetString(File.ReadAllBytes(output.LastFile!));
                Assert.That(pdf, Does.StartWith("%PDF-1.4"));
                Assert.That(pdf, Does.Contain("/Count 1"), "one page");
                Assert.That(pdf, Does.Contain("/MediaBox [0 0 612 792]"), "US Letter");
                Assert.That(CountOf(pdf, "/Subtype /Image /Width 480 /Height 7 "), Is.EqualTo(3), "16 rows are 2 lines of 7 and the rest in a third");
                // Strip 0: 576 by 7 points, left edge 18 points in, bottom 7 points under the top
                // of the 792 point page; strip 1 exactly 7 points lower.
                Assert.That(pdf, Does.Contain("q 576 0 0 7 18 785 cm /Im0 Do Q"));
                Assert.That(pdf, Does.Contain("q 576 0 0 7 18 778 cm /Im1 Do Q"));
                Assert.That(pdf, Does.Contain("q 576 0 0 7 18 771 cm /Im2 Do Q"));
            }
            finally
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }

        /// <summary>
        /// The driver's PrintASCII (7A76h) opens the printer with secondary address 7 and turns
        /// ASCII into the printer's codes by flipping bit 5 of 41h to 7Ah: "Hello" goes out as
        /// 68h 45h 4Ch 4Ch 4Fh. In business mode 61h-7Ah are the capital letters and 41h-5Ah the
        /// small ones (p.52, code table "Business Mode").
        /// </summary>
        [Test]
        public void Text_The_Geos_Driver_Sends_In_Business_Mode_Keeps_Its_Capital_And_Small_Letters()
        {
            IECPrinter printer = new IECPrinter(GeosMps803Driver.Device);
            printer.SelectChannel(7);
            string text = "Hello";
            for (int i = 0; i < text.Length; i++)
            {
                byte b = (byte)text[i];
                if (b >= 0x41 && b < 0x7B)
                {
                    b ^= 0x20;   // 7A8Eh-7A96h
                }
                printer.AcceptByte(b);
            }
            printer.AcceptByte(0x0D);
            Assert.That(printer.Lines[0], Is.EqualTo("Hello"));
        }

        // ── Helpers ──

        /// <summary>
        /// The test picture: a pattern with no repeat along a row or a column, full width in rows
        /// 0-19 and 50-63, 200 dots wide in rows 20-39 and blank in rows 40-49. The same formula
        /// was used for the run of the real driver code.
        /// </summary>
        /// <param name="x">
        /// The dot column.
        /// </param>
        /// <param name="y">
        /// The dot row.
        /// </param>
        /// <returns>
        /// True for ink.
        /// </returns>
        public static bool TestPicture(int x, int y)
        {
            int limit = y < 20 ? 480 : y < 40 ? 200 : y < 50 ? 0 : 480;
            return x < limit && ((x * 7 + y * 13 + x * y) % 11) < 3;
        }

        private static bool Checker(int x, int y)
        {
            return ((x + y) & 1) == 0;
        }

        private static List<PrinterPage> PrintOverTheBus(GeosPicturePixel picture, int bands, out List<PrintJob> jobs)
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            IECPrinter printer = new IECPrinter(GeosMps803Driver.Device);
            bus.AddDevice(controller);
            bus.AddDevice(printer);
            List<PrinterPage> pages = new List<PrinterPage>();
            printer.Printer.PageDone += pages.Add;
            jobs = new List<PrintJob>();
            printer.Printer.AddOutput(new JobList(jobs));
            new GeosMps803Driver(new PrinterBus(new IecSerialController(bus, controller))).PrintPage(picture, bands);
            return pages;
        }

        /// <summary>
        /// Puts every bit image of a page on one grid of printer dots (1/60 inch across from the
        /// left margin, 1/72 inch down from the top of the sheet).
        /// </summary>
        /// <param name="page">
        /// The page.
        /// </param>
        /// <param name="textItems">
        /// The number of text runs on the page.
        /// </param>
        /// <returns>
        /// The dots, [column, row]; true is ink.
        /// </returns>
        internal static bool[,] PageDots(PrinterPage page, out int textItems)
        {
            int rows = (int)(page.Height / CommodoreMpsPrinter.DotHeight);
            bool[,] dots = new bool[CommodoreMpsPrinter.LineDots, rows];
            textItems = 0;
            IReadOnlyList<PrinterPageItem> items = page.Items;
            for (int i = 0; i < items.Count; i++)
            {
                PrinterPageItem item = items[i];
                if (item.Kind == PrinterPageItemKind.Text)
                {
                    textItems++;
                    continue;
                }
                double column = (item.X - CommodoreMpsPrinter.LeftMargin) / CommodoreMpsPrinter.DotWidth;
                double row = item.Y / CommodoreMpsPrinter.DotHeight;
                int column0 = (int)Math.Round(column);
                int row0 = (int)Math.Round(row);
                Assert.That(column, Is.EqualTo(column0).Within(1e-9), "a strip starts on a dot column");
                Assert.That(row, Is.EqualTo(row0).Within(1e-9), "a strip starts on a dot row");
                Assert.That(item.Width, Is.EqualTo(item.DotColumns * CommodoreMpsPrinter.DotWidth).Within(1e-9), "dots 1/60 inch apart");
                Assert.That(item.Height, Is.EqualTo(item.DotRows * CommodoreMpsPrinter.DotHeight).Within(1e-9), "dots 1/72 inch apart");
                for (int y = 0; y < item.DotRows; y++)
                {
                    for (int x = 0; x < item.DotColumns; x++)
                    {
                        if (item.DotAt(x, y))
                        {
                            Assert.That(dots[column0 + x, row0 + y], Is.False, "two strips print the same dot at " + (column0 + x) + "," + (row0 + y));
                            dots[column0 + x, row0 + y] = true;
                        }
                    }
                }
            }
            return dots;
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

        // Keeps the data bytes and a short text of the bus actions.
        private sealed class RecordingBus : IGeosDriverBus
        {
            public List<byte> Bytes { get; } = new List<byte>();

            public StringBuilder Actions { get; } = new StringBuilder();

            public void Listen(int device)
            {
                Actions.Append('L').Append(device).Append(' ');
            }

            public void Secondary(byte value)
            {
                Actions.Append('S').Append(value.ToString("X2")).Append(' ');
            }

            public void Data(byte value)
            {
                Bytes.Add(value);
                if (Actions[Actions.Length - 2] != 'D')
                {
                    Actions.Append("D ");
                }
            }

            public void Unlisten()
            {
                Actions.Append("U ");
            }
        }

        // Does the bus actions on a real serial bus with the printer on it.
        private sealed class PrinterBus : IGeosDriverBus
        {
            private readonly IecSerialController _master;

            public PrinterBus(IecSerialController master)
            {
                _master = master;
            }

            public void Listen(int device)
            {
                _master.Listen(device);
            }

            public void Secondary(byte value)
            {
                _master.SendCommand(value);
                _master.AtnRelease();
            }

            public void Data(byte value)
            {
                _master.SendData(value, false);
            }

            public void Unlisten()
            {
                _master.Unlisten();
            }
        }

        private sealed class JobList : IPrintOutput
        {
            private readonly List<PrintJob> _ended;

            public JobList(List<PrintJob> ended)
            {
                _ended = ended;
            }

            public string Description => "job list";

            public void JobStarted(PrintJob job)
            {
            }

            public void ByteReceived(byte value)
            {
            }

            public void PageDone(PrinterPage page)
            {
            }

            public void JobDone(PrintJob job)
            {
                _ended.Add(job);
            }
        }
    }
}
