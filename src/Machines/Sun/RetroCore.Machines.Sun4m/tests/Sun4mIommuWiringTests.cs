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
    /// End-to-end tests for the IOMMU plug-in on a Sun-4m machine. Verifies
    /// the chip is allocated, reset clears it, the ESP DMA callbacks route
    /// through it, and DVMA addresses pass through unchanged while the
    /// IOMMU is disabled (the default boot state).
    /// </summary>
    [TestFixture]
    public class Sun4mIommuWiringTests
    {
        [Test]
        public void Construct_AllocatesIommu()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            Assert.That(machine.Iommu, Is.Not.Null,
                "Sun4mMachine must own a Sun4mIommu instance");
            Assert.That(machine.Iommu.IsEnabled, Is.False,
                "IOMMU starts disabled — pass-through mode");
        }

        [Test]
        public void Reset_ClearsIommuRegisters()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");
            machine.Iommu.WriteRegister(offset: 0, value: 0xFFFF_FFFFu);
            machine.Iommu.WriteRegister(offset: 4, value: 0x07FF_FC00u);

            machine.Reset();

            Assert.That(machine.Iommu.ControlRegister, Is.EqualTo(0u));
            Assert.That(machine.Iommu.BaseRegister, Is.EqualTo(0u));
        }

        [Test]
        public void EspDma_WhenIommuDisabled_PassesThroughToFlatBus()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");
            Assert.That(machine.EspBoard, Is.Not.Null);

            // Seed RAM byte at PA 0x100 and read it via ESP DMA (which is
            // wired through the IOMMU's pass-through path while disabled).
            machine.Bus.WriteMemory(0x100u, 0x42);

            bool ok = machine.EspBoard!.DmaRead!(0x100u, out byte got);

            Assert.That(ok, Is.True, "a pass-through DMA read is not a memory error");
            Assert.That(got, Is.EqualTo((byte)0x42),
                "ESP DMA must reach flat-bus RAM when IOMMU is disabled");
        }
    }
}
