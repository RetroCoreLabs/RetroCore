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
using RetroCore.Machines.TDV2215.Roms;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The six ROM chips are slots the host's ROM Manager can see, verify and override, and the
    /// machine boots on its built-in dumps when the ROMs folder is empty.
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

        private static byte[] Embedded(string slot)
        {
            switch (slot)
            {
                case "u27": return Tdv2215Roms.U27;
                case "u31": return Tdv2215Roms.U31;
                case "u32": return Tdv2215Roms.U32;
                case "u33": return Tdv2215Roms.U33;
                case "u55": return Tdv2215Roms.U55;
                case "u63": return Tdv2215Roms.U63;
                default:
                    Assert.Fail("no built-in dump for " + slot);
                    return Array.Empty<byte>();
            }
        }

        [Test]
        public void SixSlots_OneForEachChipTheMachineReads_AllOptional()
        {
            MachineRomAttribute[] slots = Slots();
            Assert.That(slots.Length, Is.EqualTo(6));
            string[] expected = { "u27", "u31", "u32", "u33", "u55", "u63" };
            for (int i = 0; i < expected.Length; i++)
            {
                MachineRomAttribute slot = Slot(expected[i]);
                Assert.That(slot.Required, Is.False, expected[i] + " is optional: the built-in dump is the fallback");
                Assert.That(slot.Files.Length, Is.GreaterThan(0), expected[i] + " names the files to look for");
                Assert.That(slot.Description, Is.Not.Empty);
            }
        }

        /// <summary>
        /// The slot's size and MD5 are those of the built-in dump, so a file that is the same dump
        /// verifies clean in the ROM Manager and any other file is reported.
        /// </summary>
        [Test]
        public void EachSlot_DescribesTheBuiltInDump()
        {
            MachineRomAttribute[] slots = Slots();
            for (int i = 0; i < slots.Length; i++)
            {
                byte[] embedded = Embedded(slots[i].Slot);
                Assert.That(slots[i].Sizes, Is.EqualTo(new[] { embedded.Length }), slots[i].Slot + " size");
                Assert.That(slots[i].Md5, Is.EqualTo(new[] { RomManager.ComputeMd5(embedded) }), slots[i].Slot + " md5");
            }
        }

        [Test]
        public void WithAnEmptyRomsFolder_EverySlotIsMissing_AndTheBuiltInDumpIsUsed()
        {
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            Assert.That(results.Count, Is.EqualTo(6));
            for (int i = 0; i < results.Count; i++)
            {
                Assert.That(results[i].State, Is.EqualTo(RomSlotState.Missing), results[i].Slot);
                byte[] embedded = Embedded(results[i].Slot);
                Assert.That(TDV2215Machine.ResolveRom(results, results[i].Slot, embedded), Is.SameAs(embedded), results[i].Slot + " falls back to the built-in dump");
            }
        }

        [Test]
        public void TheSameDumpInTheRomsFolder_VerifiesClean_AndIsUsed()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "u63.bin"), Tdv2215Roms.U63);

            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            RomSlotResult u63 = Find(results, "u63");
            Assert.That(u63.State, Is.EqualTo(RomSlotState.Resolved), u63.Message);
            byte[] resolved = TDV2215Machine.ResolveRom(results, "u63", Tdv2215Roms.U63);
            Assert.That(resolved, Is.Not.SameAs(Tdv2215Roms.U63), "the file's bytes are used, not the built-in array");
            Assert.That(resolved, Is.EqualTo(Tdv2215Roms.U63));
        }

        /// <summary>
        /// A file of the chip's size with other contents is reported as a checksum mismatch and the
        /// built-in dump stays: dropping a file in the folder cannot silently change the firmware.
        /// </summary>
        [Test]
        public void ADifferentFileOfTheChipsSize_IsReported_AndTheBuiltInDumpStays()
        {
            byte[] other = new byte[Tdv2215Roms.U63.Length];
            Array.Copy(Tdv2215Roms.U63, other, other.Length);
            other[0x5F << 4] = 0x00;
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "u63.bin"), other);

            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            Assert.That(Find(results, "u63").State, Is.EqualTo(RomSlotState.ChecksumMismatch));
            Assert.That(TDV2215Machine.ResolveRom(results, "u63", Tdv2215Roms.U63), Is.SameAs(Tdv2215Roms.U63));
        }

        /// <summary>
        /// The way to run a different dump: pick it as an override (the ROM Manager writes
        /// roms.override.json; the CLI passes it directly). An override is used as it is.
        /// </summary>
        [Test]
        public void AnOverride_PutsADifferentDumpIn()
        {
            byte[] other = new byte[Tdv2215Roms.U63.Length];
            Array.Copy(Tdv2215Roms.U63, other, other.Length);
            other[0x5F << 4] = 0x00;
            string path = Path.Combine(_home, "elsewhere.bin");
            File.WriteAllBytes(path, other);

            Dictionary<string, string> overrides = new Dictionary<string, string> { ["u63"] = path };
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), overrides, _home);
            Assert.That(Find(results, "u63").State, Is.EqualTo(RomSlotState.Overridden));
            Assert.That(TDV2215Machine.ResolveRom(results, "u63", Tdv2215Roms.U63), Is.EqualTo(other));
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
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "961127.82S131.u55"), Tdv2215Roms.U55);
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            RomSlotResult u55 = null!;
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Slot == "u55") u55 = results[i];
            }
            Assert.That(u55, Is.Not.Null);
            Assert.That(u55.State, Is.EqualTo(RomSlotState.Resolved), u55.Message);
            Assert.That(TDV2215Machine.ResolveRom(results, "u55", Tdv2215Roms.U55), Is.EqualTo(Tdv2215Roms.U55));
        }

        [Test]
        public void AFileOfTheWrongSize_IsReported_AndTheBuiltInDumpStays()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "u33.bin"), new byte[100]);
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(TDV2215Machine), romsRootOverride: _home);
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Slot == "u33")
                {
                    Assert.That(results[i].State, Is.EqualTo(RomSlotState.SizeMismatch));
                }
            }
            Assert.That(TDV2215Machine.ResolveRom(results, "u33", Tdv2215Roms.U33), Is.SameAs(Tdv2215Roms.U33));
        }
    }
}
