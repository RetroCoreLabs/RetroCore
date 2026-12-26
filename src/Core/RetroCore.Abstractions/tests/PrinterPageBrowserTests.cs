//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The shared parts of the drawn printer window: the pages a printer keeps and the change
    /// signal, copies of a page in progress, paging and zoom, the dots of a bit image as pixels,
    /// and the stand-in font note.
    /// </summary>
    [TestFixture]
    public sealed class PrinterPageBrowserTests
    {
        [Test]
        public void PortPrinter_KeepsFinishedPages_AndSignalsEachChangeOnThePaper()
        {
            PortPrinter printer = new PortPrinter("lpt", "LPT", PrinterConnection.Parallel, new TextPrinterCapture("t"), () => 0);
            int changes = 0;
            printer.PagesChanged += p => changes++;

            Feed(printer, "AB");
            Assert.That(changes, Is.EqualTo(0), "nothing is on the paper before the line feed");
            Feed(printer, "\n");
            Assert.That(changes, Is.EqualTo(1), "the line was placed on the page in progress");
            Assert.That(printer.SnapshotPageInProgress()!.Items.Count, Is.EqualTo(1));
            Feed(printer, "\r");
            Assert.That(changes, Is.EqualTo(1), "a byte that places nothing signals nothing");

            Feed(printer, "CD\f");
            Assert.That(printer.PageCount, Is.EqualTo(1));
            Assert.That(printer.SnapshotPageInProgress(), Is.Null);
            Assert.That(changes, Is.EqualTo(2), "the finished page");

            List<PrinterPage> pages = new List<PrinterPage>();
            printer.CopyPages(pages);
            Assert.That(pages.Count, Is.EqualTo(1));
            Assert.That(pages[0].Items.Count, Is.EqualTo(2));

            printer.Clear();
            Assert.That(printer.PageCount, Is.EqualTo(0));
            Assert.That(changes, Is.EqualTo(3), "clearing changes the paper too");
        }

        [Test]
        public void Snapshot_DoesNotChangeWhenTheModelAddsMore()
        {
            PrinterPage page = new PrinterPage(1, 100, 100, 0, 0);
            page.Add(PrinterPageItem.FilledRectangle(0, 0, 1, 1));
            PrinterPage copy = page.Snapshot();
            page.Add(PrinterPageItem.FilledRectangle(2, 2, 1, 1));

            Assert.That(copy.Items.Count, Is.EqualTo(1));
            Assert.That(copy.Revision, Is.EqualTo(1));
            Assert.That(page.Revision, Is.EqualTo(2));
            Assert.That(copy.Width, Is.EqualTo(100));
            Assert.That(copy.Number, Is.EqualTo(1));
        }

        [Test]
        public void Browser_FollowsNewPages_OnlyWhileTheLastPageIsShown()
        {
            PrinterPageBrowser browser = new PrinterPageBrowser();
            Assert.That(browser.PageLabel, Is.EqualTo("No pages printed"));
            Assert.That(browser.CurrentPage, Is.Null);

            List<PrinterPage> finished = new List<PrinterPage> { Page(1), Page(2) };
            browser.Update(finished, Page(3));
            Assert.That(browser.PageIndex, Is.EqualTo(2));
            Assert.That(browser.PageLabel, Is.EqualTo("Page 3 of 3 (still printing)"));

            finished.Add(Page(3));
            browser.Update(finished, null);
            Assert.That(browser.PageLabel, Is.EqualTo("Page 3 of 3"), "following: the finished page stays on screen");

            Assert.That(browser.Previous(), Is.True);
            finished.Add(Page(4));
            browser.Update(finished, null);
            Assert.That(browser.PageLabel, Is.EqualTo("Page 2 of 4"), "the user went back, so a new page does not move the view");
            Assert.That(browser.Next(), Is.True);
            Assert.That(browser.Next(), Is.True);
            Assert.That(browser.Next(), Is.False);
            Assert.That(browser.PageLabel, Is.EqualTo("Page 4 of 4"));

            browser.Update(new List<PrinterPage>(), null);
            Assert.That(browser.PageIndex, Is.EqualTo(-1), "after Clear there is no page");
        }

        [Test]
        public void Browser_ZoomStepsAndRealSize()
        {
            PrinterPageBrowser browser = new PrinterPageBrowser();
            Assert.That(browser.Zoom, Is.LessThan(1.0), "a whole sheet fits an ordinary window at the start");
            browser.ZoomToRealSize();
            Assert.That(browser.Zoom, Is.EqualTo(1.0));
            Assert.That(browser.ZoomLabel, Is.EqualTo("100 %"));
            while (browser.ZoomIn())
            {
            }
            Assert.That(browser.Zoom, Is.EqualTo(PrinterPageBrowser.ZoomSteps[PrinterPageBrowser.ZoomSteps.Count - 1]));
            while (browser.ZoomOut())
            {
            }
            Assert.That(browser.Zoom, Is.EqualTo(PrinterPageBrowser.ZoomSteps[0]));
            Assert.That(PrinterPageDrawing.PixelsPerPoint(1.0), Is.EqualTo(96.0 / 72.0));
        }

        [Test]
        public void FillBitImagePixels_PutsEachDotAtItsColumnAndRow()
        {
            // 10 columns, 2 rows: row 0 has dots 0 and 9, row 1 has dot 8 (second byte, bit 7).
            byte[] dots = { 0x80, 0x40, 0x00, 0x80 };
            PrinterPageItem image = PrinterPageItem.BitImage(0, 0, 10, 2, 1, 1, dots);
            uint[] pixels = new uint[20];
            PrinterPageDrawing.FillBitImagePixels(image, pixels, 1, 0);

            for (int i = 0; i < pixels.Length; i++)
            {
                bool expected = i == 0 || i == 9 || i == 18;
                Assert.That(pixels[i], Is.EqualTo(expected ? 1u : 0u), "pixel " + i);
            }
        }

        [Test]
        public void StandInNote_NamesTheFontsAskedFor_AndIsEmptyWithoutText()
        {
            PrinterPage page = new PrinterPage(1, 612, 792, 0, 0);
            page.Add(PrinterPageItem.FilledRectangle(0, 0, 10, 10));
            Assert.That(PrinterPageDrawing.StandInNote(page), Is.Empty);

            page.Add(PrinterPageItem.TextRun(0, 10, "a", "Epson Roman", 12, PrinterTextStyle.None));
            page.Add(PrinterPageItem.TextRun(0, 20, "b", "Epson Roman", 12, PrinterTextStyle.Bold));
            page.Add(PrinterPageItem.TextRun(0, 30, "c", "Courier", 12, PrinterTextStyle.None));
            string note = PrinterPageDrawing.StandInNote(page);
            Assert.That(note, Does.StartWith("Courier stand-in"));
            Assert.That(note, Does.EndWith("(asked for: Epson Roman, Courier)."));
        }

        [Test]
        public void Underline_IsTheSameRectangleThePdfDraws()
        {
            PrinterPageItem run = PrinterPageItem.TextRun(10, 100, "ABCD", "Courier", 10, PrinterTextStyle.Underline);
            Assert.That(PrinterPageDrawing.TryGetUnderline(run, out double x, out double top, out double width, out double height), Is.True);
            Assert.That(x, Is.EqualTo(10));
            Assert.That(top, Is.EqualTo(101.2).Within(1e-9));
            Assert.That(width, Is.EqualTo(24.0).Within(1e-9), "four Courier characters of 10 points are 24 points wide");
            Assert.That(height, Is.EqualTo(0.5).Within(1e-9));

            PrinterPage page = new PrinterPage(1, 200, 200, 0, 0);
            page.Add(run);
            string pdf = System.Text.Encoding.ASCII.GetString(PrinterPdf.Build(new List<PrinterPage> { page }));
            // The PDF counts from the bottom: 200 - 101.2 - 0.5 = 98.3.
            Assert.That(pdf, Does.Contain("10 98.3 24 0.5 re f"));
        }

        private static PrinterPage Page(int number) => new PrinterPage(number, 612, 792, 0, 0);

        private static void Feed(PortPrinter printer, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                printer.Receive((byte)text[i]);
            }
        }
    }
}
