//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Verifies the override-file contract the ROM-config window relies on: the
    /// <c>roms.override.json</c> shape it writes (<c>{ "&lt;slot&gt;": "&lt;path&gt;" }</c>) is read
    /// back by <see cref="RomManager.Resolve(Type, IReadOnlyDictionary{string,string}, string)"/>
    /// and pins the chosen file for that slot.
    /// </summary>
    [TestFixture]
    public sealed class RomOverrideTests
    {
        /// <summary>The machine type under test (Apple II declares ROM slots).</summary>
        private static readonly Type MachineType = typeof(RetroCore.Machines.AppleII.AppleIIPlusMachine);

        /// <summary>A unique temp machine-home per test.</summary>
        private string _home = string.Empty;

        /// <summary>
        /// Creates a fresh temp machine-home.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "RetroCoreRomTest_" + TestContext.CurrentContext.Test.ID);
            if (Directory.Exists(_home))
            {
                Directory.Delete(_home, true);
            }

            Directory.CreateDirectory(_home);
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
                // Best-effort.
            }
        }

        /// <summary>
        /// A roms.override.json in the window's format pins the slot to the chosen file.
        /// </summary>
        [Test]
        public void Override_file_pins_the_chosen_rom()
        {
            MachineRomAttribute slot = FirstSlot();

            // A real file to point the override at (size/MD5 checks are advisory for overrides).
            string romPath = Path.Combine(_home, "chosen.rom");
            File.WriteAllBytes(romPath, new byte[256]);

            // Write exactly what RomConfigWindow writes: { "<slot>": "<absolute path>" }.
            Dictionary<string, string> map = new Dictionary<string, string> { { slot.Slot, romPath } };
            File.WriteAllText(Path.Combine(_home, RomManager.OverrideFileName),
                JsonSerializer.Serialize(map, new JsonSerializerOptions { WriteIndented = true }));

            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(MachineType, null, _home);
            RomSlotResult r = FindSlot(results, slot.Slot);

            Assert.That(r.State, Is.EqualTo(RomSlotState.Overridden), "the override file should pin this slot");
            Assert.That(r.ResolvedPath, Is.EqualTo(romPath));
        }

        /// <summary>
        /// Removing the override file (the "Auto" case) drops back to auto-resolution.
        /// </summary>
        [Test]
        public void No_override_file_means_auto()
        {
            MachineRomAttribute slot = FirstSlot();

            // No roms.override.json in the temp home → not Overridden (auto-resolves, here Missing
            // since the temp home has no ROMs).
            IReadOnlyList<RomSlotResult> results = RomManager.Resolve(MachineType, null, _home);
            RomSlotResult r = FindSlot(results, slot.Slot);

            Assert.That(r.State, Is.Not.EqualTo(RomSlotState.Overridden));
        }

        /// <summary>
        /// Gets the machine's first declared ROM slot.
        /// </summary>
        /// <returns>
        /// The first <see cref="MachineRomAttribute"/>.
        /// </returns>
        private static MachineRomAttribute FirstSlot()
        {
            object[] attrs = MachineType.GetCustomAttributes(typeof(MachineRomAttribute), inherit: true);
            Assert.That(attrs.Length, Is.GreaterThan(0), "Apple II should declare at least one ROM slot");
            return (MachineRomAttribute)attrs[0];
        }

        /// <summary>
        /// Finds a slot result by id.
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
        private static RomSlotResult FindSlot(IReadOnlyList<RomSlotResult> results, string slot)
        {
            for (int i = 0; i < results.Count; i++)
            {
                if (string.Equals(results[i].Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    return results[i];
                }
            }

            Assert.Fail("slot '" + slot + "' not found in results");
            return null!;
        }
    }
}
