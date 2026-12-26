//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.ACIA.MC6850;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Tests for <see cref="AtariSTAciaDecoder"/> — the ST board glue that maps the
    /// A1-spaced ACIA register window (<c>$FFFC00</c> status / <c>$FFFC02</c> data
    /// keyboard, <c>$FFFC04</c>/<c>$FFFC06</c> MIDI) onto the pure MC6850 chips
    /// whose registers are at consecutive offsets. Locks in the IKBD-hang fix
    /// (EmuTOS reads the keyboard data register at <c>$FFFC02</c>) without the chip
    /// itself knowing anything about the ST's RS=A1 wiring.
    /// </summary>
    [TestFixture]
    public class AtariSTAciaDecoderTests
    {
        private const byte StatusRDRF = 0x01;

        private MC6850ACIA _kbd = null!;
        private MC6850ACIA _midi = null!;
        private AtariSTAciaDecoder _decoder = null!;

        [SetUp]
        public void SetUp()
        {
            _kbd = new MC6850ACIA(0xFFFC00, 2, "KBD-ACIA");
            _midi = new MC6850ACIA(0xFFFC04, 2, "MIDI-ACIA");
            _decoder = new AtariSTAciaDecoder(_kbd, _midi, 0xFFFC00, "ACIA-decoder");
        }

        [Test]
        public void Window_Bounds_Cover_BothAcias()
        {
            Assert.That(_decoder.StartAddress, Is.EqualTo(0xFFFC00u));
            Assert.That(_decoder.EndAddress, Is.EqualTo(0xFFFC07u));
            Assert.That(_decoder.IsMappedAddress(0xFFFC00), Is.True);
            Assert.That(_decoder.IsMappedAddress(0xFFFC06), Is.True);
            Assert.That(_decoder.IsMappedAddress(0xFFFC08), Is.False);
        }

        [Test]
        public void KeyboardDataAt_FFFC02_DequeuesAndClearsRDRF()
        {
            // The exact path the EmuTOS ikbd_reset() drain loop exercises: a byte
            // queued on the keyboard ACIA must be readable at $FFFC02 (NOT $FFFC01),
            // and reading it must dequeue the FIFO so RDRF clears and the drain
            // loop can terminate.
            _kbd.ReceiveData(0xF0); // IKBD reset-response version byte

            Assert.That(_decoder.ReadByte(0xFFFC00) & StatusRDRF, Is.EqualTo(StatusRDRF),
                "status at $FFFC00 reports RDRF while a byte is queued");
            Assert.That(_decoder.ReadByte(0xFFFC02), Is.EqualTo(0xF0),
                "the keyboard DATA register is decoded at $FFFC02 (RS=A1), not $FFFC01");
            Assert.That(_decoder.ReadByte(0xFFFC00) & StatusRDRF, Is.EqualTo(0),
                "the $FFFC02 read dequeued the FIFO, so RDRF is now clear");
        }

        [Test]
        public void MidiDataAt_FFFC06_RoutesToMidiAcia()
        {
            _midi.ReceiveData(0x5A);

            Assert.That(_decoder.ReadByte(0xFFFC04) & StatusRDRF, Is.EqualTo(StatusRDRF),
                "MIDI status is decoded at $FFFC04");
            Assert.That(_decoder.ReadByte(0xFFFC06), Is.EqualTo(0x5A),
                "MIDI data is decoded at $FFFC06");
        }

        [Test]
        public void ChipSelect_KeepsKeyboardAndMidiSeparate()
        {
            _kbd.ReceiveData(0x11);
            _midi.ReceiveData(0x22);

            // Reading the keyboard data must not disturb the MIDI FIFO and vice-versa.
            Assert.That(_decoder.ReadByte(0xFFFC02), Is.EqualTo(0x11), "keyboard data via $FFFC02");
            Assert.That(_decoder.ReadByte(0xFFFC06), Is.EqualTo(0x22), "MIDI data via $FFFC06");
        }

        [Test]
        public void Peek_DoesNotDequeue_KeyboardData()
        {
            _kbd.ReceiveData(0xAB);

            Assert.That(_decoder.PeekByte(0xFFFC02), Is.EqualTo(0xAB), "peek returns the queued byte");
            Assert.That(_decoder.PeekByte(0xFFFC02), Is.EqualTo(0xAB), "peek must NOT dequeue");
            Assert.That(_decoder.ReadByte(0xFFFC00) & StatusRDRF, Is.EqualTo(StatusRDRF),
                "after peeks the byte is still queued (RDRF still set)");
        }

        [Test]
        public void Write_Control_RoutesToKeyboardControlRegister()
        {
            // Writing $FFFC00 hits the keyboard CONTROL register (RS=0). A master
            // reset (CDS0|CDS1 = 0x03) must be accepted without throwing.
            Assert.DoesNotThrow(() => _decoder.WriteByte(0xFFFC00, 0x03));
        }
    }
}
