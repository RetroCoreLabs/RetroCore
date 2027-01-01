//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.Sound.SID
{
    /// <summary>
    /// How long the parts of a SID keep a value that nothing drives any more, for each type of the chip.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// These times come from charge that leaks away. No data sheet has them; they are measured, on one or a
    /// few chips each. They differ from chip to chip and get shorter as a chip gets warm.
    ///  - Noise register and output without a waveform, whole time: L. Nini, October 2020, read through register
    ///    $1B of a 6581R3, a 6581R4AR and an 8580R5.
    ///  - Output without a waveform, line by line: L. Nini, January 2016, a warm 6581R4AR at 1 MHz.
    ///  - Data bus: the programs bitfade and delayfrq0 of the C64 test collection.
    /// The first two are published in milliseconds. They are turned into clocks at 1 MHz; a C64 runs up to
    /// 2.3 % faster or 1.5 % slower than that, which is far less than two chips differ.
    /// </remarks>
    internal sealed class SidChipTimes
    {
        /// <summary>
        /// The steps in which the noise register fills with ones.
        /// </summary>
        public const int NoiseSteps = 8;

        /// <summary>
        /// The steps in which an output without a waveform falls to zero.
        /// </summary>
        public const int FadeSteps = 8;

        /// <summary>
        /// The 6581R3: 210 ms, 95 ms. The bus time is of a 6581 whose revision is not given.
        /// </summary>
        public static readonly SidChipTimes Mos6581R3 = new SidChipTimes(210, 95, 0x1D00);

        /// <summary>
        /// The 6581R4AR: 2.15 s, 1 s. The bus time is of a 6581 whose revision is not given.
        /// </summary>
        public static readonly SidChipTimes Mos6581R4Ar = new SidChipTimes(2150, 1000, 0x1D00);

        /// <summary>
        /// The 8580R5: 2.8 s, 1 s. For the bus two chips gave $7A000 and $108000; this is the first.
        /// </summary>
        public static readonly SidChipTimes Mos8580R5 = new SidChipTimes(2800, 1000, 0x7A000);

        /// <summary>
        /// The type the emulated chip is.
        /// </summary>
        public static readonly SidChipTimes InUse = Mos6581R3;

        /// <summary>
        /// Clocks the data bus keeps its last byte.
        /// </summary>
        public readonly int BusHold;

        private const int ClocksPerMillisecond = 1000;

        // When the lines of the warm 6581R4AR had fallen, in tenths of a millisecond, first to last: bits
        // 6, 7, 5, 4, 2, 3, 1 and 0 of register $1B.
        private static ReadOnlySpan<short> MeasuredFalls => [36, 115, 154, 264, 326, 342, 344, 353];

        private readonly int[] _noiseSteps = new int[NoiseSteps];
        private readonly int[] _fadeSteps = new int[FadeSteps];

        // Noise: only the time until the register is full is measured. The programs oscsample0 and oscsample1
        // of the C64 test collection, for a 6581, hold the test bit for about 34,700 clocks between two
        // recordings and expect that no bit has turned. That nothing turns in the first half of the time, and
        // that the steps after it are equal, is a choice.
        //
        // Output: for the other chips only the whole time is measured. That their lines share it out as
        // those of the 6581R4AR did is a choice.
        private SidChipTimes(int noiseMilliseconds, int fadeMilliseconds, int busHold)
        {
            BusHold = busHold;
            int half = noiseMilliseconds * ClocksPerMillisecond / 2;
            _noiseSteps[0] = half;
            for (int step = 1; step < NoiseSteps; step++)
            {
                _noiseSteps[step] = (int)(((long)half * step / (NoiseSteps - 1)) - ((long)half * (step - 1) / (NoiseSteps - 1)));
            }

            long whole = fadeMilliseconds * ClocksPerMillisecond;
            int before = 0;
            for (int step = 0; step < FadeSteps; step++)
            {
                int falls = (int)(whole * MeasuredFalls[step] / MeasuredFalls[FadeSteps - 1]);
                _fadeSteps[step] = falls - before;
                before = falls;
            }
        }

        /// <summary>
        /// Gives the clocks to a step of the noise register filling with ones.
        /// </summary>
        /// <param name="step">
        /// The step, from 0.
        /// </param>
        /// <returns>
        /// Clocks from the step before; for step 0 from the moment the test bit goes on.
        /// </returns>
        public int NoiseStep(int step) => _noiseSteps[step];

        /// <summary>
        /// Gives the clocks to a step of the output without a waveform.
        /// </summary>
        /// <param name="step">
        /// The step, from 0.
        /// </param>
        /// <returns>
        /// Clocks from the step before; for step 0 from the moment no waveform is selected.
        /// </returns>
        public int FadeStep(int step) => _fadeSteps[step];
    }
}
