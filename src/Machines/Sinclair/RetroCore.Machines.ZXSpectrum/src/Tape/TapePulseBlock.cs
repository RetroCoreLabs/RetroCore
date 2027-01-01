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
    /// A row of pulses, each length with a number of times it is repeated: a pilot tone, sync pulses, or any other
    /// pulses a loader listens for.
    /// </summary>
    /// <remarks>
    /// Every pulse is played at the level the tape has, and the level changes after it, also after a pulse of length 0
    /// ("PZX file format version 1.0", section "PULS": the blocks "assume the level changes after each pulse generated
    /// (even if its duration is zero)").
    /// </remarks>
    public sealed class TapePulseBlock : TapeBlock
    {
        private readonly int[] _counts;
        private readonly int[] _durations;
        private readonly TapeStartLevel _startLevel;
        private int _run;
        private int _doneInRun;
        private bool _started;

        /// <summary>
        /// Makes a block of pulses.
        /// </summary>
        /// <param name="counts">
        /// How many times each length is played.
        /// </param>
        /// <param name="durations">
        /// The lengths, in T-states; as many as <paramref name="counts"/>.
        /// </param>
        /// <param name="startLevel">
        /// The level of the first pulse.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The two arrays have different lengths.
        /// </exception>
        public TapePulseBlock(int[] counts, int[] durations, TapeStartLevel startLevel, string description)
            : base(description)
        {
            ArgumentNullException.ThrowIfNull(counts);
            ArgumentNullException.ThrowIfNull(durations);
            if (counts.Length != durations.Length)
            {
                throw new ArgumentException("There must be one count for each pulse length.", nameof(counts));
            }
            _counts = counts;
            _durations = durations;
            _startLevel = startLevel;
        }

        /// <summary>
        /// Makes a tone: one pulse length, repeated.
        /// </summary>
        /// <param name="duration">
        /// Length of one pulse, in T-states.
        /// </param>
        /// <param name="count">
        /// Number of pulses.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <returns>
        /// The block.
        /// </returns>
        public static TapePulseBlock Tone(int duration, int count, string description)
        {
            return new TapePulseBlock(new[] { count }, new[] { duration }, TapeStartLevel.Current, description);
        }

        /// <summary>
        /// Makes a block of pulses that are each played once.
        /// </summary>
        /// <param name="durations">
        /// The lengths, in T-states.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <returns>
        /// The block.
        /// </returns>
        public static TapePulseBlock Pulses(int[] durations, string description)
        {
            ArgumentNullException.ThrowIfNull(durations);
            int[] counts = new int[durations.Length];
            Array.Fill(counts, 1);
            return new TapePulseBlock(counts, durations, TapeStartLevel.Current, description);
        }

        /// <inheritdoc/>
        public override void Restart()
        {
            _run = 0;
            _doneInRun = 0;
            _started = false;
        }

        /// <inheritdoc/>
        public override bool NextPulse(ref TapeSignal signal, out int duration)
        {
            while (_run < _counts.Length && _doneInRun >= _counts[_run])
            {
                _run++;
                _doneInRun = 0;
            }
            if (_run >= _counts.Length)
            {
                duration = 0;
                return false;
            }

            if (!_started)
            {
                _started = true;
                if (_startLevel != TapeStartLevel.Current) signal.NextLevel = _startLevel == TapeStartLevel.High;
            }
            _doneInRun++;
            signal.Level = signal.NextLevel;
            signal.NextLevel = !signal.Level;
            duration = _durations[_run];
            return true;
        }
    }
}
