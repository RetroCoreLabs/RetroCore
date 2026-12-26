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
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.C128;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting.Config;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The C128's character ROM dropdown in the machine configuration window: it lists the ROM
    /// versions in the machine's ROM folder by name, and a choice saved with the machine is the one
    /// shown when the window is opened again.
    /// </summary>
    /// <remarks>
    /// Asked for 2026-11-17. The ROM folder is laid out like Ronny's: the standard character ROM
    /// as characters.bin, the Norwegian one beside it as characters.norwegian.bin.bak (found by its
    /// checksum). The bytes come from the repository's old ROM tree.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class CharacterRomDropdownTests
    {
        /// <summary>
        /// The dropdown offers the usual file (shown as the standard ROM) and the Norwegian ROM; the
        /// Norwegian one is picked and saved through the config service, and a window opened from
        /// what was read back shows Norwegian picked.
        /// </summary>
        [AvaloniaTest]
        public void Dropdown_ListsTheVersionsPresent_AndTheSavedChoiceIsShownAgain()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreCharRomDropdownTest");
            string repoRoms = FindRepoC128Roms();
            string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(C128Machine)), "ROMs");
            Directory.CreateDirectory(roms);
            File.Copy(Path.Combine(repoRoms, "K", "characters.rom"), Path.Combine(roms, "characters.bin"));
            File.Copy(Path.Combine(repoRoms, "characters.bin"), Path.Combine(roms, "characters.norwegian.bin.bak"));

            Dictionary<string, string>? saved = null;
            MachineConfigWindow window = new MachineConfigWindow(typeof(C128Machine), new Dictionary<string, string>(), "Commodore 128",
                values => saved = values);
            window.Show();
            List<Control> found = Controls(window);
            ComboBox pick = Find<ComboBox>(found, "option-character-rom");

            Assert.That(pick.IsEditable, Is.False);
            Assert.That(pick.Items.Count, Is.EqualTo(2), "the usual file and the Norwegian ROM");
            OptionChoiceCombo.OptionChoice first = (OptionChoiceCombo.OptionChoice)pick.Items[0]!;
            OptionChoiceCombo.OptionChoice second = (OptionChoiceCombo.OptionChoice)pick.Items[1]!;
            Assert.That(first.Value, Is.EqualTo("default"));
            Assert.That(first.Label, Is.EqualTo("Standard (390059-01)"));
            Assert.That(second.Value, Is.EqualTo("norwegian"));
            Assert.That(second.Label, Is.EqualTo("Norwegian (325078-02)"));
            Assert.That(OptionChoiceCombo.ReadValue(pick), Is.EqualTo("default"), "a fresh machine starts on its usual file");

            pick.SelectedIndex = 1;
            Click(found, "Save + reboot");
            Assert.That(saved, Is.Not.Null, "Save hands the options to the host");
            Assert.That(saved!["character-rom"], Is.EqualTo("norwegian"));

            MachineConfigKey key = new MachineConfigKey("C128", "c128");
            RetroCoreConfigService saver = new RetroCoreConfigService(root.Path);
            saver.Machines.SetMachineOptions(key, saved);
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            Assert.That(saver.Machines.SaveSetup(key, out string? problem), Is.True, problem);
            Dictionary<string, string> read = new RetroCoreConfigService(root.Path).Machines.GetMachineOptions(key);

            MachineConfigWindow again = new MachineConfigWindow(typeof(C128Machine), read, "Commodore 128", values => { });
            again.Show();
            ComboBox shown = Find<ComboBox>(Controls(again), "option-character-rom");
            Assert.That(OptionChoiceCombo.ReadValue(shown), Is.EqualTo("norwegian"), "the saved choice must be the one picked when the window opens again");
            again.Close();
        }

        private static string FindRepoC128Roms()
        {
            string? dir = TestContext.CurrentContext.TestDirectory;
            for (int i = 0; i < 12 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Emulated.Machines", "ROMS", "C128Roms");
                if (File.Exists(Path.Combine(candidate, "characters.bin")))
                {
                    return candidate;
                }
                dir = Path.GetDirectoryName(dir);
            }
            Assert.Fail("The C128 ROMs are not in the repository (Emulated.Machines/ROMS/C128Roms).");
            return "";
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
