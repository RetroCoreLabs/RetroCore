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
    /// A stretch of tape with no signal.
    /// </summary>
    /// <remarks>
    /// <para><b>The pause of a TZX file</b></para>
    /// "A 'Pause' block consists of a 'low' pulse level of some duration. To ensure that the last edge produced is
    /// properly finished there should be at least 1 ms. pause of the opposite level and only after that the pulse
    /// should go to 'low'. At the end of a 'Pause' block the 'current pulse level' is low" ("TZX format", revision 1.20,
    /// section 2). So when the tape stands high after the last pulse, it stays high for one millisecond and then goes
    /// low; when it stands low already, it stays low.
    /// <para><b>The pause of a PZX file</b></para>
    /// One pulse of a given level ("PZX file format version 1.0", section "PAUS").
    /// </remarks>
    public sealed class TapePauseBlock : TapeBlock
    {
        private readonly int _duration;
        private readonly TapeStartLevel _level;
        private int _given;

        /// <summary>
        /// Makes a pause.
        /// </summary>
        /// <param name="duration">
        /// Length of the pause, in T-states.
        /// </param>
        /// <param name="level">
        /// <see cref="TapeStartLevel.Current"/> for the pause of a TZX file, which ends low; a fixed level for the one
        /// pulse of a PZX pause.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="duration"/> is negative.
        /// </exception>
        public TapePauseBlock(int duration, TapeStartLevel level, string description)
            : base(description)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(duration);
            _duration = duration;
            _level = level;
        }

        /// <summary>
        /// Makes the pause of a TZX file from its length in milliseconds.
        /// </summary>
        /// <param name="milliseconds">
        /// Length of the pause.
        /// </param>
        /// <returns>
        /// The block. A pause of 0 gives no pulse and changes no level: "A 'Pause' block of zero duration is completely
        /// ignored".
        /// </returns>
        public static TapePauseBlock Milliseconds(int milliseconds)
        {
            return new TapePauseBlock(milliseconds * TapeTiming.TStatesPerMillisecond, TapeStartLevel.Current, "pause " + milliseconds + " ms");
        }

        /// <inheritdoc/>
        public override void Restart()
        {
            _given = 0;
        }

        /// <inheritdoc/>
        public override bool NextPulse(ref TapeSignal signal, out int duration)
        {
            if (_given >= _duration)
            {
                duration = 0;
                return false;
            }

            if (_level != TapeStartLevel.Current)
            {
                signal.Level = _level == TapeStartLevel.High;
                signal.NextLevel = !signal.Level;
                duration = _duration;
                _given = _duration;
                return true;
            }

            if (_given == 0 && signal.NextLevel)
            {
                // The millisecond at the opposite level of the last pulse, which finishes its edge.
                duration = Math.Min(TapeTiming.TStatesPerMillisecond, _duration);
                _given = duration;
                signal.Level = true;
                signal.NextLevel = false;
                return true;
            }

            duration = _duration - _given;
            _given = _duration;
            signal.Level = false;
            signal.NextLevel = false;
            return true;
        }
    }
}
