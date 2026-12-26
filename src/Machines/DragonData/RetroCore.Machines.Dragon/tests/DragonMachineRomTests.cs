//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using RetroCore.Machines.Dragon.Cartridge;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Checks where a built Dragon 32 or Dragon 64 gets its ROMs from: the ROM lookup only. With
    /// no file a BASIC ROM region is empty and the machine reports the slot missing; with no
    /// DragonDOS file no DragonDOS cartridge is made. There are no ROM bytes in the code to run
    /// in their place.
    /// </summary>
    /// <remarks>
    /// Every test runs in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) with made-up ROM bytes, so the
    /// user's own data folder is neither read nor written and no real ROM is needed.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class DragonMachineRomTests
    {
        /// <summary>First address of the BASIC ROM region at $8000-$BFFF.</summary>
        private const uint RomStart = 0x8000;

        /// <summary>Size of a BASIC ROM chip (16 KB).</summary>
        private const int RomBytes = 0x4000;

        /// <summary>Size of the DragonDOS cartridge ROM (8 KB).</summary>
        private const int DragonDosBytes = 0x2000;

        /// <summary>A temporary data folder per test.</summary>
        private string _dataRoot = string.Empty;

        /// <summary>
        /// Makes a fresh, empty temporary data folder. It is not put in use here: each test does
        /// that itself.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dataRoot = Path.Combine(Path.GetTempPath(), "DragonMachineRomTests_" + Guid.NewGuid().ToString("N"));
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
        /// A Dragon 32 built against an empty data folder reports the required <c>system</c> slot
        /// missing, and its ROM region holds nothing: every byte reads zero, the reset vector too.
        /// The optional DragonDOS slot is missing and not critical.
        /// </summary>
        [Test]
        public void Dragon32_built_with_no_rom_file_reports_it_missing_and_has_an_empty_rom_region()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Dragon32Machine machine = new Dragon32Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                RomSlotResult system = Find(machine, "system");
                Assert.That(system.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(system.IsCritical, Is.True);
                Assert.That(system.Message, Does.Contain("dragon32.rom"));
                Assert.That(system.Message, Does.Contain(Path.Combine(_dataRoot, "Machines", "Dragon32", "ROMs")));
                RomSlotResult dos = Find(machine, "dragondos");
                Assert.That(dos.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(dos.IsCritical, Is.False);

                Assert.That(CountNonZero(machine, RomStart, RomBytes), Is.EqualTo(0),
                    "no ROM file: the region must be empty, not filled with bytes from the code");
                Assert.That(machine.Bus.ReadMemory(0xFFFE), Is.EqualTo(0));
                Assert.That(machine.Bus.ReadMemory(0xFFFF), Is.EqualTo(0));
            }
        }

        /// <summary>
        /// A Dragon 64 built against an empty data folder reports both required BASIC ROM slots
        /// missing, and the IC17 region at $8000-$BFFF and the reset vector read zero.
        /// </summary>
        [Test]
        public void Dragon64_built_with_no_rom_files_reports_both_missing_and_has_an_empty_rom_region()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Dragon64Machine machine = new Dragon64Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                RomSlotResult ic17 = Find(machine, "ic17");
                RomSlotResult ic18 = Find(machine, "ic18");
                Assert.That(ic17.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(ic17.IsCritical, Is.True);
                Assert.That(ic17.Message, Does.Contain("dragon64ic17.rom"));
                Assert.That(ic17.Message, Does.Contain(Path.Combine(_dataRoot, "Machines", "Dragon64", "ROMs")));
                Assert.That(ic18.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(ic18.IsCritical, Is.True);
                Assert.That(ic18.Message, Does.Contain("dragon64ic18.rom"));
                Assert.That(Find(machine, "dragondos").IsCritical, Is.False);

                Assert.That(CountNonZero(machine, RomStart, RomBytes), Is.EqualTo(0),
                    "no ROM file: the region must be empty, not filled with bytes from the code");
                Assert.That(machine.Bus.ReadMemory(0xFFFE), Is.EqualTo(0));
                Assert.That(machine.Bus.ReadMemory(0xFFFF), Is.EqualTo(0));
            }
        }

        /// <summary>
        /// A Dragon 32 built with a 16 KB file in the ROM folder maps exactly that file's bytes at
        /// $8000-$BFFF and mirrors its last two bytes at $FFFE/$FFFF.
        /// </summary>
        [Test]
        public void Dragon32_maps_the_bytes_of_the_file_in_the_rom_folder()
        {
            byte[] image = MadeUp(RomBytes, 7);
            WriteRom("Dragon32", "dragon32.rom", image);

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Dragon32Machine machine = new Dragon32Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                Assert.That(Find(machine, "system").State, Is.EqualTo(RomSlotState.Resolved));
                Assert.That(CountDifferent(machine, RomStart, image), Is.EqualTo(0));
                Assert.That(machine.Bus.ReadMemory(0xFFFE), Is.EqualTo(image[RomBytes - 2]));
                Assert.That(machine.Bus.ReadMemory(0xFFFF), Is.EqualTo(image[RomBytes - 1]));
            }
        }

        /// <summary>
        /// A Dragon 64 built with both 16 KB files in the ROM folder maps the IC17 file's bytes at
        /// $8000-$BFFF.
        /// </summary>
        [Test]
        public void Dragon64_maps_the_bytes_of_the_ic17_file_in_the_rom_folder()
        {
            byte[] ic17 = MadeUp(RomBytes, 11);
            WriteRom("Dragon64", "dragon64ic17.rom", ic17);
            WriteRom("Dragon64", "dragon64ic18.rom", MadeUp(RomBytes, 13));

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Dragon64Machine machine = new Dragon64Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                Assert.That(Find(machine, "ic17").State, Is.EqualTo(RomSlotState.Resolved));
                Assert.That(Find(machine, "ic18").State, Is.EqualTo(RomSlotState.Resolved));
                Assert.That(CountDifferent(machine, RomStart, ic17), Is.EqualTo(0));
            }
        }

        /// <summary>
        /// A BASIC ROM picked by an override line (<c>roms.override.json</c>) that is not 16 KB
        /// cannot be mapped: the slot is reported as a size mismatch, required and not satisfied,
        /// and the region stays empty.
        /// </summary>
        [Test]
        public void Dragon32_override_file_of_the_wrong_size_is_reported_and_not_mapped()
        {
            string home = Path.Combine(_dataRoot, "Machines", "Dragon32");
            Directory.CreateDirectory(home);
            string small = Path.Combine(_dataRoot, "small.rom");
            File.WriteAllBytes(small, MadeUp(0x1000, 3));
            File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                "{ \"system\": \"" + small.Replace("\\", "\\\\") + "\" }");

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Dragon32Machine machine = new Dragon32Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                RomSlotResult system = Find(machine, "system");
                Assert.That(system.State, Is.EqualTo(RomSlotState.SizeMismatch));
                Assert.That(system.Message, Does.Contain("small.rom is 4096 bytes"));
                Assert.That(CountNonZero(machine, RomStart, RomBytes), Is.EqualTo(0));
            }
        }

        /// <summary>
        /// With no DragonDOS ROM file, asking for the DragonDOS cartridge or mounting a floppy
        /// fails and leaves the cartridge port empty: no DragonDOS cartridge is made from bytes
        /// in the code.
        /// </summary>
        [Test]
        public void With_no_dragondos_file_the_cartridge_is_not_put_in_and_a_floppy_does_not_mount()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Dragon32Machine d32 = new Dragon32Machine();
                Dragon64Machine d64 = new Dragon64Machine();

                Assert.That(((ICartridgeMachine)d32).InsertBuiltInCartridge("dragondos"), Is.False);
                Assert.That(((ICartridgeMachine)d64).InsertBuiltInCartridge("dragondos"), Is.False);
                Assert.That(d32.Storage.Mount("disk", 0, new MemoryStream(new byte[180 * 1024]), "blank.dsk", true), Is.False);
                Assert.That(d64.Storage.Mount("disk", 0, new MemoryStream(new byte[180 * 1024]), "blank.dsk", true), Is.False);

                Assert.That(((ICartridgeMachine)d32).CurrentCartridge, Is.Null);
                Assert.That(((ICartridgeMachine)d64).CurrentCartridge, Is.Null);
                Assert.That(d32.InstalledCartridge, Is.Null, "no cartridge in the Dragon 32's port");
                Assert.That(d64.InstalledCartridge, Is.Null, "no cartridge in the Dragon 64's port");
            }
        }

        /// <summary>
        /// One DragonDOS ROM file serves both models: a file in the Dragon 32's ROM folder is
        /// found by the Dragon 32 and by the Dragon 64, each reports the slot resolved, and the
        /// cartridge made from it shows the file's first byte at $C000.
        /// </summary>
        [Test]
        public void A_dragondos_file_in_the_dragon32_folder_serves_both_models()
        {
            byte[] dos = MadeUp(DragonDosBytes, 5);
            WriteRom("Dragon32", "dragondos-1.0.rom", dos);

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Dragon32Machine d32 = new Dragon32Machine();
                Dragon64Machine d64 = new Dragon64Machine();

                Assert.That(Find(d32, "dragondos").State, Is.EqualTo(RomSlotState.Resolved));
                Assert.That(Find(d64, "dragondos").State, Is.EqualTo(RomSlotState.Resolved));
                Assert.That(Find(d64, "dragondos").ResolvedPath,
                    Is.EqualTo(Path.Combine(_dataRoot, "Machines", "Dragon32", "ROMs", "dragondos-1.0.rom")));

                Assert.That(((ICartridgeMachine)d32).InsertBuiltInCartridge("dragondos"), Is.True);
                Assert.That(((ICartridgeMachine)d64).InsertBuiltInCartridge("dragondos"), Is.True);
                Assert.That(d32.InstalledCartridge, Is.InstanceOf<DragonDosCartridge>());
                Assert.That(d32.Bus.ReadMemory(0xC000), Is.EqualTo(dos[0]));
                Assert.That(d32.Bus.ReadMemory(0xC001), Is.EqualTo(dos[1]));
                Assert.That(((ICartridgeMachine)d64).CurrentCartridge, Is.Not.Null);
            }
        }

        /// <summary>
        /// A DragonDOS ROM file in the Dragon 64's own ROM folder is taken before the one in the
        /// Dragon 32's folder.
        /// </summary>
        [Test]
        public void Dragon64_takes_the_dragondos_file_in_its_own_folder_first()
        {
            WriteRom("Dragon32", "dragondos-1.0.rom", MadeUp(DragonDosBytes, 5));
            WriteRom("Dragon64", "dragondos-1.0.rom", MadeUp(DragonDosBytes, 9));

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Dragon64Machine d64 = new Dragon64Machine();

                Assert.That(Find(d64, "dragondos").ResolvedPath,
                    Is.EqualTo(Path.Combine(_dataRoot, "Machines", "Dragon64", "ROMs", "dragondos-1.0.rom")));
            }
        }

        /// <summary>
        /// Writes a ROM file into a machine's ROM folder under the temporary data folder.
        /// </summary>
        /// <param name="machineFolder">The machine's folder name under <c>Machines</c>.</param>
        /// <param name="fileName">The ROM file name.</param>
        /// <param name="bytes">The bytes to write.</param>
        private void WriteRom(string machineFolder, string fileName, byte[] bytes)
        {
            string roms = Path.Combine(_dataRoot, "Machines", machineFolder, "ROMs");
            Directory.CreateDirectory(roms);
            File.WriteAllBytes(Path.Combine(roms, fileName), bytes);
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
        /// Counts the bytes on the bus that are not zero.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="start">First address.</param>
        /// <param name="count">How many addresses.</param>
        /// <returns>The number of non-zero bytes.</returns>
        private static int CountNonZero(MachineBase machine, uint start, int count)
        {
            int nonZero = 0;
            for (int i = 0; i < count; i++)
            {
                if (machine.Bus.ReadMemory(start + (uint)i) != 0)
                {
                    nonZero++;
                }
            }
            return nonZero;
        }

        /// <summary>
        /// Counts the bytes on the bus that differ from an image.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="start">First address.</param>
        /// <param name="image">The bytes expected from <paramref name="start"/> on.</param>
        /// <returns>The number of bytes that differ.</returns>
        private static int CountDifferent(MachineBase machine, uint start, byte[] image)
        {
            int different = 0;
            for (int i = 0; i < image.Length; i++)
            {
                if (machine.Bus.ReadMemory(start + (uint)i) != image[i])
                {
                    different++;
                }
            }
            return different;
        }

        /// <summary>
        /// Finds a slot in the machine's ROM report, or fails the test.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="slot">The slot name.</param>
        /// <returns>The slot's result.</returns>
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
