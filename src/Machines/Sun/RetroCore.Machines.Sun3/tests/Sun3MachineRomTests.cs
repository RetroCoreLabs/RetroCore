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

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Checks where a built Sun-3 gets its boot PROM from: the ROM lookup only. With no file the
    /// PROM is empty and the machine reports the slot missing. There are no PROM bytes in the
    /// code, and no filled stand-in, to run in their place.
    /// </summary>
    /// <remarks>
    /// Every test runs in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) with made-up bytes, so the user's own
    /// data folder is neither read nor written and no real PROM is needed. A made-up file is given
    /// through the override file (<c>roms.override.json</c>), because a file found by name must
    /// have the MD5 of the real one.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class Sun3MachineRomTests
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
            _dataRoot = Path.Combine(Path.GetTempPath(), "Sun3MachineRomTests_" + Guid.NewGuid().ToString("N"));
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
        /// A Sun-3 built against an empty data folder reports its required PROM slot missing,
        /// names the file and the folder, and holds no PROM: the PROM region reads zero, not 0xFF.
        /// </summary>
        [Test]
        public void Built_with_no_prom_file_reports_it_missing_and_holds_no_prom()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                using Sun3Machine machine = new Sun3Machine();

                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(Sun3Machine)), "ROMs");
                Assert.That(roms, Does.StartWith(_dataRoot), "the lookup searches the temporary data folder");
                AssertPromReportedMissing(machine, Sun3Machine.Sun3_60PromFilename, roms);
                AssertPromRegionIsEmpty(machine);
            }
        }

        /// <summary>
        /// <see cref="Sun3Machine.FromRomDirectory"/> on a folder with no PROM gives a machine that
        /// reports the slot missing and an empty path.
        /// </summary>
        [Test]
        public void FromRomDirectory_with_no_prom_file_reports_it_missing()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = Path.Combine(_dataRoot, "some-folder");
                Directory.CreateDirectory(home);

                using Sun3Machine machine = Sun3Machine.FromRomDirectory("60", home, out string path);
                Assert.That(path, Is.Empty);
                AssertPromReportedMissing(machine, Sun3Machine.Sun3_60PromFilename, Path.Combine(home, "ROMs"));
                AssertPromRegionIsEmpty(machine);
            }
        }

        /// <summary>
        /// A machine handed an empty PROM array says so too: the slot is reported missing, and the
        /// PROM region is empty. A machine handed an image reports nothing (nothing was looked up).
        /// </summary>
        [Test]
        public void An_empty_image_given_to_the_constructor_is_reported_missing()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                using Sun3Machine none = new Sun3Machine("60", Array.Empty<byte>());
                Assert.That(none.HasMissingRequiredRoms, Is.True);
                Assert.That(none.RomReport[0].State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(none.RomReport[0].Message, Does.Contain("No boot PROM image was given"));
                AssertPromRegionIsEmpty(none);

                using Sun3Machine given = new Sun3Machine("60", MadeUp(0x10000, 7));
                Assert.That(given.HasMissingRequiredRoms, Is.False);
                Assert.That(given.RomReport.Count, Is.EqualTo(0));
            }
        }

        /// <summary>
        /// With a made-up file picked for the slot it is not missing and the machine holds exactly
        /// those bytes in its PROM region.
        /// </summary>
        [Test]
        public void Fits_the_bytes_of_the_file_picked_for_the_slot()
        {
            byte[] image = MadeUp(0x10000, 11);
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(Sun3Machine));
                Directory.CreateDirectory(home);
                string path = Path.Combine(_dataRoot, "made-up.bin");
                File.WriteAllBytes(path, image);
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                    "{ \"prom\": \"" + path.Replace("\\", "\\\\") + "\" }");

                using Sun3Machine machine = new Sun3Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.Overridden));
                for (uint offset = 0; offset < (uint)image.Length; offset += 0x100)
                {
                    Assert.That(machine.Bus.ReadMemory(offset), Is.EqualTo(image[offset]), "PROM at +0x" + offset.ToString("X4"));
                }
                Assert.That(machine.Bus.ReadMemory(0xFFFF), Is.EqualTo(image[0xFFFF]));
            }
        }

        /// <summary>
        /// A PROM picked by an override line that is not 64 KB cannot be the boot PROM: the slot
        /// is reported as a size mismatch, required and not satisfied, and the PROM stays empty.
        /// </summary>
        [Test]
        public void An_override_of_the_wrong_size_is_reported_and_not_fitted()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(Sun3Machine));
                Directory.CreateDirectory(home);
                string small = Path.Combine(_dataRoot, "small.rom");
                File.WriteAllBytes(small, MadeUp(0x1000, 3));
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                    "{ \"prom\": \"" + small.Replace("\\", "\\\\") + "\" }");

                using Sun3Machine machine = new Sun3Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.SizeMismatch));
                Assert.That(machine.RomReport[0].Message, Does.Contain("small.rom is 4096 bytes; the boot PROM is 65536 bytes"));
                AssertPromRegionIsEmpty(machine);
            }
        }

        /// <summary>
        /// Checks every 256th byte of the PROM, and its last byte, reads zero. The PROM is read
        /// on the machine's plain bus at address 0, where the first 64 KB mirror it (the window
        /// the 68020 reads its reset vector from).
        /// </summary>
        /// <param name="machine">The machine.</param>
        private static void AssertPromRegionIsEmpty(Sun3Machine machine)
        {
            for (uint offset = 0; offset < 0x10000; offset += 0x100)
            {
                Assert.That(machine.Bus.ReadMemory(offset), Is.EqualTo(0),
                    "no PROM file: PROM at +0x" + offset.ToString("X4"));
            }
            Assert.That(machine.Bus.ReadMemory(0xFFFF), Is.EqualTo(0));
        }

        /// <summary>
        /// Checks the one required PROM slot of a machine is reported missing, with the file and
        /// the folder named in the message.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="fileName">A file name the message must name.</param>
        /// <param name="roms">The ROMs folder the message must name.</param>
        private static void AssertPromReportedMissing(MachineBase machine, string fileName, string roms)
        {
            Assert.That(machine.HasMissingRequiredRoms, Is.True);
            Assert.That(machine.RomReport.Count, Is.EqualTo(1));
            RomSlotResult slot = machine.RomReport[0];
            Assert.That(slot.Slot, Is.EqualTo("prom"));
            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.True);
            Assert.That(slot.Message, Does.Contain(fileName));
            Assert.That(slot.Message, Does.Contain(roms));
        }

        /// <summary>
        /// Makes up bytes that are not a real PROM: a simple pattern that is never zero and
        /// never 0xFF.
        /// </summary>
        /// <param name="count">How many bytes.</param>
        /// <param name="step">The step of the pattern, so two files differ.</param>
        /// <returns>The bytes.</returns>
        private static byte[] MadeUp(int count, int step)
        {
            byte[] bytes = new byte[count];
            for (int i = 0; i < count; i++)
            {
                bytes[i] = (byte)(((i * step + 3) % 254) + 1);
            }
            return bytes;
        }
    }
}
