//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.CpmZ80.Tests
{
    /// <summary>
    /// Checks where a built cpuville Z80 machine gets its programs from: the ROM lookup only. With
    /// no monitor file the ROM region is empty and the machine reports the slot missing; with no
    /// BIOS or DUMP.COM file nothing is written to RAM; with no CP/M system or loader file the
    /// boot disk is not built. There are no bytes of any of them in the code to use in their place.
    /// </summary>
    /// <remarks>
    /// Every test runs in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) with made-up bytes, so the user's own
    /// data folder is neither read nor written and no real file is needed. The made-up files are
    /// given through the override file (<c>roms.override.json</c>), because a file found by name
    /// must have the MD5 of the real one.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class CpmZ80MachineRomTests
    {
        /// <summary>The five ROM slots of the machine, in the order they are declared.</summary>
        private static readonly string[] s_slots =
        {
            CpmZ80Machine.MonitorSlot, CpmZ80Machine.BiosSlot, CpmZ80Machine.DumpSlot,
            CpmZ80Machine.CpmSystemSlot, CpmZ80Machine.CpmLoaderSlot,
        };

        /// <summary>The file name each of those slots looks for, same order.</summary>
        private static readonly string[] s_fileNames =
        {
            "monitor-v8-rom.bin", "z80_cbios.bin", "dump.com", "cpm22.sys", "cpm_loader.bin",
        };

        /// <summary>A temporary data folder per test.</summary>
        private string _dataRoot = string.Empty;

        /// <summary>
        /// Makes a fresh, empty temporary data folder. It is not put in use here: each test does
        /// that itself.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dataRoot = Path.Combine(Path.GetTempPath(), "CpmZ80MachineRomTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dataRoot);
        }

        /// <summary>
        /// Removes the temporary data folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dataRoot))
            {
                Directory.Delete(_dataRoot, recursive: true);
            }
        }

        /// <summary>
        /// A machine built against an empty data folder reports all five slots missing, names the
        /// file and the folder in each message, and marks only the monitor as one it cannot start
        /// without. It holds no monitor (the ROM region reads zero) and nothing was written to RAM
        /// where DUMP.COM and the BIOS go.
        /// </summary>
        [Test]
        public void Built_with_no_rom_files_reports_them_missing_and_holds_no_rom()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                CpmZ80Machine machine = new CpmZ80Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport.Count, Is.EqualTo(5));
                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(CpmZ80Machine)), "ROMs");
                Assert.That(roms, Does.StartWith(_dataRoot), "the lookup searches the temporary data folder");
                for (int i = 0; i < s_slots.Length; i++)
                {
                    RomSlotResult slot = Find(machine, s_slots[i]);
                    Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing), s_slots[i]);
                    Assert.That(slot.IsCritical, Is.EqualTo(i == 0), s_slots[i] + ": only the monitor is required");
                    Assert.That(slot.Message, Does.Contain(s_fileNames[i]), s_slots[i]);
                    Assert.That(slot.Message, Does.Contain(roms), s_slots[i]);
                }

                // The monitor ROM region, switched in at reset, is empty.
                for (uint address = 0; address < 0x0800; address++)
                {
                    Assert.That(machine.Bus.ReadMemory(address), Is.EqualTo(0), "no monitor file: ROM region at 0x" + address.ToString("X4"));
                }

                // Port 1 switches the ROM region out, so 0x0100 below is RAM.
                machine.Bus.WriteIO(0x01, 0x00);
                for (uint i = 0; i < 512; i++)
                {
                    Assert.That(machine.Bus.ReadMemory(0x0100 + i), Is.EqualTo(0), "no DUMP.COM file: RAM at 0x0100+" + i);
                }
                for (uint i = 0; i < 1138; i++)
                {
                    Assert.That(machine.Bus.ReadMemory(0xFA00 + i), Is.EqualTo(0), "no BIOS file: RAM at 0xFA00+" + i);
                }
            }
        }

        /// <summary>
        /// With no boot loader file the boot disk is not built: the error names the file and the
        /// folder searched. With a loader but no CP/M system file, the error names that one.
        /// </summary>
        [Test]
        public void BuildDisk0_with_a_file_missing_fails_and_names_the_file()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(CpmZ80Machine));
                string roms = Path.Combine(home, "ROMs");

                FileNotFoundException? noLoader = Assert.Throws<FileNotFoundException>(() => CpmBootDisk.BuildDisk0());
                Assert.That(noLoader!.Message, Does.Contain("cpm_loader.bin"));
                Assert.That(noLoader.Message, Does.Contain(roms));

                Directory.CreateDirectory(home);
                string loader = Path.Combine(_dataRoot, "made-up-loader.bin");
                File.WriteAllBytes(loader, MadeUp(136, 5));
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                    "{ \"" + CpmZ80Machine.CpmLoaderSlot + "\": \"" + loader.Replace("\\", "\\\\") + "\" }");

                FileNotFoundException? noSystem = Assert.Throws<FileNotFoundException>(() => CpmBootDisk.BuildDisk0());
                Assert.That(noSystem!.Message, Does.Contain("cpm22.sys"));
                Assert.That(noSystem.Message, Does.Contain(roms));
            }
        }

        /// <summary>
        /// <c>--install-cpm</c> with no CP/M files stops with the error and leaves the blank disk
        /// file as it was: nothing is written in place of the missing files.
        /// </summary>
        [Test]
        public void Install_cpm_with_no_files_fails_and_leaves_the_disk_blank()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string diskPath = Path.Combine(_dataRoot, "Disk0.dsk");
                File.WriteAllBytes(diskPath, new byte[CpmBootDisk.DiskSize]);

                CpmZ80Machine machine = new CpmZ80Machine();
                Assert.Throws<FileNotFoundException>(
                    () => machine.ConfigureFromArgs(new[] { "--install-cpm", "--disk", "0=" + diskPath }));

                Assert.That(CpmBootDisk.IsBlank(File.ReadAllBytes(diskPath)), Is.True, "the disk file must not be written");
            }
        }

        /// <summary>
        /// With made-up files picked for every slot no slot is missing, and the machine uses
        /// exactly those bytes: the ROM region reads the made-up monitor, RAM holds the made-up
        /// DUMP.COM and BIOS, and the boot disk is built from the made-up loader and system.
        /// </summary>
        [Test]
        public void Uses_the_bytes_of_the_files_picked_for_the_slots()
        {
            byte[][] files =
            {
                MadeUp(2026, 7), MadeUp(1138, 11), MadeUp(512, 13), MadeUp(5683, 17), MadeUp(136, 19),
            };
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(CpmZ80Machine));
                Directory.CreateDirectory(home);
                string json = "{";
                for (int i = 0; i < s_slots.Length; i++)
                {
                    string path = Path.Combine(_dataRoot, "made-up-" + s_fileNames[i]);
                    File.WriteAllBytes(path, files[i]);
                    json += (i == 0 ? " \"" : ", \"") + s_slots[i] + "\": \"" + path.Replace("\\", "\\\\") + "\"";
                }
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName), json + " }");

                CpmZ80Machine machine = new CpmZ80Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                for (int i = 0; i < s_slots.Length; i++)
                {
                    Assert.That(Find(machine, s_slots[i]).State, Is.EqualTo(RomSlotState.Overridden), s_slots[i]);
                }

                for (uint i = 0; i < 2026; i++)
                {
                    Assert.That(machine.Bus.ReadMemory(i), Is.EqualTo(files[0][i]), "monitor byte " + i);
                }
                machine.Bus.WriteIO(0x01, 0x00);
                for (uint i = 0; i < 512; i++)
                {
                    Assert.That(machine.Bus.ReadMemory(0x0100 + i), Is.EqualTo(files[2][i]), "DUMP.COM byte " + i);
                }
                for (uint i = 0; i < 1138; i++)
                {
                    Assert.That(machine.Bus.ReadMemory(0xFA00 + i), Is.EqualTo(files[1][i]), "BIOS byte " + i);
                }

                byte[] disk = CpmBootDisk.BuildDisk0();
                Assert.That(disk, Is.EqualTo(CpmBootDisk.BuildDisk0(files[4], files[3], files[1])));
                Assert.That(disk[0], Is.EqualTo(files[4][0]), "the loader's first byte is the disk's first byte");
                Assert.That(disk[CpmBootDisk.SectorOffset(0, 2)], Is.EqualTo(files[3][0]), "the system starts at track 0 sector 2");
            }
        }

        /// <summary>
        /// A monitor picked by an override line (<c>roms.override.json</c>) that is larger than the
        /// 2 KB ROM region cannot be fitted: the slot is reported as a size mismatch, required and
        /// not satisfied, and the ROM region stays empty.
        /// </summary>
        [Test]
        public void A_monitor_override_larger_than_the_region_is_reported_and_not_fitted()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(CpmZ80Machine));
                Directory.CreateDirectory(home);
                string large = Path.Combine(_dataRoot, "large.rom");
                File.WriteAllBytes(large, MadeUp(0x1000, 3));
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                    "{ \"" + CpmZ80Machine.MonitorSlot + "\": \"" + large.Replace("\\", "\\\\") + "\" }");

                CpmZ80Machine machine = new CpmZ80Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                RomSlotResult monitor = Find(machine, CpmZ80Machine.MonitorSlot);
                Assert.That(monitor.State, Is.EqualTo(RomSlotState.SizeMismatch));
                Assert.That(monitor.IsCritical, Is.True);
                Assert.That(monitor.Message, Does.Contain("large.rom is 4096 bytes; the monitor ROM region is 2048 bytes"));
                Assert.That(machine.Bus.ReadMemory(0x0000), Is.EqualTo(0));
                Assert.That(machine.Bus.ReadMemory(0x07FF), Is.EqualTo(0));
            }
        }

        /// <summary>
        /// The disk layout itself, with made-up bytes: the whole loader in sector 0; the system with the
        /// BIOS from 0xFA00 on, 128 bytes per sector on track 0 sectors 2 to 26 and then track 1 sectors
        /// 1 to 25; 128 bytes of 0xE5 in every sector from track 2 on; and nothing anywhere else.
        /// </summary>
        [Test]
        public void BuildDisk0_lays_the_given_loader_system_and_bios_out()
        {
            byte[] loader = MadeUp(136, 5);
            byte[] system = MadeUp(5683, 9);

            byte[] bios = MadeUp(1138, 11);

            byte[] disk = CpmBootDisk.BuildDisk0(loader, system, bios);

            byte[] memory = new byte[50 * 128];
            Array.Copy(system, memory, 0xFA00 - 0xE400);
            Array.Copy(bios, 0, memory, 0xFA00 - 0xE400, memory.Length - (0xFA00 - 0xE400));

            byte[] expected = new byte[CpmBootDisk.DiskSize];
            Array.Copy(loader, 0, expected, 0, 136);
            int source = 0;
            for (int sector = 2; sector <= 26; sector++)
            {
                Array.Copy(memory, source, expected, CpmBootDisk.SectorOffset(0, sector), 128);
                source += 128;
            }
            for (int sector = 1; sector <= 25; sector++)
            {
                Array.Copy(memory, source, expected, CpmBootDisk.SectorOffset(1, sector), 128);
                source += 128;
            }
            for (int track = 2; track < 78; track++)
            {
                for (int sector = 0; sector < 27; sector++)
                {
                    Array.Fill(expected, (byte)0xE5, CpmBootDisk.SectorOffset(track, sector), 128);
                }
            }

            Assert.That(disk, Is.EqualTo(expected));
        }

        /// <summary>
        /// Makes up bytes that are not a real program: a simple pattern that is never zero.
        /// </summary>
        /// <param name="count">How many bytes.</param>
        /// <param name="step">The step of the pattern, so two files differ.</param>
        /// <returns>The bytes.</returns>
        private static byte[] MadeUp(int count, int step)
        {
            byte[] bytes = new byte[count];
            for (int i = 0; i < count; i++)
            {
                bytes[i] = (byte)(((i * step + 3) % 255) + 1);
            }
            return bytes;
        }

        /// <summary>
        /// Finds a slot in the machine's ROM report.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="slot">The slot name.</param>
        /// <returns>The slot's result; the test fails when there is none.</returns>
        private static RomSlotResult Find(MachineBase machine, string slot)
        {
            for (int i = 0; i < machine.RomReport.Count; i++)
            {
                if (string.Equals(machine.RomReport[i].Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    return machine.RomReport[i];
                }
            }
            Assert.Fail("the ROM report has no slot named '" + slot + "'");
            return null!;
        }
    }
}
