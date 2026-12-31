//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleI.Tests
{
    /// <summary>
    /// The registers of the Apple I as the chip tools show them.
    /// </summary>
    [TestFixture]
    public class AppleIRegisterLookTests
    {
        /// <summary>
        /// A look at the keyboard data at $D010 leaves the key ready; a read of the processor clears it.
        /// </summary>
        [Test]
        public void LooksAtTheKeyboard_LeaveTheKeyReady()
        {
            AppleIKeyboard keyboard = new AppleIKeyboard();
            AppleIPia pia = new AppleIPia(keyboard, new AppleIDisplay());
            keyboard.PressAscii((byte)'A');
            for (int i = 0; i < 3; i++)
            {
                Assert.That(Look(pia, "KeyboardData"), Is.EqualTo(0xC1), "look " + i);
                Assert.That(Look(pia, "KeyboardControl"), Is.EqualTo(0x80), "look " + i);
            }
            Assert.That(pia.ReadByte(0xD010), Is.EqualTo(0xC1));
            Assert.That(Look(pia, "KeyboardControl"), Is.Zero);
        }

        private static ulong Look(object chip, string register)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? found), Is.True, register);
            return ChipRegisterInspection.ReadRegister(chip, found!, 0, live: false);
        }
    }
}
