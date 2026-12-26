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

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// Checks where a built TDV 2215 gets its firmware, PROMs and character generator from: the ROM
    /// lookup only. With no file a chip is empty and the machine reports the slot missing. There
    /// are no bytes of U27, U31, U32, U33, U55 or U63 in the code to run in their place.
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
    public sealed class Tdv2215MachineRomTests
    {
        /// <summary>The six chips of the machine; it has no bytes of any of them.</summary>
        private static readonly string[] s_fileOnlySlots = { "u27", "u31", "u32", "u33", "u55", "u63" };

        /// <summary>A temporary data folder per test.</summary>
        private string _dataRoot = string.Empty;

        /// <summary>
        /// Makes a fresh, empty temporary data folder. It is not put in use here: each test does
        /// that itself.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dataRoot = Path.Combine(Path.GetTempPath(), "Tdv2215MachineRomTests_" + Guid.NewGuid().ToString("N"));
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
        /// A TDV 2215 built against an empty data folder reports the six required slots missing,
        /// names the file and the folder in the message, and holds no firmware: with an empty
        /// mapper PROM every address selects U31, and every byte of the 64 KB reads zero.
        /// </summary>
        [Test]
        public void Built_with_no_rom_files_reports_them_missing_and_holds_no_firmware()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                TDV2215Machine machine = new TDV2215Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport.Count, Is.EqualTo(6));
                string roms = Path.Combine(RetroCorePaths.GetMachineHome(typeof(TDV2215Machine)), "ROMs");
                Assert.That(roms, Does.StartWith(_dataRoot), "the lookup searches the temporary data folder");
                for (int i = 0; i < s_fileOnlySlots.Length; i++)
                {
                    RomSlotResult slot = Find(machine, s_fileOnlySlots[i]);
                    Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing), s_fileOnlySlots[i]);
                    Assert.That(slot.IsCritical, Is.True, s_fileOnlySlots[i]);
                    Assert.That(slot.Message, Does.Contain(s_fileOnlySlots[i] + ".bin"), s_fileOnlySlots[i]);
                    Assert.That(slot.Message, Does.Contain(roms), s_fileOnlySlots[i]);
                }

                int nonZero = 0;
                for (uint address = 0; address <= 0xFFFF; address++)
                {
                    if (machine.MemoryMap.PeekByte(address) != 0) nonZero++;
                }
                Assert.That(nonZero, Is.EqualTo(0),
                    "no ROM files: the firmware chips must be empty, not filled with bytes from the code");
            }
        }

        /// <summary>
        /// With made-up chips picked as overrides the machine fits exactly those bytes: the mapper
        /// PROM sends 0x0000-0x1FFF to U31 and 0x2000-0x3FFF to U32, and the bus reads the made-up
        /// U31 and U32 bytes there. No slot is missing.
        /// </summary>
        [Test]
        public void Fits_the_bytes_of_the_files_the_lookup_finds()
        {
            // A made-up mapper PROM: 2 KB blocks 0-3 select U31 (0), blocks 4-7 select U32 (1),
            // block 8 selects U33 (2), the rest select nothing (7).
            byte[] u27 = new byte[256];
            for (int i = 0; i < u27.Length; i++)
            {
                int block = i & 0x1F;
                u27[i] = (byte)(block < 4 ? 0 : block < 8 ? 1 : block == 8 ? 2 : 7);
            }
            byte[] u31 = MadeUp(0x2000, 7);
            byte[] u32 = MadeUp(0x2000, 11);
            byte[] u33 = MadeUp(0x800, 13);
            byte[] u63 = MadeUp(0x1000, 17);
            byte[] u55 = new byte[512];
            for (int i = 0; i < u55.Length; i++)
            {
                u55[i] = (byte)(i & 0x0F);
            }

            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                WriteOverrides(
                    new[] { "u27", "u31", "u32", "u33", "u55", "u63" },
                    new[] { u27, u31, u32, u33, u55, u63 });

                TDV2215Machine machine = new TDV2215Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.False);
                for (int i = 0; i < s_fileOnlySlots.Length; i++)
                {
                    Assert.That(Find(machine, s_fileOnlySlots[i]).State, Is.EqualTo(RomSlotState.Overridden), s_fileOnlySlots[i]);
                }
                int different = 0;
                for (int i = 0; i < 0x2000; i++)
                {
                    if (machine.MemoryMap.PeekByte((uint)i) != u31[i]) different++;
                    if (machine.MemoryMap.PeekByte((uint)(0x2000 + i)) != u32[i]) different++;
                }
                Assert.That(different, Is.EqualTo(0), "U31 at 0x0000 and U32 at 0x2000 are the files' bytes");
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
                WriteOverrides(new[] { "u31" }, new[] { MadeUp(0x1000, 3) });

                TDV2215Machine machine = new TDV2215Machine();

                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                RomSlotResult u31 = Find(machine, "u31");
                Assert.That(u31.State, Is.EqualTo(RomSlotState.SizeMismatch));
                Assert.That(u31.IsCritical, Is.True);
                Assert.That(u31.Message, Does.Contain("u31.made-up is 4096 bytes; the chip is 8192 bytes"));
                int nonZero = 0;
                for (uint address = 0; address < 0x2000; address++)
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
            string home = RetroCorePaths.GetMachineHome(typeof(TDV2215Machine));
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
