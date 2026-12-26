//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Desktop.Controls;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// A setting with a fixed set of values is a dropdown, never a box to type into.
    /// </summary>
    /// <remarks>
    /// Ronny, 2026-10-29: "make sure to use dropdown when there is limited choices, not open text
    /// boxes". These tests open the real windows and look at the controls in them, so a new option
    /// declared with a value list, or a window that goes back to a text box, fails here.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class SettingsUseDropdownsTests
    {
        /// <summary>
        /// Opens the configuration window of every machine in the test folder and checks that the
        /// only text boxes in it belong to options that really are free text (a password, a host
        /// name, a file path, a list of lines) - never to an option with a list of values.
        /// </summary>
        [AvaloniaTest]
        public void EveryMachineConfigWindow_ShowsAFixedListAsADropdown()
        {
            List<Type> machines = MachinesWithOptions();
            Assert.That(machines.Count, Is.GreaterThan(10),
                "Too few machines with options were found to make this check mean anything; the "
                + "machine assemblies are not in the test folder.");

            for (int m = 0; m < machines.Count; m++)
            {
                Type type = machines[m];
                IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(type);

                // How many text boxes the window may hold: one per free-text option.
                int freeText = 0;
                for (int i = 0; i < options.Count; i++)
                {
                    MachineOptionDescriptor o = options[i];
                    // The NAT's port forwards are repeatable but drawn as a table of rows, whose only
                    // text box is a row's guest address (any address, no list to pick from); the
                    // window here is opened with nothing saved, so the table has no rows.
                    // The modems' phone book likewise: a table whose rows hold a number and a
                    // host, which have no list to pick from.
                    if (o.Kind == MachineOptionKind.PortForwards || o.Kind == MachineOptionKind.PhoneBook)
                    {
                        continue;
                    }
                    if (o.Repeatable || o.Kind == MachineOptionKind.File
                        || (o.Kind == MachineOptionKind.Text && !o.ValuesAreSuggestions))
                    {
                        freeText++;
                    }

                    // A choice with fields (a serial port's "Telnet client") is a dropdown, never a
                    // box for the whole setting. A number it needs (a port) is a number field, not
                    // a text box. Only a TEXT value a choice needs - a telnet client's host name,
                    // which is any name or address and has no list to pick from - is a text box,
                    // so exactly those are allowed here, one per text value.
                    if (o.Kind == MachineOptionKind.Choice)
                    {
                        for (int c = 0; c < o.ValueParameters.Count; c++)
                        {
                            for (int p = 0; p < o.ValueParameters[c].Count; p++)
                            {
                                if (!o.ValueParameters[c][p].IsNumber)
                                {
                                    freeText++;
                                }
                            }
                        }
                    }
                }

                MachineConfigWindow window = new MachineConfigWindow(type, new Dictionary<string, string>(), type.Name, null);
                try
                {
                    window.Show();
                    List<Control> found = new List<Control>();
                    LogicalTreeSearch.Collect(window, found);

                    int textBoxes = 0;
                    for (int i = 0; i < found.Count; i++)
                    {
                        Assert.That(found[i], Is.Not.InstanceOf<AutoCompleteBox>(),
                            type.FullName + ": a type-or-pick box is still in the configuration window.");
                        if (found[i] is TextBox)
                        {
                            textBoxes++;
                        }
                        if (found[i] is ComboBox combo)
                        {
                            Assert.That(combo.IsEditable, Is.False,
                                type.FullName + ": a dropdown in the configuration window can be typed into.");
                        }
                    }

                    Assert.That(textBoxes, Is.EqualTo(freeText),
                        type.FullName + ": the window has more text boxes than free-text options, so an "
                        + "option with a fixed list of values is shown as a text box.");
                }
                finally
                {
                    window.Close();
                }
            }
        }

        /// <summary>
        /// The network adapter option (its list comes from the host at run time) is a dropdown, and
        /// a saved adapter the host no longer has stays chosen, so saving the window does not
        /// quietly switch to a different adapter.
        /// </summary>
        [AvaloniaTest]
        public void LiveValueList_IsADropdown_AndKeepsASavedValueTheHostNoLongerHas()
        {
            Type? type = null;
            string optionName = "";
            List<Type> machines = MachinesWithOptions();
            for (int m = 0; m < machines.Count && type == null; m++)
            {
                IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(machines[m]);
                for (int i = 0; i < options.Count; i++)
                {
                    if (options[i].ValuesAreSuggestions && !options[i].Repeatable)
                    {
                        type = machines[m];
                        optionName = options[i].Name;
                        break;
                    }
                }
            }
            Assert.That(type, Is.Not.Null, "No machine has an option whose values come from the host.");

            const string Unplugged = "no-such-adapter-unplugged";
            Dictionary<string, string> saved = new Dictionary<string, string> { [optionName] = Unplugged };
            MachineConfigWindow window = new MachineConfigWindow(type!, saved, type!.Name, null);
            try
            {
                window.Show();
                List<Control> found = new List<Control>();
                LogicalTreeSearch.Collect(window, found);

                ComboBox? pick = null;
                for (int i = 0; i < found.Count && pick == null; i++)
                {
                    if (found[i] is ComboBox combo && OptionChoiceCombo.ReadValue(combo) == Unplugged)
                    {
                        pick = combo;
                    }
                }
                Assert.That(pick, Is.Not.Null,
                    "The saved adapter is not the chosen entry of any dropdown; saving would change it.");
                Assert.That(pick!.IsEditable, Is.False);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The IEC window offers exactly the addresses the chosen kind allows, refills them when the
        /// kind changes, and attaches at the chosen one.
        /// </summary>
        [AvaloniaTest]
        public void IecAddress_IsADropdownOfTheKindsAddresses()
        {
            FakeIecMachine machine = new FakeIecMachine();
            IecDevicesWindow window = new IecDevicesWindow(machine);
            try
            {
                window.Show();
                ComboBox kinds = window.FindControl<ComboBox>("KindBox")!;
                ComboBox addresses = window.FindControl<ComboBox>("DeviceInput")!;

                Assert.That(Items(addresses), Is.EqualTo(new[] { 8, 9, 10, 11 }), "drive addresses");
                Assert.That(addresses.SelectedItem, Is.EqualTo(8));

                kinds.SelectedIndex = 1;
                Assert.That(Items(addresses), Is.EqualTo(new[] { 4, 5, 6, 7 }), "printer addresses");

                addresses.SelectedItem = 6;
                window.FindControl<Button>("AttachButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(machine.AttachedAt, Is.EqualTo(6));
                Assert.That(machine.AttachedKind, Is.EqualTo("printer"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>Every concrete machine type in the test folder that declares options.</summary>
        /// <returns>The machine types.</returns>
        private static List<Type> MachinesWithOptions()
        {
            List<Type> result = new List<Type>();
            // Machine packages under both name roots (RetroCore.Machines.* since the PC/XT, 2026-11-19).
            string[] oldRoot = Directory.GetFiles(AppContext.BaseDirectory, "RetroCore.Machines.*.dll");
            string[] newRoot = Directory.GetFiles(AppContext.BaseDirectory, "RetroCore.Machines.*.dll");
            string[] files = new string[oldRoot.Length + newRoot.Length];
            Array.Copy(oldRoot, files, oldRoot.Length);
            Array.Copy(newRoot, 0, files, oldRoot.Length, newRoot.Length);
            for (int f = 0; f < files.Length; f++)
            {
                Type[] types;
                try
                {
                    types = Assembly.LoadFrom(files[f]).GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    // A type that needs an assembly this folder lacks cannot be a machine the app
                    // shows, so the types that did load are the ones to check.
                    types = ex.Types!;
                }
                for (int t = 0; t < types.Length; t++)
                {
                    Type? type = types[t];
                    if (type == null || type.IsAbstract || !type.IsClass) continue;
                    if (MachineOptionParser.GetOptions(type).Count == 0) continue;
                    if (!result.Contains(type)) result.Add(type);
                }
            }
            return result;
        }

        /// <summary>The integer entries of a dropdown, in order.</summary>
        /// <param name="combo">The dropdown.</param>
        /// <returns>The entries.</returns>
        private static int[] Items(ComboBox combo)
        {
            int[] result = new int[combo.Items.Count];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = (int)combo.Items[i]!;
            }
            return result;
        }

        /// <summary>An IEC bus with one drive kind and one printer kind, recording what is attached.</summary>
        private sealed class FakeIecMachine : IIecBusMachine
        {
            private readonly IecDeviceKindInfo[] _kinds =
            {
                new IecDeviceKindInfo("drive", "Test drive", IecDeviceCategory.Drive, 8, 11, new[] { ".d64" }, false),
                new IecDeviceKindInfo("printer", "Test printer", IecDeviceCategory.Printer, 4, 7, Array.Empty<string>(), false),
            };

            public IReadOnlyList<IecDeviceKindInfo> AvailableIecKinds => _kinds;

            public IReadOnlyList<IecDeviceSlotInfo> IecDevices => Array.Empty<IecDeviceSlotInfo>();

            public int AttachedAt { get; private set; } = -1;

            public string AttachedKind { get; private set; } = "";

            public bool AttachIecDevice(int deviceNumber, string kindId)
            {
                AttachedAt = deviceNumber;
                AttachedKind = kindId;
                return true;
            }

            public bool DetachIecDevice(int deviceNumber)
            {
                return false;
            }
        }
    }
}
