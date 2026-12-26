//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;

using RetroCore.Hosting.Machines.Config;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using RetroCore.Machines.RiscV;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Power Off keeps the machine selected, switched off (Ronny, 2026-11-18): its settings window
    /// works while it is off, and Save + reboot there starts the same machine with the new setting
    /// (TODO item 17, 2026-11-22, replaced "a change saved there does not switch it on"). A powered-off machine is not "no machine": that is the
    /// state at launch only.
    /// </summary>
    /// <remarks>
    /// The machine is the RISC-V xv6 machine (no ROM needed); the setting changed is its
    /// <c>rtc-base</c> option, a free-text value, so the test types into the settings window the
    /// way a person would.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class PowerOffKeepsTheMachineTests
    {
        /// <summary>The machine powered off and on.</summary>
        private const string MachineId = "riscv64-xv6";

        /// <summary>The new value typed into the settings window.</summary>
        private const string NewRtcBase = "2000-01-01T00:00:00Z";

        /// <summary>
        /// Power off, change a setting in the settings window, Save + reboot: the same machine runs,
        /// with the new setting.
        /// </summary>
        [AvaloniaTest]
        public void PowerOff_KeepsTheMachine_SettingsWork_PowerOnUsesThem()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCorePowerOff");
            MainWindow window = new MainWindow((string?)null);
            try
            {
                window.Show();
                PumpFor(200);
                window.SwitchMachine(MachineId);
                Assert.That(window.HostForTests.Engine.AutoRun, Is.True, "precondition: the machine runs");

                window.PowerOff();
                PumpFor(200);

                MachineBase? off = window.HostForTests.Engine.CurrentMachine;
                Assert.That(off, Is.InstanceOf<RiscV64Xv6Machine>(), "the machine stays selected after Power Off");
                Assert.That(window.HostForTests.Session.CurrentEntry?.Id, Is.EqualTo(MachineId));
                Assert.That(window.HostForTests.Engine.AutoRun, Is.False, "it is switched off");
                Assert.That(window.IsPoweredOff, Is.True);
                Assert.That(window.FindControl<TextBlock>("NoMachineLine")!.Text, Does.EndWith(MainWindow.PoweredOffSuffix),
                    "the screen says the machine is powered off, not that there is no machine");

                // The settings window opens while the machine is off.
                window.OpenMachineConfig();
                MachineConfigWindow? settings = window.MachineConfigWindowForTests;
                Assert.That(settings, Is.Not.Null, "the settings window opens while powered off");

                TextBox rtc = Find<TextBox>(settings!, "option-" + RiscVVirt.RtcBaseOption);
                rtc.Text = NewRtcBase;
                Press(settings!, "Save + reboot");
                PumpFor(300);

                MachineConfigKey key = new MachineConfigKey(RetroCorePaths.GetMachineFolderName(typeof(RiscV64Xv6Machine)), MachineId);
                Assert.That(window.ConfigForTests.Machines.GetMachineOptions(key)[RiscVVirt.RtcBaseOption], Is.EqualTo(NewRtcBase),
                    "the new setting is saved");
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.InstanceOf<RiscV64Xv6Machine>(), "still the same machine");
                Assert.That(window.HostForTests.Session.CurrentEntry?.Id, Is.EqualTo(MachineId), "Save + reboot starts the same machine");
                Assert.That(window.HostForTests.Engine.AutoRun, Is.True, "and it runs");
                Assert.That(window.IsPoweredOff, Is.False);
                Assert.That(window.FindControl<TextBlock>("NoMachineLine")!.Text, Is.Empty);
                Assert.That(window.ConfigForTests.Machines.GetMachineOptions(key)[RiscVVirt.RtcBaseOption], Is.EqualTo(NewRtcBase),
                    "with the new setting");
            }
            finally
            {
                window.Close();
                PumpFor(100);
            }
        }

        /// <summary>
        /// The guest switching its machine off (Nuget/TODO.md item 21): the RISC-V bare machine
        /// runs its hello program, which writes the test device's poweroff. The desktop app then
        /// shows the machine powered off and still selected, as after Power Off, and nothing
        /// starts it again by itself.
        /// </summary>
        [AvaloniaTest]
        public void GuestPowerOff_ShowsTheMachineOff_AndStillSelected()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreGuestPowerOff");
            MainWindow window = new MainWindow((string?)null);
            try
            {
                window.Show();
                PumpFor(200);
                window.SwitchMachine("riscv32-bare");
                window.PowerOff();
                PumpFor(200);
                RiscV32BareMachine? machine = window.HostForTests.Engine.CurrentMachine as RiscV32BareMachine;
                Assert.That(machine, Is.Not.Null, "precondition: the RISC-V bare machine, powered off");
                Assert.That(machine!.TryLoadFile(HelloProgram()), Is.True, "the hello program goes in while the machine is off");

                window.PowerOn();
                Assert.That(window.IsPoweredOff, Is.False, "precondition: it runs");

                DateTime end = DateTime.UtcNow.AddMilliseconds(10_000);
                while (!window.IsPoweredOff && DateTime.UtcNow < end)
                {
                    Dispatcher.UIThread.RunJobs();
                    System.Threading.Thread.Sleep(20);
                }
                Assert.That(window.IsPoweredOff, Is.True, "the guest's power-off shows the machine powered off");
                Assert.That(window.HostForTests.Session.CurrentEntry?.Id, Is.EqualTo("riscv32-bare"), "still selected");
                Assert.That(window.HostForTests.Engine.AutoRun, Is.False, "not running");
                Assert.That(window.FindControl<TextBlock>("NoMachineLine")!.Text, Does.EndWith(MainWindow.PoweredOffSuffix));

                PumpFor(500);
                Assert.That(window.IsPoweredOff, Is.True, "nothing restarts it by itself");
            }
            finally
            {
                window.Close();
                PumpFor(100);
            }
        }

        /// <summary>The RISC-V package's hello program (prints Hello, then powers off); the package is found by its name, and a missing file throws.</summary>
        private static string HelloProgram()
        {
            return RetroCore.Testing.RepoFolders.PackagePath("RetroCore.Machines.RiscV", "tests", "assets", "hello", "hello-rv32.elf");
        }

        /// <summary>Presses a button by caption.</summary>
        /// <param name="window">The window.</param>
        /// <param name="caption">The button's caption.</param>
        private static void Press(Window window, string caption)
        {
            List<Button> buttons = LogicalTreeSearch.ButtonsCaptioned(window, caption);
            Assert.That(buttons.Count, Is.GreaterThan(0), "no button " + caption);
            buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        /// <summary>Finds a control by name, or fails the test.</summary>
        /// <typeparam name="T">The control type.</typeparam>
        /// <param name="window">The window to search.</param>
        /// <param name="name">The control's name.</param>
        /// <returns>The control.</returns>
        private static T Find<T>(Window window, string name)
            where T : Control
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(window, found);
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is T match && match.Name == name)
                {
                    return match;
                }
            }

            Assert.Fail("no " + typeof(T).Name + " named " + name);
            return null!;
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
    }
}
