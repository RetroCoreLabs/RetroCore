//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using RetroCore.Desktop.ViewModels;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The toolbar follows the machine, however the machine was attached.
    /// </summary>
    /// <remarks>
    /// <para>11 November 2026: the 486 board was attached with console commands (machine.stop,
    /// machine.create), the way the console and MCP do it. The window only re-checked the
    /// toolbar on its own Machine menu, at start-up and at Power Off, so it kept the terminal's
    /// toolbar and the 486 board had no Disks button.</para>
    /// <para>The same day the new Continue button showed all the time. It only means something
    /// while the machine is stopped or paused, so it must be hidden while the machine runs.</para>
    /// <para>And the console still said "Attached: Tandberg TDV 2215" for hours after the 486
    /// board was attached over MCP: the only machine name in it was a line printed at start.</para>
    /// <para>Every test here works in a temporary RetroCore folder. A MainWindow remembers the
    /// machine it switches to in the global config, and the first version of these tests, run
    /// without one, left "tdv2215" as the user's last machine, so the app opened the terminal at
    /// its next start.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class ToolbarFollowsTheMachineTests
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

        // Pump until the condition holds or the time is up; returns whether it held.
        private static bool PumpUntil(Func<bool> condition, int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                if (condition())
                {
                    return true;
                }
                Thread.Sleep(20);
            }
            Dispatcher.UIThread.RunJobs();
            return condition();
        }

        /// <summary>
        /// A machine with drives, attached by command after one without, gets the Disks button.
        /// </summary>
        [AvaloniaTest]
        public void AMachineAttachedByCommand_GetsItsDisksButton()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("toolbar-disks", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = new MainWindow();
            try
            {
                window.Show();
                PumpFor(200);
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;

                // Start from a machine with no drives, attached through the window.
                window.SwitchMachine("tdv2215");
                Assert.That(PumpUntil(() => !vm.HasStorage, 3000), Is.True,
                    "precondition: the terminal has no drives, so no Disks button");

                Assert.That(window.HostForTests.RunCommand("machine.stop"), Is.True, "machine.stop");
                Assert.That(window.HostForTests.RunCommand("machine.create pcat486-cs4031"), Is.True,
                    "machine.create pcat486-cs4031");

                Assert.That(PumpUntil(() => vm.HasStorage, 3000), Is.True,
                    "the 486 board has floppy and hard disk drives, so its Disks button must show "
                    + "even though it was attached by command");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Continue shows while the machine is paused and hides while it runs.
        /// </summary>
        [AvaloniaTest]
        public void Continue_ShowsOnlyWhileTheMachineIsNotRunning()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("toolbar-continue", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = new MainWindow();
            try
            {
                window.Show();
                PumpFor(200);
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;

                window.SwitchMachine("tdv2215");
                Assert.That(PumpUntil(() => !vm.IsMachineStopped, 3000), Is.True,
                    "a running machine has nothing to continue, so Continue is hidden");

                Assert.That(window.HostForTests.RunCommand("machine.pause"), Is.True, "machine.pause");
                Assert.That(PumpUntil(() => vm.IsMachineStopped, 3000), Is.True,
                    "a paused machine can be continued, so Continue shows");

                window.Continue();
                Assert.That(PumpUntil(() => !vm.IsMachineStopped, 3000), Is.True,
                    "after Continue the machine runs again and the button hides");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The console's top line names the attached machine, however it was attached.
        /// </summary>
        /// <remarks>
        /// The machine is switched by session, the way an MCP command does it, so nothing about
        /// it is printed in the console: the name must come from the machine session.
        /// </remarks>
        [AvaloniaTest]
        public void ConsoleTopLine_NamesTheMachineTheSessionHasAttached()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("console-machine", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = new MainWindow();
            try
            {
                window.Show();
                PumpFor(200);
                MainWindowViewModel vm = (MainWindowViewModel)window.DataContext!;

                window.SwitchMachine("tdv2215");
                Assert.That(PumpUntil(() => vm.ConsolePanel.MachineText == "Machine: Tandberg TDV 2215 (tdv2215)", 3000),
                    Is.True, "after a switch from the window: " + vm.ConsolePanel.MachineText);

                Assert.That(window.HostForTests.RunCommand("machine.stop"), Is.True, "machine.stop");
                Assert.That(PumpUntil(() => vm.ConsolePanel.MachineText == "No machine attached", 3000),
                    Is.True, "after machine.stop: " + vm.ConsolePanel.MachineText);

                RetroCore.Hosting.Abstractions.MachineCatalogueEntry? board = null;
                System.Collections.Generic.IReadOnlyList<RetroCore.Hosting.Abstractions.MachineCatalogueEntry> all =
                    window.HostForTests.Catalogue.Entries;
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Id == "pcat486-cs4031")
                    {
                        board = all[i];
                    }
                }
                Assert.That(board, Is.Not.Null, "the 486 board is in the catalogue");
                window.HostForTests.Session.Attach(board!);
                Assert.That(PumpUntil(() => vm.ConsolePanel.MachineText == "Machine: 486 board, C&T CS4031 + AMI BIOS (pcat486-cs4031)", 3000),
                    Is.True, "after an attach that printed nothing in the console: " + vm.ConsolePanel.MachineText);
            }
            finally
            {
                window.Close();
            }
        }
    }
}
