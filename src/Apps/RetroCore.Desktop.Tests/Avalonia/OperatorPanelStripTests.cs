//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Desktop.Controls;
using NUnit.Framework;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Operator panel strip in the main window's toolbar shows the keys and lamps of a machine
    /// with no drawn panel in its Display tab; a machine whose Display tab is its panel, and a
    /// machine without a panel, show none.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class OperatorPanelStripTests
    {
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

        private static Button? FindKey(OperatorPanelStrip strip, string label)
        {
            for (int i = 0; i < strip.Children.Count; i++)
            {
                if (strip.Children[i] is Button b && (b.Content as string) == label) return b;
            }

            return null;
        }

        /// <summary>
        /// An S/370's drawn panel is its Display tab: the toolbar shows no keys, lamps or PANEL button;
        /// View, Operator Panel is offered and brings the panel's tab to the front; the panel commands
        /// still work.
        /// </summary>
        [AvaloniaTest]
        public void A_machine_with_its_panel_in_the_Display_tab_shows_no_strip()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("operator-panel-s370");
            MainWindow window = new MainWindow();
            try
            {
                window.Show();
                window.SwitchMachine("s370-generic");
                ViewModels.MainWindowViewModel vm = (ViewModels.MainWindowViewModel)window.DataContext!;
                Assert.That(PumpUntil(() => vm.DisplayPanel.IsShowingPanel, 5000), Is.True, "the Display tab shows the panel");
                OperatorPanelStrip strip = window.OperatorPanelForTests;
                Assert.That(strip.IsVisible, Is.False, "nothing on the toolbar");
                Assert.That(strip.Children.Count, Is.EqualTo(0), "no key, lamp or PANEL button");
                Assert.That(strip.KeyCount + strip.LampCount, Is.EqualTo(0));
                Assert.That(strip.OffersDrawnPanel, Is.False);

                Assert.That(vm.HasDrawnPanel, Is.True, "View, Operator Panel is shown");
                MenuItem? item = null;
                List<global::Avalonia.LogicalTree.ILogical> all = new List<global::Avalonia.LogicalTree.ILogical>(global::Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(window));
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] is MenuItem m && (m.Header as string) == "_Operator Panel") item = m;
                }

                Assert.That(item, Is.Not.Null, "the View menu has Operator Panel");
                Assert.That(item!.Command, Is.SameAs(vm.OpenOperatorPanelCommand));
                vm.OpenOperatorPanelCommand.Execute(null);
                Assert.That(window.OperatorPanelWindowForTests, Is.Null, "no second copy in a window");
                Assert.That(((Dock.Model.Core.IDock)vm.DisplayPanel.Owner!).ActiveDockable, Is.SameAs(vm.DisplayPanel), "the panel's tab is in front");

                // The command a strip click ran still reaches the machine.
                S370MachineBase machine = (S370MachineBase)window.HostForTests.Engine.CurrentMachine!;
                byte stored = 0;
                window.HostForTests.Engine.Invoke(() =>
                {
                    machine.S370.CpuReset();
                    machine.S370.Registers.SetGeneral(5, 0x12345678);
                    window.HostForTests.RunCommand("panel.press store-status");
                    stored = machine.MainStorage[384 + 20];
                });
                Assert.That(stored, Is.EqualTo((byte)0x12), "panel.press stored general register 5 at 384 + 20 (GA22-7000-4 page 54)");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>The toolbar-panel option of the attached S/370: usual shows the strip though the panel is the Display tab, none and auto hide it.</summary>
        [AvaloniaTest]
        public void Toolbar_panel_option_shows_and_hides_the_strip()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("operator-panel-option");
            MainWindow window = new MainWindow();
            try
            {
                window.Show();
                window.SwitchMachine("s370-generic");
                ViewModels.MainWindowViewModel vm = (ViewModels.MainWindowViewModel)window.DataContext!;
                Assert.That(PumpUntil(() => vm.DisplayPanel.IsShowingPanel, 5000), Is.True, "the Display tab shows the panel");
                S370MachineBase machine = (S370MachineBase)window.HostForTests.Engine.CurrentMachine!;
                OperatorPanelStrip strip = window.OperatorPanelForTests;

                // The way an .ini script sets it; no call to the strip from here.
                window.HostForTests.RunCommand("machine.stop");
                window.HostForTests.RunCommand("machine.start s370-generic --args \"--toolbar-panel=usual\"");
                Assert.That(PumpUntil(() => strip.IsVisible, 5000), Is.True, "usual");
                machine = (S370MachineBase)window.HostForTests.Engine.CurrentMachine!;
                Assert.That(machine.ToolbarPanelName, Is.EqualTo(ToolbarPanelOption.Usual));
                Assert.That(strip.KeyCount, Is.GreaterThan(0), "usual: the keys");
                Assert.That(FindKey(strip, "LOAD"), Is.Not.Null, "usual: the LOAD key");

                machine.ApplyHostDisplayOptions(new[] { "--toolbar-panel=auto" });
                strip.ShowMachine(machine, machine.ToolbarPanelName);
                Assert.That(strip.IsVisible, Is.False, "auto: the panel is the Display tab");

                strip.ShowMachine(new KeysMachine(), ToolbarPanelOption.None);
                Assert.That(strip.IsVisible, Is.False, "none, for a machine with keys and no drawing");
                strip.ShowMachine(new KeysMachine(), ToolbarPanelOption.Auto);
                Assert.That(strip.IsVisible, Is.True, "auto, for the same machine");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>A machine with keys and lamps but no drawn Display panel keeps its strip, and a click reports the key.</summary>
        [AvaloniaTest]
        public void A_machine_with_keys_and_no_drawing_keeps_the_strip()
        {
            OperatorPanelStrip strip = new OperatorPanelStrip();
            KeysMachine machine = new KeysMachine();
            string? pressed = null;
            strip.KeyClicked += (key, argument) => pressed = key.Name;
            strip.ShowMachine(machine);
            Assert.That(strip.IsVisible, Is.True);
            Assert.That(strip.KeyCount, Is.EqualTo(2));
            Assert.That(strip.LampCount, Is.EqualTo(1));
            Assert.That(strip.OffersDrawnPanel, Is.False);
            Assert.That(FindKey(strip, "POKE")!.Flyout, Is.Not.Null, "POKE takes an address");
            FindKey(strip, "BOOT")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(pressed, Is.EqualTo("boot"));
            Assert.That(strip.IsLampDrawnLit("busy"), Is.False);
            machine.Busy = true;
            strip.RefreshLamps();
            Assert.That(strip.IsLampDrawnLit("busy"), Is.True, "the lamp is drawn lit");
            strip.ShowMachine(null);
            Assert.That(strip.IsVisible, Is.False);
        }

        /// <summary>A machine without an operator panel shows no strip.</summary>
        [AvaloniaTest]
        public void A_machine_without_keys_shows_no_panel()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("operator-panel-none");
            MainWindow window = new MainWindow();
            try
            {
                window.Show();
                OperatorPanelStrip strip = window.OperatorPanelForTests;
                strip.ShowMachine(new KeysMachine());
                Assert.That(strip.IsVisible, Is.True, "precondition: shown for a machine with keys");

                window.SwitchMachine("tdv2215");
                Assert.That(PumpUntil(() => !strip.IsVisible, 5000), Is.True, "the terminal has no operator panel");
                Assert.That(((ViewModels.MainWindowViewModel)window.DataContext!).HasDrawnPanel, Is.False, "no View, Operator Panel");
                Assert.That(strip.KeyCount, Is.EqualTo(0));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>A machine with two keys and a lamp and no drawn panel.</summary>
        private sealed class KeysMachine : IOperatorPanelMachine
        {
            /// <summary>The panel.</summary>
            private readonly OperatorPanelElement[] _panel;

            /// <summary>Make it.</summary>
            public KeysMachine()
            {
                _panel = new OperatorPanelElement[]
                {
                    new OperatorKey("boot", "BOOT", "Boot the machine.", _ => "booted"),
                    new OperatorKey("poke", "POKE", "Poke an address.", _ => "poked") { ArgumentName = "address" },
                    new OperatorLamp("busy", "BUSY", "Lit while busy.", () => Busy),
                };
            }

            /// <summary>Gets or sets a value indicating whether the lamp is lit.</summary>
            public bool Busy { get; set; }

            /// <inheritdoc/>
            public IReadOnlyList<OperatorPanelElement> OperatorPanel => _panel;
        }
    }
}
