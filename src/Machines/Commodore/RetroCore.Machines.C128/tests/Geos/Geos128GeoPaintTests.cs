//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Printing;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// geoPaint from the applications disk in drive B, 80 columns: a new picture is made, a
    /// shape is drawn with the mouse, <c>quit</c> saves it; a second machine started from the
    /// same disk copies opens the picture, shows the same drawing dot for dot, and prints it
    /// on the MPS-803 (the page is saved as a PDF for the eye).
    /// </summary>
    /// <remarks>
    /// <para>What the pictures of 2026-12-26 showed about geoPaint itself, used by the test:</para>
    /// <para>1. geoPaint 128 starts with its tools hidden. A click on the wrench in the menu
    /// bar shows them at the left edge (seen in 80 and in 40 columns alike).</para>
    /// <para>2. The pencil is the tool at the start. A click starts a line that follows the
    /// pointer, the next click ends it. The line only starts some seconds after the first
    /// click (seen: a move made right after the click left no line), so the test waits six
    /// seconds before it moves. What geoPaint does in that time is not looked into.</para>
    /// <para>3. <c>file</c>, <c>print</c> starts printing at once and shows a box
    /// "Printing..." with Cancel over the picture until it is done.</para>
    /// </remarks>
    [TestFixture]
    public sealed class Geos128GeoPaintTests
    {
        // ── Constants ──

        // The name typed for the picture, as GEOS stores it (typed unshifted).
        private const string Picture = "pic";

        // A part of the drawing area that holds the drawn shape and is clear of the tools at
        // the left, the status line at the bottom and the pointer's resting place.
        private const int ShapeLeft = 150;
        private const int ShapeTop = 30;
        private const int ShapeWidth = 250;
        private const int ShapeHeight = 110;

        // ── Tests ──

        /// <summary>
        /// Draws, saves, restarts, opens the picture again and prints it.
        /// </summary>
        [Test]
        [Explicit(Geos128DeviceTests.WhyExplicit)]
        public void Geos128_GeoPaint_DrawsWithTheMouse_SavesThePicture_ShowsItAfterARestart_AndPrintsIt()
        {
            string folder;
            uint drawn;
            uint tools;
            Geos128BenchOptions first = new Geos128BenchOptions();
            first.Columns = 80;
            first.KeepFolder = true;
            first.PrepareDisk = Geos128DeviceTests.MouseDriverFirst;
            first.SecondDiskFile = Geos128Bench.ApplicationsDisk;
            using (Geos128Bench bench = new Geos128Bench(first))
            {
                folder = bench.TempFolder;
                try
                {
                    Geos128DeviceTests.BootToDeskTop(bench);
                    OsTestReport? report = OsTestReport.Current;
                    string disk = Path.Combine(bench.TempFolder, Geos128Bench.ApplicationsDisk);
                    Assert.That(Geos128Disk.PlaceOf(disk, Picture), Is.EqualTo(-1), "the applications disk copy starts without a file " + Picture);
                    Geos128DeviceTests.OpenDriveB(bench, "applications disk");

                    // geoPaint is the second icon. Its first box: Create, Open, Quit.
                    uint deskTop = Geos128ApplicationTests.Open(bench, "geoPaint", Geos128ApplicationTests.IconColumn2, Geos128ApplicationTests.IconRow1, 45);
                    Geos128ApplicationTests.Click(bench, 200, 63, 8);
                    bench.Type("PIC");
                    bench.Press(HostKey.Return);
                    bench.RunTicks(60 * Geos128Bench.TicksPerSecond);
                    string? made = Geos128Disk.GeosClassOf(disk, Picture);
                    report?.Measure("geoPaint: the new picture file '" + Picture + "' on the disk copy, its GEOS class", "a class name", made ?? "no such file", made != null);
                    Assert.That(made, Is.Not.Null, "geoPaint did not make the picture file on the disk copy");

                    // The wrench in the menu bar shows the tools.
                    uint before = Geos128ApplicationTests.Watch(bench);
                    Geos128ApplicationTests.Click(bench, 290, 6, 8);
                    Geos128ApplicationTests.Answered(bench, "geoPaint", "a click on the wrench (the tools show)", before);
                    tools = Tools(bench);

                    // A four-sided shape with the pencil: click, wait, four moves, click.
                    uint empty = Shape(bench);
                    Geos128ApplicationTests.Click(bench, 200, 60, 6);
                    MoveSlowly(bench, 250, 60);
                    MoveSlowly(bench, 300, 60);
                    MoveSlowly(bench, 300, 90);
                    MoveSlowly(bench, 300, 120);
                    MoveSlowly(bench, 200, 120);
                    MoveSlowly(bench, 200, 60);
                    bench.MouseClick();
                    bench.RunTicks(3 * Geos128Bench.TicksPerSecond);
                    drawn = Shape(bench);
                    string? shape = bench.Shot("shape drawn", "pencil: click, six moves, click", drawn != empty ? "the drawing area changed" : "the drawing area did NOT change");
                    report?.Measure("geoPaint: the drawing area after the pencil strokes", "changed", drawn != empty ? "changed" : "the same", drawn != empty);
                    Assert.That(drawn, Is.Not.EqualTo(empty), "the pencil drew nothing. Picture: " + shape);

                    // file > quit (seventh item) saves the picture and goes back to the deskTop.
                    Geos128ApplicationTests.Click(bench, 48, 6, 3);
                    Geos128ApplicationTests.Close(bench, "geoPaint", "file > quit", 48, 105, 90, deskTop);
                }
                catch
                {
                    DeleteFolder(folder);
                    throw;
                }
                finally
                {
                    bench.WriteSamplesToReport();
                }
            }

            // A second machine from the same disk copies, with the printer on device 4.
            Geos128BenchOptions second = new Geos128BenchOptions();
            second.Columns = 80;
            second.UseFolder = folder;
            second.FileTag = "second-";
            second.SecondDiskFile = Geos128Bench.ApplicationsDisk;
            second.Printer = true;
            using (Geos128Bench bench = new Geos128Bench(second))
            {
                try
                {
                    Geos128DeviceTests.BootToDeskTop(bench);
                    OsTestReport? report = OsTestReport.Current;
                    Geos128DeviceTests.OpenDriveB(bench, "second machine");
                    Geos128ApplicationTests.Open(bench, "second machine: geoPaint", Geos128ApplicationTests.IconColumn2, Geos128ApplicationTests.IconRow1, 45);

                    // Open (second box), then the Open box of the file list: the picture is
                    // the only one on the disk and is picked already.
                    Geos128ApplicationTests.Click(bench, 200, 87, 20);
                    bench.Shot("file list", "second machine: click on Open", "see picture");
                    Geos128ApplicationTests.Click(bench, 446, 64, 60);
                    uint shown = Shape(bench);
                    string? again = bench.Shot("picture opened again", "second machine: click on Open in the file list", shown == drawn ? "the drawing as it was drawn" : "NOT the drawing as it was drawn");
                    report?.Measure("second machine: the drawing area of the opened picture", "the same as when it was drawn", shown == drawn ? "the same" : "something else", shown == drawn);
                    Assert.That(shown, Is.EqualTo(drawn), "second machine: the opened picture does not show the drawing as it was drawn. Picture: " + again);

                    // The tools are hidden again in a picture that is opened (as at every start of
                    // geoPaint 128); the wrench shows the same tools as in the first machine.
                    uint hidden = Tools(bench);
                    Geos128ApplicationTests.Click(bench, 290, 6, 8);
                    uint toolsAgain = Tools(bench);
                    string? toolsPicture = bench.Shot("tools shown in the opened picture", "second machine: click on the wrench", toolsAgain == tools ? "the tools as in the first machine" : "NOT the tools as in the first machine");
                    report?.Measure("second machine: the tools before the click on the wrench", "hidden (another picture than the tools)", hidden != tools ? "hidden" : "shown", hidden != tools);
                    report?.Measure("second machine: the tools after the click on the wrench", "the same as in the first machine", toolsAgain == tools ? "the same" : "something else", toolsAgain == tools);
                    Assert.That(toolsAgain, Is.EqualTo(tools), "second machine: the wrench did not show the tools as in the first machine. Picture: " + toolsPicture);

                    // file > print (sixth item) prints at once; the box "Printing..." lies over
                    // the drawing until the page is done.
                    PortPrinter? printer = bench.PrinterDevice;
                    Assert.That(printer, Is.Not.Null, "the machine has no printer on device 4");
                    Assert.That(printer!.JobCount, Is.EqualTo(0), "nothing was printed before the print command");
                    Geos128ApplicationTests.Click(bench, 48, 6, 3);
                    Geos128ApplicationTests.Click(bench, 48, 91, 10);
                    uint during = Shape(bench, false);
                    bench.Shot("printing", "second machine: file > print", during != shown ? "a box over the drawing" : "the drawing as before");
                    int waited = 10;
                    while (Shape(bench, false) != shown && waited < 1500)
                    {
                        bench.RunTicks(20 * Geos128Bench.TicksPerSecond);
                        waited += 22;
                    }
                    string? after = bench.Shot("after printing", "waited " + waited.ToString(CultureInfo.InvariantCulture) + " s", Shape(bench, false) == shown ? "the drawing is in view again" : "the printing box is still there");
                    report?.Measure("second machine: seconds until the printing box went away", "under 1500", waited.ToString(CultureInfo.InvariantCulture), waited < 1500);
                    Assert.That(waited, Is.LessThan(1500), "second machine: geoPaint did not finish printing. Picture: " + after);

                    printer.Flush();
                    List<PrinterPage> pages = new List<PrinterPage>();
                    printer.CopyPages(pages);
                    byte[] pdf = printer.ToPdf();
                    string pdfPath = Path.Combine(bench.PictureFolder, "printed-picture.pdf");
                    File.WriteAllBytes(pdfPath, pdf);
                    int strips = 0;
                    for (int p = 0; p < pages.Count; p++)
                    {
                        for (int i = 0; i < pages[p].Items.Count; i++)
                        {
                            if (pages[p].Items[i].Kind == PrinterPageItemKind.BitImage)
                            {
                                strips++;
                            }
                        }
                    }
                    report?.Measure("print jobs the printer got", "at least 1", printer.JobCount.ToString(CultureInfo.InvariantCulture), printer.JobCount > 0);
                    report?.Measure("bit image strips on the printed pages", "more than 0", strips.ToString(CultureInfo.InvariantCulture) + " on " + pages.Count.ToString(CultureInfo.InvariantCulture) + " page(s)", strips > 0);
                    report?.Note("The printed picture as PDF: " + pdfPath);
                    Assert.That(printer.JobCount, Is.GreaterThan(0), "no print job reached the MPS-803");
                    Assert.That(strips, Is.GreaterThan(0), "the printed pages hold no bit image strips. PDF: " + pdfPath);
                }
                finally
                {
                    bench.WriteSamplesToReport();
                    DeleteFolder(folder);
                }
            }
        }

        // ── Private methods ──

        // The checksum of the part of the drawing area that holds the shape, with the
        // pointer out of it.
        private static uint Shape(Geos128Bench bench)
        {
            return Shape(bench, true);
        }

        // The same; with mustReach false the pointer is sent to its resting place but need
        // not arrive. While geoPaint prints, the pointer does not follow the mouse (measured
        // 2026-12-26: the move did not arrive while the box "Printing..." was up).
        private static uint Shape(Geos128Bench bench, bool mustReach)
        {
            bool reached = bench.MovePointerTo(500, 150);
            Assert.That(reached || !mustReach, Is.True, "the pointer did not reach its resting place in the drawing area");
            bench.RunTicks(2 * Geos128Bench.TicksPerSecond);
            return bench.PartChecksum(ShapeLeft, ShapeTop, ShapeWidth, ShapeHeight);
        }

        // The checksum of the strip at the left edge where geoPaint shows its tools (seen on
        // the pictures of 2026-12-26: 64 dots wide, from under the menu bar down to the
        // status line), with the pointer at its resting place in the drawing area.
        private static uint Tools(Geos128Bench bench)
        {
            Assert.That(bench.MovePointerTo(500, 150), Is.True, "the pointer did not reach its resting place in the drawing area");
            bench.RunTicks(2 * Geos128Bench.TicksPerSecond);
            return bench.PartChecksum(0, 16, 64, 154);
        }

        // Moves the pointer to a place and waits a second, so geoPaint's pencil follows.
        private static void MoveSlowly(Geos128Bench bench, int x, int y)
        {
            Assert.That(bench.MovePointerTo(x, y), Is.True, "the pointer did not reach " + x.ToString(CultureInfo.InvariantCulture) + "," + y.ToString(CultureInfo.InvariantCulture));
            bench.RunTicks(Geos128Bench.TicksPerSecond);
        }

        // Deletes the folder of disk copies the first bench was told to keep.
        private static void DeleteFolder(string folder)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
