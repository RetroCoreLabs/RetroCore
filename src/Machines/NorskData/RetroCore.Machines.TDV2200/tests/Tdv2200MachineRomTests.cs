//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// Checks where a built TDV 2200/9 S gets its firmware, PROMs, character generator and
    /// keyboard ROM from: the ROM lookup only. With no file a chip is empty and the machine
    /// reports the slot missing. There are no bytes of U93, U32, U27, U55, U63, the keyboard ROM,
    /// U61 or U53 in the package to run in their place.
    /// </summary>
    /// <remarks>
    /// Every test runs in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) with made-up ROM bytes, so the user's
    /// own data folder is neither read nor written and no real ROM is needed. Made-up bytes are
    /// put in as overrides (<c>roms.override.json</c>): a file found by name must match the slot's
    /// MD5, an override is used as it is.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class Tdv2200MachineRomTests
    {
        /// <summary>The eight chips of the machine; it has no bytes of any of them.</summary>
        private static readonly string[] s_fileOnlySlots = { "u93", "u32", "u27", "u55", "kbd", "u61", "u53", "u63" };

        /// <summary>A file name each of those slots looks for, same order.</summary>
        private static readonly string[] s_fileNames =
        {
            "u93.bin", "u32.bin", "u27.bin", "u55.bin", "keyboard-965313.bin", "u61.bin", "u53.bin", "u63.bin",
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
            _dataRoot = Path.Combine(Path.GetTempPath(), "Tdv2200MachineRomTests_" + Guid.NewGuid().ToString("N"));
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
        /// A TDV 2200/9 S built against an empty data folder reports the eight required slots
        /// missing, names the file and the folder in the message, and holds no firmware: with an
        /// empty mapper PROM every address selects U93, and every byte of the 64 KB reads zero; the
        /// graphics board's 16 KB of firmware reads zero too.
        /// </summary>
        [Test]
        public void Built_with_no_rom_files_reports_them_missing_and_holds_no_firmware()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                TDV2200Machine machine = new TDV2200Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport.Count, Is.EqualTo(8));
                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(TDV2200Machine)), "ROMs");
                Assert.That(roms, Does.StartWith(_dataRoot), "the lookup searches the temporary data folder");
                for (int i = 0; i < s_fileOnlySlots.Length; i++)
                {
                    RomSlotResult slot = Find(machine, s_fileOnlySlots[i]);
                    Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing), s_fileOnlySlots[i]);
                    Assert.That(slot.IsCritical, Is.True, s_fileOnlySlots[i]);
                    Assert.That(slot.Message, Does.Contain(s_fileNames[i]), s_fileOnlySlots[i]);
                    Assert.That(slot.Message, Does.Contain(roms), s_fileOnlySlots[i]);
                }

                int nonZero = 0;
                for (uint address = 0; address <= 0xFFFF; address++)
                {
                    if (machine.MemoryMap.PeekByte(address) != 0) nonZero++;
                }
                Assert.That(nonZero, Is.EqualTo(0),
                    "no ROM files: the firmware chips must be empty, not filled with bytes from the code");
                int boardNonZero = 0;
                for (uint address = 0; address < 0x4000; address++)
                {
                    if (machine.GraphicsBoard.Memory.PeekByte(address) != 0) boardNonZero++;
                }
                Assert.That(boardNonZero, Is.EqualTo(0),
                    "no ROM files: the graphics board's firmware chips must be empty");
            }
        }

        /// <summary>
        /// With made-up chips picked as overrides the machine fits exactly those bytes: the mapper
        /// PROM sends 0x0000-0x3FFF to U93 and 0x8000-0x9FFF to U32, the bus reads the made-up U93
        /// and U32 bytes there, and the graphics board reads the made-up U61 at Z80 0x0000 and U53
        /// at Z80 0x2000. No slot is missing.
        /// </summary>
        [Test]
        public void Fits_the_bytes_of_the_files_the_lookup_finds()
        {
            // A made-up mapper PROM: 2 KB blocks 0-7 select U93 (0), blocks 16-19 select U32 (2),
            // the rest select an empty socket (1).
            byte[] u27 = new byte[256];
            for (int i = 0; i < u27.Length; i++)
            {
                int block = i & 0x1F;
                u27[i] = (byte)(block < 8 ? 0 : block >= 16 && block < 20 ? 2 : 1);
            }
            byte[] u93 = MadeUp(0x4000, 7);
            byte[] u32 = MadeUp(0x2000, 11);
            byte[] u61 = MadeUp(0x2000, 13);
            byte[] u53 = MadeUp(0x2000, 17);
            byte[] kbd = MadeUp(0x800, 19);
            byte[] u63 = MadeUp(0x4000, 23);
            byte[] u55 = new byte[512];
            for (int i = 0; i < u55.Length; i++)
            {
                u55[i] = (byte)(i & 0x0F);
            }

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                WriteOverrides(
                    new[] { "u93", "u32", "u27", "u55", "kbd", "u61", "u53", "u63" },
                    new[] { u93, u32, u27, u55, kbd, u61, u53, u63 });

                TDV2200Machine machine = new TDV2200Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                for (int i = 0; i < s_fileOnlySlots.Length; i++)
                {
                    Assert.That(Find(machine, s_fileOnlySlots[i]).State, Is.EqualTo(RomSlotState.Overridden), s_fileOnlySlots[i]);
                }
                int different = 0;
                for (int i = 0; i < 0x4000; i++)
                {
                    if (machine.MemoryMap.PeekByte((uint)i) != u93[i]) different++;
                }
                for (int i = 0; i < 0x2000; i++)
                {
                    if (machine.MemoryMap.PeekByte((uint)(0x8000 + i)) != u32[i]) different++;
                    if (machine.GraphicsBoard.Memory.PeekByte((uint)i) != u61[i]) different++;
                    if (machine.GraphicsBoard.Memory.PeekByte((uint)(0x2000 + i)) != u53[i]) different++;
                }
                Assert.That(different, Is.EqualTo(0), "U93, U32, U61 and U53 are the files' bytes");
            }
        }

        /// <summary>
        /// A firmware chip picked by an override that is not the size of the chip cannot be
        /// fitted: the slot is reported as a size mismatch, required and not satisfied, and the
        /// chip stays empty.
        /// </summary>
        [Test]
        public void An_override_of_the_wrong_size_is_reported_and_not_fitted()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                WriteOverrides(new[] { "u93" }, new[] { MadeUp(0x1000, 3) });

                TDV2200Machine machine = new TDV2200Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                RomSlotResult u93 = Find(machine, "u93");
                Assert.That(u93.State, Is.EqualTo(RomSlotState.SizeMismatch));
                Assert.That(u93.IsCritical, Is.True);
                Assert.That(u93.Message, Does.Contain("u93.made-up is 4096 bytes; the chip is 16384 bytes"));
                int nonZero = 0;
                for (uint address = 0; address < 0x4000; address++)
                {
                    if (machine.MemoryMap.PeekByte(address) != 0) nonZero++;
                }
                Assert.That(nonZero, Is.EqualTo(0), "the wrong-size file is not fitted");
            }
        }

        /// <summary>
        /// Writes made-up chips beside the machine home and an override file that picks them.
        /// Call it with the temporary data folder in use.
        /// </summary>
        /// <param name="slots">The slot ids.</param>
        /// <param name="images">The bytes for each slot, same order.</param>
        private void WriteOverrides(string[] slots, byte[][] images)
        {
            string home = RetroCorePaths.GetMachineHome(typeof(TDV2200Machine));
            Directory.CreateDirectory(home);
            StringBuilder json = new StringBuilder("{ ");
            for (int i = 0; i < slots.Length; i++)
            {
                string path = Path.Combine(_dataRoot, slots[i] + ".made-up");
                File.WriteAllBytes(path, images[i]);
                if (i > 0) json.Append(", ");
                json.Append('"').Append(slots[i]).Append("\": \"").Append(path.Replace("\\", "\\\\")).Append('"');
            }
            json.Append(" }");
            File.WriteAllText(Path.Combine(home, RomManager.OverrideFileName), json.ToString());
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
