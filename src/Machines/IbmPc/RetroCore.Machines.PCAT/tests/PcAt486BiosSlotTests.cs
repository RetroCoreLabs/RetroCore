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

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The 486 AT's <c>bios</c> ROM slot does not take a 286 BIOS by its file name.
    /// </summary>
    /// <remarks>
    /// The 286, 386 and 486 share one <c>PCAT/ROMs</c> folder, and there <c>bios.rom</c> is the
    /// Award 286 BIOS (MD5 <c>44e1dfa456043bed47a1a2907bd3bfee</c>, PCAT README). The 486 slot
    /// used to list <c>bios.rom</c>, so without <c>BIOS-bochs-latest.rom</c> the 486 would have
    /// booted the 286 BIOS without a word. Now the 486 does not look at that name, and a missing
    /// 486 BIOS is a required ROM the host reports as missing.
    /// </remarks>
    [TestFixture]
    public sealed class PcAt486BiosSlotTests
    {
        /// <summary>A unique temp machine-home per test.</summary>
        private string _home = string.Empty;

        /// <summary>
        /// Creates a fresh temp machine-home with an empty ROMs subfolder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "PcAt486BiosSlotTest_" + TestContext.CurrentContext.Test.ID);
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
            if (Directory.Exists(_home))
            {
                Directory.Delete(_home, true);
            }
        }

        /// <summary>
        /// With only <c>bios.rom</c> (the 286 BIOS's name) in the folder, the 486 BIOS slot is
        /// missing and critical, not satisfied by the 286 file.
        /// </summary>
        [Test]
        public void A_286_bios_named_bios_rom_does_not_satisfy_the_486_slot()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "bios.rom"), new byte[65536]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(PcAt486Machine), null, _home), "bios");

            Assert.That(slot.IsSatisfied, Is.False, "the 486 must not pick up bios.rom: " + slot.ResolvedPath);
            Assert.That(slot.IsCritical, Is.True, "a missing 486 BIOS must be reported as a missing required ROM");
        }

        /// <summary>
        /// The Bochs BIOS under its own name still satisfies the slot.
        /// </summary>
        [Test]
        public void The_bochs_bios_satisfies_the_486_slot()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "bios.rom"), new byte[65536]);
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "BIOS-bochs-latest.rom"), new byte[131072]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(PcAt486Machine), null, _home), "bios");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.ResolvedPath, Does.EndWith("BIOS-bochs-latest.rom"));
        }

        /// <summary>
        /// Finds a slot result by id, or fails the test.
        /// </summary>
        /// <param name="results">The resolution results.</param>
        /// <param name="slot">The slot id.</param>
        /// <returns>The matching result.</returns>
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
