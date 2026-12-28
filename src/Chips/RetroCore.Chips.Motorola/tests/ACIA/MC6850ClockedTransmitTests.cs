//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Motorola.ACIA.MC6850;
using NUnit.Framework;

namespace RetroCore.Chips.Motorola.Tests.ACIA
{
    /// <summary>
    /// The MC6850 transmitter run on its TxCLK (<see cref="MC6850ACIA.ClockedTransmit"/>), checked
    /// against the data sheet: the counter divide select bits, the transfer from the transmit data
    /// register to the shift register within one bit time, TDRE and the transmit interrupt on that
    /// transfer, the character length from the word select bits, and master reset.
    /// </summary>
    [TestFixture]
    public class MC6850ClockedTransmitTests
    {
        private const uint BaseAddress = 0x18;
        private const uint RegStatusOrControl = BaseAddress;
        private const uint RegData = BaseAddress + 1;
        private const byte StatusTDRE = 0x02;
        private const byte StatusIRQ = 0x80;

        // Control: master reset, then divide by 16 (CR1 CR0 = 01), 8 bits + 1 stop bit (CR4-CR2 =
        // 101, 10 bit times), transmit interrupt enabled (CR6 CR5 = 01).
        private const byte MasterReset = 0x03;
        private const byte Divide16EightNoneOneTxIrq = 0x01 | 0x14 | 0x20;

        private MC6850ACIA _acia = null!;
        private List<byte> _sent = null!;

        [SetUp]
        public void SetUp()
        {
            _acia = new MC6850ACIA(BaseAddress, 2, "Printer ACIA") { ClockedTransmit = true };
            _sent = new List<byte>();
            _acia.OnTransmitData += v => _sent.Add(v);
            _acia.WriteByte(RegStatusOrControl, MasterReset);
        }

        /// <summary>
        /// A byte written to an idle transmitter moves to the shift register at the next bit
        /// boundary (16 TxCLK edges at divide by 16): TDRE and the transmit interrupt come back
        /// then, and the byte leaves after its 10 bit times (start, 8 data, 1 stop).
        /// </summary>
        [Test]
        public void AByte_LoadsWithinOneBitTime_AndLeavesAfterItsCharacterTime()
        {
            _acia.WriteByte(RegStatusOrControl, Divide16EightNoneOneTxIrq);
            _acia.WriteByte(RegData, 0x41);
            Assert.That(_acia.ReadByte(RegStatusOrControl) & StatusTDRE, Is.EqualTo(0), "TDRE is low after the write");

            Edges(15);
            Assert.That(_acia.ReadByte(RegStatusOrControl) & StatusTDRE, Is.EqualTo(0), "not yet one bit time");
            Edges(1);
            byte status = _acia.ReadByte(RegStatusOrControl);
            Assert.That(status & StatusTDRE, Is.EqualTo(StatusTDRE), "the TDR emptied into the shift register");
            Assert.That(status & StatusIRQ, Is.EqualTo(StatusIRQ), "the transmit interrupt is enabled, so TDRE raises IRQ");
            Assert.That(_sent, Is.Empty, "the byte is still being shifted out");

            Edges(10 * 16 - 1);
            Assert.That(_sent, Is.Empty, "one TxCLK edge before the end of the stop bit");
            Edges(1);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41 }));
        }

        /// <summary>
        /// Given to the scheduler, the chip sleeps between its events. The bytes leave on the same
        /// TxCLK cycles as in a chip that gets every edge, also when the program changes the divider
        /// in between.
        /// </summary>
        [Test]
        public void ASleepingChip_SendsOnTheSameCyclesAsOneThatGetsEveryEdge()
        {
            const byte Divide64 = 0x02 | 0x14;
            const int ChangeAt = 50;
            MC6850ACIA sleeper = new MC6850ACIA(BaseAddress, 2, "Sleeper") { ClockedTransmit = true };
            long now = 0;
            long passed = 0;
            List<long> sleeperTimes = new List<long>();
            List<long> edgeTimes = new List<long>();
            sleeper.OnTransmitData += v => sleeperTimes.Add(now);
            _acia.OnTransmitData += v => edgeTimes.Add(now);
            sleeper.AttachWake(() =>
            {
                if (now > passed) sleeper.Clock(new SchedulerTick(0, now, now - passed));
                passed = now;
            }, 500_000);
            sleeper.WriteByte(RegStatusOrControl, MasterReset);
            MC6850ACIA[] both = { sleeper, _acia };
            for (int i = 0; i < both.Length; i++)
            {
                both[i].WriteByte(RegStatusOrControl, Divide64);
                both[i].WriteByte(RegData, 0x41);
            }

            long due = sleeper.ClocksUntilWork() + 1;
            for (now = 1; now <= 2000; now++)
            {
                Edges(1);
                if (now == due)
                {
                    sleeper.Clock(new SchedulerTick(0, now, now - passed));
                    passed = now;
                }
                if (now == ChangeAt || now == 100)
                {
                    for (int i = 0; i < both.Length; i++)
                    {
                        if (now == ChangeAt) both[i].WriteByte(RegStatusOrControl, Divide16EightNoneOneTxIrq);
                        else both[i].WriteByte(RegData, 0x42);
                    }
                }
                if (passed == now)
                {
                    long idle = sleeper.ClocksUntilWork();
                    due = idle == IWakeableDevice.NoWorkUntilWoken ? long.MaxValue : now + idle + 1;
                }
            }

            Assert.That(edgeTimes, Has.Count.EqualTo(2));
            Assert.That(sleeperTimes, Is.EqualTo(edgeTimes));
        }

        /// <summary>
        /// A byte written while another is shifted out waits in the TDR (TDRE low) and starts the
        /// moment the first one is complete.
        /// </summary>
        [Test]
        public void ASecondByte_WaitsInTheTdr_AndFollowsAtOnce()
        {
            _acia.WriteByte(RegStatusOrControl, Divide16EightNoneOneTxIrq);
            _acia.WriteByte(RegData, 0x41);
            Edges(16);
            _acia.WriteByte(RegData, 0x42);
            Assert.That(_acia.ReadByte(RegStatusOrControl) & StatusTDRE, Is.EqualTo(0), "the second byte waits in the TDR");

            Edges(10 * 16);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41 }));
            Assert.That(_acia.ReadByte(RegStatusOrControl) & StatusTDRE, Is.EqualTo(StatusTDRE), "the second byte moved into the shift register as the first finished");
            Edges(10 * 16);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41, 0x42 }));
        }

        /// <summary>
        /// The word select bits set the character length: 7 bits + even parity + 2 stop bits
        /// (CR4-CR2 = 000) is 11 bit times; at divide by 1 one bit time is one edge.
        /// </summary>
        [Test]
        public void SevenEvenTwoStop_IsElevenBitTimes()
        {
            _acia.WriteByte(RegStatusOrControl, 0x00);
            _acia.WriteByte(RegData, 0x41);
            Edges(1 + 10);
            Assert.That(_sent, Is.Empty);
            Edges(1);
            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41 }));
        }

        /// <summary>
        /// Master reset initializes the transmitter: while CR1 and CR0 stay at 11 the transmitter
        /// does not run, and the byte that was waiting is dropped, so it is not sent once the chip
        /// is set to a running format again.
        /// </summary>
        [Test]
        public void MasterReset_DropsTheWaitingByte_AndHoldsTheTransmitter()
        {
            _acia.WriteByte(RegStatusOrControl, 0x14);
            _acia.WriteByte(RegData, 0x41);
            _acia.WriteByte(RegStatusOrControl, MasterReset);
            Edges(100);
            Assert.That(_sent, Is.Empty, "held while in master reset");
            _acia.WriteByte(RegStatusOrControl, 0x14);
            Edges(100);
            Assert.That(_sent, Is.Empty, "the waiting byte was dropped");
        }

        /// <summary>
        /// Without <see cref="MC6850ACIA.ClockedTransmit"/> the chip keeps its old behaviour: the
        /// byte goes out the moment it is written and no clock is needed.
        /// </summary>
        [Test]
        public void WithoutClockedTransmit_TheByteGoesOutAtOnce()
        {
            MC6850ACIA plain = new MC6850ACIA(BaseAddress, 2, "Plain");
            List<byte> sent = new List<byte>();
            plain.OnTransmitData += v => sent.Add(v);
            plain.WriteByte(RegStatusOrControl, MasterReset);
            plain.WriteByte(RegStatusOrControl, 0x15);
            plain.WriteByte(RegData, 0x41);
            Assert.That(sent, Is.EqualTo(new byte[] { 0x41 }));
        }

        /// <summary>
        /// <see cref="MC6850ACIA.DataBits"/> follows CR4: 7 for the four 7-bit formats, 8 for the
        /// four 8-bit formats (data sheet, Word Select Bits).
        /// </summary>
        [Test]
        public void DataBits_FollowsCr4()
        {
            for (int ws = 0; ws < 8; ws++)
            {
                _acia.WriteByte(RegStatusOrControl, (byte)(0x01 | (ws << 2)));
                Assert.That(_acia.DataBits, Is.EqualTo(ws < 4 ? 7 : 8), "word select " + ws);
            }
        }

        private void Edges(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _acia.SetExternalClock(false);
                _acia.SetExternalClock(true);
            }
        }
    }
}
