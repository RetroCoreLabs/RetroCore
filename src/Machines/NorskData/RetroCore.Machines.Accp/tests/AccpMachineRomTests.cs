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

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// Checks where a built ACCP gets its firmware from: the ROM lookup, or the explicit file in
    /// <see cref="AccpMachineConfig.RomPath"/>. With no file the EPROM is empty and the machine
    /// reports the slot missing. There are no firmware bytes in the code to run in their place.
    /// </summary>
    /// <remarks>
    /// Every test runs in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) with made-up ROM bytes, so the user's
    /// own data folder is neither read nor written and no real ROM is needed.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class AccpMachineRomTests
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
            _dataRoot = Path.Combine(Path.GetTempPath(), "AccpMachineRomTests_" + Guid.NewGuid().ToString("N"));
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
        /// An ACCP built against an empty data folder reports the required EPROM slot missing,
        /// names the file and the folder in the message, and holds no firmware: all 128 KB of
        /// the EPROM read zero, the reset vectors too.
        /// </summary>
        [Test]
        public void Built_with_no_rom_file_reports_it_missing_and_holds_no_firmware()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                AccpMachine machine = new AccpMachine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport.Count, Is.EqualTo(1));
                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(AccpMachine)), "ROMs");
                Assert.That(roms, Does.StartWith(_dataRoot), "the lookup searches the temporary data folder");
                RomSlotResult slot = Find(machine, AccpMachine.RomSlot);
                Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(slot.IsCritical, Is.True);
                Assert.That(slot.Message, Does.Contain("octo.bin"));
                Assert.That(slot.Message, Does.Contain(roms));

                int nonZero = 0;
                for (uint address = AccpMachine.RomStart; address <= AccpMachine.RomEnd; address++)
                {
                    if (machine.Bus.ReadMemory(address) != 0) nonZero++;
                }
                Assert.That(nonZero, Is.EqualTo(0),
                    "no EPROM file: the EPROM must be empty, not filled with bytes from the code");
            }
        }

        /// <summary>
        /// The explicit file in <see cref="AccpMachineConfig.RomPath"/> is fitted as it is, also
        /// when the ROMs folder is empty: the slot is reported as overridden, not missing, and the
        /// EPROM reads the file's bytes.
        /// </summary>
        [Test]
        public void An_explicit_rom_path_is_fitted_and_reported_as_an_override()
        {
            byte[] image = MadeUp(AccpMachine.RomSize, 7);
            string path = Path.Combine(_dataRoot, "made-up-octo.bin");
            File.WriteAllBytes(path, image);

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                AccpMachine machine = new AccpMachine(new AccpMachineConfig { RomPath = path });

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                RomSlotResult slot = Find(machine, AccpMachine.RomSlot);
                Assert.That(slot.State, Is.EqualTo(RomSlotState.Overridden));
                Assert.That(slot.ResolvedPath, Is.EqualTo(path));
                int different = 0;
                for (int i = 0; i < image.Length; i++)
                {
                    if (machine.Bus.ReadMemory(AccpMachine.RomStart + (uint)i) != image[i]) different++;
                }
                Assert.That(different, Is.EqualTo(0), "the EPROM is the explicit file's bytes");
            }
        }

        /// <summary>
        /// An image picked by an override line (<c>roms.override.json</c>) that is not 128 KB
        /// cannot be fitted: the slot is reported as a size mismatch, required and not satisfied,
        /// and the EPROM stays empty.
        /// </summary>
        [Test]
        public void An_override_of_the_wrong_size_is_reported_and_not_fitted()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(AccpMachine));
                Directory.CreateDirectory(home);
                string small = Path.Combine(_dataRoot, "small.bin");
                File.WriteAllBytes(small, MadeUp(0x1000, 3));
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                    "{ \"" + AccpMachine.RomSlot + "\": \"" + small.Replace("\\", "\\\\") + "\" }");

                AccpMachine machine = new AccpMachine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                RomSlotResult slot = Find(machine, AccpMachine.RomSlot);
                Assert.That(slot.State, Is.EqualTo(RomSlotState.SizeMismatch));
                Assert.That(slot.IsCritical, Is.True);
                Assert.That(slot.Message, Does.Contain("small.bin is 4096 bytes; the EPROM image is 131072 bytes"));
                Assert.That(machine.ReadLongBE(0x00000000), Is.EqualTo(0));
                Assert.That(machine.ReadLongBE(0x00000004), Is.EqualTo(0));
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
