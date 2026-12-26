//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Validates the Commodore LCD's <c>[MachineRom]</c> slots: a matching-size ROM image dropped in the
    /// per-machine ROMs folder (<c>&lt;Documents&gt;\RetroCore\Machines\CommodoreLCD\ROMs</c>) resolves
    /// through <see cref="RomManager"/>, and — because every slot is <c>Required = true</c> and there are
    /// no ROM bytes in the code — an absent image IS critical (the slot is reported missing and the ROM
    /// is empty). BuildComponents feeds these resolved bytes into the MMU / display.
    /// </summary>
    [TestFixture]
    public sealed class CommodoreLcdRomSlotTests
    {
        /// <summary>The four 32 KB application / KERNAL sockets (U102-U105).</summary>
        private const int AppRomBytes = 32768;

        /// <summary>The 4 KB LCD character-generator ROM (U16).</summary>
        private const int CharRomBytes = 4096;

        private string _home = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "CommodoreLcdRomSlotTest_" + TestContext.CurrentContext.Test.ID);
            if (Directory.Exists(_home)) Directory.Delete(_home, true);
            Directory.CreateDirectory(Path.Combine(_home, "ROMs"));
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_home)) Directory.Delete(_home, true);
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }

        [Test]
        public void Kernal_slot_resolves_an_external_rom_from_the_ROMs_folder()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "kizapr-u102.bin"), new byte[AppRomBytes]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(CommodoreLcdMachine), null, _home), "kernal");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.ResolvedPath, Does.EndWith("kizapr-u102.bin"));
            Assert.That(slot.Data.Length, Is.EqualTo(AppRomBytes));
        }

        [Test]
        public void Character_slot_resolves_an_external_rom_from_the_ROMs_folder()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "lcd-char-rom-u16.bin"), new byte[CharRomBytes]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(CommodoreLcdMachine), null, _home), "character");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.Data.Length, Is.EqualTo(CharRomBytes));
        }

        [Test]
        public void Absent_rom_is_critical_because_there_is_no_embedded_set_to_fall_back_to()
        {
            // Empty ROMs folder — every slot is Missing AND critical (Required = true): the machine
            // holds no ROM bytes of its own, so the host must tell the user which file to put where.
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(CommodoreLcdMachine), null, _home);
            string[] slots = { "kernal", "applications", "wordprocessor", "spreadsheet", "character" };
            Assert.That(results.Count, Is.EqualTo(slots.Length));
            for (int i = 0; i < slots.Length; i++)
            {
                RomSlotResult slot = Find(results, slots[i]);
                Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing), slots[i]);
                Assert.That(slot.IsCritical, Is.True, slots[i]);
            }
        }

        private static RomSlotResult Find(IReadOnlyList<RomSlotResult> results, string slot)
        {
            for (int i = 0; i < results.Count; i++)
            {
                if (string.Equals(results[i].Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    return results[i];
                }
            }

            Assert.Fail("slot '" + slot + "' not declared");
            return null!;
        }
    }
}
