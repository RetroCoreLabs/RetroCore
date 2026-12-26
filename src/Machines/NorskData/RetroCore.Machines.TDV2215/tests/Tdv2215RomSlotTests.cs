//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The six ROM chips are slots the host's ROM Manager can see, verify and override. All six
    /// (U27, U31, U32, U33, U55 and the character generator U63) are files only and required:
    /// with an empty ROMs folder the slot is missing and the chip is empty. There is no built-in
    /// dump to fall back to.
    /// </summary>
    [TestFixture]
    public class Tdv2215RomSlotTests
    {
        private string _home = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "RetroCore.TDV2215.RomSlots", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_home, "ROMs"));
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_home)) Directory.Delete(_home, true);
            }
            catch
            {
                // A file still held open must not fail a test that already passed.
            }
        }

        private static MachineRomAttribute[] Slots()
        {
            object[] attributes = typeof(TDV2215Machine).GetCustomAttributes(typeof(MachineRomAttribute), inherit: false);
            MachineRomAttribute[] slots = new MachineRomAttribute[attributes.Length];
            for (int i = 0; i < attributes.Length; i++)
            {
                slots[i] = (MachineRomAttribute)attributes[i];
            }
            return slots;
        }

        private static MachineRomAttribute Slot(string id)
        {
            MachineRomAttribute[] slots = Slots();
            for (int i = 0; i < slots.Length; i++)
            {
                if (string.Equals(slots[i].Slot, id, StringComparison.OrdinalIgnoreCase)) return slots[i];
            }
            Assert.Fail("no slot " + id);
            return null!;
        }

        /// <summary>
        /// The size of the chip behind a slot, in bytes.
        /// </summary>
        /// <param name="slot">The slot id, u27 to u63.</param>
        /// <returns>The chip's size.</returns>
        private static int ChipSize(string slot)
        {
            switch (slot)
            {
                case "u27": return 256;
                case "u31": return 0x2000;
                case "u32": return 0x2000;
                case "u33": return 0x800;
                case "u55": return 512;
                case "u63": return 0x1000;
                default:
                    Assert.Fail("no chip for " + slot);
                    return 0;
            }
        }

        /// <summary>
        /// The MD5 of the dump a slot is for, from the Tandberg ROM archive.
        /// </summary>
        /// <param name="slot">The slot id, u27 to u63.</param>
        /// <returns>The MD5, lowercase hex.</returns>
        private static string DumpMd5(string slot)
        {
            switch (slot)
            {
                case "u27": return "73092bda107fc93dc4d823965200c77c";
                case "u31": return "05eea96a41fac2df9d013993e93b620d";
                case "u32": return "a4a2204128035f625e55728d9ceac725";
                case "u33": return "3b9944985133412bfb48144aafe3e53c";
                case "u55": return "da55c95b991b2360f144ed4d3f61df85";
                case "u63": return "096a19fea6b4adff899852b7b1660747";
                default:
                    Assert.Fail("no dump for " + slot);
                    return string.Empty;
            }
        }

        [Test]
        public void SixSlots_OneForEachChipTheMachineReads_AllRequired()
        {
            MachineRomAttribute[] slots = Slots();
            Assert.That(slots.Length, Is.EqualTo(6));
            string[] expected = { "u27", "u31", "u32", "u33", "u55", "u63" };
            for (int i = 0; i < expected.Length; i++)
            {
                MachineRomAttribute slot = Slot(expected[i]);
                Assert.That(slot.Required, Is.True, expected[i] + " is required: the machine holds no bytes of it");
                Assert.That(slot.Files.Length, Is.GreaterThan(0), expected[i] + " names the files to look for");
                Assert.That(slot.Description, Is.Not.Empty);
            }
        }

        /// <summary>
        /// The slot's size and MD5 are those of the chip's dump, so a file that is the same dump
        /// verifies clean in the ROM Manager and any other file is reported.
        /// </summary>
        [Test]
        public void EachSlot_DescribesItsDump()
        {
            MachineRomAttribute[] slots = Slots();
            for (int i = 0; i < slots.Length; i++)
            {
                Assert.That(slots[i].Sizes, Is.EqualTo(new[] { ChipSize(slots[i].Slot) }), slots[i].Slot + " size");
                Assert.That(slots[i].Md5, Is.EqualTo(new[] { DumpMd5(slots[i].Slot) }), slots[i].Slot + " md5");
            }
        }

        /// <summary>
        /// With nothing in the ROMs folder every slot is missing. All six chips are critical and
        /// come out as chip-sized arrays of zeros: there is no built-in dump of them.
        /// </summary>
        [Test]
        public void WithAnEmptyRomsFolder_EverySlotIsMissing_AndEveryChipIsEmpty()
        {
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            Assert.That(results.Count, Is.EqualTo(6));
            for (int i = 0; i < results.Count; i++)
            {
                string slot = results[i].Slot;
                Assert.That(results[i].State, Is.EqualTo(RomSlotState.Missing), slot);
                Assert.That(results[i].IsCritical, Is.True, slot + " is required");
                Assert.That(results[i].Message, Does.Contain(Path.Combine(_home, "ROMs")), slot + ": the message names the folder searched");
                byte[] chip = TDV2215Machine.RomOrEmpty(results, slot, ChipSize(slot));
                Assert.That(chip.Length, Is.EqualTo(ChipSize(slot)), slot + " is the size of its chip");
                int nonZero = 0;
                for (int b = 0; b < chip.Length; b++)
                {
                    if (chip[b] != 0) nonZero++;
                }
                Assert.That(nonZero, Is.EqualTo(0), slot + " is empty: no bytes from the code");
            }
        }

        [Test]
        public void TheSameDumpInTheRomsFolder_VerifiesClean_AndIsUsed()
        {
            // The installed U63 dump, through the ROM lookup; written under the plain file name.
            byte[] dump = Tdv2215TestRoms.U63;
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "u63.bin"), dump);

            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            RomSlotResult u63 = Find(results, "u63");
            Assert.That(u63.State, Is.EqualTo(RomSlotState.Resolved), u63.Message);
            byte[] resolved = TDV2215Machine.RomOrEmpty(results, "u63", 0x1000);
            Assert.That(resolved, Is.SameAs(u63.Data), "the bytes read from the file in the ROMs folder are the ones fitted");
            Assert.That(resolved, Is.EqualTo(dump));
        }

        /// <summary>
        /// A file of the chip's size with other contents is reported as a checksum mismatch and is
        /// not fitted (the chip is empty): dropping a file in the folder cannot silently change
        /// the firmware.
        /// </summary>
        [Test]
        public void ADifferentFileOfTheChipsSize_IsReported_AndIsNotFitted()
        {
            byte[] other = new byte[Tdv2215TestRoms.U63.Length];
            Array.Copy(Tdv2215TestRoms.U63, other, other.Length);
            other[0x5F << 4] = 0x00;
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "u63.bin"), other);

            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            Assert.That(Find(results, "u63").State, Is.EqualTo(RomSlotState.ChecksumMismatch));
            Assert.That(TDV2215Machine.RomOrEmpty(results, "u63", 0x1000), Is.EqualTo(new byte[0x1000]));
        }

        /// <summary>
        /// The way to run a different dump: pick it as an override (the ROM Manager writes
        /// roms.override.json; the CLI passes it directly). An override is used as it is.
        /// </summary>
        [Test]
        public void AnOverride_PutsADifferentDumpIn()
        {
            byte[] other = new byte[Tdv2215TestRoms.U63.Length];
            Array.Copy(Tdv2215TestRoms.U63, other, other.Length);
            other[0x5F << 4] = 0x00;
            string path = Path.Combine(_home, "elsewhere.bin");
            File.WriteAllBytes(path, other);

            Dictionary<string, string> overrides = new Dictionary<string, string> { ["u63"] = path };
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), overrides, _home);
            Assert.That(Find(results, "u63").State, Is.EqualTo(RomSlotState.Overridden));
            Assert.That(TDV2215Machine.RomOrEmpty(results, "u63", 0x1000), Is.EqualTo(other));
        }

        private static RomSlotResult Find(IReadOnlyList<RomSlotResult> results, string slot)
        {
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Slot == slot) return results[i];
            }
            Assert.Fail("no result for " + slot);
            return null!;
        }

        [Test]
        public void TheArchivesOwnFileName_IsFoundToo()
        {
            // The installed U55 dump, through the ROM lookup; written under the archive's file name.
            byte[] dump = RetroCore.Testing.TestRoms.Bytes(typeof(TDV2215Machine), "u55");
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "961127.82S131.u55"), dump);
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            RomSlotResult u55 = null!;
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Slot == "u55") u55 = results[i];
            }
            Assert.That(u55, Is.Not.Null);
            Assert.That(u55.State, Is.EqualTo(RomSlotState.Resolved), u55.Message);
            Assert.That(TDV2215Machine.RomOrEmpty(results, "u55", 512), Is.EqualTo(dump));
        }

        [Test]
        public void AFileOfTheWrongSize_IsReported_AndTheChipIsEmpty()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "u33.bin"), new byte[100]);
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Slot == "u33")
                {
                    Assert.That(results[i].State, Is.EqualTo(RomSlotState.SizeMismatch));
                    Assert.That(results[i].IsCritical, Is.True, "u33 is required and has no good file");
                }
            }
            // The wrong-size file is not fitted and there is no built-in dump: the chip is empty.
            Assert.That(TDV2215Machine.RomOrEmpty(results, "u33", 0x800), Is.EqualTo(new byte[0x800]));
        }
    }
}
