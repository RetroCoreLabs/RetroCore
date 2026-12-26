//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Machines.Sun3;
using RetroCore.Desktop.Controls;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The shared serial server section of the machine settings window's Ports page (added
    /// 2026-11-18): it shows what the machine's startup script says, every choice with a fixed set
    /// of values is a dropdown, a change shows at once as script lines (also on the .ini page),
    /// Save writes the lines into the script in place of the old ones, and a setting that would
    /// not work keeps the window open and the script unchanged. The script is a temporary file,
    /// never the user's own.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineConfigSharedServerWindowTests
    {
        [AvaloniaTest]
        public void TheSection_ShowsTheScript_AndSaveWritesTheNewLinesIntoIt()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreMuxWindowTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string script = Path.Combine(folder, "startup-sun3.cli");
            File.WriteAllText(script, "# mine\nmachine.mount floppy0 a.img\nconsole.mux 2400 telnet all\nconsole.mux.key ctrl-B\necho done\n");
            try
            {
                bool saved = false;
                MachineConfigWindow window = new MachineConfigWindow(typeof(Sun3Machine), new Dictionary<string, string>(), "Sun-3/60", values => saved = true);
                window.AddSharedServer(script, "Sun-3/60");
                window.Show();
                List<Control> found = Controls(window);

                // What the script says, in dropdowns and number fields.
                ComboBox telnet = Find<ComboBox>(found, "mux-telnet");
                ComboBox ssh = Find<ComboBox>(found, "mux-ssh");
                ComboBox key = Find<ComboBox>(found, "mux-key");
                Assert.That(OptionChoiceCombo.ReadValue(telnet), Is.EqualTo("all"));
                Assert.That(OptionChoiceCombo.ReadValue(ssh), Is.EqualTo("off"));
                Assert.That(OptionChoiceCombo.ReadValue(key), Is.EqualTo("ctrl-B"));
                Assert.That(Find<NumericUpDown>(found, "mux-telnet-port").Value, Is.EqualTo(2400m));
                Assert.That(Values(telnet), Is.EqualTo(new[] { "off", "local", "all" }));
                Assert.That(Values(key), Does.Contain("ctrl-^").And.Not.Contain("ctrl-]").And.Not.Contain("ctrl-M"),
                    "only keys the server takes are offered");
                Assert.That(Find<SelectableTextBlock>(found, "mux-ini-line").Text, Is.EqualTo("console.mux.key ctrl-B\nconsole.mux 2400 telnet all"));

                // SSH on without a login: refused, the window stays open, the script is untouched.
                Select(ssh, "on");
                Click(found, "Save + reboot");
                Assert.That(saved, Is.False, "a problem keeps the window open");
                Assert.That(StatusText(found), Does.Contain("Shared serial server: SSH needs a user name"));
                Assert.That(File.ReadAllText(script), Does.Contain("console.mux 2400 telnet all"), "nothing written");

                // A login, telnet back to the local network, the default key, then Save.
                Select(telnet, "local");
                Select(key, "ctrl-^");
                Find<NumericUpDown>(found, "mux-ssh-port").Value = 2522;
                Find<TextBox>(found, "mux-ssh-user").Text = "lab";
                Find<TextBox>(found, "mux-ssh-password").Text = "pw";
                string lines = "console.mux.ssh.user lab\nconsole.mux.ssh.password pw\nconsole.mux 2400 telnet local\nconsole.mux 2522 ssh";
                Assert.That(Find<SelectableTextBlock>(found, "mux-ini-line").Text, Is.EqualTo(lines));
                // The .ini page writes its text when it is opened.
                Find<TabControl>(found, "config-tabs").SelectedItem = Find<TabItem>(found, "tab-ini");
                Assert.That(Find<SelectableTextBlock>(found, "ini-text").Text, Does.EndWith(lines), "the .ini page has the lines too");
                Click(found, "Save + reboot");

                Assert.That(saved, Is.True);
                Assert.That(File.ReadAllText(script), Is.EqualTo("# mine\nmachine.mount floppy0 a.img\n" + lines + "\necho done\n"),
                    "the old console.mux lines are replaced where they were; every other line stays");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The "Listen on" list (console.mux.listen, added 2026-12-11) offers all, local and the
        /// cards that are up, shows the script's value, keeps a value that is none of those, and
        /// Save writes the line before the line that starts the server; all writes no line.
        /// </summary>
        [AvaloniaTest]
        public void TheListenList_ShowsTheScript_AndSaveWritesTheLine()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreMuxListenTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string script = Path.Combine(folder, "startup-sun3.cli");
            File.WriteAllText(script, "console.mux.listen 10.9.8.7\nconsole.mux 2400 telnet local\n");
            try
            {
                bool saved = false;
                MachineConfigWindow window = new MachineConfigWindow(typeof(Sun3Machine), new Dictionary<string, string>(), "Sun-3/60", values => saved = true);
                window.AddSharedServer(script, "Sun-3/60");
                window.Show();
                List<Control> found = Controls(window);

                ComboBox listen = Find<ComboBox>(found, "mux-listen");
                Assert.That(OptionChoiceCombo.ReadValue(listen), Is.EqualTo("10.9.8.7"), "a written address the list does not have is kept");
                List<string> values = Values(listen);
                Assert.That(values[0], Is.EqualTo("all"));
                Assert.That(values[1], Is.EqualTo("local"));
                List<RetroCore.Abstractions.Network.HostNetworkCard> cards = RetroCore.Abstractions.Network.HostListenAddresses.Cards();
                for (int i = 0; i < cards.Count; i++)
                {
                    Assert.That(values, Does.Contain(cards[i].Name), "every card that is up is offered: " + string.Join(", ", values));
                }

                Select(listen, "local");
                Assert.That(Find<SelectableTextBlock>(found, "mux-ini-line").Text, Is.EqualTo("console.mux.listen local\nconsole.mux 2400 telnet local"));
                Select(listen, "all");
                Assert.That(Find<SelectableTextBlock>(found, "mux-ini-line").Text, Is.EqualTo("console.mux 2400 telnet local"), "all is the default and writes no line");
                Select(listen, "local");
                Click(found, "Save + reboot");

                Assert.That(saved, Is.True, StatusText(found));
                Assert.That(File.ReadAllText(script), Is.EqualTo("console.mux.listen local\nconsole.mux 2400 telnet local\n"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// The 3270 part of the section (added 2026-12-02) shows the script's console.mux.3270
        /// lines, a change shows as script lines at once, and Save writes them; a busy text the
        /// line would refuse keeps the window open.
        /// </summary>
        [AvaloniaTest]
        public void The3270Part_ShowsTheScript_AndSaveWritesTheLines()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreMux3270WindowTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string script = Path.Combine(folder, "startup-sun3.cli");
            File.WriteAllText(script, "console.mux.3270 off\nconsole.mux.3270.model 4\nconsole.mux 2400 telnet local\n");
            try
            {
                bool saved = false;
                MachineConfigWindow window = new MachineConfigWindow(typeof(Sun3Machine), new Dictionary<string, string>(), "Sun-3/60", values => saved = true);
                window.AddSharedServer(script, "Sun-3/60");
                window.Show();
                List<Control> found = Controls(window);

                ComboBox mode = Find<ComboBox>(found, "mux-3270");
                Assert.That(OptionChoiceCombo.ReadValue(mode), Is.EqualTo("off"));
                Assert.That(Values(mode), Is.EqualTo(new[] { "auto", "on", "off" }));
                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "mux-3270-model")), Is.EqualTo("4"));
                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "mux-3270-extended")), Is.EqualTo("on"));
                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "mux-3270-assign")), Is.EqualTo("first-free"));
                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "mux-3270-grouped")), Is.EqualTo("off"));
                Assert.That(Find<NumericUpDown>(found, "mux-3270-wait").Value, Is.EqualTo(2000m));

                Select(mode, "auto");
                Select(Find<ComboBox>(found, "mux-3270-assign"), "named");
                Find<NumericUpDown>(found, "mux-3270-wait").Value = 3000;
                Find<TextBox>(found, "mux-3270-busy-text").Text = new string('x', 1901);
                Click(found, "Save + reboot");
                Assert.That(saved, Is.False, "a busy text the line refuses keeps the window open");
                Assert.That(StatusText(found), Does.Contain("1 to 1900"));

                Find<TextBox>(found, "mux-3270-busy-text").Text = "Full up";
                string lines = "console.mux.3270.wait 3000\nconsole.mux.3270.model 4\nconsole.mux.3270.assign named\nconsole.mux.3270.busy-text Full up\nconsole.mux 2400 telnet local";
                Assert.That(Find<SelectableTextBlock>(found, "mux-ini-line").Text, Is.EqualTo(lines));
                Click(found, "Save + reboot");
                Assert.That(saved, Is.True);
                Assert.That(File.ReadAllText(script), Is.EqualTo(lines + "\n"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static string StatusText(List<Control> found)
        {
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is TextBlock t && t.Text != null && t.Text.StartsWith("Shared serial server:", StringComparison.Ordinal))
                {
                    return t.Text;
                }
            }
            return string.Empty;
        }

        private static List<string> Values(ComboBox combo)
        {
            List<string> values = new List<string>();
            for (int i = 0; i < combo.ItemCount; i++)
            {
                values.Add(((OptionChoiceCombo.OptionChoice)combo.Items[i]!).Value);
            }
            return values;
        }

        private static void Select(ComboBox combo, string value)
        {
            for (int i = 0; i < combo.ItemCount; i++)
            {
                if (((OptionChoiceCombo.OptionChoice)combo.Items[i]!).Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            Assert.Fail("no choice " + value);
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
