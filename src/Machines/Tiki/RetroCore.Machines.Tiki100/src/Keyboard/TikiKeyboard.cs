//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Tiki100.Keyboard
{
    /// <summary>
    /// The keyboard circuit of the TIKI-100 at port 0x00: a counter, a column decoder and eight row lines.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// "KONTIKI-100 teknisk beskrivelse", revision C: section 3.1 on page 1.8, and sheets 2 and 6 of the circuit diagram
    /// on pages 2.7 and 2.15 (drawings 29095-2 and 29095-6).
    /// <para><b>Mechanism</b></para>
    ///  - A write to the port clears a four bit counter (U21, a 74LS393).
    ///  - A read steps the counter and puts the eight rows on the data bus, row 0 on bit 0 (U25, a 74LS244).
    ///  - The counter feeds a one-of-sixteen decoder (U26, a 74159), which pulls one column low. Thirteen of its outputs
    ///    go to the keyboard connector; the keyboard has keys on columns 1 to 12.
    ///  - Resistors of 4.7 kOhm hold the rows high, and a pressed key connects its row to its column. A 0 is a pressed
    ///    key in the column that is low.
    /// <para><b>Order of the columns</b></para>
    /// The first read after a write gives column 1, the twelfth column 12. The reads after that find outputs of the
    /// decoder with no keys, until the counter has gone round after sixteen reads.
    /// </remarks>
    public class TikiKeyboard
    {
        // The rows of each decoder output as the reads see them: 1 is open, 0 is a pressed key.
        private readonly byte[] _rows = new byte[DecoderOutputs];
        private int _counter;

        private const int DecoderOutputs = 16;
        private const int CounterMask = DecoderOutputs - 1;
        private const byte AllRowsHigh = 0xFF;

        /// <summary>
        /// Lowest column that has keys (sheet 6).
        /// </summary>
        public const int FirstColumn = 1;

        /// <summary>
        /// Highest column that has keys (sheet 6).
        /// </summary>
        public const int LastColumn = 12;

        /// <summary>
        /// Rows of the matrix, one for each bit of the data bus.
        /// </summary>
        public const int RowCount = 8;

        /// <summary>
        /// Creates the circuit with no key pressed.
        /// </summary>
        public TikiKeyboard()
        {
            Array.Fill(_rows, AllRowsHigh);
        }

        /// <summary>
        /// A read of port 0x00: steps to the next column and gives its rows.
        /// </summary>
        /// <returns>
        /// The eight rows; a 0 bit is a pressed key.
        /// </returns>
        public byte readKeyboard()
        {
            _counter = (_counter + 1) & CounterMask;
            return _rows[_counter];
        }

        /// <summary>
        /// A write to port 0x00: clears the column counter. The byte written does not matter.
        /// </summary>
        public void resetKeyboard() => _counter = 0;

        /// <summary>
        /// Presses or lets go of one key.
        /// </summary>
        /// <param name="column">
        /// Column, <see cref="FirstColumn"/> to <see cref="LastColumn"/>.
        /// </param>
        /// <param name="row">
        /// Row, 0 to 7.
        /// </param>
        /// <param name="pressed">
        /// True while the key is down.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="column"/> or <paramref name="row"/> is not in the matrix.
        /// </exception>
        public void SetKey(int column, int row, bool pressed)
        {
            if (column < FirstColumn || column > LastColumn) throw new ArgumentOutOfRangeException(nameof(column));
            if (row < 0 || row >= RowCount) throw new ArgumentOutOfRangeException(nameof(row));
            byte bit = (byte)(1 << row);
            if (pressed) _rows[column] &= (byte)~bit;
            else _rows[column] |= bit;
        }
    }
}
