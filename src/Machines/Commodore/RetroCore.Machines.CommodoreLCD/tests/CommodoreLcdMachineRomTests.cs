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

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Checks where a built Commodore LCD gets its ROMs from: the ROM lookup only. With no file a
    /// ROM is empty and the machine reports the slot missing. There are no ROM bytes in the code
    /// to run in their place.
    /// </summary>
    /// <remarks>
    /// Every test runs in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) with made-up ROM bytes, so the user's
    /// own data folder is neither read nor written and no real ROM is needed.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class CommodoreLcdMachineRomTests
    {
        /// <summary>The five ROM slots of the machine; it has no bytes of any of them.</summary>
        private static readonly string[] s_slots = { "kernal", "applications", "wordprocessor", "spreadsheet", "character" };

        /// <summary>A file name each of those slots looks for, same order.</summary>
        private static readonly string[] s_fileNames =
        {
            "kizapr-u102.bin", "sizapr-u103.bin", "sept-M-13apr-u104.bin", "SS-CALC-13apr-u105.bin", "lcd-char-rom-u16.bin",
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
            _dataRoot = Path.Combine(Path.GetTempPath(), "CommodoreLcdMachineRomTests_" + Guid.NewGuid().ToString("N"));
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
        /// A Commodore LCD built against an empty data folder reports the five required slots
        /// missing, names the file and the folder in the message, and holds no ROM: the reset
        /// vector at $FFFC/$FFFD (the top of the KERNAL ROM) reads zero.
        /// </summary>
        [Test]
        public void Built_with_no_rom_files_reports_them_missing_and_holds_no_rom()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                CommodoreLcdMachine machine = new CommodoreLcdMachine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport.Count, Is.EqualTo(5));
                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(CommodoreLcdMachine)), "ROMs");
                Assert.That(roms, Does.StartWith(_dataRoot), "the lookup searches the temporary data folder");
                for (int i = 0; i < s_slots.Length; i++)
                {
                    RomSlotResult slot = Find(machine, s_slots[i]);
                    Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing), s_slots[i]);
                    Assert.That(slot.IsCritical, Is.True, s_slots[i]);
                    Assert.That(slot.Message, Does.Contain(s_fileNames[i]), s_slots[i]);
                    Assert.That(slot.Message, Does.Contain(roms), s_slots[i]);
                }

                Assert.That(machine.Bus.ReadMemory(0xFFFC), Is.EqualTo(0), "no KERNAL file: the reset vector must be empty");
                Assert.That(machine.Bus.ReadMemory(0xFFFD), Is.EqualTo(0), "no KERNAL file: the reset vector must be empty");
            }
        }

        /// <summary>
        /// With made-up files of the right sizes in the ROMs folder no slot is missing, and the
        /// machine fits exactly those bytes: the reset vector reads the last bytes of the made-up
        /// KERNAL file.
        /// </summary>
        [Test]
        public void Fits_the_bytes_of_the_files_in_the_rom_folder()
        {
            byte[] kernal = MadeUp(0x8000, 7);
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(CommodoreLcdMachine)), "ROMs");
                Directory.CreateDirectory(roms);
                File.WriteAllBytes(Path.Combine(roms, "kizapr-u102.bin"), kernal);
                File.WriteAllBytes(Path.Combine(roms, "sizapr-u103.bin"), MadeUp(0x8000, 11));
                File.WriteAllBytes(Path.Combine(roms, "sept-M-13apr-u104.bin"), MadeUp(0x8000, 13));
                File.WriteAllBytes(Path.Combine(roms, "SS-CALC-13apr-u105.bin"), MadeUp(0x8000, 17));
                File.WriteAllBytes(Path.Combine(roms, "lcd-char-rom-u16.bin"), MadeUp(0x1000, 19));

                CommodoreLcdMachine machine = new CommodoreLcdMachine();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                for (int i = 0; i < s_slots.Length; i++)
                {
                    Assert.That(Find(machine, s_slots[i]).State, Is.EqualTo(RomSlotState.Resolved), s_slots[i]);
                }
                Assert.That(machine.Bus.ReadMemory(0xFFFC), Is.EqualTo(kernal[0x7FFC]));
                Assert.That(machine.Bus.ReadMemory(0xFFFD), Is.EqualTo(kernal[0x7FFD]));
            }
        }

        /// <summary>
        /// A ROM picked by an override line (<c>roms.override.json</c>) that is not the size of
        /// the socket cannot be fitted: the slot is reported as a size mismatch, required and not
        /// satisfied, and the ROM stays empty.
        /// </summary>
        [Test]
        public void An_override_of_the_wrong_size_is_reported_and_not_fitted()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(CommodoreLcdMachine));
                Directory.CreateDirectory(home);
                string small = Path.Combine(_dataRoot, "small.rom");
                File.WriteAllBytes(small, MadeUp(0x1000, 3));
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                    "{ \"kernal\": \"" + small.Replace("\\", "\\\\") + "\" }");

                CommodoreLcdMachine machine = new CommodoreLcdMachine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                RomSlotResult kernalSlot = Find(machine, "kernal");
                Assert.That(kernalSlot.State, Is.EqualTo(RomSlotState.SizeMismatch));
                Assert.That(kernalSlot.IsCritical, Is.True);
                Assert.That(kernalSlot.Message, Does.Contain("small.rom is 4096 bytes; the ROM is 32768 bytes"));
                Assert.That(machine.Bus.ReadMemory(0xFFFC), Is.EqualTo(0));
                Assert.That(machine.Bus.ReadMemory(0xFFFD), Is.EqualTo(0));
            }
        }

        /// <summary>
        /// Makes up bytes that are not a real ROM: a simple pattern that is never all zero.
        /// </summary>
        /// <param name="count">How many bytes.</param>
        /// <param name="step">The step of the pattern, so two images differ.</param>
        /// <returns>The bytes.</returns>
        private static byte[] MadeUp(int count, int step)
        {
            byte[] bytes = new byte[count];
            for (int i = 0; i < count; i++)
            {
                bytes[i] = (byte)((i * step + 3) & 0xFF);
            }
            return bytes;
        }

        /// <summary>
        /// Finds a slot in the machine's ROM report.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="slot">The slot id.</param>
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
