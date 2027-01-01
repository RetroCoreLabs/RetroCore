//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.VirtIO.Tests
{
    /// <summary>
    /// The headings the chip tools put over the register lists of the virtio-mmio device: plain words, not the name of a
    /// type in the code.
    /// </summary>
    [TestFixture]
    [Category("ChipDecoration")]
    public class RegisterHeadingTests
    {
        /// <summary>
        /// The list every virtio-mmio device has is headed "virtio-mmio registers", and no list is left without a heading.
        /// </summary>
        [Test]
        public void EveryRegisterList_HasAPlainHeading()
        {
            Attribute[] maps = Attribute.GetCustomAttributes(typeof(VirtioMmio), typeof(ChipRegisterMapAttribute));
            Assert.That(maps.Length, Is.GreaterThan(1));
            string? common = null;
            for (int i = 0; i < maps.Length; i++)
            {
                ChipRegisterMapAttribute map = (ChipRegisterMapAttribute)maps[i];
                Assert.That(map.RegionName, Is.Not.Null.And.Not.Empty, map.RegisterEnum.Name + " has no heading");
                if (map.RegisterEnum == typeof(VirtioMmioRegister)) common = map.RegionName;
            }
            Assert.That(common, Is.EqualTo("virtio-mmio registers"));
        }
    }
}
