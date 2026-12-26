//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Sun.Sun4mBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// <see cref="Ncr89C105Decoder"/> against the NCR89C105 manual: the chip-level address map, the
    /// SBus interface text on bursts, and Table 6-25.
    /// </summary>
    [TestFixture]
    public sealed class Ncr89C105DecoderTests
    {
        // SPARC V8 words: op 3, op3 in bits 24:19.
        private const uint LdWord = 0xC000_0000u;    // LD   [%g0], %g0
        private const uint LddWord = 0xC018_0000u;   // LDD
        private const uint StdWord = 0xC038_0000u;   // STD
        private const uint LddaWord = 0xC098_0000u;  // LDDA
        private const uint StdfWord = 0xC138_0000u;  // STDF

        private uint _instruction;
        private bool _fetching;
        private bool _userTimer;
        private Ncr89C105Decoder _decoder = null!;

        [SetUp]
        public void SetUp()
        {
            _instruction = LdWord;
            _fetching = false;
            _userTimer = false;
            _decoder = new Ncr89C105Decoder(() => _instruction, () => _fetching, () => _userTimer);
        }

        [Test]
        public void AWordToAByteWideDevice_IsRefused_AByteIsTaken()
        {
            Assert.That(_decoder.Admits(0x7110_0004u, 0, 4, isRead: true), Is.False, "SCC: byte only");
            Assert.That(_decoder.Admits(0x7110_0004u, 0, 1, isRead: true), Is.True);
            Assert.That(_decoder.Admits(0x7190_0000u, 0, 2, isRead: false), Is.False, "auxiliary registers: byte only");
        }

        [Test]
        public void AReservedRange_IsRefused_AtAnySize()
        {
            Assert.That(_decoder.Admits(0x7160_0000u, 0, 1, isRead: true), Is.False);
            Assert.That(_decoder.Admits(0x71C0_0000u, 0, 4, isRead: false), Is.False);
        }

        [Test]
        public void OutsideTheMap_EverythingGoesOn()
        {
            Assert.That(_decoder.Admits(0x7840_0000u, 0, 2, isRead: true), Is.True);
            Assert.That(_decoder.Admits(0x0000_1000u, 0, 1, isRead: true), Is.True);
        }

        [Test]
        public void AnLdd_IsOneBurst_RefusedByTheInterruptController_ForBothWords()
        {
            _instruction = LddWord;

            Assert.That(_decoder.Admits(0x71E1_0000u, 0, 4, isRead: true), Is.False, "first word");
            Assert.That(_decoder.Admits(0x71E1_0004u, 0, 4, isRead: true), Is.False, "second word");

            _instruction = LdWord;
            Assert.That(_decoder.Admits(0x71E1_0000u, 0, 4, isRead: true), Is.True, "a single word is taken");
        }

        [Test]
        public void ABurst_IsTakenOnlyByTheUserTimerCount_InUserTimerMode()
        {
            _instruction = LddaWord;

            Assert.That(_decoder.Admits(Ncr89C105AddressMap.UserTimerCount, 0, 4, isRead: true), Is.False, "not in user timer mode");

            _userTimer = true;
            Assert.That(_decoder.Admits(Ncr89C105AddressMap.UserTimerCount, 0, 4, isRead: true), Is.True);
            Assert.That(_decoder.Admits(Ncr89C105AddressMap.UserTimerCount + 4, 0, 4, isRead: true), Is.True, "its second word");
            Assert.That(_decoder.Admits(0x71D1_0000u, 0, 4, isRead: true), Is.False, "the system limit register takes no burst");

            _instruction = StdWord;
            Assert.That(_decoder.Admits(0x71D0_0008u, 0, 4, isRead: false), Is.False, "the processor limit port takes no burst");
        }

        [Test]
        public void AFetch_IsAWord_WhateverTheLastInstructionWas()
        {
            _instruction = StdfWord;
            _fetching = true;

            Assert.That(_decoder.Admits(0x7000_0100u, 0, 4, isRead: true), Is.True, "a PROM fetch is a word");

            _fetching = false;
            Assert.That(_decoder.Admits(0x7000_0100u, 0, 4, isRead: true), Is.False, "an STDF's burst to the PROM is refused");
        }

        [Test]
        public void AccessWidth_GivesTheBurstAndItsFirstAddress()
        {
            _instruction = StdWord;

            Assert.That(_decoder.AccessWidth(0x71D0_0004u, 4, out uint first), Is.EqualTo(8));
            Assert.That(first, Is.EqualTo(0x71D0_0000u));

            _instruction = LdWord;
            Assert.That(_decoder.AccessWidth(0x71D0_0004u, 4, out first), Is.EqualTo(4));
            Assert.That(first, Is.EqualTo(0x71D0_0004u));
        }

        [Test]
        public void TheMap_TakesABurstOnlyAtTheUserTimerCount()
        {
            Assert.That(Ncr89C105AddressMap.Classify(0x71D0_0000u, 8, userTimerMode: true), Is.EqualTo(Ncr89C105AddressMap.Response.Acknowledge));
            Assert.That(Ncr89C105AddressMap.Classify(0x71D0_0000u, 8, userTimerMode: false), Is.EqualTo(Ncr89C105AddressMap.Response.ErrorAcknowledge));
            Assert.That(Ncr89C105AddressMap.Classify(0x71D1_0000u, 8, userTimerMode: true), Is.EqualTo(Ncr89C105AddressMap.Response.ErrorAcknowledge));
            Assert.That(Ncr89C105AddressMap.Classify(0x71D1_0000u, 4, userTimerMode: false), Is.EqualTo(Ncr89C105AddressMap.Response.Acknowledge));
        }
    }
}
