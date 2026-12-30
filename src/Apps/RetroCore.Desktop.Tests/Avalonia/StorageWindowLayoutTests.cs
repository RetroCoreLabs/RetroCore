//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Desktop.Themes;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Storage / Disks window must lay its drives out in real columns and follow the app theme.
    /// </summary>
    /// <remarks>
    /// <para><b>The defects these pin</b></para>
    /// Every drive used to build its own small grid inside a stack panel. A grid shares column
    /// widths only with itself, so the Mount, Folder and Eject buttons and the read-only checkbox
    /// landed at a different X on every row, decided by how long that row's image name happened to
    /// be. The fake machine below is built for exactly that: one drive carries a very long image
    /// name and another is empty, so a per-row layout cannot possibly line them up.
    ///
    /// <para>The window also read Fluent's own <c>TextFillColorSecondaryBrush</c> once in the
    /// constructor and stored it in a field, so it kept the same shade whichever RetroCore theme
    /// was applied. A render test cannot see that; only comparing a colour across two themes can.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class StorageWindowLayoutTests
    {
        /// <summary>How wide the window is measured and arranged in these tests.</summary>
        private const double TestWidth = 1000.0;

        /// <summary>How tall the window is measured and arranged in these tests.</summary>
        private const double TestHeight = 640.0;

        /// <summary>
        /// Puts the shared theme back to Dark.
        /// </summary>
        /// <remarks>
        /// The theming tests switch the whole application's theme, which is state shared with
        /// every other fixture in the run. Leaving Amber CRT or Light applied would silently
        /// change what the later render tests look at. Never persisted, so the user's own
        /// preferences file is untouched.
        /// </remarks>
        private static void RestoreTheDefaultTheme()
        {
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
        }

        /// <summary>Pumps the dispatcher so posted UI work runs.</summary>
        /// <param name="milliseconds">
        /// How long to pump, in milliseconds.
        /// </param>
        private static void PumpFor(int milliseconds)
        {
            System.DateTime end = System.DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (System.DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }

        /// <summary>Reads the left edge of a control in window coordinates.</summary>
        /// <param name="control">
        /// The control to locate.
        /// </param>
        /// <param name="window">
        /// The window the coordinate is relative to.
        /// </param>
        /// <returns>
        /// The X coordinate of the control's left edge.
        /// </returns>
        private static double LeftEdge(Control control, Window window)
        {
            Point? point = control.TranslatePoint(new Point(0, 0), window);
            Assert.That(point, Is.Not.Null, "The control is not in the window's visual tree, so it never realised.");
            return point!.Value.X;
        }

        /// <summary>Opens the window over the fake machine and lays it out.</summary>
        /// <returns>
        /// The realised window; the caller closes it.
        /// </returns>
        private static StorageWindow ShowWindow()
        {
            StorageWindow window = new StorageWindow(new FakeMountableMachine());
            window.Show();
            window.Measure(new Size(TestWidth, TestHeight));
            window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
            PumpFor(200);
            return window;
        }

        /// <summary>
        /// A drive that takes only folders has the folder button and no button for a file: one floppy, two IDE disks and
        /// the folder drive of the Amiga 1200.
        /// </summary>
        [AvaloniaTest]
        public void ADriveForFoldersOnly_HasNoFileButton()
        {
            StorageWindow window = new StorageWindow(new RetroCore.Machines.Amiga.Amiga1200Machine(new byte[0x80000]));
            window.Show();
            PumpFor(200);
            try
            {
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Mount…").Count, Is.EqualTo(3));
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Folder…").Count, Is.EqualTo(1));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The window opens and realises one row per drive, with the mount state on each.
        /// </summary>
        [AvaloniaTest]
        public void TheWindowRealisesARowForEveryDrive()
        {
            StorageWindow window = ShowWindow();
            try
            {
                List<Button> eject = LogicalTreeSearch.ButtonsCaptioned(window, "Eject");
                List<CheckBox> readOnly = new List<CheckBox>();
                LogicalTreeSearch.Collect(window, readOnly);

                TestContext.Out.WriteLine("eject buttons: " + eject.Count + ", read-only boxes: " + readOnly.Count);

                // Two floppy units, four SCSI targets, one folder-mount drive.
                Assert.That(eject.Count, Is.EqualTo(FakeMountableMachine.TotalUnits),
                    "One Eject button per drive is expected; the fake machine declares "
                    + FakeMountableMachine.TotalUnits + " drives across its slots.");
                Assert.That(readOnly.Count, Is.EqualTo(FakeMountableMachine.TotalUnits),
                    "One read-only toggle per drive is expected.");

                // A mounted drive offers Change, an empty one offers Mount.
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Change…").Count, Is.EqualTo(1),
                    "Exactly one drive is mounted in the fake machine, so exactly one row says Change.");
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Mount…").Count, Is.EqualTo(FakeMountableMachine.TotalUnits - 1),
                    "Every unmounted drive offers Mount.");
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Folder…").Count, Is.EqualTo(1),
                    "Only the folder-capable slot offers a folder picker.");

                // The long image name must actually be on screen, not silently dropped.
                List<TextBlock> texts = new List<TextBlock>();
                LogicalTreeSearch.Collect(window, texts);
                bool sawLongName = false;
                for (int i = 0; i < texts.Count; i++)
                {
                    string? t = texts[i].Text;
                    if (t != null && t.Contains(FakeMountableMachine.LongImageName))
                    {
                        sawLongName = true;
                    }
                }

                Assert.That(sawLongName, Is.True, "The mounted image's name is not shown anywhere.");
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>
        /// Every action control sits in a real column, so the buttons and the read-only box line
        /// up down the window whatever the rows contain.
        /// </summary>
        /// <remarks>
        /// This is the alignment defect itself. With the old per-row grids the row carrying the
        /// long image name pushed its buttons hundreds of pixels right of the empty rows.
        /// </remarks>
        [AvaloniaTest]
        public void TheActionControlsAllShareOneColumnX()
        {
            StorageWindow window = ShowWindow();
            try
            {
                List<CheckBox> readOnly = new List<CheckBox>();
                LogicalTreeSearch.Collect(window, readOnly);
                List<Button> eject = LogicalTreeSearch.ButtonsCaptioned(window, "Eject");

                Assert.That(readOnly.Count, Is.GreaterThan(2), "Too few rows to prove anything about alignment.");
                Assert.That(eject.Count, Is.EqualTo(readOnly.Count));

                double accessX = LeftEdge(readOnly[0], window);
                for (int i = 1; i < readOnly.Count; i++)
                {
                    double x = LeftEdge(readOnly[i], window);
                    TestContext.Out.WriteLine("read-only row " + i + " x=" + x);
                    Assert.That(x, Is.EqualTo(accessX).Within(0.5),
                        "Read-only toggle on row " + i + " is at x=" + x + " but row 0 is at x=" + accessX
                        + ". The rows are laying out independently again instead of sharing the table's columns.");
                }

                double ejectX = LeftEdge(eject[0], window);
                for (int i = 1; i < eject.Count; i++)
                {
                    double x = LeftEdge(eject[i], window);
                    TestContext.Out.WriteLine("eject row " + i + " x=" + x);
                    Assert.That(x, Is.EqualTo(ejectX).Within(0.5),
                        "Eject button on row " + i + " is at x=" + x + " but row 0 is at x=" + ejectX
                        + ". A row with a folder button or a long image name must not shift the Eject column.");
                }

                // Prove the columns are ordered as intended rather than collapsed on top of
                // each other, which would make the equality above pass for the wrong reason.
                Assert.That(ejectX, Is.GreaterThan(accessX),
                    "Eject must sit to the right of the read-only toggle.");

                // And prove the window really is wide enough: nothing may hang off the edge.
                double rightEdge = ejectX + eject[0].Bounds.Width;
                TestContext.Out.WriteLine("right edge of the Eject column: " + rightEdge + " of " + TestWidth);
                Assert.That(rightEdge, Is.LessThanOrEqualTo(TestWidth),
                    "The Eject column is clipped off the right edge at the window's default width.");
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>
        /// The window opens wide enough to show its columns, and says so through its own
        /// default and minimum size rather than relying on the user to stretch it.
        /// </summary>
        [AvaloniaTest]
        public void TheWindowOpensWideEnoughToShowEverything()
        {
            StorageWindow window = new StorageWindow(new FakeMountableMachine());
            try
            {
                Assert.That(window.Width, Is.GreaterThanOrEqualTo(900),
                    "The default width must fit the drive, media, access and three action columns.");
                Assert.That(window.MinWidth, Is.GreaterThanOrEqualTo(700),
                    "Shrinking the window past this would clip the action columns again.");
                Assert.That(window.MinHeight, Is.GreaterThan(0), "A minimum height must be set.");
                Assert.That(window.CanResize, Is.True, "The user must still be able to resize it.");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The window paints with the RetroCore theme brushes, so it changes with the theme.
        /// </summary>
        /// <remarks>
        /// Asserting the background merely "is set" would pass on the hardcoded palette this
        /// replaces. The colour is compared across two themes and then pinned to the brush the
        /// theme itself publishes.
        /// </remarks>
        [AvaloniaTest]
        public void TheWindowBackgroundFollowsTheSelectedTheme()
        {
            try
            {
                CheckTheWindowBackgroundFollowsTheSelectedTheme();
            }
            finally
            {
                RestoreTheDefaultTheme();
            }
        }

        /// <summary>The body of <see cref="TheWindowBackgroundFollowsTheSelectedTheme"/>.</summary>
        private static void CheckTheWindowBackgroundFollowsTheSelectedTheme()
        {
            Color dark = BackgroundUnder(BuiltInThemes.Dark);
            Color light = BackgroundUnder(BuiltInThemes.Light);

            TestContext.Out.WriteLine("dark background : " + dark);
            TestContext.Out.WriteLine("light background: " + light);

            Assert.That(dark, Is.Not.EqualTo(light),
                "The Storage window painted the same under Dark and Light, so it is not reading "
                + "RetroCore's theme brushes at all.");

            // Stronger than "it changed": it must be the brush the theme actually publishes.
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            Application? app = Application.Current;
            Assert.That(app, Is.Not.Null);
            Assert.That(app!.Resources.TryGetResource("WindowBackgroundBrush", app.ActualThemeVariant, out object? expected),
                Is.True, "The theme must publish WindowBackgroundBrush.");
            Assert.That(expected, Is.InstanceOf<ISolidColorBrush>());
            Assert.That(BackgroundUnder(BuiltInThemes.Dark), Is.EqualTo(((ISolidColorBrush)expected!).Color),
                "The window must paint with WindowBackgroundBrush, not some other colour that merely "
                + "happens to differ between themes.");
        }

        /// <summary>
        /// The secondary text in the window follows the theme too, not a captured Fluent brush.
        /// </summary>
        /// <remarks>
        /// Comparing Dark against Light is not enough here: Fluent's own secondary-text brush also
        /// changes between those two, so the old code passed that check while still ignoring every
        /// RetroCore theme. Amber CRT is a RetroCore-only theme with no Fluent counterpart, and the
        /// colour is pinned to the brush the theme itself publishes.
        /// </remarks>
        [AvaloniaTest]
        public void TheHintTextFollowsTheSelectedTheme()
        {
            try
            {
                CheckTheHintTextFollowsTheSelectedTheme();
            }
            finally
            {
                RestoreTheDefaultTheme();
            }
        }

        /// <summary>The body of <see cref="TheHintTextFollowsTheSelectedTheme"/>.</summary>
        private static void CheckTheHintTextFollowsTheSelectedTheme()
        {
            Color dark = HintColourUnder(BuiltInThemes.Dark);
            Color amber = HintColourUnder(BuiltInThemes.AmberCrt);

            TestContext.Out.WriteLine("dark hint : " + dark);
            TestContext.Out.WriteLine("amber hint: " + amber);

            Assert.That(dark, Is.Not.EqualTo(amber),
                "The hint text is the same colour under Dark and Amber CRT. That is the old bug: the "
                + "muted brush was resolved once in the constructor from Fluent's palette and kept "
                + "in a field, so a RetroCore theme change could never reach it.");

            // Stronger than "it changed": it must be the brush the theme actually publishes.
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.AmberCrt, persist: false);
            Application? app = Application.Current;
            Assert.That(app, Is.Not.Null);
            Assert.That(app!.Resources.TryGetResource("SecondaryTextBrush", app.ActualThemeVariant, out object? expected),
                Is.True, "The theme must publish SecondaryTextBrush.");
            Assert.That(expected, Is.InstanceOf<ISolidColorBrush>());
            Assert.That(HintColourUnder(BuiltInThemes.AmberCrt), Is.EqualTo(((ISolidColorBrush)expected!).Color),
                "The muted text must come from SecondaryTextBrush, not from Fluent's own palette.");
        }

        /// <summary>
        /// Opening the debugger must not split the app into two themes, so the Storage window's
        /// buttons stay readable on its ground.
        /// </summary>
        /// <remarks>
        /// <para><b>The defect this pins</b></para>
        /// <para>The debugger window's view model applied the debugger's own saved theme ("dark" by
        /// default) to <c>Application.RequestedThemeVariant</c> every time it opened, behind
        /// <see cref="ThemeManager"/>'s back. With Light picked in Preferences, Fluent's button and
        /// checkbox templates then drew Dark (near-white text, pale fill) while the RetroCore brushes,
        /// the window ground and the row stripes, stayed Light. The Mount, Eject and Set buttons
        /// were white on white. Nothing put the two back together until a theme was picked again,
        /// so a power cycle or a cartridge change did not help.</para>
        /// <para>Run under Light AND Dark: a theme of the debugger's own differs from one of the two.</para>
        /// </remarks>
        [AvaloniaTest]
        public void OpeningTheDebuggerKeepsTheButtonsReadable()
        {
            try
            {
                CheckOpeningTheDebuggerKeepsTheButtonsReadable(BuiltInThemes.Light);
                CheckOpeningTheDebuggerKeepsTheButtonsReadable(BuiltInThemes.Dark);
            }
            finally
            {
                RestoreTheDefaultTheme();
            }
        }

        /// <summary>The body of <see cref="OpeningTheDebuggerKeepsTheButtonsReadable"/> for one theme.</summary>
        /// <param name="theme">
        /// The theme picked in Preferences.
        /// </param>
        private static void CheckOpeningTheDebuggerKeepsTheButtonsReadable(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);
            Application? app = Application.Current;
            Assert.That(app, Is.Not.Null);
            global::Avalonia.Styling.ThemeVariant? before = app!.RequestedThemeVariant;

            // Mock mode: no engine, no refresh timer. Its settings are in the test run's folder
            // (DebuggerSettingsForTests), not the user's.
            RetroCore.Desktop.Debugger.ViewModels.DebuggerWindowViewModel debugger =
                new RetroCore.Desktop.Debugger.ViewModels.DebuggerWindowViewModel();
            Assert.That(debugger.Layout, Is.Not.Null, "The debugger view model did not build its layout.");

            Assert.That(ThemeManager.Instance.CurrentTheme, Is.SameAs(theme),
                "Opening the debugger changed the app theme picked in Preferences.");
            Assert.That(app.RequestedThemeVariant, Is.EqualTo(before),
                "Opening the debugger changed the Fluent theme variant without changing the RetroCore "
                + "brushes, so the two now describe different themes.");

            StorageWindow window = ShowWindow();
            try
            {
                Assert.That(window.Background, Is.InstanceOf<ISolidColorBrush>());
                Color ground = ((ISolidColorBrush)window.Background!).Color;

                List<Button> mount = LogicalTreeSearch.ButtonsCaptioned(window, "Mount…");
                Assert.That(mount.Count, Is.GreaterThan(0), "No Mount button to check.");
                Assert.That(mount[0].Foreground, Is.InstanceOf<ISolidColorBrush>(),
                    "The Mount button has no solid text brush to measure.");
                Color text = ((ISolidColorBrush)mount[0].Foreground!).Color;

                double groundLight = Luminance(ground);
                double textLight = Luminance(Over(text, ground));
                TestContext.Out.WriteLine(theme.Id + ": ground " + ground + " (" + groundLight.ToString("F0")
                    + "), Mount text " + text + " (" + textLight.ToString("F0") + ")");

                // A readable button needs its text far from its ground. 100 of 255 is well inside what
                // every built-in theme gives; white on #F3F3F3, the reported defect, gives about 12.
                Assert.That(System.Math.Abs(textLight - groundLight), Is.GreaterThan(100.0),
                    "The Mount button's text is nearly the same lightness as the window ground under "
                    + theme.Id + ", so the button cannot be seen.");
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>Perceived lightness of an opaque colour, 0 to 255 (Rec. 709 weights).</summary>
        /// <param name="c">
        /// The colour; its alpha is ignored.
        /// </param>
        /// <returns>
        /// The lightness.
        /// </returns>
        private static double Luminance(Color c)
        {
            return 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
        }

        /// <summary>Lays a colour with alpha over an opaque ground, the way it is drawn.</summary>
        /// <param name="top">
        /// The colour on top, for example Fluent's light text, which is black at 89 percent.
        /// </param>
        /// <param name="ground">
        /// The opaque colour under it.
        /// </param>
        /// <returns>
        /// The opaque colour that ends up on screen.
        /// </returns>
        private static Color Over(Color top, Color ground)
        {
            double a = top.A / 255.0;
            return Color.FromRgb(
                (byte)System.Math.Round(top.R * a + ground.R * (1.0 - a)),
                (byte)System.Math.Round(top.G * a + ground.G * (1.0 - a)),
                (byte)System.Math.Round(top.B * a + ground.B * (1.0 - a)));
        }

        /// <summary>Applies a theme, opens the window and reads its background colour.</summary>
        /// <param name="theme">
        /// The theme to apply first.
        /// </param>
        /// <returns>
        /// The window's background colour.
        /// </returns>
        private static Color BackgroundUnder(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);

            StorageWindow window = ShowWindow();
            try
            {
                Assert.That(window.Background, Is.InstanceOf<ISolidColorBrush>(),
                    "The window has no solid background brush, so it cannot be following the theme.");
                return ((ISolidColorBrush)window.Background!).Color;
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>Applies a theme, opens the window and reads the colour of an empty drive's text.</summary>
        /// <param name="theme">
        /// The theme to apply first.
        /// </param>
        /// <returns>
        /// The colour of the first empty drive's media text.
        /// </returns>
        private static Color HintColourUnder(ThemeDefinition theme)
        {
            ThemeManager.Instance.ApplyTheme(theme, persist: false);

            StorageWindow window = ShowWindow();
            try
            {
                List<TextBlock> texts = new List<TextBlock>();
                LogicalTreeSearch.Collect(window, texts);

                for (int i = 0; i < texts.Count; i++)
                {
                    if (texts[i].Text == "(empty)" && texts[i].Foreground is ISolidColorBrush solid)
                    {
                        return solid.Color;
                    }
                }

                Assert.Fail("No empty-drive text was found, so there is nothing to check the theme against.");
                return default;
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>
        /// A stand-in machine with storage slots shaped to expose column misalignment.
        /// </summary>
        /// <remarks>
        /// The slots deliberately differ in every way that used to move the buttons: unit label
        /// length, description length, whether folder mounting is offered, and whether the drive
        /// holds a very long image name or nothing at all.
        /// </remarks>
        private sealed class FakeMountableMachine : IStorageMountable
        {
            /// <summary>The long image name mounted in the first floppy drive.</summary>
            public const string LongImageName = "a-really-very-long-disk-image-file-name-for-layout.dsk";

            /// <summary>How many drives the fake machine declares in total.</summary>
            public const int TotalUnits = 2 + 4 + 1;

            /// <summary>The slots, built once in declaration order.</summary>
            private readonly StorageSlotDescriptor[] _slots;

            /// <summary>Builds the fake slot set.</summary>
            public FakeMountableMachine()
            {
                _slots = new StorageSlotDescriptor[]
                {
                    new StorageSlotDescriptor(
                        "floppy0",
                        MachineMediaType.Disks,
                        2,
                        "WD1797 floppy controller",
                        new string[] { ".dsk", ".img" },
                        null,
                        new string[] { "A:", "B:" },
                        false),
                    new StorageSlotDescriptor(
                        "scsi0",
                        MachineMediaType.HardDisks,
                        4,
                        "Emulex MD21 SCSI host adapter on the main board",
                        new string[] { ".img" },
                        null,
                        null,
                        false),
                    new StorageSlotDescriptor(
                        "iec8",
                        MachineMediaType.Drives,
                        1,
                        "1541",
                        new string[] { ".d64" },
                        null,
                        new string[] { "Device 8 (folder or disk)" },
                        true),
                };
            }

            /// <summary>Enumerate the fake slots.</summary>
            /// <returns>
            /// The slot descriptors.
            /// </returns>
            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots()
            {
                return _slots;
            }

            /// <summary>Streams are not exercised by these tests.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit within the slot.
            /// </param>
            /// <param name="image">
            /// The image stream.
            /// </param>
            /// <param name="name">
            /// The display name.
            /// </param>
            /// <param name="readOnly">
            /// Whether the mount is read-only.
            /// </param>
            /// <returns>
            /// Always <c>false</c>.
            /// </returns>
            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly)
            {
                return false;
            }

            /// <summary>File mounting is not exercised by these tests.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit within the slot.
            /// </param>
            /// <param name="path">
            /// The image path.
            /// </param>
            /// <param name="readOnly">
            /// Whether the mount is read-only.
            /// </param>
            /// <returns>
            /// Always <c>false</c>.
            /// </returns>
            public bool MountFile(string slotId, int unit, string path, bool readOnly)
            {
                return false;
            }

            /// <summary>Unmounting is not exercised by these tests.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit within the slot.
            /// </param>
            /// <returns>
            /// Always <c>false</c>.
            /// </returns>
            public bool Unmount(string slotId, int unit)
            {
                return false;
            }

            /// <summary>Only floppy unit 0 holds media, and it holds a very long name.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit within the slot.
            /// </param>
            /// <returns>
            /// Whether that drive is mounted.
            /// </returns>
            public bool IsMounted(string slotId, int unit)
            {
                return slotId == "floppy0" && unit == 0;
            }

            /// <summary>Describes the one mounted drive.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit within the slot.
            /// </param>
            /// <returns>
            /// The mount info, or <c>null</c> when that drive is empty.
            /// </returns>
            public MountedMediaInfo? GetMountInfo(string slotId, int unit)
            {
                if (!IsMounted(slotId, unit))
                {
                    return null;
                }

                return new MountedMediaInfo(slotId, unit, LongImageName, 819200, false);
            }

            /// <summary>No auto-mounting in the fake.</summary>
            /// <param name="mediaDirectory">
            /// The media root, ignored.
            /// </param>
            /// <returns>
            /// Always zero.
            /// </returns>
            public int AutoMount(string mediaDirectory)
            {
                return 0;
            }
        }
    }
}
