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

namespace RetroCore.Machines.M68000.Tests
{
    /// <summary>
    /// Checks where a built Tiny BASIC 68000 machine gets its ROM image from: the ROM lookup only.
    /// With no file nothing is copied into RAM and the machine reports the slot missing. There
    /// are no ROM bytes in the code to run in their place.
    /// </summary>
    /// <remarks>
    /// Every test runs in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) with made-up bytes, so the user's own
    /// data folder is neither read nor written and no real ROM is needed. A made-up file is given
    /// through the override file (<c>roms.override.json</c>), because a file found by name must
    /// have the MD5 of the real one.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class Machine68000RomTests
    {
        /// <summary>A temporary data folder per test.</summary>
        private string _dataRoot = string.Empty;

        /// <summary>
        /// Makes a fresh, empty temporary data folder. It is not put in use here: each test does
        /// that itself.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dataRoot = Path.Combine(Path.GetTempPath(), "Machine68000RomTests_" + Guid.NewGuid().ToString("N"));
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
        /// A machine built against an empty data folder reports the one required slot missing,
        /// names the file and the folder in the message, and holds no image: the first 4095 bytes
        /// of RAM (outside the UART at $20-$23) read zero, also after a reset.
        /// </summary>
        [Test]
        public void Built_with_no_rom_file_reports_it_missing_and_holds_no_rom()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Machine68000 machine = new Machine68000();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport.Count, Is.EqualTo(1));
                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(Machine68000)), "ROMs");
                Assert.That(roms, Does.StartWith(_dataRoot), "the lookup searches the temporary data folder");
                RomSlotResult slot = machine.RomReport[0];
                Assert.That(slot.Slot, Is.EqualTo(Machine68000.RomSlot));
                Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(slot.IsCritical, Is.True);
                Assert.That(slot.Message, Does.Contain("tinybasic68k.bin"));
                Assert.That(slot.Message, Does.Contain(roms));

                AssertRamIsEmpty(machine);
                machine.Reset();
                AssertRamIsEmpty(machine);
            }
        }

        /// <summary>
        /// With a made-up file picked for the slot it is not missing, and the machine copies
        /// exactly those bytes into RAM at 0, again on a reset.
        /// </summary>
        [Test]
        public void Copies_the_bytes_of_the_file_picked_for_the_slot()
        {
            byte[] image = MadeUp(Machine68000.RomSize, 7);
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(Machine68000));
                Directory.CreateDirectory(home);
                string path = Path.Combine(_dataRoot, "made-up.bin");
                File.WriteAllBytes(path, image);
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                    "{ \"" + Machine68000.RomSlot + "\": \"" + path.Replace("\\", "\\\\") + "\" }");

                Machine68000 machine = new Machine68000();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.Overridden));
                AssertRamHolds(machine, image);

                // Overwrite a byte, then reset: the image is copied in again.
                machine.Bus.WriteMemory(0x100, (byte)(image[0x100] ^ 0xFF));
                machine.Reset();
                AssertRamHolds(machine, image);
            }
        }

        /// <summary>
        /// A file with the right name but other bytes than the real image is not used: the slot
        /// is reported as a checksum mismatch and nothing is copied into RAM.
        /// </summary>
        [Test]
        public void A_file_with_the_right_name_and_wrong_bytes_is_reported_and_not_used()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(Machine68000)), "ROMs");
                Directory.CreateDirectory(roms);
                File.WriteAllBytes(Path.Combine(roms, "tinybasic68k.bin"), MadeUp(Machine68000.RomSize, 11));

                Machine68000 machine = new Machine68000();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.ChecksumMismatch));
                AssertRamIsEmpty(machine);
            }
        }

        /// <summary>
        /// Checks that the first 4095 bytes of RAM read zero. The UART at $20-$23 is not RAM and
        /// is passed over.
        /// </summary>
        /// <param name="machine">The machine.</param>
        private static void AssertRamIsEmpty(Machine68000 machine)
        {
            for (uint address = 0; address < Machine68000.RomSize; address++)
            {
                if (address >= 0x20 && address <= 0x23) continue;
                Assert.That(machine.Bus.ReadMemory(address), Is.EqualTo(0), "RAM at 0x" + address.ToString("X4"));
            }
        }

        /// <summary>
        /// Checks that RAM from 0 holds the image. The UART at $20-$23 is not RAM and is passed
        /// over.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="image">The bytes expected.</param>
        private static void AssertRamHolds(Machine68000 machine, byte[] image)
        {
            for (uint address = 0; address < (uint)image.Length; address++)
            {
                if (address >= 0x20 && address <= 0x23) continue;
                Assert.That(machine.Bus.ReadMemory(address), Is.EqualTo(image[address]), "RAM at 0x" + address.ToString("X4"));
            }
        }

        /// <summary>
        /// Makes up bytes that are not a real ROM: a simple pattern that is never zero.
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
    }
}
