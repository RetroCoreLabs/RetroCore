//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerTerminal
{
    /// <summary>
    /// Character length (input control bits 11-12) on the ND terminal card: how many data bits go out
    /// on the send path and how many come in on the receive path.
    /// </summary>
    /// <remarks>
    /// Written 2026-12-04 after NOTIS-BG on the K-102 machine said "no graphic option". BG asks SINTRAN
    /// for 8-bit mode on the line (monitor call 336B function 12B); that needs an 8-bit line, and an
    /// 8-bit line needs a card that passes all eight bits both ways. Two defects were found:
    /// the send path cut every byte to 7 bits, and the receive path added a parity bit as bit 7 on an
    /// 8-bit line, so SINTRAN dropped every character with an odd number of one-bits.
    /// Source of the rules: ND-06.016.01 NORD-100 Input/Output System, terminal interface, IOX 303
    /// (set input control), IOX 305 (write data) and "Read Data Register".
    /// </remarks>
    [TestFixture]
    public class TestNDBusTerminalCharacterLength
    {
        // Register offsets (matching the internal enum Register)
        const int ReadInputData = 0;
        const int ReadInputStatus = 2;
        const int WriteInputControl = 3;
        const int WriteData = 5;

        const ushort ReadyForTransfer = 1 << 3;

        // Input control bits 11-12: 00 = 8 data bits, 01 = 7, 10 = 6, 11 = 5. Bit 14 = parity.
        const ushort Control8Bit = 0;
        const ushort Control7Bit = 1 << 11;
        const ushort Control6Bit = 1 << 12;
        const ushort Control5Bit = (1 << 11) | (1 << 12);
        const ushort Control7BitParity = (1 << 11) | (1 << 14);

        NDBusTerminal _term = null!;
        readonly System.Collections.Generic.List<char> _sent = new System.Collections.Generic.List<char>();

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _sent.Clear();
            _term = new NDBusTerminal(1);
            _term.OnCharacterOutput += (deviceId, c) => _sent.Add(c);
        }

        /// <summary>
        /// Runs the card clock until a received character is ready, and returns it (reading the data
        /// register clears the ready flag). Fails the test when nothing arrives.
        /// </summary>
        private int ReceiveOne(int keycode)
        {
            _term.key_pressed(keycode, true);
            for (int i = 0; i < 20000; i++)
            {
                _term.Clock();
                if ((_term.Read(ReadInputStatus) & ReadyForTransfer) != 0)
                    return _term.Read(ReadInputData);
            }
            Assert.Fail("no character arrived for key code " + keycode);
            return -1;
        }

        // ---- send path -------------------------------------------------------------------------

        /// <summary>
        /// Defect: the send path masked every byte with 0x7F, so on an 8-bit line bit 7 never reached the terminal.
        /// </summary>
        [Test]
        public void Send_8Bit_KeepsAllEightBits()
        {
            _term.Write(WriteInputControl, Control8Bit);
            ushort[] values = { 0x00, 0x41, 0x7F, 0x80, 0xC3, 0xFF };

            for (int i = 0; i < values.Length; i++)
                _term.Write(WriteData, values[i]);

            Assert.That(_sent.Count, Is.EqualTo(values.Length));
            for (int i = 0; i < values.Length; i++)
                Assert.That((int)_sent[i], Is.EqualTo(values[i]), "value " + values[i].ToString("X2"));
        }

        /// <summary>
        /// 7 data bits is the old behaviour and must not change: bit 7 is not sent.
        /// </summary>
        [Test]
        public void Send_7Bit_StillDropsBit7()
        {
            _term.Write(WriteInputControl, Control7Bit);

            _term.Write(WriteData, 0xC3);

            Assert.That(_sent.Count, Is.EqualTo(1));
            Assert.That((int)_sent[0], Is.EqualTo(0x43));
        }

        /// <summary>
        /// The data bits sent follow control bits 11-12: 6 bits = 0x3F, 5 bits = 0x1F.
        /// </summary>
        [Test]
        public void Send_6And5Bit_AreMaskedToTheirLength()
        {
            _term.Write(WriteInputControl, Control6Bit);
            _term.Write(WriteData, 0xFF);
            _term.Write(WriteInputControl, Control5Bit);
            _term.Write(WriteData, 0xFF);

            Assert.That(_sent.Count, Is.EqualTo(2));
            Assert.That((int)_sent[0], Is.EqualTo(0x3F));
            Assert.That((int)_sent[1], Is.EqualTo(0x1F));
        }

        // ---- receive path ----------------------------------------------------------------------

        /// <summary>
        /// Defect: on an 8-bit line the receive path set bit 7 on every byte with an odd number of
        /// one-bits. Every one of the 256 byte values must come back as it went in.
        /// </summary>
        [Test]
        public void Receive_8Bit_DeliversEveryByteUnchanged()
        {
            _term.Write(WriteInputControl, Control8Bit);

            for (int value = 0; value < 256; value++)
            {
                int got = ReceiveOne(value);
                if (got != value)
                    Assert.Fail("sent " + value.ToString("X2") + " got " + got.ToString("X2"));
            }
        }

        /// <summary>
        /// 7 data bits without parity is the old behaviour: the character comes back as it went in.
        /// </summary>
        [Test]
        public void Receive_7BitNoParity_Unchanged()
        {
            _term.Write(WriteInputControl, Control7Bit);

            Assert.That(ReceiveOne('C'), Is.EqualTo((int)'C'));
            Assert.That(ReceiveOne('A'), Is.EqualTo((int)'A'));
        }

        /// <summary>
        /// 7 data bits with parity: pins the behaviour as it is today (the card puts an even-parity
        /// bit in bit 7). NOT claimed to be right: ND-06.016.01 says the data register holds only the
        /// data bits. Left alone because the K-102 SINTRAN runs on such a line and strips bit 7 itself;
        /// changing it needs its own measurement.
        /// </summary>
        [Test]
        public void Receive_7BitParity_CurrentBehaviour_ParityBitInBit7()
        {
            _term.Write(WriteInputControl, Control7BitParity);

            Assert.That(ReceiveOne('C'), Is.EqualTo(0xC3), "C has three one-bits: odd, so bit 7 is set");
            Assert.That(ReceiveOne('A'), Is.EqualTo(0x41), "A has two one-bits: even, bit 7 stays clear");
        }
    }
}
