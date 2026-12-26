//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Storage window offers a drive model picker on a SCSI target whose device types come in
    /// several drive models, follows the device type picker with it, and shows a mounted unit's
    /// model and details.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class StorageWindowDriveModelTests
    {
        /// <summary>
        /// An empty target starts on "Auto", where the model is not known yet, so its model picker
        /// is disabled and holds only the default item. Choosing the hard disk type fills it with
        /// the default item plus every model of that type; choosing a type without models empties
        /// it again.
        /// </summary>
        [AvaloniaTest]
        public void TheModelPickerFollowsTheDeviceTypePicker()
        {
            StorageWindow window = ShowWindow();
            try
            {
                List<ComboBox> boxes = new List<ComboBox>();
                LogicalTreeSearch.Collect(window, boxes);
                Assert.That(boxes.Count, Is.EqualTo(4), "Two targets, each with a device type picker and a model picker.");
                ComboBox typeBox = boxes[0];
                ComboBox modelBox = boxes[1];

                Assert.That(typeBox.SelectedIndex, Is.EqualTo(0), "An empty target starts on Auto.");
                Assert.That(modelBox.IsEnabled, Is.False);
                Assert.That(modelBox.ItemCount, Is.EqualTo(1));

                typeBox.SelectedIndex = 1;
                PumpFor(50);
                Assert.That(modelBox.IsEnabled, Is.True);
                Assert.That(modelBox.ItemCount, Is.EqualTo(3), "The default item plus the two disk models.");
                Assert.That(modelBox.SelectedIndex, Is.EqualTo(0));
                Assert.That(modelBox.SelectedItem, Is.EqualTo("Default (Model A)"));

                typeBox.SelectedIndex = 2;
                PumpFor(50);
                Assert.That(modelBox.IsEnabled, Is.False, "A tape has no drive models.");
                Assert.That(modelBox.ItemCount, Is.EqualTo(1));
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>
        /// A mounted target shows the type and model it holds, and offers a Details button for what
        /// the machine reports about it; the empty target offers none.
        /// </summary>
        [AvaloniaTest]
        public void AMountedTargetShowsItsModelAndDetails()
        {
            StorageWindow window = ShowWindow();
            try
            {
                List<ComboBox> boxes = new List<ComboBox>();
                LogicalTreeSearch.Collect(window, boxes);
                ComboBox typeBox = boxes[2];
                ComboBox modelBox = boxes[3];

                Assert.That(typeBox.SelectedIndex, Is.EqualTo(1), "The mounted target holds a hard disk.");
                Assert.That(modelBox.SelectedItem, Is.EqualTo("Model B"));
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Details…").Count, Is.EqualTo(1));
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>
        /// Pumps the dispatcher so posted UI work runs.
        /// </summary>
        /// <param name="milliseconds">
        /// How long to pump, in milliseconds.
        /// </param>
        private static void PumpFor(int milliseconds)
        {
            System.DateTime end = System.DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (System.DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }

        /// <summary>
        /// Opens the window over the fake machine and lays it out.
        /// </summary>
        /// <returns>
        /// The realised window; the caller closes it.
        /// </returns>
        private static StorageWindow ShowWindow()
        {
            StorageWindow window = new StorageWindow(new FakeScsiMachine());
            window.Show();
            window.Measure(new Size(1000, 640));
            window.Arrange(new Rect(0, 0, 1000, 640));
            PumpFor(200);
            return window;
        }

        /// <summary>
        /// A machine with one SCSI bus of two targets: a hard disk type with two drive models and a
        /// tape type with none. Target 1 holds a disk of the second model.
        /// </summary>
        private sealed class FakeScsiMachine : IStorageMountable
        {
            /// <summary>
            /// The one slot.
            /// </summary>
            private readonly StorageSlotDescriptor[] _slots;

            /// <summary>
            /// Builds the slot.
            /// </summary>
            public FakeScsiMachine()
            {
                StorageDriveModel[] models =
                {
                    new StorageDriveModel("modelA", "Model A", "the default drive"),
                    new StorageDriveModel("modelB", "Model B", "another drive"),
                };
                StorageDeviceType[] types =
                {
                    new StorageDeviceType("disk", "Hard disk", MachineMediaType.HardDisks, new[] { ".img" }, models, "modelA"),
                    new StorageDeviceType("tape", "Tape", MachineMediaType.Tapes, new[] { ".tap" }),
                };
                _slots = new[]
                {
                    new StorageSlotDescriptor("scsi0", MachineMediaType.HardDisks, 2, "test SCSI bus", new[] { ".img", ".tap" }, deviceTypes: types),
                };
            }

            /// <summary>
            /// Enumerates the slot.
            /// </summary>
            /// <returns>
            /// The slot descriptors.
            /// </returns>
            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots()
            {
                return _slots;
            }

            /// <summary>
            /// Streams are not used here.
            /// </summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <param name="image">
            /// The image stream.
            /// </param>
            /// <param name="name">
            /// The display name.
            /// </param>
            /// <param name="readOnly">
            /// Whether the mount is read-only.
            /// </param>
            /// <returns>
            /// Always <c>false</c>.
            /// </returns>
            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly)
            {
                return false;
            }

            /// <summary>
            /// File mounting is not used here.
            /// </summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <param name="path">
            /// The image path.
            /// </param>
            /// <param name="readOnly">
            /// Whether the mount is read-only.
            /// </param>
            /// <returns>
            /// Always <c>false</c>.
            /// </returns>
            public bool MountFile(string slotId, int unit, string path, bool readOnly)
            {
                return false;
            }

            /// <summary>
            /// Unmounting is not used here.
            /// </summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <returns>
            /// Always <c>false</c>.
            /// </returns>
            public bool Unmount(string slotId, int unit)
            {
                return false;
            }

            /// <summary>
            /// Only target 1 holds media.
            /// </summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <returns>
            /// Whether that target is mounted.
            /// </returns>
            public bool IsMounted(string slotId, int unit)
            {
                return slotId == "scsi0" && unit == 1;
            }

            /// <summary>
            /// Reports target 1 as a hard disk of the second model.
            /// </summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <returns>
            /// The mount info, or <c>null</c> for an empty target.
            /// </returns>
            public MountedMediaInfo? GetMountInfo(string slotId, int unit)
            {
                return IsMounted(slotId, unit)
                    ? new MountedMediaInfo(slotId, unit, "sunos.img", 1048576, false, "disk", "modelB")
                    : null;
            }

            /// <summary>
            /// Describes target 1.
            /// </summary>
            /// <param name="slotId">
            /// The slot id.
            /// </param>
            /// <param name="unit">
            /// The unit.
            /// </param>
            /// <returns>
            /// Name and value pairs for the mounted target, else <c>null</c>.
            /// </returns>
            public IReadOnlyList<KeyValuePair<string, string>>? DescribeUnit(string slotId, int unit)
            {
                return IsMounted(slotId, unit)
                    ? new[] { new KeyValuePair<string, string>("Drive model", "modelB") }
                    : null;
            }

            /// <summary>
            /// No auto-mounting in the fake.
            /// </summary>
            /// <param name="mediaDirectory">
            /// The media root, ignored.
            /// </param>
            /// <returns>
            /// Always zero.
            /// </returns>
            public int AutoMount(string mediaDirectory)
            {
                return 0;
            }
        }
    }
}
