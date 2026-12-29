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
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Desktop.Controls;
using RetroCore.Desktop.ViewModels;
using RetroCore.Hosting;
using RetroCore.Hosting.Machines.Input;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The mouse on the extra screens of a machine with more than one: a click in any of them gives the
    /// machine the mouse, as on the main screen, also when the screen is in a window of its own, and
    /// Ctrl+Alt+G gives it back from there. Tried on the C128, whose 1351 mouse is plugged in.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ExtraScreenMouseTests
    {
        private MainWindow _main = null!;

        /// <summary>
        /// The 80 column screen as a tab, and as a window of its own.
        /// </summary>
        /// <param name="layout">The machine's <c>screens</c> option.</param>
        [AvaloniaTest]
        [TestCase("tabs")]
        [TestCase("windows")]
        public void AClick_InAnExtraScreen_GivesTheMachineTheMouse(string layout)
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreExtraScreen");
            _main = new MainWindow((string?)null);
            Window? own = null;
            try
            {
                _main.Show();
                PumpFor(200);
                own = OpenC128(layout, out FrameSurfaceControl screen);
                ShowPicture(own, screen);
                PointerCapture capture = _main.HostForTests.PointerCapture!;
                Point inside = screen.TranslatePoint(new Point(screen.Bounds.Width / 2, screen.Bounds.Height / 2), own)!.Value;

                Click(own, inside);
                Assert.That(capture.IsCaptured, Is.True, "a click takes the mouse");
                Assert.That(_main.Title, Does.Contain(PointerCapture.ReleaseHint));

                own.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.Control | RawInputModifiers.Alt);
                PumpFor(50);
                Assert.That(capture.IsCaptured, Is.False, "the release key works in the window the screen is in");
                Assert.That(_main.Title, Does.Not.Contain(PointerCapture.ReleaseHint));

                Click(own, inside);
                Assert.That(capture.IsCaptured, Is.True, "and a new click takes it again");

                // The screens go with their machine, and the mouse with them.
                _main.SwitchMachine("riscv64-xv6");
                PumpFor(200);
                Assert.That(capture.IsCaptured, Is.False);
                Assert.That(capture.HostLock, Is.SameAs(_main.DisplayForTests), "the main screen holds the next one");
            }
            finally
            {
                own?.Close();
                _main.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// The mouse is given back when the window its screen is in goes to the back, and not when another
        /// window of the program does.
        /// </summary>
        [AvaloniaTest]
        public void AnotherWindowInFront_FreesTheMouse()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreExtraScreen");
            _main = new MainWindow((string?)null);
            Window? own = null;
            try
            {
                _main.Show();
                PumpFor(200);
                own = OpenC128("windows", out FrameSurfaceControl screen);
                ShowPicture(own, screen);
                PointerCapture capture = _main.HostForTests.PointerCapture!;
                Click(own, screen.TranslatePoint(new Point(screen.Bounds.Width / 2, screen.Bounds.Height / 2), own)!.Value);
                Assert.That(capture.IsCaptured, Is.True, "precondition: captured");

                SendToTheBack(_main);
                Assert.That(capture.IsCaptured, Is.True, "the mouse is not held in the main window");
                SendToTheBack(own);
                Assert.That(capture.IsCaptured, Is.False);
            }
            finally
            {
                own?.Close();
                _main.Close();
                PumpFor(100);
            }
        }

        // Makes a C128 with its 80 column screen in the layout, and returns the window that screen is in.
        private Window OpenC128(string layout, out FrameSurfaceControl screen)
        {
            // Without the ROMs the machine attaches and does not run, which is all the mouse needs.
            _main.HostForTests.TryRunCommand("machine.create c128", out _);
            PumpFor(200);
            _main.HostForTests.Engine.CurrentMachine!.ApplyHostDisplayOptions(new[] { "--screens=" + layout });
            _main.StatusTickForTests();
            PumpFor(100);
            if (layout == "windows")
            {
                Assert.That(_main.OwnedWindows, Has.Count.EqualTo(1), "precondition: a window of its own");
                screen = (FrameSurfaceControl)_main.OwnedWindows[0].Content!;
                return _main.OwnedWindows[0];
            }

            // Headless, the dock never builds its views, so the test puts the tab's screen in a window.
            screen = ((MainWindowViewModel)_main.DataContext!).Docking.ScreenTabs[0].Surface;
            Window own = new Window { Width = 640, Height = 480, Content = new Border { Background = Brushes.Gray, Child = screen } };
            own.Show();
            return own;
        }

        // The headless platform never tells a window that another one came to the front, so the test does.
        private static void SendToTheBack(Window window)
        {
            object platform = window.PlatformImpl!;
            Action deactivated = (Action)platform.GetType().GetProperty("Deactivated")!.GetValue(platform)!;
            deactivated();
            PumpFor(50);
        }

        private static void ShowPicture(Window own, FrameSurfaceControl screen)
        {
            FrameBufferExchange frames = screen.SourceForTests!;
            frames.BeginWrite(640, 200).Fill(0xFF808080);
            frames.Publish();
            screen.PollFrameForTests();
            PumpFor(50);
            own.CaptureRenderedFrame();
            Assert.That(screen.HasPicture, Is.True, "precondition: a picture");
        }

        private static void Click(Window window, Point at)
        {
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            PumpFor(100);
        }

        private static void PumpFor(int milliseconds)
        {
            long end = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }
    }
}
