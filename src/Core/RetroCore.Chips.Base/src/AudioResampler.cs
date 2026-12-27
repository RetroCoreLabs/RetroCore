//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// Takes one finished sample of a source with two sides.
    /// </summary>
    /// <param name="left">
    /// The left sample.
    /// </param>
    /// <param name="right">
    /// The right sample.
    /// </param>
    public delegate void StereoSampleSink(float left, float right);

    /// <summary>
    /// Turns a level that changes at CPU cycle times into audio samples at the host rate.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For sources whose output is a voltage the CPU sets by writing a port: a DAC, a 1-bit
    /// speaker line. The output holds each level until the next change, so the true wave is a
    /// series of flat steps laid out in machine time. Each output sample is the mean of that wave
    /// over the sample's own slice of machine time (one sample lasts cpuClock / sampleRate
    /// cycles, about 20.3 cycles for a 0.895 MHz CPU at 44.1 kHz). A level that lasts only part
    /// of a slice adds to that sample in proportion to the time it lasted, so no change is lost,
    /// however short, and none is invented.
    /// </para>
    /// <para>
    /// The caller tells the resampler how long the CURRENT level lasted by calling
    /// <see cref="AdvanceTo(long, float)"/> with the cycle time of the next change BEFORE it applies that
    /// change. The resampler hands every finished sample to the sink given to the constructor.
    /// </para>
    /// <para>
    /// The arithmetic is exact. Machine time is counted in units of 1/(cpuClock × sampleRate)
    /// seconds: one CPU cycle is <c>sampleRate</c> units and one sample is <c>cpuClock</c> units,
    /// both whole numbers, so the sample boundaries never drift against the cycle count.
    /// </para>
    /// <para>
    /// A source with two sides uses the constructor with a <see cref="StereoSampleSink"/> and gives
    /// both levels; the two samples of one slice are handed over together.
    /// </para>
    /// </remarks>
    public sealed class AudioResampler
    {
        private readonly long _cpuClockHz;
        private readonly Action<float>? _sink;
        private readonly StereoSampleSink? _stereoSink;
        private long _sampleRateHz;

        // Cycle time up to which the wave has been taken into samples.
        private long _lastTick;

        // Units of machine time already gathered into the sample being built (0 .. _cpuClockHz).
        private long _filledUnits;

        // Sum of level × units for the sample being built.
        private double _levelSum;

        // The same for the right side of a source with two.
        private double _rightSum;

        /// <summary>
        /// Creates a resampler for one source.
        /// </summary>
        /// <param name="cpuClockHz">
        /// The CPU clock in Hz; the cycle times passed to <see cref="AdvanceTo(long, float)"/> count cycles of this clock.
        /// </param>
        /// <param name="sampleRateHz">
        /// The host audio sample rate in Hz.
        /// </param>
        /// <param name="sink">
        /// Receives each finished sample, in order.
        /// </param>
        public AudioResampler(long cpuClockHz, int sampleRateHz, Action<float> sink)
            : this(cpuClockHz, sampleRateHz)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        /// <summary>
        /// Creates a resampler for one source with a left and a right side.
        /// </summary>
        /// <param name="cpuClockHz">
        /// The clock in Hz that the times count.
        /// </param>
        /// <param name="sampleRateHz">
        /// The host audio sample rate in Hz.
        /// </param>
        /// <param name="sink">
        /// Receives the two samples of each slice, in order.
        /// </param>
        public AudioResampler(long cpuClockHz, int sampleRateHz, StereoSampleSink sink)
            : this(cpuClockHz, sampleRateHz)
        {
            _stereoSink = sink ?? throw new ArgumentNullException(nameof(sink));
        }

        private AudioResampler(long cpuClockHz, int sampleRateHz)
        {
            if (cpuClockHz <= 0) throw new ArgumentOutOfRangeException(nameof(cpuClockHz));
            if (sampleRateHz <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRateHz));
            _cpuClockHz = cpuClockHz;
            _sampleRateHz = sampleRateHz;
        }

        /// <summary>
        /// The host audio sample rate in Hz.
        /// </summary>
        public int SampleRateHz => (int)_sampleRateHz;

        /// <summary>
        /// The cycle time up to which the wave has been taken into samples.
        /// </summary>
        public long LastTick => _lastTick;

        /// <summary>
        /// Changes the host sample rate. The sample being built is dropped, because its slice
        /// length changes with the rate.
        /// </summary>
        /// <param name="sampleRateHz">
        /// The new rate in Hz; values of zero or less are ignored.
        /// </param>
        public void SetSampleRate(int sampleRateHz)
        {
            if (sampleRateHz <= 0) return;
            _sampleRateHz = sampleRateHz;
            _filledUnits = 0;
            _levelSum = 0.0;
            _rightSum = 0.0;
        }

        /// <summary>
        /// Takes the wave from the last time given up to <paramref name="cpuTick"/> into samples,
        /// with <paramref name="level"/> held over that whole stretch.
        /// </summary>
        /// <remarks>
        /// A time earlier than the last one means the machine's cycle counter was set back (a
        /// machine reset zeroes it). No machine time passed, so nothing is produced, and the
        /// counter's new value becomes the starting point.
        /// </remarks>
        /// <param name="cpuTick">
        /// The cycle time the level lasted until.
        /// </param>
        /// <param name="level">
        /// The level the source held from the last time given up to <paramref name="cpuTick"/>.
        /// </param>
        public void AdvanceTo(long cpuTick, float level) => AdvanceTo(cpuTick, level, level);

        /// <summary>
        /// The same for a source with two sides, each with its own level over the stretch.
        /// </summary>
        /// <param name="cpuTick">
        /// The cycle time the levels lasted until.
        /// </param>
        /// <param name="left">
        /// The left level.
        /// </param>
        /// <param name="right">
        /// The right level.
        /// </param>
        public void AdvanceTo(long cpuTick, float left, float right)
        {
            if (cpuTick <= _lastTick)
            {
                if (cpuTick < _lastTick) _lastTick = cpuTick;
                return;
            }

            long remaining = (cpuTick - _lastTick) * _sampleRateHz;
            _lastTick = cpuTick;

            while (remaining > 0)
            {
                long space = _cpuClockHz - _filledUnits;
                long take = remaining < space ? remaining : space;
                _levelSum += (double)left * take;
                _rightSum += (double)right * take;
                _filledUnits += take;
                remaining -= take;

                if (_filledUnits == _cpuClockHz)
                {
                    float sample = (float)(_levelSum / _cpuClockHz);
                    if (_stereoSink != null) _stereoSink(sample, (float)(_rightSum / _cpuClockHz));
                    else _sink!(sample);
                    _filledUnits = 0;
                    _levelSum = 0.0;
                    _rightSum = 0.0;
                }
            }
        }
    }
}
