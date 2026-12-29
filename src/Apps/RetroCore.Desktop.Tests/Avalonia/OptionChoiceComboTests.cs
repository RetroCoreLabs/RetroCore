//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Sun3;
using RetroCore.Desktop.Controls;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The machine-settings dropdown shows each value with its plain-words description, and still
    /// hands the machine the bare value.
    /// </summary>
    /// <remarks>
    /// Uses the real Sun-3 <c>display</c> option, the one the descriptions were asked for.
    /// </remarks>
    [TestFixture]
    public class OptionChoiceComboTests
    {
        [AvaloniaTest]
        public void ChosenValue_IsTheBareValue_NotTheDescription()
        {
            MachineOptionDescriptor display = Sun3Display();
            ComboBox combo = OptionChoiceCombo.Build(display, "cgfour");

            Assert.That(OptionChoiceCombo.ReadValue(combo), Is.EqualTo("cgfour"));

            combo.SelectedIndex = 0;
            Assert.That(OptionChoiceCombo.ReadValue(combo), Is.EqualTo(display.Values[0]));
        }

        [AvaloniaTest]
        public void UnknownCurrentValue_SelectsTheFirstEntry()
        {
            MachineOptionDescriptor display = Sun3Display();
            ComboBox combo = OptionChoiceCombo.Build(display, "not-a-card");

            Assert.That(combo.SelectedIndex, Is.EqualTo(0));
        }

        // The settings window's editor for a value picked from a list: a network link that was typed
        // on a command line is not in the list, and reading the editor back must not change it.
        [AvaloniaTest]
        public void TheEditor_GivesTheSavedValueBack()
        {
            Assert.That(OpenedAndSaved("tcp:10.0.0.9:3094"), Is.EqualTo("tcp:10.0.0.9:3094"));
            Assert.That(OpenedAndSaved("PCAP"), Is.EqualTo("pcap"));
            Assert.That(OpenedAndSaved(""), Is.EqualTo("nat"), "nothing saved: the first entry");
        }

        private static string OpenedAndSaved(string saved)
        {
            MachineOptionDescriptor net = new MachineOptionDescriptor(
                "net", "", "nat", new[] { "nat", "pcap", "none" }, false, MachineOptionKind.Enum, 0, 0, true);

            MachineOptionEditors.Build(net, saved, out MachineOptionEditors.ValueReader read);

            return read();
        }

        [AvaloniaTest]
        public void Entry_ShowsTheValue_AndItsDescriptionUnderIt()
        {
            MachineOptionDescriptor display = Sun3Display();
            ComboBox combo = OptionChoiceCombo.Build(display, "cgsix");

            int index = combo.SelectedIndex;
            Control? drawn = combo.ItemTemplate!.Build(combo.SelectedItem);
            StackPanel panel = (StackPanel)drawn!;

            Assert.That(panel.Children.Count, Is.EqualTo(2));
            Assert.That(((TextBlock)panel.Children[0]).Text, Is.EqualTo("cgsix"));
            Assert.That(((TextBlock)panel.Children[1]).Text, Is.EqualTo(display.ValueDescriptions[index]));
            Assert.That(((TextBlock)panel.Children[1]).Text, Does.Contain("colour card"));
        }

        [AvaloniaTest]
        public void Entry_WithoutDescription_ShowsTheValueAlone()
        {
            MachineOptionDescriptor plain = new MachineOptionDescriptor(
                "ram", "", "32", new[] { "16", "32" }, false, MachineOptionKind.Enum, 0, 0, true);
            ComboBox combo = OptionChoiceCombo.Build(plain, "32");

            StackPanel panel = (StackPanel)combo.ItemTemplate!.Build(combo.SelectedItem)!;

            Assert.That(panel.Children.Count, Is.EqualTo(1));
            Assert.That(((TextBlock)panel.Children[0]).Text, Is.EqualTo("32"));
        }

        /// <summary>
        /// The closed dropdown shows the entry that is chosen, also after another one was chosen.
        /// </summary>
        [AvaloniaTest]
        public void TheClosedDropdown_ShowsTheNewChoice()
        {
            ComboBox combo = OptionChoiceCombo.Build(Sun3Display(), "cgfour");
            Window window = new Window { Content = combo, Width = 700, Height = 300 };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.That(ShownTexts(combo), Does.Contain("cgfour"), "precondition: the first choice is drawn");

                int next = -1;
                for (int i = 0; i < combo.Items.Count; i++)
                {
                    if (((OptionChoiceCombo.OptionChoice)combo.Items[i]!).Value == "cgsix") next = i;
                }
                combo.SelectedIndex = next;
                Dispatcher.UIThread.RunJobs();

                Assert.That(ShownTexts(combo), Does.Contain("cgsix").And.Not.Contain("cgfour"));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void LongHelp_IsATooltip_AndShortHelpIsUnderTheSetting()
        {
            string page = new string('x', MachineOptionsPanel.LongestShownDescription + 1);
            MachineOptionDescriptor[] options =
            {
                new MachineOptionDescriptor("device0", page, "", new[] { "a" }, false, MachineOptionKind.Enum, 0, 0, true),
                new MachineOptionDescriptor("ram", "Short help.", "", new[] { "a" }, false, MachineOptionKind.Enum, 0, 0, true),
            };
            MachineOptionsPanel panel = new MachineOptionsPanel(options, MachineOptionTab.General, new Dictionary<string, string>());

            StackPanel longCard = (StackPanel)((Border)panel.Children[0]).Child!;
            StackPanel shortCard = (StackPanel)((Border)panel.Children[1]).Child!;
            Assert.That(longCard.Children.Count, Is.EqualTo(2), "name row and editor, no text under it");
            StackPanel nameRow = (StackPanel)longCard.Children[0];
            TextBlock tip = (TextBlock)ToolTip.GetTip(nameRow.Children[nameRow.Children.Count - 1])!;
            Assert.That(tip.Text, Is.EqualTo(page));
            Assert.That(((TextBlock)shortCard.Children[2]).Text, Is.EqualTo("Short help."));
        }

        /// <summary>
        /// The texts drawn in the closed dropdown.
        /// </summary>
        /// <param name="combo">
        /// The dropdown.
        /// </param>
        /// <returns>
        /// The texts.
        /// </returns>
        private static List<string> ShownTexts(ComboBox combo)
        {
            List<string> texts = new List<string>();
            foreach (Visual visual in combo.GetVisualDescendants())
            {
                if (visual is TextBlock text && text.IsVisible && !string.IsNullOrEmpty(text.Text)) texts.Add(text.Text);
            }
            return texts;
        }

        /// <summary>
        /// The Sun-3 machine's <c>display</c> option, as the config window receives it.
        /// </summary>
        /// <returns>
        /// The descriptor.
        /// </returns>
        private static MachineOptionDescriptor Sun3Display()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(Sun3Machine));
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == "display") return options[i];
            }
            Assert.Fail("The Sun-3 has no display option.");
            return null!;
        }
    }
}
