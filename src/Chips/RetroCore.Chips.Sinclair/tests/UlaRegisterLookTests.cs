//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sinclair.Tests
{
    /// <summary>
    /// The registers as the chip tools show them.
    /// </summary>
    [TestFixture]
    public class UlaRegisterLookTests
    {
        private static ulong Look(object chip, string name)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, name, out ChipRegisterDescriptor? register), Is.True, name);
            return ChipRegisterInspection.ReadRegister(chip, register!, 0, live: false);
        }

        /// <summary>
        /// OUT 254,18 shows border 2 and the loudspeaker, and the picture memory is not touched.
        /// </summary>
        [Test]
        public void TheWrittenPort_IsShown()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.WritePort(0x00FE, 0x12);
            Assert.That(ChipRegisterInspection.DescribeRegisters(ula), Has.Length.EqualTo(2));
            Assert.That(((IIndirectRegisterFile)ula).PeekIndirectRegister(0, (int)UlaWrittenRegister.PortFE), Is.EqualTo(0x12));
        }

        /// <summary>
        /// A look at the port does not count as a scan of the keyboard.
        /// </summary>
        [Test]
        public void ALookAtThePort_DoesNotScanTheKeyboard()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            int scans = 0;
            ula.OnKeyboardScan = _ => { scans++; return 0x1F; };
            ula.OnKeyboardPeek = _ => 0x1E;
            ChipRegisterDescriptor port = ChipRegisterInspection.DescribeRegisters(ula)[0];
            Assert.That(ChipRegisterInspection.ReadRegister(ula, port, 0, live: false) & 0x1F, Is.EqualTo(0x1E));
            Assert.That(scans, Is.Zero);
        }
    }
}
