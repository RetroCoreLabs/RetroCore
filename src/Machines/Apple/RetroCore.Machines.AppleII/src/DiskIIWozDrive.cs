//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// A WOZ disk turning under the Disk II head: the bit under the head at each sequencer
    /// clock, turned into the drive's read pulse.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Timing is kept exactly in whole numbers. One sequencer clock is 1 / (2 x CPU clock)
    /// seconds; one bit cell is the image's bit timing in 125 ns steps (32 = 4 µs). Both are
    /// counted in units of 125 ns / (2 x CPU clock), so a clock adds 8 000 000 units and a cell
    /// is bit timing x 2 x CPU clock units, with no rounding drift over a track.
    /// </para>
    /// <para>
    /// The rest follows the WOZ 2.1 reference (applesaucefdc.com, "Emulation notes"):
    ///  - a 1 bit is a 1 µs pulse on the read line, from the start of its cell;
    ///  - the drive's MC3470 read amplifier is a four-bit window: each new bit is shifted in,
    ///    the bit two cells back is the one passed on, and when the window holds no 1 at all
    ///    the amplifier passes on noise instead, taken from a 32-byte circular buffer of random
    ///    bits about 30 percent of them ones;
    ///  - on a track change the head keeps its place: the new position is the old one times
    ///    the new track's length over the old one's; a position with no track (map entry 0xFF)
    ///    is 51 200 bits long and gives only noise.
    /// The noise buffer is filled once from a fixed seed, so a run can be repeated exactly.
    /// </para>
    /// </remarks>
    public sealed class DiskIIWozDrive
    {
        /// <summary>
        /// The length the WOZ reference gives a position with no track: 51 200 bits.
        /// </summary>
        public const int EmptyTrackBits = 51200;

        // Units a sequencer clock adds: 125 ns x 2 x CPU clock per clock is 1 s / 8 000 000.
        private const long UnitsPerClock = 8000000;

        // The read pulse lasts 1 µs: 8 steps of 125 ns.
        private const long PulseSteps = 8;

        private const int NoiseBytes = 32;

        private readonly WozImage _image;

        private readonly long _unitsPerCell;

        private readonly long _pulseUnits;

        private readonly byte[] _noise = new byte[NoiseBytes];

        private int _quarterTrack;

        private int _track;

        private int _trackBits;

        private int _bit;

        private long _phase;

        private bool _pulse;

        private int _window;

        private int _noiseBit;

        /// <summary>
        /// Puts a disk in the drive.
        /// </summary>
        /// <param name="image">
        /// The disk.
        /// </param>
        /// <param name="cpuClockHz">
        /// The CPU clock; the sequencer runs at twice it.
        /// </param>
        public DiskIIWozDrive(WozImage image, int cpuClockHz)
        {
            _image = image ?? throw new ArgumentNullException(nameof(image));
            if (cpuClockHz <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cpuClockHz));
            }
            long d = 2L * cpuClockHz;
            _unitsPerCell = image.BitTiming * d;
            _pulseUnits = PulseSteps * d;
            FillNoise();
            _track = image.TrackAt(0);
            _trackBits = _track >= 0 ? image.BitCount(_track) : EmptyTrackBits;
        }

        /// <summary>
        /// The disk.
        /// </summary>
        public WozImage Image => _image;

        /// <summary>
        /// The bit under the head on the current track.
        /// </summary>
        public int BitPosition => _bit;

        /// <summary>
        /// The track under the head, or -1 for a position with no track.
        /// </summary>
        public int Track => _track;

        /// <summary>
        /// Moves the head; the place on the track is kept in proportion to the track's length.
        /// </summary>
        /// <param name="quarterTrack">
        /// The head position in quarter tracks.
        /// </param>
        public void MoveHead(int quarterTrack)
        {
            if (quarterTrack == _quarterTrack)
            {
                return;
            }
            _quarterTrack = quarterTrack;
            int track = _image.TrackAt(quarterTrack);
            if (track == _track)
            {
                return;
            }
            int bits = track >= 0 ? _image.BitCount(track) : EmptyTrackBits;
            _bit = (int)((long)_bit * bits / _trackBits);
            _track = track;
            _trackBits = bits;
        }

        /// <summary>
        /// Turns the disk by one sequencer clock.
        /// </summary>
        /// <returns>
        /// True while the read pulse is present during this clock.
        /// </returns>
        public bool Clock()
        {
            _phase += UnitsPerClock;
            if (_phase >= _unitsPerCell)
            {
                _phase -= _unitsPerCell;
                _bit++;
                if (_bit >= _trackBits)
                {
                    _bit = 0;
                }
                _pulse = NextAmplifiedBit() != 0;
            }
            return _pulse && _phase < _pulseUnits;
        }

        /// <summary>
        /// Writes one bit at the place of the head and goes on to the next one.
        /// </summary>
        /// <remarks>
        /// The controller writes a bit in eight of its clocks, 3.92 microseconds, and a cell of the disk here is
        /// 4: each bit takes a cell, so what is written on one place takes as much room as what was there.
        /// </remarks>
        /// <param name="value">True for a 1, a change of the magnetic field.</param>
        public void WriteBit(bool value)
        {
            if (_track < 0)
            {
                _track = _image.AddTrack(_quarterTrack, _trackBits);
            }
            _image.SetBit(_track, _bit, value);
            _bit++;
            if (_bit >= _trackBits) _bit = 0;
            _phase = 0;
            _pulse = false;
        }

        // The MC3470 window of the WOZ reference: the bit two cells back, or noise when the
        // last four cells held no transition.
        private int NextAmplifiedBit()
        {
            int disk = _track >= 0 ? _image.Bit(_track, _bit) : 0;
            _window = ((_window << 1) | disk) & 0x0F;
            if (_window != 0)
            {
                return (_window >> 1) & 1;
            }
            int noise = (_noise[_noiseBit >> 3] >> (7 - (_noiseBit & 7))) & 1;
            _noiseBit = (_noiseBit + 1) % (NoiseBytes * 8);
            return noise;
        }

        // 256 noise bits, about 30 percent ones, from a fixed seed so runs repeat.
        private void FillNoise()
        {
            Random random = new Random(0x3470);
            for (int i = 0; i < NoiseBytes * 8; i++)
            {
                if (random.Next(100) < 30)
                {
                    _noise[i >> 3] |= (byte)(0x80 >> (i & 7));
                }
            }
        }
    }
}
