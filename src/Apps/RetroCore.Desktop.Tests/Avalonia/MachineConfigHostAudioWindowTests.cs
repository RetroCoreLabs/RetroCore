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
using RetroCore.Hosting.Machines.Audio;
using RetroCore.Machines.Sun3;
using RetroCore.Desktop.Controls;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Sound section of the machine settings window's Ports page: it shows the host MIDI
    /// device and recording device the machine's startup script names, both are dropdowns with
    /// None first, a device the computer does not have now stays visible, the choice shows as
    /// script lines (also on the .ini page), and Save writes the lines into the script in place of
    /// the old ones. The device lists are given, so no real MIDI or sound device is opened; the
    /// script is a temporary file, never the user's own.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineConfigHostAudioWindowTests
    {
        [AvaloniaTest]
        public void TheSection_ShowsTheScript_AndSaveWritesTheNewLinesIntoIt()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreAudioWindowTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string script = Path.Combine(folder, "startup-sun3.cli");
            File.WriteAllText(script, "# mine\naudio.midi.out Gone Synth\necho done\n");
            try
            {
                bool saved = false;
                MachineConfigWindow window = new MachineConfigWindow(typeof(Sun3Machine), new Dictionary<string, string>(), "Sun-3/60", values => saved = true);
                HostAudioPanel panel = new HostAudioPanel(HostAudioScript.Load(script),
                    new[] { "Synth A", "Synth B" }, null, new[] { "Mic" }, null, "Fake MIDI", "Fake microphone");
                window.AddHostAudio(script, "Sun-3/60", panel);
                window.Show();
                List<Control> found = Controls(window);

                ComboBox midi = Find<ComboBox>(found, "audio-midi-out");
                ComboBox input = Find<ComboBox>(found, "audio-input");
                Assert.That(Values(midi), Is.EqualTo(new[] { "", "Synth A", "Synth B", "Gone Synth" }), "None first; the saved device stays though it is gone");
                Assert.That(OptionChoiceCombo.ReadValue(midi), Is.EqualTo("Gone Synth"));
                Assert.That(OptionChoiceCombo.ReadValue(input), Is.EqualTo(""), "default none");
                Assert.That(Find<SelectableTextBlock>(found, "audio-ini-line").Text, Is.EqualTo("audio.midi.out Gone Synth"));

                Select(midi, "Synth B");
                Select(input, "Mic");
                string lines = "audio.midi.out Synth B\naudio.input Mic";
                Assert.That(Find<SelectableTextBlock>(found, "audio-ini-line").Text, Is.EqualTo(lines));
                Find<TabControl>(found, "config-tabs").SelectedItem = Find<TabItem>(found, "tab-ini");
                Assert.That(Find<SelectableTextBlock>(found, "ini-text").Text, Does.EndWith(lines), "the .ini page has the lines too");
                Click(found, "Save + reboot");

                Assert.That(saved, Is.True);
                Assert.That(File.ReadAllText(script), Is.EqualTo("# mine\n" + lines + "\necho done\n"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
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
