//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Zilog.SIO;

namespace RetroCore.Chips.Zilog.Tests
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
        [TestCase(typeof(Z80SIO2), "Channel registers")]
        [TestCase(typeof(Z80CTC), "Written to the channel")]
        [TestCase(typeof(Z80PIO), "Written to the port")]
        public void TheRegistersInsideTheChip_HaveAPlainHeading(Type chip, string heading)
        {
            ChipIndirectRegisterMapAttribute? map = (ChipIndirectRegisterMapAttribute?)Attribute.GetCustomAttribute(chip, typeof(ChipIndirectRegisterMapAttribute));
            Assert.That(map, Is.Not.Null, chip.Name + " has no list of registers behind a pointer");
            Assert.That(map!.RegionName, Is.EqualTo(heading));
        }
    }
}
