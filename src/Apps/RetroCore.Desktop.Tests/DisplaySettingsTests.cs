//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System.IO;

using RetroCore.Machines.Base;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting.Config;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The global display setting: stored and read back, the three scaling modes' rectangles, and
    /// the pointer mapping inside a letterboxed or stretched picture.
    /// </summary>
    /// <remarks>
    /// Asked for 2026-10-24: every machine's picture should fill a resized or maximized window,
    /// with the usual emulator choices — keep aspect ratio (default), stretch, integer — and
    /// sharp pixels by default. The Mac's pointer is placed at an absolute position, so once the
    /// picture can sit anywhere in the window the mapping from window to guest pixel has to use
    /// the rectangle the picture is really drawn in; that is checked here at the edges, where an
    /// off-by-a-bar error shows.
    /// </remarks>
    [TestFixture]
    public class DisplaySettingsTests
    {
        /// <summary>A unique temp root per test, removed in teardown.</summary>
        private string _root = string.Empty;

        /// <summary>Creates a fresh temp root so no test touches the user's real config.</summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreDisplayTest_" + TestContext.CurrentContext.Test.ID);
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
            Directory.CreateDirectory(_root);
        }

        /// <summary>Removes the temp root.</summary>
        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_root)) Directory.Delete(_root, true);
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }

        /// <summary>A config service on the temp root, with no legacy file to migrate.</summary>
        /// <returns>The service.</returns>
        private RetroCoreConfigService NewService()
        {
            return new RetroCoreConfigService(_root, legacyPrefsPathOverride: Path.Combine(_root, "no-such-legacy.json"));
        }

        /// <summary>
        /// A fresh install draws whole pixel multiples with sharp pixels.
        /// </summary>
        [Test]
        public void NothingSaved_GivesIntegerAndSharpPixels()
        {
            RetroCoreConfigService config = NewService();

            Assert.That(config.GetDisplayScaling(), Is.EqualTo(DisplayScalingMode.Integer),
                "the default must be integer scaling: keep-aspect without smoothing draws uneven text.");
            Assert.That(config.GetDisplaySmoothing(), Is.False,
                "the default must be nearest-neighbour, so pixels stay sharp.");
        }

        /// <summary>
        /// Each mode and the smoothing choice survive a save and a fresh read from disk.
        /// </summary>
        /// <param name="mode">The mode to store.</param>
        /// <param name="smooth">The smoothing choice to store.</param>
        [TestCase(DisplayScalingMode.Fill, false)]
        [TestCase(DisplayScalingMode.Stretch, true)]
        [TestCase(DisplayScalingMode.Integer, false)]
        [TestCase(DisplayScalingMode.Integer, true)]
        public void TheSettingIsStoredAndReadBack(DisplayScalingMode mode, bool smooth)
        {
            NewService().SetDisplay(mode, smooth);

            RetroCoreConfigService reread = NewService();
            Assert.That(reread.GetDisplayScaling(), Is.EqualTo(mode), "the scaling mode did not survive a restart.");
            Assert.That(reread.GetDisplaySmoothing(), Is.EqualTo(smooth), "the smoothing choice did not survive a restart.");
        }

        /// <summary>
        /// Saving the display section does not lose the window section beside it.
        /// </summary>
        /// <remarks>
        /// Both live in the same global file; a setter that rebuilt the whole object would wipe
        /// the saved window size and maximized state.
        /// </remarks>
        [Test]
        public void SavingTheDisplay_KeepsTheWindowGeometry()
        {
            RetroCoreConfigService config = NewService();
            // A normal frame first, then maximized: SetWindow keeps the restored size only from
            // the normal state, by design, so this is how a real session leaves the file.
            config.SetWindow(900, 700, 10, 20, maximized: false);
            config.SetWindow(1920, 1080, 0, 0, maximized: true);
            config.SetDisplay(DisplayScalingMode.Stretch, false);

            RetroCoreConfigService reread = NewService();
            Assert.That(reread.Global.Window?.Maximized, Is.True, "the maximized state was lost.");
            Assert.That(reread.Global.Window?.Width, Is.EqualTo(900));
            Assert.That(reread.GetDisplayScaling(), Is.EqualTo(DisplayScalingMode.Stretch));
        }

        /// <summary>
        /// A hand-edited or unknown mode name reads as the default, never as an error.
        /// </summary>
        /// <param name="name">The text in the file.</param>
        /// <param name="expected">The mode it must read as.</param>
        [TestCase(null, DisplayScalingMode.Integer)]
        [TestCase("", DisplayScalingMode.Integer)]
        [TestCase("fit", DisplayScalingMode.Fill)]
        [TestCase("STRETCH", DisplayScalingMode.Stretch)]
        [TestCase(" integer ", DisplayScalingMode.Integer)]
        [TestCase("zoom", DisplayScalingMode.Integer)]
        public void ModeNames_ReadAsExpected(string? name, DisplayScalingMode expected)
        {
            Assert.That(DisplayScaling.ParseName(name), Is.EqualTo(expected));
        }

        /// <summary>
        /// A machine's own choice wins; a machine with none follows the global setting.
        /// </summary>
        [Test]
        public void MachineChoice_WinsOverTheGlobalSetting_OnlyWhenItMadeOne()
        {
            Assert.That(DisplayScaling.Resolve(DisplayScalingOption.Integer, DisplayScalingMode.Stretch),
                Is.EqualTo(DisplayScalingMode.Integer), "a Mac set to integer must stay integer.");
            Assert.That(DisplayScaling.Resolve(DisplayScalingOption.Fill, DisplayScalingMode.Integer),
                Is.EqualTo(DisplayScalingMode.Fill), "a Mac set to fill must stay fill.");
            Assert.That(DisplayScaling.Resolve(DisplayScalingOption.Stretch, DisplayScalingMode.Integer),
                Is.EqualTo(DisplayScalingMode.Stretch), "a machine set to stretch must stay stretch.");
            Assert.That(DisplayScaling.Resolve(DisplayScalingOption.HostDefault, DisplayScalingMode.Stretch),
                Is.EqualTo(DisplayScalingMode.Stretch), "a machine left at default follows the global setting.");
            Assert.That(DisplayScaling.Resolve(null, DisplayScalingMode.Integer),
                Is.EqualTo(DisplayScalingMode.Integer), "no machine at all follows the global setting.");
        }

        /// <summary>
        /// A machine with nothing saved answers "default", so the global setting reaches it; its
        /// own display-scaling choice then wins.
        /// </summary>
        /// <remarks>
        /// The base value used to be "integer", which meant the global setting could never apply
        /// to any machine. Checked on a real machine object, not on the constant. The Sun-3 had no
        /// option of its own until display-scaling moved onto MachineBase.
        /// </remarks>
        [Test]
        public void ASun3_FollowsTheGlobalSetting_UntilItsOwnOptionIsSet()
        {
            RetroCore.Machines.Sun3.Sun3Machine sun = new RetroCore.Machines.Sun3.Sun3Machine("60", new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });

            Assert.That(sun.DisplayScalingModeName, Is.EqualTo(DisplayScalingOption.HostDefault));
            Assert.That(DisplayScaling.Resolve(sun.DisplayScalingModeName, DisplayScalingMode.Stretch),
                Is.EqualTo(DisplayScalingMode.Stretch));

            sun.ApplyHostDisplayOptions(new[] { "--display-scaling=integer" });
            Assert.That(DisplayScaling.Resolve(sun.DisplayScalingModeName, DisplayScalingMode.Fill),
                Is.EqualTo(DisplayScalingMode.Integer), "the Sun-3's own choice must win over the global setting.");
        }

        /// <summary>
        /// A Mac with nothing saved follows the global setting too.
        /// </summary>
        [Test]
        public void AMacWithNothingSaved_FollowsTheGlobalSetting()
        {
            RetroCore.Machines.MacClassic.MacClassicMachine mac =
                new RetroCore.Machines.MacClassic.MacClassicMachine(
                    "Plus", RetroCore.Machines.MacClassic.MacFloppyMode.PatchedRom);
            mac.ApplyHostDisplayOptions(System.Array.Empty<string>());

            Assert.That(DisplayScaling.Resolve(mac.DisplayScalingModeName, DisplayScalingMode.Stretch),
                Is.EqualTo(DisplayScalingMode.Stretch));

            // The host applies display-scaling through MachineBase for every machine, the Mac
            // included; the Mac's own ConfigureFromArgs no longer reads it.
            mac.ApplyHostDisplayOptions(new[] { "--display-scaling=integer" });
            Assert.That(DisplayScaling.Resolve(mac.DisplayScalingModeName, DisplayScalingMode.Stretch),
                Is.EqualTo(DisplayScalingMode.Integer), "an explicit Mac choice must still win.");
        }

        /// <summary>
        /// Keep aspect ratio: a 4:3 picture in a 16:10 window touches top and bottom, bars left and right.
        /// </summary>
        [Test]
        public void KeepAspect_Letterboxes()
        {
            Assert.That(DisplayScaling.Compute(640, 480, 1, 1, 1280, 800, DisplayScalingMode.Fill,
                out double scaleX, out double scaleY, out double offsetX, out double offsetY), Is.True);

            Assert.That(scaleX, Is.EqualTo(scaleY).Within(1e-9), "keep-aspect must scale both axes alike.");
            Assert.That(480 * scaleY, Is.EqualTo(800).Within(1e-9), "it must reach top and bottom.");
            Assert.That(offsetY, Is.EqualTo(0).Within(1e-9));
            Assert.That(offsetX, Is.EqualTo((1280 - (640 * scaleX)) / 2.0).Within(1e-9), "bars must be equal both sides.");
            Assert.That(offsetX, Is.GreaterThan(0));
        }

        /// <summary>
        /// Stretch: every edge touched, each axis on its own, no offset.
        /// </summary>
        [Test]
        public void Stretch_FillsEveryEdge()
        {
            Assert.That(DisplayScaling.Compute(640, 480, 1, 1, 1280, 800, DisplayScalingMode.Stretch,
                out double scaleX, out double scaleY, out double offsetX, out double offsetY), Is.True);

            Assert.That(640 * scaleX, Is.EqualTo(1280).Within(1e-9));
            Assert.That(480 * scaleY, Is.EqualTo(800).Within(1e-9));
            Assert.That(offsetX, Is.Zero);
            Assert.That(offsetY, Is.Zero);
            Assert.That(scaleX, Is.Not.EqualTo(scaleY), "a 4:3 source in a 16:10 window must come out wider.");
        }

        /// <summary>
        /// Stretch ignores the pixel-aspect factors: the shape comes from the window alone.
        /// </summary>
        [Test]
        public void Stretch_IgnoresTheAspectFactors()
        {
            DisplayScaling.Compute(320, 200, 2, 1, 1000, 600, DisplayScalingMode.Stretch,
                out double scaleX, out double scaleY, out _, out _);

            Assert.That(320 * scaleX, Is.EqualTo(1000).Within(1e-9));
            Assert.That(200 * scaleY, Is.EqualTo(600).Within(1e-9));
        }

        /// <summary>
        /// Integer: a whole number of host pixels per guest pixel, centred.
        /// </summary>
        [Test]
        public void Integer_UsesWholeSteps()
        {
            DisplayScaling.Compute(512, 342, 1, 1, 1280, 800, DisplayScalingMode.Integer,
                out double scaleX, out double scaleY, out double offsetX, out double offsetY);

            Assert.That(scaleX, Is.EqualTo(2.0), "1280 / 512 = 2.5 and 800 / 342 = 2.34, so two whole steps.");
            Assert.That(scaleY, Is.EqualTo(2.0));
            Assert.That(offsetX, Is.EqualTo((1280 - 1024) / 2.0));
            Assert.That(offsetY, Is.EqualTo((800 - 684) / 2.0));
        }

        /// <summary>
        /// Under letterbox, the pointer maps through the drawn rectangle, not the whole control.
        /// </summary>
        /// <remarks>
        /// Uses the same two pieces the display control uses — <see cref="DisplayScaling.Compute"/>
        /// for the rectangle and <see cref="GuestPixelMapping.ToGuestPixel"/> for the position — at
        /// the four places that go wrong first: the left bar, the first pixel, the centre, and the
        /// last pixel. The Mac Plus screen in a 16:10 window is the case that letterboxes.
        /// </remarks>
        [Test]
        public void PointerMapping_UnderLetterbox_UsesTheDrawnRectangle()
        {
            const int GuestWidth = 512;
            const int GuestHeight = 342;

            DisplayScaling.Compute(GuestWidth, GuestHeight, 1, 1, 1280, 800, DisplayScalingMode.Fill,
                out double scaleX, out double scaleY, out double offsetX, out double offsetY);

            // 512/342 is 1.497 and 1280/800 is 1.6: the window is the wider shape, so the picture is
            // limited by height and the bars are left and right.
            Assert.That(offsetX, Is.GreaterThan(0), "this geometry must letterbox left and right.");

            int barX = GuestPixelMapping.ToGuestPixel(offsetX / 2.0, offsetX, scaleX);
            Assert.That(barX, Is.LessThan(0), "a point in the left bar is before the picture, not on pixel 0.");

            int firstX = GuestPixelMapping.ToGuestPixel(offsetX + 0.01, offsetX, scaleX);
            int firstY = GuestPixelMapping.ToGuestPixel(offsetY + 0.01, offsetY, scaleY);
            Assert.That(firstX, Is.Zero, "the first drawn column must be guest column 0.");
            Assert.That(firstY, Is.Zero, "the first drawn row must be guest row 0.");

            int centreX = GuestPixelMapping.ToGuestPixel(640.01, offsetX, scaleX);
            int centreY = GuestPixelMapping.ToGuestPixel(400.01, offsetY, scaleY);
            Assert.That(centreX, Is.EqualTo(GuestWidth / 2), "the window centre must be the guest centre.");
            Assert.That(centreY, Is.EqualTo(GuestHeight / 2));

            int lastX = GuestPixelMapping.ToGuestPixel(offsetX + (GuestWidth * scaleX) - 0.01, offsetX, scaleX);
            int lastY = GuestPixelMapping.ToGuestPixel(offsetY + (GuestHeight * scaleY) - 0.01, offsetY, scaleY);
            Assert.That(lastX, Is.EqualTo(GuestWidth - 1), "the last drawn column must be the last guest column.");
            Assert.That(lastY, Is.EqualTo(GuestHeight - 1), "the last drawn row must be the last guest row.");

            int pastX = GuestPixelMapping.ToGuestPixel(1279.0, offsetX, scaleX);
            Assert.That(pastX, Is.GreaterThanOrEqualTo(GuestWidth), "a point in the right bar is past the picture.");
        }

        /// <summary>
        /// Under stretch, the two axes map with their own scales and both edges are reachable.
        /// </summary>
        [Test]
        public void PointerMapping_UnderStretch_UsesEachAxisScale()
        {
            DisplayScaling.Compute(512, 342, 1, 1, 1280, 800, DisplayScalingMode.Stretch,
                out double scaleX, out double scaleY, out double offsetX, out double offsetY);

            Assert.That(GuestPixelMapping.ToGuestPixel(0.01, offsetX, scaleX), Is.Zero);
            Assert.That(GuestPixelMapping.ToGuestPixel(1279.99, offsetX, scaleX), Is.EqualTo(511));
            Assert.That(GuestPixelMapping.ToGuestPixel(799.99, offsetY, scaleY), Is.EqualTo(341));
            Assert.That(GuestPixelMapping.ToGuestPixel(400.5, offsetY, scaleY), Is.EqualTo(171));
        }

        /// <summary>
        /// Every machine carries the display-scaling option exactly once: the Macintosh models
        /// that used to declare their own, a machine with options of its own, and one without.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        [TestCase(typeof(RetroCore.Machines.MacClassic.MacClassicMachine))]
        [TestCase(typeof(RetroCore.Machines.MacIIci.MacIIciMachine))]
        [TestCase(typeof(RetroCore.Machines.Sun3.Sun3Machine))]
        [TestCase(typeof(RetroCore.Machines.Sun2.Sun2Machine))]
        public void EveryMachine_OffersDisplayScaling_Once(System.Type machineType)
        {
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.MachineOptionDescriptor> options =
                RetroCore.Abstractions.Machines.MachineOptionParser.GetOptions(machineType);
            int found = 0;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == DisplayScalingOption.OptionName) found++;
            }
            Assert.That(found, Is.EqualTo(1), machineType.Name + " must offer display-scaling exactly once.");
        }

        /// <summary>
        /// The screens option reaches exactly the machines with more than one screen, through the
        /// interface that says so: the C128 and the Sun-3/60, never a single-screen machine. The
        /// Sun-3/60 shows its built-in screen and the card in its P4 connector at the same time.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        /// <param name="expected">How many times the option must be listed.</param>
        [TestCase(typeof(RetroCore.Machines.C128.C128Machine), 1)]
        [TestCase(typeof(RetroCore.Machines.Sun3.Sun3Machine), 1)]
        [TestCase(typeof(RetroCore.Machines.Sun2.Sun2Machine), 0)]
        [TestCase(typeof(RetroCore.Machines.MacClassic.MacClassicMachine), 0)]
        public void ScreensOption_IsOnMultiScreenMachinesOnly(System.Type machineType, int expected)
        {
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.MachineOptionDescriptor> options =
                RetroCore.Abstractions.Machines.MachineOptionParser.GetOptions(machineType);
            int found = 0;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == ScreenLayoutOption.OptionName) found++;
            }
            Assert.That(found, Is.EqualTo(expected), machineType.Name);
        }

        /// <summary>
        /// The machine keeps the screens choice for the host, tabs when nothing is saved.
        /// </summary>
        /// <param name="arg">The argument, or null for none.</param>
        /// <param name="expected">The layout the machine must report.</param>
        [TestCase(null, "tabs")]
        [TestCase("--screens=windows", "windows")]
        [TestCase("--screens=TABS", "tabs")]
        [TestCase("--screens=sideways", "tabs")]
        public void ScreensOption_IsKeptOnTheMachine(string? arg, string expected)
        {
            RetroCore.Machines.Sun3.Sun3Machine sun = new RetroCore.Machines.Sun3.Sun3Machine("60", new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
            sun.ApplyHostDisplayOptions(new[] { "--screens=windows" });
            sun.ApplyHostDisplayOptions(arg == null ? new string[0] : new[] { arg });
            Assert.That(sun.ScreenLayoutName, Is.EqualTo(expected));
        }

        /// <summary>
        /// The option reads all four values, and a missing option leaves the host default.
        /// </summary>
        /// <param name="arg">The argument as the Configure dialog builds it, or null for none.</param>
        /// <param name="expected">The value the machine must report.</param>
        [TestCase("--display-scaling=integer", "integer")]
        [TestCase("--display-scaling=fill", "fill")]
        [TestCase("--display-scaling=STRETCH", "stretch")]
        [TestCase("--display-scaling=default", "default")]
        [TestCase(null, "default")]
        public void DisplayScalingOption_ReadsEveryValue(string? arg, string expected)
        {
            string[] args = arg == null ? new string[0] : new[] { arg };
            Assert.That(DisplayScalingOption.Parse(args, DisplayScalingOption.HostDefault), Is.EqualTo(expected));
        }
    }
}
