//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Covers the three printer layers: the page model of the plain text printer, the multi-page
    /// PDF, the numbered PDF folder output, the raw file output, how print jobs are split, and the
    /// printer port settings.
    /// </summary>
    [TestFixture]
    public sealed class PrinterLayersTests
    {
        // ── Page model ──

        [Test]
        public void TextModel_Places_Each_Line_On_The_Page_At_Its_Row()
        {
            TextPrinterCapture model = new TextPrinterCapture("t");
            List<PrinterPage> pages = new List<PrinterPage>();
            model.PageDone += pages.Add;
            Feed(model, "AB\r\nCD\f");

            Assert.That(pages.Count, Is.EqualTo(1));
            PrinterPage page = pages[0];
            Assert.That(page.Width, Is.EqualTo(PrinterPage.LetterWidth));
            Assert.That(page.Height, Is.EqualTo(PrinterPage.LetterHeight));
            Assert.That(page.Items.Count, Is.EqualTo(2));
            Assert.That(page.Items[0].Kind, Is.EqualTo(PrinterPageItemKind.Text));
            Assert.That(page.Items[0].Text, Is.EqualTo("AB"));
            Assert.That(page.Items[0].X, Is.EqualTo(TextPrinterCapture.LeftMargin));
            Assert.That(page.Items[0].Y, Is.EqualTo(TextPrinterCapture.Baseline));
            Assert.That(page.Items[1].Text, Is.EqualTo("CD"));
            Assert.That(page.Items[1].X, Is.EqualTo(TextPrinterCapture.LeftMargin), "every line starts at the left margin");
            Assert.That(page.Items[1].Y, Is.EqualTo(TextPrinterCapture.LineHeight + TextPrinterCapture.Baseline));
        }

        [Test]
        public void TextModel_Starts_A_New_Page_After_66_Lines_And_Form_Feed_Ends_The_Job()
        {
            TextPrinterCapture model = new TextPrinterCapture("t");
            List<PrinterPage> pages = new List<PrinterPage>();
            int jobs = 0;
            model.PageDone += pages.Add;
            model.JobDone += () => jobs++;
            for (int i = 0; i < TextPrinterCapture.LinesPerPage + 1; i++)
            {
                Feed(model, "L" + i + "\n");
            }
            Assert.That(pages.Count, Is.EqualTo(1), "page 1 is full after 66 lines");
            Assert.That(jobs, Is.EqualTo(0));
            Feed(model, "\f");

            Assert.That(pages.Count, Is.EqualTo(2));
            Assert.That(jobs, Is.EqualTo(1));
            Assert.That(pages[0].Number, Is.EqualTo(1));
            Assert.That(pages[1].Number, Is.EqualTo(2));
            Assert.That(pages[0].Items.Count, Is.EqualTo(TextPrinterCapture.LinesPerPage));
            Assert.That(pages[1].Items.Count, Is.EqualTo(1));
            Assert.That(pages[1].Items[0].Text, Is.EqualTo("L66"));
            Assert.That(model.GetText(), Does.StartWith("L0\nL1\n"), "the text view is unchanged");
        }

        [Test]
        public void PageItems_Keep_What_They_Were_Made_With()
        {
            byte[] dots = new byte[] { 0x80, 0x01 };
            PrinterPageItem image = PrinterPageItem.BitImage(10, 20, 16, 1, 1.2, 1.0, dots);
            Assert.That(image.Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
            Assert.That(image.DotColumns, Is.EqualTo(16));
            Assert.That(image.DotRows, Is.EqualTo(1));
            Assert.That(image.DotAt(0, 0), Is.True);
            Assert.That(image.DotAt(1, 0), Is.False);
            Assert.That(image.DotAt(15, 0), Is.True);
            Assert.That(image.Width, Is.EqualTo(16 * 1.2).Within(1e-9));

            PrinterPageItem box = PrinterPageItem.FilledRectangle(1, 2, 3, 4);
            Assert.That(box.Kind, Is.EqualTo(PrinterPageItemKind.FilledRectangle));
            Assert.That(box.Width, Is.EqualTo(3));
            Assert.That(box.Height, Is.EqualTo(4));
        }

        // ── Multi-page PDF ──

        [Test]
        public void Pdf_Of_Three_Pages_Reads_Back_With_Three_Pages_Of_The_Right_Size()
        {
            List<PrinterPage> pages = new List<PrinterPage>();
            PrinterPage a = new PrinterPage(1, PrinterPage.LetterWidth, PrinterPage.LetterHeight, 0, 0);
            a.Add(PrinterPageItem.TextRun(18, 9, "PAGE ONE (with brackets) \\ and slash", "Courier", 12, PrinterTextStyle.None));
            PrinterPage b = new PrinterPage(2, PrinterPage.A4Width, PrinterPage.A4Height, 0, 0);
            b.Add(PrinterPageItem.TextRun(18, 9, "BOLD", "Courier", 12, PrinterTextStyle.Bold | PrinterTextStyle.Underline));
            b.Add(PrinterPageItem.FilledRectangle(100, 100, 50, 10));
            PrinterPage c = new PrinterPage(3, PrinterPage.LetterWidth, PrinterPage.LetterHeight, 60, 72);
            c.Add(PrinterPageItem.BitImage(18, 30, 8, 2, 1.2, 1.0, new byte[] { 0xAA, 0x55 }));
            pages.Add(a);
            pages.Add(b);
            pages.Add(c);

            byte[] pdf = PrinterPdf.Build(pages);
            string text = Encoding.Latin1.GetString(pdf);

            Assert.That(text, Does.StartWith("%PDF-"));
            Assert.That(text.TrimEnd(), Does.EndWith("%%EOF"));
            CheckXref(text);
            Assert.That(Count(text, "/Type /Page "), Is.EqualTo(3), "three page objects");
            Assert.That(text, Does.Contain("/Count 3"));
            Assert.That(text, Does.Contain("/MediaBox [0 0 612 792]"));
            Assert.That(text, Does.Contain("/MediaBox [0 0 595.276 841.89]"));
            Assert.That(text, Does.Contain("(PAGE ONE \\(with brackets\\) \\\\ and slash)"));
            Assert.That(text, Does.Contain("/Subtype /Image"));
        }

        [Test]
        public void Pdf_Of_No_Pages_Is_Refused()
        {
            Assert.Throws<ArgumentException>(() => PrinterPdf.Build(new List<PrinterPage>()));
        }

        // ── PDF folder: numbered files ──

        [Test]
        public void FilePrefix_Keeps_Letters_And_Digits_And_Joins_The_Rest_With_A_Dash()
        {
            Assert.That(PdfFolderPrintOutput.FilePrefix("pcat486", "parallel1"), Is.EqualTo("pcat486-parallel1"));
            Assert.That(PdfFolderPrintOutput.FilePrefix("C 64", "iec4"), Is.EqualTo("C-64-iec4"));
            Assert.That(PdfFolderPrintOutput.FilePrefix("a/b\\c", ""), Is.EqualTo("a-b-c-printer"), "an empty printer name becomes printer");
        }

        [Test]
        public void NextNumber_Counts_On_After_The_Highest_Existing_File()
        {
            string folder = NewFolder();
            try
            {
                Assert.That(PdfFolderPrintOutput.NextNumber(folder, "m-p"), Is.EqualTo(1), "empty folder");
                File.WriteAllText(Path.Combine(folder, "m-p-0003.pdf"), "x");
                File.WriteAllText(Path.Combine(folder, "m-p-0010.pdf"), "x");
                File.WriteAllText(Path.Combine(folder, "m-p-abc.pdf"), "x");
                File.WriteAllText(Path.Combine(folder, "other-0099.pdf"), "x");
                File.WriteAllText(Path.Combine(folder, "m-p-0050.txt"), "x");
                Assert.That(PdfFolderPrintOutput.NextNumber(folder, "m-p"), Is.EqualTo(11));
                Assert.That(PdfFolderPrintOutput.NextNumber(Path.Combine(folder, "missing"), "m-p"), Is.EqualTo(1));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void PdfFolder_Writes_One_Numbered_File_Per_Job_After_The_Existing_Ones()
        {
            string folder = NewFolder();
            try
            {
                File.WriteAllText(Path.Combine(folder, "box-lpt-0007.pdf"), "old");
                PortPrinter printer = new PortPrinter("lpt", "Line printer", PrinterConnection.Parallel, new TextPrinterCapture("lpt"))
                {
                    MachineName = "box",
                };
                PdfFolderPrintOutput pdf = new PdfFolderPrintOutput(folder);
                printer.AddOutput(pdf);

                Feed(printer, "FIRST\r\n\f");
                Feed(printer, "SECOND\r\n\f");

                string first = Path.Combine(folder, "box-lpt-0008.pdf");
                string second = Path.Combine(folder, "box-lpt-0009.pdf");
                Assert.That(File.Exists(first), Is.True);
                Assert.That(File.Exists(second), Is.True);
                Assert.That(pdf.LastFile, Is.EqualTo(second));
                string text = Encoding.Latin1.GetString(File.ReadAllBytes(second));
                CheckXref(text);
                Assert.That(text, Does.Contain("(SECOND)"));
                Assert.That(text, Does.Not.Contain("(FIRST)"));
                Assert.That(Directory.GetFiles(folder).Length, Is.EqualTo(3));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // ── Raw file ──

        [Test]
        public void RawFile_Holds_Exactly_The_Bytes_Sent_Appended_Job_After_Job()
        {
            string folder = NewFolder();
            try
            {
                string path = Path.Combine(folder, "sub", "out.prn");
                PortPrinter printer = new PortPrinter("lpt", "Line printer", PrinterConnection.Parallel, new TextPrinterCapture("lpt"));
                printer.AddOutput(new RawFilePrintOutput(path));
                byte[] job1 = new byte[] { 0x1B, 0x40, 0x41, 0x00, 0xFF, 0x0D, 0x0A, 0x0C };
                byte[] job2 = new byte[] { 0x42, 0x0C };

                Feed(printer, job1);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(job1));
                Feed(printer, job2);

                byte[] both = new byte[job1.Length + job2.Length];
                Array.Copy(job1, both, job1.Length);
                Array.Copy(job2, 0, both, job1.Length, job2.Length);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(both));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void An_Output_That_Cannot_Write_Is_Reported_And_Printing_Goes_On()
        {
            string folder = NewFolder();
            try
            {
                // A file where the raw file's folder should be: the folder cannot be made.
                string blocker = Path.Combine(folder, "blocker");
                File.WriteAllText(blocker, "x");
                PortPrinter printer = new PortPrinter("lpt", "Line printer", PrinterConnection.Parallel, new TextPrinterCapture("lpt"));
                printer.AddOutput(new RawFilePrintOutput(Path.Combine(blocker, "out.prn")));
                string? problem = null;
                printer.OutputFailed += (p, text) => problem = text;

                Feed(printer, "OK\r\n\f");

                Assert.That(problem, Is.Not.Null);
                Assert.That(printer.OutputProblems.Count, Is.EqualTo(1));
                Assert.That(printer.Lines[0], Is.EqualTo("OK"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // ── Job splitting ──

        [Test]
        public void Job_Ends_On_Form_Feed()
        {
            PortPrinter printer = NewPrinter(out RecordingOutput rec, out _);
            Feed(printer, "A\nB\n\fC\n\f");
            Assert.That(rec.Ended.Count, Is.EqualTo(2));
            Assert.That(rec.Ended[0].EndedBy, Is.EqualTo(PrintJobEnd.PrinterModel));
            Assert.That(rec.Ended[0].ByteCount, Is.EqualTo(5));
            Assert.That(rec.Ended[0].PageCount, Is.EqualTo(1));
            Assert.That(rec.Ended[1].Number, Is.EqualTo(2));
            Assert.That(printer.CurrentJob, Is.Null);
        }

        [Test]
        public void Job_Ends_When_The_Port_Is_Closed()
        {
            PortPrinter printer = NewPrinter(out RecordingOutput rec, out _);
            Feed(printer, "A\nB");
            Assert.That(rec.Ended.Count, Is.EqualTo(0));
            printer.PortClosed();
            Assert.That(rec.Ended.Count, Is.EqualTo(1));
            Assert.That(rec.Ended[0].EndedBy, Is.EqualTo(PrintJobEnd.PortClosed));
            Assert.That(rec.Pages, Is.EqualTo(1), "the unfinished page is printed");
            printer.PortClosed();
            Assert.That(rec.Ended.Count, Is.EqualTo(1), "closing with no job does nothing");
        }

        [Test]
        public void Job_Ends_After_The_Idle_Time_And_Not_Before()
        {
            PortPrinter printer = NewPrinter(out RecordingOutput rec, out FakeClock clock);
            Feed(printer, "A\n");
            clock.Now += PortPrinter.DefaultIdleMilliseconds - 1;
            Assert.That(printer.CheckIdle(), Is.False);
            Assert.That(rec.Ended.Count, Is.EqualTo(0));
            clock.Now += 1;
            Assert.That(printer.CheckIdle(), Is.True);
            Assert.That(rec.Ended.Count, Is.EqualTo(1));
            Assert.That(rec.Ended[0].EndedBy, Is.EqualTo(PrintJobEnd.IdleTime));
        }

        [Test]
        public void A_Byte_After_The_Idle_Time_Starts_A_New_Job_Even_Without_A_Poll()
        {
            PortPrinter printer = NewPrinter(out RecordingOutput rec, out FakeClock clock);
            Feed(printer, "A\n");
            clock.Now += PortPrinter.DefaultIdleMilliseconds;
            Feed(printer, "B\n");
            Assert.That(rec.Ended.Count, Is.EqualTo(1));
            Assert.That(rec.Ended[0].ByteCount, Is.EqualTo(2));
            Assert.That(printer.CurrentJob, Is.Not.Null);
            Assert.That(printer.CurrentJob!.Number, Is.EqualTo(2));
        }

        // ── Settings ──

        [Test]
        public void Settings_Parse_And_Make_The_Same_Ini_Line()
        {
            PrinterPortSettings start = new PrinterPortSettings { Port = "parallel1", Model = "text" };
            bool ok = PrinterPortSettings.TryParse("raw=on pdf=\"My printouts\"", start, out PrinterPortSettings s, out string error);
            Assert.That(ok, Is.True, error);
            Assert.That(s.Raw, Is.True);
            Assert.That(s.RawFile, Is.EqualTo(""));
            Assert.That(s.Pdf, Is.True);
            Assert.That(s.PdfFolder, Is.EqualTo("My printouts"));
            Assert.That(s.ToIniLine(), Is.EqualTo("machine.print.setup parallel1 model=text raw=on pdf=\"My printouts\""));

            Assert.That(PrinterPortSettings.TryParse("colour=red", start, out _, out error), Is.False);
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void Settings_Applied_To_A_Port_Give_It_The_Outputs_In_The_Machine_Folder()
        {
            string folder = NewFolder();
            try
            {
                PortPrinter printer = new PortPrinter("parallel1", "Parallel printer 1", PrinterConnection.Parallel, new TextPrinterCapture("p"));
                PrinterModelCatalogue catalogue = TextOnlyCatalogue();
                PrinterPortSettings s = new PrinterPortSettings { Port = "parallel1", Model = "text", Raw = true, Pdf = true };
                Assert.That(s.ApplyTo(printer, folder, "pcat486", catalogue, out string problem), Is.True, problem);
                Assert.That(printer.Outputs.Count, Is.EqualTo(2));
                Assert.That(printer.MachineName, Is.EqualTo("pcat486"));

                Feed(printer, "HI\r\n\f");

                Assert.That(File.Exists(Path.Combine(folder, "Printouts", "pcat486-parallel1-0001.pdf")), Is.True);
                Assert.That(File.Exists(Path.Combine(folder, "Printouts", "pcat486-parallel1.prn")), Is.True);

                PrinterPortSettings off = new PrinterPortSettings { Port = "parallel1", Model = "text" };
                Assert.That(off.ApplyTo(printer, folder, "pcat486", catalogue, out problem), Is.True, problem);
                Assert.That(printer.Outputs.Count, Is.EqualTo(0));
                Assert.That(PrinterPortSettings.FromPrinter(printer, catalogue).ToIniLine(), Is.EqualTo("machine.print.setup parallel1 model=text raw=off pdf=off"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void Catalogue_Finds_The_Plain_Text_Model_By_Its_Attribute()
        {
            PrinterModelCatalogue catalogue = TextOnlyCatalogue();
            PrinterModelInfo? info = catalogue.Find("text");
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Create(), Is.InstanceOf<TextPrinterCapture>());
            Assert.That(catalogue.ModelsFor(PrinterConnection.Parallel).Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(catalogue.ModelsFor(PrinterConnection.CommodoreIec).Count, Is.EqualTo(0));
        }

        // ── Helpers ──

        private static PrinterModelCatalogue TextOnlyCatalogue()
        {
            PrinterModelCatalogue catalogue = new PrinterModelCatalogue();
            catalogue.Scan(typeof(TextPrinterCapture).Assembly);
            return catalogue;
        }

        private static void Feed(TextPrinterCapture model, string s)
        {
            for (int i = 0; i < s.Length; i++) model.Receive((byte)s[i]);
        }

        private static void Feed(PortPrinter printer, string s)
        {
            for (int i = 0; i < s.Length; i++) printer.Receive((byte)s[i]);
        }

        private static void Feed(PortPrinter printer, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) printer.Receive(bytes[i]);
        }

        private static PortPrinter NewPrinter(out RecordingOutput rec, out FakeClock clock)
        {
            FakeClock c = new FakeClock();
            clock = c;
            PortPrinter printer = new PortPrinter("lpt", "Line printer", PrinterConnection.Parallel, new TextPrinterCapture("lpt"), () => c.Now);
            rec = new RecordingOutput();
            printer.AddOutput(rec);
            return printer;
        }

        private static string NewFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-printer-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }

        private static int Count(string text, string what)
        {
            int n = 0;
            int at = text.IndexOf(what, StringComparison.Ordinal);
            while (at >= 0)
            {
                n++;
                at = text.IndexOf(what, at + what.Length, StringComparison.Ordinal);
            }
            return n;
        }

        // Reads the cross-reference table and checks every entry points at "N 0 obj" for its own N,
        // and that startxref points at the table.
        private static void CheckXref(string text)
        {
            int start = text.LastIndexOf("startxref", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0), "startxref");
            string after = text.Substring(start + "startxref".Length).Trim();
            int end = after.IndexOf('\n');
            int xref = int.Parse(after.Substring(0, end).Trim(), CultureInfo.InvariantCulture);
            Assert.That(text.Substring(xref, 4), Is.EqualTo("xref"), "startxref points at the table");

            string[] lines = text.Substring(xref).Split('\n');
            string[] head = lines[1].Trim().Split(' ');
            int count = int.Parse(head[1], CultureInfo.InvariantCulture);
            Assert.That(count, Is.GreaterThan(1));
            for (int n = 1; n < count; n++)
            {
                string entry = lines[2 + n].Trim();
                int offset = int.Parse(entry.Substring(0, 10), CultureInfo.InvariantCulture);
                string expect = n.ToString(CultureInfo.InvariantCulture) + " 0 obj";
                Assert.That(text.Substring(offset, expect.Length), Is.EqualTo(expect), "xref entry " + n);
                Assert.That(text.IndexOf("endobj", offset, StringComparison.Ordinal), Is.GreaterThan(offset), "object " + n + " is closed");
            }
            Assert.That(text, Does.Contain("/Size " + count.ToString(CultureInfo.InvariantCulture)));
        }

        // ── Nested types ──

        private sealed class FakeClock
        {
            public long Now = 1000;
        }

        private sealed class RecordingOutput : IPrintOutput
        {
            public readonly List<PrintJob> Ended = new List<PrintJob>();
            public int Pages;

            public string Description => "recorder";

            public void JobStarted(PrintJob job)
            {
            }

            public void ByteReceived(byte value)
            {
            }

            public void PageDone(PrinterPage page)
            {
                Pages++;
            }

            public void JobDone(PrintJob job)
            {
                Ended.Add(job);
            }
        }
    }
}
