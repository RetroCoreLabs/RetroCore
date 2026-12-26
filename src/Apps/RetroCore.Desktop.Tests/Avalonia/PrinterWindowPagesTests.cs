//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using RetroCore.Abstractions.Printing;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The drawn pages of the printer window: ink lands where the page model puts the text, the
    /// bit image and the rectangle; paging; zoom; the window following the printer while it prints;
    /// the Courier stand-in note; and the PDF it saves.
    /// </summary>
    /// <remarks>
    /// Every drawing assertion counts dark pixels of the rendered window frame inside the item's
    /// box (turned from points into window pixels through the page control), and checks a box with
    /// nothing on it stays paper white. "The window opened" proves nothing about the drawing.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PrinterWindowPagesTests
    {
        // ── Constants ──

        // The byte that makes the scripted model place its next item, and the byte that ends a page.
        private const byte PlaceNext = 0x01;
        private const byte FormFeed = 0x0C;

        // A pixel darker than this on all three colours counts as ink.
        private const int InkLevel = 110;

        // ── Tests ──

        /// <summary>
        /// One page with a text run, a bit image (left half ink, right half blank) and a rectangle:
        /// each lands where the model puts it, the bit image's blank half stays white, and an empty
        /// box of the paper stays white.
        /// </summary>
        [AvaloniaTest]
        public void APageWithTextABitImageAndARectangle_DrawsInkWhereTheModelPutsIt()
        {
            ScriptedModel model = new ScriptedModel();
            model.Queue(PrinterPageItem.TextRun(72, 100, "HHHHHH", "Courier", 24, PrinterTextStyle.None));
            model.Queue(HalfInkImage(300, 60, 32, 16, 2.0));
            model.Queue(PrinterPageItem.FilledRectangle(72, 200, 180, 20));
            Rig rig = Open(model);
            try
            {
                Send(rig, PlaceNext, PlaceNext, PlaceNext, FormFeed);
                rig.Window.RefreshPagesNow();
                Assert.That(rig.Window.Browser.PageCount, Is.EqualTo(1));

                // Text: the H's stand on the baseline at y=100, about 0.7 of 24 points tall.
                double textWidth = PrinterPageDrawing.TextWidth(model.Placed[0]);
                double text = InkShare(rig.Window, 72, 84, textWidth, 15);
                // Bit image: dots 0..15 of every row are ink (32 points), 16..31 are blank.
                double imageInk = InkShare(rig.Window, 302, 62, 28, 28);
                double imageBlank = InkShare(rig.Window, 334, 62, 28, 28);
                // Rectangle: solid.
                double rectangle = InkShare(rig.Window, 76, 203, 170, 14);
                // A box of paper with nothing on it.
                double paper = InkShare(rig.Window, 400, 200, 100, 60);
                TestContext.Out.WriteLine("ink share: text " + text + ", image ink half " + imageInk + ", image blank half "
                    + imageBlank + ", rectangle " + rectangle + ", empty paper " + paper);

                // Courier's strokes are thin, so six H's ink only part of their box (measured 7 %).
                Assert.That(text, Is.GreaterThan(0.03), "the H's are drawn in the text run's box");
                Assert.That(InkShare(rig.Window, 72 + textWidth + 4, 84, 40, 15), Is.EqualTo(0.0), "nothing right of the run's end");
                Assert.That(InkShare(rig.Window, 72, 60, textWidth, 20), Is.EqualTo(0.0), "nothing above the H's");
                Assert.That(imageInk, Is.GreaterThan(0.95), "the ink half of the bit image is solid");
                Assert.That(imageBlank, Is.LessThan(0.02), "the blank half of the bit image is paper");
                Assert.That(rectangle, Is.GreaterThan(0.95), "the rectangle is solid ink");
                Assert.That(paper, Is.EqualTo(0.0), "paper with nothing on it is white");
            }
            finally
            {
                rig.Window.Close();
            }
        }

        /// <summary>
        /// Three pages, each with a rectangle at a different height: the window follows to the last,
        /// Previous goes back one page at a time, each page draws its own rectangle and not the
        /// others', and Next past the last page does nothing.
        /// </summary>
        [AvaloniaTest]
        public void ThreePages_PreviousAndNext_ShowEachPageWithItsOwnInk()
        {
            ScriptedModel model = new ScriptedModel();
            for (int p = 0; p < 3; p++)
            {
                model.Queue(PrinterPageItem.FilledRectangle(72, RectangleTop(p), 200, 30));
            }
            Rig rig = Open(model);
            try
            {
                for (int p = 0; p < 3; p++)
                {
                    Send(rig, PlaceNext, FormFeed);
                }
                rig.Window.RefreshPagesNow();

                Assert.That(rig.Window.PageLabel, Is.EqualTo("Page 3 of 3"));
                AssertOnlyRectangleOf(rig.Window, 2);

                rig.Window.ShowPreviousPage();
                Assert.That(rig.Window.PageLabel, Is.EqualTo("Page 2 of 3"));
                Assert.That(rig.Window.PageView.Page!.Number, Is.EqualTo(2));
                AssertOnlyRectangleOf(rig.Window, 1);

                rig.Window.ShowPreviousPage();
                rig.Window.ShowPreviousPage();
                Assert.That(rig.Window.PageLabel, Is.EqualTo("Page 1 of 3"), "Previous on the first page stays there");
                AssertOnlyRectangleOf(rig.Window, 0);

                rig.Window.ShowNextPage();
                rig.Window.ShowNextPage();
                rig.Window.ShowNextPage();
                Assert.That(rig.Window.PageLabel, Is.EqualTo("Page 3 of 3"), "Next on the last page stays there");
                AssertOnlyRectangleOf(rig.Window, 2);
            }
            finally
            {
                rig.Window.Close();
            }
        }

        /// <summary>
        /// The drawn width of a rectangle follows the zoom: at real size it is its width in points
        /// times 96/72 pixels, and one step in or out changes it by the zoom's ratio.
        /// </summary>
        [AvaloniaTest]
        public void Zoom_ChangesTheDrawnSizeByTheZoomRatio()
        {
            ScriptedModel model = new ScriptedModel();
            model.Queue(PrinterPageItem.FilledRectangle(36, 36, 150, 12));
            Rig rig = Open(model);
            try
            {
                Send(rig, PlaceNext, FormFeed);
                rig.Window.RefreshPagesNow();

                // Down to the real paper size.
                while (rig.Window.Browser.Zoom > 1.0)
                {
                    rig.Window.ZoomOut();
                }
                while (rig.Window.Browser.Zoom < 1.0)
                {
                    rig.Window.ZoomIn();
                }
                Assert.That(rig.Window.Browser.Zoom, Is.EqualTo(1.0));
                int real = InkRunWidth(rig.Window, 36, 42);
                Assert.That(real, Is.EqualTo(200).Within(2), "150 points at real size are 200 pixels (96 per inch)");
                Assert.That(rig.Window.PageView.Bounds.Width, Is.EqualTo(PrinterPage.LetterWidth * 96 / 72).Within(1),
                    "the sheet is its real width");

                rig.Window.ZoomIn();
                double zoomIn = rig.Window.Browser.Zoom;
                int bigger = InkRunWidth(rig.Window, 36, 42);
                Assert.That(bigger, Is.EqualTo(200 * zoomIn).Within(2), "one step in draws it " + zoomIn + " times as wide");

                rig.Window.ZoomOut();
                rig.Window.ZoomOut();
                double zoomOut = rig.Window.Browser.Zoom;
                int smaller = InkRunWidth(rig.Window, 36, 42);
                Assert.That(smaller, Is.EqualTo(200 * zoomOut).Within(2), "one step out draws it " + zoomOut + " times as wide");
            }
            finally
            {
                rig.Window.Close();
            }
        }

        /// <summary>
        /// The window follows the printer without being told to: items placed on the page still
        /// being printed show after the UI thread runs its posted work, and the page stops being
        /// "still printing" when it is finished. No refresh is called by the test.
        /// </summary>
        [AvaloniaTest]
        public void WhileThePrinterPrints_TheWindowShowsThePageAsItGrows()
        {
            ScriptedModel model = new ScriptedModel();
            model.Queue(PrinterPageItem.FilledRectangle(72, 72, 100, 20));
            model.Queue(PrinterPageItem.FilledRectangle(72, 150, 100, 20));
            Rig rig = Open(model);
            try
            {
                Assert.That(rig.Window.PageLabel, Is.EqualTo("No pages printed"));

                Send(rig, PlaceNext);
                Dispatcher.UIThread.RunJobs();
                Assert.That(rig.Window.PageLabel, Is.EqualTo("Page 1 of 1 (still printing)"));
                Assert.That(InkShare(rig.Window, 74, 74, 96, 16), Is.GreaterThan(0.95), "the first rectangle shows while printing");
                Assert.That(InkShare(rig.Window, 74, 152, 96, 16), Is.EqualTo(0.0), "the second is not printed yet");

                Send(rig, PlaceNext);
                Dispatcher.UIThread.RunJobs();
                Assert.That(InkShare(rig.Window, 74, 152, 96, 16), Is.GreaterThan(0.95), "the second rectangle shows as soon as it is printed");

                Send(rig, FormFeed);
                Dispatcher.UIThread.RunJobs();
                Assert.That(rig.Window.PageLabel, Is.EqualTo("Page 1 of 1"), "the page is finished");
            }
            finally
            {
                rig.Window.Close();
            }
        }

        /// <summary>
        /// A page with text says its font is drawn in the Courier stand-in and names the font the
        /// printer asked for; a page without text says nothing.
        /// </summary>
        [AvaloniaTest]
        public void APageWithText_SaysTheFontIsACourierStandIn()
        {
            ScriptedModel model = new ScriptedModel();
            model.Queue(PrinterPageItem.FilledRectangle(72, 72, 100, 20));
            model.Queue(PrinterPageItem.TextRun(72, 200, "Roman", "Epson Roman", 12, PrinterTextStyle.Bold));
            Rig rig = Open(model);
            try
            {
                Send(rig, PlaceNext, FormFeed, PlaceNext, FormFeed);
                rig.Window.RefreshPagesNow();

                Assert.That(rig.Window.StandInNote, Does.Contain("Courier stand-in"));
                Assert.That(rig.Window.StandInNote, Does.Contain("Epson Roman"));

                rig.Window.ShowPreviousPage();
                Assert.That(rig.Window.StandInNote, Is.Empty, "a page without text has no font to stand in for");
            }
            finally
            {
                rig.Window.Close();
            }
        }

        /// <summary>
        /// Save as PDF writes the drawn pages with our PDF writer: one PDF page per printed page, the
        /// page in progress included, each its own paper size.
        /// </summary>
        [AvaloniaTest]
        public void SaveAsPdf_WritesEveryDrawnPage()
        {
            ScriptedModel model = new ScriptedModel();
            model.Queue(PrinterPageItem.FilledRectangle(72, 72, 100, 20));
            model.Queue(PrinterPageItem.FilledRectangle(72, 72, 100, 20));
            Rig rig = Open(model);
            try
            {
                Send(rig, PlaceNext, FormFeed, PlaceNext);
                byte[]? pdf = rig.Window.BuildPdf();
                Assert.That(pdf, Is.Not.Null);
                string text = Encoding.ASCII.GetString(pdf!);
                Assert.That(text, Does.StartWith("%PDF-"));
                Assert.That(text, Does.Contain("/Count 2"), "the finished page and the page in progress");
                Assert.That(text, Does.Contain("/MediaBox [0 0 612 792]"));
            }
            finally
            {
                rig.Window.Close();
            }
        }

        // ── Helpers ──

        // Where page p's rectangle is, in points from the top of the sheet.
        private static double RectangleTop(int page) => 72 + page * 120;

        // The page on screen has its own rectangle and none of the other two.
        private static void AssertOnlyRectangleOf(PrinterWindow window, int page)
        {
            for (int p = 0; p < 3; p++)
            {
                double share = InkShare(window, 76, RectangleTop(p) + 4, 190, 20);
                if (p == page)
                {
                    Assert.That(share, Is.GreaterThan(0.95), "page " + (page + 1) + " draws its rectangle");
                }
                else
                {
                    Assert.That(share, Is.EqualTo(0.0), "page " + (page + 1) + " does not draw page " + (p + 1) + "'s rectangle");
                }
            }
        }

        // A bit image whose left half of the dot columns is ink and right half blank.
        private static PrinterPageItem HalfInkImage(double x, double top, int columns, int rows, double dotSize)
        {
            int rowBytes = (columns + 7) / 8;
            byte[] dots = new byte[rowBytes * rows];
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns / 2; column++)
                {
                    dots[row * rowBytes + (column >> 3)] |= (byte)(0x80 >> (column & 7));
                }
            }
            return PrinterPageItem.BitImage(x, top, columns, rows, dotSize, dotSize, dots);
        }

        // Builds a printer on a port with the scripted model, a machine that has only it, and the
        // window on that machine, shown and laid out.
        private static Rig Open(ScriptedModel model)
        {
            PortPrinter printer = new PortPrinter("parallel1", "Parallel printer 1", PrinterConnection.Parallel, model);
            OnePrinterMachine machine = new OnePrinterMachine(printer);
            PrinterWindow window = new PrinterWindow(machine);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            return new Rig(window, printer);
        }

        private static void Send(Rig rig, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                rig.Printer.Receive(bytes[i]);
            }
        }

        // The share of the box's pixels (box given in points on the page) that are ink.
        private static double InkShare(PrinterWindow window, double x, double y, double width, double height)
        {
            WriteableBitmap frame = Capture(window);
            double scale = window.PageView.PixelsPerPoint;
            Point? origin = window.PageView.TranslatePoint(new Point(x * scale, y * scale), window);
            Assert.That(origin, Is.Not.Null, "The page is not in the window's visual tree.");
            int left = (int)Math.Round(origin!.Value.X);
            int top = (int)Math.Round(origin.Value.Y);
            int w = (int)Math.Round(width * scale);
            int h = (int)Math.Round(height * scale);
            Assert.That(left >= 0 && top >= 0 && left + w <= frame.PixelSize.Width && top + h <= frame.PixelSize.Height, Is.True,
                "The box " + left + "," + top + " " + w + "x" + h + " is outside the window's frame.");
            int ink = 0;
            using (global::Avalonia.Platform.ILockedFramebuffer buffer = frame.Lock())
            {
                for (int row = top; row < top + h; row++)
                {
                    for (int column = left; column < left + w; column++)
                    {
                        if (IsInk(buffer, column, row))
                        {
                            ink++;
                        }
                    }
                }
            }
            return (double)ink / (w * h);
        }

        // The length, in pixels, of the longest run of ink along one row of the page (y in points),
        // starting the search at x (points).
        private static int InkRunWidth(PrinterWindow window, double x, double y)
        {
            WriteableBitmap frame = Capture(window);
            double scale = window.PageView.PixelsPerPoint;
            Point? origin = window.PageView.TranslatePoint(new Point(x * scale, y * scale), window);
            Assert.That(origin, Is.Not.Null);
            int row = (int)Math.Round(origin!.Value.Y);
            int start = (int)Math.Round(origin.Value.X);
            int run = 0;
            using (global::Avalonia.Platform.ILockedFramebuffer buffer = frame.Lock())
            {
                for (int column = start; column < frame.PixelSize.Width && IsInk(buffer, column, row); column++)
                {
                    run++;
                }
            }
            return run;
        }

        private static WriteableBitmap Capture(PrinterWindow window)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            WriteableBitmap? captured = window.CaptureRenderedFrame();
            Assert.That(captured, Is.Not.Null, "The window produced no rendered frame.");
            return captured!;
        }

        private static bool IsInk(global::Avalonia.Platform.ILockedFramebuffer buffer, int x, int y)
        {
            unsafe
            {
                byte* px = (byte*)buffer.Address + (y * buffer.RowBytes) + (x * 4);
                // Rgba or Bgra: the channel order does not matter for "all three are dark".
                return px[0] < InkLevel && px[1] < InkLevel && px[2] < InkLevel;
            }
        }

        // ── Nested types ──

        // The window, and the printer the test sends bytes to.
        private sealed class Rig
        {
            public Rig(PrinterWindow window, PortPrinter printer)
            {
                Window = window;
                Printer = printer;
            }

            public PrinterWindow Window { get; }

            public PortPrinter Printer { get; }
        }

        // A machine with one printer.
        private sealed class OnePrinterMachine : IPrinterMachine
        {
            private readonly IPrinterDevice[] _printers;

            public OnePrinterMachine(IPrinterDevice printer)
            {
                _printers = new[] { printer };
            }

            public event PrinterListChangedHandler? PrintersChanged
            {
                add { }
                remove { }
            }

            public IReadOnlyList<IPrinterDevice> Printers => _printers;
        }

        // A printer model for tests: byte 0x01 places the next queued item on the page in progress,
        // a form feed finishes the page. Letter paper.
        private sealed class ScriptedModel : IPrinterEmulation
        {
            private readonly Queue<PrinterPageItem> _queue = new Queue<PrinterPageItem>();
            private readonly List<string> _lines = new List<string>();
            private PrinterPage? _page;
            private int _number;

            public event PrinterLineHandler? LinePrinted
            {
                add { }
                remove { }
            }

            public event PrinterPageDoneHandler? PageDone;

            public event PrinterJobDoneHandler? JobDone;

            public string Name => "Scripted";

            public IReadOnlyList<string> Lines => _lines;

            public PrinterPage? PageInProgress => _page;

            public List<PrinterPageItem> Placed { get; } = new List<PrinterPageItem>();

            public void Queue(PrinterPageItem item) => _queue.Enqueue(item);

            public void Receive(byte value)
            {
                if (value == PlaceNext)
                {
                    if (_page == null)
                    {
                        _number++;
                        _page = new PrinterPage(_number, PrinterPage.LetterWidth, PrinterPage.LetterHeight, 0, 0);
                    }
                    PrinterPageItem item = _queue.Dequeue();
                    Placed.Add(item);
                    _page.Add(item);
                }
                else if (value == FormFeed && _page != null)
                {
                    PrinterPage done = _page;
                    _page = null;
                    PageDone?.Invoke(done);
                }
            }

            public void EndJob()
            {
                if (_page != null)
                {
                    Receive(FormFeed);
                }
                JobDone?.Invoke();
            }

            public string GetText() => string.Empty;

            public byte[] ToPdf() => PrinterPdf.Build(_lines);

            public void Clear()
            {
                _page = null;
            }
        }
    }
}
