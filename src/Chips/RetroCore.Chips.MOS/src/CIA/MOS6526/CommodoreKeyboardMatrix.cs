//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// What the keyboards of the Commodore 64 and the Commodore 128 have in common: 8 columns on port A of CIA 1,
    /// 8 rows on port B, and how queued text is typed so that every system on them takes it.
    /// </summary>
    /// <remarks>
    /// Two kinds of system read the keys. The KERNAL in ROM shows the letters without SHIFT as capitals and reads
    /// all columns together before it looks for a key. GEOS and CP/M have a table of the keys of their own, with
    /// the small letters without SHIFT and the capitals with it, and never read all columns together.
    /// </remarks>
    public abstract class CommodoreKeyboardMatrix : MatrixKeyboardBase
    {
        // GEOS scans once a frame and takes a key only when two scans in a row read its column the same (GEOS
        // source, _DoKeyboardScan): down for three PAL frames, and up for three. 19656 clocks a frame.
        private const long OwnTableKeyTicks = 3 * 19_656;

        private bool _readByKernalRom = true;

        /// <summary>
        /// Creates the matrix with the way of typing that both machines use.
        /// </summary>
        protected CommodoreKeyboardMatrix()
            : base(columns: 8, rows: 8)
        {
            // SCNKEY of the C64 ($EA87) reads all columns together and stops there when no key is down. With a
            // key down it reads each of the eight columns twice: 17 reads, and the clock routine before it reads
            // the RUN/STOP column twice more. The per-column gate would let a key go inside the read that should
            // find it, so a key is held for a number of reads: 20 is more than one whole pass, and too short for
            // the auto-repeat. The C128's editor reads the same way.
            OwnColumnObservationsRequired = 0;
            ScansPerQueuedKey = 20;

            // The next key waits until all columns were read with every key up; without it the second of two like
            // keys was lost. 24 reads is the longest wait, for a system that never reads all columns together.
            KeyUpNeedsAllColumnRead = true;
            IdleScansBetweenPresses = 24;

            // SHIFT and CTRL first. CP/M 3.0 never reads all columns together: its pass is one read for each
            // of the eight columns and K0-K2, and it took a key from the first pass that had it, 8 for (.
            // Longer than the longest pass, which is that of C128 BASIC with a key down: 27 reads. (11 and 27
            // measured on the C128 with CP/M of 28 May 1987 and the KERNAL 318020-05.)
            ModifierLeadScans = 28;

            // The matrix scrambles the places of the keys (row PB0 is DEL/3/5/7/9/+/pound/1), so the on-screen
            // keyboard is drawn from each key's DisplayRow and DisplayColumn.
            LayoutByDisplayCoordinates = true;
        }

        /// <summary>
        /// Whether the last scan of the keys was done by the KERNAL in ROM, as in BASIC. False when a system with
        /// a table of the keys of its own did it: CP/M on the Z80, GEOS from RAM. The machine sets it at each scan.
        /// </summary>
        public bool ReadByKernalRom
        {
            get => _readByKernalRom;
            set
            {
                _readByKernalRom = value;
                QueuedKeyTicks = value ? KernalKeyTicks : OwnTableKeyTicks;
            }
        }

        /// <summary>
        /// The least time a queued key is down for the KERNAL, on top of <see cref="MatrixKeyboardBase.ScansPerQueuedKey"/>.
        /// </summary>
        protected virtual long KernalKeyTicks => 0;

        /// <summary>
        /// The rows that the pressed keys pull low, without counting as a scan of the keyboard.
        /// </summary>
        /// <param name="columnMask">The column lines (0 = selected).</param>
        /// <returns>One bit per row, 0 = key down.</returns>
        public virtual byte PeekRows(byte columnMask)
        {
            int pressed = 0;
            for (int column = 0; column < Columns; column++)
            {
                if ((columnMask & (1 << column)) != 0) continue;
                for (int row = 0; row < Rows; row++)
                {
                    if (PeekKey(column, row)) pressed |= 1 << row;
                }
            }
            return (byte)~pressed;
        }

        /// <inheritdoc/>
        protected override bool QueuedCharNeedsShift(char c, bool shiftedOnKey)
            => shiftedOnKey || (c >= 'A' && c <= 'Z' && !_readByKernalRom);
    }
}
