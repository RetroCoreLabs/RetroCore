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

namespace RetroCore.Machines.AppleI.Tests
{
    /// <summary>
    /// Validates the required <c>[MachineRom("system")]</c> slot the Apple I declares for
    /// load-ROM-from-disk: an 8 KB image in the machine's ROMs folder resolves through
    /// <see cref="RomManager"/>, and the slot is required (the machine holds no ROM bytes of its
    /// own, so its absence is critical and the host tells the user).
    /// </summary>
    [TestFixture]
    public sealed class AppleIRomSlotTests
    {
        /// <summary>Apple I $E000-$FFFF ROM region size (8 KB).</summary>
        private const int RomBytes = 0x2000;

        /// <summary>A unique temp machine-home per test.</summary>
        private string _home = string.Empty;

        /// <summary>
        /// Creates a fresh temp machine-home with an empty ROMs subfolder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "AppleIRomSlotTest_" + TestContext.CurrentContext.Test.ID);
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
        /// An 8 KB ROM in the ROMs folder resolves the declared <c>system</c> slot.
        /// </summary>
        [Test]
        public void System_slot_resolves_external_rom()
        {
            string romPath = Path.Combine(_home, "ROMs", "apple1.rom");
            File.WriteAllBytes(romPath, new byte[RomBytes]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(AppleIMachine), null, _home), "system");

            Assert.That(slot, Is.Not.Null, "Apple I must declare a 'system' ROM slot");
            Assert.That(slot.IsSatisfied, Is.True, "an 8 KB apple1.rom should resolve the slot");
            Assert.That(slot.ResolvedPath, Does.EndWith("apple1.rom"));
            Assert.That(slot.Data.Length, Is.EqualTo(RomBytes));
        }

        /// <summary>
        /// With no ROM file present the slot is Missing and critical: the slot is required, there
        /// is no built-in ROM to run in its place.
        /// </summary>
        [Test]
        public void System_slot_is_required_when_absent()
        {
            RomSlotResult slot = Find(RomManager.Resolve(typeof(AppleIMachine), null, _home), "system");

            Assert.That(slot, Is.Not.Null);
            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.True, "the system ROM is required");
            Assert.That(slot.Message, Does.Contain("apple1.rom"), "the message names the file wanted");
            Assert.That(slot.Message, Does.Contain(Path.Combine(_home, "ROMs")), "the message names the folder searched");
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
