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
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;
using RetroCore.Desktop.Themes;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The app has one theme, picked in Preferences and owned by <see cref="ThemeManager"/>. No
    /// window keeps a theme of its own, and every window follows a theme change made while it is
    /// open.
    /// </summary>
    /// <remarks>
    /// <para><b>The defects these pin</b></para>
    /// <para>1. The debugger had its own theme: a View menu, a <c>Theme</c> key in
    /// <c>Debugger/prefs.json</c> and in every saved layout, and applying a saved layout switched
    /// the whole app's theme. Old files with that key must still load, change nothing, and lose
    /// the key when saved again.</para>
    /// <para>2. Windows built in C# were handed theme brushes when their controls were built, and
    /// every theme change made new brushes, so an open Storage or About window kept the old
    /// theme's text and stripe colours until it was closed and opened again.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class OneAppThemeTests
    {
        /// <summary>How wide the windows are laid out in these tests.</summary>
        private const double TestWidth = 1000.0;

        /// <summary>How tall the windows are laid out in these tests.</summary>
        private const double TestHeight = 640.0;

        /// <summary>
        /// Old debugger files that still say "dark" change neither the app theme nor the theme
        /// variant while Light is picked, and the key is gone once the debugger saves.
        /// </summary>
        [AvaloniaTest]
        public void AnOldDebuggerThemeIsIgnoredAndDroppedOnSave()
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-onetheme-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(dir, "Layouts"));
            try
            {
                // Files exactly as the old debugger wrote them.
                File.WriteAllText(Path.Combine(dir, "prefs.json"), "{\"Preset\":\"disasm\",\"Theme\":\"dark\"}");
                File.WriteAllText(Path.Combine(dir, "Layouts", "Old.json"),
                    "{\"Id\":\"Old\",\"Name\":\"Old\",\"Preset\":\"memory\",\"Theme\":\"dark\"}");

                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Light, persist: false);
                Application? app = Application.Current;
                Assert.That(app, Is.Not.Null);
                ThemeVariant? variant = app!.RequestedThemeVariant;
                Assert.That(variant, Is.EqualTo(ThemeVariant.Light), "Light must be in force before the debugger opens.");

                DebuggerWindowViewModel debugger = new DebuggerWindowViewModel(null, dir);
                Assert.That(debugger.Layout, Is.Not.Null, "The debugger did not build its layout.");
                CheckTheThemeIsStill(BuiltInThemes.Light, variant, "opening the debugger over an old prefs.json");

                // The old layout loads, and applying it restores its preset but not a theme.
                Assert.That(debugger.SavedLayouts.Count, Is.EqualTo(1), "The old layout file did not load.");
                SavedLayout old = debugger.SavedLayouts[0];
                Assert.That(old.Preset, Is.EqualTo("memory"));
                debugger.ApplyLayoutCommand.Execute(old);
                CheckTheThemeIsStill(BuiltInThemes.Light, variant, "applying a saved layout that says dark");

                // Saving writes no theme, for a new layout and for the prefs.
                debugger.NewLayoutName = "New";
                debugger.SaveLayoutCommand.Execute(null);
                debugger.Shutdown();

                string newLayout = File.ReadAllText(Path.Combine(dir, "Layouts", "New.json"));
                string prefs = File.ReadAllText(Path.Combine(dir, "prefs.json"));
                TestContext.Out.WriteLine("New.json  : " + newLayout);
                TestContext.Out.WriteLine("prefs.json: " + prefs);
                Assert.That(newLayout, Does.Not.Contain("Theme"), "A newly saved layout still records a theme.");
                Assert.That(newLayout, Does.Contain("\"Preset\":\"memory\""));
                Assert.That(prefs, Does.Not.Contain("Theme"), "The old Theme key was written back to prefs.json.");
                Assert.That(prefs, Does.Contain("\"Preset\":\"memory\""), "The preset was not saved.");
                CheckTheThemeIsStill(BuiltInThemes.Light, variant, "closing the debugger");
            }
            finally
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
                try
                {
                    Directory.Delete(dir, true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of the temporary folder.
                }
            }
        }

        /// <summary>
        /// An open Storage window repaints its text, row stripes and ground when the theme is
        /// changed under it.
        /// </summary>
        [AvaloniaTest]
        public void AnOpenStorageWindowFollowsALiveThemeChange()
        {
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            StorageWindow window = new StorageWindow(new OneDriveMachine());
            Show(window);
            try
            {
                TextBlock hint = FindText(window, "(empty)");
                Border stripe = FindStripe(window, BuiltInThemes.Dark.SectionBackground);
                Assert.That(ColourOf(hint.Foreground), Is.EqualTo(BuiltInThemes.Dark.SecondaryText),
                    "Under Dark the empty-drive text should start in Dark's secondary text colour.");

                // The live change: the window stays open.
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Light, persist: false);
                PumpFor(100);

                Assert.That(ColourOf(hint.Foreground), Is.EqualTo(BuiltInThemes.Light.SecondaryText),
                    "The open Storage window kept the old theme's text colour.");
                Assert.That(ColourOf(stripe.Background), Is.EqualTo(BuiltInThemes.Light.SectionBackground),
                    "The open Storage window kept the old theme's row stripe.");
                Assert.That(ColourOf(window.Background), Is.EqualTo(BuiltInThemes.Light.WindowBackground),
                    "The open Storage window kept the old theme's ground.");

                // And it is really drawn that way, not only set on the property.
                Point? corner = stripe.TranslatePoint(new Point(2, stripe.Bounds.Height / 2), window);
                Assert.That(corner, Is.Not.Null, "The stripe is not in the window's visual tree.");
                Color drawn = PixelAt(window, (int)corner!.Value.X, (int)corner!.Value.Y);
                TestContext.Out.WriteLine("stripe pixel after the change: " + drawn
                    + ", Light section background: " + BuiltInThemes.Light.SectionBackground);
                CheckClose(drawn, BuiltInThemes.Light.SectionBackground, "the drawn row stripe");
            }
            finally
            {
                window.Close();
                PumpFor(50);
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
            }
        }

        /// <summary>Checks that the app theme and the theme variant are what they were.</summary>
        /// <param name="theme">
        /// The theme that must still be applied.
        /// </param>
        /// <param name="variant">
        /// The theme variant that must still be requested.
        /// </param>
        /// <param name="step">
        /// What was just done, for the failure message.
        /// </param>
        private static void CheckTheThemeIsStill(ThemeDefinition theme, ThemeVariant? variant, string step)
        {
            Assert.That(ThemeManager.Instance.CurrentTheme, Is.SameAs(theme),
                "The app theme changed after " + step + ".");
            Assert.That(Application.Current!.RequestedThemeVariant, Is.EqualTo(variant),
                "The theme variant changed after " + step + ".");
        }

        /// <summary>Shows a window at the test size and lets it lay out.</summary>
        /// <param name="window">
        /// The window to show.
        /// </param>
        private static void Show(Window window)
        {
            window.Show();
            window.Measure(new Size(TestWidth, TestHeight));
            window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
            PumpFor(200);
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

        /// <summary>Finds the first text block showing exactly the given text.</summary>
        /// <param name="window">
        /// The window to search.
        /// </param>
        /// <param name="text">
        /// The exact text.
        /// </param>
        /// <returns>
        /// The text block.
        /// </returns>
        private static TextBlock FindText(Window window, string text)
        {
            TextBlock? found = LogicalTreeSearch.FindText(window, text);
            Assert.That(found, Is.Not.Null, "No text block shows \"" + text + "\".");
            return found!;
        }

        /// <summary>Finds the first border filled with the given colour: a row stripe.</summary>
        /// <param name="window">
        /// The window to search.
        /// </param>
        /// <param name="fill">
        /// The stripe colour under the current theme.
        /// </param>
        /// <returns>
        /// The border.
        /// </returns>
        private static Border FindStripe(Window window, Color fill)
        {
            List<Border> all = new List<Border>();
            LogicalTreeSearch.Collect(window, all);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Background is ISolidColorBrush solid && solid.Color == fill && all[i].Bounds.Height > 0)
                {
                    return all[i];
                }
            }

            Assert.Fail("No row stripe in the section background colour was found.");
            return null!;
        }

        /// <summary>The colour of a solid brush.</summary>
        /// <param name="brush">
        /// The brush; must be a solid colour.
        /// </param>
        /// <returns>
        /// Its colour.
        /// </returns>
        private static Color ColourOf(IBrush? brush)
        {
            Assert.That(brush, Is.InstanceOf<ISolidColorBrush>(), "Expected a solid colour brush.");
            return ((ISolidColorBrush)brush!).Color;
        }

        /// <summary>Renders the window and reads one pixel.</summary>
        /// <param name="window">
        /// The window to render.
        /// </param>
        /// <param name="x">
        /// Pixel column.
        /// </param>
        /// <param name="y">
        /// Pixel row.
        /// </param>
        /// <returns>
        /// The drawn colour.
        /// </returns>
        /// <remarks>
        /// The byte order is taken from the frame's own pixel format. The headless Skia frame came
        /// out RGBA here, so reading it as BGRA swapped red and blue.
        /// <para>A render tick is forced first. The headless platform has no render clock of its own,
        /// and a capture straight after a change could return the frame drawn before the change
        /// reached the renderer: measured on 22 October 2026, in a run of the whole Avalonia folder
        /// the first capture after the theme change still showed Dark's ground and a second capture,
        /// with nothing else done in between, showed Amber CRT's.</para>
        /// </remarks>
        private static Color PixelAt(Window window, int x, int y)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            WriteableBitmap? captured = window.CaptureRenderedFrame();
            Assert.That(captured, Is.Not.Null, "The window produced no rendered frame.");
            WriteableBitmap frame = captured!;
            Assert.That(x >= 0 && y >= 0 && x < frame.PixelSize.Width && y < frame.PixelSize.Height, Is.True,
                "Pixel " + x + "," + y + " is outside the frame.");

            using (global::Avalonia.Platform.ILockedFramebuffer buffer = frame.Lock())
            {
                bool rgba = buffer.Format == global::Avalonia.Platform.PixelFormat.Rgba8888;
                bool bgra = buffer.Format == global::Avalonia.Platform.PixelFormat.Bgra8888;
                Assert.That(rgba || bgra, Is.True, "Unexpected frame pixel format " + buffer.Format + ".");
                unsafe
                {
                    byte* px = (byte*)buffer.Address + (y * buffer.RowBytes) + (x * 4);
                    return rgba
                        ? Color.FromArgb(px[3], px[0], px[1], px[2])
                        : Color.FromArgb(px[3], px[2], px[1], px[0]);
                }
            }
        }

        /// <summary>Checks a drawn colour against the expected one, allowing for rounding.</summary>
        /// <param name="drawn">
        /// The colour read from the frame.
        /// </param>
        /// <param name="expected">
        /// The theme colour.
        /// </param>
        /// <param name="what">
        /// What was measured, for the failure message.
        /// </param>
        private static void CheckClose(Color drawn, Color expected, string what)
        {
            int worst = System.Math.Max(System.Math.Abs(drawn.R - expected.R),
                System.Math.Max(System.Math.Abs(drawn.G - expected.G), System.Math.Abs(drawn.B - expected.B)));
            Assert.That(worst, Is.LessThanOrEqualTo(2),
                what + " is " + drawn + " on screen, not the theme's " + expected + ".");
        }

        /// <summary>
        /// A machine with one floppy slot of two drives, one empty, so the Storage window draws a
        /// row stripe and an "(empty)" hint.
        /// </summary>
        private sealed class OneDriveMachine : IStorageMountable
        {
            /// <summary>The slots.</summary>
            private readonly StorageSlotDescriptor[] _slots = new StorageSlotDescriptor[]
            {
                new StorageSlotDescriptor(
                    "floppy0",
                    MachineMediaType.Disks,
                    2,
                    "Floppy controller",
                    new string[] { ".dsk" },
                    null,
                    new string[] { "A:", "B:" },
                    false),
            };

            /// <summary>Enumerate the slots.</summary>
            /// <returns>
            /// The slot descriptors.
            /// </returns>
            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots()
            {
                return _slots;
            }

            /// <summary>Not exercised.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <param name="image">
            /// The image stream.
            /// </param>
            /// <param name="name">
            /// The display name.
            /// </param>
            /// <param name="readOnly">
            /// Read-only flag.
            /// </param>
            /// <returns>
            /// Always <c>false</c>.
            /// </returns>
            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly)
            {
                return false;
            }

            /// <summary>Not exercised.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <param name="path">
            /// The image path.
            /// </param>
            /// <param name="readOnly">
            /// Read-only flag.
            /// </param>
            /// <returns>
            /// Always <c>false</c>.
            /// </returns>
            public bool MountFile(string slotId, int unit, string path, bool readOnly)
            {
                return false;
            }

            /// <summary>Not exercised.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <returns>
            /// Always <c>false</c>.
            /// </returns>
            public bool Unmount(string slotId, int unit)
            {
                return false;
            }

            /// <summary>Drive A: holds media, B: is empty.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <returns>
            /// Whether the drive is mounted.
            /// </returns>
            public bool IsMounted(string slotId, int unit)
            {
                return unit == 0;
            }

            /// <summary>Describes drive A:.</summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <returns>
            /// The mount info, or <c>null</c> for the empty drive.
            /// </returns>
            public MountedMediaInfo? GetMountInfo(string slotId, int unit)
            {
                return unit == 0 ? new MountedMediaInfo(slotId, unit, "disk.dsk", 184320, false) : null;
            }

            /// <summary>No auto-mounting.</summary>
            /// <param name="mediaDirectory">
            /// Ignored.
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
