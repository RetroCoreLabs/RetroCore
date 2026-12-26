//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using RetroCore.Machines.PCAT;
using RetroCore.Desktop.Controls;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// A serial port's setting in the machine configuration window (the PC/AT's tty0, COM1): a
    /// dropdown of what can be connected, and one checked field per value the picked connection
    /// needs - never a box to type <c>tcp-server:2323</c> into.
    /// </summary>
    /// <remarks>
    /// Ronny, 2026-11-06: the tty0..tty3 settings were a free text box, which is not acceptable
    /// for a structured setting. The window draws the option from its shared metadata, so these
    /// tests open the real window for a pcat386 and work its controls.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class SerialPortSettingWindowTests
    {
        /// <summary>
        /// tty0 is a dropdown with plain-words names; picking "Telnet server" shows a port number
        /// field (a number field, whole numbers 1 to 65535, never a text box), an empty port says why
        /// and is not saved, and saving stores <c>tcp-server:2323</c>.
        /// </summary>
        [AvaloniaTest]
        public void Tty0_IsADropdown_TelnetServerShowsAPortField_SavesTheText()
        {
            Dictionary<string, string>? saved = null;
            MachineConfigWindow window = new MachineConfigWindow(
                typeof(PcAt386Machine), new Dictionary<string, string>(), "PC/AT 386", values => saved = values);
            try
            {
                window.Show();
                List<Control> found = new List<Control>();
                LogicalTreeSearch.Collect(window, found);

                ComboBox tty0 = Find<ComboBox>(found, "option-tty0");
                Assert.That(tty0.IsEditable, Is.False, "the connection is picked, not typed");
                Assert.That(OptionChoiceCombo.ReadValue(tty0), Is.EqualTo("terminal"), "the default is a terminal");
                string[] labels = new string[tty0.Items.Count];
                for (int i = 0; i < labels.Length; i++)
                {
                    labels[i] = ((OptionChoiceCombo.OptionChoice)tty0.Items[i]!).Label;
                }
                // Changed 2026-11-17: "Serial printer" (a serial printer on the line) is a new choice,
                // so the list this test pins grew by one.
                // Changed 2026-11-18: "Shared serial server" (the port is offered by the machine's
                // one shared server, console.mux) is a new choice.
                // Changed 2026-11-22 (commit d158dd68c, dial-up ISP over SLIP): the two ISP choices.
                Assert.That(labels, Is.EqualTo(new[] { "Terminal", "Telnet server", "Telnet client", "Shared serial server", "Modem", "Modem to the emulated ISP", "Modem to the emulated ISP, no login", "Serial mouse", "Serial printer", "Nothing" }));

                NumericUpDown port = Find<NumericUpDown>(found, "option-tty0-tcp-server-port");
                Assert.That(port.Minimum, Is.EqualTo(1m));
                Assert.That(port.Maximum, Is.EqualTo(65535m));
                Assert.That(port.Increment, Is.EqualTo(1m));
                Assert.That(port.FormatString, Is.EqualTo("0"), "whole numbers only");
                Assert.That(IsShown(port), Is.False, "a terminal needs no port: no field is shown");

                tty0.SelectedIndex = 1;
                Assert.That(IsShown(port), Is.True, "Telnet server shows its port number field");
                Assert.That(IsShown(Find<TextBox>(found, "option-tty0-tcp-client-host")), Is.False, "only the picked choice's fields show");

                // Checked as typed: a port out of range, or none, says why under the field and is
                // not saved.
                port.Value = 70000;
                Assert.That(ProblemUnder(port), Is.EqualTo("Port number must be a whole number from 1 to 65535."));
                Click(found, "Save + reboot");
                Assert.That(saved, Is.Null, "a port above 65535 is not saved");
                port.Value = null;
                Assert.That(ProblemUnder(port), Is.EqualTo("Port number must be a whole number from 1 to 65535."));
                Click(found, "Save + reboot");
                Assert.That(saved, Is.Null, "a telnet server with no port is not saved");

                port.Value = 2323;
                Assert.That(ProblemUnder(port), Is.Empty);
                Click(found, "Save + reboot");
                Assert.That(saved, Is.Not.Null, "the window saved");
                Assert.That(saved!["tty0"], Is.EqualTo("tcp-server:2323"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// A saved telnet client setting opens with "Telnet client" picked and the host name and port
        /// in their fields, and saves back unchanged.
        /// </summary>
        [AvaloniaTest]
        public void SavedTelnetClient_OpensInItsFields_AndSavesBackUnchanged()
        {
            Dictionary<string, string>? saved = null;
            Dictionary<string, string> before = new Dictionary<string, string> { ["tty1"] = "tcp-client:bbs.example.org:23" };
            MachineConfigWindow window = new MachineConfigWindow(typeof(PcAt386Machine), before, "PC/AT 386", values => saved = values);
            try
            {
                window.Show();
                List<Control> found = new List<Control>();
                LogicalTreeSearch.Collect(window, found);

                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "option-tty1")), Is.EqualTo("tcp-client"));
                TextBox host = Find<TextBox>(found, "option-tty1-tcp-client-host");
                NumericUpDown port = Find<NumericUpDown>(found, "option-tty1-tcp-client-port");
                Assert.That(IsShown(host) && IsShown(port), Is.True);
                Assert.That(host.Text, Is.EqualTo("bbs.example.org"));
                Assert.That(port.Value, Is.EqualTo(23m));

                Click(found, "Save + reboot");
                Assert.That(saved, Is.Not.Null);
                Assert.That(saved!["tty1"], Is.EqualTo("tcp-client:bbs.example.org:23"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// "Shared serial server" is a choice of every PC serial port: it needs no field (the one
        /// server's port is set with console.mux, not per serial port), says what it is under its
        /// name, and saves as <c>shared</c>; a saved <c>shared</c> opens with it picked.
        /// </summary>
        [AvaloniaTest]
        public void SharedSerialServer_IsAChoiceWithNoField_SavesShared_AndOpensPicked()
        {
            Dictionary<string, string>? saved = null;
            Dictionary<string, string> before = new Dictionary<string, string> { ["tty2"] = "shared" };
            MachineConfigWindow window = new MachineConfigWindow(typeof(PcAt386Machine), before, "PC/AT 386", values => saved = values);
            try
            {
                window.Show();
                List<Control> found = new List<Control>();
                LogicalTreeSearch.Collect(window, found);

                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "option-tty2")), Is.EqualTo("shared"), "a saved shared port opens with the choice picked");

                ComboBox tty0 = Find<ComboBox>(found, "option-tty0");
                int shared = -1;
                for (int i = 0; i < tty0.Items.Count; i++)
                {
                    OptionChoiceCombo.OptionChoice choice = (OptionChoiceCombo.OptionChoice)tty0.Items[i]!;
                    if (choice.Value == "shared")
                    {
                        shared = i;
                        Assert.That(choice.Label, Is.EqualTo("Shared serial server"));
                        Assert.That(choice.Description, Does.Contain("console.mux"), "it says where the one server is set");
                    }
                }
                Assert.That(shared, Is.GreaterThanOrEqualTo(0), "shared is a choice");
                tty0.SelectedIndex = shared;
                Assert.That(IsShown(Find<NumericUpDown>(found, "option-tty0-tcp-server-port")), Is.False, "the shared choice has no per-port field");

                Click(found, "Save + reboot");
                Assert.That(saved, Is.Not.Null, "the window saved");
                Assert.That(saved!["tty0"], Is.EqualTo("shared"));
                Assert.That(saved["tty2"], Is.EqualTo("shared"));
            }
            finally
            {
                window.Close();
            }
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

        // Shown when it and every parent up the tree are visible.
        private static bool IsShown(Control control)
        {
            Control? c = control;
            while (c != null)
            {
                if (!c.IsVisible)
                {
                    return false;
                }
                c = c.Parent as Control;
            }
            return true;
        }

        // The message under a field: the text line that follows the field's row.
        private static string ProblemUnder(Control field)
        {
            Control row = (Control)field.Parent!;
            StackPanel panel = (StackPanel)row.Parent!;
            int at = panel.Children.IndexOf(row);
            return ((TextBlock)panel.Children[at + 1]).Text ?? "";
        }

        private static void Click(List<Control> found, string content)
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is Button button && (button.Content as string) == content)
                {
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return;
                }
            }
            Assert.Fail("no button '" + content + "'");
        }
    }
}
