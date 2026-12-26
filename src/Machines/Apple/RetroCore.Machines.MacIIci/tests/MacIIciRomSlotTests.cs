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

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Validates the Mac IIci <c>[MachineRom("rom")]</c> slot declared for the ROM Manager: a
    /// 512 KB PROM image in the ROMs folder resolves through <see cref="RomManager"/> (matched by
    /// size), and the required slot is reported critical when absent.
    /// </summary>
    [TestFixture]
    public sealed class MacIIciRomSlotTests
    {
        /// <summary>Mac IIci PROM size (512 KB).</summary>
        private const int RomBytes = 524288;

        /// <summary>A unique temp machine-home per test.</summary>
        private string _home = string.Empty;

        /// <summary>
        /// Creates a fresh temp machine-home with an empty ROMs subfolder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "MacIIciRomSlotTest_" + TestContext.CurrentContext.Test.ID);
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
        /// A 512 KB PROM in the ROMs folder resolves the declared <c>rom</c> slot (by size).
        /// </summary>
        [Test]
        public void Rom_slot_resolves_external_prom_by_size()
        {
            // A non-declared filename — resolution must still match on the 512 KB size.
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "MacIIci.ROM"), new byte[RomBytes]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(MacIIciMachine), null, _home), "rom");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.Data.Length, Is.EqualTo(RomBytes));
        }

        /// <summary>
        /// The PROM is required, so an absent slot is reported critical.
        /// </summary>
        [Test]
        public void Rom_slot_is_critical_when_absent()
        {
            RomSlotResult slot = Find(RomManager.Resolve(typeof(MacIIciMachine), null, _home), "rom");

            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.True);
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
