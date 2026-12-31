//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    [TestFixture]
    public class Sun4cSystemEnableTests
    {
        [Test]
        public void Construct_StartsInBootMode_AllEnablesClear()
        {
            Sun4cSystemEnable ena = new Sun4cSystemEnable();
            Assert.That(ena.Register, Is.EqualTo((byte)0));
            Assert.That(ena.NotBoot, Is.False, "Cold boot: NOTBOOT=0 → boot mode");
            Assert.That(ena.SystemDvma, Is.False);
            Assert.That(ena.CacheEnabled, Is.False);
            Assert.That(ena.SoftwareResetRequested, Is.False);
        }

        [Test]
        public void SetNotBoot_FlipsToNormalMode()
        {
            Sun4cSystemEnable ena = new Sun4cSystemEnable();
            ena.Write(Sun4cSystemEnable.ENA_NOTBOOT);
            Assert.That(ena.NotBoot, Is.True);
        }

        [Test]
        public void OnNotBootChanged_FiresOnlyOnTransition()
        {
            Sun4cSystemEnable ena = new Sun4cSystemEnable();
            List<bool> seen = new List<bool>();
            ena.OnNotBootChanged += b => seen.Add(b);

            ena.Write(0);                                       // 0 → 0, no fire
            ena.Write(Sun4cSystemEnable.ENA_NOTBOOT);            // → true, fire
            Assert.That(ena.PeekIndirectRegister(0, (int)Sun4cSystemEnableRegister.SystemEnable), Is.EqualTo(Sun4cSystemEnable.ENA_NOTBOOT));
            ena.Write(Sun4cSystemEnable.ENA_NOTBOOT);            // no change, no fire
            ena.Write((byte)(Sun4cSystemEnable.ENA_NOTBOOT | Sun4cSystemEnable.ENA_CACHE)); // bit 4 toggles, NOTBOOT same — no fire
            ena.Write(0);                                       // → false, fire

            Assert.That(seen, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void IndividualEnableBits_RoundTripCleanly()
        {
            Sun4cSystemEnable ena = new Sun4cSystemEnable();
            ena.Write((byte)(Sun4cSystemEnable.ENA_SDVMA
                             | Sun4cSystemEnable.ENA_CACHE
                             | Sun4cSystemEnable.ENA_SWRESET));

            Assert.That(ena.SystemDvma, Is.True);
            Assert.That(ena.CacheEnabled, Is.True);
            Assert.That(ena.SoftwareResetRequested, Is.True);
            Assert.That(ena.NotBoot, Is.False);
        }

        [Test]
        public void Reset_AfterNotBootSet_FiresOnNotBootChangedFalse()
        {
            Sun4cSystemEnable ena = new Sun4cSystemEnable();
            ena.Write(Sun4cSystemEnable.ENA_NOTBOOT);

            List<bool> seen = new List<bool>();
            ena.OnNotBootChanged += b => seen.Add(b);

            ena.Reset();

            Assert.That(ena.NotBoot, Is.False);
            Assert.That(ena.Register, Is.EqualTo((byte)0));
            Assert.That(seen, Is.EqualTo(new[] { false }));
        }

        [Test]
        public void Read_ReturnsWrittenValue()
        {
            Sun4cSystemEnable ena = new Sun4cSystemEnable();
            ena.Write(0xA5);
            Assert.That(ena.Read(), Is.EqualTo((byte)0xA5));
        }
    }
}
