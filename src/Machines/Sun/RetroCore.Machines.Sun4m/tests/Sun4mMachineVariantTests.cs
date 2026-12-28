//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Construction smoke tests — every Sun-4m variant must build cleanly
    /// even though the machine cannot boot yet. These guard against
    /// regressions in the Phase-1 scaffold (csproj, MachineBuilder wiring,
    /// chip constructor signatures) while the SRMMU / IOMMU / SLAVIO work
    /// proceeds out-of-band.
    /// </summary>
    [TestFixture]
    public class Sun4mMachineVariantTests
    {
        [TestCase("openbios")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void Construct_EveryVariant_BuildsCleanly(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            AssertBuilt(machine, configId, machine.Config, machine.Nvram, machine.SccConsole);
            Assert.That(machine.SccKeyboard, Is.Not.Null);
        }

        [TestCase(typeof(Sun4mSs5Machine), "ss5")]
        [TestCase(typeof(Sun4mSS4Machine), "ss4")]
        public void Construct_TheMicroSparc2Models_BuildCleanly(Type model, string configId)
        {
            Sun4mMicroSparc2Machine machine = (Sun4mMicroSparc2Machine)Activator.CreateInstance(model)!;
            AssertBuilt(machine, configId, machine.Config, machine.Nvram, machine.SccConsole);
        }

        [TestCase(typeof(Sun4mLxMachine), "lx")]
        [TestCase(typeof(Sun4mClassicMachine), "classic")]
        public void Construct_TheMicroSparcModels_BuildCleanly(Type model, string configId)
        {
            Sun4mMicroSparcMachine machine = (Sun4mMicroSparcMachine)Activator.CreateInstance(model)!;
            AssertBuilt(machine, configId, machine.Config, machine.Nvram, machine.SccConsole);
        }

        /// <summary>
        /// Each of these models has one class; the general machine names it instead of building a second kind.
        /// </summary>
        [TestCase("ss5", nameof(Sun4mSs5Machine))]
        [TestCase("ss4", nameof(Sun4mSS4Machine))]
        [TestCase("lx", nameof(Sun4mLxMachine))]
        [TestCase("classic", nameof(Sun4mClassicMachine))]
        public void TheGeneralMachine_DoesNotBuildAModelWithItsOwnBoard(string configId, string board)
        {
            ArgumentException error = Assert.Throws<ArgumentException>(() => new Sun4mMachine(configId))!;
            Assert.That(error.Message, Does.Contain(board));
        }

        [Test]
        public void Reset_DoesNotThrow()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");
            Assert.DoesNotThrow(() => machine.Reset());
        }

        [Test]
        public void Run_ZeroInstructions_ReturnsZeroExecuted()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");
            machine.Reset();
            long executed = machine.Run(0);
            Assert.That(executed, Is.EqualTo(0));
        }

        [Test]
        public void Construct_Default_BuildsTheOpenBiosBoard()
        {
            Sun4mMachine machine = new Sun4mMachine();
            Assert.That(machine.Config.Variant, Is.EqualTo(Sun4mMachineVariant.OpenBios));
        }

        private static void AssertBuilt(MachineBase machine, string configId, Sun4mMachineConfig config, object nvram, object serial)
        {
            Assert.That(config.ConfigId, Is.EqualTo(configId));
            Assert.That(machine.Cpu, Is.Not.Null);
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(nvram, Is.Not.Null);
            Assert.That(serial, Is.Not.Null);
        }
    }
}
