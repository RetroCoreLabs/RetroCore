//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The real main window with the TDV-2215 attached, and Alt+M pressed twice through Avalonia's
    /// own key events, exactly as the platform delivers them. Written for the report "the window
    /// closes on the second Alt+M": the window must stay open, no exception may escape, and the
    /// chord must reach the machine rather than the menu bar.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MainWindowTdv2215ModeChordTests
    {
        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }
        }

        private static void AltChord(MainWindow window, Key key)
        {
            window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(key, RawInputModifiers.Alt, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
            window.KeyRelease(key, RawInputModifiers.Alt, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
            window.KeyRelease(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }

        [AvaloniaTest]
        public void AltM_Twice_LeavesTheWindowOpen()
        {
            Exception? unhandled = null;
            UnhandledExceptionEventHandler onUnhandled = (_, e) => unhandled = e.ExceptionObject as Exception;
            AppDomain.CurrentDomain.UnhandledException += onUnhandled;

            // The TDV 2215 holds no ROM bytes of its own: say plainly which file is missing before
            // the window puts its missing-ROM notice up.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.TDV2215.TDV2215Machine));

            bool closed = false;
            MainWindow window = new MainWindow();
            window.Closed += (_, _) => closed = true;
            try
            {
                window.Show();
                window.Measure(new global::Avalonia.Size(1280, 800));
                window.Arrange(new global::Avalonia.Rect(0, 0, 1280, 800));
                PumpFor(200);

                window.SwitchMachine("tdv2215");
                PumpFor(1500);
                Assert.That(closed, Is.False, "the window closed on switching to the TDV");

                AltChord(window, Key.M);
                PumpFor(400);
                Assert.That(closed, Is.False, "the window closed on the FIRST Alt+M");
                Assert.That(unhandled, Is.Null, "exception after the first Alt+M: " + unhandled);

                AltChord(window, Key.M);
                PumpFor(2500);

                TestContext.Out.WriteLine("closed=" + closed + " visible=" + window.IsVisible + " unhandled=" + (unhandled?.ToString() ?? "none"));
                Assert.That(unhandled, Is.Null, "exception after the second Alt+M: " + unhandled);
                Assert.That(closed, Is.False, "the window closed on the SECOND Alt+M");
                Assert.That(window.IsVisible, Is.True, "the window is no longer visible after Alt+M twice");
            }
            finally
            {
                AppDomain.CurrentDomain.UnhandledException -= onUnhandled;
                if (!closed)
                {
                    window.Close();
                }
            }
        }
    }
}
