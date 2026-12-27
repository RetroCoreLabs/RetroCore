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
    /// One stage of an analogue filter, of first or second order, worked out sample by sample.
    /// </summary>
    /// <remarks>
    /// The circuit's equation with the trapezoid rule, and the corner moved so that it lies at the given
    /// frequency at every sample rate. A steeper filter is several stages after each other.
    /// </remarks>
    public sealed class FilterStage
    {
        // Below this the state is set to zero: a tail that has faded out would otherwise go on in numbers
        // too small for the processor's fast path.
        private const double Nothing = 1e-20;

        private readonly double _b0;
        private readonly double _b1;
        private readonly double _b2;
        private readonly double _a1;
        private readonly double _a2;
        private double _state1;
        private double _state2;

        private FilterStage(double b0, double b1, double b2, double a1, double a2)
        {
            _b0 = b0;
            _b1 = b1;
            _b2 = b2;
            _a1 = a1;
            _a2 = a2;
        }

        /// <summary>
        /// A resistor into a capacitor: takes away what is above the corner, 6 dB for each octave.
        /// </summary>
        /// <param name="cornerHz">
        /// The corner frequency, 1 / (2 pi R C).
        /// </param>
        /// <param name="sampleRateHz">
        /// The sample rate.
        /// </param>
        /// <returns>
        /// The stage.
        /// </returns>
        public static FilterStage LowPass(double cornerHz, int sampleRateHz)
        {
            double k = Corner(cornerHz, sampleRateHz);
            return new FilterStage(k / (1 + k), k / (1 + k), 0, (k - 1) / (k + 1), 0);
        }

        /// <summary>
        /// A second order low-pass, such as two resistors, two capacitors and an amplifier: 12 dB for
        /// each octave.
        /// </summary>
        /// <param name="cornerHz">
        /// The corner frequency, 1 / (2 pi sqrt(R1 R2 C1 C2)).
        /// </param>
        /// <param name="quality">
        /// The height at the corner frequency, compared with the height far below it.
        /// </param>
        /// <param name="sampleRateHz">
        /// The sample rate.
        /// </param>
        /// <returns>
        /// The stage.
        /// </returns>
        public static FilterStage LowPass(double cornerHz, double quality, int sampleRateHz)
        {
            if (!(quality > 0)) throw new ArgumentOutOfRangeException(nameof(quality));
            double k = Corner(cornerHz, sampleRateHz);
            double sum = 1 + (k / quality) + (k * k);
            double b = k * k / sum;
            return new FilterStage(b, 2 * b, b, 2 * ((k * k) - 1) / sum, (1 - (k / quality) + (k * k)) / sum);
        }

        /// <summary>
        /// A capacitor into a resistor: takes away what is below the corner, and a steady level whole.
        /// </summary>
        /// <param name="cornerHz">
        /// The corner frequency, 1 / (2 pi R C).
        /// </param>
        /// <param name="sampleRateHz">
        /// The sample rate.
        /// </param>
        /// <returns>
        /// The stage.
        /// </returns>
        public static FilterStage HighPass(double cornerHz, int sampleRateHz)
        {
            double k = Corner(cornerHz, sampleRateHz);
            return new FilterStage(1 / (1 + k), -1 / (1 + k), 0, (k - 1) / (k + 1), 0);
        }

        /// <summary>
        /// Takes one sample.
        /// </summary>
        /// <param name="sample">
        /// The input.
        /// </param>
        /// <returns>
        /// The output.
        /// </returns>
        public double Next(double sample)
        {
            double output = (_b0 * sample) + _state1;
            _state1 = (_b1 * sample) - (_a1 * output) + _state2;
            _state2 = (_b2 * sample) - (_a2 * output);
            if (Math.Abs(_state1) < Nothing) _state1 = 0;
            if (Math.Abs(_state2) < Nothing) _state2 = 0;
            return output;
        }

        /// <summary>
        /// Empties the capacitors.
        /// </summary>
        public void Reset()
        {
            _state1 = 0;
            _state2 = 0;
        }

        private static double Corner(double cornerHz, int sampleRateHz)
        {
            if (sampleRateHz <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRateHz));
            if (!(cornerHz > 0) || cornerHz * 2 >= sampleRateHz)
                throw new ArgumentOutOfRangeException(nameof(cornerHz), cornerHz, "The corner must lie below half the sample rate.");
            return Math.Tan(Math.PI * cornerHz / sampleRateHz);
        }
    }
}
