//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The Sun-4c memory error (parity control) register, one test per line of the
    /// Programmer's Model 4.2.1.5 (S4 Chip Set 960-1043-03, PDF p20).
    /// </summary>
    [TestFixture]
    public class Sun4cParityRegisterTests
    {
        private const uint Base = 0xF400_0000;

        [Test]
        public void Register_AnswersAtTheFullwordOnly()
        {
            Sun4cParityRegister p = new Sun4cParityRegister();
            Assert.That(p.StartAddress, Is.EqualTo(Base));
            Assert.That(p.EndAddress, Is.EqualTo(Base + 3));
            Assert.That(p.IsMappedAddress(Base), Is.True);
            Assert.That(p.IsMappedAddress(Base + 3), Is.True);
            Assert.That(p.IsMappedAddress(Base + 4), Is.False);
            Assert.That(p.IsMappedAddress(Base - 1), Is.False);
        }

        [Test]
        public void Reset_ClearsAllBits()
        {
            Sun4cParityRegister p = new Sun4cParityRegister();
            p.WriteByte(Base + 3, 0xDF);
            p.Reset();
            Assert.That(p.Register, Is.EqualTo(0));
        }

        [Test]
        public void Bits31To8_ReadZero()
        {
            Sun4cParityRegister p = new Sun4cParityRegister();
            p.WriteByte(Base + 0, 0xFF);
            p.WriteByte(Base + 1, 0xFF);
            p.WriteByte(Base + 2, 0xFF);
            p.WriteByte(Base + 3, Sun4cParityRegister.PAR_CHECK);
            Assert.That(p.ReadByte(Base + 0), Is.EqualTo(0));
            Assert.That(p.ReadByte(Base + 1), Is.EqualTo(0));
            Assert.That(p.ReadByte(Base + 2), Is.EqualTo(0));
            Assert.That(p.ReadByte(Base + 3), Is.EqualTo(Sun4cParityRegister.PAR_CHECK));
        }

        [Test]
        public void Read_ClearsErrorBits_KeepsCheckEnable()
        {
            Sun4cParityRegister p = new Sun4cParityRegister();
            byte stored = Sun4cParityRegister.PAR_ERROR | Sun4cParityRegister.PAR_MULTIPLE
                | Sun4cParityRegister.PAR_CHECK | Sun4cParityRegister.PAR_LANES;
            p.WriteByte(Base + 3, stored);
            Assert.That(p.ReadByte(Base + 3), Is.EqualTo(stored), "the read returns the bits before clearing");
            Assert.That(p.ReadByte(Base + 3), Is.EqualTo(Sun4cParityRegister.PAR_CHECK),
                "E, M and A-D are cleared by the read; N is not an error bit");
        }

        [Test]
        public void Peek_DoesNotClearErrorBits()
        {
            Sun4cParityRegister p = new Sun4cParityRegister();
            p.WriteByte(Base + 3, Sun4cParityRegister.PAR_ERROR);
            Assert.That(p.PeekByte(Base + 3), Is.EqualTo(Sun4cParityRegister.PAR_ERROR));
            Assert.That(p.PeekByte(Base + 3), Is.EqualTo(Sun4cParityRegister.PAR_ERROR));
        }

        // Peek-does-not-mutate contract for the Cli chip browser: a peek keeps the
        // error bits, a live read after it still clears them.
        [Test]
        public void Peek_KeepsErrorBits_LiveReadStillClearsThem()
        {
            Sun4cParityRegister p = new Sun4cParityRegister();
            byte stored = Sun4cParityRegister.PAR_ERROR | Sun4cParityRegister.PAR_CHECK | 0x02;
            p.WriteByte(Base + 3, stored);

            Assert.That(p.PeekByte(Base + 3), Is.EqualTo(stored));
            Assert.That(p.Register, Is.EqualTo(stored), "peek must not clear E or the lane bit");

            Assert.That(p.ReadByte(Base + 3), Is.EqualTo(stored), "live read returns the bits");
            Assert.That(p.PeekByte(Base + 3), Is.EqualTo(Sun4cParityRegister.PAR_CHECK), "live read DID clear E and the lane bit");
        }

        [Test]
        public void Write_WithParityTest_FailsLoudly()
        {
            // With no main RAM parity model listening, inverse parity cannot be generated.
            Sun4cParityRegister p = new Sun4cParityRegister();
            Assert.Throws<NotSupportedException>(() => p.WriteByte(Base + 3, Sun4cParityRegister.PAR_TEST));
            Assert.That(p.Register, Is.EqualTo(0), "the refused store changes nothing");
        }

        [Test]
        public void Write_WithParityTest_IsTakenWhenAParityModelListens()
        {
            Sun4cParityRegister p = new Sun4cParityRegister();
            byte seen = 0;
            p.OnParityControlChanged += (parity, memoryError) => seen = parity;

            p.WriteByte(Base + 3, Sun4cParityRegister.PAR_TEST);

            Assert.That(p.Register, Is.EqualTo(Sun4cParityRegister.PAR_TEST));
            Assert.That(seen, Is.EqualTo(Sun4cParityRegister.PAR_TEST), "the listener sees the new value");
        }

        [Test]
        public void RecordParityError_SetsErrorAndLane_ThenMultiple()
        {
            // "M Multiple Errors. Set when a parity error occurs and E=1" (Programmer's Model 4.2.1.5).
            Sun4cParityRegister p = new Sun4cParityRegister();
            p.WriteByte(Base + 3, Sun4cParityRegister.PAR_CHECK);

            p.RecordParityError(0x01);
            Assert.That(p.Register, Is.EqualTo((byte)0x91), "E, N and lane bit 0");

            p.RecordParityError(0x04);
            Assert.That(p.Register, Is.EqualTo((byte)0xD5), "M added, lanes ORed");
        }

        [TestCase(0x01)]
        [TestCase(0x02)]
        public void MemoryErrorRegister_HoldsBits1To0(int bit)
        {
            // SS2 OpenBoot 2.9 "Parity/Memory Control Registers Bit Test" (PROM 0xFFE88CA4).
            Sun4cParityRegister p = new Sun4cParityRegister(hasMemoryErrorRegister: true);
            p.WriteByte(Base + 7, (byte)bit);
            Assert.That(p.ReadByte(Base + 7), Is.EqualTo((byte)bit));
            Assert.That(p.ReadByte(Base + 7), Is.EqualTo((byte)bit), "not cleared by a read");
            Assert.That(p.EndAddress, Is.EqualTo(Base + 7));
        }

        [Test]
        public void MemoryErrorRegister_UnknownBit_Throws()
        {
            Sun4cParityRegister p = new Sun4cParityRegister(hasMemoryErrorRegister: true);
            Assert.Throws<NotSupportedException>(() => p.WriteByte(Base + 7, 0x04));
            Assert.Throws<NotSupportedException>(() => p.WriteByte(Base + 4, 0x01));
            Assert.DoesNotThrow(() => p.WriteByte(Base + 4, 0x00), "a word store of a small value writes 0 to the high bytes");
        }

        [Test]
        public void WithoutMemoryErrorRegister_OnlyTheFirstWordIsMapped()
        {
            // "SPARCstation-1 uses a single Parity Control Register" (Programmer's Model 4.2.1.5).
            Sun4cParityRegister p = new Sun4cParityRegister();
            Assert.That(p.IsMappedAddress(Base + 3), Is.True);
            Assert.That(p.IsMappedAddress(Base + 4), Is.False);
        }
    }
}
