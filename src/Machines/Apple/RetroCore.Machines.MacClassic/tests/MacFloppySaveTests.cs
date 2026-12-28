//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Saves something on a System floppy with the Finder, switches the machine off, and starts a new
    /// one from the same file. Pictures of both are written to the test's work folder, to be looked at.
    /// </summary>
    [TestFixture]
    [Explicit("Starts System software from a floppy twice and saves pictures; needs the ROMs and the System disks.")]
    public class MacFloppySaveTests
    {
        /// <summary>
        /// Makes a new folder and a copy of a file or folder on the System disk; both are there after a new start.
        /// </summary>
        /// <param name="model">The Macintosh.</param>
        /// <param name="mode">The floppy path.</param>
        /// <param name="disk">The System disk. A copy is used.</param>
        /// <param name="iconX">Column of the icon to copy, in the disk's window.</param>
        /// <param name="iconY">Row of that icon.</param>
        [TestCase("128", MacFloppyMode.EmulatedChip, "System 1.1g (400K).img", 62, 88)]
        [TestCase("512", MacFloppyMode.EmulatedChip, "System 1.1g (400K).img", 62, 88)]
        [TestCase("Plus", MacFloppyMode.EmulatedChip, "SystemTools.img", 238, 95)]
        [TestCase("Plus", MacFloppyMode.PatchedRom, "SystemTools.img", 238, 95)]
        [TestCase("SE", MacFloppyMode.EmulatedChip, "SystemTools.img", 238, 95)]
        [TestCase("SE", MacFloppyMode.PatchedRom, "SystemTools.img", 238, 95)]
        [TestCase("Plus", MacFloppyMode.EmulatedChip, "System 6.0.7 System Tools.img", 177, 155)]
        [TestCase("Plus", MacFloppyMode.PatchedRom, "System 6.0.7 System Tools.img", 177, 155)]
        [TestCase("SE", MacFloppyMode.PatchedRom, "System 6.0.7 System Tools.img", 177, 155)]
        [Timeout(3_600_000)]
        public void SaveInTheFinder_IsThereAfterANewStart(string model, MacFloppyMode mode, string disk, int iconX, int iconY)
        {
            string source = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), disk);
            if (!File.Exists(source)) Assert.Ignore("No " + disk + " among the Macintosh disks.");
            string name = $"mac-save-{model}-{mode}-{disk.Substring(6, 4).Trim()}";
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, name + ".img");
            File.Copy(source, path, overwrite: true);
            int before = CountCopies(path);

            MacClassicMachine machine = Start(model, mode, path);
            Picture(machine, name + "-1-started");
            DoubleClick(machine, 480, 40);          // the start-up disk's icon
            Picture(machine, name + "-2-window");
            Command(machine, HostKey.N);            // File menu, New Folder; System 1.1 has no such key
            Picture(machine, name + "-3-folder");
            Click(machine, iconX, iconY);
            Command(machine, HostKey.D);            // File menu, Duplicate
            Run(machine, 100);
            Picture(machine, name + "-4-copied");
            Assert.That(machine.Storage.Unmount("floppy", 0), Is.True);

            Assert.That(CountCopies(path), Is.GreaterThan(before), "the copy is in the file");

            machine = Start(model, mode, path);
            DoubleClick(machine, 480, 40);
            Run(machine, 20);
            Picture(machine, name + "-5-started-again");
        }

        /// <summary>
        /// Two disks and one drive: a new disk is initialized and named, and a folder is copied to it from
        /// the start-up disk while the Finder asks for one disk and then the other.
        /// </summary>
        /// <param name="model">The Macintosh.</param>
        /// <param name="mode">The floppy path.</param>
        [TestCase("Plus", MacFloppyMode.EmulatedChip)]
        [TestCase("Plus", MacFloppyMode.PatchedRom)]
        [TestCase("SE", MacFloppyMode.EmulatedChip)]
        [TestCase("SE", MacFloppyMode.PatchedRom)]
        [Timeout(3_600_000)]
        public void CopyToANewDisk_WithOneDrive_AsksForTheDisksInTurn(string model, MacFloppyMode mode)
        {
            string source = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), "SystemTools.img");
            if (!File.Exists(source)) Assert.Ignore("No SystemTools.img among the Macintosh disks.");
            string name = $"mac-swap-{model}-{mode}";
            string system = Path.Combine(TestContext.CurrentContext.WorkDirectory, name + "-system.img");
            string work = Path.Combine(TestContext.CurrentContext.WorkDirectory, name + "-work.img");
            File.Copy(source, system, overwrite: true);
            File.WriteAllBytes(work, new byte[800 * 1024]);

            MacClassicMachine machine = Start(model, mode, system);
            DoubleClick(machine, 472, 40);
            Click(machine, 472, 40);
            Command(machine, HostKey.E);            // File menu, Eject
            Assert.That(machine.Storage.IsMounted("floppy", 0), Is.False, "the start-up disk came out");
            Assert.That(machine.Storage.MountFile("floppy", 0, work, readOnly: false), Is.True);
            Run(machine, 30);
            Picture(machine, name + "-1-new-disk");
            Click(machine, 345, 150);               // Two-Sided
            Run(machine, 150);
            Type(machine, HostKey.W, HostKey.O, HostKey.R, HostKey.K, HostKey.Return);
            int swaps = RunAndSwap(machine, 80, system, work, name + "-2-asked");
            Drag(machine, 238, 95, 472, 105);       // the Utilities Folder onto the new disk
            swaps += RunAndSwap(machine, 600, system, work, name + "-2-asked");
            Picture(machine, name + "-3-copied");
            machine.Storage.Unmount("floppy", 0);

            Assert.That(swaps, Is.GreaterThanOrEqualTo(2), "the start-up disk and the new one were asked for");
            byte[] written = File.ReadAllBytes(work);
            Assert.That(written.AsSpan().IndexOf("Utilities Folder"u8), Is.GreaterThan(0), "the folder is on the new disk");
            Assert.That(written.AsSpan().IndexOf("Font/DA Mover"u8), Is.GreaterThan(0), "and what is in it");
        }

        /// <summary>
        /// The Finder's Erase Disk makes an empty volume of a disk with files: two-sided an HFS volume of
        /// 800K, one-sided one of the older kind with 400K.
        /// </summary>
        /// <param name="model">The Macintosh.</param>
        /// <param name="mode">The floppy path.</param>
        /// <param name="twoSided">Which button of the Finder's box is clicked.</param>
        [TestCase("Plus", MacFloppyMode.EmulatedChip, true)]
        [TestCase("Plus", MacFloppyMode.PatchedRom, true)]
        [TestCase("Plus", MacFloppyMode.PatchedRom, false)]
        [TestCase("SE", MacFloppyMode.PatchedRom, true)]
        [TestCase("SE", MacFloppyMode.PatchedRom, false)]
        [Timeout(3_600_000)]
        public void EraseDisk_LeavesAnEmptyVolume(string model, MacFloppyMode mode, bool twoSided)
        {
            string name = $"mac-erase-{model}-{mode}-{(twoSided ? 2 : 1)}";
            (string system, string second) = TwoCopies(name);

            MacClassicMachine machine = Start(model, mode, system);
            Assert.That(machine.Storage.MountFile("floppy", 1, second, readOnly: false), Is.True);
            Run(machine, 60);
            Click(machine, 472, 105);
            Menu(machine, 184, 57);                 // Special menu, Erase Disk
            Picture(machine, name + "-1-asked");
            Click(machine, twoSided ? 345 : 255, 150);
            Run(machine, 300);
            DoubleClick(machine, 472, 105);
            Run(machine, 30);
            Picture(machine, name + "-2-erased");
            machine.Storage.Unmount("floppy", 1);

            // The volume information is in the third block (Inside Macintosh IV, "Data Organization on Volumes", to IV-166).
            byte[] disk = File.ReadAllBytes(second);
            int kind = (disk[1024] << 8) | disk[1025];
            Assert.That(kind, Is.EqualTo(twoSided ? 0x4244 : 0xD2D7), "the kind of volume");
            int nameAt = 1024 + 36;
            Assert.That(System.Text.Encoding.ASCII.GetString(disk, nameAt + 1, disk[nameAt]), Is.EqualTo("System Tools"), "it keeps its name");
            // HFS: drFilCnt at 84, all files of the volume. The older kind: drNmFls at 12.
            int files = twoSided ? (disk[1024 + 86] << 8) | disk[1024 + 87] : (disk[1024 + 12] << 8) | disk[1024 + 13];
            Assert.That(files, Is.LessThanOrEqualTo(1), "nothing but the Finder's own Desktop file");
        }

        /// <summary>
        /// A write-protected disk opens in the Finder, and nothing the Finder is asked to do changes it.
        /// </summary>
        /// <param name="model">The Macintosh.</param>
        /// <param name="mode">The floppy path.</param>
        [TestCase("Plus", MacFloppyMode.EmulatedChip)]
        [TestCase("Plus", MacFloppyMode.PatchedRom)]
        [TestCase("SE", MacFloppyMode.EmulatedChip)]
        [TestCase("SE", MacFloppyMode.PatchedRom)]
        [Timeout(3_600_000)]
        public void WriteProtectedDisk_IsReadAndNotChanged(string model, MacFloppyMode mode)
        {
            string name = $"mac-locked-{model}-{mode}";
            (string system, string second) = TwoCopies(name);
            byte[] before = File.ReadAllBytes(second);

            MacClassicMachine machine = Start(model, mode, system);
            Assert.That(machine.Storage.MountFile("floppy", 1, second, readOnly: true), Is.True);
            Run(machine, 60);
            DoubleClick(machine, 472, 105);
            Command(machine, HostKey.N);
            Picture(machine, name + "-1-window");
            // The padlock at the left of the window's second line.
            Assert.That(BlackDots(machine, 15, 48, 9, 13), Is.GreaterThan(20), "the Finder shows the padlock");
            Click(machine, 110, 95);                // the System Folder
            Command(machine, HostKey.D);
            Picture(machine, name + "-2-duplicate");
            Assert.That(machine.Storage.IsMounted("floppy", 1), Is.True);
            machine.Storage.Unmount("floppy", 1);

            Assert.That(File.ReadAllBytes(second).AsSpan().SequenceEqual(before), Is.True, "the file is as it was");
        }

        private static (string System, string Second) TwoCopies(string name)
        {
            string source = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), "SystemTools.img");
            if (!File.Exists(source)) Assert.Ignore("No SystemTools.img among the Macintosh disks.");
            string system = Path.Combine(TestContext.CurrentContext.WorkDirectory, name + "-system.img");
            string second = Path.Combine(TestContext.CurrentContext.WorkDirectory, name + "-second.img");
            File.Copy(source, system, overwrite: true);
            File.Copy(source, second, overwrite: true);
            return (system, second);
        }

        private static int BlackDots(MacClassicMachine machine, int left, int top, int width, int height)
        {
            uint[] screen = machine.Video.GetDisplayBuffer()!;
            int black = 0;
            for (int y = top; y < top + height; y++)
            {
                for (int x = left; x < left + width; x++)
                {
                    if ((screen[y * 512 + x] & 0xFF) < 128) black++;
                }
            }
            return black;
        }

        // Pulls a menu down and lets the button go at one of its lines.
        private static void Menu(MacClassicMachine machine, int x, int y)
        {
            IAbsolutePointerMachine pointer = machine;
            pointer.MovePointerAbsolute(x, 9, false, false);
            machine.Run(100_000);
            pointer.MovePointerAbsolute(x, 9, true, false);
            machine.Run(400_000);
            pointer.MovePointerAbsolute(x, y, true, false);
            machine.Run(400_000);
            pointer.MovePointerAbsolute(x, y, false, false);
            Run(machine, 20);
        }

        /// <summary>
        /// The Disk Tools floppy that came with System 7.0 (it has System 6.0.7 with Finder 6.1.7 on it)
        /// starts, and a new folder is saved on it.
        /// </summary>
        /// <param name="model">The Macintosh.</param>
        /// <param name="mode">The floppy path.</param>
        [TestCase("Plus", MacFloppyMode.EmulatedChip)]
        [TestCase("Plus", MacFloppyMode.PatchedRom)]
        [TestCase("SE", MacFloppyMode.EmulatedChip)]
        [TestCase("SE", MacFloppyMode.PatchedRom)]
        [Timeout(3_600_000)]
        public void DiskToolsOfSystem70_StartsAndSavesANewFolder(string model, MacFloppyMode mode)
        {
            string source = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), "System 7.0 Disk Tools.img");
            if (!File.Exists(source)) Assert.Ignore("No System 7.0 Disk Tools.img among the Macintosh disks.");
            string name = $"mac-disktools7-{model}-{mode}";
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, name + ".img");
            File.Copy(source, path, overwrite: true);
            int before = Count(path, "Empty Folder"u8);     // the Finder's own file on the disk has the words too

            MacClassicMachine machine = Start(model, mode, path);
            Run(machine, 250);
            Picture(machine, name + "-1-started");
            DoubleClick(machine, 472, 40);
            Run(machine, 60);
            Command(machine, HostKey.N);
            Run(machine, 60);
            Picture(machine, name + "-2-folder");
            Assert.That(machine.Storage.Unmount("floppy", 0), Is.True);

            Assert.That(Count(path, "Empty Folder"u8), Is.GreaterThan(before), "the folder is in the file");
        }

        /// <summary>
        /// System 7.0 itself starts from its first installation floppy and shows the Installer.
        /// </summary>
        /// <param name="model">The Macintosh.</param>
        /// <param name="mode">The floppy path.</param>
        [TestCase("Plus", MacFloppyMode.EmulatedChip)]
        [TestCase("Plus", MacFloppyMode.PatchedRom)]
        [TestCase("SE", MacFloppyMode.EmulatedChip)]
        [TestCase("SE", MacFloppyMode.PatchedRom)]
        [Timeout(3_600_000)]
        public void System70_StartsTheInstaller(string model, MacFloppyMode mode)
        {
            const uint SysVersion = 0x15A;
            string source = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), "System 7.0 Install 1.img");
            if (!File.Exists(source)) Assert.Ignore("No System 7.0 Install 1.img among the Macintosh disks.");
            string name = $"mac-install7-{model}-{mode}";
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, name + ".img");
            File.Copy(source, path, overwrite: true);

            MacClassicMachine machine = Start(model, mode, path);
            Run(machine, 400);
            Picture(machine, name + "-1-started");
            Assert.That((machine.Bus.ReadMemory(SysVersion) << 8) | machine.Bus.ReadMemory(SysVersion + 1), Is.EqualTo(0x0700), "the System's version");
            Assert.That(BlackDots(machine, 60, 285, 280, 25), Is.Zero, "the Installer's white box is there, not the grey desktop");
            Click(machine, 412, 297);               // OK
            Run(machine, 150);
            Picture(machine, name + "-2-after-ok");
        }

        // Runs, and each time the Finder has put a disk out, puts the other one in.
        private static int RunAndSwap(MacClassicMachine machine, int millions, string first, string second, string picture)
        {
            int swaps = 0;
            for (int i = 0; i < millions; i++)
            {
                Run(machine, 1);
                if (machine.Storage.IsMounted("floppy", 0)) continue;
                Run(machine, 3);
                if (swaps == 0) Picture(machine, picture);
                Assert.That(machine.Storage.MountFile("floppy", 0, swaps % 2 == 0 ? first : second, readOnly: false), Is.True);
                swaps++;
            }
            return swaps;
        }

        private static void Type(MacClassicMachine machine, params HostKey[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                machine.KeyDown(keys[i]);
                machine.Run(60_000);
                machine.KeyUp(keys[i]);
                machine.Run(100_000);
            }
        }

        private static void Drag(MacClassicMachine machine, int x, int y, int toX, int toY)
        {
            IAbsolutePointerMachine pointer = machine;
            pointer.MovePointerAbsolute(x, y, false, false);
            machine.Run(100_000);
            pointer.MovePointerAbsolute(x, y, true, false);
            machine.Run(200_000);
            pointer.MovePointerAbsolute((x + toX) / 2, (y + toY) / 2, true, false);
            machine.Run(300_000);
            pointer.MovePointerAbsolute(toX, toY, true, false);
            machine.Run(500_000);
            pointer.MovePointerAbsolute(toX, toY, false, false);
        }

        // The Finder names a copy "Copy of ..."; the name is in the disk's directory. The Finder's own
        // file on the disk has the words too.
        private static int CountCopies(string path) => Count(path, "Copy of "u8);

        private static int Count(string path, ReadOnlySpan<byte> words)
        {
            ReadOnlySpan<byte> rest = File.ReadAllBytes(path);
            int count = 0;
            for (int at = rest.IndexOf(words); at >= 0; at = rest.IndexOf(words))
            {
                count++;
                rest = rest.Slice(at + 1);
            }
            return count;
        }

        private static MacClassicMachine Start(string model, MacFloppyMode mode, string path)
        {
            uint checksum = MacRomLoader.GetExpectedChecksum(model);
            if (!MacRomLoader.TryLoadRomByChecksum(RetroCorePaths.GetMachineRomsRoot("Macintosh"), checksum, out byte[] rom)) Assert.Ignore("No ROM for the " + model + ".");
            MacClassicMachine machine = new MacClassicMachine(model, mode);
            // The SE's keyboard and mouse need the ADB transceiver's firmware; the others have none.
            machine.TryLoadAdbFirmwareFromDirectory(RetroCorePaths.GetMachineHome("Macintosh"));
            Assert.That(machine.LoadRom(rom), Is.True);
            machine.Reset();
            Assert.That(machine.Storage.MountFile("floppy", 0, path, readOnly: false), Is.True);
            Run(machine, 250);
            return machine;
        }

        private static void Run(MacClassicMachine machine, int millions)
        {
            for (int i = 0; i < millions * 4; i++) machine.Run(250_000);
        }

        private static void Click(MacClassicMachine machine, int x, int y)
        {
            IAbsolutePointerMachine pointer = machine;
            Assert.That(pointer.MovePointerAbsolute(x, y, false, false), Is.True, "the System takes the pointer");
            machine.Run(100_000);
            pointer.MovePointerAbsolute(x, y, true, false);
            machine.Run(60_000);
            pointer.MovePointerAbsolute(x, y, false, false);
            machine.Run(60_000);
        }

        private static void DoubleClick(MacClassicMachine machine, int x, int y)
        {
            Click(machine, x, y);
            Click(machine, x, y);
            Run(machine, 20);
        }

        private static void Command(MacClassicMachine machine, HostKey key)
        {
            Run(machine, 2);
            // Short enough that the System does not repeat the key.
            machine.KeyDown(HostKey.LWin);
            machine.Run(100_000);
            machine.KeyDown(key);
            machine.Run(60_000);
            machine.KeyUp(key);
            machine.Run(100_000);
            machine.KeyUp(HostKey.LWin);
            Run(machine, 30);
        }

        private static void Picture(MacClassicMachine machine, string name)
        {
            MacClassicBootTests.SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), Path.Combine(TestContext.CurrentContext.WorkDirectory, name + ".bmp"));
        }
    }
}
