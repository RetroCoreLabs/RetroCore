//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The compact Macs say which ROM they need: the ROM settings list a slot for each model, a
    /// missing ROM shows the host's missing-ROM notice, and a file the user picked is the one used.
    /// </summary>
    [TestFixture]
    public class MacRomSlotTests
    {
        private string _home = string.Empty;

        /// <summary>
        /// An empty machine folder for each test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "mac-rom-slot-" + Path.GetRandomFileName());
            Directory.CreateDirectory(Path.Combine(_home, "ROMs"));
        }

        /// <summary>
        /// Takes the folder away again.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_home, recursive: true);
        }

        [TestCase(typeof(Mac128Machine), 64)]
        [TestCase(typeof(Mac512Machine), 64)]
        [TestCase(typeof(MacClassicMachine), 128)]
        [TestCase(typeof(MacSEMachine), 256)]
        public void AMissingRom_IsReportedAsNeeded(Type model, int kilobytes)
        {
            MacClassicMachine machine = (MacClassicMachine)Activator.CreateInstance(model)!;
            LoadFrom(machine);

            Assert.That(machine.HasMissingRequiredRoms, Is.True, "the host shows its missing-ROM notice");
            Assert.That(machine.RomReport[0].Slot, Is.EqualTo("rom"));
            Assert.That(machine.RomReport[0].Description, Does.Contain(kilobytes + " KB"));
        }

        [TestCase(typeof(Mac128Machine), 64)]
        [TestCase(typeof(Mac512Machine), 64)]
        [TestCase(typeof(MacClassicMachine), 128)]
        [TestCase(typeof(MacSEMachine), 256)]
        public void ARomOfAnyName_FillsTheSlot(Type model, int kilobytes)
        {
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "my dump.rom"), new byte[kilobytes * 1024]);
            MacClassicMachine machine = (MacClassicMachine)Activator.CreateInstance(model)!;
            LoadFrom(machine);

            Assert.That(machine.IsRomLoaded, Is.True);
            Assert.That(machine.RomReport, Has.Count.EqualTo(1));
            Assert.That(machine.HasMissingRequiredRoms, Is.False);
        }

        [Test]
        public void TheFileTheUserPicked_IsTheOneUsed()
        {
            byte[] picked = new byte[128 * 1024];
            picked[0x1000] = 0x5A;
            string path = Path.Combine(_home, "picked.img");
            File.WriteAllBytes(path, picked);
            File.WriteAllBytes(Path.Combine(_home, "ROMs", "other.rom"), new byte[128 * 1024]);
            RomManager.SaveModelOverrides(typeof(MacClassicMachine), _home, new Dictionary<string, string> { ["rom"] = path });

            MacClassicMachine machine = new MacClassicMachine();
            LoadFrom(machine);

            Assert.That(machine.Bus.ReadMemory(0x401000), Is.EqualTo(0x5A));
            Assert.That(machine.RomReport[0].State, Is.EqualTo(RomSlotState.Overridden));
        }

        /// <summary>
        /// What the machine session does with a machine that gets its ROM after it is built.
        /// </summary>
        private void LoadFrom(MacClassicMachine machine)
        {
            machine.ReportDeferredRom(_home, machine.TryLoadRomFromDirectory(_home));
        }
    }
}
