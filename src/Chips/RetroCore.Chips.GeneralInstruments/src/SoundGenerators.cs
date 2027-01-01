//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.GeneralInstruments
{
    // The sources of sound that the AY-3-8910 and the YM2149 have in common. Both chips count in steps of 8 clocks:
    // a tone of master / 16 TP turns over every TP steps (GI page 19, Yamaha page 5).
    //
    // Each source says how many steps it needs until its output can change, so a chip may let many steps go by in
    // one call. GI and Yamaha name the documents listed at the two chips.

    /// <summary>
    /// A square wave that turns over each time its period has been counted.
    /// </summary>
    internal struct ToneGenerator
    {
        private int _count;

        /// <summary>
        /// The wave: 1 in the high half, 0 in the low half.
        /// </summary>
        public int Bit;

        /// <summary>
        /// The number of steps after which the wave turns over, at least 1.
        /// </summary>
        /// <remarks>
        /// The lowest period is 1, "divide by 1" (GI page 18). What a period of 0 does is not said; it counts as 1.
        /// </remarks>
        /// <param name="period">
        /// The 12-bit tone period.
        /// </param>
        /// <returns>
        /// The number of steps.
        /// </returns>
        public readonly int StepsLeft(int period)
        {
            int left = period - _count;
            return left > 1 ? left : 1;
        }

        /// <summary>
        /// Counts steps, no more than <see cref="StepsLeft"/> gives.
        /// </summary>
        /// <param name="steps">
        /// The number of steps.
        /// </param>
        /// <param name="period">
        /// The 12-bit tone period.
        /// </param>
        public void Advance(int steps, int period)
        {
            _count += steps;
            if (_count < period) return;
            _count = 0;
            Bit ^= 1;
        }
    }

    /// <summary>
    /// The noise: a shift register that gives one new bit each time its period has been counted.
    /// </summary>
    /// <remarks>
    /// Both manuals call the noise pseudo-random and give no circuit. Maarten ter Huurne worked it out from
    /// recordings of the sound generator in the MSX turbo R ("PSG noise generator algorithm", MSX mailing list,
    /// 17 January 2001): a shift register of 17 bits. The bit shifted out is the noise, and the bit shifted in is 1
    /// when bits 0 and 3 are equal. It repeats after 2^17 - 1 values. He adds that the first AY-3-8910 may differ a
    /// little. No recording of an AY-3-8910 or a YM2149 is known to us, and where in the sequence a chip starts is not
    /// known either: here with all bits 0.
    /// </remarks>
    internal struct NoiseGenerator
    {
        private const int Length = 17;
        private const int Tap = 3;

        private int _count;
        private uint _bits;    // any value but all ones, which the feedback would never leave

        /// <summary>
        /// The noise now, 0 or 1.
        /// </summary>
        public readonly int Bit => (int)(_bits & 1);

        /// <summary>
        /// The number of steps after which the next bit comes, at least 1.
        /// </summary>
        /// <param name="steps">
        /// The steps of one bit.
        /// </param>
        /// <returns>
        /// The number of steps.
        /// </returns>
        public readonly int StepsLeft(int steps)
        {
            int left = steps - _count;
            return left > 1 ? left : 1;
        }

        /// <summary>
        /// Counts steps, no more than <see cref="StepsLeft"/> gives.
        /// </summary>
        /// <param name="steps">
        /// The number of steps.
        /// </param>
        /// <param name="stepsPerBit">
        /// The steps of one bit.
        /// </param>
        public void Advance(int steps, int stepsPerBit)
        {
            _count += steps;
            if (_count < stepsPerBit) return;
            _count = 0;
            uint bit = ~(_bits ^ (_bits >> Tap)) & 1;
            _bits = (_bits >> 1) | (bit << (Length - 1));
        }

        /// <summary>
        /// The steps of one noise bit: the noise has the frequency master / 16 NP (GI page 20, Yamaha page 6), which
        /// is a new bit every 2 NP steps.
        /// </summary>
        /// <remarks>
        /// The lowest period is 1 (GI page 20). What 0 does is not said; it counts as 1.
        /// </remarks>
        /// <param name="period">
        /// The 5-bit noise period.
        /// </param>
        /// <returns>
        /// The number of steps.
        /// </returns>
        public static int StepsPerBit(int period) => 2 * (period > 1 ? period : 1);
    }

    /// <summary>
    /// The envelope: a counter that runs up or down through the levels of the chip, once or again and again.
    /// </summary>
    /// <remarks>
    /// The AY-3-8910 has 16 levels (GI page 25), the YM2149 has 32 (Yamaha page 7). The order is the same.
    /// </remarks>
    internal struct EnvelopeGenerator
    {
        // Bits of the shape register (GI pages 25 and 26, Yamaha page 7).
        private const int ShapeHold = 1;
        private const int ShapeAlternate = 2;
        private const int ShapeAttack = 4;
        private const int ShapeContinue = 8;

        private readonly int _levels;
        private int _shape;
        private int _count;
        private int _place;
        private bool _rising;
        private bool _holds;

        /// <summary>
        /// Makes an envelope counter.
        /// </summary>
        /// <param name="levels">
        /// The number of levels of the chip.
        /// </param>
        public EnvelopeGenerator(int levels)
        {
            _levels = levels;
        }

        /// <summary>
        /// The level now, from 0.
        /// </summary>
        public int Level { get; private set; }

        /// <summary>
        /// Starts at the beginning of a shape. Each write of the shape register does this.
        /// </summary>
        /// <remarks>
        /// Neither manual says that the write restarts the envelope. A program could otherwise not play a one-time
        /// shape a second time, which GI's gunshot and explosion need (page 54).
        /// </remarks>
        /// <param name="shape">
        /// The value of the shape register.
        /// </param>
        public void Start(int shape)
        {
            _shape = shape;
            _count = 0;
            _place = 0;
            _holds = false;
            _rising = (shape & ShapeAttack) != 0;
            Level = _rising ? 0 : _levels - 1;
        }

        /// <summary>
        /// The number of steps after which the level can change, at least 1.
        /// </summary>
        /// <param name="stepsPerLevel">
        /// The steps of one level.
        /// </param>
        /// <returns>
        /// The number of steps.
        /// </returns>
        public readonly int StepsLeft(int stepsPerLevel)
        {
            if (_holds) return int.MaxValue;
            int left = stepsPerLevel - _count;
            return left > 1 ? left : 1;
        }

        /// <summary>
        /// Counts steps, no more than <see cref="StepsLeft"/> gives.
        /// </summary>
        /// <param name="steps">
        /// The number of steps.
        /// </param>
        /// <param name="stepsPerLevel">
        /// The steps of one level.
        /// </param>
        public void Advance(int steps, int stepsPerLevel)
        {
            if (_holds) return;
            _count += steps;
            if (_count < stepsPerLevel) return;
            _count = 0;
            NextLevel();
        }

        /// <summary>
        /// The counter takes its next step (GI pages 25 to 27; Yamaha page 8, Table 4).
        /// </summary>
        private void NextLevel()
        {
            if (++_place < _levels)
            {
                Level += _rising ? 1 : -1;
                return;
            }

            _place = 0;
            if ((_shape & ShapeContinue) == 0)
            {
                // "Will reset to 0000 after one cycle and hold at that count."
                _holds = true;
                Level = 0;
                return;
            }

            if ((_shape & ShapeAlternate) != 0) _rising = !_rising;
            if ((_shape & ShapeHold) != 0)
            {
                // "Holding the last count". With ALTERNATE too, it "is reset to its initial count before holding".
                _holds = true;
                if ((_shape & ShapeAlternate) != 0) Level = Level == 0 ? _levels - 1 : 0;
                return;
            }

            Level = _rising ? 0 : _levels - 1;
        }
    }
}
