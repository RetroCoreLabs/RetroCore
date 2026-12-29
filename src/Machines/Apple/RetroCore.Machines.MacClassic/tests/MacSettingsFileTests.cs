//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Macintosh.Tests;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The settings in the clock chip of the compact Macintoshes, which a battery keeps: they reach
    /// their file while the machine runs, and the next machine of that model has them.
    /// </summary>
    /// <remarks>
    /// Until 2026-12-28 these models had no such file: the chip was not named to the framework.
    /// </remarks>
    [TestFixture]
    public class MacSettingsFileTests
    {
        // Commands of the clock chip (Inside Macintosh, volume III, page III-38).
        private const byte WriteProtect = 0b0011_0101;
        private const byte WriteRam00 = 0b0100_0001;
        private const byte ReadRam00 = 0b1100_0001;

        // Where the machine keeps the byte the commands above call RAM $00.
        private const int Ram00InFile = 0x10;

        // Plain RAM for the program of these tests, one branch to itself.
        private const uint Program = 0x1000;

        // The low-memory copy of the settings, and the byte that says they are valid (Inside
        // Macintosh, volume II, chapter 13: SysParam and SPValid, $A8).
        private const uint SysParam = 0x1F8;
        private const byte Valid = 0xA8;

        private string _folder = "";

        [SetUp]
        public void MakeFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "mac-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void RemoveFolder()
        {
            Directory.Delete(_folder, recursive: true);
        }

        // Nobody stops the machine or asks for a save.
        [TestCase("128", "pram-mac128.bin")]
        [TestCase("512", "pram-mac512.bin")]
        [TestCase("Plus", "pram-macclassic.bin")]
        [TestCase("SE", "pram-macse.bin")]
        public void ASettingsChange_ReachesItsFile_WhileTheMachineRuns(string model, string fileName)
        {
            string file = Path.Combine(_folder, fileName);
            MacClassicMachine first = new MacClassicMachine(model) { NvramDirectoryOverride = _folder };
            first.NvramAutoSaveTickInterval = 10_000;
            StartLoop(first);
            first.Run(20_000);
            Assert.That(File.Exists(file), Is.False, "nothing changes the settings by itself");

            MacClockChipLines.Write(first, WriteProtect, 0x00);
            MacClockChipLines.Write(first, WriteRam00, 0x5C);
            first.Run(5_000);
            Assert.That(File.Exists(file), Is.False, "not at every change");
            first.Run(10_000);

            Assert.That(File.Exists(file), Is.True, "saved while it runs");
            Assert.That(File.ReadAllBytes(file)[Ram00InFile], Is.EqualTo(0x5C));

            MacClassicMachine second = new MacClassicMachine(model) { NvramDirectoryOverride = _folder };
            Assert.That(second.LoadNonVolatileMemory(), Is.EqualTo(1));
            Assert.That(MacClockChipLines.Read(second, ReadRam00), Is.EqualTo(0x5C), "the next machine has it");
        }

        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        [TestCase("SE")]
        public void Reset_AndPowerCycle_KeepTheSettings(string model)
        {
            MacClassicMachine machine = new MacClassicMachine(model);
            MacClockChipLines.Write(machine, WriteProtect, 0x00);
            MacClockChipLines.Write(machine, WriteRam00, 0x5C);

            machine.Reset();
            Assert.That(MacClockChipLines.Read(machine, ReadRam00), Is.EqualTo(0x5C), "reset");
            machine.ColdReset();
            Assert.That(MacClockChipLines.Read(machine, ReadRam00), Is.EqualTo(0x5C), "power cycle");
        }

        // The ROM itself, twice: the first start finds no settings and writes its own, the second
        // start, on another machine, takes what the file holds and writes nothing.
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        [TestCase("SE")]
        public void TheRom_TakesTheSettingsOfTheLastMachine(string model)
        {
            byte[] rom = FindRom(model);
            MacClassicMachine first = StartWithRom(model, rom);
            Assert.That(ReadByte(first, SysParam), Is.EqualTo(Valid), "the ROM wrote valid settings");
            byte volume = (byte)(first.RTC.ReadPRAM(0x08) ^ 0x05);
            MacClockChipLines.Write(first, WriteProtect, 0x00);
            MacClockChipLines.Write(first, 0b0010_0001, volume);     // RAM $10: SPVolCtl
            first.Stop();

            MacClassicMachine second = StartWithRom(model, rom);

            Assert.That(ReadByte(second, SysParam), Is.EqualTo(Valid));
            Assert.That(ReadByte(second, SysParam + 16), Is.EqualTo(volume), "SPVolCtl, the sound volume");
            Assert.That(second.GetNonVolatileMemories()[0].NvramDirty, Is.False, "valid settings are not written again");
        }

        // The ROM's own routines set the date and the settings, read them back and compare.
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        [TestCase("SE")]
        public void TheRom_SetsAndReadsTheDateAndTheSettings(string model)
        {
            MacClassicMachine machine = StartWithRom(model, FindRom(model));
            // With the time of the host the chip would never answer with the time that was set.
            machine.RTC.UseHostClock = false;

            MacRomClockCalls.SetAndReadTheDateAndTheSettings(machine, machine.Cpu68000, machine.Bus, machine.RTC);
        }

        // The chip counts, and its one-second line makes the ROM count with it.
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        [TestCase("SE")]
        public void TheClockTheDateAndTheTicks_GoAtTheirRate(string model)
        {
            MacClassicMachine machine = StartWithRom(model, FindRom(model));

            MacRomClockCalls.LetTenSecondsPass(machine, machine.Cpu68000, machine.Bus, machine.RTC);
        }

        private static byte[] FindRom(string model)
        {
            string roms = RetroCorePaths.GetMachineRomsRoot("Macintosh");
            if (!MacRomLoader.TryLoadRomByChecksum(roms, MacRomLoader.GetExpectedChecksum(model), out byte[] rom))
            {
                Assert.Ignore("The ROM of the Macintosh " + model + " is not in " + roms + ".");
            }
            return rom;
        }

        private MacClassicMachine StartWithRom(string model, byte[] rom)
        {
            MacClassicMachine machine = new MacClassicMachine(model) { NvramDirectoryOverride = _folder };
            machine.LoadNonVolatileMemory();
            Assert.That(machine.LoadRom(rom), Is.True);
            machine.Reset();
            // The Plus and the SE test 4 MB of memory first; 30 million instructions reach the
            // question-mark disk on every model.
            for (int i = 0; i < 30; i++) machine.Run(1_000_000);
            return machine;
        }

        private static byte ReadByte(MacClassicMachine machine, uint address)
        {
            return machine.Bus.ReadMemory(address);
        }

        private static void StartLoop(MacClassicMachine machine)
        {
            machine.Bus.WriteMemory(Program, 0x60);     // bra.s *
            machine.Bus.WriteMemory(Program + 1, 0xFE);
            machine.Cpu68000.State.PC = Program;
        }
    }
}
