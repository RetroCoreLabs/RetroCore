//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Printing;
using RetroCore.Machines.C64;
using RetroCore.Machines.Dragon;
using RetroCore.Machines.PCAT;
using RetroCore.Machines.Sun3;
using RetroCore.Desktop.Controls;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The pages (tabs) of the machine settings window (decided by Ronny 2026-11-18): the fixed
    /// order General, Cards, Ports, Printers, Controllers, Media, Setups, .ini (Setups just before .ini,
    /// decision 10 of the machine setups design); a page with nothing for the
    /// machine is hidden; an option is shown on the page it names; and the .ini page holds the
    /// lines that start the machine the way the window would save it.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineConfigTabsTests
    {
        /// <summary>The tab texts, in the order the window must show them.</summary>
        private static readonly string[] FixedOrder = { "General", "Cards", "Ports", "Printers", "Controllers", "Media", "Setups", ".ini" };

        /// <summary>
        /// A PC/AT with a parallel card: the pages are in the fixed order; Cards, Ports and
        /// Printers are shown; a slot is on Cards and a card's serial port on Ports.
        /// </summary>
        [AvaloniaTest]
        public void PcAt_ShowsCardsPortsAndPrinters_InTheFixedOrder()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow? window = null;
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa3=parallel" });
                window = OpenPcAt(machine);
                List<Control> found = Controls(window);

                Assert.That(Headers(found), Is.EqualTo(FixedOrder));
                Assert.That(Tab(found, "tab-general").IsVisible, Is.True);
                Assert.That(Tab(found, "tab-cards").IsVisible, Is.True);
                Assert.That(Tab(found, "tab-ports").IsVisible, Is.True);
                Assert.That(Tab(found, "tab-printers").IsVisible, Is.True);
                Assert.That(Tab(found, "tab-ini").IsVisible, Is.True);

                Assert.That(PageOf(Find<ComboBox>(found, "isa-slot1-card")), Is.EqualTo("tab-cards"));
                Assert.That(PageOf(FirstSerialPortTitle(found)), Is.EqualTo("tab-ports"));
                Assert.That(PageOf(Find<SelectableTextBlock>(found, "printer-ini-line")), Is.EqualTo("tab-printers"));
            }
            finally
            {
                window?.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// Every network card in the list, and no other card, is asked what its network is
        /// (Ronny, 2026-12-29); what is picked is in that card's lines of the startup script.
        /// </summary>
        [AvaloniaTest]
        public void OnlyNetworkCardsAreAskedAboutTheNetwork_EachForItself()
        {
            RetroIO.Network.Ethernet.EthernetLinks.RegisterFactories();
            using PcAt386Machine machine = new PcAt386Machine();
            machine.ConfigureFromArgs(new[] { "--isa7=ne1000,io=320,irq=3", "--isa7.net=tcp:10.0.0.9:3094" });
            string first = NetworkCard(machine);
            MachineConfigWindow window = OpenPcAt(machine);
            try
            {
                List<Control> found = Controls(window);
                int titles = 0;
                for (int i = 0; i < found.Count; i++)
                {
                    string name = found[i].Name ?? "";
                    if (name.EndsWith("-net-title", StringComparison.Ordinal)) titles++;
                    Assert.That(name, Does.Not.StartWith("option-net"), "no network setting for the whole machine");
                }
                Assert.That(titles, Is.EqualTo(2), "the NE2000 and the NE1000");
                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "isa-slot7-net")), Is.EqualTo("tcp:10.0.0.9:3094"), "a link is kept");

                Assert.That(RowShown(Find<Control>(found, first + "net-device")), Is.False, "no network: nothing more to ask");
                Select(Find<ComboBox>(found, first + "net"), "nat");
                Assert.That(RowShown(Find<Control>(found, first + "net-device")), Is.False, "the adapter is for pcap");
                Button add = Find<Button>(found, first + "net-forward-add");
                add.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                found = Controls(window);
                Find<NumericUpDown>(found, first + "net-forward-row0-host-port").Value = 2323;
                Find<NumericUpDown>(found, first + "net-forward-row0-guest-port").Value = 23;

                string ini = IniText(window, found);
                string slot = "--" + first.Replace("isa-slot", "isa", StringComparison.Ordinal).TrimEnd('-');
                Assert.That(ini, Does.Contain(slot + ".net=nat"));
                Assert.That(ini, Does.Contain(slot + ".net-forward=tcp:0.0.0.0:2323:23"));
                Assert.That(ini, Does.Contain("--isa7.net=tcp:10.0.0.9:3094"));

                // Another network: the port forwards of nat go with it.
                Select(Find<ComboBox>(found, first + "net"), "pcap");
                Assert.That(RowShown(Find<Control>(found, first + "net-device")), Is.True);
                Assert.That(IniText(window, found), Does.Not.Contain("net-forward"));

                // The card comes out: nothing is asked about it any more.
                Select(Find<ComboBox>(found, "isa-slot7-card"), "");
                found = Controls(window);
                for (int i = 0; i < found.Count; i++)
                {
                    Assert.That(found[i].Name ?? "", Does.Not.StartWith("isa-slot7-net"));
                }
            }
            finally
            {
                window.Close();
            }
        }

        // A setting's row is hidden as a whole.
        private static bool RowShown(Control control)
        {
            for (Control? c = control; c != null && c is not TabItem; c = c.Parent as Control)
            {
                if (!c.IsVisible) return false;
            }
            return true;
        }

        // What the names of the first network card's settings start with.
        private static string NetworkCard(PcAt386Machine machine)
        {
            for (int slot = 1; slot <= machine.Isa.SlotCount; slot++)
            {
                if (machine.Isa.CardIn(slot) is RetroCore.Devices.Isa.NovellEthernetCard)
                {
                    return "isa-slot" + slot + "-";
                }
            }
            throw new InvalidOperationException("the PC/AT has no network card");
        }

        /// <summary>
        /// The PC/AT's options are on their pages (Ronny's list, 2026-11-18): the network and its
        /// host adapter on Ports, the mouse on Controllers, the CD-ROM drive on Media and the
        /// network card's address on Cards. The address is one field with a "New random address"
        /// button that keeps Novell's prefix 00:00:1B, and the .ini line carries what it made.
        /// </summary>
        [AvaloniaTest]
        public void PcAt_OptionsAreOnTheirPages_AndTheCardAddressGetsANewRandomAddress()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow? window = null;
            try
            {
                window = OpenPcAt(machine);
                List<Control> found = Controls(window);

                string card = NetworkCard(machine);
                Assert.That(PageOf(Find<Control>(found, card + "net")), Is.EqualTo("tab-ports"));
                Assert.That(PageOf(Find<Control>(found, card + "net-device")), Is.EqualTo("tab-ports"));
                Assert.That(PageOf(Find<Control>(found, "option-mouse")), Is.EqualTo("tab-controllers"));
                Assert.That(PageOf(Find<Control>(found, "option-cdrom")), Is.EqualTo("tab-media"));
                Assert.That(PageOf(Find<Control>(found, "option-ne2000-mac")), Is.EqualTo("tab-cards"));
                Assert.That(Tab(found, "tab-controllers").IsVisible, Is.True);
                Assert.That(Tab(found, "tab-media").IsVisible, Is.True);

                Select(Find<ComboBox>(found, "option-ne2000-mac"), "custom");
                TextBox address = Find<TextBox>(found, "option-ne2000-mac-custom-address");
                Button random = Find<Button>(found, "option-ne2000-mac-custom-address-random");
                random.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                string first = address.Text ?? "";
                TestContext.Progress.WriteLine("new address: " + first);
                Assert.That(first, Does.Match("^00:00:1B:[0-9A-F]{2}:[0-9A-F]{2}:[0-9A-F]{2}$"), "Novell's prefix and three random bytes");
                Assert.That(IniText(window, found), Does.Contain("--ne2000-mac=custom:" + first));
            }
            finally
            {
                window?.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// A Sun-3 has no slots and no joystick ports: no Cards and no Controllers page; ttyb and
        /// the network are on Ports, the screen on General.
        /// </summary>
        [AvaloniaTest]
        public void Sun3_HasNoCardsOrControllersPage_AndItsPortsAreOnPorts()
        {
            Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
            MachineConfigWindow window = new MachineConfigWindow(typeof(Sun3Machine), new Dictionary<string, string>(), "Sun-3", "sun3", null);
            window.AddPrinters(machine, null, list => { });
            window.AddControllers(machine.ControllerPorts, null, false, null, (list, keyboard) => { });
            try
            {
                window.Show();
                List<Control> found = Controls(window);

                Assert.That(machine.ControllerPorts.Ports.Count, Is.EqualTo(0), "the Sun-3 has no controller port");
                Assert.That(Tab(found, "tab-controllers").IsVisible, Is.False, "nothing for the Controllers page");
                Assert.That(Tab(found, "tab-cards").IsVisible, Is.False, "no slots");
                Assert.That(Tab(found, "tab-media").IsVisible, Is.False, "no media options");
                Assert.That(Tab(found, "tab-ports").IsVisible, Is.True);
                Assert.That(Tab(found, "tab-general").IsVisible, Is.True);

                Assert.That(PageOf(Find<ComboBox>(found, "option-ttyb")), Is.EqualTo("tab-ports"));
                Assert.That(PageOf(Find<ComboBox>(found, "option-net")), Is.EqualTo("tab-ports"));
                Assert.That(PageOf(Find<ComboBox>(found, "option-display")), Is.EqualTo("tab-general"));
            }
            finally
            {
                window.Close();
                ((object)machine as IDisposable)?.Dispose();
            }
        }

        /// <summary>
        /// A C64 has two control ports: the Controllers page is shown and holds them.
        /// </summary>
        [AvaloniaTest]
        public void C64_HasAControllersPage()
        {
            C64Machine machine = new C64Machine();
            MachineConfigWindow window = new MachineConfigWindow(typeof(C64Machine), new Dictionary<string, string>(), "C64", "c64", null);
            window.AddControllers(machine.ControllerPorts, null, false, null, (list, keyboard) => { });
            try
            {
                window.Show();
                List<Control> found = Controls(window);

                Assert.That(Tab(found, "tab-controllers").IsVisible, Is.True);
                Assert.That(PageOf(Find<ComboBox>(found, "controller-control1-source")), Is.EqualTo("tab-controllers"));
                Assert.That(PageOf(Find<ComboBox>(found, "option-character-rom")), Is.EqualTo("tab-general"));
            }
            finally
            {
                window.Close();
                ((object)machine as IDisposable)?.Dispose();
            }
        }

        /// <summary>
        /// The Dragon 64's cartridge and SD card are on Media and its Becker port on Ports.
        /// </summary>
        [AvaloniaTest]
        public void Dragon64_MediaOptionsAreOnMedia_AndTheBeckerPortOnPorts()
        {
            MachineConfigWindow window = new MachineConfigWindow(typeof(Dragon64Machine), new Dictionary<string, string>(), "Dragon 64", "dragon64", null);
            try
            {
                window.Show();
                List<Control> found = Controls(window);

                Assert.That(Tab(found, "tab-media").IsVisible, Is.True);
                Assert.That(PageOf(Find<ComboBox>(found, "option-cart")), Is.EqualTo("tab-media"));
                Assert.That(PageOf(Find<TextBox>(found, "option-sd")), Is.EqualTo("tab-media"));
                Assert.That(PageOf(Find<TextBox>(found, "option-becker")), Is.EqualTo("tab-ports"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The .ini page of a PC/AT is the card list's start line, then the printer lines and the
        /// controller lines, each written by the shared code the commands use; it has a Copy button.
        /// </summary>
        [AvaloniaTest]
        public void IniPage_IsTheMachinesStartupScript()
        {
            PcAt386Machine machine = new PcAt386Machine();
            MachineConfigWindow? window = null;
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa3=parallel" });
                window = OpenPcAt(machine);
                List<Control> found = Controls(window);

                StringBuilder expected = new StringBuilder(machine.CurrentCardSetup().ToIniLine("pcat386", machine.CardCatalogue));
                PrinterModelCatalogue models = PrinterModelCatalogue.FromLoadedAssemblies();
                for (int i = 0; i < machine.PrinterPorts.Count; i++)
                {
                    expected.Append('\n').Append(PrinterPortSettings.FromPrinter(machine.PrinterPorts[i], models).ToIniLine());
                }
                IReadOnlyList<ControllerPort> ports = machine.ControllerPorts.Ports;
                if (ports.Count > 0)
                {
                    for (int i = 0; i < ports.Count; i++)
                    {
                        expected.Append('\n').Append(ControllerPortSettings.FromPort(ports[i]).ToIniLine());
                    }
                    expected.Append('\n').Append(ControllerPortSettings.KeyboardIniLine(false));
                }

                Assert.That(IniText(window, found), Is.EqualTo(expected.ToString()));
                Assert.That(PageOf(Find<Button>(found, "ini-copy")), Is.EqualTo("tab-ini"));
            }
            finally
            {
                window?.Close();
                machine.Dispose();
            }
        }

        /// <summary>
        /// A Sun-4m with the DMA2 part (the SPARCstation 5) shows the Printers page with its
        /// parallel port on it, without ttyb set to printer.
        /// </summary>
        [AvaloniaTest]
        public void Sun4mSs5_ShowsThePrintersPage_WithTheParallelPort()
        {
            RetroCore.Machines.Sun4m.Sun4mSs5Machine machine = new RetroCore.Machines.Sun4m.Sun4mSs5Machine(new byte[0x1000]);
            MachineConfigWindow window = new MachineConfigWindow(typeof(RetroCore.Machines.Sun4m.Sun4mSs5Machine),
                new Dictionary<string, string>(), "SPARCstation 5", "ss5", null);
            window.AddPrinters(machine, null, list => { });
            try
            {
                window.Show();
                List<Control> found = Controls(window);

                Assert.That(Tab(found, "tab-printers").IsVisible, Is.True);
                Assert.That(PageOf(Find<TextBlock>(found, "printer-parallel-title")), Is.EqualTo("tab-printers"));
                Assert.That(PageOf(Find<ComboBox>(found, "printer-parallel-model")), Is.EqualTo("tab-printers"));
                Assert.That(PageOf(Find<ComboBox>(found, "option-ttyb")), Is.EqualTo("tab-ports"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The .ini page follows the other pages: a Sun-3 left at its defaults names only the screen
        /// the window shows, and once ttyb is set to printer the line carries it.
        /// </summary>
        [AvaloniaTest]
        public void IniPage_FollowsAChangedOption()
        {
            MachineConfigWindow window = new MachineConfigWindow(typeof(Sun3Machine), new Dictionary<string, string>(), "Sun-3", "sun3", null);
            try
            {
                window.Show();
                List<Control> found = Controls(window);
                // The screen's default is empty ("the machine picks"); the window shows, and Save
                // writes, the first screen in its list, so the line names it.
                Assert.That(IniText(window, found), Is.EqualTo("machine.start sun3 --args \"--display=bw\""),
                    "every other option at its default");

                Select(Find<ComboBox>(found, "option-ttyb"), "printer");
                Assert.That(IniText(window, found), Is.EqualTo("machine.start sun3 --args \"--display=bw --ttyb=printer\""));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// An S/370 3270 with its own port says where its server listens: the field has a list of
        /// all, local and this computer's network cards by name, and picking one fills the field
        /// (Ronny, 2026-12-10).
        /// </summary>
        [AvaloniaTest]
        public void S370_3270_ListenField_HasAPickListOfAllLocalAndTheNetworkCards()
        {
            MachineConfigWindow window = new MachineConfigWindow(typeof(global::RetroCore.Machines.S370.System370Machine), new Dictionary<string, string>(), "IBM System/370", "s370-generic", null);
            try
            {
                window.Show();
                List<Control> found = Controls(window);
                Select(Find<ComboBox>(found, "option-device1"), "3270");
                TextBox listen = Find<TextBox>(found, "option-device1-3270-listen");
                ComboBox pick = Find<ComboBox>(found, "option-device1-3270-listen-pick");

                List<string> expected = RetroCore.Abstractions.Network.HostListenAddresses.Choices();
                Assert.That(pick.Items.Count, Is.EqualTo(expected.Count));
                Assert.That(pick.Items[0], Is.EqualTo("all"));
                Assert.That(pick.Items[1], Is.EqualTo("local"));

                pick.SelectedIndex = 1;
                Assert.That(listen.Text, Is.EqualTo("local"), "picking fills the field");
                pick.SelectedIndex = expected.Count - 1;
                Assert.That(listen.Text, Is.EqualTo(expected[expected.Count - 1]));
            }
            finally
            {
                window.Close();
            }
        }

        // ── Helpers ──

        private static MachineConfigWindow OpenPcAt(PcAt386Machine machine)
        {
            MachineConfigWindow window = new MachineConfigWindow(
                typeof(PcAt386Machine), new Dictionary<string, string>(), "PC/AT 386", "pcat386", machine, null, null);
            window.AddPrinters(machine, null, list => { });
            window.AddControllers(machine.ControllerPorts, null, false, null, (list, keyboard) => { });
            window.Show();
            return window;
        }

        // Opens the .ini page (the window writes its text then) and reads it.
        private static string IniText(MachineConfigWindow window, List<Control> found)
        {
            TabControl tabs = Find<TabControl>(found, "config-tabs");
            tabs.SelectedItem = Tab(found, "tab-general");
            tabs.SelectedItem = Tab(found, "tab-ini");
            return Find<SelectableTextBlock>(found, "ini-text").Text ?? "";
        }

        // The text of every tab, visible or not, in the order shown.
        private static List<string> Headers(List<Control> found)
        {
            TabControl tabs = Find<TabControl>(found, "config-tabs");
            List<string> headers = new List<string>();
            for (int i = 0; i < tabs.Items.Count; i++)
            {
                headers.Add(((TabItem)tabs.Items[i]!).Header as string ?? "");
            }
            return headers;
        }

        // The name of the page a control is on.
        private static string PageOf(Control control)
        {
            Control? c = control;
            while (c != null)
            {
                if (c is TabItem item)
                {
                    return item.Name ?? "";
                }
                c = c.Parent as Control;
            }
            return "(on no page)";
        }

        // The title of the first serial port of a card (isa-slotN-portM-title).
        private static TextBlock FirstSerialPortTitle(List<Control> found)
        {
            for (int i = 0; i < found.Count; i++)
            {
                string name = found[i].Name ?? "";
                if (found[i] is TextBlock title && name.StartsWith("isa-slot", StringComparison.Ordinal)
                    && name.Contains("-port", StringComparison.Ordinal) && name.EndsWith("-title", StringComparison.Ordinal))
                {
                    return title;
                }
            }
            Assert.Fail("no card in the list has a serial port");
            return null!;
        }

        private static TabItem Tab(List<Control> found, string name) => Find<TabItem>(found, name);

        private static void Select(ComboBox combo, string value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (((OptionChoiceCombo.OptionChoice)combo.Items[i]!).Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            Assert.Fail(combo.Name + " offers no '" + value + "'");
        }

        private static List<Control> Controls(Window window)
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(window, found);
            return found;
        }

        private static T Find<T>(List<Control> found, string name)
            where T : Control
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is T match && match.Name == name)
                {
                    return match;
                }
            }
            Assert.Fail("no " + typeof(T).Name + " named " + name + " in the window");
            return null!;
        }
    }
}
