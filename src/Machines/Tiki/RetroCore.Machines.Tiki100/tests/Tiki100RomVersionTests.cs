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
using RetroCore.Testing;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// Checks where the built TIKI-100 gets its boot ROM and its PROM from (the ROM lookup only),
    /// and the choice between boot ROM versions (the <c>--rom=</c> option and the constructor that
    /// takes a version).
    /// </summary>
    /// <remarks>
    /// <para>The first tests run on the installed ROM files and fail, through
    /// <see cref="TestRoms"/>, when one is not installed.</para>
    /// <para>The tests that need a missing or made-up ROM run in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>), so the user's own data folder is
    /// neither read nor written by them.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class Tiki100RomVersionTests
    {
        /// <summary>Size of the boot ROM region at 0x0000-0x1FFF.</summary>
        private const int RomBytes = 0x2000;

        /// <summary>Size of the 53LS140 PROM.</summary>
        private const int PromBytes = 0x100;

        /// <summary>A temporary data folder per test.</summary>
        private string _dataRoot = string.Empty;

        /// <summary>
        /// Makes a fresh, empty temporary data folder. It is not put in use here: each test that
        /// wants it does that itself.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dataRoot = Path.Combine(Path.GetTempPath(), "Tiki100RomVersionTests_" + Guid.NewGuid().ToString("N"));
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

        // ── On the installed ROM files ──

        /// <summary>
        /// The machine built with no choice maps the slot's usual boot ROM file, and a reset
        /// copies the PROM file's 256 bytes to 0x0100 in RAM.
        /// </summary>
        [Test]
        public void Default_machine_maps_the_usual_rom_file_and_copies_the_prom_to_0100()
        {
            byte[] usual = TestRoms.Bytes(typeof(Tiki100Machine), "system");
            byte[] prom = TestRoms.Bytes(typeof(Tiki100Machine), "prom");

            Tiki100Machine m = new Tiki100Machine();
            m.Reset();

            Assert.That(m.HasMissingRequiredRoms, Is.False);
            Assert.That(CountDifferent(m, usual), Is.EqualTo(0));

            // Switch the ROM overlay off (system register bit 2) to see the RAM under it.
            m.Bus.WriteIO(0x1C, 0x04);
            int different = 0;
            for (int i = 0; i < PromBytes; i++)
            {
                if (m.Bus.ReadMemory((uint)(0x0100 + i)) != prom[i])
                {
                    different++;
                }
            }
            Assert.That(different, Is.EqualTo(0), "the PROM bytes are in RAM at 0x0100");
        }

        /// <summary>
        /// <c>--rom=v130</c> puts the v1.30 ROM at 0x0000-0x1FFF, and it is still there after a reset.
        /// </summary>
        /// <remarks>
        /// Before the ROM bytes left the code this failed on the second check: the option installed
        /// a second overlay of the same name, and the reset switched the first one back on.
        /// </remarks>
        [Test]
        public void Rom_option_v130_maps_the_v130_rom_and_keeps_it_over_a_reset()
        {
            TestRoms.Require(typeof(Tiki100Machine));
            byte[] v130 = TestRoms.VersionBytes(typeof(Tiki100Machine), "system", "v130");
            Tiki100Machine m = new Tiki100Machine();

            m.ConfigureFromArgs(new[] { "--rom=v130" });
            Assert.That(CountDifferent(m, v130), Is.EqualTo(0), "right after the option");
            Assert.That(m.HasMissingRequiredRoms, Is.False);

            m.Reset();
            Assert.That(CountDifferent(m, v130), Is.EqualTo(0), "after a reset");
        }

        /// <summary>
        /// The constructor that takes a version maps that version's file.
        /// </summary>
        [Test]
        public void Constructor_with_v135_maps_the_v135_rom()
        {
            TestRoms.Require(typeof(Tiki100Machine));
            byte[] v135 = TestRoms.VersionBytes(typeof(Tiki100Machine), "system", "v135");

            Tiki100Machine m = new Tiki100Machine(Tiki100Machine.RomVariant.V135);

            Assert.That(m.HasMissingRequiredRoms, Is.False);
            Assert.That(CountDifferent(m, v135), Is.EqualTo(0));
        }

        /// <summary>
        /// <c>--rom=v203w</c> finds v2.03 W by its checksum, also when it is the slot's usual file.
        /// </summary>
        [Test]
        public void Rom_option_v203w_maps_the_v203w_rom()
        {
            TestRoms.Require(typeof(Tiki100Machine));
            byte[] v203w = TestRoms.VersionBytes(typeof(Tiki100Machine), "system", "v203w");
            Tiki100Machine m = new Tiki100Machine(Tiki100Machine.RomVariant.V130);

            m.ConfigureFromArgs(new[] { "--rom=v203w" });

            Assert.That(m.HasMissingRequiredRoms, Is.False);
            Assert.That(CountDifferent(m, v203w), Is.EqualTo(0));
        }

        /// <summary>
        /// <c>--rom=hd</c> maps the first 8 KB of the 16 KB HD monitor, as the machine always did.
        /// </summary>
        [Test]
        public void Rom_option_hd_maps_the_first_8_kb_of_the_hd_monitor()
        {
            TestRoms.Require(typeof(Tiki100Machine));
            byte[] hd = TestRoms.VersionBytes(typeof(Tiki100Machine), "system", "hd");
            Assert.That(hd.Length, Is.EqualTo(0x4000));
            Tiki100Machine m = new Tiki100Machine();

            m.ConfigureFromArgs(new[] { "--rom=hd" });

            Assert.That(m.HasMissingRequiredRoms, Is.False);
            Assert.That(CountDifferent(m, hd), Is.EqualTo(0));
        }

        /// <summary>
        /// <c>--rom=default</c> after another version puts the slot's usual file back.
        /// </summary>
        [Test]
        public void Rom_option_default_goes_back_to_the_usual_file()
        {
            byte[] usual = TestRoms.Bytes(typeof(Tiki100Machine), "system");
            TestRoms.VersionBytes(typeof(Tiki100Machine), "system", "v130");
            Tiki100Machine m = new Tiki100Machine();
            m.ConfigureFromArgs(new[] { "--rom=v130" });

            m.ConfigureFromArgs(new[] { "--rom=default" });

            Assert.That(CountDifferent(m, usual), Is.EqualTo(0));
        }

        // ── In a temporary data folder ──

        /// <summary>
        /// A machine built against an empty data folder reports both required slots missing, its
        /// ROM region holds nothing (every byte zero), and a reset copies no PROM bytes to 0x0100.
        /// </summary>
        [Test]
        public void Machine_built_with_no_rom_files_reports_them_missing_and_has_an_empty_rom_region()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Tiki100Machine m = new Tiki100Machine();
                m.Reset();

                Assert.That(m.HasMissingRequiredRoms, Is.True);
                Assert.That(m.RomReport.Count, Is.EqualTo(2));
                RomSlotResult system = FindSlot(m, "system");
                RomSlotResult prom = FindSlot(m, "prom");
                Assert.That(system.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(system.IsCritical, Is.True);
                Assert.That(system.Message, Does.Contain("kontiki.rom"));
                Assert.That(system.Message, Does.Contain(Path.Combine(_dataRoot, "Machines", "Tiki100", "ROMs")));
                Assert.That(prom.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(prom.IsCritical, Is.True);
                Assert.That(prom.Message, Does.Contain("53ls140.u4"));

                Assert.That(CountNonZero(m, 0x0000, RomBytes), Is.EqualTo(0), "no ROM file: the region must be empty, not filled with bytes from the code");

                m.Bus.WriteIO(0x1C, 0x04);
                Assert.That(CountNonZero(m, 0x0100, PromBytes), Is.EqualTo(0), "no PROM file: nothing is copied to 0x0100");
            }
        }

        /// <summary>
        /// A machine built with an 8 KB file in the ROM folder maps exactly that file's bytes. The
        /// bytes are made up here, so the test needs no real ROM.
        /// </summary>
        [Test]
        public void Machine_maps_the_bytes_of_the_file_in_the_rom_folder()
        {
            byte[] image = MadeUpRom(3);
            File.WriteAllBytes(Path.Combine(MakeRomFolder(), "kontiki.rom"), image);

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Tiki100Machine m = new Tiki100Machine();

                Assert.That(FindSlot(m, "system").State, Is.EqualTo(RomSlotState.Resolved));
                Assert.That(CountDifferent(m, image), Is.EqualTo(0));
            }
        }

        /// <summary>
        /// A version that is not in the ROM folder is not replaced by the usual file: the ROM
        /// region is emptied and the <c>system</c> slot is reported missing, with a text that names
        /// the version and the folder.
        /// </summary>
        [Test]
        public void Rom_option_for_a_version_that_is_not_there_empties_the_region_and_reports_it()
        {
            byte[] image = MadeUpRom(3);
            string roms = MakeRomFolder();
            File.WriteAllBytes(Path.Combine(roms, "kontiki.rom"), image);

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Tiki100Machine m = new Tiki100Machine();
                Assert.That(CountDifferent(m, image), Is.EqualTo(0), "the usual file is mapped first");

                m.ConfigureFromArgs(new[] { "--rom=v130" });

                RomSlotResult system = FindSlot(m, "system");
                Assert.That(system.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(system.IsCritical, Is.True);
                Assert.That(system.Message, Does.Contain("v130"));
                Assert.That(system.Message, Does.Contain(roms));
                Assert.That(CountNonZero(m, 0x0000, RomBytes), Is.EqualTo(0), "the usual file must not stand in for the missing version");
            }
        }

        /// <summary>
        /// A boot ROM the machine does not know is chosen by the name in its file name:
        /// <c>kontiki.mine.rom</c> is <c>--rom=mine</c>.
        /// </summary>
        [Test]
        public void Rom_option_takes_a_version_named_by_its_file_name()
        {
            byte[] usual = MadeUpRom(3);
            byte[] mine = MadeUpRom(5);
            string roms = MakeRomFolder();
            File.WriteAllBytes(Path.Combine(roms, "kontiki.rom"), usual);
            File.WriteAllBytes(Path.Combine(roms, "kontiki.mine.rom"), mine);

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Tiki100Machine m = new Tiki100Machine();

                m.ConfigureFromArgs(new[] { "--rom=mine" });

                Assert.That(FindSlot(m, "system").State, Is.EqualTo(RomSlotState.Resolved));
                Assert.That(CountDifferent(m, mine), Is.EqualTo(0));
            }
        }

        // ── Helpers ──

        /// <summary>
        /// Makes the machine's ROM folder under the temporary data folder.
        /// </summary>
        /// <returns>The folder's full path.</returns>
        private string MakeRomFolder()
        {
            string roms = Path.Combine(_dataRoot, "Machines", "Tiki100", "ROMs");
            Directory.CreateDirectory(roms);
            return roms;
        }

        /// <summary>
        /// Gives 8 KB of made-up bytes; a different <paramref name="step"/> gives different bytes.
        /// </summary>
        /// <param name="step">The step between one byte and the next.</param>
        /// <returns>The bytes.</returns>
        private static byte[] MadeUpRom(int step)
        {
            byte[] image = new byte[RomBytes];
            for (int i = 0; i < image.Length; i++)
            {
                image[i] = (byte)((i * step + 1) & 0xFF);
            }
            return image;
        }

        /// <summary>
        /// Finds a slot in the machine's ROM report, or fails the test.
        /// </summary>
        /// <param name="m">The machine.</param>
        /// <param name="slot">The slot name.</param>
        /// <returns>The slot's result.</returns>
        private static RomSlotResult FindSlot(Tiki100Machine m, string slot)
        {
            for (int i = 0; i < m.RomReport.Count; i++)
            {
                if (string.Equals(m.RomReport[i].Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    return m.RomReport[i];
                }
            }

            Assert.Fail("slot '" + slot + "' is not in the ROM report");
            return null!;
        }

        /// <summary>
        /// Counts the bytes at 0x0000-0x1FFF that differ from the first 8 KB of an image.
        /// </summary>
        /// <param name="m">The machine.</param>
        /// <param name="image">The image expected there (8 KB or more).</param>
        /// <returns>The number of bytes that differ.</returns>
        private static int CountDifferent(Tiki100Machine m, byte[] image)
        {
            int different = 0;
            for (int i = 0; i < RomBytes; i++)
            {
                if (m.Bus.ReadMemory((uint)i) != image[i])
                {
                    different++;
                }
            }
            return different;
        }

        /// <summary>
        /// Counts the bytes of a memory range that are not zero.
        /// </summary>
        /// <param name="m">The machine.</param>
        /// <param name="start">The first address.</param>
        /// <param name="count">How many bytes.</param>
        /// <returns>The number of bytes that are not zero.</returns>
        private static int CountNonZero(Tiki100Machine m, uint start, int count)
        {
            int nonZero = 0;
            for (int i = 0; i < count; i++)
            {
                if (m.Bus.ReadMemory(start + (uint)i) != 0)
                {
                    nonZero++;
                }
            }
            return nonZero;
        }
    }
}
