//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.GeneralInstruments
{
    /// <summary>
    /// The capacitor between the chip and the amplifier. It takes the steady level away.
    /// </summary>
    /// <remarks>
    /// GI's circuit has 2 microfarad into pin 3 of an LM386 (GI page 34, Fig. 16), and that input has 50 kilohm to ground
    /// (Texas Instruments, "LM386", SNAS545D, page 5). The boards that carry the chip have capacitors of their
    /// own, and what stands behind them is not always known, so this one is used for all. A board that wants another
    /// filter puts it into <see cref="SoundChipState.OutputFilter"/>.
    /// </remarks>
    internal sealed class AY38910Coupling : IStereoFilter
    {
        private const double CornerHz = 1 / (2 * System.Math.PI * 50_000 * 2e-6);    // 1.6 Hz

        private FilterStage _left = null!;
        private FilterStage _right = null!;

        /// <summary>
        /// Makes the filter for a sample rate.
        /// </summary>
        /// <param name="sampleRateHz">
        /// The rate in Hz.
        /// </param>
        public AY38910Coupling(int sampleRateHz)
        {
            SetSampleRate(sampleRateHz);
        }

        /// <summary>
        /// Changes the sample rate and empties the capacitor.
        /// </summary>
        /// <param name="sampleRateHz">
        /// The rate in Hz.
        /// </param>
        public void SetSampleRate(int sampleRateHz)
        {
            _left = FilterStage.HighPass(CornerHz, sampleRateHz);
            _right = FilterStage.HighPass(CornerHz, sampleRateHz);
        }

        /// <inheritdoc/>
        public void Process(ref float left, ref float right)
        {
            left = (float)_left.Next(left);
            right = (float)_right.Next(right);
        }
    }
}
