//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using RetroCore.Machines.RiscV;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.ViewModels;

using NUnit.Framework;

using RetroCore.Machines.PCXT;

using RetroIO.Network.Ethernet;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The port forward table of the machine settings window (<c>net-forward</c>, Ports page):
    /// one row of fields per rule, read back as the saved value; and a forward saved there is
    /// listening on this computer after the machine restarts, through the same
    /// <c>IEthernetPortForwarding</c> path as the <c>net.forward</c> command.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class PortForwardTableTests
    {
        /// <summary>
        /// A saved value shows one row per rule with each field filled; the table reads back the
        /// same rules; Add gives a new row and Remove takes one away (the rows are numbered again).
        /// </summary>
        [AvaloniaTest]
        public void TheTable_ShowsARowPerRule_AndReadsTheRowsBack()
        {
            MachineOptionDescriptor desc = ForwardOption();
            Control editor = MachineOptionEditors.Build(desc, "tcp:2323:23\nudp:127.0.0.1:5353:10.0.2.16:53", out MachineOptionEditors.ValueReader reader);
            Window window = new Window { Content = editor };
            window.Show();
            try
            {
                List<Control> found = Controls(window);
                Assert.That(Find<ComboBox>(found, "option-net-forward-row0-protocol").SelectedItem, Is.EqualTo("tcp"));
                Assert.That(Find<ComboBox>(found, "option-net-forward-row0-host-address").SelectedItem, Is.EqualTo("All addresses"));
                Assert.That(Find<NumericUpDown>(found, "option-net-forward-row0-host-port").Value, Is.EqualTo(2323));
                Assert.That(Find<NumericUpDown>(found, "option-net-forward-row0-host-port-last").Value, Is.Null, "one port, not a range");
                Assert.That(Find<TextBox>(found, "option-net-forward-row0-guest-address").Text, Is.Empty);
                Assert.That(Find<NumericUpDown>(found, "option-net-forward-row0-guest-port").Value, Is.EqualTo(23));
                Assert.That(Find<ComboBox>(found, "option-net-forward-row1-protocol").SelectedItem, Is.EqualTo("udp"));
                Assert.That(Find<ComboBox>(found, "option-net-forward-row1-host-address").SelectedItem, Is.EqualTo("This computer only (127.0.0.1)"));
                Assert.That(Find<TextBox>(found, "option-net-forward-row1-guest-address").Text, Is.EqualTo("10.0.2.16"));
                Assert.That(reader(), Is.EqualTo("tcp:0.0.0.0:2323:23\nudp:127.0.0.1:5353:10.0.2.16:53"));

                Click(found, "option-net-forward-add");
                found = Controls(window);
                Find<NumericUpDown>(found, "option-net-forward-row2-host-port").Value = 6000;
                Find<NumericUpDown>(found, "option-net-forward-row2-host-port-last").Value = 6009;
                Find<NumericUpDown>(found, "option-net-forward-row2-guest-port").Value = 7000;
                Assert.That(Find<TextBlock>(found, "option-net-forward-row2-problem").Text, Is.Empty, "a valid row shows no problem");
                Assert.That(reader(), Is.EqualTo("tcp:0.0.0.0:2323:23\nudp:127.0.0.1:5353:10.0.2.16:53\ntcp:0.0.0.0:6000-6009:7000"));

                Click(found, "option-net-forward-row0-remove");
                found = Controls(window);
                Assert.That(Find<ComboBox>(found, "option-net-forward-row0-protocol").SelectedItem, Is.EqualTo("udp"), "the rows are numbered again");
                Assert.That(reader(), Is.EqualTo("udp:127.0.0.1:5353:10.0.2.16:53\ntcp:0.0.0.0:6000-6009:7000"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// A row that is not valid says why under it, and its rule is still read, so saving refuses
        /// it by name instead of dropping it.
        /// </summary>
        [AvaloniaTest]
        public void ABadRow_SaysWhy_AndIsRefusedOnSave()
        {
            MachineOptionDescriptor desc = ForwardOption();
            Control editor = MachineOptionEditors.Build(desc, "", out MachineOptionEditors.ValueReader reader);
            Window window = new Window { Content = editor };
            window.Show();
            try
            {
                List<Control> found = Controls(window);
                Assert.That(reader(), Is.Empty, "no rows, no rules");
                Click(found, "option-net-forward-add");
                found = Controls(window);
                Find<NumericUpDown>(found, "option-net-forward-row0-host-port").Value = 2323;
                Assert.That(Find<TextBlock>(found, "option-net-forward-row0-problem").Text, Does.Contain("Guest port"));

                MachineOptionParser.BuildArgs(typeof(RiscV32BareMachine), new Dictionary<string, string> { ["net-forward"] = reader() }, out IReadOnlyList<string> errors);
                Assert.That(errors.Count, Is.EqualTo(1));
                Assert.That(errors[0], Does.Contain("Guest port"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// A forward added in the settings window (with net=nat) and saved with Save + reboot is
        /// listening on this computer when the machine has restarted, and again after the machine
        /// is powered off and on.
        /// </summary>
        [AvaloniaTest]
        public void ASavedForward_IsListeningAfterARestart()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCorePortForward");
            // The program registers the NAT at start (Program.cs); a test builds MainWindow directly.
            RetroIO.Network.Nat.NatEthernetBackend.RegisterFactory();
            int port = FreePort();

            MainWindow window = new MainWindow();
            window.Show();
            PumpFor(200);
            try
            {
                window.SwitchMachine("riscv32-bare");
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine != null, 5000), Is.True, "the machine starts");
                MachineBase first = window.HostForTests.Engine.CurrentMachine!;
                Assert.That(CanConnect(port), Is.False, "precondition: nothing listens on the port yet");

                window.OpenMachineConfig();
                MachineConfigWindow settings = window.MachineConfigWindowForTests!;
                Assert.That(settings, Is.Not.Null);
                List<Control> found = Controls(settings);
                SelectValue(Find<ComboBox>(found, "option-net"), "nat");
                Click(found, "option-net-forward-add");
                found = Controls(settings);
                SelectItem(Find<ComboBox>(found, "option-net-forward-row0-host-address"), "This computer only (127.0.0.1)");
                Find<NumericUpDown>(found, "option-net-forward-row0-host-port").Value = port;
                Find<NumericUpDown>(found, "option-net-forward-row0-guest-port").Value = 23;

                Press(settings, "Save + reboot");
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine != null
                    && !ReferenceEquals(window.HostForTests.Engine.CurrentMachine, first), 10000), Is.True, "the machine restarts");
                Assert.That(PumpUntil(() => CanConnect(port), 5000), Is.True, "the saved forward listens after the restart");

                window.PowerOff();
                PumpFor(300);
                window.PowerOn();
                Assert.That(PumpUntil(() => !window.IsPoweredOff && window.HostForTests.Engine.CurrentMachine != null, 10000), Is.True, "powered on again");
                Assert.That(PumpUntil(() => CanConnect(port), 5000), Is.True, "the saved forward listens after power off and on");
            }
            finally
            {
                window.Close();
                PumpFor(200);
            }
        }

        /// <summary>
        /// The network card of the running machine: Configure shows the one it runs with, however it
        /// was set, and Save + reboot, Power Cycle, Power Off and closing the window let go of it.
        /// </summary>
        [AvaloniaTest]
        public void TheNetworkCard_IsShownInConfigure_AndGoesToTheNextMachine()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreNetCard");
            List<OneCard> open = new List<OneCard>();
            EthernetBackends.Clear();
            EthernetBackends.Register(spec => spec == "tap:rc1" ? new OneCard(open) : null);
            MainWindow window = new MainWindow();
            window.Show();
            PumpFor(200);
            try
            {
                window.SwitchMachine("riscv32-bare");
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine != null, 5000), Is.True, "the machine starts");
                MachineBase first = window.HostForTests.Engine.CurrentMachine!;
                window.HostForTests.Engine.Invoke(() => first.Ethernet.ApplyHostNetworking("tap:rc1", string.Empty));
                Assert.That(open.Count, Is.EqualTo(1), "precondition: the first machine has the card");

                window.OpenMachineConfig();
                MachineConfigWindow settings = window.MachineConfigWindowForTests!;
                List<Control> found = Controls(settings);
                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "option-net")), Is.EqualTo("tap"), "Configure shows the running network");
                Press(settings, "Save + reboot");
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine != null
                    && !ReferenceEquals(window.HostForTests.Engine.CurrentMachine, first), 10000), Is.True, "the machine restarts");
                PumpFor(300);
                AssertHasTheCard(window, open, "Save + reboot");

                ((MainWindowViewModel)window.DataContext!).HardResetCommand.Execute(null);
                PumpFor(500);
                AssertHasTheCard(window, open, "Power Cycle");

                window.PowerOff();
                PumpFor(300);
                AssertHasTheCard(window, open, "Power Off");
                window.PowerOn();
                PumpFor(300);
                AssertHasTheCard(window, open, "Power On");
            }
            finally
            {
                window.Close();
                PumpFor(200);
                EthernetBackends.Clear();
            }
            Assert.That(open, Is.Empty, "a closed window holds no card");
        }

        /// <summary>
        /// The PC/XT declares the same network settings as the PC/AT, so its settings window shows
        /// the network dropdown and the forward table, on the Ports page.
        /// </summary>
        [AvaloniaTest]
        public void ThePcXtSettingsWindow_HasTheForwardTable_OnThePortsPage()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(PcXtMachine));
            int found = 0;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "net" || options[i].Name == "net-device" || options[i].Name == "net-card" || options[i].Name == "net-forward")
                {
                    Assert.That(options[i].Tab, Is.EqualTo(MachineOptionTab.Ports), options[i].Name);
                    found++;
                }
            }
            Assert.That(found, Is.EqualTo(4), "net, net-device, net-card and net-forward");

            MachineConfigWindow window = new MachineConfigWindow(typeof(PcXtMachine), new Dictionary<string, string> { ["net-forward"] = "tcp:2323:23" }, "PC/XT", null);
            window.Show();
            try
            {
                List<Control> controls = Controls(window);
                Find<ComboBox>(controls, "option-net");
                Find<Button>(controls, "option-net-forward-add");
                Assert.That(Find<NumericUpDown>(controls, "option-net-forward-row0-host-port").Value, Is.EqualTo(2323));
            }
            finally
            {
                window.Close();
            }
        }

        // ── Helpers ──

        private static void AssertHasTheCard(MainWindow window, List<OneCard> open, string after)
        {
            MachineBase machine = window.HostForTests.Engine.CurrentMachine!;
            Assert.That(machine.Ethernet.HostNetworkProblem, Is.Null, after);
            Assert.That(open.Count, Is.EqualTo(1), after);
            Assert.That(open[0], Is.SameAs(machine.Ethernet.Backend), after);
        }

        /// <summary>A network card that one machine at a time can have, as a Linux tap card.</summary>
        private sealed class OneCard : IEthernetBackend
        {
            private readonly List<OneCard> _open;

            public OneCard(List<OneCard> open)
            {
                _open = open;
            }

            public event EthernetFrameHandler? OnFrameReceived { add { } remove { } }

            public bool IsRunning { get; private set; }

            public void Start()
            {
                if (_open.Count > 0) throw new InvalidOperationException("tap:rc1: cannot attach - another program already has it open.");
                IsRunning = true;
                _open.Add(this);
            }

            public void Stop()
            {
                IsRunning = false;
                _open.Remove(this);
            }

            public void Send(byte[] frame, int offset, int length) { }

            public void Poll() { }
        }

        private static MachineOptionDescriptor ForwardOption()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(RiscV32BareMachine));
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "net-forward")
                {
                    Assert.That(options[i].Kind, Is.EqualTo(MachineOptionKind.PortForwards));
                    return options[i];
                }
            }
            Assert.Fail("the RISC-V machine does not declare net-forward");
            return null!;
        }

        private static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static bool CanConnect(int port)
        {
            try
            {
                using TcpClient client = new TcpClient();
                return client.ConnectAsync(IPAddress.Loopback, port).Wait(500) && client.Connected;
            }
            catch (AggregateException)
            {
                return false;
            }
            catch (SocketException)
            {
                return false;
            }
        }

        private static void SelectValue(ComboBox combo, string value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (combo.Items[i] is OptionChoiceCombo.OptionChoice choice && choice.Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            Assert.Fail("no " + value + " in " + combo.Name);
        }

        private static void SelectItem(ComboBox combo, string text)
        {
            int index = combo.Items.IndexOf(text);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "no " + text + " in " + combo.Name);
            combo.SelectedIndex = index;
        }

        private static void Press(Window window, string caption)
        {
            List<Button> buttons = LogicalTreeSearch.ButtonsCaptioned(window, caption);
            Assert.That(buttons.Count, Is.GreaterThan(0), "no button " + caption);
            buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void Click(List<Control> found, string name)
        {
            Find<Button>(found, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
                if (found[i] is T match && match.Name == name) return match;
            }
            Assert.Fail("no " + typeof(T).Name + " named " + name);
            return null!;
        }

        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }
        }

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
