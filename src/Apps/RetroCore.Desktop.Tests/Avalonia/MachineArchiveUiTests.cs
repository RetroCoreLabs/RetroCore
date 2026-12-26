//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Shell;
using RetroCore.Abstractions.Paths;
using RetroCore.Desktop.Hosting.Config;

using NUnit.Framework;

using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// File &gt; Export setup, Import setup and the whole-machine backup items in the window app
    /// (house UI guide section 17), and the machine list's description part that folds and remembers its height
    /// (section 3). Every test works in its own temporary RetroCore folder.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class MachineArchiveUiTests
    {
        private delegate void WindowTest(MainWindow window);

        /// <summary>The File menu has Export Setup, Import Setup and the two whole-machine backup items.</summary>
        [AvaloniaTest]
        public void FileMenu_HasSetupAndBackupItems()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreArchiveUi");
            Run(window =>
            {
                MenuItem file = (MenuItem)window.FindControl<Menu>("MainMenu")!.Items[0]!;
                List<string> headers = new List<string>();
                for (int i = 0; i < file.Items.Count; i++)
                {
                    if (file.Items[i] is MenuItem item) headers.Add((string)item.Header!);
                }
                Assert.That(headers, Does.Contain("Export Set_up…"));
                Assert.That(headers, Does.Contain("Im_port Setup…"));
                Assert.That(headers, Does.Contain("_Export Machine (Backup)…"));
                Assert.That(headers, Does.Contain("_Import Machine (Backup)…"));
            });
        }

        /// <summary>
        /// A setup exported and imported through the window: the work runs with the progress window,
        /// the window thread keeps running, and the import is a new setup "(2)" of the same machine
        /// type that uses the identical disk image already there.
        /// </summary>
        [AvaloniaTest]
        public void SetupExportThenImport_GivesANewSetup_WithTheProgressWindow()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreArchiveUi");
            Run(window =>
            {
                MachineCatalogueEntry entry = AnyMachine(window);
                MachineConfigKey key = MachineStartSettings.KeyFor(entry);
                string home = Path.Combine(RetroCorePaths.GetMachinesRoot(), key.FolderName);
                Directory.CreateDirectory(Path.Combine(home, "Media"));
                byte[] disk = new byte[3 * 1024 * 1024];
                for (int i = 0; i < disk.Length; i++) disk[i] = (byte)(i * 31);
                File.WriteAllBytes(Path.Combine(home, "Media", "big.img"), disk);
                string setup = Path.Combine(home, "Setups", key.MachineId, "Mine");
                Directory.CreateDirectory(setup);
                File.WriteAllText(Path.Combine(setup, "setup.json"),
                    "{\"Name\":\"Mine\",\"Model\":\"" + key.MachineId + "\",\"Storage\":{\"Disks\":[{\"SlotId\":\"d\",\"Unit\":0,\"Path\":\"big.img\"}]}}");
                string file = Path.Combine(temp.Path, "mine" + MachineArchive.SetupExtension);

                Task<MachineArchiveResult?> export = window.ExportSetupToAsync(entry.Id, "Mine", file);
                Assert.That(window.ArchiveWindowForTests, Is.Not.Null, "the progress window is shown while it works");
                MachineArchiveResult? exported = Wait(export);
                Assert.That(exported!.Ok, Is.True, exported.Message);
                Assert.That(window.ArchiveWindowForTests, Is.Null, "and closed after");
                Assert.That(File.Exists(file), Is.True);

                // The name is taken (Ronny, 2026-12-04): Replace, New name or Cancel.
                Task<MachineArchiveResult?> import = window.ImportSetupFromAsync(file);
                WaitForDialog();
                Assert.That(((IShellWindow)window).OpenDialogs()[0], Does.Contain("[Replace]").And.Contain("[New name]").And.Contain("[Cancel]"));
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press New name"), Is.True);
                MachineArchiveResult? imported = Wait(import);
                Assert.That(imported!.Ok, Is.True, imported.Message);
                Assert.That(imported.Name, Is.EqualTo("Mine (2)"));
                MachineConfig config = new MachineSetupStore(RetroCorePaths.GetRoot()).ReadSetup(key, "Mine (2)")!;
                Assert.That(config.Storage!.Disks![0].Path, Is.EqualTo(Path.Combine(home, "Media", "big.img")), "the identical image is used as it is");
                Assert.That(Directory.GetFiles(Path.Combine(home, "Media")), Has.Length.EqualTo(1));
                Assert.That(((ViewModels.MainWindowViewModel)window.DataContext!).StatusText, Does.StartWith("Imported the setup 'Mine (2)'"));
            });
        }

        /// <summary>
        /// A whole-machine backup restored over the machine that is there asks Replace or Cancel in
        /// the shared question window: Cancel changes nothing; Replace puts the backup in place and
        /// keeps the old folder as a copy.
        /// </summary>
        [AvaloniaTest]
        public void BackupImport_OverAMachineThatIsThere_AsksReplaceOrCancel()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreArchiveUi");
            Run(window =>
            {
                MachineCatalogueEntry entry = AnyMachine(window);
                string source = Path.Combine(RetroCorePaths.GetMachinesRoot(), entry.FolderName);
                Directory.CreateDirectory(Path.Combine(source, "ROMs"));
                File.WriteAllText(Path.Combine(source, "ROMs", "a.rom"), "as exported");
                string file = Path.Combine(temp.Path, "backup" + MachineArchive.Extension);
                Assert.That(Wait(window.ExportMachineToAsync(entry.Id, file))!.Ok, Is.True);
                File.WriteAllText(Path.Combine(source, "ROMs", "a.rom"), "changed since");

                // Cancel: nothing changes.
                Task<MachineArchiveResult?> first = window.ImportMachineFromAsync(file);
                WaitForDialog();
                Assert.That(((IShellWindow)window).OpenDialogs()[0], Does.Contain("Replace the machine that is there").And.Contain("[Replace]").And.Contain("[Cancel]"));
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press Cancel"), Is.True);
                Assert.That(Wait(first)!.Ok, Is.False);
                Assert.That(File.ReadAllText(Path.Combine(source, "ROMs", "a.rom")), Is.EqualTo("changed since"));
                Assert.That(Directory.GetDirectories(RetroCorePaths.GetMachinesRoot(), entry.FolderName + "*"), Has.Length.EqualTo(1), "no (2) folder");

                // Replace: the backup is in place, the old folder is kept.
                Task<MachineArchiveResult?> second = window.ImportMachineFromAsync(file);
                WaitForDialog();
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press Replace"), Is.True);
                MachineArchiveResult? replaced = Wait(second);
                Assert.That(replaced!.Ok, Is.True, replaced.Message);
                Assert.That(File.ReadAllText(Path.Combine(source, "ROMs", "a.rom")), Is.EqualTo("as exported"));
                string[] old = Directory.GetDirectories(RetroCorePaths.GetMachinesRoot(), entry.FolderName + " (old copy *");
                Assert.That(old, Has.Length.EqualTo(1));
                Assert.That(File.ReadAllText(Path.Combine(old[0], "ROMs", "a.rom")), Is.EqualTo("changed since"));
            });
        }

        /// <summary>
        /// Export setup with "All machines": one file per setup in a new dated folder in Exports. Then
        /// those files imported together through the list window: every row checked, a dropdown on the
        /// rows whose name is taken; one row set to Overwrite, one unchecked; Import does exactly that.
        /// Cancel in the list imports nothing.
        /// </summary>
        [AvaloniaTest]
        public void ExportAll_ThenImportSeveral_ThroughTheListWindow()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreArchiveUi");
            Run(window =>
            {
                MachineCatalogueEntry entry = AnyMachine(window);
                MachineConfigKey key = MachineStartSettings.KeyFor(entry);
                string home = Path.Combine(RetroCorePaths.GetMachinesRoot(), key.FolderName);
                string[] names = { "One", "Two", "Three" };
                for (int i = 0; i < names.Length; i++)
                {
                    string setup = Path.Combine(home, "Setups", key.MachineId, names[i]);
                    Directory.CreateDirectory(setup);
                    File.WriteAllText(Path.Combine(setup, "setup.json"), "{\"Name\":\"" + names[i] + "\",\"Model\":\"" + key.MachineId + "\",\"Description\":\"first\"}");
                }

                MachineArchiveResult? all = Wait(window.ExportAllAsync());
                Assert.That(all!.Ok, Is.True, all.Message);
                Assert.That(Path.GetDirectoryName(all.Path), Is.EqualTo(RetroCorePaths.GetExportsRoot()));
                Assert.That(Path.GetFileName(all.Path), Does.StartWith(MachineArchive.AllMachinesFolderPrefix));
                string[] files = Directory.GetFiles(all.Path!);
                Array.Sort(files, StringComparer.Ordinal);
                Assert.That(files, Has.Length.EqualTo(3), "one file per setup");
                Assert.That(Path.GetFileName(files[0]), Is.EqualTo(key.MachineId + " - One" + MachineArchive.SetupExtension));

                // Cancel in the list: nothing.
                MachineSetupStore store = new MachineSetupStore(RetroCorePaths.GetRoot());
                int before = store.List(key).Count;
                Task<MachineArchiveBatchResult?> cancelled = window.ImportManyAsync(files);
                MachineArchiveImportListWindow list = WaitForList(window);
                list.PressCancel();
                Assert.That(Wait(cancelled), Is.Null);
                Assert.That(store.List(key).Count, Is.EqualTo(before));

                // One (New name, the default), Three (Overwrite), Two unchecked.
                Task<MachineArchiveBatchResult?> import = window.ImportManyAsync(files);
                list = WaitForList(window);
                Assert.That(list.Items.Count, Is.EqualTo(3));
                for (int i = 0; i < list.Items.Count; i++)
                {
                    Assert.That(list.Items[i].Include, Is.True, "checked to start with");
                    Assert.That(list.Items[i].NameTaken, Is.True);
                }
                Assert.That(list.SetOverwrite(1, true), Is.True, "Three has a dropdown");
                list.SetIncluded(2, false);
                Assert.That(list.Items[1].Choice, Is.EqualTo(MachineArchiveNameChoice.Replace));
                Assert.That(list.Items[2].Include, Is.False);
                list.PressImport();
                MachineArchiveBatchResult? done = Wait(import);
                Assert.That(done!.Ok, Is.True, done.Message);
                Assert.That(done.Imported, Is.EqualTo(2));
                Assert.That(store.ReadSetup(key, "One (2)"), Is.Not.Null, "new name");
                Assert.That(store.ReadSetup(key, "Two (2)"), Is.Null, "unchecked");
                bool copy = false;
                List<MachineSetupInfo> setups = store.List(key);
                for (int i = 0; i < setups.Count; i++) copy |= setups[i].Name.StartsWith("Three (old copy ", StringComparison.Ordinal);
                Assert.That(copy, Is.True, "overwrite keeps the old one as a dated copy");
                Assert.That(((ViewModels.MainWindowViewModel)window.DataContext!).StatusText, Does.StartWith("Imported 2 of 2"));
            });
        }

        /// <summary>A damaged file is refused with the shared error window, which names what is wrong.</summary>
        [AvaloniaTest]
        public void DamagedImport_ShowsAnErrorAndImportsNothing()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreArchiveUi");
            Run(window =>
            {
                string bad = Path.Combine(temp.Path, "bad" + MachineArchive.Extension);
                File.WriteAllText(bad, "not a machine");
                string machines = RetroCorePaths.GetMachinesRoot();
                int before = Directory.Exists(machines) ? Directory.GetFileSystemEntries(machines).Length : 0;

                Task<MachineArchiveResult?> import = window.ImportMachineFromAsync(bad);
                DateTime end = DateTime.UtcNow.AddSeconds(20);
                while (Dialogs.Open.Count == 0 && DateTime.UtcNow < end) Pump();
                IReadOnlyList<string> open = ((IShellWindow)window).OpenDialogs();
                Assert.That(open.Count, Is.EqualTo(1));
                Assert.That(open[0], Does.Contain("Import failed").And.Contain("[Close]"));
                Assert.That(window.HostForTests.RunCommand("ui.dialog.press Close"), Is.True);
                MachineArchiveResult? result = Wait(import);
                Assert.That(result!.Ok, Is.False);
                Assert.That(result.Message, Does.Contain("is not a RetroCore machine or setup file"));
                Assert.That(Directory.Exists(machines) ? Directory.GetFileSystemEntries(machines).Length : 0, Is.EqualTo(before));
            });
        }

        /// <summary>
        /// The description part folds to one line with its arrow, its upper edge drags its height,
        /// and both are saved and come back for the next machine chosen.
        /// </summary>
        [AvaloniaTest]
        public void Description_Folds_AndRemembersItsHeight()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreArchiveUi");
            Run(window =>
            {
                MachineCatalogueEntry entry = AnyMachine(window);
                Assert.That(window.HostForTests.RunCommand("ui.machines.select " + entry.Id), Is.True);
                Pump(100);
                // The fold and the edge are RetroFrame's SideMenu; RetroCore gives the pieces and saves.
                SideMenu menu = window.FindControl<SideMenu>("SidePanelMachines")!;
                Control part = (Control)menu.Description!;
                ScrollViewer details = Find<ScrollViewer>(menu, "SideMenuDescriptionDetails");
                Assert.That(details.IsEffectivelyVisible, Is.True, "open at first");
                string field = string.IsNullOrWhiteSpace(entry.Vendor) ? entry.Family : entry.Vendor;
                Assert.That(HasText(part, field), Is.True, "the details show the machine's fields");

                // Drag the upper edge 20 up from 60: the details get higher, and that is saved.
                Thumb edge = Find<Thumb>(menu, "SideMenuDescriptionEdge");
                menu.DescriptionHeight = 60;
                Pump(20);
                edge.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragDeltaEvent, Vector = new global::Avalonia.Vector(0, -20) });
                edge.RaiseEvent(new VectorEventArgs { RoutedEvent = Thumb.DragCompletedEvent, Vector = new global::Avalonia.Vector(0, -20) });
                Assert.That(menu.DescriptionHeight, Is.EqualTo(80));
                Assert.That(new RetroCoreConfigService(temp.Path).Global.Window!.MachineDescriptionHeight, Is.EqualTo(80));

                // Fold: one line is left, and that is saved.
                Button fold = Find<Button>(menu, "SideMenuDescriptionFold");
                fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(20);
                Assert.That(details.IsEffectivelyVisible, Is.False);
                Assert.That(Find<TextBlock>(menu, "MachineDescriptionName").IsEffectivelyVisible, Is.True, "the name stays");
                Assert.That(Find<Button>(menu, "StartMachineButton").IsEffectivelyVisible, Is.True, "Start stays");
                Assert.That(new RetroCoreConfigService(temp.Path).Global.Window!.MachineDescriptionFolded, Is.True);

                // Choose the machine again: the description is built anew and stays folded, with the height kept.
                Assert.That(window.HostForTests.RunCommand("ui.machines.select " + entry.Id), Is.True);
                Pump(100);
                Control again = (Control)menu.Description!;
                Assert.That(ReferenceEquals(again, part), Is.False, "built anew");
                Assert.That(details.IsEffectivelyVisible, Is.False);
                Assert.That(menu.DescriptionHeight, Is.EqualTo(80));

                fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(20);
                Assert.That(details.IsEffectivelyVisible, Is.True);
                Assert.That(details.Bounds.Height, Is.EqualTo(80).Within(0.5));
                Assert.That(new RetroCoreConfigService(temp.Path).Global.Window!.MachineDescriptionFolded, Is.False);
            });
        }

        /// <summary>A machine of the catalogue that has a folder of its own.</summary>
        private static MachineCatalogueEntry AnyMachine(MainWindow window)
        {
            IReadOnlyList<MachineCatalogueEntry> entries = window.HostForTests.Catalogue.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(entries[i].FolderName)) return entries[i];
            }
            throw new AssertionException("no machine in the catalogue has a folder");
        }

        private static MachineArchiveImportListWindow WaitForList(MainWindow window)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(20);
            while (window.ImportListWindowForTests == null && DateTime.UtcNow < end) Pump();
            Assert.That(window.ImportListWindowForTests, Is.Not.Null, "the list window is open");
            Pump(50);
            return window.ImportListWindowForTests!;
        }

        private static void WaitForDialog()
        {
            DateTime end = DateTime.UtcNow.AddSeconds(20);
            while (Dialogs.Open.Count == 0 && DateTime.UtcNow < end) Pump();
            Assert.That(Dialogs.Open.Count, Is.EqualTo(1), "the question window is open");
        }

        private static T Wait<T>(Task<T> task)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(60);
            while (!task.IsCompleted && DateTime.UtcNow < end) Pump();
            Assert.That(task.IsCompleted, Is.True, "the work ended");
            return task.Result;
        }

        private static void Run(WindowTest test)
        {
            MainWindow window = new MainWindow((string?)null);
            try
            {
                window.Show();
                Pump(200);
                test(window);
            }
            finally
            {
                window.Close();
                Pump(100);
            }
        }

        private static T Find<T>(Control root, string name)
            where T : Control
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(root, found);
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is T match && match.Name == name) return match;
            }
            throw new AssertionException("no " + typeof(T).Name + " named " + name);
        }

        /// <summary>True when a text under the control holds the words.</summary>
        private static bool HasText(Control root, string words)
        {
            List<Control> found = new List<Control>();
            LogicalTreeSearch.Collect(root, found);
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i] is TextBlock t && t.Text != null && t.Text.Contains(words, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static void Pump(int milliseconds = 20)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            do
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
            while (DateTime.UtcNow < end);
        }
    }
}
