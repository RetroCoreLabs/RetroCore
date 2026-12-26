//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Printing;
using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Covers the MPS-803 printer model on the page (MPS-803 user's guide page numbers in the test
    /// names' comments) and the IEC printer as a printer port: a CLOSE of its channel ends the
    /// print job.
    /// </summary>
    [TestFixture]
    public sealed class CommodoreMpsPrinterTests
    {
        [Test]
        public void Text_Is_Placed_At_The_Head_Column_And_Each_Line_Moves_The_Paper_One_Sixth_Inch()
        {
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            List<PrinterPage> pages = new List<PrinterPage>();
            model.PageDone += pages.Add;
            Feed(model, "AB\rCD\r");
            model.EndJob();

            Assert.That(pages.Count, Is.EqualTo(1));
            PrinterPage page = pages[0];
            Assert.That(page.DotsPerInchX, Is.EqualTo(60), "p.49: 1/60 inch across");
            Assert.That(page.DotsPerInchY, Is.EqualTo(72), "p.49: 1/72 inch down");
            Assert.That(page.Items.Count, Is.EqualTo(2));
            Assert.That(page.Items[0].Text, Is.EqualTo("AB"));
            Assert.That(page.Items[0].X, Is.EqualTo(CommodoreMpsPrinter.LeftMargin));
            Assert.That(page.Items[1].Text, Is.EqualTo("CD"));
            Assert.That(page.Items[1].Y - page.Items[0].Y, Is.EqualTo(CommodoreMpsPrinter.TextLineFeed), "6 lines per inch");
        }

        [Test]
        public void Line_Feed_Prints_The_Line_Like_Carriage_Return()
        {
            // p.41: CHR$(10) and CHR$(13) both print the buffer and advance one line.
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            Feed(model, "ONE\nTWO\n");
            Assert.That(model.Lines, Is.EqualTo(new[] { "ONE", "TWO" }));
        }

        [Test]
        public void Bit_Image_Columns_Go_On_The_Page_As_A_Seven_Dot_Strip()
        {
            // p.28-29: CHR$(8) enters bit image; a byte with bit 7 set is a column, bit 0 the top dot.
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            List<PrinterPage> pages = new List<PrinterPage>();
            model.PageDone += pages.Add;
            model.Receive(0x08);
            model.Receive(0x81);   // top dot only
            model.Receive(0xC0);   // bottom dot only
            model.Receive(0x0F);
            model.EndJob();

            PrinterPageItem strip = pages[0].Items[0];
            Assert.That(strip.Kind, Is.EqualTo(PrinterPageItemKind.BitImage));
            Assert.That(strip.DotColumns, Is.EqualTo(2));
            Assert.That(strip.DotRows, Is.EqualTo(CommodoreMpsPrinter.ColumnDots));
            Assert.That(strip.DotAt(0, 0), Is.True);
            Assert.That(strip.DotAt(0, 6), Is.False);
            Assert.That(strip.DotAt(1, 0), Is.False);
            Assert.That(strip.DotAt(1, 6), Is.True);
        }

        [Test]
        public void Repeat_Count_Zero_Repeats_The_Next_Column_256_Times()
        {
            // p.37: CHR$(26) n repeats the next column n times; n = 0 means 256.
            CommodoreMpsPrinter model = new CommodoreMpsPrinter();
            List<PrinterPage> pages = new List<PrinterPage>();
            model.PageDone += pages.Add;
            model.Receive(0x08);
            model.Receive(0x1A);
            model.Receive(0x00);
            model.Receive(0xFF);
            model.Receive(0x1A);
            model.Receive(0x03);
            model.Receive(0x81);
            model.EndJob();

            Assert.That(pages[0].Items[0].DotColumns, Is.EqualTo(256 + 3));
        }

        [Test]
        public void Close_Of_The_Printer_Channel_Ends_The_Print_Job()
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            IECPrinter printer = new IECPrinter(4);
            bus.AddDevice(controller);
            bus.AddDevice(printer);
            IecSerialController master = new IecSerialController(bus, controller);
            List<PrintJob> ended = new List<PrintJob>();
            printer.Printer.AddOutput(new JobRecorder(ended));

            master.Listen(4);
            master.SendCommand(0x60);
            master.AtnRelease();
            byte[] data = Encoding.ASCII.GetBytes("HELLO\r");
            for (int i = 0; i < data.Length; i++)
            {
                master.SendData(data[i], i == data.Length - 1);
            }
            master.Unlisten();
            Assert.That(ended.Count, Is.EqualTo(0), "UNLISTEN alone does not end the job");

            master.Listen(4);
            master.SendCommand(0xE0);   // CLOSE channel 0
            master.Unlisten();

            Assert.That(ended.Count, Is.EqualTo(1));
            Assert.That(ended[0].EndedBy, Is.EqualTo(PrintJobEnd.PortClosed));
            Assert.That(ended[0].ByteCount, Is.EqualTo(6));
            Assert.That(ended[0].PageCount, Is.EqualTo(1));
            Assert.That(ended[0].PrinterName, Is.EqualTo("iec4"));
        }

        [Test]
        public void The_Model_Of_An_Iec_Printer_Cannot_Be_Changed()
        {
            IECPrinter printer = new IECPrinter(4);
            Assert.That(printer.Printer.ModelFixed, Is.True);
            Assert.Throws<System.InvalidOperationException>(() => printer.Printer.SetModel(new TextPrinterCapture()));
        }

        private static void Feed(CommodoreMpsPrinter model, string s)
        {
            for (int i = 0; i < s.Length; i++) model.Receive((byte)s[i]);
        }

        private sealed class JobRecorder : IPrintOutput
        {
            private readonly List<PrintJob> _ended;

            public JobRecorder(List<PrintJob> ended)
            {
                _ended = ended;
            }

            public string Description => "recorder";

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
