//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The line number RASTER and its comparison with the interrupt line ([B] 3.12).
    /// </summary>
    internal sealed class Vic2RasterCounter
    {
        private readonly int _lastLine;
        private readonly Vic2Interrupts _interrupts;
        private bool _isEqual;
        private bool _hasInterrupted;

        private const int HighBit = 0x100;

        /// <summary>
        /// Makes the counter.
        /// </summary>
        /// <param name="lines">
        /// Lines in a frame.
        /// </param>
        /// <param name="interrupts">
        /// Where the comparison reports.
        /// </param>
        internal Vic2RasterCounter(int lines, Vic2Interrupts interrupts)
        {
            _lastLine = lines - 1;
            _interrupts = interrupts;
        }

        /// <summary>
        /// The line number.
        /// </summary>
        internal int Line { get; private set; }

        /// <summary>
        /// The interrupt line, 9 bits.
        /// </summary>
        internal int InterruptLine { get; private set; }

        /// <summary>
        /// True in the clock in which the last line has ended and the number has not become 0 yet.
        /// </summary>
        internal bool FrameEnds { get; private set; }

        /// <summary>
        /// Goes to line 0 without a comparison.
        /// </summary>
        /// <param name="interruptLine">
        /// The interrupt line to start with.
        /// </param>
        internal void Reset(int interruptLine)
        {
            Line = 0;
            InterruptLine = interruptLine;
            FrameEnds = false;
            _isEqual = false;
            _hasInterrupted = false;
        }

        /// <summary>
        /// Counts one line. After the last line the number stays for one clock more ([B] 3.6.3, 3.12).
        /// </summary>
        internal void Next()
        {
            if (Line == _lastLine)
            {
                FrameEnds = true;
                return;
            }
            Line++;
            _hasInterrupted = false;
        }

        /// <summary>
        /// The clock after <see cref="Next"/> at the end of the frame: the number becomes 0.
        /// </summary>
        internal void StartFrame()
        {
            FrameEnds = false;
            Line = 0;
            _hasInterrupted = false;
        }

        /// <summary>
        /// The program writes $D012.
        /// </summary>
        /// <param name="value">
        /// The low 8 bits of the interrupt line.
        /// </param>
        internal void SetLow(int value)
        {
            InterruptLine = (InterruptLine & HighBit) | value;
        }

        /// <summary>
        /// The program writes bit 7 of $D011.
        /// </summary>
        /// <param name="set">
        /// Bit 8 of the interrupt line.
        /// </param>
        internal void SetHigh(bool set)
        {
            InterruptLine = (InterruptLine & 0xFF) | (set ? HighBit : 0);
        }

        /// <summary>
        /// Compares the line number with the interrupt line. The interrupt flag is set when the two become equal, and at most once
        /// in a line ([B] 3.12).
        /// </summary>
        /// <remarks>
        /// The comparison is made in the first half of every clock, so a program that writes the number of the present line gets
        /// its interrupt without waiting for the next line. A program that moves the interrupt line on together with the line, by
        /// a write in the last clock, keeps the two equal, and no interrupt comes ([T] rasterirq, the program rasterirq_hold;
        /// its texts do not say which chip the reference picture was taken from).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Compare()
        {
            bool isEqual = Line == InterruptLine;
            if (isEqual != _isEqual)
            {
                _isEqual = isEqual;
                if (isEqual && !_hasInterrupted)
                {
                    _hasInterrupted = true;
                    _interrupts.Raise(Vic2InterruptBits.RST);
                }
            }
        }
    }
}
