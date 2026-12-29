//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The ICS2572 clock chip, which gives the TCX its pixel clock: programmed bit by bit over the
    /// four frequency select pins.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// No data sheet was found. The protocol is what the SPARCstation 4 PROM does and checks
    /// ("ics2572", ss4.bin 0x17DE5 to 0x1818C):
    ///  - select 0, 4, 0, 8 starts a message.
    ///  - a bit is put on select bit 2 and taken when select bit 3 rises.
    ///  - a message is a read flag, a location of 5 bits, N of 8 bits, one bit E and D of 2 bits,
    ///    each lowest bit first.
    ///  - with the read flag the location's 11 bits then come out on bit 0 while bit 3 is low, in
    ///    the same order; each rise of bit 3 steps to the next.
    ///  - otherwise the select pins pick the location that makes the clock.
    /// <para><b>The clock</b></para>
    /// DERIVED: 13.5 MHz x (N + 257) / 46 / 2^(3 - D). It gives the frequencies the names of the
    /// PROM's modes ask for: N 0x6F, D 3 for 1152x900 at 108 MHz gives 108.0; N 0xCB, D 3 for
    /// 135 MHz gives 135.0; N 0xF9, D 2 for 74 MHz gives 74.25.
    /// </remarks>
    public sealed class SunIcs2572
    {
        private readonly uint[] _locations = new uint[Locations];
        private uint _message;
        // The bits taken since the start; the first rise of the strobe belongs to the start itself.
        private int _bits = Idle;
        private uint _output;
        private uint _select;

        private const int Locations = 32;
        private const int Idle = int.MinValue;
        private const int StartRise = -1;
        private const uint DataPin = 4;
        private const uint StrobePin = 8;
        // The message: read flag, location, then what the location holds.
        private const int LocationShift = 1;
        private const int ValueShift = 6;
        private const int MessageBits = 17;
        private const int EndRises = 2;
        private const uint ValueMask = 0x7FF;
        private const uint PostScaleShift = 9;

        private const long ReferenceHz = 13_500_000;
        private const long ReferenceDivider = 46;
        private const long FeedbackOffset = 257;
        private const int TopPostScale = 3;

        /// <summary>
        /// The clock the select pins pick, in Hz.
        /// </summary>
        public long FrequencyHz
        {
            get
            {
                uint value = _locations[_select];
                int halvings = TopPostScale - (int)(value >> (int)PostScaleShift);
                return (ReferenceHz * ((value & 0xFF) + FeedbackOffset) / ReferenceDivider) >> halvings;
            }
        }

        /// <summary>
        /// Power-on: every location 0. What the chip really holds then is not known; the PROM
        /// programs all of them before it turns the picture on.
        /// </summary>
        public void Reset()
        {
            Array.Clear(_locations);
            _bits = Idle;
            _output = 0;
            _select = 0;
        }

        /// <summary>
        /// Reads the four pins.
        /// </summary>
        /// <returns>
        /// Bits 3:1 as last written, bit 0 the chip's output while a location is read.
        /// </returns>
        public byte Read() => (byte)((_select & 0xEu) | (_bits > MessageBits ? _output & 1u : _select & 1u));

        /// <summary>
        /// Drives the four pins.
        /// </summary>
        /// <param name="value">
        /// The pins, bits 3:0.
        /// </param>
        public void Write(byte value)
        {
            uint before = _select;
            _select = value & 0xFu;
            bool strobeBefore = (before & StrobePin) != 0;
            bool strobe = (_select & StrobePin) != 0;
            if (!strobe && !strobeBefore && (before & DataPin) != 0 && (_select & DataPin) == 0)
            {
                // The data pin falls while the strobe stays low: only the start does that.
                _bits = StartRise;
                _message = 0;
                return;
            }
            if (!strobe || strobeBefore || _bits == Idle)
            {
                return;
            }
            if (_bits > MessageBits)
            {
                _output >>= 1;
                return;
            }
            if (_bits >= 0 && (_select & DataPin) != 0)
            {
                _message |= 1u << _bits;
            }
            _bits++;
            if (_bits == MessageBits)
            {
                EndMessage();
            }
        }

        private void EndMessage()
        {
            uint location = (_message >> LocationShift) & (Locations - 1);
            if ((_message & 1) != 0)
            {
                // The strobe rises twice more, which ends the message, before the first bit is read.
                _output = _locations[location] << EndRises;
                _bits = MessageBits + 1;
                return;
            }
            _locations[location] = (_message >> ValueShift) & ValueMask;
            _bits = Idle;
        }
    }
}
