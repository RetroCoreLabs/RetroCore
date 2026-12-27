//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.NDBus;
using RetroCore.Chips.Smc.COM.COM2601;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerSyncModem
{
    /// <summary>
    /// The synchronous modem buffer card (1050) and its COM2601 USRT. Expected values come from
    /// the card drawing (sheet 2A50), the COM2601 data sheet, the SINTRAN driver's IOX values and
    /// ND-830005.3 chapter 17 - see DOCS/ND_SyncModem_1050_Schematic_Reading_2026-11-22.md.
    /// </summary>
    [TestFixture]
    public class TestNDBusSyncModem
    {
        // Register offsets (drawing 2A50, decoder 13D)
        const int IDR = 0, SCW = 1, ISR = 2, ICW = 3, ODW = 5, OSR = 6, OCW = 7;

        /// <summary>Device ticks for one bit at 19200 bit/s (NDBusSyncModem.BitClockTicksPerSecond per second).</summary>
        const double TicksPerTestBit = NDBusSyncModem.BitClockTicksPerSecond / 19200.0;

        NDBusSyncModem _modem = null!;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            Logger.SetDestination(Logger.LogDestination.Console);
            _modem = new NDBusSyncModem(thumbwheel: 0);
        }

        // ===== Identity =====

        [Test]
        public void Modem1_DeviceNumber100_Ident4()
        {
            Assert.That(_modem.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("100")));
            Assert.That(_modem.NDBusAddressLength, Is.EqualTo(8));
            Assert.That(_modem.IdentCode, Is.EqualTo(Numeric.ParseIntValue("4")));
        }

        [Test]
        public void Modem9_DeviceNumber1100()
        {
            var modem9 = new NDBusSyncModem(thumbwheel: 8);
            Assert.That(modem9.NDBusAddressBase, Is.EqualTo(Numeric.ParseIntValue("1100")));
        }

        [Test]
        public void Modem16_IdentNotMultipleOf4_IsRefused()
        {
            Assert.Throws<NotSupportedException>(() => new NDBusSyncModem(thumbwheel: 15));
        }

        // ===== Register map =====

        [Test]
        public void Register4_FailsLoudly()
        {
            Assert.Throws<NotSupportedException>(() => _modem.Read(4));
        }

        // ===== Control bits into the USRT (ICW bits 11-14) =====

        [Test]
        public void ICW_Zero_Gives8BitsNoParity()
        {
            _modem.Write(ICW, 0);
            Assert.That(_modem.Usrt.DataBits, Is.EqualTo(8));
            Assert.That(_modem.Usrt.ParityEnabled, Is.False);
        }

        [TestCase(1 << 11, 7)]
        [TestCase(1 << 12, 6)]
        [TestCase((1 << 11) | (1 << 12), 5)]
        public void ICW_CharacterLengthBits(int value, int expectedBits)
        {
            _modem.Write(ICW, (ushort)value);
            Assert.That(_modem.Usrt.DataBits, Is.EqualTo(expectedBits));
        }

        [Test]
        public void ICW_Bit14_Parity_Bit13_Even()
        {
            _modem.Write(ICW, (ushort)((1 << 14) | (1 << 13)));
            Assert.That(_modem.Usrt.ParityEnabled, Is.True);
            Assert.That(_modem.Usrt.EvenParity, Is.True);
        }

        // ===== Status words =====

        [Test]
        public void InputStatus_NoModem_CarrierMissingBit11()
        {
            // ND-830005.3: status 004200 = CARRIER MISSING + OVERRUN, so bit 11 = 1 means missing.
            ushort status = _modem.Read(ISR);
            Assert.That(status & (1 << 11), Is.Not.Zero);
        }

        [Test]
        public void InputControl_205_ShowsInStatusBits0And2()
        {
            _modem.Write(ICW, (ushort)Numeric.ParseIntValue("205"));
            ushort status = _modem.Read(ISR);
            Assert.That(status & 1, Is.EqualTo(1), "bit 0: character interrupt enabled");
            Assert.That(status & (1 << 2), Is.Not.Zero, "bit 2: input active");
            Assert.That(status & (1 << 12), Is.Zero, "bit 12: DTR on, so the off-bit is clear");
        }

        [Test]
        public void OutputStatus_AfterReset_TransmitterBufferEmpty()
        {
            Assert.That(_modem.Read(OSR) & (1 << 3), Is.Not.Zero);
        }

        [Test]
        public void WriteODW_ClearsReadyForTransfer()
        {
            _modem.Write(ODW, 0x41);
            Assert.That(_modem.Read(OSR) & (1 << 3), Is.Zero);
        }

        // ===== Interrupt and IDENT =====

        [Test]
        public void OutputInterrupt_Control5_RaisesLevel10_IdentClearsEnable()
        {
            _modem.Write(ICW, (ushort)Numeric.ParseIntValue("4"));   // DTR, needed for RTS
            _modem.Write(OCW, 5);
            Assert.That(_modem.InterruptBits & (1 << 10), Is.Zero, "the request is not at the CPU in the same step");
            // The request reaches the CPU two device ticks after the status shows it, so one
            // instruction can still read the status first (NDBusSyncModem.InterruptRequestDelayTicks).
            _modem.Clock();
            _modem.Clock();
            Assert.That(_modem.InterruptBits & (1 << 10), Is.Not.Zero, "buffer empty + enable = level 10");

            ushort ident = _modem.DbgIdent(10);
            Assert.That(ident, Is.EqualTo(_modem.IdentCode));
            Assert.That(_modem.InterruptBits & (1 << 10), Is.Zero, "IDENT cleared the enable");
            Assert.That(_modem.Read(OSR) & 1, Is.Zero, "status bit 0 follows the enable");
        }

        // ===== Sync characters =====

        [Test]
        public void SCW_Bit8Clear_LoadsReceiveSyncOnly()
        {
            // SINTRAN 1026: "sync on 26 received". Receive sync 026, fill unchanged.
            _modem.Write(SCW, (ushort)Numeric.ParseIntValue("1026"));
            RunTestModeLoopback(fill: 0x16, characters: 3);
            // With the fill set to the same character the receiver must find it.
            Assert.That(_modem.Usrt.ReceiverSearchMode, Is.False);
        }

        // ===== Test mode loop-back (ND-830005.3 maintenance mode) =====

        [Test]
        public void TestMode_UnderrunSendsFill_ReceiverFindsSyncAndInterrupts()
        {
            // Receive sync and transmit fill both 026 (SINTRAN 426 + 1026 together = 026 with bits 8,9 clear).
            _modem.Write(SCW, 0x16);
            // ICW: test mode (3), DTR (2), character interrupt (0), receiver reset (10).
            _modem.Write(ICW, (ushort)((1 << 10) | (1 << 3) | (1 << 2) | 1));

            ClockBits(40);

            Assert.That(_modem.Usrt.ReceiverSearchMode, Is.False, "fill characters looped back found sync");
            Assert.That(_modem.Read(ISR) & (1 << 3), Is.Not.Zero, "character available");
            Assert.That(_modem.InterruptBits & (1 << 12), Is.Not.Zero, "level 12 requested");
            Assert.That(_modem.Read(OSR) & (1 << 5), Is.Not.Zero, "sync transmitted (underrun)");
            Assert.That(_modem.Read(IDR), Is.EqualTo(0x16));
        }

        [Test]
        public void TestMode_DataCharacterLoopsBack()
        {
            _modem.Write(SCW, 0x16);
            _modem.Write(ICW, (ushort)((1 << 10) | (1 << 3) | (1 << 2)));
            ClockBits(40);                     // sync found on fill
            _modem.Read(IDR);                  // read it (RDAR)

            WaitForTransmitterEmpty();
            _modem.Write(ODW, 0xC1);
            byte received = ReadNextNonSyncCharacter(maxBits: 80);
            Assert.That(received, Is.EqualTo(0xC1));
        }

        [Test]
        public void TestMode_UnreadCharacter_Overrun()
        {
            _modem.Write(SCW, 0x16);
            _modem.Write(ICW, (ushort)((1 << 10) | (1 << 3) | (1 << 2)));
            ClockBits(40 + 16);                // sync found, then at least one more unread character
            Assert.That(_modem.Read(ISR) & (1 << 7), Is.Not.Zero, "overrun, status bit 7");
        }

        [Test]
        public void ReceiverReset_SearchesAgain()
        {
            _modem.Write(SCW, 0x16);
            _modem.Write(ICW, (ushort)((1 << 10) | (1 << 3) | (1 << 2)));
            ClockBits(40);
            Assert.That(_modem.Usrt.ReceiverSearchMode, Is.False);

            // Change the receive sync to 062 (SINTRAN 1062) and reset: 026 fill must not match.
            _modem.Write(SCW, (ushort)Numeric.ParseIntValue("1062"));
            _modem.Write(ICW, (ushort)((1 << 10) | (1 << 3) | (1 << 2)));
            ClockBits(80);
            Assert.That(_modem.Usrt.ReceiverSearchMode, Is.True);
            Assert.That(_modem.Read(ISR) & (1 << 3), Is.Zero);
        }

        // ===== USRT alone: one batched clock path equals the bit sequence =====

        [Test]
        public void Usrt_ParityBitAppended_Odd()
        {
            var usrt = new COM2601();
            usrt.ControlStrobe(ndb1: false, ndb2: true, npb: false, poe: false); // 7 bits, odd parity
            usrt.TransmitterSyncStrobe(0x00);
            int ones = 0;
            for (int i = 0; i < 8; i++)
                ones += usrt.TransmitClock();
            Assert.That(ones & 1, Is.EqualTo(1), "0x00 with odd parity sends one 1 bit");
        }

        // ===== Helpers =====

        private void ClockBits(int bits)
        {
            int ticks = (int)Math.Ceiling(bits * TicksPerTestBit);
            for (int i = 0; i < ticks; i++)
                _modem.Clock();
        }

        private void RunTestModeLoopback(byte fill, int characters)
        {
            // Load the transmit fill with bit 9 clear and bit 8 set (fill only).
            _modem.Write(SCW, (ushort)(fill | (1 << 8)));
            _modem.Write(ICW, (ushort)((1 << 10) | (1 << 3) | (1 << 2)));
            ClockBits(8 * (characters + 2));
        }

        private void WaitForTransmitterEmpty()
        {
            for (int i = 0; i < 200 && (_modem.Read(OSR) & (1 << 3)) == 0; i++)
                ClockBits(1);
        }

        private byte ReadNextNonSyncCharacter(int maxBits)
        {
            for (int i = 0; i < maxBits; i++)
            {
                ClockBits(1);
                if ((_modem.Read(ISR) & (1 << 3)) != 0)
                {
                    byte c = (byte)_modem.Read(IDR);
                    if (c != 0x16)
                        return c;
                }
            }
            Assert.Fail("no data character received");
            return 0;
        }
    }
}
