//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

using RetroCore.Chips.Mostek;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The MK48T08 of the LX, Classic, SS5 and SS4 keeps its contents between runs, as its battery does.
    /// </summary>
    /// <remarks>
    /// The PROM keeps its settings (<c>boot-device</c>, <c>diag-switch?</c>) in this chip, so a machine
    /// that loses them starts from the network at every power-on.
    /// </remarks>
    [TestFixture]
    public class Sun4mMicroSparcNvramBatteryTests
    {
        private const int IdpromOffset = 0x1FD8;
        private const int IdpromSize = 32;

        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "Sun4mMicroSparcNvramBatteryTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, recursive: true);
        }

        [TestCase("lx")]
        [TestCase("classic")]
        [TestCase("ss5")]
        [TestCase("ss4")]
        public void Settings_AndIdprom_SurviveThePowerOff(string config)
        {
            MachineBase first = Make(config);
            byte[] idprom = NvramOf(first).NvramData.AsSpan(IdpromOffset, IdpromSize).ToArray();
            first.NvramDirectoryOverride = _folder;
            NvramOf(first).Write(0x0000, 0x88);   // stores as the PROM makes them
            NvramOf(first).Write(0x02A0, 0x64);
            first.SaveNonVolatileMemory();
            Assert.That(File.Exists(Path.Combine(_folder, config + "-mk48t08.bin")), Is.True, "one file per model");

            MachineBase second = Make(config);
            Assert.That(NvramOf(second).NvramData[0x0000], Is.EqualTo(0x00), "no battery in this test run until the folder is set");
            second.NvramDirectoryOverride = _folder;
            second.LoadNonVolatileMemory();
            second.Reset();
            Assert.That(NvramOf(second).NvramData[0x0000], Is.EqualTo(0x88));
            Assert.That(NvramOf(second).NvramData[0x02A0], Is.EqualTo(0x64));
            Assert.That(NvramOf(second).NvramData.AsSpan(IdpromOffset, IdpromSize).ToArray(), Is.EqualTo(idprom));
        }

        // The program that runs is one branch to itself. Nobody stops the machine or asks for a save.
        [TestCase("lx")]
        [TestCase("classic")]
        [TestCase("ss5")]
        [TestCase("ss4")]
        public void ASettingsChange_ReachesItsFile_WhileTheMachineRuns(string config)
        {
            MachineBase machine = Make(config);
            machine.NvramDirectoryOverride = _folder;
            machine.NvramAutoSaveTickInterval = 10_000;
            string file = Path.Combine(_folder, config + "-mk48t08.bin");
            machine.Reset();
            machine.Run(20_000);
            File.Delete(file);
            Assert.That(machine.GetNonVolatileMemories()[0].NvramDirty, Is.False, "nothing changes the settings by itself");

            NvramOf(machine).Write(0x02A0, 0x64);
            machine.Run(5_000);
            Assert.That(File.Exists(file), Is.False, "not at every change");
            machine.Run(10_000);

            Assert.That(File.Exists(file), Is.True, "saved while it runs");
            Assert.That(File.ReadAllBytes(file)[0x02A0], Is.EqualTo(0x64));
        }

        // The program's Reset and Power Cycle.
        [TestCase("lx")]
        [TestCase("classic")]
        [TestCase("ss5")]
        [TestCase("ss4")]
        public void Reset_AndPowerCycle_KeepTheSettings(string config)
        {
            MachineBase machine = Make(config);
            NvramOf(machine).Write(0x02A0, 0x64);

            machine.Reset();
            Assert.That(NvramOf(machine).NvramData[0x02A0], Is.EqualTo(0x64), "reset");
            machine.ColdReset();
            Assert.That(NvramOf(machine).NvramData[0x02A0], Is.EqualTo(0x64), "power cycle");
        }

        private static MachineBase Make(string config)
        {
            byte[] prom = new byte[config == "ss4" ? 512 * 1024 : 256 * 1024];
            prom[0] = 0x10;     // ba .
            prom[1] = 0x80;
            prom[4] = 0x01;     // nop
            return config switch
            {
                "lx" => new Sun4mLxMachine(prom),
                "classic" => new Sun4mClassicMachine(prom),
                "ss5" => new Sun4mSs5Machine(prom),
                "ss4" => new Sun4mSS4Machine(prom),
                _ => throw new ArgumentException("no such model", nameof(config)),
            };
        }

        private static Mostek48T08 NvramOf(MachineBase machine)
        {
            return machine is Sun4mMicroSparcMachine one ? one.Nvram : ((Sun4mMicroSparc2Machine)machine).Nvram;
        }
    }
}
