//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// The programs on the four GEOS 128 disks that the device tests do not start: the desk
    /// accessories (calculator, note pad, photo manager, text manager, alarm clock) and the
    /// applications geoMerge, Text Grabber, geoLaser and geoSpell. For each one: it opens,
    /// it answers a click or a key, and it closes back to the deskTop. geoPaint has its own
    /// tests in <see cref="Geos128GeoPaintTests"/>.
    /// </summary>
    /// <remarks>
    /// <para>What is on each disk is read from the disk directories (2026-12-26):
    /// APPS128.D64 holds GEOWRITE 128, GEOPAINT, photo manager, calculator, note pad and six
    /// fonts; WRUTI128.D64 holds GEOMERGE, TEXT GRABBER 128, GEOLASER, text manager, five
    /// word processor description files and four LaserWriter fonts; SPELL128.D64 holds
    /// GEOSPELL 128 and GeoDictionary; alarm clock is the ninth file of the boot disk.</para>
    /// <para>Every place clicked is read off a picture of that program taken on 2026-12-26
    /// (80 columns). A test proves that the screen changed where it should; whether the
    /// program's screen looks right is for the eye, on the pictures the test saves.</para>
    /// </remarks>
    [TestFixture]
    public sealed class Geos128ApplicationTests
    {
        // ── Constants ──

        // The icons of a deskTop disk window, 80 columns: four in a row, two rows (picture
        // of the applications disk, 2026-12-26).
        internal const int IconColumn1 = 104;
        internal const int IconColumn2 = 224;
        internal const int IconColumn3 = 330;
        internal const int IconColumn4 = 442;
        internal const int IconRow1 = 56;
        internal const int IconRow2 = 98;

        // The part of the screen the checks look at: the deskTop's disk window below its
        // line with the file count (that line changes when a program writes a file), down to
        // just above the printer and waste basket icons. Every program's box or window lies
        // in it.
        internal const int WatchLeft = 16;
        internal const int WatchTop = 44;
        internal const int WatchWidth = 512;
        internal const int WatchHeight = 116;

        // Where the pointer rests while a picture part is compared, so the pointer itself is
        // never in the part: the empty pad right of the disk window, between the drive B icon
        // and the waste basket. (The lower right corner at 624,190 cannot be reached: measured,
        // the pointer did not arrive there.)
        internal const int ParkX = 600;
        internal const int ParkY = 125;

        private const string WriteUtilitiesDisk = "WRUTI128.D64";
        private const string SpellDisk = "SPELL128.D64";

        // ── Tests ──

        /// <summary>
        /// The three desk accessories of the applications disk, one after the other from
        /// drive B: calculator (7 + 2 = shows another display than before, OFF closes it),
        /// note pad (typed text shows, the close box closes it) and photo manager (its first
        /// box opens, Quit closes it).
        /// </summary>
        [Test]
        [Explicit(Geos128DeviceTests.WhyExplicit)]
        public void Geos128_ApplicationsDisk_Calculator_NotePad_PhotoManager_OpenAnswerAndClose()
        {
            using Geos128Bench bench = Start(Geos128Bench.ApplicationsDisk);
            try
            {
                Geos128DeviceTests.BootToDeskTop(bench);
                Geos128DeviceTests.OpenDriveB(bench, "applications disk");

                // Calculator: the keys 7, +, 2, = (the display then shows 9), then OFF.
                uint deskTop = Open(bench, "calculator", IconColumn4, IconRow1, 30);
                uint before = Watch(bench);
                Click(bench, 298, 116, 2);
                Click(bench, 400, 116, 2);
                Click(bench, 332, 138, 2);
                Click(bench, 400, 104, 3);
                Answered(bench, "calculator", "the keys 7 + 2 =", before);
                Close(bench, "calculator", "the key OFF", 300, 104, 15, deskTop);

                // Note pad: five letters typed, then the close box at the right of its title.
                // The note pad writes its file when it closes, so the line with the file
                // count changes; the watched part starts below that line.
                deskTop = Open(bench, "note pad", IconColumn1, IconRow2, 30);
                before = Watch(bench);
                bench.Type("HELLO");
                bench.RunTicks(3 * Geos128Bench.TicksPerSecond);
                Answered(bench, "note pad", "the typed word HELLO", before);
                Close(bench, "note pad", "the close box", 452, 38, 25, deskTop);

                // Photo manager: its first box (Create, Open, Quit); Quit closes it.
                deskTop = Open(bench, "photo manager", IconColumn3, IconRow1, 30);
                Close(bench, "photo manager", "the box Quit", 208, 117, 25, deskTop);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        /// <summary>
        /// The four programs of the write utilities disk, one after the other from drive B:
        /// geoMerge (asks for a form document; Cancel), Text Grabber 128 (lists the word
        /// processors it knows; a click picks another one; Quit), geoLaser (asks for the
        /// serial rate of a LaserWriter; a click picks 1200 baud; Quit) and text manager
        /// (its first box; Quit).
        /// </summary>
        /// <remarks>
        /// geoLaser prints on an Apple LaserWriter over an RS-232 line, a device this machine
        /// does not have; the test goes no further than its first box.
        /// </remarks>
        [Test]
        [Explicit(Geos128DeviceTests.WhyExplicit)]
        public void Geos128_WriteUtilitiesDisk_GeoMerge_TextGrabber_GeoLaser_TextManager_OpenAnswerAndClose()
        {
            using Geos128Bench bench = Start(WriteUtilitiesDisk);
            try
            {
                Geos128DeviceTests.BootToDeskTop(bench);
                Geos128DeviceTests.OpenDriveB(bench, "write utilities disk");

                // geoMerge: "Choose form document:" with an empty list (the disk has no
                // geoWrite document); Cancel is the lowest box on the right.
                uint deskTop = Open(bench, "geoMerge", IconColumn1, IconRow1, 45);
                Close(bench, "geoMerge", "the box Cancel", 446, 126, 45, deskTop);

                // Text Grabber: "Please choose word processor:" with five names, the first
                // one picked; a click on the second name moves the dark bar. Quit is the
                // lowest box on the right.
                deskTop = Open(bench, "Text Grabber 128", IconColumn2, IconRow1, 45);
                uint before = Watch(bench);
                Click(bench, 200, 77, 3);
                Answered(bench, "Text Grabber 128", "a click on the second name of the list", before);
                Close(bench, "Text Grabber 128", "the box Quit", 446, 134, 45, deskTop);

                // geoLaser: "Choose RS-232 Serial Transfer Rate", 9600 baud picked; a click
                // on the box of 1200 baud moves the mark. Quit is the right box.
                deskTop = Open(bench, "geoLaser", IconColumn3, IconRow1, 45);
                before = Watch(bench);
                Click(bench, 152, 77, 3);
                Answered(bench, "geoLaser", "a click on the box of 1200 Baud", before);
                Close(bench, "geoLaser", "the box Quit", 446, 111, 45, deskTop);

                // Text manager: its first box (Create, Open, Quit); Quit closes it.
                deskTop = Open(bench, "text manager", IconColumn4, IconRow1, 30);
                Close(bench, "text manager", "the box Quit", 208, 117, 25, deskTop);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        /// <summary>
        /// geoSpell 128 from drive B: it opens with its own menu bar (geos, file, dict) and a
        /// box that lists the documents on the disk (none on the spell disk); Quit closes it.
        /// </summary>
        [Test]
        [Explicit(Geos128DeviceTests.WhyExplicit)]
        public void Geos128_GeoSpell_OpensWithItsDocumentBox_AndQuits()
        {
            using Geos128Bench bench = Start(SpellDisk);
            try
            {
                Geos128DeviceTests.BootToDeskTop(bench);
                Geos128DeviceTests.OpenDriveB(bench, "spell disk");
                uint deskTop = Open(bench, "geoSpell 128", IconColumn1, IconRow1, 60);
                Close(bench, "geoSpell 128", "the box Quit", 446, 115, 45, deskTop);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        /// <summary>
        /// The alarm clock from the boot disk: it is the ninth file, so the first icon of the
        /// deskTop's second page (a click on the turned-up corner at the lower left of the
        /// disk window turns the page). It opens with the time running; a click on the
        /// right one of its three boxes closes it.
        /// </summary>
        [Test]
        [Explicit(Geos128DeviceTests.WhyExplicit)]
        public void Geos128_AlarmClock_Opens_ShowsTheTimeRunning_AndCloses()
        {
            using Geos128Bench bench = Start(null);
            try
            {
                Geos128DeviceTests.BootToDeskTop(bench);
                OsTestReport? report = OsTestReport.Current;

                // The second page of the boot disk's window.
                uint page1 = Watch(bench);
                Click(bench, 40, 126, 10);
                uint page2 = Watch(bench);
                string? turned = bench.Shot("second page", "click on the page corner", page2 != page1 ? "the window changed" : "the window did NOT change");
                Assert.That(page2, Is.Not.EqualTo(page1), "the deskTop did not turn to its second page. Picture: " + turned);

                Open(bench, "alarm clock", IconColumn1, IconRow1, 30);

                // The clock shows hours, minutes and seconds: five seconds later its picture
                // is another one, and GEOS's own time (hour, minutes, seconds at $8519 to $851B,
                // GEOS source inc/geossym.inc) is five seconds on. No pointer move here: with
                // the alarm clock open the pointer does not reach its resting place, and the
                // tries took 50 seconds of the machine's time (seen 2026-12-27 on the pictures).
                uint before = bench.PartChecksum(WatchLeft, WatchTop, WatchWidth, WatchHeight);
                int secondsBefore = GeosSecondsOfDay(bench);
                bench.RunTicks(5 * Geos128Bench.TicksPerSecond);
                uint later = bench.PartChecksum(WatchLeft, WatchTop, WatchWidth, WatchHeight);
                int passed = GeosSecondsOfDay(bench) - secondsBefore;
                string? running = bench.Shot("alarm clock five seconds later", "five seconds of waiting", later != before ? "the clock changed" : "the clock did NOT change");
                report?.Measure("alarm clock: its picture five seconds later", "changed", later != before ? "changed" : "the same", later != before);
                report?.Measure("GEOS's time after five seconds of the machine", "4 to 6 seconds on", passed.ToString(CultureInfo.InvariantCulture) + " seconds on", passed >= 4 && passed <= 6);
                Assert.That(later, Is.Not.EqualTo(before), "the alarm clock's seconds do not run. Picture: " + running);
                Assert.That(passed, Is.InRange(4, 6), "GEOS's time moved " + passed.ToString(CultureInfo.InvariantCulture) + " seconds in five seconds of the machine. Picture: " + running);

                // Three boxes under the time: the left one changes between clock and alarm (seen
                // 2026-12-26: a click on it turns its clock picture into a bell and closes
                // nothing), the middle one is SET, the right one closes.
                // The deskTop comes back on the FIRST page of the disk window, not on the page it
                // was started from (seen 2026-12-26), so that is the page compared with.
                Close(bench, "alarm clock", "its right box", 370, 99, 20, page1);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        // ── Internal methods ──

        // A bench on 80 columns with the 1351 mouse driver first on the boot disk copy and,
        // when a disk is named, that disk in a second real-ROM 1571 as drive B.
        internal static Geos128Bench Start(string? secondDisk)
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.PrepareDisk = Geos128DeviceTests.MouseDriverFirst;
            options.SecondDiskFile = secondDisk;
            return new Geos128Bench(options);
        }

        // The checksum of the watched part with the pointer sent to its resting place.
        // Whether it got there is not checked: with the calculator open the pointer did not
        // reach a place outside the calculator (seen 2026-12-26; why is not looked into). It
        // then stops at the same spot each time it is sent, so two checksums taken while the
        // same program is open still compare; once the program is closed the pointer is free
        // again and the comparison with the deskTop is made with the pointer out of the part.
        internal static uint Watch(Geos128Bench bench)
        {
            bench.MovePointerTo(ParkX, ParkY);
            bench.RunTicks(Geos128Bench.TicksPerSecond);
            return bench.PartChecksum(WatchLeft, WatchTop, WatchWidth, WatchHeight);
        }

        // GEOS's time as seconds since midnight, from its hour, minutes and seconds bytes
        // ($8519, $851A, $851B: GEOS source inc/geossym.inc), which its interrupt routine
        // fills from the time-of-day clock of CIA 1 (GEOS source kernal/time/time1.s).
        internal static int GeosSecondsOfDay(Geos128Bench bench)
        {
            return bench.Machine.Peek(0x8519) * 3600 + bench.Machine.Peek(0x851A) * 60 + bench.Machine.Peek(0x851B);
        }

        // Moves the pointer to a place, clicks, and runs for the given seconds.
        internal static void Click(Geos128Bench bench, int x, int y, int seconds)
        {
            Assert.That(bench.MovePointerTo(x, y), Is.True, "the pointer did not reach " + x.ToString(CultureInfo.InvariantCulture) + "," + y.ToString(CultureInfo.InvariantCulture));
            bench.MouseClick();
            bench.RunTicks(seconds * Geos128Bench.TicksPerSecond);
        }

        // Starts a program with a double click on its icon and fails the test unless the
        // watched part of the screen then differs from the deskTop's. Returns the deskTop's
        // checksum from before the start, for Close.
        internal static uint Open(Geos128Bench bench, string program, int iconX, int iconY, int seconds)
        {
            uint deskTop = Watch(bench);
            Assert.That(bench.MovePointerTo(iconX, iconY), Is.True, "the pointer did not reach the icon of " + program);
            bench.MouseDoubleClick();
            bench.RunTicks(seconds * Geos128Bench.TicksPerSecond);
            uint opened = Watch(bench);
            string? picture = bench.Shot(program + " opened", "double click on the icon of " + program, opened != deskTop ? "the screen changed" : "the screen did NOT change");
            OsTestReport.Current?.Measure(program + ": the screen after the double click", "changed", opened != deskTop ? "changed" : "the same", opened != deskTop);
            Assert.That(opened, Is.Not.EqualTo(deskTop), program + " did not open. Picture: " + picture);
            return deskTop;
        }

        // Fails the test unless the watched part differs from what it was before the click
        // or key the caller sent.
        internal static void Answered(Geos128Bench bench, string program, string what, uint before)
        {
            uint after = Watch(bench);
            string? picture = bench.Shot(program + " answered", what, after != before ? "the screen changed" : "the screen did NOT change");
            OsTestReport.Current?.Measure(program + ": the screen after " + what, "changed", after != before ? "changed" : "the same", after != before);
            Assert.That(after, Is.Not.EqualTo(before), program + " did not answer " + what + ". Picture: " + picture);
        }

        // Clicks the place that closes a program and fails the test unless the watched part
        // of the screen is then the deskTop's again, dot for dot.
        internal static void Close(Geos128Bench bench, string program, string what, int x, int y, int seconds, uint deskTop)
        {
            Click(bench, x, y, seconds);
            uint closed = Watch(bench);
            string? picture = bench.Shot(program + " closed", "click on " + what, closed == deskTop ? "the deskTop as before" : "NOT the deskTop as before");
            OsTestReport.Current?.Measure(program + ": the screen after the click on " + what, "the deskTop as before the start", closed == deskTop ? "the deskTop as before" : "something else", closed == deskTop);
            Assert.That(closed, Is.EqualTo(deskTop), program + " did not close back to the deskTop. Picture: " + picture);
        }
    }
}
