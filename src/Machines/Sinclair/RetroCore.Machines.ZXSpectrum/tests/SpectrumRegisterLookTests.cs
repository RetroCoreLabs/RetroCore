//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sinclair;
using RetroCore.Machines.ZXSpectrum.IO;
using RetroCore.Machines.ZXSpectrum.Joystick;
using RetroCore.Machines.ZXSpectrum.Keyboard;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The registers as the chip tools show them.
    /// </summary>
    [TestFixture]
    public class SpectrumRegisterLookTests
    {
        private static ulong Look(object chip, string name)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, name, out ChipRegisterDescriptor? register), Is.True, name);
            return ChipRegisterInspection.ReadRegister(chip, register!, 0, live: false);
        }

        /// <summary>
        /// The paging port shows what was written, and a write after the lock changes nothing.
        /// </summary>
        [Test]
        public void Paging_ShowsWhatWasWritten()
        {
            Spectrum128PagingPort paging = new Spectrum128PagingPort();
            paging.WritePort(0x7FFD, 0x33);
            paging.WritePort(0x7FFD, 0x04);
            Assert.That(Look(paging, nameof(Spectrum128PagingRegister.Paging)), Is.EqualTo(0x33));
        }

        /// <summary>
        /// Only the Kempston interface has a register.
        /// </summary>
        [Test]
        public void Joystick_OnlyAKempston_HasARegister()
        {
            ZXSpectrumJoystick joystick = new ZXSpectrumJoystick(false, new ZXSpectrumKeyboard());
            Assert.That(ChipRegisterInspection.DescribeRegisters(joystick), Has.Length.EqualTo(1));
            joystick.Interface = ZXSpectrumJoystickInterface.Sinclair;
            Assert.That(ChipRegisterInspection.DescribeRegisters(joystick), Is.Empty);
        }
    }
}
