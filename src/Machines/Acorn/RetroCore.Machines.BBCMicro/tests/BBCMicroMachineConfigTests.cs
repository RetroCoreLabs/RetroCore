//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Tests for the BBC Micro variant config: config-id parsing, per-variant RAM
    /// sizes, and which variants the current package supports.
    /// </summary>
    [TestFixture]
    public class BBCMicroMachineConfigTests
    {
        [TestCase("a", BBCMicroMachineVariant.ModelA)]
        [TestCase("b", BBCMicroMachineVariant.ModelB)]
        [TestCase("B", BBCMicroMachineVariant.ModelB)]
        [TestCase("b+", BBCMicroMachineVariant.ModelBPlus64)]
        [TestCase("b+128", BBCMicroMachineVariant.ModelBPlus128)]
        [TestCase("master", BBCMicroMachineVariant.Master128)]
        public void ParseConfigId_MapsKnownIds(string id, BBCMicroMachineVariant expected)
        {
            Assert.That(BBCMicroMachineConfig.ParseConfigId(id), Is.EqualTo(expected));
        }

        [TestCase("")]
        [TestCase("z")]
        [TestCase("model-c")]
        public void ParseConfigId_RejectsUnknownIds(string id)
        {
            Assert.Throws<ArgumentException>(() => BBCMicroMachineConfig.ParseConfigId(id));
        }

        [Test]
        public void ModelA_Is16KbRam_AndSupported()
        {
            BBCMicroMachineConfig c = BBCMicroMachineConfig.ForVariant(BBCMicroMachineVariant.ModelA);
            Assert.That(c.RamSizeBytes, Is.EqualTo(16u * 1024));
            Assert.That(c.RamEndAddress, Is.EqualTo(0x3FFFu));
            Assert.That(c.IsSupportedInV1, Is.True);
        }

        [Test]
        public void ModelB_Is32KbRam_AndSupported()
        {
            BBCMicroMachineConfig c = BBCMicroMachineConfig.ForVariant(BBCMicroMachineVariant.ModelB);
            Assert.That(c.RamSizeBytes, Is.EqualTo(32u * 1024));
            Assert.That(c.RamEndAddress, Is.EqualTo(0x7FFFu));
            Assert.That(c.IsSupportedInV1, Is.True);
        }

        [TestCase(BBCMicroMachineVariant.ModelBPlus64, 64u * 1024)]
        [TestCase(BBCMicroMachineVariant.ModelBPlus128, 128u * 1024)]
        [TestCase(BBCMicroMachineVariant.Master128, 128u * 1024)]
        public void PostV1Variants_AreSupported_WithCorrectRam(BBCMicroMachineVariant variant, uint ramBytes)
        {
            // Every BBC family member (A, B, B+ 64/128, Master 128) is now hardware-wired.
            BBCMicroMachineConfig c = BBCMicroMachineConfig.ForVariant(variant);
            Assert.That(c.RamSizeBytes, Is.EqualTo(ramBytes));
            Assert.That(c.IsSupportedInV1, Is.True);
        }
    }
}
