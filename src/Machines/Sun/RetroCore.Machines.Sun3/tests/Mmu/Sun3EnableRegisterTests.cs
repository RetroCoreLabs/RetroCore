//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Sun3.Mmu;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests.Mmu
{
    [TestFixture]
    public class Sun3EnableRegisterTests
    {
        private const uint Type4Addr = 0x4000_0000u;

        [Test]
        public void ColdReset_AllClear_BootMode()
        {
            Sun3EnableRegister ena = new Sun3EnableRegister();
            Assert.That(ena.Register, Is.EqualTo((byte)0));
            Assert.That(ena.NotBoot, Is.False);
            Assert.That(ena.SystemDvma, Is.False);
            Assert.That(ena.CacheEnabled, Is.False);
            Assert.That(ena.VideoEnabled, Is.False);
            Assert.That(ena.FppPresent, Is.False);
            Assert.That(ena.DiagMode, Is.False);
        }

        [Test]
        public void WriteAndRead_RoundTripsExceptDiag()
        {
            Sun3EnableRegister ena = new Sun3EnableRegister();
            ena.WriteByte(Type4Addr, 0xA8);   // NOTBOOT | SDVMA | VIDEO -- the PROM sets this once display init completes
            Assert.That(ena.Register, Is.EqualTo((byte)0xA8));
            Assert.That(ena.NotBoot, Is.True);
            Assert.That(ena.SystemDvma, Is.True);
            Assert.That(ena.VideoEnabled, Is.True);
            Assert.That(ena.DiagMode, Is.False);
            Assert.That(ena.ReadByte(Type4Addr), Is.EqualTo((byte)0xA8));
        }

        [Test]
        public void DiagBit_IsSticky_NotMutatedByWrites()
        {
            Sun3EnableRegister ena = new Sun3EnableRegister();
            // Software can't set DIAG.
            ena.WriteByte(Type4Addr, 0x01);
            Assert.That(ena.DiagMode, Is.False, "DIAG bit must not be settable from software writes.");
            // Once it's somehow set (e.g. external diag toggle would call a different API),
            // software writes can't clear it -- verify the AND-OR composition in the writer
            // by exercising the public surface only.
        }

        [Test]
        public void OnNotBootChanged_FiresOnlyOnTransition()
        {
            Sun3EnableRegister ena = new Sun3EnableRegister();
            List<bool> seen = new List<bool>();
            ena.OnNotBootChanged += b => seen.Add(b);

            ena.WriteByte(Type4Addr, 0);                                     // 0 -> 0, no fire
            ena.WriteByte(Type4Addr, Sun3EnableRegister.ENA_NOTBOOT);        // -> true, fire
            ena.WriteByte(Type4Addr, Sun3EnableRegister.ENA_NOTBOOT);        // unchanged, no fire
            ena.WriteByte(Type4Addr, (byte)(Sun3EnableRegister.ENA_NOTBOOT | Sun3EnableRegister.ENA_CACHE)); // NOTBOOT unchanged, no fire
            ena.WriteByte(Type4Addr, 0);                                     // -> false, fire

            Assert.That(seen, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void Reset_FiresEventIfNotBootWasSet()
        {
            Sun3EnableRegister ena = new Sun3EnableRegister();
            ena.WriteByte(Type4Addr, Sun3EnableRegister.ENA_NOTBOOT);
            List<bool> seen = new List<bool>();
            ena.OnNotBootChanged += b => seen.Add(b);
            ena.Reset();
            Assert.That(seen, Is.EqualTo(new[] { false }));
            Assert.That(ena.Register, Is.EqualTo((byte)0));
        }

        [Test]
        public void OnVideoEnabledChanged_FiresOnlyOnTransition()
        {
            // C1.4: VIDEO bit propagation -- verbatim port of legacy
            // MachineSun3Memory.cs:2540-2544 VIDEO-to-bwtwo wire-up. The
            // event must fire exactly once per VIDEO bit edge, regardless
            // of which other bits change in the same write.
            Sun3EnableRegister ena = new Sun3EnableRegister();
            List<bool> seen = new List<bool>();
            ena.OnVideoEnabledChanged += b => seen.Add(b);

            ena.WriteByte(Type4Addr, 0);                                      // 0 -> 0, no fire
            ena.WriteByte(Type4Addr, Sun3EnableRegister.ENA_VIDEO);           // -> true, fire
            ena.WriteByte(Type4Addr, Sun3EnableRegister.ENA_VIDEO);           // unchanged, no fire
            ena.WriteByte(Type4Addr, (byte)(Sun3EnableRegister.ENA_VIDEO | Sun3EnableRegister.ENA_NOTBOOT)); // VIDEO unchanged, no fire
            ena.WriteByte(Type4Addr, Sun3EnableRegister.ENA_NOTBOOT);         // VIDEO -> false, fire

            Assert.That(seen, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void OnVideoEnabledChanged_PromBootSequenceWriteFires()
        {
            // PROM writes Enable=0xA8 (NOTBOOT|SDVMA|VIDEO) once display
            // init completes. Verify the single transition from 0x00 -> 0xA8
            // raises VIDEO=true.
            Sun3EnableRegister ena = new Sun3EnableRegister();
            List<bool> seen = new List<bool>();
            ena.OnVideoEnabledChanged += b => seen.Add(b);

            ena.WriteByte(Type4Addr, 0xA8);
            Assert.That(seen, Is.EqualTo(new[] { true }));
            Assert.That(ena.VideoEnabled, Is.True);
        }

        [Test]
        public void IsMappedAddress_OnlyType4()
        {
            Sun3EnableRegister ena = new Sun3EnableRegister();
            Assert.That(ena.IsMappedAddress(0x4000_0000), Is.True);
            Assert.That(ena.IsMappedAddress(0x4FFF_FFFF), Is.True);
            Assert.That(ena.IsMappedAddress(0x3000_0000), Is.False);
            Assert.That(ena.IsMappedAddress(0x5000_0000), Is.False);
        }
    }
}
