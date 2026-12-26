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
    /// The Storage window offers a "New disk…" button on a drive that lists sizes for a new disk, and
    /// only there; the button lists each size with its geometry.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class StorageWindowNewDiskTests
    {
        /// <summary>
        /// The hard-disk drive's two units each get the button with the two sizes; the floppy drive,
        /// which offers no sizes, gets none.
        /// </summary>
        [AvaloniaTest]
        public void OnlyADriveWithSizesGetsTheButton()
        {
            StorageWindow window = new StorageWindow(new FakeDiskMachine());
            window.Show();
            window.Measure(new Size(1000, 640));
            window.Arrange(new Rect(0, 0, 1000, 640));
            PumpFor(200);
            try
            {
                List<Button> buttons = new List<Button>();
                LogicalTreeSearch.Collect(window, buttons);
                List<Button> newDisk = new List<Button>();
                for (int i = 0; i < buttons.Count; i++)
                {
                    if (buttons[i].Content as string == "New disk…") newDisk.Add(buttons[i]);
                }

                Assert.That(newDisk.Count, Is.EqualTo(2), "one per hard-disk unit, none on the floppy drive");
                MenuFlyout? menu = newDisk[0].Flyout as MenuFlyout;
                Assert.That(menu, Is.Not.Null);
                Assert.That(menu!.Items.Count, Is.EqualTo(2));
                string second = ((MenuItem)menu.Items[1]!).Header as string ?? string.Empty;
                Assert.That(second, Does.Contain("Type 17"));
                Assert.That(second, Does.Contain("977 cylinders, 5 heads, 17 sectors, 40.5 MB"));
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        private static void PumpFor(int milliseconds)
        {
            System.DateTime end = System.DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (System.DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }

        /// <summary>A machine with a floppy drive and a two-unit hard-disk drive that offers two sizes.</summary>
        private sealed class FakeDiskMachine : IStorageMountable
        {
            private readonly StorageSlotDescriptor[] _slots =
            {
                new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 1, "Floppy drive", new[] { ".img" }),
                new StorageSlotDescriptor("hdd", MachineMediaType.HardDisks, 2, "Hard-disk drive", new[] { ".img", ".vhd" }),
            };

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => _slots;

            public IReadOnlyList<StorageImageSize> GetImageSizes(string slotId, int unit)
            {
                if (slotId != "hdd") return System.Array.Empty<StorageImageSize>();
                return new[]
                {
                    new StorageImageSize("1", "Type 1, 10 MB", 306, 4, 17),
                    new StorageImageSize("17", "Type 17, 40 MB", 977, 5, 17),
                };
            }

            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => false;

            public bool MountFile(string slotId, int unit, string path, bool readOnly) => false;

            public bool Unmount(string slotId, int unit) => false;

            public bool IsMounted(string slotId, int unit) => false;

            public MountedMediaInfo? GetMountInfo(string slotId, int unit) => null;

            public int AutoMount(string mediaDirectory) => 0;
        }
    }
}
