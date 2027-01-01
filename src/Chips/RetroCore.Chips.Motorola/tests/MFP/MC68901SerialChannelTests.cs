//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Motorola.MFP.MC68901;

namespace RetroCore.Chips.Motorola.Tests.MFP
{
    /// <summary>
    /// The serial channel of the MC68901, rule by rule, against the data sheet.
    /// </summary>
    /// <remarks>
    /// Source: Motorola, MC68901 Multi-Function Peripheral, data sheet of January 1984, section 6: the formats
    /// (6.1, pages 6-1 and 6-2), the control register (Figure 6-2, page 6-3), the receiver and its interrupt
    /// channels (6.2 and 6.2.1, pages 6-2 and 6-4), the receiver status register (Figure 6-3, pages 6-4 and 6-5),
    /// the transmitter (6.3, page 6-6) and the transmitter status register (Figure 6-4, page 6-7). The channel
    /// numbers are those of Table 3-1, page 3-1.
    /// </remarks>
    [TestFixture]
    public class MC68901SerialChannelTests
    {
        private const uint BaseAddress = 0xFFFA00;
        private const uint Iera = BaseAddress + 0x07;
        private const uint Ipra = BaseAddress + 0x0B;
        private const uint Imra = BaseAddress + 0x13;
        private const uint Tcdcr = BaseAddress + 0x1D;
        private const uint Tddr = BaseAddress + 0x25;
        private const uint Scr = BaseAddress + 0x27;
        private const uint Ucr = BaseAddress + 0x29;
        private const uint Rsr = BaseAddress + 0x2B;
        private const uint Tsr = BaseAddress + 0x2D;
        private const uint Udr = BaseAddress + 0x2F;

        // Bits of IERA, IPRA and IMRA: channels 12, 11, 10 and 9.
        private const byte ReceiveFull = 0x10;
        private const byte ReceiveError = 0x08;
        private const byte TransmitEmpty = 0x04;
        private const byte TransmitError = 0x02;

        // UCR: asynchronous, 8 bits, 1 start and 1 stop bit, no parity; with the clock divided by 16 and by 1.
        private const byte AsyncBy16 = 0x88;
        private const byte AsyncBy1 = 0x08;

        // UCR: synchronous, 8 bits, no parity, clock divided by 1.
        private const byte Sync = 0x00;

        // RSR.
        private const byte BufferFull = 0x80;
        private const byte Overrun = 0x40;
        private const byte Found = 0x08;
        private const byte Match = 0x04;
        private const byte Strip = 0x02;
        private const byte ReceiverOn = 0x01;

        // TSR.
        private const byte BufferEmpty = 0x80;
        private const byte Underrun = 0x40;
        private const byte AutoTurnaround = 0x20;
        private const byte End = 0x10;
        private const byte Break = 0x08;
        private const byte Loopback = 0x06;
        private const byte TransmitterOn = 0x01;

        private const byte SyncCharacter = 0x16;

        private MC68901MFP _mfp = null!;
        private List<byte> _sent = null!;
        private List<long> _sentAtClock = null!;
        private long _clock;

        [SetUp]
        public void SetUp()
        {
            _mfp = new MC68901MFP(BaseAddress, 0x40);
            _sent = new List<byte>();
            _sentAtClock = new List<long>();
            _clock = 0;
            _mfp.OnSerialByteTransmit += data =>
            {
                _sent.Add(data);
                _sentAtClock.Add(_clock);
            };
        }

        // ------------------------------------------------------------------ the synchronous receiver

        [Test]
        public void SyncSearch_WordsThatDoNotMatch_AreNotTaken()
        {
            StartSyncReceiver(Strip);

            _mfp.ReceiveSerialByte(0x41);
            _mfp.ReceiveSerialByte(0x42);

            Assert.That(_mfp.PeekByte(Rsr) & (BufferFull | Found), Is.EqualTo(0));
        }

        [Test]
        public void SyncSearch_Match_SetsFound_AsksOnErrorChannel_AndIsNotLoaded()
        {
            StartSyncReceiver(Strip);
            _mfp.WriteByte(Iera, ReceiveFull | ReceiveError);

            _mfp.ReceiveSerialByte(SyncCharacter);

            Assert.Multiple(() =>
            {
                Assert.That(_mfp.PeekByte(Rsr) & Found, Is.EqualTo(Found), "F/S is set when a match is found");
                Assert.That(_mfp.PeekByte(Rsr) & BufferFull, Is.EqualTo(0), "the sync character that ends the search is not loaded");
                Assert.That(_mfp.PeekByte(Ipra), Is.EqualTo(ReceiveError), "an interrupt on the receive error channel");
            });
        }

        [Test]
        public void SyncFound_DataWord_IsLoaded_AndFoundStays()
        {
            StartSyncReceiver(Strip);
            _mfp.ReceiveSerialByte(SyncCharacter);

            _mfp.ReceiveSerialByte(0x41);

            Assert.Multiple(() =>
            {
                Assert.That(_mfp.PeekByte(Rsr) & (BufferFull | Found | Match), Is.EqualTo(BufferFull | Found));
                Assert.That(_mfp.ReadByte(Udr), Is.EqualTo(0x41));
            });
        }

        [Test]
        public void SyncFound_StripBitOne_SyncCharacterIsLoaded_WithMatchFlag()
        {
            StartSyncReceiver(Strip);
            _mfp.ReceiveSerialByte(SyncCharacter);

            _mfp.ReceiveSerialByte(SyncCharacter);

            Assert.Multiple(() =>
            {
                Assert.That(_mfp.PeekByte(Rsr) & (BufferFull | Match), Is.EqualTo(BufferFull | Match));
                Assert.That(_mfp.ReadByte(Udr), Is.EqualTo(SyncCharacter));
            });
        }

        [Test]
        public void SyncFound_StripBitZero_SyncCharacterIsNotLoaded()
        {
            StartSyncReceiver(0);
            _mfp.ReceiveSerialByte(SyncCharacter);

            _mfp.ReceiveSerialByte(SyncCharacter);

            Assert.That(_mfp.PeekByte(Rsr) & BufferFull, Is.EqualTo(0));
        }

        [Test]
        public void SyncFound_SoftwareClearsFound_ReceiverSearchesAgain()
        {
            StartSyncReceiver(Strip);
            _mfp.ReceiveSerialByte(SyncCharacter);
            _mfp.WriteByte(Rsr, Strip | ReceiverOn);

            _mfp.ReceiveSerialByte(0x41);

            Assert.That(_mfp.PeekByte(Rsr) & (BufferFull | Found), Is.EqualTo(0));
        }

        // ------------------------------------------------------------------ the receiver's two channels, overrun

        [Test]
        public void ErrorChannelOff_SyncFound_AsksOnBufferFullChannel()
        {
            StartSyncReceiver(Strip);
            _mfp.WriteByte(Iera, ReceiveFull);

            _mfp.ReceiveSerialByte(SyncCharacter);

            Assert.That(_mfp.PeekByte(Ipra), Is.EqualTo(ReceiveFull));
        }

        [Test]
        public void Overrun_IsShownOnlyAfterTheDataRegisterIsRead()
        {
            StartAsyncReceiver();
            _mfp.ReceiveSerialByte(0x41);
            _mfp.ReceiveSerialByte(0x42);
            byte statusBefore = _mfp.PeekByte(Rsr);

            byte data = _mfp.ReadByte(Udr);

            Assert.Multiple(() =>
            {
                Assert.That(statusBefore & Overrun, Is.EqualTo(0), "not yet, while the buffer is full");
                Assert.That(data, Is.EqualTo(0x41), "the buffer is not written over");
                Assert.That(_mfp.PeekByte(Rsr) & (Overrun | BufferFull), Is.EqualTo(Overrun));
                Assert.That(_mfp.ReadByte(Rsr) & Overrun, Is.EqualTo(Overrun));
                Assert.That(_mfp.PeekByte(Rsr) & Overrun, Is.EqualTo(0), "a read of RSR clears it");
            });
        }

        [Test]
        public void Overrun_NoWordIsTaken_UntilTheStatusIsRead()
        {
            StartAsyncReceiver();
            _mfp.ReceiveSerialByte(0x41);
            _mfp.ReceiveSerialByte(0x42);
            _mfp.ReadByte(Udr);

            _mfp.ReceiveSerialByte(0x43);
            byte whileOverrun = _mfp.PeekByte(Rsr);
            _mfp.ReadByte(Rsr);
            _mfp.ReceiveSerialByte(0x44);

            Assert.Multiple(() =>
            {
                Assert.That(whileOverrun & BufferFull, Is.EqualTo(0));
                Assert.That(_mfp.PeekByte(Rsr) & BufferFull, Is.EqualTo(BufferFull));
                Assert.That(_mfp.ReadByte(Udr), Is.EqualTo(0x44));
            });
        }

        [Test]
        public void ErrorChannelOn_Overrun_AsksOnErrorChannelOnly()
        {
            StartAsyncReceiver();
            _mfp.WriteByte(Iera, ReceiveFull | ReceiveError);
            _mfp.ReceiveSerialByte(0x41);
            _mfp.ReceiveSerialByte(0x42);
            _mfp.WriteByte(Ipra, 0x00);

            _mfp.ReadByte(Udr);

            Assert.That(_mfp.PeekByte(Ipra), Is.EqualTo(ReceiveError));
        }

        [Test]
        public void ErrorChannelOff_Overrun_AsksOnBufferFullChannel()
        {
            StartAsyncReceiver();
            _mfp.WriteByte(Iera, ReceiveFull);
            _mfp.ReceiveSerialByte(0x41);
            _mfp.ReceiveSerialByte(0x42);
            _mfp.WriteByte(Ipra, 0x00);

            _mfp.ReadByte(Udr);

            Assert.That(_mfp.PeekByte(Ipra), Is.EqualTo(ReceiveFull));
        }

        // ------------------------------------------------------------------ the transmitter without a clock

        [Test]
        public void DataWrittenWhileDisabled_StaysInTheBuffer_AndIsSentWhenEnabled()
        {
            _mfp.WriteByte(Ucr, AsyncBy16);
            _mfp.WriteByte(Udr, 0x41);
            int sentWhileDisabled = _sent.Count;
            byte statusWhileDisabled = _mfp.PeekByte(Tsr);

            _mfp.WriteByte(Tsr, TransmitterOn);

            Assert.Multiple(() =>
            {
                Assert.That(sentWhileDisabled, Is.EqualTo(0));
                Assert.That(statusWhileDisabled & BufferEmpty, Is.EqualTo(0), "no buffer empty condition while disabled");
                Assert.That(_sent, Is.EqualTo(new byte[] { 0x41 }));
                Assert.That(_mfp.PeekByte(Tsr) & BufferEmpty, Is.EqualTo(BufferEmpty));
            });
        }

        [Test]
        public void NoClockNamed_CharacterLeavesAtOnce_AndNoUnderrunIsSeen()
        {
            _mfp.WriteByte(Ucr, AsyncBy16);
            StartTimerD(2);
            _mfp.WriteByte(Tsr, TransmitterOn);

            _mfp.WriteByte(Udr, 0x41);
            int sentAtOnce = _sent.Count;
            Ticks(10_000);

            Assert.Multiple(() =>
            {
                Assert.That(sentAtOnce, Is.EqualTo(1));
                Assert.That(_mfp.PeekByte(Tsr) & Underrun, Is.EqualTo(0));
            });
        }

        [Test]
        public void Disable_NothingOnItsWay_SetsEndAtOnce_AndAsksOnErrorChannel()
        {
            _mfp.WriteByte(Ucr, AsyncBy16);
            _mfp.WriteByte(Iera, TransmitError);
            _mfp.WriteByte(Tsr, TransmitterOn);

            _mfp.WriteByte(Tsr, 0x00);

            Assert.Multiple(() =>
            {
                Assert.That(_mfp.PeekByte(Tsr) & End, Is.EqualTo(End));
                Assert.That(_mfp.PeekByte(Ipra), Is.EqualTo(TransmitError));
            });
        }

        [Test]
        public void Enable_ClearsEnd()
        {
            _mfp.WriteByte(Tsr, TransmitterOn);
            _mfp.WriteByte(Tsr, 0x00);

            _mfp.WriteByte(Tsr, TransmitterOn);

            Assert.That(_mfp.PeekByte(Tsr) & End, Is.EqualTo(0));
        }

        [Test]
        public void AutoTurnaround_NothingOnItsWay_EnablesReceiverAtOnce_AndClearsItself()
        {
            _mfp.WriteByte(Ucr, AsyncBy16);
            _mfp.WriteByte(Tsr, AutoTurnaround | TransmitterOn);
            byte receiverBefore = _mfp.PeekByte(Rsr);

            _mfp.WriteByte(Tsr, AutoTurnaround);

            Assert.Multiple(() =>
            {
                Assert.That(receiverBefore & ReceiverOn, Is.EqualTo(0));
                Assert.That(_mfp.PeekByte(Rsr) & ReceiverOn, Is.EqualTo(ReceiverOn));
                Assert.That(_mfp.PeekByte(Tsr) & AutoTurnaround, Is.EqualTo(0));
            });
        }

        [Test]
        public void Break_HoldsTheCharacterBack_UntilItIsCleared()
        {
            _mfp.WriteByte(Ucr, AsyncBy16);
            _mfp.WriteByte(Tsr, Break | TransmitterOn);
            _mfp.WriteByte(Udr, 0x41);
            int sentInBreak = _sent.Count;
            byte statusInBreak = _mfp.PeekByte(Tsr);

            _mfp.WriteByte(Tsr, TransmitterOn);

            Assert.Multiple(() =>
            {
                Assert.That(sentInBreak, Is.EqualTo(0));
                Assert.That(statusInBreak & BufferEmpty, Is.EqualTo(0), "when B is set, BE cannot be set");
                Assert.That(_sent, Is.EqualTo(new byte[] { 0x41 }));
            });
        }

        // ------------------------------------------------------------------ loopback

        [Test]
        public void Loopback_SentCharacter_ComesToTheReceiver()
        {
            _mfp.WriteByte(Ucr, AsyncBy16);
            _mfp.WriteByte(Rsr, ReceiverOn);
            _mfp.WriteByte(Tsr, Loopback | TransmitterOn);

            _mfp.WriteByte(Udr, 0x5A);

            Assert.Multiple(() =>
            {
                Assert.That(_mfp.PeekByte(Rsr) & BufferFull, Is.EqualTo(BufferFull));
                Assert.That(_mfp.ReadByte(Udr), Is.EqualTo(0x5A));
            });
        }

        [Test]
        public void Loopback_CharacterFromOutside_IsNotTaken()
        {
            _mfp.WriteByte(Ucr, AsyncBy16);
            _mfp.WriteByte(Rsr, ReceiverOn);
            _mfp.WriteByte(Tsr, Loopback | TransmitterOn);

            _mfp.ReceiveSerialByte(0x41);

            Assert.That(_mfp.PeekByte(Rsr) & BufferFull, Is.EqualTo(0));
        }

        [Test]
        public void Loopback_WithClock_CharacterComesToTheReceiverAtTheEndOfItsTime()
        {
            StartTimedTransmitter(AsyncBy1, 1, Loopback);
            _mfp.WriteByte(Rsr, ReceiverOn);

            _mfp.WriteByte(Udr, 0x5A);
            byte whileOnItsWay = _mfp.PeekByte(Rsr);
            TicksUntilSent(1);

            Assert.Multiple(() =>
            {
                Assert.That(whileOnItsWay & BufferFull, Is.EqualTo(0));
                Assert.That(_mfp.ReadByte(Udr), Is.EqualTo(0x5A));
            });
        }

        // ------------------------------------------------------------------ the time a character takes

        // Timer D in the delay mode, prescaler 4, data register n: a time-out every 4n clocks, so one cycle of
        // its output every 8n clocks. 8 bits, 1 start and 1 stop bit are 10 bits: 160 cycles with the clock
        // divided by 16, 10 cycles divided by 1. With a clock of 2 457 600 Hz, n = 2 and divide by 16 is 9600
        // bits a second and n = 1 is 19 200; n = 96 and divide by 1 is 3200.
        [TestCase(AsyncBy16, 2, 160 * 8 * 2)]
        [TestCase(AsyncBy16, 1, 160 * 8 * 1)]
        [TestCase(AsyncBy1, 2, 10 * 8 * 2)]
        [TestCase(AsyncBy1, 96, 10 * 8 * 96)]
        public void CharacterTime_FollowsTheClockModeAndTheTimer(byte format, int timerData, int clocksForOneCharacter)
        {
            StartTimedTransmitter(format, timerData, 0);
            _mfp.WriteByte(Udr, 0x41);
            _mfp.WriteByte(Udr, 0x42);

            TicksUntilSent(2);

            Assert.Multiple(() =>
            {
                Assert.That(_sent, Is.EqualTo(new byte[] { 0x41, 0x42 }));
                Assert.That(_sentAtClock[1] - _sentAtClock[0], Is.EqualTo(clocksForOneCharacter));
            });
        }

        [Test]
        public void CharacterTime_FirstCharacterAfterEnabling_HasOneBitBeforeIt()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);

            _mfp.WriteByte(Udr, 0x41);
            TicksUntilSent(1);

            // The output of timer D first goes high after 4 clocks and then every 8: the 11th rising edge
            // (one bit before the word, and the 10 bits of the word) is at clock 4 + 10 * 8.
            Assert.That(_sentAtClock[0], Is.EqualTo(84));
        }

        [TestCase((byte)0x08, 10)]   // 8 bits, 1 stop bit
        [TestCase((byte)0x18, 11)]   // 8 bits, 2 stop bits
        [TestCase((byte)0x0C, 11)]   // 8 bits, parity, 1 stop bit
        [TestCase((byte)0x68, 7)]    // 5 bits, 1 stop bit
        [TestCase((byte)0x00, 8)]    // synchronous, 8 bits
        [TestCase((byte)0x04, 9)]    // synchronous, 8 bits and parity
        public void CharacterTime_CountsTheBitsOfTheFormat(byte format, int bits)
        {
            StartTimedTransmitter(format, 1, 0);
            _mfp.WriteByte(Udr, 0x01);
            _mfp.WriteByte(Udr, 0x02);

            TicksUntilSent(2);

            Assert.That(_sentAtClock[1] - _sentAtClock[0], Is.EqualTo(bits * 8));
        }

        [Test]
        public void CharacterTime_OneAndAHalfStopBits_DivideBy16()
        {
            StartTimedTransmitter(0x90, 1, 0);
            _mfp.WriteByte(Udr, 0x01);
            _mfp.WriteByte(Udr, 0x02);

            TicksUntilSent(2);

            Assert.That(_sentAtClock[1] - _sentAtClock[0], Is.EqualTo((9 * 16 + 24) * 8));
        }

        [Test]
        public void BufferEmpty_IsSetWhenTheWordMovesToTheShiftRegister_NotWhenItHasLeft()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Iera, TransmitEmpty);

            _mfp.WriteByte(Udr, 0x41);
            byte afterFirst = _mfp.PeekByte(Tsr);
            _mfp.WriteByte(Ipra, 0x00);
            _mfp.WriteByte(Udr, 0x42);
            byte afterSecond = _mfp.PeekByte(Tsr);
            byte pendingAfterSecond = _mfp.PeekByte(Ipra);
            TicksUntilSent(1);

            Assert.Multiple(() =>
            {
                Assert.That(_sent.Count, Is.EqualTo(1));
                Assert.That(afterFirst & BufferEmpty, Is.EqualTo(BufferEmpty), "the shift register was free");
                Assert.That(afterSecond & BufferEmpty, Is.EqualTo(0), "the shift register is in use");
                Assert.That(pendingAfterSecond, Is.EqualTo(0));
                Assert.That(_mfp.PeekByte(Tsr) & BufferEmpty, Is.EqualTo(BufferEmpty), "the second word moved when the first had left");
                Assert.That(_mfp.PeekByte(Ipra), Is.EqualTo(TransmitEmpty));
            });
        }

        // ------------------------------------------------------------------ underrun

        [Test]
        public void Underrun_IsSetWhenTheCharacterHasLeft_AndTheBufferIsStillEmpty()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Iera, TransmitError);
            _mfp.WriteByte(Udr, 0x41);
            byte whileOnItsWay = _mfp.PeekByte(Tsr);

            TicksUntilSent(1);

            Assert.Multiple(() =>
            {
                Assert.That(whileOnItsWay & Underrun, Is.EqualTo(0));
                Assert.That(_mfp.PeekByte(Tsr) & Underrun, Is.EqualTo(Underrun));
                Assert.That(_mfp.PeekByte(Ipra), Is.EqualTo(TransmitError), "an interrupt on the transmit error channel");
            });
        }

        [Test]
        public void Underrun_NotSet_WhenTheNextWordWasWrittenInTime()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Udr, 0x41);
            _mfp.WriteByte(Udr, 0x42);

            TicksUntilSent(1);

            Assert.That(_mfp.PeekByte(Tsr) & Underrun, Is.EqualTo(0));
        }

        [Test]
        public void Underrun_IsClearedByAReadOfTheStatus_NotByADebuggersLook()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Udr, 0x41);
            TicksUntilSent(1);

            byte look = _mfp.PeekByte(Tsr);
            byte afterLook = _mfp.PeekByte(Tsr);
            byte read = _mfp.ReadByte(Tsr);

            Assert.Multiple(() =>
            {
                Assert.That(look & Underrun, Is.EqualTo(Underrun));
                Assert.That(afterLook & Underrun, Is.EqualTo(Underrun));
                Assert.That(read & Underrun, Is.EqualTo(Underrun));
                Assert.That(_mfp.PeekByte(Tsr) & Underrun, Is.EqualTo(0));
            });
        }

        [Test]
        public void Underrun_IsClearedByDisablingTheTransmitter()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Udr, 0x41);
            TicksUntilSent(1);

            _mfp.WriteByte(Tsr, 0x00);

            Assert.That(_mfp.PeekByte(Tsr) & Underrun, Is.EqualTo(0));
        }

        [Test]
        public void Underrun_AWordWrittenAfterIt_IsSentWithoutClearingTheFlagFirst()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Udr, 0x41);
            TicksUntilSent(1);

            _mfp.WriteByte(Udr, 0x42);
            TicksUntilSent(2);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41, 0x42 }));
        }

        [Test]
        public void Underrun_AtTheEndOfABreak_WhenTheBufferIsStillEmpty()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Tsr, Break | TransmitterOn);
            byte inBreak = _mfp.PeekByte(Tsr);

            _mfp.WriteByte(Tsr, TransmitterOn);

            Assert.Multiple(() =>
            {
                Assert.That(inBreak & Underrun, Is.EqualTo(0));
                Assert.That(_mfp.PeekByte(Tsr) & Underrun, Is.EqualTo(Underrun));
            });
        }

        [Test]
        public void SynchronousUnderrun_SyncCharacterIsSentAsFill_UntilAWordIsWritten()
        {
            _mfp.WriteByte(Ucr, Sync);
            _mfp.WriteByte(Scr, SyncCharacter);
            StartTimedTransmitter(Sync, 1, 0);
            _mfp.WriteByte(Udr, 0x41);

            TicksUntilSent(3);
            _mfp.WriteByte(Udr, 0x42);
            TicksUntilSent(5);

            Assert.Multiple(() =>
            {
                // The word written during the third fill character waits until that one has left.
                Assert.That(_sent, Is.EqualTo(new byte[] { 0x41, SyncCharacter, SyncCharacter, SyncCharacter, 0x42 }));
                Assert.That(_sentAtClock[2] - _sentAtClock[1], Is.EqualTo(8 * 8), "a fill character takes the time of a character");
            });
        }

        [Test]
        public void AsynchronousUnderrun_NothingIsSentAsFill()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Udr, 0x41);

            Ticks(10_000);

            Assert.That(_sent, Is.EqualTo(new byte[] { 0x41 }));
        }

        // ------------------------------------------------------------------ the end of a transmission

        [Test]
        public void Disable_CharacterOnItsWay_IsFinished_ThenEndIsSet_WithoutUnderrun()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Iera, TransmitError);
            _mfp.WriteByte(Udr, 0x41);

            _mfp.WriteByte(Tsr, 0x00);
            byte whileOnItsWay = _mfp.PeekByte(Tsr);
            byte pendingWhileOnItsWay = _mfp.PeekByte(Ipra);
            TicksUntilSent(1);

            Assert.Multiple(() =>
            {
                Assert.That(whileOnItsWay & End, Is.EqualTo(0));
                Assert.That(pendingWhileOnItsWay, Is.EqualTo(0));
                Assert.That(_sent, Is.EqualTo(new byte[] { 0x41 }), "the word on its way continues to completion");
                Assert.That(_mfp.PeekByte(Tsr) & (End | Underrun), Is.EqualTo(End));
                Assert.That(_mfp.PeekByte(Ipra), Is.EqualTo(TransmitError));
            });
        }

        [Test]
        public void Disable_WordInTheBuffer_StaysThere_AndIsSentWhenEnabledAgain()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Udr, 0x41);
            _mfp.WriteByte(Udr, 0x42);

            _mfp.WriteByte(Tsr, 0x00);
            Ticks(10_000);
            int sentWhileDisabled = _sent.Count;
            byte statusWhileDisabled = _mfp.PeekByte(Tsr);
            _mfp.WriteByte(Tsr, TransmitterOn);
            TicksUntilSent(2);

            Assert.Multiple(() =>
            {
                Assert.That(sentWhileDisabled, Is.EqualTo(1));
                Assert.That(statusWhileDisabled & BufferEmpty, Is.EqualTo(0), "no buffer empty condition");
                Assert.That(_sent, Is.EqualTo(new byte[] { 0x41, 0x42 }));
            });
        }

        [Test]
        public void AutoTurnaround_CharacterOnItsWay_EnablesReceiverWhenItIsFinished()
        {
            StartTimedTransmitter(AsyncBy1, 1, AutoTurnaround);
            _mfp.WriteByte(Udr, 0x41);

            _mfp.WriteByte(Tsr, AutoTurnaround);
            byte receiverWhileOnItsWay = _mfp.PeekByte(Rsr);
            byte transmitterWhileOnItsWay = _mfp.PeekByte(Tsr);
            TicksUntilSent(1);

            Assert.Multiple(() =>
            {
                Assert.That(receiverWhileOnItsWay & ReceiverOn, Is.EqualTo(0));
                Assert.That(transmitterWhileOnItsWay & AutoTurnaround, Is.EqualTo(AutoTurnaround));
                Assert.That(_mfp.PeekByte(Rsr) & ReceiverOn, Is.EqualTo(ReceiverOn));
                Assert.That(_mfp.PeekByte(Tsr) & AutoTurnaround, Is.EqualTo(0));
            });
        }

        [Test]
        public void Reset_CharacterOnItsWay_IsLost()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Udr, 0x41);

            _mfp.Reset();
            StartTimerD(1);
            Ticks(10_000);

            Assert.That(_sent, Is.Empty);
        }

        [Test]
        public void TimerStopped_CharacterOnItsWay_Waits()
        {
            StartTimedTransmitter(AsyncBy1, 1, 0);
            _mfp.WriteByte(Udr, 0x41);

            _mfp.WriteByte(Tcdcr, 0x00);
            Ticks(10_000);
            int sentWhileStopped = _sent.Count;
            _mfp.WriteByte(Tcdcr, 0x01);
            TicksUntilSent(1);

            Assert.Multiple(() =>
            {
                Assert.That(sentWhileStopped, Is.EqualTo(0));
                Assert.That(_sent, Is.EqualTo(new byte[] { 0x41 }));
            });
        }

        // ------------------------------------------------------------------ helpers

        private void StartAsyncReceiver()
        {
            _mfp.WriteByte(Ucr, AsyncBy16);
            _mfp.WriteByte(Rsr, ReceiverOn);
        }

        // The synchronous format with the receiver on, in the search mode.
        private void StartSyncReceiver(byte strip)
        {
            _mfp.WriteByte(Ucr, Sync);
            _mfp.WriteByte(Scr, SyncCharacter);
            _mfp.WriteByte(Rsr, (byte)(strip | ReceiverOn));
        }

        // Timer D in the delay mode with the prescaler that divides by 4.
        private void StartTimerD(int data)
        {
            _mfp.WriteByte(Tcdcr, 0x00);
            _mfp.WriteByte(Tddr, (byte)data);
            _mfp.WriteByte(Tcdcr, 0x01);
        }

        // The output of timer D on the transmitter clock pin, the format, and the transmitter on.
        private void StartTimedTransmitter(byte format, int timerData, byte otherTsrBits)
        {
            _mfp.TransmitterClockSource = MfpSerialClockSource.TimerDOutput;
            _mfp.WriteByte(Ucr, format);
            StartTimerD(timerData);
            _mfp.WriteByte(Tsr, (byte)(otherTsrBits | TransmitterOn));
        }

        private void Ticks(int clocks)
        {
            for (int i = 0; i < clocks; i++)
            {
                _clock++;
                _mfp.Tick();
            }
        }

        // Clocks the chip until that many characters have left it; fails when they do not come.
        private void TicksUntilSent(int characters)
        {
            for (int i = 0; i < 2_000_000 && _sent.Count < characters; i++)
            {
                _clock++;
                _mfp.Tick();
            }

            Assert.That(_sent.Count, Is.GreaterThanOrEqualTo(characters), "the characters did not leave the transmitter");
        }
    }
}
