//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The SS10 / SS20 MK48T08 keeps its contents between runs, as its battery does: the Sun
    /// PROM's configuration area (offset 0, checksum in byte 0) is still there at the next power-on.
    /// Measured 2026-11-17 with Prom_NvramAcrossTwoBoots: with an empty area the PROM prints
    /// "Incorrect configuration checksum; Setting NVRAM parameters to default values" and writes
    /// its defaults; a second boot on the area it wrote passes the check.
    /// </summary>
    [TestFixture]
    public class Sun4mSuperSparcNvramBatteryTests
    {
        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "sun4m-nvram-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, recursive: true);
        }

        [TestCase("ss10")]
        [TestCase("ss20")]
        public void ConfigurationArea_SurvivesThePowerOff(string config)
        {
            Sun4mMachine first = new Sun4mMachine(config, new byte[1024 * 1024]);
            first.NvramDirectoryOverride = _folder;
            first.Nvram.Write(0x0000, 0x88);   // a store as the PROM makes it
            first.Nvram.Write(0x02A0, 0x64);
            first.SaveNonVolatileMemory();
            Assert.That(File.Exists(Path.Combine(_folder, config + "-mk48t08.bin")), Is.True);

            Sun4mMachine second = new Sun4mMachine(config, new byte[1024 * 1024]);
            Assert.That(second.Nvram.NvramData[0x0000], Is.EqualTo(0x00), "no battery in this test run until the folder is set");
            second.NvramDirectoryOverride = _folder;
            second.LoadNonVolatileMemory();
            Assert.That(second.Nvram.NvramData[0x0000], Is.EqualTo(0x88));
            Assert.That(second.Nvram.NvramData[0x02A0], Is.EqualTo(0x64));
        }

        // The program that runs is one branch to itself. Nobody stops the machine or asks for a save.
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void ASettingsChange_ReachesItsFile_WhileTheMachineRuns(string config)
        {
            byte[] prom = new byte[1024 * 1024];
            prom[0] = 0x10;     // ba .
            prom[1] = 0x80;
            prom[4] = 0x01;     // nop
            Sun4mMachine machine = new Sun4mMachine(config, prom);
            machine.NvramDirectoryOverride = _folder;
            machine.NvramAutoSaveTickInterval = 10_000;
            string file = Path.Combine(_folder, config + "-mk48t08.bin");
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
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void Reset_AndPowerCycle_KeepTheSettings(string config)
        {
            Sun4mMachine machine = new Sun4mMachine(config, new byte[1024 * 1024]);
            machine.Nvram.Write(0x02A0, 0x64);

            machine.Reset();
            Assert.That(machine.Nvram.NvramData[0x02A0], Is.EqualTo(0x64), "reset");
            machine.ColdReset();
            Assert.That(machine.Nvram.NvramData[0x02A0], Is.EqualTo(0x64), "power cycle");
        }

        [Test]
        public void EachModel_KeepsItsOwnFile()
        {
            Sun4mMachine ss10 = new Sun4mMachine("ss10", new byte[1024 * 1024]);
            ss10.NvramDirectoryOverride = _folder;
            ss10.Nvram.Write(0x0000, 0xEE);
            ss10.SaveNonVolatileMemory();

            Sun4mMachine ss20 = new Sun4mMachine("ss20", new byte[1024 * 1024]);
            ss20.NvramDirectoryOverride = _folder;
            ss20.LoadNonVolatileMemory();
            Assert.That(ss20.Nvram.NvramData[0x0000], Is.EqualTo(0x00));
        }

        [Test]
        public void Idprom_StaysTheModels_AfterARestoreAndReset()
        {
            Sun4mMachine first = new Sun4mMachine("ss20", new byte[1024 * 1024]);
            byte[] idprom = new byte[32];
            Array.Copy(first.Nvram.NvramData, 0x1FD8, idprom, 0, 32);
            first.NvramDirectoryOverride = _folder;
            first.Nvram.Write(0x0000, 0x88);
            first.SaveNonVolatileMemory();

            Sun4mMachine second = new Sun4mMachine("ss20", new byte[1024 * 1024]);
            second.NvramDirectoryOverride = _folder;
            second.LoadNonVolatileMemory();
            second.Reset();
            Assert.That(second.Nvram.NvramData[0x0000], Is.EqualTo(0x88));
            for (int i = 0; i < 32; i++)
            {
                Assert.That(second.Nvram.NvramData[0x1FD8 + i], Is.EqualTo(idprom[i]), $"IDPROM byte {i}");
            }
        }
    }
}
