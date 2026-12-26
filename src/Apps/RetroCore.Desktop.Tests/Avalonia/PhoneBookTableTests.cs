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

using RetroCore.Abstractions.Machines;
using RetroCore.Desktop.Controls;

using NUnit.Framework;

using RetroCore.Machines.PCXT;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The modems' phone book table of the machine settings window (<c>modem-phonebook</c>, Ports
    /// page): one row of fields per entry (number, host, port), read back as the saved value.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class PhoneBookTableTests
    {
        /// <summary>
        /// A saved value shows one row per entry; the table reads the same entries back; Add gives
        /// a new row, a row that is not valid says why, and Remove takes one away.
        /// </summary>
        [AvaloniaTest]
        public void TheTable_ShowsARowPerEntry_AndReadsTheRowsBack()
        {
            MachineOptionDescriptor desc = PhoneBookOption();
            Control editor = MachineOptionEditors.Build(desc, "5551234=127.0.0.1:2323\n5550000=bbs.example.org:23", out MachineOptionEditors.ValueReader reader);
            Window window = new Window { Content = editor };
            window.Show();
            try
            {
                List<Control> found = Controls(window);
                Assert.That(Find<TextBox>(found, "option-modem-phonebook-row0-number").Text, Is.EqualTo("5551234"));
                Assert.That(Find<TextBox>(found, "option-modem-phonebook-row0-host").Text, Is.EqualTo("127.0.0.1"));
                Assert.That(Find<NumericUpDown>(found, "option-modem-phonebook-row0-port").Value, Is.EqualTo(2323));
                Assert.That(Find<TextBox>(found, "option-modem-phonebook-row1-host").Text, Is.EqualTo("bbs.example.org"));
                Assert.That(reader(), Is.EqualTo("5551234=127.0.0.1:2323\n5550000=bbs.example.org:23"));

                Click(found, "option-modem-phonebook-add");
                found = Controls(window);
                Assert.That(Find<TextBlock>(found, "option-modem-phonebook-row2-problem").Text, Is.Not.Empty, "a new row with no number is not valid yet");
                Find<TextBox>(found, "option-modem-phonebook-row2-number").Text = "555-7777";
                Find<NumericUpDown>(found, "option-modem-phonebook-row2-port").Value = 6000;
                Assert.That(Find<TextBlock>(found, "option-modem-phonebook-row2-problem").Text, Is.Empty, "a valid row shows no problem");
                Assert.That(reader(), Is.EqualTo("5551234=127.0.0.1:2323\n5550000=bbs.example.org:23\n555-7777=127.0.0.1:6000"));

                Click(found, "option-modem-phonebook-row0-remove");
                found = Controls(window);
                Assert.That(Find<TextBox>(found, "option-modem-phonebook-row0-number").Text, Is.EqualTo("5550000"), "the rows are numbered again");
                Assert.That(reader(), Is.EqualTo("5550000=bbs.example.org:23\n555-7777=127.0.0.1:6000"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The PC family declares the phone book once, so the PC/XT's settings window shows it as a
        /// table on the Ports page.
        /// </summary>
        [AvaloniaTest]
        public void ThePcXtSettingsWindow_HasThePhoneBookTable_OnThePortsPage()
        {
            Assert.That(PhoneBookOption().Tab, Is.EqualTo(MachineOptionTab.Ports));

            MachineConfigWindow window = new MachineConfigWindow(typeof(PcXtMachine), new Dictionary<string, string> { ["modem-phonebook"] = "5551234=127.0.0.1:2323" }, "PC/XT", null);
            window.Show();
            try
            {
                List<Control> controls = Controls(window);
                Find<Button>(controls, "option-modem-phonebook-add");
                Assert.That(Find<TextBox>(controls, "option-modem-phonebook-row0-number").Text, Is.EqualTo("5551234"));
            }
            finally
            {
                window.Close();
            }
        }

        // ── Helpers ──

        private static MachineOptionDescriptor PhoneBookOption()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(PcXtMachine));
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "modem-phonebook")
                {
                    Assert.That(options[i].Kind, Is.EqualTo(MachineOptionKind.PhoneBook));
                    return options[i];
                }
            }
            Assert.Fail("the PC/XT does not declare modem-phonebook");
            return null!;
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
    }
}
