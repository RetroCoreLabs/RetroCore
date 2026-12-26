//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Commands.Abstractions.Models
{
    /// <summary>
    /// Default pre-materialized implementation of <see cref="ITableModel"/>.
    /// Handlers build the table with <see cref="AddRow"/> and hand it to
    /// <see cref="ICommandOutputSink.WriteTable"/>.
    /// </summary>
    /// <remarks>
    /// Rows are stored as <c>string[]</c> indexed by column position.
    /// Mismatched column counts throw at add time so misuse is caught early.
    /// </remarks>
    public sealed class TableModel : ITableModel
    {
        private readonly string[] _columns;
        private readonly List<string[]> _rows;

        /// <summary>Construct a table with the given column headers.</summary>
        /// <param name="columns">Column header names in display order.</param>
        public TableModel(params string[] columns)
        {
            if (columns == null) throw new ArgumentNullException(nameof(columns));
            _columns = columns;
            _rows = new List<string[]>();
        }

        /// <inheritdoc/>
        public IReadOnlyList<string> Columns => _columns;

        /// <inheritdoc/>
        public int RowCount => _rows.Count;

        /// <inheritdoc/>
        public string Cell(int row, int column)
        {
            if ((uint)row >= (uint)_rows.Count) throw new ArgumentOutOfRangeException(nameof(row));
            string[] r = _rows[row];
            if ((uint)column >= (uint)r.Length) throw new ArgumentOutOfRangeException(nameof(column));
            return r[column];
        }

        /// <summary>
        /// Append a row. The cell count must equal the column count.
        /// </summary>
        /// <param name="cells">Cell values in column order.</param>
        /// <exception cref="ArgumentException">Thrown when the cell count does not match the column count.</exception>
        public void AddRow(params string[] cells)
        {
            if (cells == null) throw new ArgumentNullException(nameof(cells));
            if (cells.Length != _columns.Length)
            {
                throw new ArgumentException(
                    "Row has " + cells.Length + " cells but the table has " + _columns.Length + " columns.",
                    nameof(cells));
            }
            _rows.Add(cells);
        }
    }
}
