//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Yamaha.Tests
{
    /// <summary>
    /// The registers as the chip tools show them.
    /// </summary>
    [TestFixture]
    public class YM3812RegisterLookTests
    {
        private static ulong Look(object chip, string name)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, name, out ChipRegisterDescriptor? register), Is.True, name);
            return ChipRegisterInspection.ReadRegister(chip, register!, 0, live: false);
        }

        /// <summary>
        /// The registers can only be written; they show what was written.
        /// </summary>
        [Test]
        public void TheWrittenRegisters_AreShown()
        {
            YM3812 chip = new YM3812();
            chip.Write(false, 0xB0);
            chip.Write(true, 0x32);
            Assert.That(((IIndirectRegisterFile)chip).PeekIndirectRegister(0, 0xB0), Is.EqualTo(0x32));
            Assert.That(((IIndirectRegisterFile)chip).PeekIndirectRegister(0, 256), Is.Zero);
            Assert.That(((IIndirectRegisterFile)chip).PeekIndirectRegister(1, 0xB0), Is.Zero);
            Assert.That(Look(chip, nameof(YM3812Register.Timer1)), Is.Zero);
        }
    }
}
