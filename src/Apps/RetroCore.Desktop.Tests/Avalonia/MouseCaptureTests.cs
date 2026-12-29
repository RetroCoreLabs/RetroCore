//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;

using RetroCore.Hosting.Machines.Input;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Mouse capture in the desktop app (Nuget/TODO.md item 16, Ronny's decisions of 2026-11-22),
    /// on the PC/AT the item is about: a click in the picture captures the mouse, moving over it does
    /// not (Ronny, 2026-12-29), and the bottom row says so;
    /// the user is shown "Ctrl+Alt+G releases the mouse" in the title, the status line and on
    /// the picture; Ctrl+Alt+G and Ctrl+Alt+End release; only a new click captures again; losing
    /// focus releases.
    /// </summary>
    /// <remarks>
    /// Headless: the window is not a real Windows window, so the control never moves or clips the
    /// real pointer (it checks for an HWND first); the test can never move the user's mouse.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class MouseCaptureTests
    {
        /// <summary>
        /// The whole round: in and still free; a click; captured and told how to release; the release
        /// key; no recapture by moving; a new click; captured again; focus lost; released. Then Never,
        /// chosen in Settings: a click does nothing.
        /// </summary>
        /// <param name="releaseKey">The key pressed with Ctrl and Alt.</param>
        [AvaloniaTest]
        [TestCase(PhysicalKey.G)]
        [TestCase(PhysicalKey.End)]
        public void AClick_Captures_TheHintShows_AndTheReleaseKey_Releases(PhysicalKey releaseKey)
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreMouseCapture");
            MainWindow window = new MainWindow((string?)null);
            try
            {
                window.Show();
                window.Measure(new Size(1280, 800));
                window.Arrange(new Rect(0, 0, 1280, 800));
                PumpFor(200);
                window.SwitchMachine("pcat386");
                PumpUntil(() => window.HostForTests.Engine.CurrentMachine is IPointerInputMachine && window.HostForTests.PointerCapture != null);
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.InstanceOf<IPointerInputMachine>(), "precondition: a PC/AT, which takes a mouse");
                PointerCapture capture = window.HostForTests.PointerCapture!;
                Assert.That(capture, Is.Not.Null);
                Assert.That(window.DisplayForTests.PointerGrabbed, Is.False, "not captured before the pointer comes in");

                // Headless, the dock never builds its views, so the display control has no parent;
                // it goes into a window of its own here to get real pointer events. Keys still go
                // to the main window, which owns the release key.
                Border frame = new Border { Padding = new Thickness(40), Background = global::Avalonia.Media.Brushes.Gray, Child = window.DisplayForTests };
                Window picture = new Window { Width = 640, Height = 480, Content = frame };
                picture.Show();
                picture.Measure(new Size(640, 480));
                picture.Arrange(new Rect(0, 0, 640, 480));
                // The picture exists once the machine has shown a frame (the BIOS screen).
                PumpUntil(() => window.DisplayForTests.HasPicture);
                Assert.That(window.DisplayForTests.HasPicture, Is.True, "precondition: the PC/AT shows a picture");
                Point inside = Centre(picture);
                Point outside = new Point(10, 10);   // in the window, off the picture
                picture.MouseMove(outside);
                picture.MouseMove(inside);
                picture.MouseMove(inside + new Point(3, 2));
                Border hint = window.FindControl<Border>("MouseHint")!;
                PumpUntil(() => capture.IsCaptured && window.DisplayForTests.PointerGrabbed && hint.IsVisible && window.Title!.Contains(PointerCapture.ReleaseHint));

                window.StatusTickForTests();
                TextBlock mouseStatus = window.FindControl<TextBlock>("MouseStatus")!;
                Assert.That(capture.IsCaptured, Is.False, "moving into the picture leaves the mouse free");
                Assert.That(mouseStatus.Text, Is.EqualTo("Click in the picture to use the mouse"));
                Click(picture, inside);

                Assert.That(capture.IsCaptured, Is.True, "a click captures");
                Assert.That(mouseStatus.Text, Is.Empty);
                Assert.That(window.DisplayForTests.PointerGrabbed, Is.True);
                Assert.That(window.Title, Does.Contain(PointerCapture.ReleaseHint), "the title says how to release");
                Assert.That(hint.IsVisible, Is.True, "and the picture shows it");
                Assert.That(window.FindControl<TextBlock>("MouseHintText")!.Text, Is.EqualTo(PointerCapture.ReleaseHint));

                // In the app the picture is inside the main window, so its keys reach the main
                // window's handler; here the test window's keys are sent there the same way.
                window.RouteKeysFromForTests(picture);
                PumpFor(50);
                Assert.That(capture.IsCaptured, Is.True, "precondition: still captured before the key");
                picture.KeyPressQwerty(releaseKey, RawInputModifiers.Control | RawInputModifiers.Alt);
                PumpUntil(() => !capture.IsCaptured && !window.DisplayForTests.PointerGrabbed && !hint.IsVisible);
                Assert.That(capture.IsCaptured, Is.False, "Ctrl+Alt and the key release");
                Assert.That(window.DisplayForTests.PointerGrabbed, Is.False);
                Assert.That(hint.IsVisible, Is.False);
                Assert.That(mouseStatus.Text, Is.EqualTo(PointerCapture.ClickHint), "and the bottom row says how to give it back");

                picture.MouseMove(outside);
                picture.MouseMove(inside);
                picture.MouseMove(inside + new Point(1, 1));
                PumpFor(50);
                Assert.That(capture.IsCaptured, Is.False, "out and back in: still free");
                Click(picture, inside);
                Assert.That(capture.IsCaptured, Is.True, "a new click: captured again");

                capture.FocusLost();
                PumpUntil(() => !window.DisplayForTests.PointerGrabbed);
                Assert.That(window.DisplayForTests.PointerGrabbed, Is.False, "losing focus releases");

                RetroCore.Desktop.Themes.ThemeManager.Instance.MouseTake = MouseTake.Never;
                Assert.That(mouseStatus.Text, Is.Empty, "Never: nothing to click for");
                Click(picture, inside);
                Assert.That(capture.IsCaptured, Is.False);
                frame.Child = null;
                picture.Close();
            }
            finally
            {
                RetroCore.Desktop.Themes.ThemeManager.Instance.MouseTake = MouseTake.Click;
                window.Close();
                PumpFor(100);
            }
        }

        /// <summary>One click with the left button.</summary>
        private static void Click(Window window, Point at)
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            PumpFor(100);
        }

        /// <summary>The centre of the machine's picture, in window coordinates.</summary>
        private static Point Centre(Window window)
        {
            Control display = (Control)((Border)window.Content!).Child!;
            Point? p = display.TranslatePoint(new Point(display.Bounds.Width / 2, display.Bounds.Height / 2), window);
            Assert.That(p, Is.Not.Null, "the picture is laid out");
            Assert.That(display.Bounds.Width, Is.GreaterThan(20), "the picture has a size");
            return p!.Value;
        }

        private delegate bool Condition();

        // Runs the window's work until the condition holds, 20 seconds at most: a busy computer
        // only makes the test slower, not red.
        private static void PumpUntil(Condition condition)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(20);
            while (!condition() && DateTime.UtcNow < until)
            {
                PumpFor(20);
            }
        }

        /// <summary>Runs the UI for a while.</summary>
        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }
    }
}
