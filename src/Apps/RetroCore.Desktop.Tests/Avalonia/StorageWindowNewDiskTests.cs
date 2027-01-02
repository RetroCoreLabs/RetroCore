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

        /// <summary>
        /// A floppy drive that offers the same disk formatted and unformatted shows both in its "New
        /// disk" list, the formatted one first, each with its name and its size in KB.
        /// </summary>
        [AvaloniaTest]
        public void AFloppyDrive_ShowsItsKinds_FormattedFirst()
        {
            StorageWindow window = new StorageWindow(new KindsMachine());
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

                Assert.That(newDisk.Count, Is.EqualTo(1), "the floppy drive has one unit");
                MenuFlyout menu = (MenuFlyout)newDisk[0].Flyout!;
                Assert.That(menu.Items.Count, Is.EqualTo(2));
                Assert.That(((MenuItem)menu.Items[0]!).Header, Is.EqualTo("720 KB disk, formatted  (720 KB)"));
                Assert.That(((MenuItem)menu.Items[1]!).Header, Is.EqualTo("720 KB disk, unformatted  (720 KB)"));
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>
        /// Picking the formatted kind makes the file with the layout maker the window hands to the
        /// machine, and mounts it; picking the same name again is refused under the table, and the
        /// file is left alone.
        /// </summary>
        [AvaloniaTest]
        public void AFormattedDisk_IsMadeAndMounted_AndNeverOverwritten()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreNewDiskWindow", System.Guid.NewGuid().ToString("N"), "Media", "Disks");
            string path = Path.Combine(folder, "new.img");
            KindsMachine machine = new KindsMachine();
            StorageWindow window = new StorageWindow(machine);
            window.Show();
            PumpFor(100);
            try
            {
                IReadOnlyList<StorageImageSize> kinds = machine.GetImageSizes("floppy", 0);
                Assert.That(kinds[0].IsFormatted, Is.True);

                Assert.That(window.MakeNewDisk("floppy", 0, kinds[0], path), Is.True);

                byte[] bytes = File.ReadAllBytes(path);
                Assert.That(bytes.Length, Is.EqualTo(737280));
                Assert.That((bytes[510], bytes[511]), Is.EqualTo(((byte)0x55, (byte)0xAA)), "a formatted disk: the mark at the end of a PC boot sector");
                Assert.That(machine.Mounted, Is.EqualTo(new[] { path }));

                Assert.That(window.MakeNewDisk("floppy", 0, kinds[1], path), Is.True);
                PumpFor(50);
                List<TextBlock> texts = new List<TextBlock>();
                LogicalTreeSearch.Collect(window, texts);
                bool told = false;
                for (int i = 0; i < texts.Count; i++)
                {
                    told |= (texts[i].Text ?? string.Empty).Contains("never overwritten");
                }
                Assert.That(told, Is.True, "the refusal is shown in the window");
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes), "the first disk is as it was");
                Assert.That(machine.Mounted.Count, Is.EqualTo(1));

                Assert.That(window.MakeNewDisk("tape", 0, kinds[0], path), Is.False, "a drive without the button makes nothing");
            }
            finally
            {
                window.Close();
                PumpFor(50);
                Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(folder)!)!, true);
            }
        }

        /// <summary>
        /// The window on a real ZX Spectrum +3 with both drives: each drive shows the two kinds, the formatted one
        /// first, and "New disk…" makes the file and puts it in that drive. The two files are, byte for byte, the
        /// files the tests of the machine prove with the ROMs (FORMAT, SAVE and CAT of +3DOS): the SHA-256 numbers
        /// are the ones pinned in <c>ZXSpectrumPlus3NewDiskTests</c>.
        /// </summary>
        [AvaloniaTest]
        public void OnTheSpectrumPlus3_BothDrivesGetBothKinds_AndTheNewDiskGoesIn()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreNewDiskWindow", System.Guid.NewGuid().ToString("N"), "Media", "Disks");
            RetroCore.Machines.ZXSpectrum.ZXSpectrumMachine machine = new RetroCore.Machines.ZXSpectrum.ZXSpectrumMachine("+3");
            machine.SetSecondDrive(true);
            StorageWindow window = new StorageWindow(machine);
            window.Show();
            window.Measure(new Size(1000, 640));
            window.Arrange(new Rect(0, 0, 1000, 640));
            PumpFor(200);
            try
            {
                List<Button> buttons = new List<Button>();
                LogicalTreeSearch.Collect(window, buttons);
                int newDiskButtons = 0;
                for (int i = 0; i < buttons.Count; i++)
                {
                    if (buttons[i].Content as string != "New disk…") continue;
                    newDiskButtons++;
                    MenuFlyout menu = (MenuFlyout)buttons[i].Flyout!;
                    Assert.That(menu.Items.Count, Is.EqualTo(2));
                    Assert.That(((MenuItem)menu.Items[0]!).Header, Is.EqualTo("Spectrum +3 disk, formatted  (190.25 KB)"));
                    Assert.That(((MenuItem)menu.Items[1]!).Header, Is.EqualTo("Spectrum +3 disk, unformatted  (190.25 KB)"));
                }
                Assert.That(newDiskButtons, Is.EqualTo(2), "one for drive A: and one for drive B:");

                IReadOnlyList<StorageImageSize> kinds = machine.GetImageSizes("disk", 0);
                string formatted = Path.Combine(folder, "formatted.dsk");
                string unformatted = Path.Combine(folder, "unformatted.dsk");

                Assert.That(machine.IsDiskIn(0), Is.False);
                Assert.That(window.MakeNewDisk("disk", 0, kinds[0], formatted), Is.True);
                Assert.That(machine.IsDiskIn(0), Is.True, "the new disk is in drive A:");
                Assert.That(machine.IsMounted("disk", 0), Is.True);

                Assert.That(machine.IsDiskIn(1), Is.False);
                Assert.That(window.MakeNewDisk("disk", 1, kinds[1], unformatted), Is.True);
                Assert.That(machine.IsDiskIn(1), Is.True, "the new disk is in drive B:");
                Assert.That(machine.IsMounted("disk", 1), Is.True);

                machine.EjectDisk(0);
                machine.EjectDisk(1);
                Assert.That(Sha256Of(formatted), Is.EqualTo("6F3F86F0F32E0C998550BBF8176C732A7731B5CED6E8C9B6B64EAC55FF737E3E"));
                Assert.That(Sha256Of(unformatted), Is.EqualTo("68894661ECC31425B1821CCCFC51989EE987402E7ED1B5F5CBCC57A9B2497F92"));
            }
            finally
            {
                window.Close();
                PumpFor(50);
                machine.EjectDisk(0);
                machine.EjectDisk(1);
                string root = Path.GetDirectoryName(Path.GetDirectoryName(folder)!)!;
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private static string Sha256Of(string path)
        {
            return System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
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

        // A machine with one floppy drive that offers a disk formatted and unformatted, declared
        // unformatted first, and a tape recorder that offers nothing. It keeps its slots in the
        // storage slot registry, as a real machine does.
        private sealed class KindsMachine : IStorageMountable
        {
            private readonly RetroCore.Machines.Base.StorageSlotRegistry _storage = new RetroCore.Machines.Base.StorageSlotRegistry();

            public KindsMachine()
            {
                _storage.RegisterSlot(
                    new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 1, "Floppy drive", new[] { ".img" }),
                    mountHandler: (unit, image, name, readOnly) => true,
                    mountFileHandler: (unit, path, readOnly) => { Mounted.Add(path); return true; });
                _storage.SetImageSizes("floppy", unit => new[]
                {
                    StorageImageSize.Unformatted("720k-raw", "720 KB disk, unformatted", 737280, ".img"),
                    StorageImageSize.FromLayout("720k", "720 KB disk, formatted", 737280, ".img", "pc-720k"),
                });
                _storage.RegisterSlot(
                    new StorageSlotDescriptor("tape", MachineMediaType.Tapes, 1, "Tape recorder", new[] { ".cas" }),
                    mountHandler: (unit, image, name, readOnly) => true);
            }

            public List<string> Mounted { get; } = new List<string>();

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => _storage.GetSlots();

            public IReadOnlyList<StorageImageSize> GetImageSizes(string slotId, int unit) => _storage.GetImageSizes(slotId, unit);

            public bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, out string? problem)
                => _storage.CreateImage(slotId, unit, sizeId, path, vhd, out problem);

            public bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, IStorageImageMaker? maker, out string? problem)
                => _storage.CreateImage(slotId, unit, sizeId, path, vhd, maker, out problem);

            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => _storage.Mount(slotId, unit, image, name, readOnly);

            public bool MountFile(string slotId, int unit, string path, bool readOnly) => _storage.MountFile(slotId, unit, path, readOnly);

            public bool Unmount(string slotId, int unit) => _storage.Unmount(slotId, unit);

            public bool IsMounted(string slotId, int unit) => _storage.IsMounted(slotId, unit);

            public MountedMediaInfo? GetMountInfo(string slotId, int unit) => _storage.GetMountInfo(slotId, unit);

            public int AutoMount(string mediaDirectory) => 0;
        }
    }
}
