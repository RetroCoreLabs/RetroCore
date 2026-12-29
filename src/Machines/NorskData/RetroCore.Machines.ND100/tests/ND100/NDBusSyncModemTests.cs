//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.NDBus.Telnet;
using RetroCore.Buses.NDBus;
using RetroCore.Chips.Smc.COM.COM2601;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// The 1050 synchronous modem card (sheet 2A50) register by register and bit by bit, its
    /// interrupt and IDENT logic, and the COM2601 sync hunt. Expected values come from the
    /// schematic reading (ND-Schematics docs/2A50-reading.md) and the SINTRAN driver's IOX values.
    /// </summary>
    [TestFixture]
    public class NDBusSyncModemTests
    {
        #region Helpers

        /// <summary>Octal literal, as the manuals and the driver write the values.</summary>
        private static ushort O(string octal) => (ushort)Convert.ToInt32(octal, 8);

        private const int IDR = 0, SCW = 1, ISR = 2, ICW = 3, ODW = 5, OSR = 6, OCW = 7;

        /// <summary>Bits 10-14 all set: every modem signal off (no line plugged in).</summary>
        private const ushort ModemSignalsOff = 0x7C00;

        /// <summary>A modem line driven by the test: one bit per card Clock() at this rate.</summary>
        private sealed class FakeLine : ISyncModemLine
        {
            public readonly Queue<int> ReceiveBits = new();
            public readonly List<int> SentBits = new();
            public readonly List<(byte Character, bool IsFill)> SentCharacters = new();
            public int BitRate { get; set; } = (int)NDBusSyncModem.BitClockTicksPerSecond; // one bit per tick
            public bool Carrier { get; set; } = true;
            public bool DataSetReady { get; set; } = true;
            public bool ReadyForSending { get; set; } = true;
            public bool CallingIndicator { get; set; }
            public bool Dtr;
            public bool Rts;
            public void SetDataTerminalReady(bool on) => Dtr = on;
            public void SetRequestToSend(bool on) => Rts = on;
            public void TransmitBit(int bit) => SentBits.Add(bit);
            public void TransmitCharacterStarted(byte character, bool isFill) => SentCharacters.Add((character, isFill));
            public int ReceiveBit() => ReceiveBits.Count > 0 ? ReceiveBits.Dequeue() : 1;

            public void QueueCharacter(int character, int bits = 8)
            {
                for (int i = 0; i < bits; i++)
                    ReceiveBits.Enqueue((character >> i) & 1); // LSB first, as the COM2601 model
            }
        }

        private static (NDBusSyncModem Card, FakeLine Line) CardWithLine()
        {
            var card = new NDBusSyncModem(0);
            var line = new FakeLine();
            card.AttachLine(line);
            return (card, line);
        }

        private static bool Level12(NDBusSyncModem card) => (card.InterruptBits & (1 << 12)) != 0;
        private static bool Level10(NDBusSyncModem card) => (card.InterruptBits & (1 << 10)) != 0;

        /// <summary>
        /// The request reaches the CPU two device ticks after the status shows it (one
        /// instruction can still read the status first); the FakeLine has no bit clock of its
        /// own at this rate, so two ticks move nothing else.
        /// </summary>
        private static void LetRequestReachCpu(NDBusSyncModem card)
        {
            card.Clock();
            card.Clock();
        }

        private static void ClockUntil(NDBusSyncModem card, Func<bool> condition, int maxTicks)
        {
            for (int i = 0; i < maxTicks; i++)
            {
                if (condition())
                    return;
                card.Clock();
            }
            Assert.That(condition(), Is.True, $"condition not reached in {maxTicks} ticks");
        }

        #endregion Helpers

        #region Address, ident, register decode

        [Test]
        public void Modem1_AddressAndIdent()
        {
            var card = new NDBusSyncModem(0);
            Assert.That(card.NDBusAddressBase, Is.EqualTo(O("100")));
            Assert.That(card.NDBusAddressLength, Is.EqualTo(8));
            Assert.That(card.IdentCode, Is.EqualTo(O("4")));
        }

        [TestCase(1, "110", "14")]
        [TestCase(7, "170", "10")]
        [TestCase(8, "1100", "70")]
        [TestCase(14, "1160", "74")]
        public void ModemN_AddressAndIdent(int thumbwheel, string address, string ident)
        {
            var card = new NDBusSyncModem((byte)thumbwheel);
            Assert.That(card.NDBusAddressBase, Is.EqualTo(O(address)));
            Assert.That(card.IdentCode, Is.EqualTo(O(ident)));
            Assert.That(card.IdentCode & 3, Is.EqualTo(0), "ident bits 0-1 are strapped to ground");
        }

        [Test]
        public void Modem16_IdentNotSettable_Throws()
        {
            Assert.Throws<NotSupportedException>(() => new NDBusSyncModem(15));
        }

        [Test]
        public void ModemNumberOutOfRange_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new NDBusSyncModem(16));
        }

        [TestCase(1)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(7)]
        public void Read_NonReadRegister_Throws(int offset)
        {
            var card = new NDBusSyncModem(0);
            Assert.Throws<NotSupportedException>(() => card.Read(offset));
        }

        [TestCase(0)]
        [TestCase(2)]
        [TestCase(4)]
        [TestCase(6)]
        public void Write_NonWriteRegister_Throws(int offset)
        {
            var card = new NDBusSyncModem(0);
            Assert.Throws<NotSupportedException>(() => card.Write(offset, 0));
        }

        #endregion Address, ident, register decode

        #region Status words after reset

        [Test]
        public void Reset_NoLine_InputStatusIsModemSignalsOffOnly()
        {
            var card = new NDBusSyncModem(0);
            Assert.That(card.Read(ISR), Is.EqualTo(ModemSignalsOff));
        }

        [Test]
        public void Reset_NoLine_OutputStatusHasTbmtAndModemSignalsOff()
        {
            var card = new NDBusSyncModem(0);
            // TBMT high: nothing strobed into the transmitter buffer yet (bit 3).
            Assert.That(card.Read(OSR), Is.EqualTo((ushort)(ModemSignalsOff | (1 << 3))));
        }

        #endregion Status words after reset

        #region SCW

        [Test]
        public void Scw_Bit8Clear_LoadsReceiveSyncOnly()
        {
            var (card, line) = CardWithLine();
            card.Write(SCW, O("1026"));     // receive sync 026; bit 9 set = fill not loaded
            card.Write(ICW, O("4"));        // DTR
            card.Write(OCW, O("4"));        // RTS
            card.Clock();                    // first bit: transmitter loads from its sync register (still 0)
            Assert.That(line.SentCharacters[0], Is.EqualTo(((byte)0, true)));

            line.QueueCharacter(O("26"));
            card.Write(ICW, O("2004"));     // receiver reset + DTR
            ClockUntil(card, () => card.Usrt.ReceiverDataAvailable, 40);
            Assert.That(card.Usrt.ReceivedData, Is.EqualTo(O("26")));
        }

        [TestCase("777", 0xFF)]
        [TestCase("426", 0x16)]
        [TestCase("462", 0x32)]
        [TestCase("626", 0x96)]
        public void Scw_Bit9Clear_LoadsTransmitFill(string value, int fill)
        {
            var (card, line) = CardWithLine();
            card.Write(SCW, O(value));
            card.Clock();
            Assert.That(line.SentCharacters[0], Is.EqualTo(((byte)fill, true)));
        }

        #endregion SCW

        #region ICW bits

        [TestCase(0, 1 << 0)]   // IRFTIE -> ISR bit 0
        [TestCase(1, 1 << 1)]   // IERRIE -> ISR bit 1
        [TestCase(9, 1 << 9)]   // CARREN -> ISR bit 9 (and CARRERR bit 8, no carrier: see below)
        [TestCase(15, 1 << 15)] // HALF -> ISR bit 15
        public void Icw_Bit_ShowsInInputStatus(int bit, int statusBit)
        {
            var card = new NDBusSyncModem(0);
            card.Write(ICW, (ushort)(1 << bit));
            Assert.That(card.Read(ISR) & statusBit, Is.EqualTo(statusBit));
        }

        [Test]
        public void Icw_Bit2_SetsDtrInputActiveAndClearsCdstlOffBit()
        {
            var (card, line) = CardWithLine();
            Assert.That(card.Read(ISR) & (1 << 12), Is.EqualTo(1 << 12), "CDSTL off reads 1");
            card.Write(ICW, O("4"));
            int isr = card.Read(ISR);
            Assert.That(isr & (1 << 2), Is.EqualTo(1 << 2), "IACTIVE");
            Assert.That(isr & (1 << 12), Is.EqualTo(0), "CDSTL on reads 0");
            Assert.That(line.Dtr, Is.True);
            card.Write(ICW, 0);
            Assert.That(line.Dtr, Is.False);
        }

        [Test]
        public void Icw_Bit9_NoCarrier_SetsCarrierErrorAndInputError()
        {
            var (card, line) = CardWithLine();
            line.Carrier = false;
            card.Write(ICW, (ushort)(1 << 9));
            int isr = card.Read(ISR);
            Assert.That(isr & (1 << 8), Is.EqualTo(1 << 8), "CARRERR");
            Assert.That(isr & (1 << 4), Is.EqualTo(1 << 4), "IERR");
            Assert.That(isr & (1 << 11), Is.EqualTo(1 << 11), "carrier missing reads 1");
        }

        [Test]
        public void Icw_Bit9_WithCarrier_NoCarrierError()
        {
            var (card, _) = CardWithLine();
            card.Write(ICW, (ushort)(1 << 9));
            Assert.That(card.Read(ISR) & ((1 << 8) | (1 << 4) | (1 << 11)), Is.EqualTo(0));
        }

        [Test]
        public void Icw_Bit4_ClearsCard()
        {
            var (card, line) = CardWithLine();
            card.Write(ICW, O("207"));
            card.Write(OCW, O("7"));
            card.Write(ICW, (ushort)((1 << 4) | O("207")));  // CL wins over the bits in the same write
            Assert.That(card.Read(ISR) & 0x3FF, Is.EqualTo(0));
            Assert.That(card.Read(OSR) & 0x3, Is.EqualTo(0));
            Assert.That(line.Dtr, Is.False);
            Assert.That(line.Rts, Is.False);
        }

        [Test]
        public void Icw_Bit10_ReceiverReset_ClearsFlagsAndStartsHunt()
        {
            var (card, line) = CardWithLine();
            card.Write(SCW, O("1026"));
            line.QueueCharacter(O("26"));
            card.Write(ICW, O("2004"));
            ClockUntil(card, () => card.Usrt.ReceiverDataAvailable, 40);
            Assert.That(card.Usrt.ReceiverSearchMode, Is.False);

            card.Write(ICW, O("2004"));
            Assert.That(card.Usrt.ReceiverDataAvailable, Is.False);
            Assert.That(card.Usrt.SyncCharacterReceived, Is.False);
            Assert.That(card.Usrt.ReceiverSearchMode, Is.True);
        }

        [TestCase(0, 8)]
        [TestCase(1 << 11, 7)]
        [TestCase(1 << 12, 6)]
        [TestCase((1 << 11) | (1 << 12), 5)]
        public void Icw_Bits11And12_CharacterLength(int value, int dataBits)
        {
            var card = new NDBusSyncModem(0);
            card.Write(ICW, (ushort)value);
            Assert.That(card.Usrt.DataBits, Is.EqualTo(dataBits));
        }

        [Test]
        public void Icw_Bits13And14_Parity()
        {
            var card = new NDBusSyncModem(0);
            card.Write(ICW, 0);
            Assert.That(card.Usrt.ParityEnabled, Is.False);
            card.Write(ICW, (ushort)(1 << 14));
            Assert.That(card.Usrt.ParityEnabled, Is.True);
            Assert.That(card.Usrt.EvenParity, Is.False, "bit 13 = 0: odd");
            card.Write(ICW, (ushort)((1 << 14) | (1 << 13)));
            Assert.That(card.Usrt.EvenParity, Is.True, "bit 13 = 1: even");
        }

        [Test]
        public void Icw_Bit15_HalfDuplex_BlocksRequestToSendWhileCarrier()
        {
            var (card, line) = CardWithLine();
            card.Write(ICW, (ushort)((1 << 15) | (1 << 2)));
            card.Write(OCW, O("4"));
            Assert.That(line.Rts, Is.False, "carrier present, half duplex");
            Assert.That(card.Read(OSR) & (1 << 10), Is.EqualTo(1 << 10), "RQTS off reads 1");
        }

        #endregion ICW bits

        #region OCW bits

        [TestCase(0)]
        [TestCase(1)]
        public void Ocw_InterruptEnable_ShowsInOutputStatus(int bit)
        {
            var card = new NDBusSyncModem(0);
            card.Write(OCW, (ushort)(1 << bit));
            Assert.That(card.Read(OSR) & (1 << bit), Is.EqualTo(1 << bit));
        }

        [Test]
        public void Ocw_Bit2_RequestToSend_NeedsCdstl()
        {
            var (card, line) = CardWithLine();
            card.Write(OCW, O("4"));
            Assert.That(line.Rts, Is.False, "15C held clear without CDSTL");
            card.Write(ICW, O("4"));
            card.Write(OCW, O("4"));
            Assert.That(line.Rts, Is.True);
            Assert.That(card.Read(OSR) & (1 << 10), Is.EqualTo(0), "RQTS on reads 0");
        }

        #endregion OCW bits

        #region Modem status bits

        [Test]
        public void ModemSignals_On_ReadZero()
        {
            var (card, _) = CardWithLine();
            card.Write(ICW, O("4"));
            card.Write(OCW, O("4"));
            Assert.That(card.Read(ISR) & ModemSignalsOff, Is.EqualTo(0));
        }

        [Test]
        public void ModemSignals_DsrAndRfsOff_ReadOne()
        {
            var (card, line) = CardWithLine();
            line.DataSetReady = false;
            line.ReadyForSending = false;
            int isr = card.Read(ISR);
            Assert.That(isr & (1 << 13), Is.EqualTo(1 << 13));
            Assert.That(isr & (1 << 14), Is.EqualTo(1 << 14));
            Assert.That(card.Read(OSR) & (1 << 2), Is.EqualTo(0), "OACTIVE follows RFS");
            line.ReadyForSending = true;
            Assert.That(card.Read(OSR) & (1 << 2), Is.EqualTo(1 << 2));
        }

        #endregion Modem status bits

        #region Transmitter, OSR bits 3-5, level 10

        [Test]
        public void Odw_ClearsTbmt_AndCharacterIsSent()
        {
            var (card, line) = CardWithLine();
            card.Write(SCW, O("426"));
            card.Write(ODW, 0x41);
            Assert.That(card.Read(OSR) & (1 << 3), Is.EqualTo(0), "TBMT low after TDS");
            card.Clock();
            Assert.That(line.SentCharacters[0], Is.EqualTo(((byte)0x41, false)));
            Assert.That(card.Read(OSR) & (1 << 3), Is.EqualTo(1 << 3), "TBMT high: moved to shift register");
            Assert.That(card.Read(OSR) & ((1 << 4) | (1 << 5)), Is.EqualTo(0), "SCT low");
        }

        [Test]
        public void Underrun_SendsFill_SetsOerrAndSct()
        {
            var (card, line) = CardWithLine();
            card.Write(SCW, O("426"));
            card.Write(ODW, 0x41);
            for (int i = 0; i < 8; i++)
                card.Clock();
            Assert.That(line.SentCharacters[1], Is.EqualTo(((byte)0x16, true)));
            int osr = card.Read(OSR);
            Assert.That(osr & (1 << 4), Is.EqualTo(1 << 4), "OERR");
            Assert.That(osr & (1 << 5), Is.EqualTo(1 << 5), "synch transmitted");
        }

        [Test]
        public void SentBits_AreTheCharacterLsbFirst()
        {
            var (card, line) = CardWithLine();
            card.Write(ODW, 0x41);
            for (int i = 0; i < 8; i++)
                card.Clock();
            int[] expected = { 1, 0, 0, 0, 0, 0, 1, 0 };
            Assert.That(line.SentBits.ToArray(), Is.EqualTo(expected));
        }

        [Test]
        public void Level10_OnTbmt_IdentClearsOrftie()
        {
            var (card, _) = CardWithLine();
            card.Write(ICW, O("4"));
            card.Write(OCW, O("5"));                 // SINTRAN: interrupt on + RTS
            Assert.That(card.Read(OSR) & 9, Is.EqualTo(9), "enable and ready show in the status at once");
            Assert.That(Level10(card), Is.False, "the request is not at the CPU in the same step");
            LetRequestReachCpu(card);
            Assert.That(Level10(card), Is.True);
            Assert.That(card.DbgIdent(10), Is.EqualTo(O("4")));
            Assert.That(Level10(card), Is.False);
            Assert.That(card.Read(OSR) & 1, Is.EqualTo(0), "ORFTIE cleared by the ident");
            card.Write(OCW, O("5"));                 // the driver re-arms after every byte
            LetRequestReachCpu(card);
            Assert.That(Level10(card), Is.True);
        }

        [Test]
        public void Level10_OnOutputError_IdentClearsOerrieOnly()
        {
            var (card, _) = CardWithLine();
            card.Write(ODW, 0x41);
            card.Write(OCW, O("2"));                 // OERRIE only
            Assert.That(Level10(card), Is.False);
            for (int i = 0; i < 8; i++)
                card.Clock();                         // fill goes out: SCT
            LetRequestReachCpu(card);
            Assert.That(Level10(card), Is.True);
            card.DbgIdent(10);
            Assert.That(card.Read(OSR) & 3, Is.EqualTo(0));
            Assert.That(Level10(card), Is.False);
        }

        /// <summary>
        /// Drawing 2A50: card clear (ICW bit 4) clears all four interrupt enables, and the
        /// requests are gates on the enables, so a request ends with the clear.
        /// </summary>
        [Test]
        public void CardClear_EndsARequest()
        {
            var (card, _) = CardWithLine();
            card.Write(ODW, 0x41);
            card.Write(OCW, O("2"));                 // OERRIE only
            for (int i = 0; i < 8; i++)
                card.Clock();                         // fill goes out: SCT
            LetRequestReachCpu(card);
            Assert.That(Level10(card), Is.True, "request set before the clear");

            card.Write(ICW, O("20"));                // CL
            Assert.That(Level10(card), Is.False, "card clear ends the request");
            Assert.That(card.Read(OSR) & 3, Is.EqualTo(0), "both output enables cleared");
            for (int i = 0; i < 8; i++)
                card.Clock();
            Assert.That(Level10(card), Is.False, "and it stays off");
        }

        #endregion Transmitter, OSR bits 3-5, level 10

        #region Receiver, ISR bits 3-7, level 12, IDENT

        [Test]
        public void SintranReceiveSequence_SyncThenData_Level12AndIdent()
        {
            var (card, line) = CardWithLine();
            card.Write(SCW, O("1062"));               // sync on 062 received (EBCDIC)
            card.Read(IDR);
            card.Read(IDR);                           // MOSTI's two dummy reads
            card.Write(ICW, O("2204"));
            card.Write(ICW, O("2205"));               // search for sync, interrupt per character

            line.ReceiveBits.Enqueue(1);
            line.ReceiveBits.Enqueue(0);
            line.ReceiveBits.Enqueue(1);              // three junk bits: sync is not on a byte boundary
            line.QueueCharacter(O("62"));
            line.QueueCharacter(0xC1);                // EBCDIC 'A'

            ClockUntil(card, () => Level12(card), 60);
            Assert.That(card.Read(ISR) & (1 << 3), Is.EqualTo(1 << 3), "IRFT");
            Assert.That(card.DbgIdent(12), Is.EqualTo(O("4")));
            Assert.That(card.Read(ISR) & 1, Is.EqualTo(0), "IDENT cleared IRFTIE");
            Assert.That(card.Read(IDR), Is.EqualTo(O("62")), "the sync character reaches the CPU");
            Assert.That(card.Read(ISR) & (1 << 3), Is.EqualTo(0), "reading IDR resets RDA");
            card.Write(ICW, O("205"));                // re-arm, no reset

            ClockUntil(card, () => Level12(card), 20);
            card.DbgIdent(12);
            Assert.That(card.Read(IDR), Is.EqualTo(0xC1));
            Assert.That(card.Read(ISR) & ((1 << 4) | (1 << 7)), Is.EqualTo(0), "no error, no overrun");
        }

        [Test]
        public void Overrun_SetsIorAndIerr_ErrorInterruptIdentClearsIerrie()
        {
            var (card, line) = CardWithLine();
            card.Write(SCW, O("1026"));
            line.QueueCharacter(O("26"));
            line.QueueCharacter(0x41);
            card.Write(ICW, O("2006"));               // reset, DTR, error interrupt only
            ClockUntil(card, () => Level12(card), 40);
            int isr = card.Read(ISR);
            Assert.That(isr & (1 << 7), Is.EqualTo(1 << 7), "IOR");
            Assert.That(isr & (1 << 4), Is.EqualTo(1 << 4), "IERR");
            card.DbgIdent(12);
            Assert.That(card.Read(ISR) & 3, Is.EqualTo(0), "IERRIE cleared");
            Assert.That(Level12(card), Is.False);
        }

        [Test]
        public void Ident_BothConditions_ClearsBothEnables()
        {
            var (card, line) = CardWithLine();
            card.Write(SCW, O("1026"));
            line.QueueCharacter(O("26"));
            card.Write(ICW, (ushort)(O("2007") | (1 << 8)));  // both enables + SCEE: sync char = error
            ClockUntil(card, () => card.Usrt.ReceiverDataAvailable, 40);
            Assert.That(card.Read(ISR) & (1 << 5), Is.EqualTo(1 << 5), "ISYNERR");
            card.DbgIdent(12);
            int isr = card.Read(ISR);
            // Drawing 2A50: each enable whose own condition is present is cleared, both if both.
            Assert.That(isr & 1, Is.EqualTo(0), "IRFTIE cleared (character ready)");
            Assert.That(isr & 2, Is.EqualTo(0), "IERRIE cleared (error present)");
            Assert.That(Level12(card), Is.False, "no enable left, no request");
        }

        [Test]
        public void ParityError_SetsIpeAndIerr()
        {
            var (card, line) = CardWithLine();
            card.Write(SCW, O("1026"));
            // Hunt with 8 data bits, then switch to
            // 7 data bits + odd parity: still 8 bits on the line, so the framing is kept.
            // 0x41 has two ones, so odd parity needs a 1; a 0 is sent to force the error.
            line.QueueCharacter(O("26"));
            line.QueueCharacter(0x41, 7);
            line.ReceiveBits.Enqueue(0);
            card.Write(ICW, O("2004"));
            ClockUntil(card, () => card.Usrt.ReceiverDataAvailable, 40);
            card.Read(IDR);
            card.Write(ICW, (ushort)(O("4") | (1 << 14) | (1 << 11)));
            ClockUntil(card, () => card.Usrt.ReceiverDataAvailable, 40);
            Assert.That(card.Usrt.ReceivedData, Is.EqualTo(0x41));
            Assert.That(card.Read(ISR) & ((1 << 6) | (1 << 4)), Is.EqualTo((1 << 6) | (1 << 4)));
        }

        #endregion Receiver, ISR bits 3-7, level 12, IDENT

        #region Test mode, timeout

        [Test]
        public void TestMode_LoopsTransmitterToReceiver_At19200()
        {
            var card = new NDBusSyncModem(0);   // no line: only test mode has a clock
            card.Write(SCW, O("426"));          // fill 026
            card.Write(SCW, O("1026"));         // receive sync 026
            card.Write(ICW, O("2010"));         // test mode + receiver reset
            ClockUntil(card, () => card.Usrt.ReceiverDataAvailable, 2000 * NDBusSyncModem.CpuTicksPerBitClockTick);
            Assert.That(card.Read(IDR), Is.EqualTo(O("26")));
            card.Write(ODW, 0x55);
            ClockUntil(card, () => card.Usrt.ReceiverDataAvailable && card.Usrt.ReceivedData == 0x55, 2000 * NDBusSyncModem.CpuTicksPerBitClockTick);
            Assert.That(card.Read(IDR), Is.EqualTo(0x55));
        }

        [Test]
        public void NoLine_NoTestMode_NothingMoves()
        {
            var card = new NDBusSyncModem(0);
            card.Write(ODW, 0x41);
            for (int i = 0; i < 1000; i++)
                card.Clock();
            Assert.That(card.Read(OSR) & (1 << 3), Is.EqualTo(0), "no clock, TBMT stays low");
        }

        #endregion Test mode, timeout

        #region Stream line

        private sealed class FakeModem : IModem
        {
            public readonly List<byte> Sent = new();
            public bool IsConnected { get; set; } = true;
            public bool Dtr, Rts;
#pragma warning disable CS0067
            public event ReceivedDataDelegate? OnReceivedData;
            public event PinChangedDelegate? OnDataSetReady;
            public event PinChangedDelegate? OnRequestToSend;
            public event PinChangedDelegate? OnDataTerminalReady;
            public event PinChangedDelegate? OnRingIndicator;
            public event PinChangedDelegate? OnSignalDetector;
            public event PinChangedDelegate? OnClearToSend;
            public event PinChangedDelegate? OnConnected;
#pragma warning restore CS0067
            public bool RingIndicator => false;
            public bool DataSetReady => true;
            public bool SignalDetector => true;
            public bool ClearToSend => true;
            public bool RequestToSend => Rts;
            public bool StartModem(bool isServer, string hostname, int port) => true;
            public void Stop() { }
            public void SendByte(byte value) => Sent.Add(value);
            public void SendBytes(byte[]? data) { }
            public void SendBytes(ReadOnlySpan<byte> data) { }
            public void Tick() { }
            public void SetDTR(bool pinValue) => Dtr = pinValue;
            public void SetDSR(bool pinValue) { }
            public void SetCTS(bool pinValue) { }
            public void SetRTS(bool pinValue) => Rts = pinValue;
            public void Dispose() { }
            public void Receive(byte[] data) => OnReceivedData?.Invoke(data, data.Length);
        }

        [Test]
        public void StreamLine_ReceivedBytesBecomeBitsLsbFirst_IdleIsMark()
        {
            var modem = new FakeModem();
            var line = new SyncModemStreamLine(modem, 9600);
            modem.Receive(new byte[] { 0x41 });
            int[] bits = new int[10];
            for (int i = 0; i < bits.Length; i++)
                bits[i] = line.ReceiveBit();
            Assert.That(bits, Is.EqualTo(new[] { 1, 0, 0, 0, 0, 0, 1, 0, 1, 1 }));
            Assert.That(line.ReceiveUnderruns, Is.EqualTo(2));
        }

        [Test]
        public void StreamLine_SendsOnlyWhileRequestToSend()
        {
            var modem = new FakeModem();
            var line = new SyncModemStreamLine(modem, 9600);
            line.TransmitCharacterStarted(0x16, true);
            Assert.That(modem.Sent, Is.Empty);
            line.SetRequestToSend(true);
            Assert.That(line.ReadyForSending, Is.True);
            line.TransmitCharacterStarted(0x16, true);
            line.TransmitCharacterStarted(0x41, false);
            Assert.That(modem.Sent, Is.EqualTo(new byte[] { 0x16, 0x41 }));
        }

        [Test]
        public void StreamLine_TwoCards_SyncAndDataCrossTheLine()
        {
            // Card A sends; its bytes are handed to card B's line as TCP would.
            var modemA = new FakeModem();
            var modemB = new FakeModem();
            var a = new NDBusSyncModem(0) { LineBitRate = (int)NDBusSyncModem.BitClockTicksPerSecond };
            var b = new NDBusSyncModem(1) { LineBitRate = (int)NDBusSyncModem.BitClockTicksPerSecond };
            ((RetroCore.Buses.NDBus.OldFramework.Machine.IStreamDevice)a).AttachModem(modemA);
            ((RetroCore.Buses.NDBus.OldFramework.Machine.IStreamDevice)b).AttachModem(modemB);

            a.Write(SCW, O("426"));
            a.Write(ICW, O("4"));
            a.Write(OCW, O("4"));
            b.Write(SCW, O("1026"));
            b.Write(ICW, O("2004"));

            var received = new List<int>();
            for (int i = 0; i < 400 && !received.Contains(0x41); i++)
            {
                if (i == 40) a.Write(ODW, 0x41);
                a.Clock();
                if (modemA.Sent.Count > 0)
                {
                    modemB.Receive(modemA.Sent.ToArray());
                    modemA.Sent.Clear();
                }
                b.Clock();
                if (b.Usrt.ReceiverDataAvailable)
                    received.Add(b.Read(IDR));
            }
            Assert.That(received[0], Is.EqualTo(O("26")), "sync first");
            Assert.That(received.Contains(0x41), Is.True, "then the data");
        }

        #endregion Stream line
    }

    /// <summary>The COM2601 USRT alone: the one-bit-at-a-time sync hunt and the flags.</summary>
    [TestFixture]
    public class COM2601Tests
    {
        private static void Feed(COM2601 chip, int character, int bits = 8)
        {
            for (int i = 0; i < bits; i++)
                chip.ReceiveClock((character >> i) & 1);
        }

        [Test]
        public void SyncHunt_FindsSyncAtAnyBitOffset_ThenFramesData()
        {
            for (int junk = 0; junk < 8; junk++)
            {
                var chip = new COM2601();
                chip.ControlStrobe(ndb1: true, ndb2: true, npb: true, poe: false); // 8 bits, no parity
                chip.ReceiverSyncStrobe(0x16);
                chip.ReceiverReset();
                for (int i = 0; i < junk; i++)
                    chip.ReceiveClock(1);
                Feed(chip, 0x16);
                Assert.That(chip.ReceiverSearchMode, Is.False, $"junk={junk}");
                Assert.That(chip.ReceiverDataAvailable, Is.False, "RDA one clock after the transfer (note 3)");
                chip.ReceiveClock(0x41 & 1);
                Assert.That(chip.ReceiverDataAvailable, Is.True);
                Assert.That(chip.ReceivedData, Is.EqualTo(0x16));
                Assert.That(chip.SyncCharacterReceived, Is.True);
                chip.ReceiverDataAvailableReset();
                for (int i = 1; i < 8; i++)
                    chip.ReceiveClock((0x41 >> i) & 1);
                chip.ReceiveClock(0);
                Assert.That(chip.ReceivedData, Is.EqualTo(0x41));
                Assert.That(chip.SyncCharacterReceived, Is.False, "SCR reset by a non-sync character");
                Assert.That(chip.ReceiverOverrun, Is.False);
            }
        }

        [Test]
        public void SyncHunt_NoMatch_StaysInSearch()
        {
            var chip = new COM2601();
            chip.ReceiverSyncStrobe(0x32);
            chip.ReceiverReset();
            Feed(chip, 0x16);
            Feed(chip, 0x16);
            Assert.That(chip.ReceiverSearchMode, Is.True);
            Assert.That(chip.ReceiverDataAvailable, Is.False);
        }

        [Test]
        public void SyncHunt_WithParity_ComparesDataBitsOnly_ChecksParity()
        {
            // TPE SYNC-MODEM-B00's set-up: 7 data bits, odd parity, receive sync 017 written with
            // bit 7 = 0. 017 has four ones, so its odd parity bit is 1. The data sheet timing
            // diagram (5 data bits + parity) finds sync at the end of the parity bit.
            for (int parityBit = 0; parityBit < 2; parityBit++)
            {
                var chip = new COM2601();
                chip.ControlStrobe(ndb1: false, ndb2: true, npb: false, poe: false); // 7 bits, odd parity
                chip.ReceiverSyncStrobe(0x0F);
                chip.ReceiverReset();
                chip.ReceiveClock(1); // one junk bit first
                Feed(chip, 0x0F, 7);
                Assert.That(chip.ReceiverSearchMode, Is.True, "not found before the parity bit");
                chip.ReceiveClock(parityBit);
                Assert.That(chip.ReceiverSearchMode, Is.False, $"found at the parity bit (parity bit {parityBit})");
                chip.ReceiveClock(0);
                Assert.That(chip.ReceiverDataAvailable, Is.True);
                Assert.That(chip.ReceivedData, Is.EqualTo(0x0F));
                Assert.That(chip.SyncCharacterReceived, Is.True);
                Assert.That(chip.ReceiverParityError, Is.EqualTo(parityBit == 0), "the sync character's parity is checked");
            }
        }

        [Test]
        public void Overrun_WhenPreviousNotRead()
        {
            var chip = new COM2601();
            chip.ReceiverSyncStrobe(0x16);
            chip.ReceiverReset();
            Feed(chip, 0x16);
            Feed(chip, 0x41);
            Assert.That(chip.ReceiverOverrun, Is.True);
        }

        [Test]
        public void Transmitter_Tbmt_Sct()
        {
            var chip = new COM2601();
            chip.TransmitterSyncStrobe(0x16);
            Assert.That(chip.TransmitterBufferEmpty, Is.True);
            chip.TransmitterDataStrobe(0x41);
            Assert.That(chip.TransmitterBufferEmpty, Is.False);
            chip.TransmitClock();
            Assert.That(chip.TransmitterBufferEmpty, Is.True);
            Assert.That(chip.SyncCharacterTransmitted, Is.False);
            for (int i = 1; i < 8; i++)
                chip.TransmitClock();
            Assert.That(chip.SyncCharacterTransmitted, Is.True, "underrun: fill from the sync register");
        }
    }
}
