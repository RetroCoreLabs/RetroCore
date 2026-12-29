//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;

using RetroCore.Hosting.Machines.Config;
using RetroCore.Abstractions.Paths;
using RetroCore.Hosting;
using RetroCore.Machines.Base;
using RetroCore.Machines.RiscV;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// What the program does at launch, and how it starts a machine.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Launch (Ronny's decision, 2026-11-18): with no <c>--machine</c> nothing starts - no machine,
    /// and no window, dialog or gallery opens by itself, even when a machine was used last time.
    /// The screen area says how to pick one. With <c>--machine &lt;id&gt;</c> that machine starts.
    /// </para>
    /// <para>
    /// Starting a machine: the disks saved for it are in the drives before its CPU runs its first
    /// instruction, as on a real machine whose disk is in the drive before the power is switched
    /// on. They used to go in after the machine had started, so a PC/AT BIOS checking its drives
    /// at power-on reported "DRIVE NOT READY ERROR". The test machine is the RISC-V xv6 machine:
    /// it needs no ROM, so it runs with nothing but the saved disk, and it has one disk slot.
    /// </para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class StartupStartsNothingTests
    {
        /// <summary>A machine the window starts in these tests (a terminal: small and quick).</summary>
        private const string TerminalId = "tdv2215";

        /// <summary>The machine with a saved disk.</summary>
        private const string DiskMachineId = "riscv64-xv6";

        /// <summary>
        /// A launch with no <c>--machine</c> starts no machine, opens no other window and shows the
        /// "no machine running" line - even with a last-used machine on record.
        /// </summary>
        [AvaloniaTest]
        public void LaunchWithNoMachine_StartsNothing_AndOpensNoWindow()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStartup");

            // A last-used machine on record must not be booted.
            RetroCore.Desktop.Hosting.Config.RetroCoreConfigService seed =
                new RetroCore.Desktop.Hosting.Config.RetroCoreConfigService(temp.Path);
            seed.SetLastMachine(TerminalId);

            MainWindow window = new MainWindow((string?)null);
            try
            {
                window.Show();
                PumpFor(500);

                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.Null, "no machine starts at launch");
                Assert.That(window.HostForTests.Session.IsAttached, Is.False, "no machine is attached");
                Assert.That(window.OwnedWindows.Count, Is.EqualTo(0), "no window or dialog opens by itself");

                TextBlock? line = window.FindControl<TextBlock>("NoMachineLine");
                Assert.That(line, Is.Not.Null);
                Assert.That(line!.Text, Is.EqualTo(MainWindow.NoMachineText), "the screen area says how to pick a machine");
            }
            finally
            {
                window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// A launch with <c>--machine &lt;id&gt;</c> starts that machine, and the "no machine
        /// running" line goes.
        /// </summary>
        [AvaloniaTest]
        public void LaunchWithAMachine_StartsThatMachine()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreStartup", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = new MainWindow(TerminalId);
            try
            {
                window.Show();
                PumpFor(500);

                Assert.That(window.HostForTests.Session.CurrentEntry, Is.Not.Null, "the machine asked for starts");
                Assert.That(window.HostForTests.Session.CurrentEntry!.Id, Is.EqualTo(TerminalId));
                Assert.That(window.HostForTests.Engine.AutoRun, Is.True, "and it runs");
                Assert.That(window.OwnedWindows.Count, Is.EqualTo(0), "no window or dialog opens by itself");
                Assert.That(window.FindControl<TextBlock>("NoMachineLine")!.Text, Is.Empty);
            }
            finally
            {
                window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// A launch with <c>--setup</c> naming a setup the board does not have starts nothing and
        /// says why in the screen area and on the status line, also after the debugger's own
        /// start-up line. Before 2026-12-28 the status line held only the debugger's line, and the
        /// machine went on the Recent list as if it had started.
        /// </summary>
        [AvaloniaTest]
        public void LaunchWithASetupThatIsNotThere_SaysWhyInPlainSight()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStartup");
            // With a settings file here, the machine used last is not taken over from the old settings file
            // (ui-prefs.json) of the user who runs the tests.
            System.IO.File.WriteAllText(System.IO.Path.Combine(temp.Path, "config.json"), "{}");
            StartupArguments startup = StartupArguments.Parse(new[] { "--machine", TerminalId, "--setup", "Nothing" });
            MainWindow window = new MainWindow(startup.MachineId, null, startup.Options);
            try
            {
                window.Show();
                PumpFor(500);

                Assert.That(window.HostForTests.Session.IsAttached, Is.False, "no machine starts");
                string line = window.FindControl<TextBlock>("NoMachineLine")!.Text ?? string.Empty;
                Assert.That(line, Does.Contain("'Nothing'").And.Contain(TerminalId), "the screen area says why");
                Assert.That(line, Does.Contain(MainWindow.NoMachineText), "and how to pick a machine");
                Assert.That(((RetroCore.Desktop.ViewModels.MainWindowViewModel)window.DataContext!).StatusText, Does.Contain("'Nothing'"), "the status line says why");
                Assert.That(window.ConfigForTests.Global.LastMachineId, Is.Null.Or.Empty, "not remembered as a machine that was used");
            }
            finally
            {
                window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// A machine started while none runs has its saved disk in the drive before its first
        /// instruction.
        /// </summary>
        [AvaloniaTest]
        public void FromNoMachine_SavedDiskIsInBeforeTheFirstInstruction()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStartup");
            MainWindow window = new MainWindow((string?)null);
            RunGateProbe? probe = null;
            try
            {
                window.Show();
                PumpFor(200);
                string image = SaveADisk(window, temp.Path);

                // Power off, so the next start attaches a machine to an empty host.
                Assert.That(window.HostForTests.RunCommand("machine.stop"), Is.True);
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.Null, "precondition: no machine");

                probe = new RunGateProbe(window);
                window.SwitchMachine(DiskMachineId);
                AssertDiskWasInBeforeItRan(window, probe, image);
            }
            finally
            {
                probe?.Stop(window);

                // machine.stop lets go of the disk image file, so the test's folder can be deleted.
                window.HostForTests.RunCommand("machine.stop");
                window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// Switching from a running machine to one with a saved disk: the new machine does not run
        /// an instruction before its disk is in (the run state of the old machine carried over to
        /// the new one, so it started at once).
        /// </summary>
        [AvaloniaTest]
        public void SwitchFromARunningMachine_SavedDiskIsInBeforeTheFirstInstruction()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreStartup", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = new MainWindow((string?)null);
            RunGateProbe? probe = null;
            try
            {
                window.Show();
                PumpFor(200);
                string image = SaveADisk(window, temp.Path);
                window.SwitchMachine(TerminalId);
                PumpFor(300);
                Assert.That(window.HostForTests.Engine.AutoRun, Is.True, "precondition: the terminal runs");

                probe = new RunGateProbe(window);
                window.SwitchMachine(DiskMachineId);
                AssertDiskWasInBeforeItRan(window, probe, image);
            }
            finally
            {
                probe?.Stop(window);

                // machine.stop lets go of the disk image file, so the test's folder can be deleted.
                window.HostForTests.RunCommand("machine.stop");
                window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// Checks that the machine runs, with its disk in, and was not allowed to run before.
        /// </summary>
        /// <param name="window">The window running the machine.</param>
        /// <param name="probe">The probe made before the start.</param>
        /// <param name="image">The saved disk image.</param>
        private static void AssertDiskWasInBeforeItRan(MainWindow window, RunGateProbe probe, string image)
        {
            MachineBase? machine = window.HostForTests.Engine.CurrentMachine;
            Assert.That(machine, Is.InstanceOf<RiscV64Xv6Machine>(), "the machine started");
            Assert.That(machine!.StorageManager.IsMounted(RiscVVirt.DiskSlot, 0), Is.True,
                "precondition: the saved disk " + image + " is mounted");
            Assert.That(probe.Problem, Is.Empty, "the disks must go in before the machine is powered on");
            Assert.That(window.HostForTests.Engine.AutoRun, Is.True, "the machine runs once its disk is in");
            Assert.That(probe.RanWithDisk, Is.True, "running was switched on after the disk went in");
        }

        /// <summary>
        /// Starts the xv6 machine once (which makes its first setup), writes a small disk image
        /// and saves it as that machine's disk.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <param name="root">The test's settings root.</param>
        /// <returns>The image path.</returns>
        private static string SaveADisk(MainWindow window, string root)
        {
            window.SwitchMachine(DiskMachineId);
            Assert.That(window.HostForTests.Engine.CurrentMachine, Is.InstanceOf<RiscV64Xv6Machine>(), "precondition: xv6 starts");
            string image = Path.Combine(root, "test-disk.img");
            File.WriteAllBytes(image, new byte[64 * 1024]);
            MachineConfigKey key = new MachineConfigKey(
                RetroCorePaths.GetMachineFolderName(typeof(RiscV64Xv6Machine)), DiskMachineId);
            window.ConfigForTests.Machines.RecordMount(key, RiscVVirt.DiskSlot, 0, image, false);
            Assert.That(window.ConfigForTests.Machines.GetMachine(key).Storage?.Disks, Is.Not.Null.And.Not.Empty, "precondition: the disk is saved");
            return image;
        }

        /// <summary>Pumps the dispatcher so posted UI work runs.</summary>
        /// <param name="milliseconds">How long to pump.</param>
        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(20);
            }
        }

        /// <summary>
        /// Watches the moments the xv6 machine could first run, in a fixed order rather than by
        /// timing: when it is attached (a fresh machine has no disk in yet, so it must not be
        /// allowed to run then), and when running is switched on (its disk must be in by then).
        /// </summary>
        private sealed class RunGateProbe
        {
            /// <summary>The engine whose run flag is watched.</summary>
            private readonly EmulationEngine _engine;

            /// <summary>Initializes a probe and starts watching.</summary>
            /// <param name="window">The window whose host is watched.</param>
            public RunGateProbe(MainWindow window)
            {
                _engine = window.HostForTests.Engine;
                window.HostForTests.Session.OnAttached += OnAttached;
                _engine.OnRunStateChanged += OnRunStateChanged;
            }

            /// <summary>Gets what went wrong, or an empty string.</summary>
            public string Problem { get; private set; } = string.Empty;

            /// <summary>Gets a value indicating whether running was switched on with the disk in.</summary>
            public bool RanWithDisk { get; private set; }

            /// <summary>Stops watching.</summary>
            /// <param name="window">The window passed to the constructor.</param>
            public void Stop(MainWindow window)
            {
                window.HostForTests.Session.OnAttached -= OnAttached;
                _engine.OnRunStateChanged -= OnRunStateChanged;
            }

            /// <summary>A machine was attached.</summary>
            /// <param name="machine">The machine.</param>
            /// <param name="entry">Its catalogue entry.</param>
            private void OnAttached(object machine, RetroCore.Hosting.Abstractions.MachineCatalogueEntry? entry)
            {
                if (machine is RiscV64Xv6Machine && _engine.AutoRun)
                {
                    Problem += "The machine was allowed to run the moment it was attached, before its disk went in. ";
                }
            }

            /// <summary>Running was switched on or off.</summary>
            /// <param name="running">True when switched on.</param>
            private void OnRunStateChanged(bool running)
            {
                if (!running || _engine.CurrentMachine is not RiscV64Xv6Machine xv6)
                {
                    return;
                }

                if (xv6.StorageManager.IsMounted(RiscVVirt.DiskSlot, 0))
                {
                    RanWithDisk = true;
                }
                else
                {
                    Problem += "Running was switched on before the disk went in. ";
                }
            }
        }
    }
}
