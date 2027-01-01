//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The light pen input and its registers $D013 and $D014 ([B] 3.11).
    /// </summary>
    /// <remarks>
    /// The 6569R1 and 6567R56A are said to set the flag only if the input is low in the first clock of a frame
    /// [no document]; that is not done here.
    /// </remarks>
    internal sealed class Vic2LightPen
    {
        private readonly Vic2Interrupts _interrupts;
        private bool _low;
        private bool _usedInThisFrame;

        /// <summary>
        /// Makes the input.
        /// </summary>
        /// <param name="interrupts">
        /// Where an edge reports.
        /// </param>
        internal Vic2LightPen(Vic2Interrupts interrupts)
        {
            _interrupts = interrupts;
        }

        /// <summary>
        /// $D013: bits 8-1 of X.
        /// </summary>
        internal int X { get; private set; }

        /// <summary>
        /// $D014: the low 8 bits of the line.
        /// </summary>
        internal int Y { get; private set; }

        /// <summary>
        /// True while the input is low.
        /// </summary>
        internal bool Low => _low;

        /// <summary>
        /// Clears the registers. The level of the input stays, it comes from outside.
        /// </summary>
        internal void Reset()
        {
            X = 0;
            Y = 0;
            _usedInThisFrame = false;
        }

        /// <summary>
        /// Sets the level of the input. An edge from high to low keeps the place of the beam, the first in a frame only.
        /// </summary>
        /// <param name="low">
        /// True for low.
        /// </param>
        /// <param name="x">
        /// X of the beam at the end of the clock.
        /// </param>
        /// <param name="line">
        /// The line at the end of the clock.
        /// </param>
        /// <param name="isListening">
        /// False while an edge has no effect.
        /// </param>
        internal void SetLevel(bool low, int x, int line, bool isListening)
        {
            bool edge = low && !_low;
            _low = low;
            if (edge && isListening)
            {
                Latch(x, line);
            }
        }

        /// <summary>
        /// A new frame: the pen is free again. An input that is still low is taken again at once ([T] lightpen).
        /// </summary>
        /// <param name="x">
        /// X of the beam.
        /// </param>
        internal void StartFrame(int x)
        {
            _usedInThisFrame = false;
            if (_low)
            {
                Latch(x, 0);
            }
        }

        private void Latch(int x, int line)
        {
            if (_usedInThisFrame)
            {
                return;
            }
            _usedInThisFrame = true;
            X = (x >> 1) & 0xFF;
            Y = line & 0xFF;
            _interrupts.Raise(Vic2InterruptBits.LP);
        }
    }
}
