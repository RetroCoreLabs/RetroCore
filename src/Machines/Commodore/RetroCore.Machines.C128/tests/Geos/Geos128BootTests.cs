//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

using NUnit.Framework;

using RetroCore.Abstractions.Controllers;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// Boots GEOS 128 from its own boot disk in a real-ROM 1571 and checks that the deskTop is on
    /// the screen. Long tests: run by name. Each writes a report with pictures of both displays
    /// after every step (see <see cref="Geos128Bench"/>).
    /// </summary>
    /// <remarks>
    /// What the boot does, and how far it gets today: <c>GEOS128.md</c> in the C128 package.
    /// </remarks>
    [TestFixture]
    public sealed class Geos128BootTests
    {
        private const string WhyExplicit = "Long: boots GEOS 128 from the real disk set in a real-ROM 1571. Needs the C128 and 1571 ROMs and the GEOS 128 disks in the data folder.";

        /// <summary>
        /// 40/80 key down: GEOS 128 draws its deskTop on the 80-column (VDC) screen, 640x200.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Boots_To_DeskTop_80Columns()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            using Geos128Bench bench = new Geos128Bench(options);
            BootAndCheck(bench, 80);
        }

        /// <summary>
        /// The 80-column boot on the US KERNAL (318020-05), asked for by checksum.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Boots_To_DeskTop_80Columns_UsKernal()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.KernalSha1 = C128TestSupport.UsKernalSha1;
            using Geos128Bench bench = new Geos128Bench(options);
            BootAndCheck(bench, 80);
        }

        /// <summary>
        /// The 80-column boot on the Norwegian KERNAL (325177-02), asked for by checksum.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Boots_To_DeskTop_80Columns_NorwegianKernal()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.KernalSha1 = C128TestSupport.NorwegianKernalSha1;
            using Geos128Bench bench = new Geos128Bench(options);
            BootAndCheck(bench, 80);
        }

        /// <summary>
        /// 40/80 key up: GEOS 128 draws its deskTop on the 40-column (VIC) screen, 320x200.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Boots_To_DeskTop_40Columns()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 40;
            using Geos128Bench bench = new Geos128Bench(options);
            BootAndCheck(bench, 40);
        }

        /// <summary>
        /// The same boot with the fast serial (burst) lines not wired: the KERNAL then loads
        /// <c>GEOBOOT128</c> (152 blocks) with the slow serial protocol, as from a 1541. GEOS's
        /// own disk code does not use burst either way (GEOS128.md), so only the first part of
        /// the boot differs.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Boots_To_DeskTop_80Columns_BurstNotWired()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.WireBurst = false;
            // 38 KB at the slow protocol's few hundred bytes a second is about two minutes more.
            options.DeadlineTicks = 420 * Geos128Bench.TicksPerSecond;
            using Geos128Bench bench = new Geos128Bench(options);
            BootAndCheck(bench, 80);
        }

        /// <summary>
        /// The boot from a real-ROM 1541 as device 8, the drive <c>READ128.TXT</c> on the disk
        /// names (1541 and 1541-II). A 1541 has no burst lines, so the KERNAL loads
        /// <c>GEOBOOT128</c> with the slow serial protocol, as in
        /// <see cref="Geos128_Boots_To_DeskTop_80Columns_BurstNotWired"/>.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_Boots_To_DeskTop_80Columns_From1541()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            options.DriveKind = RetroCore.Devices.IEC.IecDeviceFactory.KindLle1541;
            options.DeadlineTicks = 420 * Geos128Bench.TicksPerSecond;
            using Geos128Bench bench = new Geos128Bench(options);
            BootAndCheck(bench, 80);
        }

        /// <summary>
        /// The deskTop is alive, not only drawn: with the pointer where the boot leaves it (the
        /// top left corner, on the word <c>geos</c> of the menu bar), a press of the joystick
        /// button in control port 1 opens the geos menu, so the picture under that word changes
        /// and stays changed.
        /// </summary>
        [Test]
        [Explicit(WhyExplicit)]
        public void Geos128_DeskTop_JoystickButton_OpensTheGeosMenu_80Columns()
        {
            Geos128BenchOptions options = new Geos128BenchOptions();
            options.Columns = 80;
            using Geos128Bench bench = new Geos128Bench(options);
            try
            {
                bench.StartGeosFromBasic();
                bench.RunSteps(AtRest);
                Geos128DeskTopCheck deskTop = Geos128DeskTopCheck.On80(bench);
                Assert.That(deskTop.Passed, Is.True, "the boot did not reach the deskTop, so the button cannot be tried. Found: " + deskTop.Found);

                // The part of the screen under the word "geos": 96 pixels wide, from just under
                // the menu bar (14 lines high) down to line 100.
                int width;
                int height;
                uint[] before = bench.CaptureVdc(out width, out height)!;
                uint underBefore = Geos128DeskTopCheck.ShapeChecksum(before, width, 0, 14, 96, 86);

                // A quarter of a second: several of GEOS's 50-a-second input scans.
                bench.HoldJoystick(ControllerDirections.None, fire: true, Geos128Bench.TicksPerSecond / 4);
                bench.RunTicks(Geos128Bench.TicksPerSecond);
                Geos128Sample afterClick = bench.TakeSample("after button");
                uint[] after = bench.CaptureVdc(out width, out height)!;
                uint underAfter = Geos128DeskTopCheck.ShapeChecksum(after, width, 0, 14, 96, 86);

                bool changed = underAfter != underBefore;
                OsTestReport.Current?.Step("joystick button, control port 1, 0.25 s", changed ? "the picture under 'geos' changed" : "the picture under 'geos' did not change", afterClick.VdcPicture);
                OsTestReport.Current?.Measure("picture under the word geos after the button",
                    "not $" + underBefore.ToString("X8", CultureInfo.InvariantCulture) + " (its checksum before the button)",
                    "$" + underAfter.ToString("X8", CultureInfo.InvariantCulture), changed);
                Assert.That(changed, Is.True, "the joystick button on control port 1 changed nothing under the word geos: no menu opened. Picture: " + afterClick.VdcPicture);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        // ── Private methods ──

        private static void BootAndCheck(Geos128Bench bench, int columns)
        {
            try
            {
                bench.StartGeosFromBasic();

                // Run until nothing changes any more (or the deadline), then judge the picture.
                bool cameToRest = bench.RunSteps(columns == 80 ? CheckedAtRest80 : CheckedAtRest40);

                // When did the deskTop check first pass? On every sample before that it failed,
                // which is the proof that the check tells the deskTop from the screens before it.
                Geos128Sample last = bench.Samples[bench.Samples.Count - 1];
                Geos128DeskTopCheck check = columns == 80 ? Geos128DeskTopCheck.On80(bench) : Geos128DeskTopCheck.On40(bench);
                OsTestReport? report = OsTestReport.Current;
                report?.Measure("deskTop picture on the " + columns.ToString(CultureInfo.InvariantCulture) + "-column screen",
                    Geos128DeskTopCheck.Expected, check.Found, check.Passed);
                int firstPass = 0;
                for (int i = 0; i < bench.Samples.Count && firstPass == 0; i++)
                {
                    if (bench.Samples[i].PictureCheck == "yes")
                    {
                        firstPass = bench.Samples[i].Step;
                    }
                }
                report?.Note(firstPass == 0
                    ? "The deskTop check passed on no sample."
                    : "The deskTop check first passed on sample " + firstPass.ToString(CultureInfo.InvariantCulture) + " and failed on every sample before it.");
                report?.Note(cameToRest
                    ? "The run ended because the machine came to rest (same pictures, silent serial bus, three steps in a row)."
                    : "The run ended at the deadline; the machine was still changing.");
                Assert.That(check.Passed, Is.True,
                    "GEOS 128 did not reach the deskTop on the " + columns.ToString(CultureInfo.InvariantCulture) + "-column screen. "
                    + "Wanted: " + Geos128DeskTopCheck.Expected + ". Found: " + check.Found + ". Last sample: " + Geos128Bench.Describe(last)
                    + ". Pictures: " + bench.PictureFolder);
            }
            finally
            {
                bench.WriteSamplesToReport();
            }
        }

        // The stop rule of the boot tests: writes the outcome of the deskTop check into the newest
        // sample (for the table), and stops at rest.
        private static bool CheckedAtRest80(Geos128Bench bench)
        {
            bench.Samples[bench.Samples.Count - 1].PictureCheck = Geos128DeskTopCheck.On80(bench).Passed ? "yes" : "no";
            return bench.AtRest(3);
        }

        private static bool CheckedAtRest40(Geos128Bench bench)
        {
            bench.Samples[bench.Samples.Count - 1].PictureCheck = Geos128DeskTopCheck.On40(bench).Passed ? "yes" : "no";
            return bench.AtRest(3);
        }

        // Three steps in a row with the same pictures and a silent serial bus.
        private static bool AtRest(Geos128Bench bench)
        {
            return bench.AtRest(3);
        }
    }
}
