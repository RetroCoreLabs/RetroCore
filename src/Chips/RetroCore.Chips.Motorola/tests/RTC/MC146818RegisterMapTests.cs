//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Motorola.RTC.MC146818;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.RTC
{
    /// <summary>
    /// Locks the chip browser metadata of the MC146818: the two ports as the flat map, the
    /// indexed registers as the indirect map, and an indirect peek that neither moves the
    /// selected index nor clears Register C.
    /// </summary>
    [TestFixture]
    [Category("ChipDecoration")]
    public class MC146818RegisterMapTests
    {
        private const uint Index = 0x70;
        private const uint DataPort = 0x71;

        /// <summary>
        /// The chip declares both maps.
        /// </summary>
        [Test]
        public void Declares_port_map_and_indirect_register_map()
        {
            ChipRegisterMapAttribute? flat = (ChipRegisterMapAttribute?)Attribute.GetCustomAttribute(
                typeof(MC146818), typeof(ChipRegisterMapAttribute));
            ChipIndirectRegisterMapAttribute? indirect = (ChipIndirectRegisterMapAttribute?)Attribute.GetCustomAttribute(
                typeof(MC146818), typeof(ChipIndirectRegisterMapAttribute));
            Assert.That(flat, Is.Not.Null);
            Assert.That(flat!.RegisterEnum, Is.EqualTo(typeof(MC146818Port)));
            Assert.That(indirect, Is.Not.Null);
            Assert.That(indirect!.RegisterEnum, Is.EqualTo(typeof(MC146818Register)));
        }

        /// <summary>
        /// An indirect peek of Register C gives the same byte a data-port read would, leaves the
        /// flags set, and does not change the index the guest selected.
        /// </summary>
        [Test]
        public void Indirect_peek_keeps_index_and_register_c()
        {
            MC146818 rtc = new MC146818(Index, "rtc");
            rtc.WritePort(Index, 0x0B);
            rtc.WritePort(DataPort, 0x70);          // PIE, AIE, UIE
            rtc.WriteRegisterDirect(0x0C, 0x70);    // PF, AF, UF pending
            rtc.WritePort(Index, 0x20);
            rtc.WritePort(DataPort, 0x5A);          // a CMOS byte, and the selected index stays 0x20

            Assert.That(rtc.PeekIndirectRegister(0, 0x0C), Is.EqualTo((byte)0xF0), "flags plus IRQF");
            Assert.That(rtc.ReadRegisterDirect(0x0C), Is.EqualTo((byte)0x70), "the peek did not clear Register C");
            Assert.That(rtc.PeekIndirectRegister(0, 0x0D) & 0x80, Is.EqualTo(0x80), "VRT reads 1, as on the data port");
            Assert.That(rtc.ReadPort(DataPort), Is.EqualTo((byte)0x5A), "the selected index is still 0x20");
            Assert.That(rtc.PeekIndirectRegister(1, 0x0C), Is.EqualTo((byte)0), "only channel 0 exists");
        }
    }
}
