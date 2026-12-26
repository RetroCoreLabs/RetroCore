//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.C64;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting.Config;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Controllers section of the machine configuration window and the Joysticks window, on a
    /// C64: the two control ports show their default mapping, what the user sets is saved with
    /// the machine's settings, and a window opened again from the saved file shows the same.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineConfigControllersWindowTests
    {
        /// <summary>
        /// Shows the defaults (pad 1 on control port 2, as the C64's own manuals name the usual
        /// game port), sets control port 2 to the W A S D keys and turns the keyboard joystick on,
        /// saves, writes the settings through the config service, reads them back and opens the
        /// window again.
        /// </summary>
        [AvaloniaTest]
        public void ControllerSettings_AreSaved_AndShownAgainWhenTheWindowReopens()
        {
            string root = Path.Combine(Path.GetTempPath(), "RetroCoreControllerWindowTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            C64Machine machine = new C64Machine();
            try
            {
                List<ControllerPortSettings>? saved = null;
                bool savedKeyboard = false;
                MachineConfigWindow window = Open(machine, null, (list, keyboard) =>
                {
                    saved = list;
                    savedKeyboard = keyboard;
                });
                List<Control> found = Controls(window);

                Assert.That(Find<TextBlock>(found, "controller-control1-title").Text, Is.EqualTo("Control port 1 (control1)"));
                Assert.That(Value(found, "controller-control2-source"), Is.EqualTo("pad1"));
                Assert.That(Value(found, "controller-control1-source"), Is.EqualTo("pad2"));
                Assert.That(Value(found, "controller-control2-keys"), Is.EqualTo("numpad"));
                Assert.That(Value(found, "controller-control1-keys"), Is.EqualTo("arrows"));
                Assert.That(Value(found, "controller-control2-fire1"), Is.EqualTo("face"));
                Assert.That(Find<SelectableTextBlock>(found, "controller-ini-line").Text, Is.EqualTo(
                    "machine.controller.setup control1 source=pad2 directions=both fire1=face keys=arrows\n" +
                    "machine.controller.setup control2 source=pad1 directions=both fire1=face keys=numpad\n" +
                    "machine.controller.keyboard off"));

                Select(found, "controller-control2-source", "keyboard");
                Select(found, "controller-control2-keys", "wasd");
                Select(found, "controller-control2-fire1", "rb");
                Find<CheckBox>(found, "controller-keyboard").IsChecked = true;
                Assert.That(Find<SelectableTextBlock>(found, "controller-ini-line").Text, Does.Contain(
                    "machine.controller.setup control2 source=keyboard directions=both fire1=rb keys=wasd\n" +
                    "machine.controller.keyboard on"));
                Click(found, "Save + reboot");

                Assert.That(saved, Is.Not.Null, "Save hands the controller settings to the host");
                Assert.That(savedKeyboard, Is.True);
                MachineConfigKey key = new MachineConfigKey("C64", "c64");
                RetroCoreConfigService saver = new RetroCoreConfigService(root);
                saver.Machines.SetMachineControllers(key, saved, savedKeyboard);
                // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
                Assert.That(saver.Machines.SaveSetup(key, out string? problem), Is.True, problem);
                RetroCoreConfigService again = new RetroCoreConfigService(root);
                List<ControllerPortSettings>? read = again.Machines.GetMachineControllers(key);
                Assert.That(read, Is.Not.Null);
                Assert.That(read!.Count, Is.EqualTo(2));
                Assert.That(read[1].Port, Is.EqualTo("control2"));
                Assert.That(read[1].Source, Is.EqualTo(ControllerSource.Keyboard));
                Assert.That(read[1].Keys, Is.EqualTo(KeyboardKeySet.WasdAndSpace));
                Assert.That(read[1].Fire, Is.EqualTo(new[] { GamepadButtons.RightShoulder }));
                Assert.That(again.Machines.GetMachineKeyboardJoystick(key), Is.True);

                MachineConfigWindow reopened = Open(machine, read, (list, keyboard) => { });
                List<Control> shown = Controls(reopened);
                Assert.That(Value(shown, "controller-control2-source"), Is.EqualTo("keyboard"));
                Assert.That(Value(shown, "controller-control2-keys"), Is.EqualTo("wasd"));
                Assert.That(Value(shown, "controller-control2-fire1"), Is.EqualTo("rb"));
                reopened.Close();
            }
            finally
            {
                ((object)machine as IDisposable)?.Dispose();
                Directory.Delete(root, true);
            }
        }

        /// <summary>
        /// Picking "keys of my own" shows one dropdown per direction and fire button, and the
        /// keys picked are read back as the custom keys, in the order up, down, left, right, fire.
        /// </summary>
        [AvaloniaTest]
        public void CustomKeys_AreShownAndReadBack()
        {
            C64Machine machine = new C64Machine();
            try
            {
                List<ControllerPortSettings>? saved = null;
                MachineConfigWindow window = Open(machine, null, (list, keyboard) => saved = list);
                List<Control> found = Controls(window);
                ComboBox up = Find<ComboBox>(found, "controller-control1-custom-0");
                Assert.That(IsShown(up), Is.False, "hidden until keys of my own is picked");

                Select(found, "controller-control1-keys", "custom");
                Assert.That(IsShown(up), Is.True);
                Select(found, "controller-control1-custom-0", "I");
                Select(found, "controller-control1-custom-1", "K");
                Select(found, "controller-control1-custom-2", "J");
                Select(found, "controller-control1-custom-3", "L");
                Select(found, "controller-control1-custom-4", "Space");
                Click(found, "Save + reboot");

                Assert.That(saved, Is.Not.Null);
                Assert.That(saved![0].Keys, Is.EqualTo(KeyboardKeySet.Custom));
                Assert.That(saved[0].CustomKeys, Is.EqualTo(new[] { HostKey.I, HostKey.K, HostKey.J, HostKey.L, HostKey.Space }));
            }
            finally
            {
                ((object)machine as IDisposable)?.Dispose();
            }
        }

        /// <summary>
        /// A machine with no controller port says so in the Controllers section, and Save hands
        /// no controller settings over.
        /// </summary>
        [AvaloniaTest]
        public void MachineWithoutPorts_SaysSo()
        {
            RetroCore.Machines.TDV2215.TDV2215Machine machine = new RetroCore.Machines.TDV2215.TDV2215Machine();
            bool called = false;
            MachineConfigWindow window = new MachineConfigWindow(machine.GetType(), new Dictionary<string, string>(), "TDV-2215", null);
            window.AddControllers(machine.ControllerPorts, null, false, null, (list, keyboard) => called = true);
            window.Show();
            List<Control> found = Controls(window);

            Assert.That(Find<TextBlock>(found, "controller-none").Text, Is.EqualTo(ControllerPortSettings.NoPortsHelp));
            Click(found, "Save + reboot");
            Assert.That(called, Is.False);
        }

        /// <summary>
        /// The Joysticks window lists a pad plugged in by its number and name, and a change in its
        /// port settings is handed to the host at once.
        /// </summary>
        [AvaloniaTest]
        public void JoystickWindow_ListsPads_AndHandsChangesOver()
        {
            C64Machine machine = new C64Machine();
            try
            {
                GamepadInbox pads = new GamepadInbox();
                pads.Connect(41, "Test pad");
                List<ControllerPortSettings>? changed = null;
                JoystickWindow window = new JoystickWindow(pads, machine.ControllerPorts, null);
                window.SettingsChanged += (list, keyboard) => changed = list;
                window.Show();
                List<Control> found = Controls(window);

                Assert.That(Find<TextBlock>(found, "pad-1-name").Text, Is.EqualTo("Pad 1: Test pad"));
                Assert.That(Find<ComboBox>(found, "controller-control2-source").Items[1]!.ToString(), Is.EqualTo("pad1"));

                Select(found, "controller-control2-source", "none");
                Assert.That(changed, Is.Not.Null);
                Assert.That(changed![1].Source, Is.EqualTo(ControllerSource.None));
                window.Close();
            }
            finally
            {
                ((object)machine as IDisposable)?.Dispose();
            }
        }

        private static MachineConfigWindow Open(C64Machine machine, List<ControllerPortSettings>? saved, MachineConfigWindow.ControllersSavedHandler onSaved)
        {
            MachineConfigWindow window = new MachineConfigWindow(typeof(C64Machine), new Dictionary<string, string>(), "C64", null);
            window.AddControllers(machine.ControllerPorts, saved, false, null, onSaved);
            window.Show();
            return window;
        }

        private static List<Control> Controls(Window window)
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(window, found);
            return found;
        }

        // Whether a control and every parent up to the window is visible.
        private static bool IsShown(Control control)
        {
            Control? c = control;
            while (c != null)
            {
                if (!c.IsVisible) return false;
                c = c.Parent as Control;
            }
            return true;
        }

        private static string Value(List<Control> found, string name)
        {
            return OptionChoiceCombo.ReadValue(Find<ComboBox>(found, name));
        }

        private static void Select(List<Control> found, string name, string value)
        {
            ComboBox combo = Find<ComboBox>(found, name);
            for (int i = 0; i < combo.ItemCount; i++)
            {
                if (((OptionChoiceCombo.OptionChoice)combo.Items[i]!).Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            Assert.Fail(name + " has no choice " + value);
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
