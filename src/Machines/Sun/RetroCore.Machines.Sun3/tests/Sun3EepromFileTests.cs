//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.IO;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// The Sun-3 EEPROM keeps its settings: they reach their file while the machine runs, and the
    /// next machine of that model has them.
    /// </summary>
    /// <remarks>
    /// Until 2026-12-28 every start filled the EEPROM with the factory settings and nothing was
    /// saved. What the factory settings are is in <see cref="Sun3MachineEepromSeedTests"/>.
    /// </remarks>
    [TestFixture]
    public class Sun3EepromFileTests
    {
        private const uint EepromBase = 0x0004_0000;
        private const uint MemoryToTest = 0x015;    // eed_memtest
        private const uint Console = 0x01F;         // eed_console
        private const byte OnScreen = 0x00;         // EED_CONS_BW
        private const byte OnSerialPortA = 0x10;    // EED_CONS_TTYA

        private string _folder = "";

        [SetUp]
        public void MakeFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "sun3-eeprom-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void RemoveFolder()
        {
            Directory.Delete(_folder, recursive: true);
        }

        // The program that runs is one branch to itself. Nobody stops the machine or asks for a save.
        [TestCase("50")]
        [TestCase("60")]
        [TestCase("75")]
        [TestCase("110")]
        [TestCase("140")]
        [TestCase("160")]
        [TestCase("260")]
        public void ASettingsChange_ReachesItsFile_WhileTheMachineRuns(string config)
        {
            string file = Path.Combine(_folder, "sun3-" + config + "-eeprom.bin");
            Sun3Machine first = new Sun3Machine(config, LoopProm()) { NvramDirectoryOverride = _folder };
            first.NvramAutoSaveTickInterval = 10_000;
            first.Reset();
            Assert.That(first.Run(20_000), Is.EqualTo(20_000));
            Assert.That(File.Exists(file), Is.False, "nothing changes the settings by itself");

            Write(first, MemoryToTest, 4);
            first.Run(5_000);
            Assert.That(File.Exists(file), Is.False, "not at every change");
            first.Run(10_000);

            Assert.That(File.Exists(file), Is.True, "saved while it runs");
            Assert.That(File.ReadAllBytes(file), Has.Length.EqualTo(0x800));

            Sun3Machine second = new Sun3Machine(config, LoopProm()) { NvramDirectoryOverride = _folder };
            Assert.That(second.LoadNonVolatileMemory(), Is.EqualTo(1));
            Assert.That(Read(second, MemoryToTest), Is.EqualTo(4), "the next machine has it");
        }

        [Test]
        public void Reset_AndPowerCycle_KeepTheSettings()
        {
            Sun3Machine machine = new Sun3Machine("60", LoopProm());
            Write(machine, MemoryToTest, 4);

            machine.Reset();
            Assert.That(Read(machine, MemoryToTest), Is.EqualTo(4), "reset");
            machine.ColdReset();
            Assert.That(Read(machine, MemoryToTest), Is.EqualTo(4), "power cycle");
        }

        // The display setting of this program puts the console where the screen card is. That must
        // not stay: the next start may have another card.
        [Test]
        public void TheConsoleOfTheDisplaySetting_IsNotSaved()
        {
            Sun3Machine first = new Sun3Machine("60", LoopProm()) { NvramDirectoryOverride = _folder };
            first.ConfigureFromArgs(new[] { "--display=none" });
            Assert.That(Read(first, Console), Is.EqualTo(OnSerialPortA));
            Write(first, MemoryToTest, 4);
            first.Stop();

            Sun3Machine second = new Sun3Machine("60", LoopProm()) { NvramDirectoryOverride = _folder };
            second.LoadNonVolatileMemory();
            Assert.That(Read(second, MemoryToTest), Is.EqualTo(4));
            Assert.That(Read(second, Console), Is.EqualTo(OnScreen), "the screen is there again");
        }

        // The console software chose is a setting like the others.
        [Test]
        public void TheConsoleSoftwareChose_IsSaved()
        {
            Sun3Machine first = new Sun3Machine("60", LoopProm()) { NvramDirectoryOverride = _folder };
            first.ConfigureFromArgs(new[] { "--display=bw" });
            Write(first, Console, OnSerialPortA);
            first.Stop();

            Sun3Machine second = new Sun3Machine("60", LoopProm()) { NvramDirectoryOverride = _folder };
            second.LoadNonVolatileMemory();
            Assert.That(Read(second, Console), Is.EqualTo(OnSerialPortA));
        }

        // A PROM with a stack pointer, a start address in the PROM and one branch to itself there.
        private static byte[] LoopProm()
        {
            byte[] prom = new byte[0x10000];
            prom[2] = 0x10;         // stack at 0x1000
            prom[4] = 0x0F;         // start at 0x0FEF0008, the PROM's own address
            prom[5] = 0xEF;
            prom[7] = 0x08;
            prom[8] = 0x60;         // bra.s *
            prom[9] = 0xFE;
            return prom;
        }

        private static byte Read(Sun3Machine machine, uint offset)
        {
            return machine.M68K.State.PhysicalBus!.ReadPhysical(EepromBase + offset, Sun3Machine.SpaceObio);
        }

        private static void Write(Sun3Machine machine, uint offset, byte value)
        {
            machine.M68K.State.PhysicalBus!.WritePhysical(EepromBase + offset, Sun3Machine.SpaceObio, value);
        }
    }
}
