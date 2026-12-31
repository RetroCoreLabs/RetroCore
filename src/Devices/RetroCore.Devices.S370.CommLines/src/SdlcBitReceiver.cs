//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroIO.Protocols.Hdlc;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// The receiving half of an SDLC station: bits to frames. Flags, zero deletion, abort, the 8-bit
    /// boundary, the 32-bit minimum and the frame check are GA27-3093-3's (pages 31 and 32).
    /// </summary>
    public sealed class SdlcBitReceiver
    {
        private readonly byte[] _buffer;
        private readonly bool _nrzi;
        private bool _lastLevel = true;
        private bool _inFrame;
        private bool _fresh;
        private int _ones;
        private int _bits;
        private int _length;
        private byte _partial;

        /// <summary>Make a receiver.</summary>
        /// <param name="capacity">The longest frame it keeps, check included; a longer one is dropped.</param>
        /// <param name="nrzi">The line is NRZI: a zero is a change of level.</param>
        public SdlcBitReceiver(int capacity, bool nrzi)
        {
            _buffer = new byte[capacity];
            _nrzi = nrzi;
        }

        /// <summary>Gets the good frame: address, control and information, without the check.</summary>
        public ReadOnlySpan<byte> Frame => _buffer.AsSpan(0, _length - 2);

        /// <summary>Gets the number of frames dropped for a bad check, length or boundary.</summary>
        public int Dropped { get; private set; }

        /// <summary>Forget the frame being received (the carrier went).</summary>
        public void Reset()
        {
            _inFrame = false;
            _ones = 0;
            _lastLevel = true;
        }

        /// <summary>One bit from the line.</summary>
        /// <param name="mark">The level, true for a mark.</param>
        /// <returns>True when it ended a good frame, which <see cref="Frame"/> gives until the next call.</returns>
        public bool Receive(bool mark)
        {
            bool one = mark;
            if (_nrzi)
            {
                one = mark == _lastLevel;
                _lastLevel = mark;
            }

            if (one)
            {
                _ones++;
                if (_ones >= 7)
                {
                    // Seven ones: abort, or an idle line.
                    _ones = 7;
                    _inFrame = false;
                    return false;
                }

                Add(1);
                return false;
            }

            int ones = _ones;
            _ones = 0;
            if (ones == 5) return false;
            if (ones != 6)
            {
                if (ones < 7) Add(0);
                return false;
            }

            return Flag();
        }

        private bool Flag()
        {
            // The first seven bits of the flag are in the partial byte when the frame was whole bytes.
            bool good = false;
            if (_inFrame && (_length > 0 || _bits > 7))
            {
                good = _bits == 7 && _length <= _buffer.Length && HdlcFcs.IsValid(_buffer.AsSpan(0, _length));
                if (!good) Dropped++;
            }

            _inFrame = true;
            if (good)
            {
                // The frame stays readable: the next byte goes in only after the caller looked.
                _bits = 0;
                _fresh = true;
                return true;
            }

            Begin();
            return false;
        }

        private void Begin()
        {
            _length = 0;
            _bits = 0;
            _partial = 0;
            _fresh = false;
        }

        private void Add(int bit)
        {
            if (!_inFrame) return;
            if (_fresh) Begin();
            _partial = (byte)((_partial >> 1) | (bit << 7));
            if (++_bits < 8) return;
            _bits = 0;
            if (_length < _buffer.Length) _buffer[_length] = _partial;
            if (_length <= _buffer.Length) _length++;
        }
    }
}
