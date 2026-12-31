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
    /// The sending half of an SDLC station: 16 zero bits (GA23-0061-2 page 5-56), a flag, and frames
    /// with zero insertion, the frame check, low-order byte first, and a flag after each.
    /// </summary>
    public sealed class SdlcBitSender
    {
        private readonly byte[] _bytes;
        private readonly bool[] _plain;
        private readonly bool _nrzi;
        private int _count;
        private int _at;
        private int _bit;
        private int _ones;
        private bool _level = true;
        private bool _lastPlain;

        /// <summary>Make a sender.</summary>
        /// <param name="capacity">The bytes of the longest transmission.</param>
        /// <param name="nrzi">The line is NRZI: a zero is a change of level.</param>
        public SdlcBitSender(int capacity, bool nrzi)
        {
            _bytes = new byte[capacity];
            _plain = new bool[capacity];
            _nrzi = nrzi;
        }

        /// <summary>Gets a value indicating whether every bit has been sent.</summary>
        public bool Done => _at >= _count;

        /// <summary>Begin a transmission with the 16 zeros and a flag.</summary>
        public void Begin()
        {
            _count = 0;
            _at = 0;
            _bit = 0;
            _ones = 0;
            _level = true;
            Put(0x00, true);
            Put(0x00, true);
            Put(0x7E, true);
        }

        /// <summary>
        /// Go on with the same transmission after everything was sent: the flag that ended the last
        /// frame opens the next one, and the NRZI level goes on from where it was.
        /// </summary>
        public void Continue()
        {
            _count = 0;
            _at = 0;
            _bit = 0;
            _ones = 0;
        }

        /// <summary>Add a frame.</summary>
        /// <param name="address">The address.</param>
        /// <param name="control">The control field.</param>
        /// <param name="information">The information field, or empty.</param>
        public void Add(byte address, byte control, ReadOnlySpan<byte> information)
        {
            int start = _count;
            Put(address, false);
            Put(control, false);
            for (int i = 0; i < information.Length; i++) Put(information[i], false);
            ushort check = HdlcFcs.ComputeTransmitFcs(_bytes.AsSpan(start, _count - start));
            Put((byte)check, false);
            Put((byte)(check >> 8), false);
            Put(0x7E, true);
        }

        /// <summary>The next bit.</summary>
        /// <returns>The level, true for a mark; marks when done.</returns>
        public bool Next()
        {
            if (Done) return true;
            bool one = false;
            if (_ones == 5 && !_lastPlain)
            {
                // The inserted zero; also owed when the check ends with five ones, before the flag.
                _ones = 0;
            }
            else
            {
                _lastPlain = _plain[_at];
                one = ((_bytes[_at] >> _bit) & 1) != 0;
                _ones = one ? _ones + 1 : 0;
                if (++_bit == 8)
                {
                    _bit = 0;
                    _at++;
                }
            }

            if (_nrzi)
            {
                if (!one) _level = !_level;
                return _level;
            }

            return one;
        }

        private void Put(byte value, bool plain)
        {
            _bytes[_count] = value;
            _plain[_count++] = plain;
        }
    }
}
