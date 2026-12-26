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
using RetroCore.Abstractions.Printing;
using RetroCore.Machines.Sun3;
using RetroCore.Desktop.Controls;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Sun machines' ttyb setting in the machine configuration window: a dropdown with
    /// "Terminal" and "Serial printer", saved as <c>terminal</c> or <c>printer</c> and shown again
    /// when the window opens from the saved settings; a ttyb set to printer shows in the Printers
    /// section with the models a serial cable takes.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class SunTtybSettingWindowTests
    {
        private static readonly Type[] SunModels =
        {
            typeof(RetroCore.Machines.Sun2.Sun2Machine),
            typeof(RetroCore.Machines.Sun2.Sun2Model50Machine),
            typeof(Sun3Machine),
            typeof(RetroCore.Machines.Sun4c.Sun4cSS1PlusMachine),
            typeof(RetroCore.Machines.Sun4c.Sun4cIPXMachine),
            typeof(RetroCore.Machines.Sun4m.Sun4mSS4Machine),
            typeof(RetroCore.Machines.Sun4m.Sun4mSs5Machine),
            typeof(RetroCore.Machines.Sun4m.Sun4mSS10Machine),
            typeof(RetroCore.Machines.Sun4m.Sun4mSS20Machine),
            typeof(RetroCore.Machines.Sun4m.Sun4mClassicMachine),
            typeof(RetroCore.Machines.Sun4m.Sun4mLxMachine),
        };

        /// <summary>
        /// For every Sun model: ttyb is a dropdown (not a text box) of "Terminal" and "Serial
        /// printer", a terminal by default; picking the printer and saving stores <c>printer</c>,
        /// and a window opened from that saved value shows it picked and saves it back unchanged.
        /// </summary>
        [AvaloniaTest]
        public void Ttyb_IsADropdown_SavesPrinter_AndShowsItAgainWhenReopened()
        {
            for (int m = 0; m < SunModels.Length; m++)
            {
                Type model = SunModels[m];
                Dictionary<string, string>? saved = null;
                MachineConfigWindow window = new MachineConfigWindow(model, new Dictionary<string, string>(), model.Name, values => saved = values);
                try
                {
                    window.Show();
                    List<Control> found = Controls(window);
                    ComboBox ttyb = Find<ComboBox>(found, "option-ttyb");
                    Assert.That(ttyb.IsEditable, Is.False, model.Name + ": picked, not typed");
                    Assert.That(OptionChoiceCombo.ReadValue(ttyb), Is.EqualTo("terminal"), model.Name);
                    string[] labels = new string[ttyb.Items.Count];
                    for (int i = 0; i < labels.Length; i++)
                    {
                        labels[i] = ((OptionChoiceCombo.OptionChoice)ttyb.Items[i]!).Label;
                    }
                    // "Shared serial server" joined the list 2026-11-18 (the machine's shared serial
                    // server offers the port); printer is now the third entry.
                    // "Modem" (the shared Hayes modem) and the two modems to the emulated ISP joined
                    // every Sun ttyb list 2026-11-23 (Nuget/TODO.md item 18).
                    Assert.That(labels, Is.EqualTo(new[] { "Terminal", "Shared serial server", "Serial printer", "Modem", "Modem to the emulated ISP", "Modem to the emulated ISP, no login" }), model.Name);

                    ttyb.SelectedIndex = 2;
                    Click(found, "Save + reboot");
                    Assert.That(saved, Is.Not.Null, model.Name + ": the window saved");
                    Assert.That(saved!["ttyb"], Is.EqualTo("printer"), model.Name);
                }
                finally
                {
                    window.Close();
                }

                Dictionary<string, string>? savedAgain = null;
                MachineConfigWindow again = new MachineConfigWindow(model, saved!, model.Name, values => savedAgain = values);
                try
                {
                    again.Show();
                    List<Control> shown = Controls(again);
                    Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(shown, "option-ttyb")), Is.EqualTo("printer"), model.Name);
                    Click(shown, "Save + reboot");
                    Assert.That(savedAgain, Is.Not.Null);
                    Assert.That(savedAgain!["ttyb"], Is.EqualTo("printer"), model.Name);
                }
                finally
                {
                    again.Close();
                }
            }
        }

        /// <summary>
        /// A Sun-3 with ttyb set to printer shows the port in the Printers section, titled as a
        /// serial printer, with the models a serial cable takes (not the IEC-only MPS-803); a
        /// change shows as its <c>.ini</c> line and Save hands it over.
        /// </summary>
        [AvaloniaTest]
        public void TtybSetToPrinter_ShowsInThePrintersSection()
        {
            Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
            machine.ConfigureFromArgs(new[] { "--ttyb=printer" });
            List<PrinterPortSettings>? saved = null;
            MachineConfigWindow window = new MachineConfigWindow(typeof(Sun3Machine), new Dictionary<string, string>(), "Sun-3", null);
            window.AddPrinters(machine, null, list => saved = list);
            try
            {
                window.Show();
                List<Control> found = Controls(window);

                Assert.That(Find<TextBlock>(found, "printer-ttyb-title").Text, Is.EqualTo("Serial printer on ttyb (ttyb)"));
                ComboBox model = Find<ComboBox>(found, "printer-ttyb-model");
                List<string> values = new List<string>();
                for (int i = 0; i < model.ItemCount; i++)
                {
                    values.Add(((OptionChoiceCombo.OptionChoice)model.Items[i]!).Value);
                }
                Assert.That(values, Does.Contain("text").And.Contain("fx80").And.Contain("laserjet2"));
                Assert.That(values, Does.Not.Contain("mps803"), "the MPS-803 is IEC only");

                Find<CheckBox>(found, "printer-ttyb-pdf").IsChecked = true;
                Assert.That(Find<SelectableTextBlock>(found, "printer-ini-line").Text,
                    Is.EqualTo("machine.print.setup ttyb model=text raw=off pdf=on"));
                Click(found, "Save + reboot");
                Assert.That(saved, Is.Not.Null);
                Assert.That(saved!.Count, Is.EqualTo(1));
                Assert.That(saved[0].Port, Is.EqualTo("ttyb"));
                Assert.That(saved[0].Pdf, Is.True);
            }
            finally
            {
                window.Close();
            }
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
