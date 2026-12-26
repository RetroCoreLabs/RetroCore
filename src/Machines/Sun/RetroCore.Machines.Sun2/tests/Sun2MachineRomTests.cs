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

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Checks where a built Sun-2 gets its boot PROM from: the ROM lookup only. With no file the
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
    public sealed class Sun2MachineRomTests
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
            _dataRoot = Path.Combine(Path.GetTempPath(), "Sun2MachineRomTests_" + Guid.NewGuid().ToString("N"));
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
        /// A Sun-2/120 built against an empty data folder reports its required PROM slot missing,
        /// names both Multibus files and the folder, and holds no PROM: every byte of the PROM
        /// region reads zero, not 0xFF.
        /// </summary>
        [Test]
        public void Sun2_120_built_with_no_prom_file_reports_it_missing_and_holds_no_prom()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                using Sun2Machine machine = new Sun2Machine();

                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(Sun2Machine)), "ROMs");
                Assert.That(roms, Does.StartWith(_dataRoot), "the lookup searches the temporary data folder");
                AssertPromReportedMissing(machine, Sun2Machine.MultibusPromFilename, roms);
                Assert.That(machine.RomReport[0].Message, Does.Contain(Sun2Machine.MultibusPromAltFilename));
                AssertPromRegionIsEmpty(machine);
            }
        }

        /// <summary>
        /// A Sun-2/50 built against an empty data folder reports its own required PROM slot
        /// missing and names the VMEbus file, not the Multibus ones.
        /// </summary>
        [Test]
        public void Sun2_50_built_with_no_prom_file_reports_it_missing_and_holds_no_prom()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                using Sun2Model50Machine machine = new Sun2Model50Machine();

                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(Sun2Model50Machine)), "ROMs");
                AssertPromReportedMissing(machine, Sun2Machine.VmePromFilename, roms);
                Assert.That(machine.RomReport[0].Message, Does.Not.Contain(Sun2Machine.MultibusPromFilename));
                AssertPromRegionIsEmpty(machine);
            }
        }

        /// <summary>
        /// <see cref="Sun2Machine.FromRomDirectory"/> on a folder with no PROM gives a machine that
        /// reports the slot missing and an empty path, for both models.
        /// </summary>
        [Test]
        public void FromRomDirectory_with_no_prom_file_reports_it_missing()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = Path.Combine(_dataRoot, "some-folder");
                Directory.CreateDirectory(home);

                using Sun2Machine multibus = Sun2Machine.FromRomDirectory("120", home, out string multibusPath);
                Assert.That(multibusPath, Is.Empty);
                AssertPromReportedMissing(multibus, Sun2Machine.MultibusPromFilename, Path.Combine(home, "ROMs"));

                using Sun2Machine vme = Sun2Machine.FromRomDirectory("50", home, out string vmePath);
                Assert.That(vmePath, Is.Empty);
                AssertPromReportedMissing(vme, Sun2Machine.VmePromFilename, Path.Combine(home, "ROMs"));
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
                using Sun2Machine none = new Sun2Machine("120", Array.Empty<byte>());
                Assert.That(none.HasMissingRequiredRoms, Is.True);
                Assert.That(none.RomReport[0].State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(none.RomReport[0].Message, Does.Contain("No boot PROM image was given"));
                AssertPromRegionIsEmpty(none);

                using Sun2Machine given = new Sun2Machine("120", MadeUp(0x8000, 7));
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
            byte[] image = MadeUp(0x8000, 11);
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(Sun2Machine));
                Directory.CreateDirectory(home);
                string path = Path.Combine(_dataRoot, "made-up.bin");
                File.WriteAllBytes(path, image);
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                    "{ \"prom\": \"" + path.Replace("\\", "\\\\") + "\" }");

                using Sun2Machine machine = new Sun2Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.Overridden));
                for (uint offset = 0; offset < (uint)image.Length; offset += 0x100)
                {
                    Assert.That(machine.Bus.ReadMemory(PromWindow + offset), Is.EqualTo(image[offset]), "PROM at +0x" + offset.ToString("X4"));
                }
                Assert.That(machine.Bus.ReadMemory(PromWindow + 0x7FFF), Is.EqualTo(image[0x7FFF]));
            }
        }

        /// <summary>
        /// A PROM picked by an override line that is not 32 KB or 64 KB cannot be the boot PROM:
        /// the slot is reported as a size mismatch, required and not satisfied, and the PROM
        /// stays empty.
        /// </summary>
        [Test]
        public void An_override_of_the_wrong_size_is_reported_and_not_fitted()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string home = RetroCorePaths.GetMachineHome(typeof(Sun2Machine));
                Directory.CreateDirectory(home);
                string small = Path.Combine(_dataRoot, "small.rom");
                File.WriteAllBytes(small, MadeUp(0x1000, 3));
                File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                    "{ \"prom\": \"" + small.Replace("\\", "\\\\") + "\" }");

                using Sun2Machine machine = new Sun2Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.SizeMismatch));
                Assert.That(machine.RomReport[0].Message, Does.Contain("small.rom is 4096 bytes; a Sun-2/120 boot PROM is 65536 or 32768 bytes"));
                AssertPromRegionIsEmpty(machine);
            }
        }

        /// <summary>
        /// Where the whole PROM is seen on the machine's plain bus: the window at 0xEF0000 the
        /// PROM's own code runs in (its reset vector points there).
        /// </summary>
        private const uint PromWindow = 0x00EF_0000;

        /// <summary>
        /// Checks every 256th byte of the PROM, and its last byte, reads zero.
        /// </summary>
        /// <param name="machine">The machine.</param>
        private static void AssertPromRegionIsEmpty(Sun2Machine machine)
        {
            uint size = machine.Config.PromSize;
            for (uint offset = 0; offset < size; offset += 0x100)
            {
                Assert.That(machine.Bus.ReadMemory(PromWindow + offset), Is.EqualTo(0),
                    "no PROM file: PROM at +0x" + offset.ToString("X4"));
            }
            Assert.That(machine.Bus.ReadMemory(PromWindow + size - 1), Is.EqualTo(0));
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
