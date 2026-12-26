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

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Validates the <c>[MachineRom]</c> slots Dragon 32 / 64 declare for
    /// load-ROM-from-disk: ROM images in the ROMs folder resolve through
    /// <see cref="RomManager"/>, the BASIC ROM slots are required (the machines hold no ROM bytes
    /// of their own, so absence is critical and the host tells the user), and the DragonDOS
    /// cartridge ROM slot is optional (the machines start without it).
    /// </summary>
    [TestFixture]
    public sealed class DragonRomSlotTests
    {
        /// <summary>Dragon BASIC ROM size (16 KB).</summary>
        private const int RomBytes = 0x4000;

        /// <summary>A unique temp machine-home per test.</summary>
        private string _home = string.Empty;

        /// <summary>
        /// Creates a fresh temp machine-home with an empty ROMs subfolder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "DragonRomSlotTest_" + TestContext.CurrentContext.Test.ID);
            if (Directory.Exists(_home))
            {
                Directory.Delete(_home, true);
            }

            Directory.CreateDirectory(Path.Combine(_home, "ROMs"));
        }

        /// <summary>
        /// Removes the temp machine-home.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_home))
                {
                    Directory.Delete(_home, true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }

        /// <summary>
        /// A 16 KB ROM in the ROMs folder resolves the Dragon 32 <c>system</c> slot.
        /// </summary>
        [Test]
        public void Dragon32_system_slot_resolves_external_rom()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "dragon32.rom"), new byte[RomBytes]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(Dragon32Machine), null, _home), "system");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.ResolvedPath, Does.EndWith("dragon32.rom"));
            Assert.That(slot.Data.Length, Is.EqualTo(RomBytes));
        }

        /// <summary>
        /// The Dragon 32 <c>system</c> slot is required (absent = critical): there is no built-in
        /// ROM to run in its place. The message names the file wanted and the folder searched.
        /// </summary>
        [Test]
        public void Dragon32_system_slot_is_required_when_absent()
        {
            RomSlotResult slot = Find(RomManager.Resolve(typeof(Dragon32Machine), null, _home), "system");

            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.True, "the BASIC ROM is required");
            Assert.That(slot.Message, Does.Contain("dragon32.rom"), "the message names the file wanted");
            Assert.That(slot.Message, Does.Contain(Path.Combine(_home, "ROMs")), "the message names the folder searched");
        }

        /// <summary>
        /// Both Dragon 64 BASIC ROM slots are required when absent, and both models declare the
        /// DragonDOS cartridge ROM slot as optional.
        /// </summary>
        [Test]
        public void Dragon64_rom_slots_are_required_and_dragondos_is_optional_when_absent()
        {
            IReadOnlyList<RomSlotResult> d64 = RomManager.Resolve(typeof(Dragon64Machine), null, _home);
            IReadOnlyList<RomSlotResult> d32 = RomManager.Resolve(typeof(Dragon32Machine), null, _home);

            Assert.That(Find(d64, "ic17").IsCritical, Is.True, "IC17 is required");
            Assert.That(Find(d64, "ic18").IsCritical, Is.True, "IC18 is required");
            Assert.That(Find(d64, "ic18").Message, Does.Contain("dragon64ic18.rom"));
            Assert.That(Find(d64, "dragondos").State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(Find(d64, "dragondos").IsCritical, Is.False, "the Dragon 64 starts without DragonDOS");
            Assert.That(Find(d32, "dragondos").State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(Find(d32, "dragondos").IsCritical, Is.False, "the Dragon 32 starts without DragonDOS");
        }

        /// <summary>
        /// Dragon 64 declares both IC17 and IC18 slots, and an IC17 image resolves.
        /// </summary>
        [Test]
        public void Dragon64_declares_ic17_and_ic18_and_resolves_ic17()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "dragon64ic17.rom"), new byte[RomBytes]);

            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(typeof(Dragon64Machine), null, _home);

            RomSlotResult ic17 = Find(results, "ic17");
            RomSlotResult ic18 = Find(results, "ic18");

            Assert.That(ic17.IsSatisfied, Is.True);
            Assert.That(ic17.ResolvedPath, Does.EndWith("dragon64ic17.rom"));
            Assert.That(ic18, Is.Not.Null, "Dragon 64 must declare an 'ic18' slot too");
            Assert.That(ic17.IsCritical, Is.False, "a slot with a good file is not critical");
            Assert.That(ic18.IsCritical, Is.True, "IC18 has no file here and is required");
        }

        /// <summary>
        /// Finds a slot result by id, or fails the test.
        /// </summary>
        /// <param name="results">
        /// The resolution results.
        /// </param>
        /// <param name="slot">
        /// The slot id.
        /// </param>
        /// <returns>
        /// The matching result.
        /// </returns>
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
