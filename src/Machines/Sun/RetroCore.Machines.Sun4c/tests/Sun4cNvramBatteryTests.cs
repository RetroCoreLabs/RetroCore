//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// The MK48T02 of every Sun-4c keeps its contents between runs, as its battery does.
    /// </summary>
    /// <remarks>
    /// The PROM keeps its settings (<c>boot-device</c>, <c>diag-switch?</c>) in this chip, so a machine
    /// that loses them starts from the network at every power-on.
    /// </remarks>
    [TestFixture]
    public class Sun4cNvramBatteryTests
    {
        private const int IdpromOffset = 0x7D8;
        private const int IdpromSize = 32;

        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "Sun4cNvramBatteryTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, recursive: true);
        }

        [TestCase("ss1")]
        [TestCase("ss1+")]
        [TestCase("ss2")]
        [TestCase("ipc")]
        [TestCase("ipx")]
        public void Settings_AndIdprom_SurviveThePowerOff(string config)
        {
            Sun4cMachine first = new Sun4cMachine(config);
            byte[] idprom = first.Nvram.NvramData.AsSpan(IdpromOffset, IdpromSize).ToArray();
            first.NvramDirectoryOverride = _folder;
            first.Nvram.Write(0x0000, 0x88);   // stores as the PROM makes them
            first.Nvram.Write(0x02A0, 0x64);
            first.SaveNonVolatileMemory();
            Assert.That(File.Exists(Path.Combine(_folder, config + "-mk48t02.bin")), Is.True, "one file per model");

            Sun4cMachine second = new Sun4cMachine(config);
            Assert.That(second.Nvram.NvramData[0x0000], Is.EqualTo(0x00), "no battery in this test run until the folder is set");
            second.NvramDirectoryOverride = _folder;
            second.LoadNonVolatileMemory();
            second.Reset();
            Assert.That(second.Nvram.NvramData[0x0000], Is.EqualTo(0x88));
            Assert.That(second.Nvram.NvramData[0x02A0], Is.EqualTo(0x64));
            Assert.That(second.Nvram.NvramData.AsSpan(IdpromOffset, IdpromSize).ToArray(), Is.EqualTo(idprom));
        }

        // The program that runs is one branch to itself. Nobody stops the machine or asks for a save.
        [TestCase("ss1")]
        [TestCase("ss1+")]
        [TestCase("ss2")]
        [TestCase("ipc")]
        [TestCase("ipx")]
        public void ASettingsChange_ReachesItsFile_WhileTheMachineRuns(string config)
        {
            byte[] prom = new byte[16];
            prom[0] = 0x10;     // ba .
            prom[1] = 0x80;
            prom[4] = 0x01;     // nop
            Sun4cMachine machine = new Sun4cMachine(config, prom);
            machine.NvramDirectoryOverride = _folder;
            machine.NvramAutoSaveTickInterval = 10_000;
            string file = Path.Combine(_folder, config + "-mk48t02.bin");
            machine.Reset();
            machine.Run(20_000);
            File.Delete(file);
            Assert.That(machine.GetNonVolatileMemories()[0].NvramDirty, Is.False, "nothing changes the settings by itself");

            machine.Nvram.Write(0x02A0, 0x64);
            machine.Run(5_000);
            Assert.That(File.Exists(file), Is.False, "not at every change");
            machine.Run(10_000);

            Assert.That(File.Exists(file), Is.True, "saved while it runs");
            Assert.That(File.ReadAllBytes(file)[0x02A0], Is.EqualTo(0x64));
        }

        // The program's Reset and Power Cycle.
        [TestCase("ss1")]
        [TestCase("ss1+")]
        [TestCase("ss2")]
        [TestCase("ipc")]
        [TestCase("ipx")]
        public void Reset_AndPowerCycle_KeepTheSettings(string config)
        {
            Sun4cMachine machine = new Sun4cMachine(config);
            machine.Nvram.Write(0x02A0, 0x64);

            machine.Reset();
            Assert.That(machine.Nvram.NvramData[0x02A0], Is.EqualTo(0x64), "reset");
            machine.ColdReset();
            Assert.That(machine.Nvram.NvramData[0x02A0], Is.EqualTo(0x64), "power cycle");
        }
    }
}
