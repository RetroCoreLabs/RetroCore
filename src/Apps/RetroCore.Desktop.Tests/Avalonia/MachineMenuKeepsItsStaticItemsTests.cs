//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Machine menu's own commands must survive the machine list being rebuilt.
    /// </summary>
    /// <remarks>
    /// <para><b>The regression this pins</b></para>
    /// The Machine menu is half XAML and half code-behind: twelve authored items — Gallery,
    /// Storage, IEC Devices, Serial Ports, Printer, Cartridge, ROMs, Configure, Econet, both
    /// resets and Power Off — sit above a separator named <c>MachineListSeparator</c>, and the
    /// discovered machines are appended below it.
    ///
    /// <para>Refreshing that list with <c>Items.Clear()</c> took the twelve authored items with
    /// it. They disappeared the first time a machine was booted, because that is when the refresh
    /// runs — so the menu looked right until the moment you used it, and the way back to serial
    /// ports and disks was gone.</para>
    ///
    /// <para>The test drives the real window and switches machines, because the bug only appears
    /// after a refresh. Asserting on a freshly constructed menu would have passed throughout.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class MachineMenuKeepsItsStaticItemsTests
    {
        /// <summary>Header text of every item the XAML authors above the machine list.</summary>
        /// <remarks>
        /// Underscores are Avalonia access-key markers and are part of the header string, so they
        /// are matched as written rather than stripped.
        /// </remarks>
        private static readonly string[] AuthoredHeaders =
        {
            "Machine _Gallery…",
            "_Storage / Disks…",
            "_IEC Devices…",
            "Serial _Ports…",
            "_Printer…",
            "_Cartridge…",
            "R_OMs…",
            "Confi_gure…",
            "_Econet / Network…",
            "_Soft Reset (RESET button)",
            "_Hard Reset (power cycle)",
            "Power O_ff",
            "Power O_n",
        };

        /// <summary>Pumps the dispatcher so posted UI work runs.</summary>
        /// <param name="milliseconds">How long to pump.</param>
        private static void PumpFor(int milliseconds)
        {
            System.DateTime end = System.DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (System.DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
        }

        /// <summary>Collects the header text of every MenuItem directly under the Machine menu.</summary>
        /// <param name="window">The window to inspect.</param>
        /// <returns>The headers, in menu order.</returns>
        private static List<string> MachineMenuHeaders(MainWindow window)
        {
            List<string> headers = new List<string>();
            MenuItem? menu = window.FindControl<MenuItem>("MachineMenu");
            if (menu == null) return headers;

            foreach (object? item in menu.Items)
            {
                if (item is MenuItem mi && mi.Header is string h) headers.Add(h);
            }
            return headers;
        }

        /// <summary>
        /// Booting a machine must not remove the Machine menu's own commands.
        /// </summary>
        [AvaloniaTest]
        public void SwitchingMachines_KeepsSerialPortsAndTheOtherAuthoredItems()
        {
            MainWindow window = new MainWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                window.Show();
                window.Measure(new global::Avalonia.Size(1280, 800));
                window.Arrange(new global::Avalonia.Rect(0, 0, 1280, 800));
                PumpFor(300);

                List<string> before = MachineMenuHeaders(window);
                for (int i = 0; i < AuthoredHeaders.Length; i++)
                {
                    Assert.That(before, Does.Contain(AuthoredHeaders[i]),
                        "the XAML authors '" + AuthoredHeaders[i] + "', so it must be there before "
                        + "anything is booted — if this fails the test's expectations are stale, "
                        + "not the menu.");
                }

                // The refresh runs on a machine switch, which is exactly when the items vanished.
                window.SwitchMachine("c64");
                PumpFor(2000);

                List<string> after = MachineMenuHeaders(window);
                for (int i = 0; i < AuthoredHeaders.Length; i++)
                {
                    Assert.That(after, Does.Contain(AuthoredHeaders[i]),
                        "'" + AuthoredHeaders[i] + "' disappeared from the Machine menu after "
                        + "booting a machine. Rebuilding the machine list must only touch the "
                        + "items BELOW MachineListSeparator.");
                }
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// The separator that divides authored items from discovered machines must stay.
        /// </summary>
        /// <remarks>
        /// It is the anchor the refresh truncates against. Lose it and the refresh has no way to
        /// tell which items are its own, which is how the whole menu came to be cleared.
        /// </remarks>
        [AvaloniaTest]
        public void TheMachineListSeparatorSurvivesARefresh()
        {
            MainWindow window = new MainWindow();
            bool closed = false;
            window.Closed += (_, _) => closed = true;

            try
            {
                window.Show();
                window.Measure(new global::Avalonia.Size(1280, 800));
                window.Arrange(new global::Avalonia.Rect(0, 0, 1280, 800));
                PumpFor(300);

                window.SwitchMachine("c64");
                PumpFor(2000);

                MenuItem? menu = window.FindControl<MenuItem>("MachineMenu");
                Assert.That(menu, Is.Not.Null);

                bool found = false;
                foreach (object? item in menu!.Items)
                {
                    if (item is Separator s && s.Name == "MachineListSeparator") { found = true; break; }
                }

                Assert.That(found, Is.True,
                    "MachineListSeparator is gone, so the next refresh cannot tell the authored "
                    + "items from the machine list.");
            }
            finally
            {
                if (!closed) window.Close();
                PumpFor(100);
            }
        }
    }
}
