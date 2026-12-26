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
    /// The serial port (pages 3-14 to 3-22): TI timing per mode, the transmit event, and
    /// reception from the RXD pin.
    /// </summary>
    [TestFixture]
    public class Mcs51SerialTests : Mcs51TestFixture
    {
        private int _sent;
        private byte _sentData;
        private bool _sentNinth;

        /// <summary>
        /// Count transmit events.
        /// </summary>
        [SetUp]
        public void SetUpSerial()
        {
            _sent = 0;
            Cpu.SerialTransmitted += OnTransmitted;
        }

        /// <summary>
        /// Mode 0: TI is set at the 10th machine cycle after the write to SBUF (page 3-17).
        /// </summary>
        [Test]
        public void Mode0_TiAtTenthCycle()
        {
            Load(0xF5, Mcs51Sfr.SBUF); // MOV SBUF,A ; then NOPs
            S.ACC = 0x5A;
            Step();
            Steps(9);
            Assert.That(S.SCON & Mcs51Sfr.SconTI, Is.EqualTo(0));
            Step();
            Assert.That(S.SCON & Mcs51Sfr.SconTI, Is.Not.EqualTo(0));
            Assert.That(_sent, Is.EqualTo(1));
            Assert.That(_sentData, Is.EqualTo(0x5A));
        }

        /// <summary>
        /// Mode 1 with timer 1 overflowing every cycle and SMOD = 1 (one 16x tick per cycle):
        /// TI comes at the 10th divide-by-16 rollover after the write, so between 145 and 160
        /// cycles later (page 3-19).
        /// </summary>
        [Test]
        public void Mode1_TiAtTenthRollover()
        {
            SetUpFastTimer1Clock();
            S.SCON = 0x40; // mode 1
            Load(0xF5, Mcs51Sfr.SBUF);
            S.ACC = 0xC3;
            Step();
            int cycles = 0;
            while ((S.SCON & Mcs51Sfr.SconTI) == 0 && cycles < 400)
            {
                Step();
                cycles++;
            }
            Assert.That(cycles, Is.InRange(145, 160));
            Assert.That(_sentData, Is.EqualTo(0xC3));
            Assert.That(_sentNinth, Is.False);
        }

        /// <summary>
        /// Mode 2 sends TB8 as the ninth bit, and TI comes at the 11th rollover. SMOD = 1 gives
        /// six 16x ticks per cycle (1/32 of the oscillator), so about 11 x 16 / 6 cycles.
        /// </summary>
        [Test]
        public void Mode2_NinthBitAndEleventhRollover()
        {
            S.PCON = Mcs51Sfr.PconSMOD;
            S.SCON = 0x80 | Mcs51Sfr.SconTB8; // mode 2
            Load(0xF5, Mcs51Sfr.SBUF);
            S.ACC = 0x11;
            Step();
            int cycles = 0;
            while ((S.SCON & Mcs51Sfr.SconTI) == 0 && cycles < 400)
            {
                Step();
                cycles++;
            }
            Assert.That(cycles, Is.InRange(27, 30)); // (10 x 16, 11 x 16] ticks at 6 per cycle
            Assert.That(_sentNinth, Is.True);
        }

        /// <summary>
        /// Mode 1 reception: a start bit, 8 data bits LSB first and a stop bit driven on P3.0 at
        /// one bit per 16 cycles give SBUF = the byte, RB8 = the stop bit, RI = 1.
        /// </summary>
        [Test]
        public void Mode1_ReceivesFrameFromPin()
        {
            SetUpFastTimer1Clock();
            S.SCON = 0x40 | Mcs51Sfr.SconREN;
            DriveRxd(true, 20);
            SendFrame(0xA7, 8, true);
            DriveRxd(true, 20);
            Assert.That(S.SCON & Mcs51Sfr.SconRI, Is.Not.EqualTo(0));
            Assert.That(S.SbufReceive, Is.EqualTo(0xA7));
            Assert.That(S.SCON & Mcs51Sfr.SconRB8, Is.Not.EqualTo(0));
        }

        /// <summary>
        /// A received frame is lost when RI is still set (page 3-20).
        /// </summary>
        [Test]
        public void Mode1_FrameLostWhileRiSet()
        {
            SetUpFastTimer1Clock();
            S.SCON = 0x40 | Mcs51Sfr.SconREN | Mcs51Sfr.SconRI;
            S.SbufReceive = 0x00;
            DriveRxd(true, 20);
            SendFrame(0x3C, 8, true);
            DriveRxd(true, 20);
            Assert.That(S.SbufReceive, Is.EqualTo(0x00));
        }

        /// <summary>
        /// A start bit shorter than half a bit time is rejected (page 3-20).
        /// </summary>
        [Test]
        public void Mode1_FalseStartBitRejected()
        {
            SetUpFastTimer1Clock();
            S.SCON = 0x40 | Mcs51Sfr.SconREN;
            DriveRxd(true, 20);
            DriveRxd(false, 3); // a glitch
            DriveRxd(true, 200);
            Assert.That(S.SCON & Mcs51Sfr.SconRI, Is.EqualTo(0));
        }

        /// <summary>
        /// Mode 3 with SM2 = 1: a frame whose ninth bit is 0 is not taken; one with ninth bit 1 is
        /// (pages 2-19 and 3-22).
        /// </summary>
        [Test]
        public void Mode3_Sm2FiltersOnNinthBit()
        {
            SetUpFastTimer1Clock();
            S.SCON = 0xC0 | Mcs51Sfr.SconSM2 | Mcs51Sfr.SconREN;
            DriveRxd(true, 20);
            SendFrame(0x12, 9, false);
            DriveRxd(true, 20);
            Assert.That(S.SCON & Mcs51Sfr.SconRI, Is.EqualTo(0));

            SendFrame(0x34, 9, true);
            DriveRxd(true, 20);
            Assert.That(S.SCON & Mcs51Sfr.SconRI, Is.Not.EqualTo(0));
            Assert.That(S.SbufReceive, Is.EqualTo(0x34));
            Assert.That(S.SCON & Mcs51Sfr.SconRB8, Is.Not.EqualTo(0));
        }

        /// <summary>
        /// Mode 0 reception: starts on REN = 1 and RI = 0, RI at the 10th cycle.
        /// </summary>
        [Test]
        public void Mode0_ReceivesEightBits()
        {
            Cpu.SetPortInput(3, 0xFF);
            Load(0xD2, 0x9C); // SETB REN
            Step();
            Steps(9);
            Assert.That(S.SCON & Mcs51Sfr.SconRI, Is.EqualTo(0));
            Step();
            Assert.That(S.SCON & Mcs51Sfr.SconRI, Is.Not.EqualTo(0));
            Assert.That(S.SbufReceive, Is.EqualTo(0xFF));
        }

        /// <summary>
        /// SBUF read gives the receive buffer, not the byte last written.
        /// </summary>
        [Test]
        public void Sbuf_ReadIsReceiveBuffer()
        {
            S.SbufReceive = 0x42;
            Load(0xF5, Mcs51Sfr.SBUF, 0xE5, Mcs51Sfr.SBUF);
            S.ACC = 0x99;
            Steps(2);
            Assert.That(S.ACC, Is.EqualTo(0x42));
        }

        private void OnTransmitted(byte data, bool ninthBit)
        {
            _sent++;
            _sentData = data;
            _sentNinth = ninthBit;
        }

        // Timer 1 in mode 2 reloading FFh overflows every machine cycle; with SMOD = 1 that is one
        // 16x serial tick per cycle, so a bit time is 16 cycles.
        private void SetUpFastTimer1Clock()
        {
            S.TMOD = 0x20;
            S.TH1 = 0xFF;
            S.TL1 = 0xFF;
            S.TCON = Mcs51Sfr.TconTR1;
            S.PCON = Mcs51Sfr.PconSMOD;
        }

        private void DriveRxd(bool high, int cycles)
        {
            Cpu.SetPortInput(3, high ? (byte)0xFF : (byte)0xFE);
            Steps(cycles);
        }

        private void SendFrame(byte data, int dataBits, bool lastBit)
        {
            DriveRxd(false, 16); // start bit
            for (int i = 0; i < 8; i++) DriveRxd(((data >> i) & 1) != 0, 16);
            if (dataBits == 9) DriveRxd(lastBit, 16); // ninth bit
            else if (!lastBit) DriveRxd(false, 16);
            else DriveRxd(true, 16); // stop bit
            if (dataBits == 9) DriveRxd(true, 16); // stop bit
        }
    }
}
