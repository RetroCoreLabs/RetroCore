//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Bytes on the tape, bit by bit with the highest bit first; each bit is a short row of pulses, one row for a 0 and
    /// another for a 1.
    /// </summary>
    /// <remarks>
    /// The Spectrum ROM writes a bit as two equal pulses, 855 T-states each for a 0 and 1710 for a 1 ("TZX format",
    /// revision 1.20, "Machine specific information": "Each bit is represented by one 'wave' ... One wave is made from
    /// two pulses"). The rows are free here because "PZX file format version 1.0", section "DATA", allows any number of
    /// pulses for each bit.
    /// </remarks>
    public sealed class TapeDataBlock : TapeBlock
    {
        private readonly byte[] _data;
        private readonly long _bitCount;
        private readonly int[] _zeroPulses;
        private readonly int[] _onePulses;
        private readonly TapeStartLevel _startLevel;
        private readonly int _tailPulse;
        private long _bit;
        private int _pulse;
        private bool _started;
        private bool _tailDone;

        /// <summary>
        /// Makes a block of data bits.
        /// </summary>
        /// <param name="data">
        /// The bytes.
        /// </param>
        /// <param name="bitCount">
        /// How many bits of <paramref name="data"/> are played, from the highest bit of the first byte on.
        /// </param>
        /// <param name="zeroPulses">
        /// The lengths of the pulses of a bit that is 0, in T-states.
        /// </param>
        /// <param name="onePulses">
        /// The lengths of the pulses of a bit that is 1, in T-states.
        /// </param>
        /// <param name="startLevel">
        /// The level of the first pulse.
        /// </param>
        /// <param name="tailPulse">
        /// Length of one more pulse after the last bit, in T-states; 0 for none.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="bitCount"/> is negative or more than <paramref name="data"/> holds.
        /// </exception>
        public TapeDataBlock(byte[] data, long bitCount, int[] zeroPulses, int[] onePulses, TapeStartLevel startLevel, int tailPulse, string description)
            : base(description)
        {
            ArgumentNullException.ThrowIfNull(data);
            ArgumentNullException.ThrowIfNull(zeroPulses);
            ArgumentNullException.ThrowIfNull(onePulses);
            ArgumentOutOfRangeException.ThrowIfNegative(bitCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(bitCount, (long)data.Length * 8);
            _data = data;
            _bitCount = bitCount;
            _zeroPulses = zeroPulses;
            _onePulses = onePulses;
            _startLevel = startLevel;
            _tailPulse = tailPulse;
        }

        /// <summary>
        /// Makes a block with two equal pulses for each bit, as the Spectrum ROM writes them.
        /// </summary>
        /// <param name="data">
        /// The bytes.
        /// </param>
        /// <param name="usedBitsInLastByte">
        /// How many bits of the last byte are played, 1 to 8, from the highest on.
        /// </param>
        /// <param name="zeroPulse">
        /// Length of one pulse of a bit that is 0, in T-states.
        /// </param>
        /// <param name="onePulse">
        /// Length of one pulse of a bit that is 1, in T-states.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <returns>
        /// The block.
        /// </returns>
        public static TapeDataBlock TwoPulseBits(byte[] data, int usedBitsInLastByte, int zeroPulse, int onePulse, string description)
        {
            ArgumentNullException.ThrowIfNull(data);
            long bits = data.Length == 0 ? 0 : ((long)(data.Length - 1) * 8) + Math.Clamp(usedBitsInLastByte, 1, 8);
            return new TapeDataBlock(data, bits, new[] { zeroPulse, zeroPulse }, new[] { onePulse, onePulse }, TapeStartLevel.Current, 0, description);
        }

        /// <inheritdoc/>
        public override void Restart()
        {
            _bit = 0;
            _pulse = 0;
            _started = false;
            _tailDone = false;
        }

        /// <inheritdoc/>
        public override bool NextPulse(ref TapeSignal signal, out int duration)
        {
            if (!_started)
            {
                _started = true;
                if (_startLevel != TapeStartLevel.Current) signal.NextLevel = _startLevel == TapeStartLevel.High;
            }

            while (_bit < _bitCount)
            {
                bool one = (_data[_bit >> 3] & (0x80 >> (int)(_bit & 7))) != 0;
                int[] pulses = one ? _onePulses : _zeroPulses;
                if (_pulse < pulses.Length)
                {
                    duration = pulses[_pulse++];
                    signal.Level = signal.NextLevel;
                    signal.NextLevel = !signal.Level;
                    return true;
                }
                _pulse = 0;
                _bit++;
            }

            // "After the very last pulse of the last bit of the data stream is output, one last tail pulse of specified
            // duration is output ... the specified duration may be zero as well, in which case this pulse has no effect
            // on the output" (PZX 1.0, DATA).
            if (!_tailDone && _tailPulse > 0)
            {
                _tailDone = true;
                duration = _tailPulse;
                signal.Level = signal.NextLevel;
                signal.NextLevel = !signal.Level;
                return true;
            }

            duration = 0;
            return false;
        }
    }
}
