//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The clock circuit of control 2 (5107 sheet 4): how long a microword takes.
    /// </summary>
    /// <remarks>
    /// <para><b>The cycle</b></para>
    /// The clock is a ring of two delay lines. Line 21B gives the high half, the start of the word, and line 20C the low half:
    ///  - high half: tap 50 of 21B. With TIM 3 (SLOW2) gate 16E holds it until tap 100 (XDCYC and XDH).
    ///  - low half: selector 19D takes tap 0, 20, 40 or 60 of 20C, for TIM 0, 1, 2 and 3.
    /// The gates of the ring add their own delay, which the drawing does not give. The whole normal cycle is 200 ns by the microprogram guide
    /// (ND-05.012.01, chapter 5) and the ND-500 course. So a slow cycle is 200 ns and what its taps add.
    /// <para><b>The guide has it differently</b></para>
    /// It says in 8.3 that SLOW1 stretches both halves and SLOW2 the high one, and in the appendix that SLOW2 stretches the low one. The drawing is
    /// followed here. No word of the control store has TIM 1.
    /// <para><b>Waits</b></para>
    /// Memory, the arithmetic and the transfer to the ND-100 answer within the word that asks. So no wait but W,XD ever has something to wait for,
    /// and the time counted is that of a machine whose data is always ready.
    /// </remarks>
    internal static class Clock
    {
        /// <summary>
        /// The normal cycle.
        /// </summary>
        internal const int NormalNanoseconds = 200;

        /// <summary>
        /// From one used tap of the low half to the next.
        /// </summary>
        internal const int LowTapNanoseconds = 20;

        /// <summary>
        /// From tap 50 to tap 100 of the high half.
        /// </summary>
        internal const int HighStretchNanoseconds = 50;

        /// <summary>
        /// TIM 3, SLOW2: the only one that stretches the high half.
        /// </summary>
        internal const int TimSlow2 = 3;

        /// <summary>
        /// The length of a microword.
        /// </summary>
        /// <param name="tim">
        /// Its TIM field.
        /// </param>
        /// <returns>
        /// The length in nanoseconds.
        /// </returns>
        internal static int CycleNanoseconds(int tim)
        {
            return NormalNanoseconds + tim * LowTapNanoseconds + (tim == TimSlow2 ? HighStretchNanoseconds : 0);
        }
    }
}
