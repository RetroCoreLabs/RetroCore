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

namespace RetroCore.Machines.AppleI.Tests
{
    /// <summary>
    /// Checks where the built Apple I gets its $E000-$FFFF ROM from: the ROM lookup only. With no
    /// file the ROM region is empty and the machine reports the slot missing; there are no ROM
    /// bytes in the code to run in its place.
    /// </summary>
    /// <remarks>
    /// The tests that need a missing or made-up ROM run in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>), so the user's own data folder is
    /// neither read nor written by them. The last test runs on the installed ROM and fails, by
    /// <see cref="TestRoms.Require"/>, when it is not installed.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class AppleIMachineRomTests
    {
        /// <summary>First address of the ROM region.</summary>
        private const uint RomStart = 0xE000;

        /// <summary>Size of the ROM region (8 KB).</summary>
        private const int RomBytes = 0x2000;

        /// <summary>A temporary data folder per test.</summary>
        private string _dataRoot = string.Empty;

        /// <summary>
        /// Makes a fresh, empty temporary data folder. It is not put in use here: each test that
        /// wants it does that itself.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dataRoot = Path.Combine(Path.GetTempPath(), "AppleIMachineRomTests_" + Guid.NewGuid().ToString("N"));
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
        /// A machine built against an empty data folder reports the required <c>system</c> slot
        /// missing, and its ROM region holds nothing: every byte reads zero, the reset vector too.
        /// </summary>
        [Test]
        public void Machine_built_with_no_rom_file_reports_it_missing_and_has_an_empty_rom_region()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                AppleIMachine machine = new AppleIMachine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport.Count, Is.EqualTo(2));
                Assert.That(machine.RomReport[1].Slot, Is.EqualTo("cassette"));
                Assert.That(machine.RomReport[1].IsCritical, Is.False, "the machine runs without the cassette interface's program");
                Assert.That(machine.RomReport[0].Slot, Is.EqualTo("system"));
                Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(machine.RomReport[0].IsCritical, Is.True);
                Assert.That(machine.RomReport[0].Message, Does.Contain("apple1.rom"));
                Assert.That(machine.RomReport[0].Message, Does.Contain(Path.Combine(_dataRoot, "Machines", "AppleI", "ROMs")));

                int nonZero = 0;
                for (int i = 0; i < RomBytes; i++)
                {
                    if (machine.Bus.ReadMemory(RomStart + (uint)i) != 0)
                    {
                        nonZero++;
                    }
                }
                Assert.That(nonZero, Is.EqualTo(0), "no ROM file: the region must be empty, not filled with bytes from the code");
            }
        }

        /// <summary>
        /// A machine built with an 8 KB file in the ROM folder maps exactly that file's bytes.
        /// The bytes are made up here, so the test needs no real ROM.
        /// </summary>
        [Test]
        public void Machine_maps_the_bytes_of_the_file_in_the_rom_folder()
        {
            byte[] image = new byte[RomBytes];
            for (int i = 0; i < image.Length; i++)
            {
                image[i] = (byte)((i * 7 + 3) & 0xFF);
            }
            string roms = Path.Combine(_dataRoot, "Machines", "AppleI", "ROMs");
            Directory.CreateDirectory(roms);
            File.WriteAllBytes(Path.Combine(roms, "apple1.rom"), image);

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                AppleIMachine machine = new AppleIMachine();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.Resolved));
                int different = 0;
                for (int i = 0; i < RomBytes; i++)
                {
                    if (machine.Bus.ReadMemory(RomStart + (uint)i) != image[i])
                    {
                        different++;
                    }
                }
                Assert.That(different, Is.EqualTo(0));
            }
        }

        /// <summary>
        /// A ROM picked by an override line (<c>roms.override.json</c>) that is not 8 KB cannot be
        /// mapped: the slot is reported as a size mismatch, required and not satisfied, and the
        /// region stays empty.
        /// </summary>
        [Test]
        public void Override_file_of_the_wrong_size_is_reported_and_not_mapped()
        {
            string home = Path.Combine(_dataRoot, "Machines", "AppleI");
            Directory.CreateDirectory(home);
            string small = Path.Combine(_dataRoot, "small.rom");
            byte[] image = new byte[0x1000];
            for (int i = 0; i < image.Length; i++)
            {
                image[i] = 0xAA;
            }
            File.WriteAllBytes(small, image);
            File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName),
                "{ \"system\": \"" + small.Replace("\\", "\\\\") + "\" }");

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                AppleIMachine machine = new AppleIMachine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.SizeMismatch));
                Assert.That(machine.RomReport[0].Message, Does.Contain("small.rom is 4096 bytes"));
                Assert.That(machine.Bus.ReadMemory(RomStart), Is.EqualTo(0));
                Assert.That(machine.Bus.ReadMemory(0xFFFC), Is.EqualTo(0));
            }
        }

        /// <summary>
        /// With the installed ROM the machine comes out of reset at WozMon: the reset vector at
        /// $FFFC/$FFFD is $FF00 and the program counter is there.
        /// </summary>
        [Test]
        public void Machine_with_the_installed_rom_resets_into_wozmon()
        {
            TestRoms.Require(typeof(AppleIMachine));

            AppleIMachine machine = new AppleIMachine();

            Assert.That(machine.HasMissingRequiredRoms, Is.False);
            Assert.That(machine.Bus.ReadMemory(0xFFFC), Is.EqualTo(0x00));
            Assert.That(machine.Bus.ReadMemory(0xFFFD), Is.EqualTo(0xFF));
            Assert.That(machine.MOS6502.Registers.PC, Is.EqualTo(0xFF00u));
        }
    }
}
