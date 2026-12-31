//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.TexasInstruments.Tests
{
    /// <summary>
    /// The registers as the chip tools show them.
    /// </summary>
    [TestFixture]
    public class TexasInstrumentsRegisterLookTests
    {
        private static ulong Look(object chip, string name)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, name, out ChipRegisterDescriptor? register), Is.True, name);
            return ChipRegisterInspection.ReadRegister(chip, register!, 0, live: false);
        }

        /// <summary>
        /// A period is 10 bits, sent in two bytes; the last tone and the noise have a volume of their own.
        /// </summary>
        [Test]
        public void Sn76489_ShowsPeriodsAndVolumes()
        {
            SN76489 sound = new SN76489();
            sound.Write(0x8E);   // tone 1, low 4 bits
            sound.Write(0x0F);   // the other 6
            sound.Write(0xC5);   // tone 3
            sound.Write(0xE5);   // noise: white, speed 1
            sound.Write(0xF3);   // volume of the noise
            Assert.That(Look(sound, nameof(SN76489Register.Tone1)), Is.EqualTo(0x0FE));
            Assert.That(Look(sound, nameof(SN76489Register.Tone3)), Is.EqualTo(5));
            Assert.That(Look(sound, nameof(SN76489Register.NoiseControl)), Is.EqualTo(5));
            Assert.That(Look(sound, nameof(SN76489Register.NoiseAttenuation)), Is.EqualTo(3));
            Assert.That(Look(sound, nameof(SN76489Register.Attenuation1)), Is.EqualTo(15));
        }

        /// <summary>
        /// The number of rows can only be written, and shows as one number.
        /// </summary>
        [Test]
        public void Tms9927_TheWrittenRegisters_AreShown()
        {
            Tms9927 video = new Tms9927(0);
            video.WritePort(3, 0x58);
            Assert.That(ChipRegisterInspection.TryResolveRegister(video, nameof(Tms9927Register.SkewAndDataRowsPerFrame), out ChipRegisterDescriptor? rows), Is.True);
            Assert.That(rows!.IsReadable, Is.True);
            Assert.That(Look(video, nameof(Tms9927Register.SkewAndDataRowsPerFrame)), Is.EqualTo(0x58));
        }
    }
}
