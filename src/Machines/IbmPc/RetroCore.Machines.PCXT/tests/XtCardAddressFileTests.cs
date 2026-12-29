//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// The network card addresses the PC/XT makes for itself: they reach their file while the
    /// machine runs, and the next machine has the same ones.
    /// </summary>
    /// <remarks>
    /// Until 2026-12-28 the PC/XT wrote the file only when it was stopped, so a program that ended
    /// another way lost the addresses and the next start had new ones.
    /// </remarks>
    [TestFixture]
    public class XtCardAddressFileTests
    {
        // Where the program of these tests stands: free memory above the BIOS data area.
        private const uint ProgramAddress = 0x600;

        private string _folder = "";

        [SetUp]
        public void MakeFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "pcxt-nvram-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void RemoveFolder()
        {
            Directory.Delete(_folder, recursive: true);
        }

        // Nobody stops the machine or asks for a save.
        [Test]
        public void NewAddresses_ReachTheirFile_WhileTheMachineRuns()
        {
            PcXtMachine first = new PcXtMachine { NvramDirectoryOverride = _folder };
            first.NvramAutoSaveTickInterval = 10_000;
            string file = Path.Combine(_folder, "ne2000-mac-pcxt.bin");
            byte[] addresses = first.GetNonVolatileMemories()[0].GetNvramSnapshot();
            StartLoop(first);

            Assert.That(first.Run(5_000), Is.EqualTo(5_000));
            Assert.That(File.Exists(file), Is.False, "not before the interval is over");
            Assert.That(first.Run(5_000), Is.EqualTo(5_000));

            Assert.That(File.Exists(file), Is.True, "saved while it runs");
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(addresses));

            PcXtMachine second = new PcXtMachine { NvramDirectoryOverride = _folder };
            Assert.That(second.LoadNonVolatileMemory(), Is.EqualTo(1));
            Assert.That(second.GetNonVolatileMemories()[0].GetNvramSnapshot(), Is.EqualTo(addresses));
        }

        [Test]
        public void Reset_AndPowerCycle_KeepTheAddresses()
        {
            PcXtMachine machine = new PcXtMachine();
            byte[] addresses = machine.GetNonVolatileMemories()[0].GetNvramSnapshot();

            machine.Reset();
            Assert.That(machine.GetNonVolatileMemories()[0].GetNvramSnapshot(), Is.EqualTo(addresses), "reset");
            machine.ColdReset();
            Assert.That(machine.GetNonVolatileMemories()[0].GetNvramSnapshot(), Is.EqualTo(addresses), "power cycle");
        }

        // One jump to itself (8086: EB FE), so the test needs no BIOS and never halts.
        private static void StartLoop(PcXtMachine machine)
        {
            machine.Bus.WriteMemory(ProgramAddress, 0xEB);
            machine.Bus.WriteMemory(ProgramAddress + 1, 0xFE);
            machine.Intel8086.Registers.State.CS = 0;
            machine.Intel8086.Registers.State.EIP = ProgramAddress;
        }
    }
}
