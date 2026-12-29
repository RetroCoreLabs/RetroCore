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
using RetroCore.Desktop.Controls;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The network setting (<c>net</c>) in the configuration window of every machine family that has
    /// it: a list of choices, and a field for each value a choice needs (the name of a TAP card, the
    /// computer and port of a link), saved as the text the command line takes.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class NetSettingWindowTests
    {
        private static readonly Type[] Models =
        {
            typeof(RetroCore.Machines.Sun2.Sun2Machine),
            typeof(RetroCore.Machines.Sun3.Sun3Machine),
            typeof(RetroCore.Machines.Sun4c.Sun4cIPXMachine),
            typeof(RetroCore.Machines.Sun4m.Sun4mSS20Machine),
            typeof(RetroCore.Machines.Sun4m.Sun4mSs5Machine),
            typeof(RetroCore.Machines.Sun4m.Sun4mLxMachine),
            typeof(RetroCore.Machines.PCXT.PcXtMachine),
            typeof(RetroCore.Machines.PCAT.PcAt386Machine),
            typeof(RetroCore.Machines.RiscV.RiscV64LinuxMachine),
        };

        /// <summary>
        /// A card name typed for "tap" is saved with its capital letters, and shown again.
        /// </summary>
        /// <param name="model">The machine.</param>
        [AvaloniaTest]
        [TestCaseSource(nameof(Models))]
        public void Tap_TakesTheNameOfTheCard(Type model)
        {
            Dictionary<string, string> saved = Save(model, new Dictionary<string, string>(), "tap", "option-net-tap-card", "Rc1");
            Assert.That(saved["net"], Is.EqualTo("tap:Rc1"));

            MachineConfigWindow again = new MachineConfigWindow(model, saved, model.Name, null);
            try
            {
                again.Show();
                List<Control> found = Controls(again);
                Assert.That(OptionChoiceCombo.ReadValue(Find<ComboBox>(found, "option-net")), Is.EqualTo("tap"));
                Assert.That(Find<TextBox>(found, "option-net-tap-card").Text, Is.EqualTo("Rc1"));
            }
            finally
            {
                again.Close();
            }
        }

        /// <summary>
        /// "tcp" needs a computer; its port is there from the start.
        /// </summary>
        /// <param name="model">The machine.</param>
        [AvaloniaTest]
        [TestCaseSource(nameof(Models))]
        public void Tcp_TakesAComputer_AndHasItsPort(Type model)
        {
            Assert.That(Save(model, new Dictionary<string, string>(), "tcp", "option-net-tcp-host", "gateway")["net"], Is.EqualTo("tcp:gateway:3094"));
        }

        /// <summary>
        /// A setup saved before the fields came keeps its meaning.
        /// </summary>
        /// <param name="old">The saved text.</param>
        /// <param name="now">What the window saves for it.</param>
        [AvaloniaTest]
        [TestCase("nat", "nat")]
        [TestCase("listen", "listen:3094")]
        [TestCase("hub", "hub:3094")]
        [TestCase("udp", "udp:239.3.9.4:3094")]
        public void AnOlderSetting_KeepsItsMeaning(string old, string now)
        {
            Dictionary<string, string> before = new Dictionary<string, string> { { "net", old } };
            Assert.That(Save(Models[0], before, null, null, null)["net"], Is.EqualTo(now));
        }

        // Opens the window, picks a choice and fills one field (when given), and saves.
        private static Dictionary<string, string> Save(Type model, Dictionary<string, string> before, string? choice, string? field, string? text)
        {
            Dictionary<string, string>? saved = null;
            MachineConfigWindow window = new MachineConfigWindow(model, before, model.Name, values => saved = values);
            try
            {
                window.Show();
                List<Control> found = Controls(window);
                if (choice != null)
                {
                    ComboBox net = Find<ComboBox>(found, "option-net");
                    for (int i = 0; i < net.Items.Count; i++)
                    {
                        if (((OptionChoiceCombo.OptionChoice)net.Items[i]!).Value == choice) net.SelectedIndex = i;
                    }
                    Assert.That(OptionChoiceCombo.ReadValue(net), Is.EqualTo(choice), model.Name + " offers it");
                    Find<TextBox>(found, field!).Text = text;
                }
                Click(found, "Save + reboot");
            }
            finally
            {
                window.Close();
            }
            Assert.That(saved, Is.Not.Null, model.Name + ": the window saved");
            return saved!;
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
