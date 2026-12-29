//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The 1050 sync modem card hangs up when the data set is connected and no carrier comes.
    /// </summary>
    /// <remarks>
    /// Drawing 2A50: a 74221 one-shot with 47 kOhm and 10 microfarad starts itself again and again,
    /// about 0.33 s a time (0.69 x R x C, TI data book), and clocks a 7497 that gives its pulse on
    /// the 32nd of each 64 clocks. 31 whole clocks after the start the pulse takes data terminal
    /// ready away: about 10.1 s.
    /// </remarks>
    [TestFixture]
    public sealed class SyncModemTimeoutTests
    {
        private const int ISR = 2, ICW = 3, OSR = 6, OCW = 7;       // the card's registers
        private const ushort Connect = 1 << 2;                      // ICW: connect data set to line
        private const ushort TimeoutOff = 1 << 7;                   // ICW: 1 stops the timeout
        private const ushort RequestToSend = 1 << 2;                // OCW
        private const int InputActive = 1 << 2;                     // ISR
        private const int DataTerminalReadyOff = 1 << 12;           // ISR and OSR

        private sealed class Line : ISyncModemLine
        {
            public bool Dtr;

            public int BitRate { get; set; } = 9600;
            public bool Carrier { get; set; }
            public bool DataSetReady => true;
            public bool ReadyForSending => true;
            public bool CallingIndicator => false;
            public void SetDataTerminalReady(bool on) => Dtr = on;
            public void SetRequestToSend(bool on) { }
            public void TransmitBit(int bit) { }
            public void TransmitCharacterStarted(byte character, bool isFill) { }
            public int ReceiveBit() => 1;
        }

        private NDBusSyncModem _card = null!;
        private Line _line = null!;

        [SetUp]
        public void SetUp()
        {
            _card = new NDBusSyncModem(0);
            _line = new Line();
            _card.AttachLine(_line);
        }

        [Test]
        public void WithoutCarrier_TheCardHangsUp_AfterTenSeconds()
        {
            _card.Write(ICW, Connect);

            Run(9.8);
            Assert.That(_line.Dtr, Is.True, "still connected after 9.8 s");

            Run(0.6);
            Assert.That(_line.Dtr, Is.False, "hung up after 10.4 s");
            Assert.That(_card.Read(ISR) & DataTerminalReadyOff, Is.Not.Zero, "input status bit 12");
            Assert.That(_card.Read(OSR) & DataTerminalReadyOff, Is.Not.Zero, "output status bit 12");
            Assert.That(_card.Read(ISR) & InputActive, Is.Not.Zero, "the other latch of the same bit stays");
        }

        [Test]
        public void AfterAHangUp_TheProgramCanConnectAgain()
        {
            _card.Write(ICW, Connect);
            Run(10.4);
            Assert.That(_line.Dtr, Is.False, "hung up");

            _card.Write(ICW, Connect);
            Assert.That(_line.Dtr, Is.True, "connected again");
            Run(9.4);
            Assert.That(_line.Dtr, Is.True, "with a new ten seconds");
        }

        [Test]
        public void WithInputControlBit7_ThereIsNoTimeout()
        {
            _card.Write(ICW, Connect | TimeoutOff);
            Run(25);
            Assert.That(_line.Dtr, Is.True);
        }

        [Test]
        public void WhileCarrierIsThere_NothingIsCounted_AndTheTenSecondsStartWhenItGoes()
        {
            _line.Carrier = true;
            _card.Write(ICW, Connect);
            Run(25);
            Assert.That(_line.Dtr, Is.True, "with carrier");

            _line.Carrier = false;
            Run(9.4);
            Assert.That(_line.Dtr, Is.True, "9.4 s after the carrier went");
            Run(1.0);
            Assert.That(_line.Dtr, Is.False, "10.4 s after the carrier went");
        }

        [Test]
        public void WhileTheProgramAsksToSend_TheCounterStandsStill()
        {
            _card.Write(ICW, Connect);
            Run(5);
            _card.Write(OCW, RequestToSend);
            Run(20);
            Assert.That(_line.Dtr, Is.True, "nothing counted while sending");

            _card.Write(OCW, 0);
            Run(4.4);
            Assert.That(_line.Dtr, Is.True, "the five seconds from before are kept");
            Run(1.2);
            Assert.That(_line.Dtr, Is.False, "and the rest is counted");
        }

        [Test]
        public void WithoutAModemClock_TheTimerStandsStill()
        {
            _line.BitRate = 0;
            _card.Write(ICW, Connect);
            Run(25);
            Assert.That(_line.Dtr, Is.True);
        }

        private void Run(double seconds)
        {
            long ticks = (long)(seconds * NDBusSyncModem.BitClockTicksPerSecond);
            for (long i = 0; i < ticks; i++) _card.Clock();
        }
    }
}
