//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun2;
using RetroCore.Machines.Sun3;
using RetroCore.Machines.Sun4c;
using RetroCore.Machines.Sun4m;
using RetroCore.Media.Catalogue;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// A SCSI target takes a hard disk, a tape or a CD-ROM. The media picker opened from its row lists the
    /// folder of the kind chosen on the row, and the folders of all kinds when the row says "Auto".
    /// </summary>
    /// <remarks>
    /// Before 2026-12-28 the picker listed the hard disk folder whatever the row said, so a CD-ROM image had
    /// to be browsed to by hand. The RetroCore root is a temporary folder, so the user's own media folders
    /// are never read or written.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class StorageWindowTypedTargetTests
    {
        private const string RootPrefix = "RetroCoreStorageWindowTypedTargetTests";

        private static readonly Type[] MachinesWithTypedTargets =
        {
            typeof(Sun2Machine), typeof(Sun3Machine), typeof(Sun4cMachine), typeof(Sun4mLxMachine), typeof(Sun4mSs5Machine),
        };

        /// <summary>
        /// Each kind on the row lists its own folder, "Auto" lists them all, on every kind of Sun.
        /// </summary>
        [AvaloniaTest]
        public void Mount_ListsTheFolderOfTheChosenKind_AndAllFoldersOnAuto()
        {
            for (int m = 0; m < MachinesWithTypedTargets.Length; m++)
            {
                Type type = MachinesWithTypedTargets[m];
                using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
                MachineBase machine = (MachineBase)Activator.CreateInstance(type)!;
                StorageSlotDescriptor slot = TypedSlot(machine);
                StorageDeviceType[] kinds = slot.DeviceTypes!;
                string[] images = new string[kinds.Length];
                for (int k = 0; k < kinds.Length; k++)
                {
                    images[k] = NewImage(RetroCorePaths.GetDeclaredMediaPath(type, kinds[k].MediaCategory), kinds[k].Id + kinds[k].FileExtensions[0]);
                }

                StorageWindow window = Show(machine);
                try
                {
                    for (int choice = 0; choice <= kinds.Length; choice++)
                    {
                        MediaPickerWindow picker = OpenPicker(window, choice);
                        List<string> listed = PathsOf(picker);
                        string row = type.Name + ", " + (choice == 0 ? "Auto" : kinds[choice - 1].DisplayName);
                        Assert.That(listed, Is.EquivalentTo(choice == 0 ? images : new[] { images[choice - 1] }), row);
                        Assert.That(picker.LocalRows.Count, Is.EqualTo(listed.Count), row + ": every listed file fits the target");
                        Assert.That(picker.StartFolder(), Is.EqualTo(choice == 0
                            ? RetroCorePaths.GetMachineMediaRoot(type)
                            : Path.GetDirectoryName(images[choice - 1])), row + ": Browse… starts there");
                        picker.Close();
                        PumpFor(30);
                    }
                }
                finally
                {
                    window.Close();
                    (machine as IDisposable)?.Dispose();
                    PumpFor(30);
                }
            }
        }

        /// <summary>
        /// A downloaded CD-ROM image picked on "Auto" is mounted as a CD-ROM from where it is: it is not
        /// copied to the hard disk folder, where the machine would refuse it as a CD-ROM.
        /// </summary>
        [AvaloniaTest]
        public void Mount_ADownloadedCdRomOnAuto_IsNotCopiedToTheHardDiskFolder()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            Sun3Machine machine = new Sun3Machine();
            StorageSlotDescriptor slot = TypedSlot(machine);
            StorageWindow window = Show(machine);
            try
            {
                MediaPickerWindow picker = OpenPicker(window, 0);
                string image = NewImage(picker.Service.DownloadsRoot, "sunos.iso");
                picker.Close();
                PumpFor(30);

                picker = OpenPicker(window, 0);
                Assert.That(PathsOf(picker), Is.EqualTo(new[] { image }));
                List<DataGrid> grids = new List<DataGrid>();
                LogicalTreeSearch.Collect(picker, grids);
                grids[0].SelectedIndex = 0;
                PumpFor(50);
                Click(LogicalTreeSearch.ButtonsCaptioned(picker, "OK")[0]);
                PumpFor(150);

                MountedMediaInfo? mounted = machine.GetMountInfo(slot.SlotId, 0);
                Assert.That(mounted, Is.Not.Null, "the CD-ROM is mounted");
                Assert.That(mounted!.Value.DeviceType, Is.EqualTo("cdrom"));
                string disks = RetroCorePaths.GetDeclaredMediaPath(typeof(Sun3Machine), MachineMediaType.HardDisks);
                Assert.That(File.Exists(Path.Combine(disks, "sunos.iso")), Is.False, "no copy in the hard disk folder");
            }
            finally
            {
                window.Close();
                machine.Unmount(slot.SlotId, 0);
                PumpFor(30);
            }
        }

        // The machine's slot whose units are SCSI targets of a chosen kind.
        private static StorageSlotDescriptor TypedSlot(MachineBase machine)
        {
            IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].HasDeviceTypes) return slots[i];
            }
            throw new AssertionException(machine.GetType().Name + " has no slot with device kinds");
        }

        private static string NewImage(string folder, string name)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, name);
            File.WriteAllBytes(path, new byte[64 * 1024]);
            return path;
        }

        private static StorageWindow Show(MachineBase machine)
        {
            StorageWindow window = new StorageWindow(machine);
            window.Show();
            window.Measure(new Size(1100, 700));
            window.Arrange(new Rect(0, 0, 1100, 700));
            PumpFor(100);
            return window;
        }

        // Chooses a kind on the first target's row (0 is "Auto") and presses its Mount button.
        private static MediaPickerWindow OpenPicker(StorageWindow window, int choice)
        {
            List<Button> mounts = LogicalTreeSearch.ButtonsCaptioned(window, "Mount…");
            Button? mount = null;
            for (int i = 0; i < mounts.Count && mount == null; i++)
            {
                if (mounts[i].DataContext is StorageSlotDescriptor slot && slot.HasDeviceTypes) mount = mounts[i];
            }
            Assert.That(mount, Is.Not.Null, "a SCSI target has a Mount button");

            List<ComboBox> boxes = new List<ComboBox>();
            LogicalTreeSearch.Collect(window, boxes);
            ComboBox? kinds = null;
            for (int i = 0; i < boxes.Count && kinds == null; i++)
            {
                if (boxes[i].Items.Count > 0 && boxes[i].Items[0] is string first && first.StartsWith("Auto", StringComparison.Ordinal)) kinds = boxes[i];
            }
            Assert.That(kinds, Is.Not.Null, "a SCSI target has a box for the kind of device");
            kinds!.SelectedIndex = choice;
            PumpFor(30);

            Click(mount!);
            PumpFor(100);
            MediaPickerWindow? picker = window.OwnedWindows.Count == 1 ? window.OwnedWindows[0] as MediaPickerWindow : null;
            Assert.That(picker, Is.Not.Null, "Mount opens the media picker");
            return picker!;
        }

        private static List<string> PathsOf(MediaPickerWindow picker)
        {
            List<string> paths = new List<string>();
            for (int i = 0; i < picker.LocalFiles.Count; i++)
            {
                paths.Add(picker.LocalFiles[i].Path);
            }
            return paths;
        }

        private static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }
    }
}
