//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Conditional-skip instruction tests (DECFSZ / INCFSZ / BTFSC / BTFSS). When the
    /// skip is taken the next instruction is not executed (PC advances by two) and the
    /// instruction costs one extra cycle (the skipped fetch behaves as a NOP); when not
    /// taken it is a normal 1-cycle, PC+1 instruction. DECFSZ/INCFSZ still write their
    /// decremented/incremented result; none of the four affect the STATUS flags.
    /// </summary>
    [TestFixture]
    public class Pic16C5xSkipTests : Pic16C5xTestFixture
    {
        [Test]
        public void DECFSZ_ResultZero_Skips_TwoCycles()
        {
            Poke(GP, 0x01);
            LoadProg(Enc(DECFSZ, toFile: true, GP));
            int cyc = Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x00));
            Assert.That(cyc, Is.EqualTo(2)); // 1 + skipped-fetch NOP
            Assert.That(PC, Is.EqualTo(2u)); // skipped the next word
        }

        [Test]
        public void DECFSZ_ResultNonZero_NoSkip_OneCycle()
        {
            Poke(GP, 0x02);
            LoadProg(Enc(DECFSZ, toFile: true, GP));
            int cyc = Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x01));
            Assert.That(cyc, Is.EqualTo(1));
            Assert.That(PC, Is.EqualTo(1u));
        }

        [Test]
        public void INCFSZ_WrapsToZero_Skips_TwoCycles()
        {
            Poke(GP, 0xFF);
            LoadProg(Enc(INCFSZ, toFile: true, GP));
            int cyc = Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x00));
            Assert.That(cyc, Is.EqualTo(2));
            Assert.That(PC, Is.EqualTo(2u));
        }

        [Test]
        public void INCFSZ_ResultNonZero_NoSkip_OneCycle()
        {
            Poke(GP, 0x01);
            LoadProg(Enc(INCFSZ, toFile: true, GP));
            int cyc = Step();
            Assert.That(Peek(GP), Is.EqualTo((byte)0x02));
            Assert.That(cyc, Is.EqualTo(1));
            Assert.That(PC, Is.EqualTo(1u));
        }

        [Test]
        public void BTFSC_BitClear_Skips_TwoCycles()
        {
            Poke(GP, 0x00); // bit 0 clear
            LoadProg(EncBit(BTFSC, b: 0, GP));
            int cyc = Step();
            Assert.That(cyc, Is.EqualTo(2));
            Assert.That(PC, Is.EqualTo(2u));
        }

        [Test]
        public void BTFSC_BitSet_NoSkip_OneCycle()
        {
            Poke(GP, 0x01); // bit 0 set
            LoadProg(EncBit(BTFSC, b: 0, GP));
            int cyc = Step();
            Assert.That(cyc, Is.EqualTo(1));
            Assert.That(PC, Is.EqualTo(1u));
        }

        [Test]
        public void BTFSS_BitSet_Skips_TwoCycles()
        {
            Poke(GP, 0x01); // bit 0 set
            LoadProg(EncBit(BTFSS, b: 0, GP));
            int cyc = Step();
            Assert.That(cyc, Is.EqualTo(2));
            Assert.That(PC, Is.EqualTo(2u));
        }

        [Test]
        public void BTFSS_BitClear_NoSkip_OneCycle()
        {
            Poke(GP, 0x00); // bit 0 clear
            LoadProg(EncBit(BTFSS, b: 0, GP));
            int cyc = Step();
            Assert.That(cyc, Is.EqualTo(1));
            Assert.That(PC, Is.EqualTo(1u));
        }

        [Test]
        public void BTFSC_HigherBit_Skips()
        {
            Poke(GP, 0x7F); // bit 7 clear, others set
            LoadProg(EncBit(BTFSC, b: 7, GP));
            Step();
            Assert.That(PC, Is.EqualTo(2u)); // bit 7 clear → skip
        }
    }
}
