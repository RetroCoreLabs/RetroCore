//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// Timers 0 and 1 in modes 0 to 3, GATE, and counter inputs (pages 3-10 and 3-11).
    /// Program memory is all NOPs, so every step is one machine cycle.
    /// </summary>
    [TestFixture]
    public class Mcs51TimerTests : Mcs51TestFixture
    {
        /// <summary>
        /// Mode 1, 16 bits: FFFEh, two cycles, rolls to 0000h and sets TF0.
        /// </summary>
        [Test]
        public void Mode1_OverflowSetsTf0()
        {
            S.TMOD = 0x01;
            S.TCON = Mcs51Sfr.TconTR0;
            S.TH0 = 0xFF;
            S.TL0 = 0xFE;
            Step();
            Assert.That(S.TL0, Is.EqualTo(0xFF));
            Assert.That(S.TCON & Mcs51Sfr.TconTF0, Is.EqualTo(0));
            Step();
            Assert.That(S.TL0, Is.EqualTo(0x00));
            Assert.That(S.TH0, Is.EqualTo(0x00));
            Assert.That(S.TCON & Mcs51Sfr.TconTF0, Is.Not.EqualTo(0));
        }

        /// <summary>
        /// A timer counts machine cycles: a 2-cycle instruction counts two.
        /// </summary>
        [Test]
        public void Timer_CountsMachineCycles()
        {
            Load(0xA4); // MUL AB, 4 cycles
            S.TMOD = 0x10;
            S.TCON = Mcs51Sfr.TconTR1;
            Step();
            Assert.That(S.TL1, Is.EqualTo(4));
        }

        /// <summary>
        /// Mode 0, 13 bits: TL counts in its low five bits and carries into TH; the top three bits
        /// of TL are left as they were.
        /// </summary>
        [Test]
        public void Mode0_ThirteenBits()
        {
            S.TMOD = 0x00;
            S.TCON = Mcs51Sfr.TconTR0;
            S.TH0 = 0x12;
            S.TL0 = 0xFF; // low five bits 1Fh
            Step();
            Assert.That(S.TL0, Is.EqualTo(0xE0));
            Assert.That(S.TH0, Is.EqualTo(0x13));

            S.TH0 = 0xFF;
            S.TL0 = 0x1F;
            Step();
            Assert.That(S.TH0, Is.EqualTo(0x00));
            Assert.That(S.TCON & Mcs51Sfr.TconTF0, Is.Not.EqualTo(0));
        }

        /// <summary>
        /// Mode 2: TL overflow reloads TL from TH, TH unchanged, TF set.
        /// </summary>
        [Test]
        public void Mode2_AutoReload()
        {
            S.TMOD = 0x20;
            S.TCON = Mcs51Sfr.TconTR1;
            S.TH1 = 0x80;
            S.TL1 = 0xFF;
            Step();
            Assert.That(S.TL1, Is.EqualTo(0x80));
            Assert.That(S.TH1, Is.EqualTo(0x80));
            Assert.That(S.TCON & Mcs51Sfr.TconTF1, Is.Not.EqualTo(0));
        }

        /// <summary>
        /// Mode 3: TL0 uses TR0 and TF0; TH0 counts machine cycles under TR1 and sets TF1.
        /// </summary>
        [Test]
        public void Mode3_SplitsTimer0()
        {
            S.TMOD = 0x03;
            S.TCON = Mcs51Sfr.TconTR1; // TR0 off: TL0 holds, TH0 runs
            S.TL0 = 0x10;
            S.TH0 = 0xFF;
            Step();
            Assert.That(S.TL0, Is.EqualTo(0x10));
            Assert.That(S.TH0, Is.EqualTo(0x00));
            Assert.That(S.TCON & Mcs51Sfr.TconTF1, Is.Not.EqualTo(0));
            Assert.That(S.TCON & Mcs51Sfr.TconTF0, Is.EqualTo(0));

            S.TCON = Mcs51Sfr.TconTR0;
            S.TL0 = 0xFF;
            Step();
            Assert.That(S.TL0, Is.EqualTo(0x00));
            Assert.That(S.TCON & Mcs51Sfr.TconTF0, Is.Not.EqualTo(0));
            Assert.That(S.TH0, Is.EqualTo(0x00)); // TR1 off now
        }

        /// <summary>
        /// Timer 1 in mode 3 holds its count (page 3-11).
        /// </summary>
        [Test]
        public void Timer1Mode3_Holds()
        {
            S.TMOD = 0x30;
            S.TCON = Mcs51Sfr.TconTR1;
            S.TL1 = 0x42;
            Steps(5);
            Assert.That(S.TL1, Is.EqualTo(0x42));
        }

        /// <summary>
        /// With GATE = 1 the timer runs only while INT0 is high: "TR0 = 1 and either GATE = 0 or
        /// INT0 = 1" (page 3-11).
        /// </summary>
        [Test]
        public void Gate_FollowsIntPin()
        {
            S.TMOD = 0x09; // GATE, mode 1
            S.TCON = Mcs51Sfr.TconTR0;
            Cpu.SetPortInput(3, 0xFB); // INT0 (P3.2) low
            Steps(3);
            Assert.That(S.TL0, Is.EqualTo(0));
            Cpu.SetPortInput(3, 0xFF);
            Steps(3);
            Assert.That(S.TL0, Is.EqualTo(3));
        }

        /// <summary>
        /// Counter mode counts 1-to-0 transitions on T0, and the count appears in the cycle after
        /// the one that saw the transition (page 3-10).
        /// </summary>
        [Test]
        public void Counter_CountsFallingEdgesOneCycleLate()
        {
            S.TMOD = 0x05; // C/T, mode 1
            S.TCON = Mcs51Sfr.TconTR0;
            Cpu.SetPortInput(3, 0xEF); // T0 (P3.4) falls
            Step();
            Assert.That(S.TL0, Is.EqualTo(0));
            Step();
            Assert.That(S.TL0, Is.EqualTo(1));
            Steps(4); // pin stays low: no more counts
            Assert.That(S.TL0, Is.EqualTo(1));
            Cpu.SetPortInput(3, 0xFF);
            Step();
            Cpu.SetPortInput(3, 0xEF);
            Steps(2);
            Assert.That(S.TL0, Is.EqualTo(2));
        }

        /// <summary>
        /// A stopped timer does not count.
        /// </summary>
        [Test]
        public void StoppedTimer_Holds()
        {
            S.TMOD = 0x11;
            Steps(10);
            Assert.That(S.TL0, Is.EqualTo(0));
            Assert.That(S.TL1, Is.EqualTo(0));
        }
    }
}
