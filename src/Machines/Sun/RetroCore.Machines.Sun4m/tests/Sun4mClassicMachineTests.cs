//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The SPARCclassic: the LX's board with its own on-board devices, and its own boot PROM.
    /// </summary>
    [TestFixture]
    public sealed class Sun4mClassicMachineTests
    {
        private const uint Idprom = 0x7120_1FD8;
        private const uint Slot2Dbri = 0x5000_1000;
        private const uint Nothing = 0xFFFF_FFFF;

        [Test]
        public void TheBoard_IsTheLxs_WithoutTheLxsOnBoardCards()
        {
            // 801-3137-10 Part One, Table 5-1: slot 2 "Not Used". The LX has its DBRI there.
            Sun4mClassicMachine classic = new Sun4mClassicMachine();
            Assert.That(classic, Is.InstanceOf<Sun4mMicroSparcMachine>());
            Assert.That(classic, Is.Not.InstanceOf<IGraphicsMachine>(), "the CG3 is not built");
            Assert.That(Bus(classic).PeekPhysical32(Slot2Dbri, 0), Is.EqualTo(Nothing));
            Assert.That(Bus(new Sun4mLxMachine()).PeekPhysical32(Slot2Dbri, 0), Is.Not.EqualTo(Nothing));
        }

        [Test]
        public void TheIdprom_HoldsTheModelsMachineType()
        {
            Assert.That(Bus(new Sun4mClassicMachine()).PeekPhysical(Idprom + 1, 0), Is.EqualTo(0x73));
            Assert.That(Bus(new Sun4mLxMachine()).PeekPhysical(Idprom + 1, 0), Is.EqualTo(0x80));
        }

        [TestCase(typeof(Sun4mClassicMachine), "classic.bin")]
        [TestCase(typeof(Sun4mLxMachine), "lx.bin")]
        [TestCase(typeof(Sun4mSs5Machine), "ss5.bin")]
        [TestCase(typeof(Sun4mSS4Machine), "ss4.bin")]
        public void WithoutItsOwnProm_TheMachineReportsTheFileThatIsMissing(Type model, string file)
        {
            string home = Path.Combine(Path.GetTempPath(), "sun4m-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(home, "ROMs"));
            try
            {
                // Another board's PROM is no replacement.
                File.WriteAllBytes(Path.Combine(home, "ROMs", "ss20.bin"), new byte[512 * 1024]);
                if (file == "classic.bin") File.WriteAllBytes(Path.Combine(home, "ROMs", "ss5.bin"), new byte[256 * 1024]);
                MachineBase machine = (MachineBase)Activator.CreateInstance(model)!;
                IDeferredRomMachine deferred = (IDeferredRomMachine)machine;

                Assert.That(deferred.TryLoadRomFromDirectory(home), Is.False);
                Assert.That(machine.HasMissingRequiredRoms, Is.True);
                Assert.That(machine.RomReport[0].Message, Does.Contain(file));

                File.WriteAllBytes(Path.Combine(home, "ROMs", file), new byte[512 * 1024]);
                Assert.That(deferred.TryLoadRomFromDirectory(home), Is.True);
                Assert.That(machine.HasMissingRequiredRoms, Is.False);
            }
            finally
            {
                Directory.Delete(home, true);
            }
        }

        private static SystemBus.SystemBus Bus(MachineBase machine) => (SystemBus.SystemBus)machine.Bus;
    }
}
