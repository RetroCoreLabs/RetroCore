//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.GeneralInstruments.YM2149
{
    /// <summary>
    /// The capacitors between the YM2149 and the sound output of the Atari ST.
    /// </summary>
    /// <remarks>
    /// From Atari's circuit drawing of the Mega ST 4, C100166 revision 9, 1987, sheet 3:
    ///  - C38, 0.1 microfarad from the sound wire to ground, takes away the highest tones.
    ///  - C37, 100 microfarad into the base of Q1, takes away the steady level. The base sees R22, 5.1 kilohm, and
    ///    R25, 10 kilohm, side by side.
    /// Q1 only follows the voltage. C35, 47 microfarad, comes after it and is left out: what it feeds is in the
    /// monitor and not on the drawing.
    /// </remarks>
    internal sealed class YM2149AtariOutput : IStereoFilter
    {
        // C38 is emptied through R24, 1 kilohm, and through the three outputs, which are side by side with it. Each
        // of them stands at 2 V under 1 kilohm in silence (Yamaha page 8), which is 2/3 millisiemens; with R24 that
        // makes 3 millisiemens. They conduct more while they play, up to 6 millisiemens, which moves the corner up
        // to 9.8 kHz for that time. The corner is held at the value for silence.
        private const double TrebleCornerHz = 0.003 / (2 * Math.PI * 0.1e-6);                             // 4.8 kHz

        private const double SteadyCornerHz = 1 / (2 * Math.PI * (5100.0 * 10000 / 15100) * 100e-6);      // 0.47 Hz

        private FilterStage? _treble;
        private FilterStage? _steady;

        /// <summary>
        /// Makes the filter for a sample rate.
        /// </summary>
        /// <param name="sampleRateHz">
        /// The rate in Hz.
        /// </param>
        public YM2149AtariOutput(int sampleRateHz)
        {
            SetSampleRate(sampleRateHz);
        }

        /// <summary>
        /// Changes the sample rate and empties the capacitors.
        /// </summary>
        /// <param name="sampleRateHz">
        /// The rate in Hz.
        /// </param>
        public void SetSampleRate(int sampleRateHz)
        {
            // A sample rate below twice the corner holds nothing that this capacitor would take away.
            _treble = sampleRateHz > 2 * TrebleCornerHz ? FilterStage.LowPass(TrebleCornerHz, sampleRateHz) : null;
            _steady = FilterStage.HighPass(SteadyCornerHz, sampleRateHz);
        }

        /// <inheritdoc/>
        public void Process(ref float left, ref float right)
        {
            // The ST has one sound wire, so the two sides are the same.
            double sample = left;
            if (_treble != null) sample = _treble.Next(sample);
            left = (float)_steady!.Next(sample);
            right = left;
        }
    }
}
