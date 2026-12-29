//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;

using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Printing;
using RetroCore.Machines.Base;
using RetroCore.Machines.PCAT;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting.Config;

using NUnit.Framework;

using RetroCore.Buses.Isa;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Load on the Setups page in the running program (Ronny, 2026-11-18, after the first version
    /// restarted the machine at once): Load only fills the settings window, which stays open, and
    /// nothing restarts; Save + reboot puts the setup in use and restarts the machine, and does
    /// not restart it when the setup holds what runs already; Cancel leaves the running machine
    /// and the setup in use as they were; the program itself never closes.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineSetupsLoadInAppTests
    {
        /// <summary>
        /// Load keeps the settings window open with the loaded setup in it; the machine is not
        /// restarted, the setup in use does not change, and the program stays open.
        /// </summary>
        [AvaloniaTest]
        public void Load_KeepsTheWindowOpen_AndRestartsNothing()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreSetupsInApp", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = Start(out MachineConfigKey key, out Flag programClosed);
            try
            {
                MachineConfigWindow settings = OpenWithTwoSetups(window, temp.Path, key, differ: true);
                MachineBase running = window.HostForTests.Engine.CurrentMachine!;

                LoadInWindow(settings, "Default");

                Assert.That(window.MachineConfigWindowForTests, Is.SameAs(settings), "the settings window stays open");
                Assert.That(settings.IsVisible, Is.True);
                Assert.That(settings.PendingSetup, Is.EqualTo("Default"), "the window shows the loaded setup");
                Assert.That(settings.Title, Does.Contain("setup Default"));
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.SameAs(running), "the machine is not restarted");
                Assert.That(InUse(temp.Path, key), Is.EqualTo("Other"), "the setup in use does not change on Load");
                Assert.That(programClosed.Set, Is.False, "the program stays open");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Save + reboot after Load puts the setup in use and restarts the machine with it; the
        /// program stays open.
        /// </summary>
        [AvaloniaTest]
        public void SaveAfterLoad_PutsTheSetupInUse_AndRestarts()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreSetupsInApp", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = Start(out MachineConfigKey key, out Flag programClosed);
            try
            {
                MachineConfigWindow settings = OpenWithTwoSetups(window, temp.Path, key, differ: true);
                MachineBase running = window.HostForTests.Engine.CurrentMachine!;
                LoadInWindow(settings, "Default");

                Press(settings, "Save + reboot");
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine != null
                    && !ReferenceEquals(window.HostForTests.Engine.CurrentMachine, running), 5000), Is.True,
                    "the machine restarts with the setup");
                Assert.That(InUse(temp.Path, key), Is.EqualTo("Default"));
                Assert.That(window.MachineConfigWindowForTests, Is.Null, "the settings window closes on save");
                Assert.That(programClosed.Set, Is.False, "the program stays open");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Cancel after Load leaves the running machine and the setup in use as they were.
        /// </summary>
        [AvaloniaTest]
        public void CancelAfterLoad_LeavesEverythingAsItWas()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreSetupsInApp", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = Start(out MachineConfigKey key, out Flag programClosed);
            try
            {
                MachineConfigWindow settings = OpenWithTwoSetups(window, temp.Path, key, differ: true);
                MachineBase running = window.HostForTests.Engine.CurrentMachine!;
                LoadInWindow(settings, "Default");

                Press(settings, "Cancel");
                PumpFor(300);
                Assert.That(window.MachineConfigWindowForTests, Is.Null, "the window closes");
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.SameAs(running), "the machine runs on");
                Assert.That(InUse(temp.Path, key), Is.EqualTo("Other"), "the setup in use is the same");
                Assert.That(programClosed.Set, Is.False);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Save + reboot after loading a setup that holds what the machine runs already puts it in
        /// use without a restart.
        /// </summary>
        [AvaloniaTest]
        public void SaveAfterLoadingTheSameSettings_DoesNotRestart()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreSetupsInApp", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = Start(out MachineConfigKey key, out Flag programClosed);
            try
            {
                MachineConfigWindow settings = OpenWithTwoSetups(window, temp.Path, key, differ: false);
                MachineBase running = window.HostForTests.Engine.CurrentMachine!;
                LoadInWindow(settings, "Default");

                Press(settings, "Save + reboot");
                PumpFor(500);
                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.SameAs(running), "nothing differs, so no restart");
                Assert.That(InUse(temp.Path, key), Is.EqualTo("Default"), "the setup is in use");
                Assert.That(window.ConfigForTests.Machines.HasUnsavedChanges(key), Is.False, "nothing was edited after Load, so there is nothing to save");
                Assert.That(programClosed.Set, Is.False);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The settings window filled from a setup shows the setup's settings on every page:
        /// options, cards, printers, controllers and disks.
        /// </summary>
        [AvaloniaTest]
        public void ShowSetup_FillsEveryPage()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreSetupsInApp", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow? window = null;
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa3=parallel" });
                window = new MachineConfigWindow(typeof(PcAt386Machine), new Dictionary<string, string>(), "PC/AT 386", "pcat386", machine, null, null);
                window.AddPrinters(machine, null, list => { });
                window.AddControllers(machine.ControllerPorts, null, false, null, (list, keyboard) => { });
                window.AddSetups(new MachineSetupsPanel(new MachineConfigStore(temp.Path), new MachineConfigKey("PCAT", "pcat386"), "PC/AT 386", () => { }, name => { }),
                    "Default", name => true, new List<string>());
                window.Show();

                string printerPort = machine.PrinterPorts.Count > 0 ? machine.PrinterPorts[0].PortId : "";
                Assert.That(printerPort, Is.Not.Empty, "precondition: the parallel card gives a printer port");
                List<IsaSlotEntry> cards = new List<IsaSlotEntry>();
                cards.Add(new IsaSlotEntry { Slot = 2, Card = "serial" });
                window.ShowSetup(
                    "Games",
                    new Dictionary<string, string> { ["mouse"] = "com2" },
                    cards,
                    IsaCardSetup.CurrentListVersion,
                    new List<PrinterPortSettings> { new PrinterPortSettings { Port = printerPort, Raw = true, RawFile = "games-print.bin" } },
                    new List<ControllerPortSettings>(),
                    true,
                    new List<string> { "hd 0: games.img" });

                List<Control> found = new List<Control>();
                LogicalTreeSearch.Collect(window, found);
                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "option-mouse")), Is.EqualTo("com2"), "options");
                Assert.That(Selected(Find<ComboBox>(found, "isa-slot2-card")), Does.Contain("serial").IgnoreCase, "cards");
                Assert.That(Find<SelectableTextBlock>(found, "printer-ini-line").Text, Does.Contain("games-print.bin"), "printers");

                Assert.That(Find<TextBlock>(found, "setup-disks").Text, Does.Contain("games.img"), "disks");
                Assert.That(window.Title, Does.Contain("setup Games"));
            }
            finally
            {
                window?.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// The Controllers page filled from a setup shows the setup's keyboard joystick switch.
        /// </summary>
        [AvaloniaTest]
        public void ShowSetup_FillsTheControllersPage()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreSetupsInApp", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            RetroCore.Machines.C64.C64Machine machine = new RetroCore.Machines.C64.C64Machine();
            MachineConfigWindow window = new MachineConfigWindow(typeof(RetroCore.Machines.C64.C64Machine), new Dictionary<string, string>(), "Commodore 64", values => { });
            try
            {
                Assert.That(machine.ControllerPorts.Ports.Count, Is.GreaterThan(0), "precondition: the C64 has joystick ports");
                window.AddControllers(machine.ControllerPorts, null, false, null, (list, keyboard) => { });
                window.AddSetups(new MachineSetupsPanel(new MachineConfigStore(temp.Path), new MachineConfigKey("C64", "C64"), "Commodore 64", () => { }, name => { }),
                    "Default", name => true, null);
                window.Show();
                Assert.That(Find<CheckBox>(Controls(window), "controller-keyboard").IsChecked, Is.False);

                window.ShowSetup("Games", new Dictionary<string, string>(), null, 0, null, new List<ControllerPortSettings>(), true, null);
                Assert.That(Find<CheckBox>(Controls(window), "controller-keyboard").IsChecked, Is.True, "the setup's keyboard joystick switch");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Save + reboot on a machine that is powered off saves and powers it on (TODO item 17:
        /// before, it built the machine again and left it off).
        /// </summary>
        [AvaloniaTest]
        public void SaveAndReboot_OnAPoweredOffMachine_PowersItOn()
        {
            // The terminal must run its firmware here, so the root gets its ROM files.
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreSetupsInApp", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = Start(out MachineConfigKey key, out Flag programClosed);
            try
            {
                window.PowerOff();
                Assert.That(window.IsPoweredOff, Is.True, "precondition: the machine is powered off");
                window.OpenMachineConfig();
                MachineConfigWindow settings = window.MachineConfigWindowForTests!;
                Assert.That(settings, Is.Not.Null);

                Press(settings, "Save + reboot");
                Assert.That(PumpUntil(() => !window.IsPoweredOff && window.HostForTests.Engine.CurrentMachine != null
                    && window.HostForTests.Engine.AutoRun, 5000), Is.True, "Save + reboot powers the machine on");
                Assert.That(programClosed.Set, Is.False);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The settings window shows the printer settings the machine runs with, also those typed in the
        /// console, and Save + reboot keeps them.
        /// </summary>
        [AvaloniaTest]
        public void SaveAndReboot_KeepsThePrinterSettingsTypedInTheConsole()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreSetupsInApp", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = Start(out _, out _);
            try
            {
                MachineBase running = window.HostForTests.Engine.CurrentMachine!;
                window.HostForTests.RunCommand("machine.print.setup printer pdf=on");
                window.OpenMachineConfig();
                MachineConfigWindow settings = window.MachineConfigWindowForTests!;
                Assert.That(Find<CheckBox>(Controls(settings), "printer-printer-pdf").IsChecked, Is.True, "the window shows it");

                Press(settings, "Save + reboot");
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine != null
                    && !ReferenceEquals(window.HostForTests.Engine.CurrentMachine, running), 5000), Is.True, "the machine restarts");
                RetroCore.Abstractions.Printing.IPrinterPortMachine next = (RetroCore.Abstractions.Printing.IPrinterPortMachine)window.HostForTests.Engine.CurrentMachine!;
                Assert.That(next.PrinterPorts[0].Settings?.Pdf, Is.True, "the new machine has it");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Save as on the Setups page keeps what the console changed: the printer settings and an option
        /// given at the start.
        /// </summary>
        [AvaloniaTest]
        public void SaveAs_KeepsWhatWasGivenAtTheStartAndInTheConsole()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.CreateWithRoms("RetroCoreSetupsInApp", typeof(RetroCore.Machines.TDV2215.TDV2215Machine));
            MainWindow window = Start(out MachineConfigKey key, out _);
            try
            {
                window.HostForTests.RunCommand("machine.stop");
                window.HostForTests.RunCommand("machine.start tdv2215 --args \"--display-scaling=fill\"");
                Assert.That(((MachineBase)window.HostForTests.Engine.CurrentMachine!).DisplayScalingModeName, Is.EqualTo("fill").IgnoreCase, "the option was given");
                window.HostForTests.RunCommand("machine.print.setup printer pdf=on");
                window.OpenMachineConfig();
                MachineConfigWindow settings = window.MachineConfigWindowForTests!;
                Find<TextBox>(Controls(settings), "setups-name").Text = "Mine";
                Click(settings, "setups-save-as");

                MachineConfig saved = new RetroCoreConfigService(temp.Path).Machines.Setups.ReadSetup(key, "Mine")!;
                Assert.That(saved.Printers![0].Pdf, Is.True);
                Assert.That(saved.Options!["display-scaling"], Is.EqualTo("fill"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>Set once something happened.</summary>
        private sealed class Flag
        {
            /// <summary>True once set.</summary>
            public bool Set;
        }

        /// <summary>
        /// Opens the program with the terminal machine running, in the test's settings root.
        /// </summary>
        private static MainWindow Start(out MachineConfigKey key, out Flag closed)
        {
            MainWindow window = new MainWindow();
            Flag flag = new Flag();
            window.Closed += (_, _) => flag.Set = true;
            closed = flag;
            window.Show();
            PumpFor(200);
            window.SwitchMachine("tdv2215");
            Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine != null, 5000), Is.True, "the terminal starts");
            MachineBase machine = window.HostForTests.Engine.CurrentMachine!;
            key = new MachineConfigKey(RetroCorePaths.GetMachineFolderName(machine.GetType()), machine.GetDescription()!.Id);
            return window;
        }

        /// <summary>
        /// Opens the settings window and makes two setups: "Default" (the first) and "Other", in
        /// use. When <paramref name="differ"/> is true, "Default" gets a setting the running
        /// machine does not have (a port binding), so putting it in use needs a restart.
        /// </summary>
        private static MachineConfigWindow OpenWithTwoSetups(MainWindow window, string root, MachineConfigKey key, bool differ)
        {
            window.OpenMachineConfig();
            MachineConfigWindow settings = window.MachineConfigWindowForTests!;
            Assert.That(settings, Is.Not.Null);
            Find<TextBox>(Controls(settings), "setups-name").Text = "Other";
            Click(settings, "setups-save-as");
            Assert.That(InUse(root, key), Is.EqualTo("Other"));

            // "Default" is written again on disk through a second store, from "Other" (with the
            // running BIOS settings, as Save over keeps them), then "Other" is made the one in use
            // again: the two hold the same, or Default has one setting more.
            RetroCoreConfigService side = new RetroCoreConfigService(root);
            MachineConfig defaults = side.Machines.Setups.ReadSetup(key, "Other")!;
            if (differ)
            {
                defaults.Ports = new Dictionary<string, PortBinding> { ["test-port"] = new PortBinding { Kind = PortBinding.KindNone } };
            }
            Assert.That(side.Machines.Setups.SaveOver(key, "Default", defaults, out string? problem), Is.True, problem);
            Assert.That(side.Machines.Setups.Load(key, "Other", out problem), Is.True, problem);
            PanelOf(settings).Refresh();
            return settings;
        }

        /// <summary>Selects a setup on the Setups page and presses Load.</summary>
        private static void LoadInWindow(MachineConfigWindow settings, string name)
        {
            Assert.That(PanelOf(settings).Select(name), Is.True);
            Click(settings, "setups-load");
            // A question about unsaved changes, if any: throw them away.
            Border question = Find<Border>(Controls(settings), "setups-question");
            if (question.IsVisible)
            {
                Click(settings, "setups-answer-1");
            }
            PumpFor(300);
        }

        /// <summary>The setup in use, read from disk.</summary>
        private static string InUse(string root, MachineConfigKey key)
        {
            return new RetroCoreConfigService(root).Machines.CurrentSetupName(key);
        }

        /// <summary>The Setups page of a settings window.</summary>
        private static MachineSetupsPanel PanelOf(Window window)
        {
            List<Control> found = Controls(window);
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is MachineSetupsPanel panel) return panel;
            }
            Assert.Fail("no Setups page in the window");
            return null!;
        }

        /// <summary>Presses a button by caption.</summary>
        private static void Press(Window window, string caption)
        {
            List<Button> buttons = LogicalTreeSearch.ButtonsCaptioned(window, caption);
            Assert.That(buttons.Count, Is.GreaterThan(0), "no button " + caption);
            buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        /// <summary>Presses a button by name.</summary>
        private static void Click(Window window, string name)
        {
            Find<Button>(Controls(window), name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        /// <summary>The text of a dropdown's selected item.</summary>
        private static string Selected(ComboBox box)
        {
            object? item = box.SelectedItem;
            if (item is ComboBoxItem cbi) return cbi.Content?.ToString() ?? "";
            return item?.ToString() ?? "";
        }

        /// <summary>Every control of a window.</summary>
        private static List<Control> Controls(Window window)
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(window, found);
            return found;
        }

        /// <summary>Finds a control by name, or fails the test.</summary>
        private static T Find<T>(List<Control> found, string name)
            where T : Control
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is T match && match.Name == name) return match;
            }
            Assert.Fail("no " + typeof(T).Name + " named " + name);
            return null!;
        }

        /// <summary>Runs the UI for a while.</summary>
        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }
        }

        /// <summary>Runs the UI until a condition holds or the time is up.</summary>
        private static bool PumpUntil(Func<bool> condition, int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                if (condition()) return true;
                Thread.Sleep(20);
            }
            Dispatcher.UIThread.RunJobs();
            return condition();
        }
    }
}
