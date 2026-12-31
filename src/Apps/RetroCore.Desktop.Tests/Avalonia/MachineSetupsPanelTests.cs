//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;

using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.C64;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting.Config;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Setups page of the machine settings window (machine-setups-design.md, Ronny's
    /// decisions of 2026-11-18): the old settings become the setup "Default"; Save as makes a new
    /// setup in use; Rename; Delete asks, is refused for the setup in use and never touches an
    /// image; Load asks to save unsaved changes, then only fills the settings window; and
    /// the page sits in the window as the Setups tab, with the setup in use in the title.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineSetupsPanelTests
    {
        /// <summary>The model the tests use.</summary>
        private static readonly MachineConfigKey C64 = new MachineConfigKey("C64", "C64");

        /// <summary>
        /// Settings saved before setups existed show as the one setup "Default", in use, with
        /// their disk named in the summary.
        /// </summary>
        [AvaloniaTest]
        public void OldSettings_ShowAsTheSetupDefault_InUse_WithTheirDisk()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreSetupsPanelTest");
            WriteOldSettings(root.Path);
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);

            Window window = Open(config, out MachineSetupsPanel panel, out _);
            try
            {
                Assert.That(panel.Lines, Is.EqualTo(new[] { "Default   (in use)" }));
                string summary = Find<TextBlock>(window, "setups-summary").Text ?? "";
                Assert.That(summary, Does.Contain("game.d64"), summary);
                Assert.That(summary, Does.Not.Contain("NOT FOUND"), "the disk is there");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Save as makes a new setup folder from the running settings, and the new setup is the
        /// one in use; the old setup stays.
        /// </summary>
        [AvaloniaTest]
        public void SaveAs_MakesANewSetup_ThatIsInUse()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreSetupsPanelTest");
            WriteOldSettings(root.Path);
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);

            Window window = Open(config, out MachineSetupsPanel panel, out _);
            try
            {
                Find<TextBox>(window, "setups-name").Text = "Games disk";
                Click(window, "setups-save-as");

                Assert.That(File.Exists(Path.Combine(ModelFolder(root.Path), "Games disk", "setup.json")), Is.True);
                Assert.That(panel.Lines, Is.EqualTo(new[] { "Default", "Games disk   (in use)" }));
                Assert.That(config.Machines.CurrentSetupName(C64), Is.EqualTo("Games disk"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Rename gives the selected setup the name in the box.
        /// </summary>
        [AvaloniaTest]
        public void Rename_GivesTheSetupTheNewName()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreSetupsPanelTest");
            WriteOldSettings(root.Path);
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);

            Window window = Open(config, out MachineSetupsPanel panel, out _);
            try
            {
                Assert.That(panel.Select("Default"), Is.True);
                Find<TextBox>(window, "setups-name").Text = "Everyday";
                Click(window, "setups-rename");

                Assert.That(panel.Lines, Is.EqualTo(new[] { "Everyday   (in use)" }), Find<TextBlock>(window, "setups-status").Text);
                Assert.That(config.Machines.CurrentSetupName(C64), Is.EqualTo("Everyday"));
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Delete is refused for the setup in use; for another setup it asks first, removes the
        /// setup's folder only on "Delete", and the disk image the setup named stays on disk.
        /// </summary>
        [AvaloniaTest]
        public void Delete_IsRefusedForTheSetupInUse_AsksForAnother_AndLeavesTheImage()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreSetupsPanelTest");
            string image = WriteOldSettings(root.Path);
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);

            Window window = Open(config, out MachineSetupsPanel panel, out _);
            try
            {
                Find<TextBox>(window, "setups-name").Text = "Second";
                Click(window, "setups-save-as");

                // "Second" is in use: refused, nothing asked, nothing removed.
                Assert.That(panel.Select("Second"), Is.True);
                Click(window, "setups-delete");
                Assert.That(Find<Border>(window, "setups-question").IsVisible, Is.False, "nothing is asked");
                Assert.That(Find<TextBlock>(window, "setups-status").Text, Does.Contain("in use"));
                Assert.That(Directory.Exists(Path.Combine(ModelFolder(root.Path), "Second")), Is.True);

                // "Default" is not in use: asked first; nothing goes before the answer.
                Assert.That(panel.Select("Default"), Is.True);
                Click(window, "setups-delete");
                Assert.That(Find<Border>(window, "setups-question").IsVisible, Is.True, "Delete asks first");
                Assert.That(Directory.Exists(Path.Combine(ModelFolder(root.Path), "Default")), Is.True, "not before the answer");

                Click(window, "setups-answer-0");
                Assert.That(Directory.Exists(Path.Combine(ModelFolder(root.Path), "Default")), Is.False);
                Assert.That(panel.Lines, Is.EqualTo(new[] { "Second   (in use)" }));
                Assert.That(File.Exists(image), Is.True, "a setup only names its images; deleting it never removes one");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Load with changes not saved asks Save / Throw away / Cancel; "throw them away" then
        /// hands the chosen setup to the settings window to show, and nothing else: the setup in
        /// use stays, nothing restarts, and the thrown-away change never reached a setup.
        /// </summary>
        [AvaloniaTest]
        public void Load_WithUnsavedChanges_AsksFirst_ThenOnlyShowsTheSetup()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreSetupsPanelTest");
            WriteOldSettings(root.Path);
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);

            Window window = Open(config, out MachineSetupsPanel panel, out List<string> picked);
            try
            {
                Find<TextBox>(window, "setups-name").Text = "Second";
                Click(window, "setups-save-as");
                config.Machines.SetMachineOptions(C64, new Dictionary<string, string> { ["sid"] = "8580" });
                Assert.That(config.Machines.HasUnsavedChanges(C64), Is.True);

                Assert.That(panel.Select("Default"), Is.True);
                Click(window, "setups-load");
                Assert.That(Find<Border>(window, "setups-question").IsVisible, Is.True, "Load asks about the unsaved changes");
                Assert.That(Find<Button>(window, "setups-answer-2").IsVisible, Is.True, "three answers: save, throw away, cancel");
                Assert.That(picked, Is.Empty, "nothing happens before the answer");

                Click(window, "setups-answer-1");
                Assert.That(picked, Is.EqualTo(new[] { "Default" }), "the window is filled with the setup");
                Assert.That(Find<Border>(window, "setups-question").IsVisible, Is.False, "nothing else is asked");
                Assert.That(config.Machines.CurrentSetupName(C64), Is.EqualTo("Second"), "not in use until the window is saved");
                MachineConfig? second = config.Machines.Setups.ReadSetup(C64, "Second");
                Assert.That(second, Is.Not.Null);
                Assert.That(second!.Options == null || !second.Options.ContainsKey("sid"), Is.True, "the changes thrown away never reached the setup");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// A PC/AT's CMOS changes while the machine runs: its clock ticks (TODO item 17) and the
        /// user changes BIOS settings. Both are saved into the setup by themselves, so Load asks
        /// about neither (Ronny, 2026-12-28).
        /// </summary>
        [AvaloniaTest]
        public void Load_DoesNotAsk_WhenOnlyTheBatteryMemoryChanged()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreSetupsPanelTest");
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);
            MachineConfigKey board = new MachineConfigKey("PCAT", "pcat386");
            using RetroCore.Machines.PCAT.PcAt386Machine machine = new RetroCore.Machines.PCAT.PcAt386Machine();
            string cmosFile = string.Empty;
            IReadOnlyList<RetroCore.Abstractions.Persistence.IBatteryBackedMemory> mems = machine.GetNonVolatileMemories();
            for (int i = 0; i < mems.Count; i++)
            {
                if (mems[i] is RetroCore.Chips.Motorola.RTC.MC146818.MC146818) cmosFile = mems[i].NvramId + ".bin";
            }
            Assert.That(cmosFile, Is.Not.Empty, "precondition: the PC/AT has a clock chip with CMOS");
            config.Machines.Setups.SetClockBits(board, machine.ClearNvramClockBits);
            string inUse = Path.Combine(config.Machines.Setups.InUseNvramFolder(board), cmosFile);
            byte[] cmos = new byte[128];
            cmos[0x00] = 0x10;   // seconds
            cmos[0x10] = 0x40;   // a BIOS setting (floppy types)
            File.WriteAllBytes(inUse, cmos);

            List<string> names = new List<string>();
            MachineSetupsPanel panel = new MachineSetupsPanel(config.Machines, board, "PC/AT 386", () => { }, name => names.Add(name));
            Window window = new Window { Content = panel, Width = 900, Height = 700 };
            window.Show();
            try
            {
                Find<TextBox>(window, "setups-name").Text = "Second";
                Click(window, "setups-save-as");
                Assert.That(config.Machines.HasUnsavedChanges(board), Is.False, "just saved");

                // One second later: only the clock moved.
                cmos[0x00] = 0x11;
                cmos[0x0A] |= 0x80;  // update in progress
                inUse = Path.Combine(config.Machines.Setups.InUseNvramFolder(board), cmosFile);   // now of "Second"
                File.WriteAllBytes(inUse, cmos);
                Assert.That(panel.Select("Default"), Is.True);
                Click(window, "setups-load");
                Assert.That(Find<Border>(window, "setups-question").IsVisible, Is.False, "the clock ticking is no change to save");
                Assert.That(names, Is.EqualTo(new[] { "Default" }));

                // A BIOS setting changed: already in the setup.
                cmos[0x10] = 0x44;
                File.WriteAllBytes(inUse, cmos);
                Click(window, "setups-load");
                Assert.That(Find<Border>(window, "setups-question").IsVisible, Is.False, "a changed BIOS setting is saved already");
            }
            finally
            {
                window.Close();
            }
        }
        /// <summary>
        /// Load with nothing changed asks nothing: it hands the setup to the window at once and
        /// the setup in use stays.
        /// </summary>
        [AvaloniaTest]
        public void Load_WithNothingChanged_AsksNothing_AndPutsNothingInUse()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreSetupsPanelTest");
            WriteOldSettings(root.Path);
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);

            Window window = Open(config, out MachineSetupsPanel panel, out List<string> picked);
            try
            {
                Find<TextBox>(window, "setups-name").Text = "Second";
                Click(window, "setups-save-as");
                Assert.That(panel.Select("Default"), Is.True);
                Click(window, "setups-load");

                Assert.That(Find<Border>(window, "setups-question").IsVisible, Is.False, "no question");
                Assert.That(picked, Is.EqualTo(new[] { "Default" }));
                Assert.That(config.Machines.CurrentSetupName(C64), Is.EqualTo("Second"));
            }
            finally
            {
                window.Close();
            }
        }
        /// <summary>
        /// In the settings window the page is the Setups tab, shown, and the title names the
        /// setup in use.
        /// </summary>
        [AvaloniaTest]
        public void SettingsWindow_ShowsTheSetupsTab_AndTheSetupInUseInTheTitle()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("RetroCoreSetupsPanelTest");
            WriteOldSettings(root.Path);
            RetroCoreConfigService config = new RetroCoreConfigService(root.Path);

            MachineConfigWindow window = new MachineConfigWindow(typeof(C64Machine), new Dictionary<string, string>(), "Commodore 64", values => { });
            MachineSetupsPanel panel = new MachineSetupsPanel(config.Machines, C64, "Commodore 64", () => { }, name => { });
            window.AddSetups(panel, config.Machines.CurrentSetupName(C64));
            window.Show();
            try
            {
                TabItem tab = Find<TabItem>(window, "tab-setups");
                Assert.That(tab.IsVisible, Is.True);
                Assert.That(Find<ListBox>(window, "setups-list"), Is.Not.Null);
                Assert.That(window.Title, Does.EndWith("setup Default"));
            }
            finally
            {
                window.Close();
            }
        }


        /// <summary>
        /// Writes C64 settings the way they were saved before setups existed, with a disk in
        /// the machine's Media folder.
        /// </summary>
        /// <returns>The disk image's full path.</returns>
        private static string WriteOldSettings(string root)
        {
            string home = Path.Combine(root, "Machines", "C64");
            string image = Path.Combine(home, "Media", "game.d64");
            Directory.CreateDirectory(Path.GetDirectoryName(image)!);
            File.WriteAllBytes(image, new byte[16]);
            MachineConfig old = new MachineConfig
            {
                Storage = new StorageConfig { Disks = new[] { new MountedImage { SlotId = "disk", Unit = 8, Path = image } } },
            };
            MachineConfigStore.Save(Path.Combine(home, "config-C64.json"), old);
            return image;
        }

        /// <summary>The folder holding the C64's setups.</summary>
        private static string ModelFolder(string root)
        {
            return Path.Combine(root, "Machines", "C64", "Setups", "C64");
        }

        /// <summary>
        /// Shows the page in a window.
        /// </summary>
        private static Window Open(RetroCoreConfigService config, out MachineSetupsPanel panel, out List<string> picked)
        {
            List<string> names = new List<string>();
            panel = new MachineSetupsPanel(config.Machines, C64, "Commodore 64", () => { }, name => names.Add(name));
            picked = names;
            Window window = new Window { Content = panel, Width = 900, Height = 700 };
            window.Show();
            return window;
        }

        /// <summary>Presses a button by name.</summary>
        private static void Click(Window window, string name)
        {
            Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        /// <summary>Finds a control by name, or fails the test.</summary>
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
            Assert.Fail("no " + typeof(T).Name + " named " + name + " in the window");
            return null!;
        }
    }
}
