//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The counters that walk through the video matrix, VC, VCBASE, RC and VMLI, and the display state ([B] 3.7.1, 3.7.2).
    /// </summary>
    internal sealed class Vic2RowCounters
    {
        private const int VcMask = 0x3FF;
        private const int LastRow = 7;

        /// <summary>
        /// VC: the position in the video matrix, 10 bits.
        /// </summary>
        internal int Vc { get; private set; }

        /// <summary>
        /// VCBASE: the VC with which the lines of this text row begin, 10 bits.
        /// </summary>
        internal int VcBase { get; private set; }

        /// <summary>
        /// RC: the line inside the text row, 3 bits.
        /// </summary>
        internal int Rc { get; private set; }

        /// <summary>
        /// VMLI: the position in the store of character pointers.
        /// </summary>
        /// <remarks>
        /// In the chip it is a chain of 40 bits through which a 1 moves. After a late bad line two of them can be in the
        /// chain; what comes out then differs from chip to chip ([B] 3.7.2, [T] dmadelay) and is not done here.
        /// </remarks>
        internal int Vmli { get; private set; }

        /// <summary>
        /// True in display state, false in idle state.
        /// </summary>
        internal bool Display { get; private set; }

        /// <summary>
        /// Clears all counters; the state is idle.
        /// </summary>
        internal void Reset()
        {
            Vc = 0;
            VcBase = 0;
            Rc = 0;
            Vmli = 0;
            Display = false;
        }

        /// <summary>
        /// A new frame: VCBASE becomes 0 ([B] 3.7.2 rule 1).
        /// </summary>
        internal void StartFrame()
        {
            VcBase = 0;
        }

        /// <summary>
        /// The bad line condition holds: display state from now on ([B] 3.7.1).
        /// </summary>
        internal void EnterDisplay()
        {
            Display = true;
        }

        /// <summary>
        /// VC takes VCBASE, VMLI becomes 0, on a bad line RC too ([B] 3.7.2 rule 2).
        /// </summary>
        /// <param name="badLine">
        /// The bad line condition.
        /// </param>
        internal void Load(bool badLine)
        {
            Vc = VcBase;
            Vmli = 0;
            if (badLine)
            {
                Rc = 0;
            }
        }

        /// <summary>
        /// A graphics read in display state is done: VC and VMLI go up ([B] 3.7.2 rule 4).
        /// </summary>
        internal void NextColumn()
        {
            Vc = (Vc + 1) & VcMask;
            Vmli++;
        }

        /// <summary>
        /// The end of the line for these counters ([B] 3.7.2 rule 5).
        /// </summary>
        /// <param name="badLine">
        /// The bad line condition: the state stays display state.
        /// </param>
        internal void EndLine(bool badLine)
        {
            if (Rc == LastRow)
            {
                VcBase = Vc;
                Display = badLine;
            }
            if (Display)
            {
                Rc = (Rc + 1) & LastRow;
            }
        }
    }
}
