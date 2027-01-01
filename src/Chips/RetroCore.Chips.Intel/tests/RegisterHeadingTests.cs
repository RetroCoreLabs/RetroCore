//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Intel.DMA;
using RetroCore.Chips.Intel.Floppy;
using RetroCore.Chips.Intel.Keyboard.I8042;
using RetroCore.Chips.Intel.PIC;
using RetroCore.Chips.Intel.PIT;
using RetroCore.Chips.Intel.PPI;

namespace RetroCore.Chips.Intel.Tests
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
        [TestCase(typeof(I8237A), "Internal registers")]
        [TestCase(typeof(Intel82072), "Internal registers")]
        [TestCase(typeof(Intel82077AA), "Internal registers")]
        [TestCase(typeof(I8042Controller), "Internal registers")]
        [TestCase(typeof(I8259), "Internal registers")]
        [TestCase(typeof(I8253), "Internal registers")]
        [TestCase(typeof(I8255PPI), "Internal registers")]
        public void TheRegistersInsideTheChip_HaveAPlainHeading(Type chip, string heading)
        {
            ChipIndirectRegisterMapAttribute? map = (ChipIndirectRegisterMapAttribute?)Attribute.GetCustomAttribute(chip, typeof(ChipIndirectRegisterMapAttribute));
            Assert.That(map, Is.Not.Null, chip.Name + " has no list of registers behind a pointer");
            Assert.That(map!.RegionName, Is.EqualTo(heading));
        }
    }
}
