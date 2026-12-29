//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// Turns the output of a chip, taken at a high even rate, into samples at the rate of the sound device
    /// without letting tones above the device's range come back as tones that were never played.
    /// </summary>
    /// <remarks>
    /// A sample rate can hold tones up to half of it. Anything above that is folded down into the audible
    /// range, so it must be taken out first. The mean over a sample's time, as <see cref="AudioResampler"/>
    /// makes it, does that weakly: the overtones of a high sawtooth stay 25 to 30 dB below the note. This
    /// class uses a low-pass of many samples (a sinc curve under a Kaiser window), which keeps tones up to
    /// 0.41 of the output rate and takes out 80 dB of everything that would fold back below that.
    ///
    /// More samples may go out than come in: the curve then ends at half the input rate, and one input can
    /// complete several samples (<see cref="AdvanceOutput"/>). With equal rates each input comes out
    /// unchanged.
    ///
    /// The output rate need not divide the input rate. The curve is kept in 256 versions, each moved by a
    /// 256th of an input sample, and each output sample takes the one for its place between two input
    /// samples.
    ///
    /// Several signals with the same timing go through one converter, each in its own lane. The output comes
    /// about 0.4 milliseconds late at 44.1 kHz.
    /// </remarks>
    public sealed class BandLimitedConverter
    {
        // Kaiser window for 80 dB: beta = 0.1102 (A - 8.7), length = (A - 7.95) / (14.36 * width).
        private const double Attenuation = 80;
        private const double KaiserBeta = 0.1102 * (Attenuation - 8.7);

        // The highest tone kept, as a part of the lower of the two rates. A tone at (1 - PassBand) of the
        // rate folds down to exactly there, so that is where the curve must have reached its floor.
        private const double PassBand = 0.41;

        private const int Phases = 256;

        // The sums are made in steps of this many numbers, the widest a processor here takes at once.
        private const int LengthStep = 16;

        private readonly float[] _curves;       // Phases + 1 curves of _length numbers
        private readonly float[][] _history;    // for each lane the last _length inputs, twice after each other
        private readonly int _length;
        private readonly double _step;
        private double _untilOutput;
        private int _next;
        private int _curve;

        /// <summary>Creates a converter.</summary>
        /// <param name="inputHz">How many inputs come in a second.</param>
        /// <param name="outputHz">How many samples a second must go out.</param>
        /// <param name="lanes">The number of signals.</param>
        public BandLimitedConverter(double inputHz, double outputHz, int lanes)
        {
            if (!(outputHz > 0)) throw new ArgumentOutOfRangeException(nameof(outputHz));
            if (!(inputHz > 0)) throw new ArgumentOutOfRangeException(nameof(inputHz));
            ArgumentOutOfRangeException.ThrowIfLessThan(lanes, 1);

            _step = inputHz / outputHz;
            // The curve is made for the lower of the two rates.
            double lower = Math.Max(_step, 1.0);
            double width = (1 - (2 * PassBand)) / lower;
            int needed = (int)Math.Ceiling((Attenuation - 7.95) / (14.36 * width)) + 1;
            _length = (needed + LengthStep - 1) / LengthStep * LengthStep;
            _curves = MakeCurves(_length, 0.5 / lower);
            _history = new float[lanes][];
            for (int lane = 0; lane < lanes; lane++)
            {
                _history[lane] = new float[2 * _length];
            }
            _untilOutput = _step;
        }

        /// <summary>How many inputs to go until <see cref="Advance"/> has a sample; at least 1.</summary>
        public int InputsUntilOutput => Math.Max(1, (int)Math.Ceiling(_untilOutput));

        /// <summary>Gives a lane its next input. Every lane gets one before <see cref="Advance"/>.</summary>
        /// <param name="lane">The lane.</param>
        /// <param name="value">The input.</param>
        public void Put(int lane, float value)
        {
            float[] history = _history[lane];
            history[_next] = value;
            history[_next + _length] = value;
        }

        /// <summary>Goes on to the next input.</summary>
        /// <returns><see langword="true"/> when an output sample is due: read it with <see cref="Output"/>.</returns>
        public bool Advance()
        {
            _next++;
            if (_next == _length)
            {
                _next = 0;
            }
            _untilOutput -= 1;
            return AdvanceOutput();
        }

        /// <summary>
        /// Goes on to the next sample that the inputs given so far complete. Called after
        /// <see cref="Output"/>, and only needed when more samples go out than come in.
        /// </summary>
        /// <returns><see langword="true"/> when another sample is due: read it with <see cref="Output"/>.</returns>
        public bool AdvanceOutput()
        {
            if (_untilOutput > 0)
            {
                return false;
            }
            // The sample lies this part of an input before the input just given.
            _curve = (int)((-_untilOutput * Phases) + 0.5);
            _untilOutput += _step;
            return true;
        }

        /// <summary>Works out the output sample of a lane.</summary>
        /// <param name="lane">The lane.</param>
        /// <returns>The sample.</returns>
        public float Output(int lane)
        {
            ReadOnlySpan<Vector<float>> inputs = MemoryMarshal.Cast<float, Vector<float>>(_history[lane].AsSpan(_next, _length));
            ReadOnlySpan<Vector<float>> curve = MemoryMarshal.Cast<float, Vector<float>>(_curves.AsSpan(_curve * _length, _length));
            Vector<float> sum = Vector<float>.Zero;
            for (int i = 0; i < inputs.Length && i < curve.Length; i++)
            {
                sum += inputs[i] * curve[i];
            }
            return Vector.Sum(sum);
        }

        /// <summary>Forgets every input.</summary>
        public void Reset()
        {
            for (int lane = 0; lane < _history.Length; lane++)
            {
                Array.Clear(_history[lane]);
            }
            _next = 0;
            _untilOutput = _step;
        }

        private static float[] MakeCurves(int length, double cutoff)
        {
            float[] curves = new float[(Phases + 1) * length];
            double[] curve = new double[length];
            double half = length / 2.0;
            for (int phase = 0; phase <= Phases; phase++)
            {
                double sum = 0;
                for (int i = 0; i < length; i++)
                {
                    // How far input i (0 the oldest) is from the middle, at this place of the output.
                    double distance = length - 1 - i - ((double)phase / Phases) - (half - 1);
                    double place = distance / half;
                    double window = Math.Abs(place) >= 1 ? 0 : Bessel(KaiserBeta * Math.Sqrt(1 - (place * place)));
                    double angle = 2 * Math.PI * cutoff * distance;
                    curve[i] = window * (Math.Abs(angle) < 1e-9 ? 1 : Math.Sin(angle) / angle);
                    sum += curve[i];
                }
                for (int i = 0; i < length; i++)
                {
                    // A steady level comes out at its own height.
                    curves[(phase * length) + i] = (float)(curve[i] / sum);
                }
            }
            return curves;
        }

        // The modified Bessel function of order 0, by its series.
        private static double Bessel(double x)
        {
            double term = 1;
            double sum = 1;
            for (int k = 1; term > sum * 1e-12; k++)
            {
                double factor = x / (2 * k);
                term *= factor * factor;
                sum += term;
            }
            return sum;
        }
    }
}
