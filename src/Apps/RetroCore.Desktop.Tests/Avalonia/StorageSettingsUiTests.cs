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

using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.Sun3;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting.Config;
using RetroCore.Desktop.Themes;
using RetroCore.Desktop.Views;

using NUnit.Framework;

using RetroFrame.Storage;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Settings &gt; Storage in the window program (Ronny's decision, settled 2026-12-04, house UI
    /// guide section 17): the data folder and the pointer file that names it, every folder listed,
    /// Move stored only on Save and thrown away on Cancel, the per-machine place gone, and config.json
    /// at the top of the data folder where it always was. Each test works in its own temporary root
    /// (<see cref="TempRetroCoreRoot"/>); a test that needs a home of its own builds RetroFrame's
    /// folders over that root (<c>new AppFolders("RetroCore", homeRoot, localRoot, oldRoot, freeSpace)</c>),
    /// never the user's, so no real pointer file is ever written.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class StorageSettingsUiTests
    {
        /// <summary>
        /// Move only fills the field; Cancel throws it away without moving, Save moves through the runner.
        /// </summary>
        [AvaloniaTest]
        public void StoragePage_MovesOnSave_AndCancelThrowsTheChangeAway()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStorageUi");
            SettingsPages pages = new SettingsPages();
            Window window = new Window { Content = pages };
            window.Show();
            try
            {
                StoragePanel storage = pages.Storage;
                Assert.That(storage.NewHomeField.Name, Is.EqualTo(StoragePanel.NewHomeFieldName));
                Assert.That(storage.NewHomeField.Text, Is.Empty);

                string? asked = null;
                storage.SaveInBackground = false;
                storage.Runner = (string folder, out string message) =>
                {
                    asked = folder;
                    message = "moved";
                    return true;
                };

                storage.NewHomeField.Text = Path.Combine(temp.Path, "elsewhere");
                Assert.That(pages.HasChanges, Is.True);
                pages.Cancel();
                Assert.That(storage.NewHomeField.Text, Is.Empty);
                Assert.That(asked, Is.Null, "Cancel moved nothing");

                string wanted = Path.Combine(temp.Path, "D", "RetroCore");
                storage.NewHomeField.Text = wanted;
                pages.Save(out string? restart);
                Assert.That(asked, Is.EqualTo(wanted));
                Assert.That(restart, Does.Contain("moved"));
                Assert.That(storage.StatusLine.Text, Is.EqualTo("moved"));
                Assert.That(pages.HasChanges, Is.False);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// A refused move (no room) changes nothing and the page says why.
        /// </summary>
        [AvaloniaTest]
        public void StoragePage_ARefusedMove_ShowsWhy()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStorageUi");
            StoragePanel storage = new StoragePanel();
            Window window = new Window { Content = storage };
            window.Show();
            try
            {
                storage.SaveInBackground = false;
                storage.Runner = (string folder, out string message) =>
                {
                    message = "The home was not moved: it takes 33 GB and only 2 GB is free there.";
                    return false;
                };
                storage.NewHomeField.Text = Path.Combine(temp.Path, "small");
                storage.Save();

                Assert.That(storage.StatusLine.Text, Does.Contain("33 GB").And.Contain("2 GB"));
                Assert.That(storage.NewHomeField.Text, Is.Empty);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// With a home of this process the page shows it and lists every folder, the hidden ones
        /// too; the real move runs through the shared home and the page follows.
        /// </summary>
        [AvaloniaTest]
        public void StoragePage_ListsTheFolders_AndMovesTheRealHome()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStorageUi");
            RetroCoreHome home = new RetroCoreHome(
                new AppFolders("RetroCore", Path.Combine(temp.Path, "profile"), Path.Combine(temp.Path, "local"), null, _ => long.MaxValue),
                null);
            home.Open();
            RetroCoreHome.UseForThisProcess(home);
            StoragePanel storage = new StoragePanel();
            Window window = new Window { Content = storage };
            window.Show();
            try
            {
                Assert.That(storage.HomeLine.Text, Does.Contain(home.Home).And.Contain("there is no pointer file"));
                Assert.That(storage.PointerLine.Name, Is.EqualTo(StoragePanel.PointerLineName));
                Assert.That(storage.PointerLine.Text, Does.Contain(Path.Combine(temp.Path, "profile", "RetroCore", "data-root.json")).And.Contain("none"));
                List<string> texts = new List<string>();
                for (int i = 0; i < storage.FolderGrid.Children.Count; i++)
                {
                    if (storage.FolderGrid.Children[i] is TextBlock t && t.Text != null) texts.Add(t.Text);
                }
                Assert.That(texts, Does.Contain(Path.Combine(home.Home, "Machines")));
                Assert.That(texts, Does.Contain(Path.Combine(temp.Path, "local", "RetroCore", "Logs")));
                Assert.That(texts, Does.Contain("Logs (hidden)"));

                string target = Path.Combine(temp.Path, "D", "RetroCore");
                storage.SaveInBackground = false;
                storage.NewHomeField.Text = target;
                storage.Save();

                Assert.That(home.Home, Is.EqualTo(target), storage.StatusLine.Text);
                Assert.That(storage.HomeLine.Text, Does.Contain(target).And.Contain("named by the pointer file"));
                Assert.That(storage.PointerLine.Text, Does.Not.Contain("none"), "the move wrote the pointer file");
            }
            finally
            {
                window.Close();
                RetroCoreHome.UseForThisProcess(null);
            }
        }

        /// <summary>
        /// With the data folder named by the environment variable RETROCORE_HOME (2026-12-26) the
        /// page says the variable is in force, on the data folder's line and the pointer file's
        /// line, and the data folder cannot be moved from here: the field is off.
        /// </summary>
        /// <remarks>
        /// The variable's value is handed to the shared home by the test
        /// (<see cref="RetroCoreHome.OpenFromVariableForThisProcess"/>); the real variable of the
        /// machine is not set.
        /// </remarks>
        [AvaloniaTest]
        public void StoragePage_SaysTheVariableNamesTheDataFolder_AndItCannotBeMoved()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStorageUi");
            string given = Path.Combine(temp.Path, "from-variable");
            Directory.CreateDirectory(given);
            RetroCoreHome home = RetroCoreHome.OpenFromVariableForThisProcess(given)!;
            StoragePanel storage = new StoragePanel();
            Window window = new Window { Content = storage };
            window.Show();
            try
            {
                Assert.That(home.IsFromVariable, Is.True);
                Assert.That(storage.HomeLine.Text, Does.Contain(given).And.Contain("the environment variable RETROCORE_HOME").And.Contain("for this run only"));
                Assert.That(storage.PointerLine.Text, Does.Contain("not used in this run").And.Contain("RETROCORE_HOME"));
                Assert.That(storage.NewHomeField.IsEnabled, Is.False, "a data folder named for one run is not moved from here");
            }
            finally
            {
                window.Close();
                RetroCoreHome.UseForThisProcess(null);
            }
        }

        /// <summary>
        /// On the first start the old Documents folder is taken over as the data folder: the page
        /// shows it, says the pointer file names it, and shows where the pointer file is.
        /// </summary>
        [AvaloniaTest]
        public void StoragePage_ShowsTheDataFolderAndThePointerFile_AfterTheFirstStartTookTheOldFolderOver()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStorageUi");
            string documents = Path.Combine(temp.Path, "Documents", "RetroCore");
            Directory.CreateDirectory(Path.Combine(documents, "Machines"));
            File.WriteAllText(Path.Combine(documents, "config.json"), "{}");
            RetroCoreHome home = new RetroCoreHome(
                new AppFolders("RetroCore", Path.Combine(temp.Path, "profile"), Path.Combine(temp.Path, "local"), null, _ => long.MaxValue),
                documents);
            home.Open();
            RetroCoreHome.UseForThisProcess(home);
            StoragePanel storage = new StoragePanel();
            Window window = new Window { Content = storage };
            window.Show();
            try
            {
                string pointer = Path.Combine(temp.Path, "profile", "RetroCore", "data-root.json");
                Assert.That(home.Home, Is.EqualTo(documents));
                Assert.That(storage.HomeLine.Text, Does.Contain(documents).And.Contain("named by the pointer file"));
                Assert.That(storage.PointerLine.Text, Is.EqualTo("Pointer file: " + pointer));
                Assert.That(File.Exists(pointer), Is.True);
            }
            finally
            {
                window.Close();
                RetroCoreHome.UseForThisProcess(null);
            }
        }

        /// <summary>
        /// The per-machine place was dropped (2026-12-04): a machine's settings window has no folder
        /// field for it any more.
        /// </summary>
        [AvaloniaTest]
        public void MachineSettings_HaveNoPerMachinePlace()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStorageUi");
            MachineConfigWindow window = new MachineConfigWindow(typeof(Sun3Machine), new Dictionary<string, string>(), "Sun-3/60", _ => { });
            window.Show();
            try
            {
                List<Control> found = new List<Control>();
                LogicalTreeSearch.Collect(window, found);
                for (int i = 0; i < found.Count; i++)
                {
                    Assert.That(found[i].Name, Is.Not.EqualTo("data-location-machine"), "the per-machine place is gone");
                    Assert.That(found[i], Is.Not.InstanceOf<StoragePanel>());
                }
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// config.json stays at the top of the data folder, where it always was (settled 2026-12-04:
        /// nothing is moved): read there and saved there, and no Settings folder is made.
        /// </summary>
        [Test]
        public void ConfigJson_IsReadAndSavedAtTheTopOfTheDataFolder()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStorageUi");
            string atTheTop = Path.Combine(temp.Path, "config.json");
            File.WriteAllText(atTheTop, "{ \"FavouriteMachineIds\": [ \"sun3-60\" ] }");

            RetroCoreConfigService config = new RetroCoreConfigService();
            Assert.That(config.Global.FavouriteMachineIds, Is.EqualTo(new[] { "sun3-60" }), "read at the top of the data folder");

            config.Global.FavouriteMachineIds = new[] { "sun3-60", "pcat" };
            config.SaveGlobal();
            Assert.That(File.ReadAllText(atTheTop), Does.Contain("pcat"), "saved at the top of the data folder");
            Assert.That(Directory.Exists(Path.Combine(temp.Path, "Settings")), Is.False, "no Settings folder");
            Assert.That(new RetroCoreConfigService().Global.FavouriteMachineIds, Is.EqualTo(new[] { "sun3-60", "pcat" }));
        }

        /// <summary>
        /// The preferences file (the theme) is read from the top of the data folder; the old one in
        /// %APPDATA% is read only while the new one does not exist yet.
        /// </summary>
        [Test]
        public void Preferences_NewFileFirst_OldFileOnlyUntilThen()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreStorageUi");
            string fresh = Path.Combine(temp.Path, "preferences.txt");
            string old = Path.Combine(temp.Path, "roaming", "preferences.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(old)!);
            File.WriteAllText(old, "theme=dark");

            Assert.That(ThemeManager.PreferencesPathToRead(fresh, old), Is.EqualTo(old), "first start after the move");
            Assert.That(ThemeManager.PreferencesPathToRead(fresh, null), Is.EqualTo(fresh));

            Directory.CreateDirectory(Path.GetDirectoryName(fresh)!);
            File.WriteAllText(fresh, "theme=light");
            Assert.That(ThemeManager.PreferencesPathToRead(fresh, old), Is.EqualTo(fresh));
            Assert.That(File.Exists(old), Is.True, "the old file is never deleted");
        }
    }
}
