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

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// Validates the required Tiki-100 <c>[MachineRom]</c> slots: an 8 KB KONTIKI ROM in the ROMs
    /// folder resolves the <c>system</c> slot through <see cref="RomManager"/>, and both the
    /// <c>system</c> slot and the <c>prom</c> slot are required (the machine holds no ROM bytes of
    /// its own, so absence is critical and the host tells the user).
    /// </summary>
    [TestFixture]
    public sealed class Tiki100RomSlotTests
    {
        /// <summary>KONTIKI boot-ROM size (8 KB).</summary>
        private const int RomBytes = 0x2000;

        /// <summary>A unique temp machine-home per test.</summary>
        private string _home = string.Empty;

        /// <summary>
        /// Creates a fresh temp machine-home with an empty ROMs subfolder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "Tiki100RomSlotTest_" + TestContext.CurrentContext.Test.ID);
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
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "kontiki.rom"), new byte[RomBytes]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(Tiki100Machine), null, _home), "system");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.ResolvedPath, Does.EndWith("kontiki.rom"));
            Assert.That(slot.Data.Length, Is.EqualTo(RomBytes));
        }

        /// <summary>
        /// With no ROM file present the slot is Missing and critical: it is required, there is no
        /// built-in ROM to run in its place.
        /// </summary>
        [Test]
        public void System_slot_is_required_when_absent()
        {
            RomSlotResult slot = Find(RomManager.Resolve(typeof(Tiki100Machine), null, _home), "system");

            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.True);
            Assert.That(slot.Message, Does.Contain("kontiki.rom"), "the message names the file wanted");
            Assert.That(slot.Message, Does.Contain(Path.Combine(_home, "ROMs")), "the message names the folder searched");
        }

        /// <summary>
        /// With no PROM file present the <c>prom</c> slot is Missing and critical too.
        /// </summary>
        [Test]
        public void Prom_slot_is_required_when_absent()
        {
            RomSlotResult slot = Find(RomManager.Resolve(typeof(Tiki100Machine), null, _home), "prom");

            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.True);
            Assert.That(slot.Message, Does.Contain("53ls140.u4"), "the message names the file wanted");
        }

        /// <summary>
        /// A 256-byte file with other contents than the 53LS140 PROM is refused by its checksum.
        /// </summary>
        [Test]
        public void Prom_slot_refuses_a_file_with_the_wrong_checksum()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "53ls140.u4"), new byte[0x100]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(Tiki100Machine), null, _home), "prom");

            Assert.That(slot.State, Is.EqualTo(RomSlotState.ChecksumMismatch));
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
