//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Full screen, and the way back out of it.
    /// </summary>
    /// <remarks>
    /// <para><b>Why these exist</b></para>
    /// Full screen was never ported from the legacy front end, so the new UI had no way in and —
    /// more to the point — the report that prompted it asked for "a way to get back". A toggle
    /// that can be entered but not left is worse than no toggle at all, so the exit is tested from
    /// both keys and the state restore is checked rather than assumed.
    ///
    /// <para>The keyboard half matters as much as the window half. The emulated machine is fed
    /// every key the window sees, so a host key that is not taken FIRST is eaten by the guest —
    /// and then F11 does nothing and the user is stuck full screen with only the mouse.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class FullScreenTests
    {
        /// <summary>Pumps the dispatcher so posted UI work runs.</summary>
        /// <param name="milliseconds">How long to pump.</param>
        private static void PumpFor(int milliseconds)
        {
            System.DateTime end = System.DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (System.DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }

        /// <summary>Opens the main window, laid out and ready to receive keys.</summary>
        /// <returns>The shown window.</returns>
        private static MainWindow ShowWindow()
        {
            MainWindow window = new MainWindow();
            window.Show();
            window.Measure(new global::Avalonia.Size(1280, 800));
            window.Arrange(new global::Avalonia.Rect(0, 0, 1280, 800));
            PumpFor(200);
            return window;
        }

        /// <summary>
        /// F11 goes full screen, and F11 again comes back.
        /// </summary>
        [AvaloniaTest]
        public void F11_EntersFullScreen_AndLeavesItAgain()
        {
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                Assert.That(window.WindowState, Is.Not.EqualTo(WindowState.FullScreen),
                    "the window must not start full screen.");

                window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
                PumpFor(200);
                Assert.That(window.WindowState, Is.EqualTo(WindowState.FullScreen),
                    "F11 did not enter full screen.");

                window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
                PumpFor(200);
                Assert.That(window.WindowState, Is.Not.EqualTo(WindowState.FullScreen),
                    "F11 did not leave full screen — the same key must work both ways, or the "
                    + "user is stuck with only the mouse.");
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// Ctrl+Alt+Enter does the same as F11, both ways.
        /// </summary>
        /// <remarks>
        /// Carried over from the legacy front end, where the menu item advertised both. A user who
        /// learned that shortcut there must find it still works.
        /// </remarks>
        [AvaloniaTest]
        public void CtrlAltEnter_TogglesFullScreenToo()
        {
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control | RawInputModifiers.Alt);
                PumpFor(200);
                Assert.That(window.WindowState, Is.EqualTo(WindowState.FullScreen),
                    "Ctrl+Alt+Enter did not enter full screen.");

                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control | RawInputModifiers.Alt);
                PumpFor(200);
                Assert.That(window.WindowState, Is.Not.EqualTo(WindowState.FullScreen),
                    "Ctrl+Alt+Enter did not leave full screen.");
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// A plain Enter is left for the machine.
        /// </summary>
        /// <remarks>
        /// The host takes its keys before the guest, which is necessary — but it must take only
        /// its own. Enter without the modifiers belongs to whatever is running inside.
        /// </remarks>
        [AvaloniaTest]
        public void PlainEnter_DoesNotToggleFullScreen()
        {
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                PumpFor(200);

                Assert.That(window.WindowState, Is.Not.EqualTo(WindowState.FullScreen),
                    "a bare Enter went full screen. That key belongs to the emulated machine.");
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// Escape is left alone, because every machine here uses it.
        /// </summary>
        [AvaloniaTest]
        public void Escape_IsNotBoundToFullScreen()
        {
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
                PumpFor(200);
                Assert.That(window.WindowState, Is.EqualTo(WindowState.FullScreen));

                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                PumpFor(200);

                Assert.That(window.WindowState, Is.EqualTo(WindowState.FullScreen),
                    "Escape left full screen. It is an ordinary key on every machine here and "
                    + "stealing it would break software running inside the guest.");
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// The View menu offers the toggle and names the keys.
        /// </summary>
        /// <remarks>
        /// The menu is the visible way back. A user who does not know the shortcut and cannot see
        /// it has no way out but the mouse — which is what was reported.
        /// </remarks>
        [AvaloniaTest]
        public void TheViewMenu_OffersFullScreenAndNamesTheShortcuts()
        {
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                // Walk the menu's ITEMS rather than the visual tree: a closed submenu has no
                // visuals, so a visual walk would report the entry missing when it is simply
                // not on screen yet.
                Menu? bar = window.FindControl<Menu>("MainMenu");
                Assert.That(bar, Is.Not.Null, "the main menu was not found.");

                MenuItem? view = null;
                foreach (object? top in bar!.Items)
                {
                    if (top is MenuItem mi && mi.Header is string th
                        && th.Contains("View", System.StringComparison.OrdinalIgnoreCase))
                    {
                        view = mi;
                        break;
                    }
                }

                Assert.That(view, Is.Not.Null, "the View menu was not found.");

                List<string> headers = new List<string>();
                foreach (object? child in view!.Items)
                {
                    if (child is MenuItem item && item.Header is string h) headers.Add(h);
                }

                bool found = false;
                for (int i = 0; i < headers.Count; i++)
                {
                    if (headers[i].Contains("Full Screen", System.StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        Assert.That(headers[i], Does.Contain("F11"),
                            "the menu entry must name the shortcut, so the way out is readable "
                            + "on screen rather than only in muscle memory.");
                        break;
                    }
                }

                Assert.That(found, Is.True, "the View menu has no full-screen entry.");
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// A machine that names F11 in its metadata gets the key: F11 does not switch full screen
        /// while a Sun runs (F11 is the Sun L1/Stop key, F11+A the abort), Ctrl+Alt+Enter still
        /// does both ways, and the title names the machine and its key hint.
        /// </summary>
        [AvaloniaTest]
        public void F11_GoesToAMachineThatClaimsIt_AndCtrlAltEnterStillTogglesFullScreen()
        {
            // The Sun-3 holds no PROM bytes of its own, so its PROM file is copied from the user's
            // data folder into the temporary one (the test fails with the standard text when it is
            // not installed); without it the host shows its missing-ROM notice, not a running Sun.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("full-screen-f11-claimed", typeof(RetroCore.Machines.Sun3.Sun3Machine));
            MainWindow window = ShowWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                Assert.That(window.Title, Is.EqualTo("RetroCore"), "the title with no machine.");

                window.SwitchMachine("sun3");
                PumpFor(500);
                object? machine = window.HostForTests.Engine.CurrentMachine;
                Assert.That(machine, Is.Not.Null, "the Sun-3 did not attach.");
                Assert.That(RetroCore.Hosting.Machines.Session.MachineTitle.ClaimsHostKey(
                    machine, RetroCore.Abstractions.Input.HostKey.F11), Is.True,
                    "the Sun-3's metadata must name F11.");
                Assert.That(window.Title, Is.EqualTo("RetroCore — Sun-3 — F11+A = abort (Sun L1-A)"),
                    "the title names the machine and its key hint.");

                window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
                PumpFor(200);
                Assert.That(window.WindowState, Is.Not.EqualTo(WindowState.FullScreen),
                    "F11 switched full screen although the running machine claims that key.");
                // The window says in its status line where a key went: "(sent)" means it was put
                // in the machine's key queue.
                Assert.That(((ViewModels.MainWindowViewModel)window.DataContext!).StatusText, Is.EqualTo("key: F11 (sent)"),
                    "F11 was not handed to the machine's key queue.");

                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control | RawInputModifiers.Alt);
                PumpFor(200);
                Assert.That(window.WindowState, Is.EqualTo(WindowState.FullScreen),
                    "Ctrl+Alt+Enter did not enter full screen.");

                window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
                PumpFor(200);
                Assert.That(window.WindowState, Is.EqualTo(WindowState.FullScreen),
                    "F11 left full screen although the running machine claims that key.");

                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control | RawInputModifiers.Alt);
                PumpFor(200);
                Assert.That(window.WindowState, Is.Not.EqualTo(WindowState.FullScreen),
                    "Ctrl+Alt+Enter did not leave full screen.");

                window.HostForTests.RunCommand("machine.stop");
                PumpFor(500);
                Assert.That(window.Title, Is.EqualTo("RetroCore"), "the title after the machine stopped.");
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }
    }
}
