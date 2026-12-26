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

// The files named win311-* are what Windows 3.11's own printer drivers sent to LPT1
// of our PC/AT (machine pcat486-cs4031), kept byte for byte by the parallel printer card's
// raw-file output. They came out of our own run, but the bytes were made by Microsoft's printer
// drivers and hold Windows' own picture and fonts, so they are not kept in the source code: the
// tests read them from <data folder>/TestData/Win311Printer and fail when one is not there.
// The run that made them is the [Explicit] test
// PcAtWin311PrintCaptureTests in the PC/AT package: Windows 3.11 installs the HP LaserJet
// Series II (HPPCL.DRV) and Epson FX-80 (EPSON9.DRV) drivers from its disk 6, and prints from
// Write and Paintbrush.
//
// Every expected number below is worked out from the printer manuals, not read back from the
// model. LaserJet: HP LaserJet series II Technical Reference Manual, 33440-90905; a dot is 1/300
// inch (p.2-4), 0.24 point; for a soft font character left of its reference point, HP's PCL
// Implementor's Guide 6.0 (1995), section 8.1 and its LaserJet II device notes.

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The print jobs Windows 3.11's printer drivers sent to LPT1 of our PC/AT, fed to the printer
    /// models: the page model and the PDF each job gives.
    /// </summary>
    [TestFixture]
    public sealed class Win311PrintCaptureTests
    {
        // ── Constants ──

        private const double Dot = 0.24;
        private const double Tolerance = 1e-6;

        /// <summary>
        /// The folder of the captured Windows 3.11 print jobs under <c>TestData</c> in the data
        /// folder (<c>&lt;data folder&gt;/TestData/Win311Printer</c>).
        /// </summary>
        private const string Win311PrinterArea = "Win311Printer";

        // ── HP LaserJet Series II (HPPCL.DRV) ──

        /// <summary>
        /// Paintbrush printing WINLOGO.BMP gives one US Letter page with the picture as one 300
        /// dpi raster image at the cursor the driver set.
        /// </summary>
        /// <remarks>
        /// <para>The job, read byte by byte: ESC E (reset, p.4-2); &amp;l0L (perforation skip off,
        /// p.5-14); &amp;l1H (paper from the tray, p.5-2); &amp;l2a4d1e42F (Letter p.5-3, 4 lines
        /// per inch p.5-17, top margin 1 line p.5-12, text length 42 lines p.5-13); &amp;l0o1E
        /// (portrait p.5-6, top margin 1 line); *t300R (300 dpi, p.11-4); *p150Y and *p144X (cursor
        /// in dots, p.6-4 to 6-10); *r1A (start raster at the cursor, p.11-5); 750 rows of *b#W
        /// (p.11-4 to 11-8), 105 to 126 bytes each; *rB (end raster, p.11-8); FF; ESC E. No other
        /// command.</para>
        /// <para>Changing the orientation sets the VMI to its default (p.5-6), 8/48 inch = 50 dots
        /// (p.5-16), so the top margin of 1 line is 50 dots, and *p150Y is 50 + 150 = 200 dots
        /// down: PCL's (0,0) is the left edge of the logical page at the top margin (p.2-3). The
        /// logical page starts 50 dots right of the paper edge in portrait (Figure 2-2 p.2-5), so
        /// *p144X is 194 dots in. The longest row is 126 bytes = 1008 dots.</para>
        /// </remarks>
        [Test]
        public void LaserJet_Paintbrush_Picture_Is_One_300_Dpi_Raster_Image()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = FeedAll(p, "win311-hppcl-laserjet2-paintbrush.pcl");

            Assert.That(pages.Count, Is.EqualTo(1));
            PrinterPage page = pages[0];
            Assert.That(page.Width, Is.EqualTo(2550 * Dot).Within(Tolerance), "US Letter, 8.5 inches (p.5-3)");
            Assert.That(page.Height, Is.EqualTo(3300 * Dot).Within(Tolerance), "US Letter, 11 inches (p.5-3)");
            Assert.That(page.Items.Count, Is.EqualTo(1));
            PrinterPageItem picture = page.Items[0];
            Assert.That(picture.Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
            Assert.That(picture.X, Is.EqualTo((50 + 144) * Dot).Within(Tolerance));
            Assert.That(picture.Y, Is.EqualTo((50 + 150) * Dot).Within(Tolerance));
            Assert.That(picture.DotColumns, Is.EqualTo(126 * 8));
            Assert.That(picture.Width, Is.EqualTo(1008 * Dot).Within(Tolerance), "one dot per bit at 300 dpi");
            Assert.That(picture.Height, Is.EqualTo(750 * Dot).Within(Tolerance), "750 rows, one dot each");
            Assert.That(p.IgnoredCommands, Is.Empty, "every command in the job is in the manual");

            string pdf = Encoding.Latin1.GetString(p.ToPdf());
            Assert.That(CountOf(pdf, "/Type /Page "), Is.EqualTo(1));
            Assert.That(pdf, Does.Contain("/MediaBox [0 0 612 792]"));
            Assert.That(pdf, Does.Contain("/Subtype /Image /Width 1008 /Height 750"));
        }

        /// <summary>
        /// The Write job prints whole: three US Letter pages with the downloaded TrueType
        /// characters as dots, the printer's own Courier and Line Printer lines as text, and the
        /// underlines as rules - including the five characters whose pattern starts left of
        /// their reference point.
        /// </summary>
        /// <remarks>
        /// <para>Commands in the job: the page set-up of the Paintbrush job above; *c#D font ID
        /// (p.9-4), )s64W font descriptor (Figure 10-2 p.10-4) and (#X select by ID (p.9-6) for
        /// nine TrueType fonts downloaded as bitmaps (font type 2, symbol set 309 = 9J, the
        /// typeface name in bytes 48-63); *c#E character code (p.10-21) and (s#W character
        /// downloads (p.10-15 to 10-25), 135 of them; *p#X and *p#Y cursor moves; *c#A,
        /// *c#B, *c100G and *c2P for every underline (p.11-12 to 11-19, a 100% shaded fill);
        /// (0N with (s3t0b0s12v10h0P for Courier 12 and (s0t0b0s8.5v16.66h0P for Line Printer
        /// (p.8-6 to 8-17); FF after each of the three pages; ESC E.</para>
        /// <para>Five characters have a left offset below zero: "w" (code 119) of the title font
        /// (-1), and "b", "j", "v", "y" of the Times New Roman 10 font (-1, -4, -1, -1). p.10-17
        /// gives the left offset a legal range of -4200 to 4200; HP's PCL Implementor's Guide 6.0,
        /// section 8.1, says the image may start before the reference point, and its LaserJet II
        /// device note discards a character only for an offset outside that range.</para>
        /// <para>Every expected number is counted from the job's bytes. The logical page starts
        /// 50 dots from the paper's left edge, and the top margin is 50 dots (see the Paintbrush
        /// job), so *p#X / *p#Y put the reference point at 50 + # dots. A soft font character's
        /// dots start "left offset" right of and "top offset" above it (Figure 10-6 p.10-19); a
        /// proportional character moves the cursor delta X / 4 dots (p.10-18). Characters printed
        /// in downloaded fonts, spaces included (each is a downloaded 1 x 1 character): 159 on
        /// page 1, 49 on page 2, 19 on page 3. Rules: 1 on page 1 (the underlined word), 12 on page
        /// 2 (the table).</para>
        /// </remarks>
        [Test]
        public void LaserJet_Write_Job_Prints_Three_Whole_Pages()
        {
            LaserJet2Printer p = new LaserJet2Printer();
            List<PrinterPage> pages = FeedAll(p, "win311-hppcl-laserjet2-write.pcl");

            Assert.That(pages.Count, Is.EqualTo(3), "one sheet per FF");
            for (int i = 0; i < pages.Count; i++)
            {
                Assert.That(pages[i].Width, Is.EqualTo(2550 * Dot).Within(Tolerance), "US Letter (p.5-3)");
                Assert.That(pages[i].Height, Is.EqualTo(3300 * Dot).Within(Tolerance));
            }
            Assert.That(CountKind(pages[0], PrinterPageItemKind.BitImage), Is.EqualTo(159));
            Assert.That(CountKind(pages[1], PrinterPageItemKind.BitImage), Is.EqualTo(49));
            Assert.That(CountKind(pages[2], PrinterPageItemKind.BitImage), Is.EqualTo(19));
            Assert.That(CountKind(pages[0], PrinterPageItemKind.FilledRectangle), Is.EqualTo(1));
            Assert.That(CountKind(pages[1], PrinterPageItemKind.FilledRectangle), Is.EqualTo(12));
            Assert.That(CountKind(pages[2], PrinterPageItemKind.FilledRectangle), Is.EqualTo(0));
            Assert.That(p.IgnoredCommands, Is.Empty, "every command in the job is in the manual");

            // Page 1, the title "Windows 3.11 print test" at *p315X *p321Y. "W": left offset 1,
            // top offset 67, 98 x 68 dots.
            PrinterPageItem w = NthOfKind(pages[0], PrinterPageItemKind.BitImage, 0);
            Assert.That(w.X, Is.EqualTo((50 + 315 + 1) * Dot).Within(Tolerance));
            Assert.That(w.Y, Is.EqualTo((50 + 321 - 67) * Dot).Within(Tolerance));
            Assert.That(w.DotColumns, Is.EqualTo(98));
            Assert.That(w.DotRows, Is.EqualTo(68));
            // "w", the sixth character: after W, i, n, d, o (delta X 400, 112, 224, 224, 200
            // quarter dots = 290 dots); left offset -1, top offset 45, 71 x 46 dots.
            PrinterPageItem small = NthOfKind(pages[0], PrinterPageItemKind.BitImage, 5);
            Assert.That(small.X, Is.EqualTo((50 + 315 + 290 - 1) * Dot).Within(Tolerance));
            Assert.That(small.Y, Is.EqualTo((50 + 321 - 45) * Dot).Within(Tolerance));
            Assert.That(small.DotColumns, Is.EqualTo(71));
            Assert.That(small.DotRows, Is.EqualTo(46));
            // The "j" of "jumps" in the Times New Roman 10 line at *p315X *p444Y: the 46
            // characters before it move 847 dots; left offset -4, top offset 29, 12 x 38 dots.
            // That line is the fourth soft font line: 23 + 19 + 4 + 2 + 6 + 2 + 10 + 1 = 67
            // characters come before it on the page, so "j" is item 67 + 46.
            PrinterPageItem j = NthOfKind(pages[0], PrinterPageItemKind.BitImage, 67 + 46);
            Assert.That(j.X, Is.EqualTo((50 + 315 + 847 - 4) * Dot).Within(Tolerance));
            Assert.That(j.Y, Is.EqualTo((50 + 444 - 29) * Dot).Within(Tolerance));
            Assert.That(j.DotColumns, Is.EqualTo(12));
            Assert.That(j.DotRows, Is.EqualTo(38));

            // The printer's own fonts: Courier at *p315X *p555Y, Line Printer at *p597Y, as text
            // runs with the baseline at the cursor.
            PrinterPageItem courier = NthOfKind(pages[0], PrinterPageItemKind.Text, 0);
            Assert.That(courier.Text, Does.StartWith("Courier"));
            Assert.That(courier.FontName, Does.Contain("Courier"));
            Assert.That(courier.X, Is.EqualTo((50 + 315) * Dot).Within(Tolerance));
            Assert.That(courier.Y, Is.EqualTo((50 + 555) * Dot).Within(Tolerance));
            string linePrinterText = TextOnBaseline(pages[0], (50 + 597) * Dot);
            Assert.That(linePrinterText, Does.StartWith("LinePrinter"));

            // Page 2: the table's first underline, *p315X *p275Y, 93 x 5 dots.
            PrinterPageItem rule = NthOfKind(pages[1], PrinterPageItemKind.FilledRectangle, 0);
            Assert.That(rule.X, Is.EqualTo((50 + 315) * Dot).Within(Tolerance));
            Assert.That(rule.Y, Is.EqualTo((50 + 275) * Dot).Within(Tolerance));
            Assert.That(rule.Width, Is.EqualTo(93 * Dot).Within(Tolerance));
            Assert.That(rule.Height, Is.EqualTo(5 * Dot).Within(Tolerance));

            // Page 3: "This is page three." at *p315X *p272Y; "T" has left offset 2, top offset
            // 33, 27 x 33 dots.
            PrinterPageItem t = NthOfKind(pages[2], PrinterPageItemKind.BitImage, 0);
            Assert.That(t.X, Is.EqualTo((50 + 315 + 2) * Dot).Within(Tolerance));
            Assert.That(t.Y, Is.EqualTo((50 + 272 - 33) * Dot).Within(Tolerance));
            Assert.That(t.DotColumns, Is.EqualTo(27));

            string pdf = Encoding.Latin1.GetString(p.ToPdf());
            Assert.That(CountOf(pdf, "/Type /Page "), Is.EqualTo(3));
            Assert.That(CountOf(pdf, "/MediaBox [0 0 612 792]"), Is.EqualTo(3));
        }

        // ── Epson FX-80 (EPSON9.DRV) ──

        /// <summary>
        /// Every job from Windows' FX-80 driver starts with ESC @, CR and then ESC t 1, which is not
        /// an FX-80 command, and the model stops there, loudly.
        /// </summary>
        /// <remarks>
        /// <para>Epson FX-80 Printer User's Manual, P8294014-0: the command list of Appendix D
        /// (p.277-278) has ESC @ (master reset) but no ESC t, and the manual does not say what the
        /// printer does with an escape letter it does not have (BUGS.md, FX-80 row, item 3).
        /// Neither do Epson's FX-80 Operation Manual (P8294010-3) nor the FX-80/100 User's Manual.
        /// EPSON9.DRV holds one start-of-job string, ESC @ CR ESC t 1 ESC 6 ESC R 0 ESC P, for
        /// all 36 printers it lists, from the MX-80 to the LX-850+, so the "Epson FX-80" entry
        /// gets the command of the later printers: on the FX-850 and LX-800, ESC t 1 selects the
        /// graphic character table (Epson ESC/P Reference Manual, 1997, p.C-79).</para>
        /// <para>After it, both jobs use: ESC 6 (codes 128-159 printable, p.258), ESC R 0
        /// (USA characters, p.278), ESC P (Elite off, Pica), ESC 2 (1/6 inch lines), ESC C 66
        /// (66-line form), and then lines of ESC L double-density graphics (p.278) separated by
        /// ESC J 23 and ESC J 1 (n/216 inch feeds, p.84-86), which print every second pass one 1/216 inch
        /// lower. The Write job prints its printer-font lines as text: ESC P with spaces before
        /// the words, SI and DC2 around the 17 cpi line, ESC W 1 and ESC W 0 around the 5 cpi
        /// line. Each page ends with FF.</para>
        /// </remarks>
        /// <param name="name">
        /// The captured job.
        /// </param>
        [TestCase("win311-epson9-fx80-write.prn")]
        [TestCase("win311-epson9-fx80-paintbrush.prn")]
        public void Epson_Job_Fails_Loudly_On_ESC_t(string name)
        {
            byte[] job = Capture(name);
            Assert.That(job[0], Is.EqualTo(0x1B));
            Assert.That(job[1], Is.EqualTo((byte)'@'));
            Assert.That(job[2], Is.EqualTo(0x0D), "CR");
            Assert.That(job[3], Is.EqualTo(0x1B));
            Assert.That(job[4], Is.EqualTo((byte)'t'));
            Assert.That(job[5], Is.EqualTo(1));

            EpsonFx80Printer p = new EpsonFx80Printer();
            int at = 0;
            NotSupportedException? error = Assert.Throws<NotSupportedException>(() =>
            {
                for (; at < job.Length; at++)
                {
                    p.Receive(job[at]);
                }
            });
            Assert.That(error!.Message, Does.Contain("ESC 0x74"));
            Assert.That(at, Is.EqualTo(4), "the model stops on the t");
        }

        // ── Epson FX-850 (the same EPSON9.DRV jobs) ──

        /// <summary>
        /// The FX-850 has ESC t (ESC/P Reference Manual p.C-79), so the same Epson jobs print all
        /// their pages, with every ESC L graphics row the job sends.
        /// </summary>
        /// <remarks>
        /// <para>The expected numbers are counted from the bytes of each job: the FF codes end the
        /// pages (Write 3, Paintbrush 1), and the ESC L commands between them, each one row of
        /// 120 dpi graphics with a non-zero column count (ESC/P p.C-186), are Write 30, 14 and 6
        /// and Paintbrush 47. Each ESC L is one bit-image item on the page. The Write job also
        /// prints its printer-font lines as text.</para>
        /// </remarks>
        /// <param name="name">
        /// The captured job.
        /// </param>
        /// <param name="rows">
        /// The ESC L rows on each page, in page order.
        /// </param>
        [TestCase("win311-epson9-fx80-write.prn", new[] { 30, 14, 6 })]
        [TestCase("win311-epson9-fx80-paintbrush.prn", new[] { 47 })]
        public void Epson_Job_Prints_All_Pages_On_The_FX_850(string name, int[] rows)
        {
            EpsonFx850Printer p = new EpsonFx850Printer();
            List<PrinterPage> pages = new List<PrinterPage>();
            p.PageDone += pages.Add;
            byte[] job = Capture(name);
            for (int i = 0; i < job.Length; i++)
            {
                p.Receive(job[i]);
            }
            p.EndJob();

            Assert.That(pages.Count, Is.EqualTo(rows.Length), "one page per FF");
            for (int i = 0; i < rows.Length; i++)
            {
                Assert.That(CountKind(pages[i], PrinterPageItemKind.BitImage), Is.EqualTo(rows[i]), "graphics rows on page " + (i + 1));
            }
            if (rows.Length == 3)
            {
                Assert.That(CountKind(pages[0], PrinterPageItemKind.Text), Is.GreaterThan(0), "Write prints its printer-font lines as text");
            }
        }

        // ── Helpers ──

        // Feeds a captured job to the LaserJet model, ends it, and returns its pages.
        private static List<PrinterPage> FeedAll(LaserJet2Printer printer, string name)
        {
            List<PrinterPage> pages = new List<PrinterPage>();
            printer.PageDone += pages.Add;
            byte[] job = Capture(name);
            for (int i = 0; i < job.Length; i++)
            {
                printer.Receive(job[i]);
            }
            printer.EndJob();
            return pages;
        }

        // How many items of one kind a page has.
        private static int CountKind(PrinterPage page, PrinterPageItemKind kind)
        {
            int count = 0;
            for (int i = 0; i < page.Items.Count; i++)
            {
                if (page.Items[i].Kind == kind)
                {
                    count++;
                }
            }
            return count;
        }

        // The index-th item of one kind on a page, in the order they were drawn.
        private static PrinterPageItem NthOfKind(PrinterPage page, PrinterPageItemKind kind, int index)
        {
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
            Assert.Fail("the page has only " + seen + " items of kind " + kind);
            return null!;
        }

        // The text runs on one baseline, joined in the order they were drawn.
        private static string TextOnBaseline(PrinterPage page, double baseline)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < page.Items.Count; i++)
            {
                PrinterPageItem item = page.Items[i];
                if (item.Kind == PrinterPageItemKind.Text && Math.Abs(item.Y - baseline) < Tolerance)
                {
                    text.Append(item.Text);
                }
            }
            return text.ToString();
        }

        // The bytes of a captured job, read from <data folder>/TestData/Win311Printer. A job that is
        // not installed there fails the test with a text that names the folder and the file.
        private static byte[] Capture(string name)
        {
            return RetroCore.Testing.TestDataFiles.Bytes(Win311PrinterArea, name);
        }

        // How many times part occurs in text.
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
