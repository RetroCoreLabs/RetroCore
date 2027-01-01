//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sun.Ethernet;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The heading the chip tools put over the registers that sit behind a pointer or a command: plain words, not the
    /// name of a type in the code.
    /// </summary>
    [TestFixture]
    [Category("ChipDecoration")]
    public class RegisterHeadingTests
    {
        /// <summary>
        /// The list of registers inside the chip has a heading in plain words.
        /// </summary>
        /// <param name="chip">
        /// The class of the chip.
        /// </param>
        /// <param name="heading">
        /// The heading the tools show.
        /// </param>
        [TestCase(typeof(SunLance), "LANCE registers")]
        [TestCase(typeof(MicroSparc2ControlSpace), "Memory management registers")]
        [TestCase(typeof(SunApcAudio), "CS4231A registers")]
        [TestCase(typeof(SunCgEight), "Colour chip registers")]
        [TestCase(typeof(SunCgFour), "Colour chip registers")]
        [TestCase(typeof(SunCgSix), "Colour chip registers")]
        [TestCase(typeof(SunCgThree), "Colour chip registers")]
        [TestCase(typeof(SunTcx), "Colour chip registers")]
        [TestCase(typeof(SunCgTwoBoard), "Raster chip registers")]
        public void TheRegistersInsideTheChip_HaveAPlainHeading(Type chip, string heading)
        {
            ChipIndirectRegisterMapAttribute? map = (ChipIndirectRegisterMapAttribute?)Attribute.GetCustomAttribute(chip, typeof(ChipIndirectRegisterMapAttribute));
            Assert.That(map, Is.Not.Null, chip.Name + " has no list of registers behind a pointer");
            Assert.That(map!.RegionName, Is.EqualTo(heading));
        }

        /// <summary>
        /// The window of the Ethernet half of the DMA2 chip shows the registers of the LANCE under a plain heading.
        /// </summary>
        [Test]
        public void TheLanceBehindTheDma2Chip_HasAPlainHeading()
        {
            Type? window = typeof(Dma2EthernetChannel).GetNestedType("EnetSlaveWindow", System.Reflection.BindingFlags.NonPublic);
            Assert.That(window, Is.Not.Null);
            TheRegistersInsideTheChip_HaveAPlainHeading(window!, "LANCE registers");
        }
    }
}
