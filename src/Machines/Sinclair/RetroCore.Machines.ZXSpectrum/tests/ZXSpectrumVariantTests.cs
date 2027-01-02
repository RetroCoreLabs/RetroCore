//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using RetroCore.CPU.Z80;
using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    [TestFixture]
    public class ZXSpectrumVariantTests
    {
        [TestCase("48k")]
        [TestCase("+")]
        [TestCase("plus")]
        public void Construction_BuildsBusAndCpuFor48KClass(string configId)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine(configId);
            Assert.That(m.Bus, Is.Not.Null);
            Assert.That(m.Cpu, Is.Not.Null);
            Assert.That(m.Cpu, Is.InstanceOf<CpuZ80>());
        }

        [Test]
        public void Construction_DefaultIs48K()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            Assert.That(m.Config.Variant, Is.EqualTo(ZXSpectrumVariant.Spectrum48K));
            Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(3_500_000));
        }

        [Test]
        public void SpectrumPlus_IsElectrically48KWithResetButton()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+");
            Assert.That(m.Config.Variant, Is.EqualTo(ZXSpectrumVariant.SpectrumPlus));
            Assert.That(m.Config.RamSizeKB, Is.EqualTo(48));
            Assert.That(m.Config.HasResetButton, Is.True);
            Assert.That(m.Config.HasAy, Is.False);
        }

        [TestCase("128k")]
        [TestCase("128")]
        public void Construction_128K_BuildsWithAyAndPaging(string configId)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine(configId);
            Assert.That(m.Config.Variant, Is.EqualTo(ZXSpectrumVariant.Spectrum128));
            Assert.That(m.Config.HasAy, Is.True);
            Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(3_546_900));
            // beeper + AY both registered with the mixer.
            Assert.That(m.Mixer.ChipCount, Is.EqualTo(2));
        }

        [TestCase("+2a", ZXSpectrumVariant.SpectrumPlus2A)]
        [TestCase("+3", ZXSpectrumVariant.SpectrumPlus3)]
        public void Construction_Plus2AAndPlus3_BuildWithAyAndBothPagingPorts(string configId, ZXSpectrumVariant variant)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine(configId);
            Assert.That(m.Config.Variant, Is.EqualTo(variant));
            Assert.That(m.Config.IsSupported, Is.True);
            Assert.That(m.Config.HasAy, Is.True);
            Assert.That(m.Config.HasPlus3Paging, Is.True);
            Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(3_546_900));
            Assert.That(m.Mixer.ChipCount, Is.EqualTo(2));
        }

        [Test]
        public void ParseConfigId_RejectsUnknown()
        {
            Assert.Throws<ArgumentException>(() => ZXSpectrumConfig.ParseConfigId("speccy9000"));
        }

        [Test]
        public void Config_128K_HasAyAndPaging()
        {
            ZXSpectrumConfig cfg = ZXSpectrumConfig.ForVariant(ZXSpectrumVariant.Spectrum128);
            Assert.That(cfg.HasAy, Is.True);
            Assert.That(cfg.HasBankPaging, Is.True);
            Assert.That(cfg.ClockHz, Is.EqualTo(3_546_900));
        }

        // ── Catalogue variant subclasses (the CoCo / Apple II family pattern) ──
        // These are the entries the host's MachineCatalogueScanner turns into
        // gallery cards / CLI ids, attached via Activator.CreateInstance (no-arg
        // ctor). Each must construct and pin the right hardware config.

        [Test]
        public void Variant128_NoArgCtor_BuildsSpectrum128()
        {
            ZXSpectrum128Machine m = new ZXSpectrum128Machine();
            Assert.That(m.Config.Variant, Is.EqualTo(ZXSpectrumVariant.Spectrum128));
            Assert.That(m.Config.HasAy, Is.True);
            Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(3_546_900));
        }

        [Test]
        public void VariantPlus_NoArgCtor_BuildsSpectrumPlus()
        {
            ZXSpectrumPlusMachine m = new ZXSpectrumPlusMachine();
            Assert.That(m.Config.Variant, Is.EqualTo(ZXSpectrumVariant.SpectrumPlus));
            Assert.That(m.Config.RamSizeKB, Is.EqualTo(48));
            Assert.That(m.Config.HasResetButton, Is.True);
        }

        [TestCase(typeof(ZXSpectrumMachine), "zxspectrum")]
        [TestCase(typeof(ZXSpectrum128Machine), "zxspectrum128")]
        [TestCase(typeof(ZXSpectrumPlusMachine), "zxspectrumplus")]
        [TestCase(typeof(ZXSpectrumPlus2Machine), "zxspectrumplus2")]
        [TestCase(typeof(ZXSpectrumPlus2AMachine), "zxspectrumplus2a")]
        [TestCase(typeof(ZXSpectrumPlus3Machine), "zxspectrumplus3")]
        [TestCase(typeof(ZXSpectrum16KMachine), "zxspectrum16k")]
        public void CatalogueEntry_HasDistinctIdAndSharedFolder(Type machineType, string expectedId)
        {
            // [Machine] is Inherited=false, so each concrete type carries exactly
            // its own attribute — three distinct catalogue cards, one ROMs folder.
            MachineAttribute? attr =
                (MachineAttribute?)Attribute.GetCustomAttribute(machineType, typeof(MachineAttribute));
            Assert.That(attr, Is.Not.Null, "each variant must carry its own [Machine]");
            Assert.That(attr!.Id, Is.EqualTo(expectedId));
            Assert.That(attr.FolderName, Is.EqualTo("ZXSpectrum"), "all variants share the ZXSpectrum folder");
        }
    }
}
