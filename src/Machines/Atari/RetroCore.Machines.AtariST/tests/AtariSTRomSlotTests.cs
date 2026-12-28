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

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Validates the Atari ST <c>[MachineRom("os")]</c> slot: an OS ROM image in the ROMs folder
    /// resolves through <see cref="RomManager"/>, and a required-but-absent slot is reported critical.
    /// </summary>
    [TestFixture]
    public sealed class AtariSTRomSlotTests
    {
        /// <summary>EmuTOS / TOS-2.x image size (256 KB).</summary>
        private const int TosBytes = 262144;

        /// <summary>A unique temp machine-home per test.</summary>
        private string _home = string.Empty;

        /// <summary>
        /// Creates a fresh temp machine-home with an empty ROMs subfolder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "AtariSTRomSlotTest_" + TestContext.CurrentContext.Test.ID);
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
        /// An EmuTOS image in the ROMs folder resolves the declared <c>os</c> slot.
        /// </summary>
        [Test]
        public void Os_slot_resolves_external_rom()
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "emutos.img"), new byte[TosBytes]);

            RomSlotResult slot = Find(RomManager.Resolve(typeof(AtariSTMachine), null, _home), "os");

            Assert.That(slot.IsSatisfied, Is.True);
            Assert.That(slot.ResolvedPath, Does.EndWith("emutos.img"));
            Assert.That(slot.Data.Length, Is.EqualTo(TosBytes));
        }

        /// <summary>
        /// The OS ROM is required, so an absent slot is reported critical (blocks Start).
        /// </summary>
        [Test]
        public void Os_slot_is_critical_when_absent()
        {
            RomSlotResult slot = Find(RomManager.Resolve(typeof(AtariSTMachine), null, _home), "os");

            Assert.That(slot.State, Is.EqualTo(RomSlotState.Missing));
            Assert.That(slot.IsCritical, Is.True);
        }

        /// <summary>
        /// The machine keeps the outcome of its ROM search, so the host can show a missing ROM and
        /// the ROM settings can show the file in use. The Mega ST looks its own slot up.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        [TestCase(typeof(AtariSTMachine))]
        [TestCase(typeof(AtariMegaSTMachine))]
        public void TheMachineReportsItsRom(Type model)
        {
            AtariSTMachine machine = (AtariSTMachine)Activator.CreateInstance(model)!;
            RomSlotResult expected = Find(RomManager.Resolve(model), "os");

            RomSlotResult reported = Find(machine.RomReport, "os");

            Assert.That(reported.State, Is.EqualTo(expected.State));
            Assert.That(reported.ResolvedPath, Is.EqualTo(expected.ResolvedPath));
            Assert.That(machine.HasMissingRequiredRoms, Is.EqualTo(expected.IsCritical));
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
