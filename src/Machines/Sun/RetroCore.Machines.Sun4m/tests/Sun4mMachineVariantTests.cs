//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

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
        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        [TestCase("lx")]
        [TestCase("classic")]
        public void Construct_EveryVariant_BuildsCleanly(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Assert.That(machine.Config.ConfigId, Is.EqualTo(configId));
            Assert.That(machine.Sparc, Is.Not.Null);
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Nvram, Is.Not.Null);
            Assert.That(machine.SccConsole, Is.Not.Null);
            Assert.That(machine.SccKeyboard, Is.Not.Null);
        }

        [Test]
        public void Reset_DoesNotThrow()
        {
            Sun4mMachine machine = new Sun4mMachine("ss5");
            Assert.DoesNotThrow(() => machine.Reset());
        }

        [Test]
        public void Run_ZeroInstructions_ReturnsZeroExecuted()
        {
            Sun4mMachine machine = new Sun4mMachine("ss5");
            machine.Reset();
            long executed = machine.Run(0);
            Assert.That(executed, Is.EqualTo(0));
        }

        [Test]
        public void Construct_Default_BuildsSS5()
        {
            Sun4mMachine machine = new Sun4mMachine();
            Assert.That(machine.Config.Variant, Is.EqualTo(Sun4mMachineVariant.SS5));
        }
    }
}
