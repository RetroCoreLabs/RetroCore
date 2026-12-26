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
    /// through <see cref="RomManager"/> so it overrides the embedded 13apr prototype array, and — because
    /// every slot is <c>Required = false</c> — an absent image is NOT critical (the machine still boots
    /// on the embedded fallback). BuildComponents feeds these resolved bytes into the MMU / display.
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
        public void Absent_rom_is_not_critical_because_the_machine_falls_back_to_the_embedded_set()
        {
            // Empty ROMs folder — the slot is Missing but NOT critical (Required = false), so Start is
            // never blocked: the machine boots on the embedded 13apr prototype array.
            RomSlotResult slot = Find(RomManager.Resolve(typeof(CommodoreLcdMachine), null, _home), "kernal");

            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.False);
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
