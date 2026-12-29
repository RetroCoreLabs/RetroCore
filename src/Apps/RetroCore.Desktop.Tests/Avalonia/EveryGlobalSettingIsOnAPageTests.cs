//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;

using RetroCore.Hosting.Abstractions;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting.Config;
using RetroCore.Desktop.Views;
using RetroCore.Hosting.Machines.Input;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Every program-wide setting is visible and changeable in Settings (Ronny, 2026-11-18):
    /// each public field of config.json (<see cref="GlobalConfig"/>) has a control named
    /// <c>global-&lt;FieldName&gt;</c> on the Machines tab, so a new field added without a control
    /// fails here; and the preferences.txt keys no other page shows have theirs.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class EveryGlobalSettingIsOnAPageTests
    {
        /// <summary>The preferences.txt keys that no other page or window shows.</summary>
        private static readonly string[] HiddenPreferenceKeys = { "demozoo-key", "log-file", "nats-server", "nats-subject", "memory-limit-mb", "mouse-capture" };

        /// <summary>
        /// Each public property of <see cref="GlobalConfig"/> has a control on the Machines tab.
        /// </summary>
        [AvaloniaTest]
        public void EveryConfigJsonField_HasAControl()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreGlobalSettings");
            Window window = Open(temp.Path, out _);
            try
            {
                List<string> names = ControlNames(window);
                PropertyInfo[] fields = typeof(GlobalConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance);
                Assert.That(fields.Length, Is.GreaterThan(0));
                StringBuilder missing = new StringBuilder();
                for (int i = 0; i < fields.Length; i++)
                {
                    string want = GlobalSettingsPanel.GlobalControlPrefix + fields[i].Name;
                    if (!names.Contains(want))
                    {
                        missing.Append(fields[i].Name).Append(' ');
                    }
                }

                Assert.That(missing.ToString(), Is.Empty,
                    "config.json fields with no control in Settings > Machines; every setting must be visible and changeable there");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The preferences.txt keys no other page shows have a control on the Machines tab.
        /// </summary>
        [AvaloniaTest]
        public void HiddenPreferenceKeys_HaveAControl()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreGlobalSettings");
            Window window = Open(temp.Path, out _);
            try
            {
                List<string> names = ControlNames(window);
                for (int i = 0; i < HiddenPreferenceKeys.Length; i++)
                {
                    Assert.That(names, Does.Contain(GlobalSettingsPanel.PreferenceControlPrefix + HiddenPreferenceKeys[i]));
                }
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// When the machine takes the mouse: three plain choices, "On a click in the picture" for a
        /// user who never chose; Cancel throws a new choice away, Save uses it at once.
        /// </summary>
        [AvaloniaTest]
        public void WhenTheMachineTakesTheMouse_IsChosenFromThree()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreGlobalSettings");
            Themes.ThemeManager prefs = Themes.ThemeManager.Instance;
            Assert.That(prefs.MouseTake, Is.EqualTo(MouseTake.Click), "nothing saved");
            Window window = Open(temp.Path, out _);
            try
            {
                SettingsPages pages = (SettingsPages)window.Content!;
                ComboBox box = Find<ComboBox>(window, GlobalSettingsPanel.PreferenceControlPrefix + MouseTakes.PreferenceKey);
                Assert.That(box.Items, Is.EqualTo(new[] { "On a click in the picture", "When the pointer moves into the picture", "Never" }));
                Assert.That(box.SelectedIndex, Is.Zero);
                Assert.That(pages.HasChanges, Is.False);

                box.SelectedIndex = 1;
                Assert.That(pages.HasChanges, Is.True);
                pages.Cancel();
                Assert.That(box.SelectedIndex, Is.Zero);
                Assert.That(prefs.MouseTake, Is.EqualTo(MouseTake.Click));

                box.SelectedIndex = 2;
                Assert.That(pages.Save(out string? restart), Is.Null);
                Assert.That(restart, Is.Null, "used at once");
                Assert.That(prefs.MouseTake, Is.EqualTo(MouseTake.Never));
            }
            finally
            {
                prefs.MouseTake = MouseTake.Click;
                window.Close();
            }
        }

        /// <summary>
        /// The machine lists change from the page: a favourite is added from the dropdown and
        /// removed, a recent machine is removed and the list cleared, the last machine forgotten.
        /// </summary>
        [AvaloniaTest]
        public void MachineLists_ChangeFromThePage()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreGlobalSettings");
            RetroCoreConfigService seed = new RetroCoreConfigService(temp.Path);
            seed.SetLastMachine("beta");
            seed.RecordMachineUsed("alpha");
            seed.RecordMachineUsed("beta");

            Window window = Open(temp.Path, out RetroCoreConfigService config);
            try
            {
                // Ronny, 2026-12-03: nothing is stored until Save. Favourite: pick "beta" (second in
                // the dropdown) and Add; the list shows it, the file does not have it yet.
                ComboBox pick = Find<ComboBox>(window, "global-FavouriteMachineIds-pick");
                pick.SelectedIndex = 1;
                Click(window, "global-FavouriteMachineIds-add");
                Assert.That(Find<ListBox>(window, "global-FavouriteMachineIds").ItemCount, Is.EqualTo(1), "the page shows it");
                Assert.That(config.GetFavouriteMachines(), Is.Empty, "not stored before Save");

                // Recent: newest first is beta, alpha. Remove beta.
                Find<ListBox>(window, "global-RecentMachineIds").SelectedIndex = 0;
                Click(window, "global-RecentMachineIds-remove");
                Assert.That(config.GetRecentMachines(), Is.EqualTo(new[] { "beta", "alpha" }), "not stored before Save");

                // Last machine: forget it.
                Assert.That(Find<TextBlock>(window, "global-LastMachineId").Text, Does.Contain("beta"));
                Click(window, "global-LastMachineId-forget");
                Assert.That(Find<TextBlock>(window, "global-LastMachineId").Text, Is.EqualTo("None."), "the page shows it forgotten");
                Assert.That(config.Global.LastMachineId, Is.EqualTo("beta"), "not stored before Save");

                // Cancel throws all three away.
                SettingsPages pages = (SettingsPages)window.Content!;
                Assert.That(pages.HasChanges, Is.True);
                pages.Cancel();
                Assert.That(pages.HasChanges, Is.False);
                Assert.That(Find<ListBox>(window, "global-FavouriteMachineIds").ItemCount, Is.Zero, "Cancel: no favourite");
                Assert.That(Find<ListBox>(window, "global-RecentMachineIds").ItemCount, Is.EqualTo(2), "Cancel: both recent machines");
                Assert.That(Find<TextBlock>(window, "global-LastMachineId").Text, Does.Contain("beta"), "Cancel: the last machine");

                // Again, and Save stores them.
                pick.SelectedIndex = 1;
                Click(window, "global-FavouriteMachineIds-add");
                Find<ListBox>(window, "global-RecentMachineIds").SelectedIndex = 0;
                Click(window, "global-RecentMachineIds-remove");
                Click(window, "global-LastMachineId-forget");
                Assert.That(pages.Save(out _), Is.Null);
                Assert.That(config.GetFavouriteMachines(), Is.EqualTo(new[] { "beta" }));
                Assert.That(config.GetRecentMachines(), Is.EqualTo(new[] { "alpha" }));
                Assert.That(config.Global.LastMachineId, Is.Null);
                Assert.That(new RetroCoreConfigService(temp.Path).Global.LastMachineId, Is.Null, "saved to the file");

                // Remove the favourite and clear recent, saved.
                Find<ListBox>(window, "global-FavouriteMachineIds").SelectedIndex = 0;
                Click(window, "global-FavouriteMachineIds-remove");
                Click(window, "global-RecentMachineIds-clear");
                Assert.That(pages.Save(out _), Is.Null);
                Assert.That(config.GetFavouriteMachines(), Is.Empty);
                Assert.That(config.GetRecentMachines(), Is.Empty);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// The help at a machine's first start: the box and the machines it has opened for. Cancel throws the
        /// changes away, Save stores them, and a tick set in the help window while the page is open stays.
        /// </summary>
        [AvaloniaTest]
        public void HelpAtTheFirstStart_ChangesFromThePage()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreGlobalSettings");
            Assert.That(new RetroCoreConfigService(temp.Path).TakeHelpAtStart("alpha"), Is.True);

            Window window = Open(temp.Path, out RetroCoreConfigService config);
            try
            {
                SettingsPages pages = (SettingsPages)window.Content!;
                CheckBox box = Find<CheckBox>(window, "global-HelpAtStartOff");
                TextBlock shown = Find<TextBlock>(window, "global-HelpShownMachineIds");
                Assert.That(box.IsChecked, Is.False);
                Assert.That(shown.Text, Does.Contain("Alpha"));
                Assert.That(pages.HasChanges, Is.False);

                box.IsChecked = true;
                Click(window, "global-HelpShownMachineIds-clear");
                Assert.That(shown.Text, Does.Not.Contain("Alpha"));
                Assert.That(pages.HasChanges, Is.True);
                pages.Cancel();
                Assert.That(box.IsChecked, Is.False);
                Assert.That(shown.Text, Does.Contain("Alpha"));
                Assert.That(config.Global.HelpAtStartOff, Is.False, "not stored before Save");

                Click(window, "global-HelpShownMachineIds-clear");
                config.SetHelpAtStartOff(true);
                Assert.That(pages.Save(out _), Is.Null);
                Assert.That(config.Global.HelpAtStartOff, Is.True, "the tick of the help window stays");
                Assert.That(config.Global.HelpShownMachineIds, Is.Null);

                pages.Cancel();
                Assert.That(box.IsChecked, Is.True, "the page shows the stored tick");
                box.IsChecked = false;
                Assert.That(pages.Save(out _), Is.Null);
                RetroCoreConfigService again = new RetroCoreConfigService(temp.Path);
                Assert.That(again.Global.HelpAtStartOff, Is.False, "saved to the file");
                Assert.That(again.TakeHelpAtStart("alpha"), Is.True, "the help opens again");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>Opens the Settings pages with the Machines page over a settings root.</summary>
        /// <param name="root">The test's settings root.</param>
        /// <param name="config">The settings service the page uses.</param>
        /// <returns>The window, shown.</returns>
        private static Window Open(string root, out RetroCoreConfigService config)
        {
            config = new RetroCoreConfigService(root);
            List<MachineCatalogueEntry> machines = new List<MachineCatalogueEntry>
            {
                new MachineCatalogueEntry { Id = "alpha", DisplayName = "Alpha" },
                new MachineCatalogueEntry { Id = "beta", DisplayName = "Beta" },
            };
            SettingsPages pages = new SettingsPages();
            pages.UseGlobalConfig(config, machines);
            Window window = new Window { Content = pages };
            window.Show();
            return window;
        }

        /// <summary>The names of every control in a window.</summary>
        /// <param name="window">The window.</param>
        /// <returns>The names.</returns>
        private static List<string> ControlNames(Window window)
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(window, found);
            List<string> names = new List<string>(found.Count);
            for (int i = 0; i < found.Count; i++)
            {
                if (!string.IsNullOrEmpty(found[i].Name))
                {
                    names.Add(found[i].Name!);
                }
            }
            return names;
        }

        /// <summary>Presses a button by name.</summary>
        /// <param name="window">The window.</param>
        /// <param name="name">The button's name.</param>
        private static void Click(Window window, string name)
        {
            Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        /// <summary>Finds a control by name, or fails the test.</summary>
        /// <typeparam name="T">The control type.</typeparam>
        /// <param name="window">The window.</param>
        /// <param name="name">The name.</param>
        /// <returns>The control.</returns>
        private static T Find<T>(Window window, string name)
            where T : Control
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(window, found);
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is T match && match.Name == name)
                {
                    return match;
                }
            }

            Assert.Fail("no " + typeof(T).Name + " named " + name);
            return null!;
        }
    }
}
