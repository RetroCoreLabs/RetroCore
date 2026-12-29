//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Machines.Sun2.Tests.Fixtures;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// The 56 bits of RAM in the Sun-2's clock chip, which a battery keeps: they reach their file
    /// while the machine runs, and the next machine of that model has them.
    /// </summary>
    /// <remarks>
    /// Until 2026-12-28 they were lost each time the program ended.
    /// </remarks>
    [TestFixture]
    public class Sun2ClockRamFileTests
    {
        // Register 10 of the chip, its RAM for the seconds; registers are two bytes apart. Reached
        // the way the processor reaches the clock: in the board's I/O space (Sun-2 Architecture
        // Manual, section 6.11 and the address table).
        private const uint RamSeconds = 0x3800 + 10 * 2;

        private string _folder = "";

        [SetUp]
        public void MakeFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "sun2-clock-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void RemoveFolder()
        {
            Directory.Delete(_folder, recursive: true);
        }

        // The program that runs is one branch to itself. Nobody stops the machine or asks for a save.
        [TestCase("120")]
        [TestCase("50")]
        public void AByteInTheClocksRam_ReachesItsFile_WhileTheMachineRuns(string config)
        {
            string file = Path.Combine(_folder, "sun2-" + config + "-mm58167b.bin");
            Sun2Machine first = Create(config);
            first.NvramAutoSaveTickInterval = 10_000;
            Assert.That(first.Run(20_000), Is.EqualTo(20_000));
            Assert.That(File.Exists(file), Is.False, "nothing changes it by itself");

            Write(first, 0x5C);
            first.Run(5_000);
            Assert.That(File.Exists(file), Is.False, "not at every change");
            first.Run(10_000);

            Assert.That(File.Exists(file), Is.True, "saved while it runs");
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(new byte[] { 0, 0, 0x5C, 0, 0, 0, 0, 0 }));

            Sun2Machine second = Create(config);
            Assert.That(second.LoadNonVolatileMemory(), Is.EqualTo(1));
            Assert.That(Read(second), Is.EqualTo(0x5C), "the next machine has it");
        }

        [Test]
        public void Reset_AndPowerCycle_KeepIt()
        {
            Sun2Machine machine = Create("120");
            Write(machine, 0x5C);

            machine.Reset();
            Assert.That(Read(machine), Is.EqualTo(0x5C), "reset");
            machine.ColdReset();
            Assert.That(Read(machine), Is.EqualTo(0x5C), "power cycle");
        }

        private Sun2Machine Create(string config)
        {
            return new Sun2Machine(config, Sun2ChipRateTests.LoopProm(Sun2ChipRateTests.LoopEntry), Sun2TestFixtureFactory.TestClock)
            {
                NvramDirectoryOverride = _folder,
            };
        }

        private static byte Read(Sun2Machine machine)
        {
            return machine.Cpu68010.State.PhysicalBus!.ReadPhysical(RamSeconds, Sun2Machine.SpaceObio);
        }

        private static void Write(Sun2Machine machine, byte value)
        {
            machine.Cpu68010.State.PhysicalBus!.WritePhysical(RamSeconds, Sun2Machine.SpaceObio, value);
        }
    }
}
